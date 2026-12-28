using System.Net;
using System.Net.Http.Json;
using System.Text.Json;

namespace Knjigoteka.Tests;

/// <summary>A library copy held for 48 hours, until it is picked up, cancelled or expired.</summary>
[Collection(ApiCollection.Name)]
public class ReservationTests(ApiFixture api) : IDisposable
{
    // The clock is shared with every other test, so a test that stops it starts it again.
    public void Dispose() => api.Clock.StoppedAt = null;

    [Fact]
    public async Task A_reserved_copy_is_held_and_shows_its_pickup_deadline()
    {
        var (book, branch) = await NewLibraryBook(copies: 2);
        var customer = await api.NewCustomerClient();

        await Reserve(customer, book, branch);

        var listed = Assert.Single(await customer.Items("/api/Reservations"));
        Assert.Equal("Pending", listed.GetProperty("status").GetString());
        Assert.Equal(Time(listed, "reservedAt").AddHours(48), Time(listed, "pickupDeadline"));
        Assert.Equal(1, await FreeCopies(book, branch));
    }

    [Fact]
    public async Task Cancelling_before_the_deadline_frees_the_copy_and_costs_nothing()
    {
        var (book, branch) = await NewLibraryBook(copies: 1);
        var customer = await api.NewCustomerClient();
        var reservation = await Reserve(customer, book, branch);

        Assert.Equal(HttpStatusCode.NoContent, await Cancel(customer, reservation));

        Assert.Equal(1, await FreeCopies(book, branch));
        Assert.Empty(await customer.Items("/api/Reservations"));
        Assert.Empty(await PenaltyPoints(customer));
    }

    [Fact]
    public async Task Just_before_48_hours_the_copy_is_still_held()
    {
        var (book, branch) = await NewLibraryBook(copies: 1);
        var customer = await api.NewCustomerClient();
        var reservation = await Reserve(customer, book, branch);

        api.Clock.StoppedAt = Time(reservation, "pickupDeadline").AddSeconds(-1);

        Assert.Equal("Pending", await StatusOf(customer, reservation));
        Assert.Equal(0, await FreeCopies(book, branch));
        Assert.Equal(HttpStatusCode.NoContent, await Cancel(customer, reservation));
    }

    [Fact]
    public async Task At_48_hours_a_reservation_is_expired_even_though_the_job_has_not_run()
    {
        var (book, branch) = await NewLibraryBook(copies: 1);
        var customer = await api.NewCustomerClient();
        var reservation = await Reserve(customer, book, branch);

        api.Clock.StoppedAt = Time(reservation, "pickupDeadline");

        Assert.Equal(HttpStatusCode.BadRequest, await Cancel(customer, reservation));
        Assert.Equal("Expired", await StatusOf(customer, reservation));
        Assert.Equal(1, await FreeCopies(book, branch));
        Assert.Single(await PenaltyPoints(customer));
    }

    [Theory]
    [InlineData("/api/branches/inventory?bookId={0}")]
    [InlineData("/api/branches/inventory/availability/{0}")]
    public async Task The_stock_a_customer_sees_counts_an_expired_hold_as_free(string url)
    {
        var (book, branch) = await NewLibraryBook(copies: 1);
        var reservation = await Reserve(await api.NewCustomerClient(), book, branch);
        var other = await api.NewCustomerClient();

        api.Clock.StoppedAt = Time(reservation, "pickupDeadline");

        var stock = Assert.Single(await other.Items(string.Format(url, book)));
        Assert.Equal(1, stock.Number("libraryCopies"));
    }

    [Fact]
    public async Task An_expired_hold_goes_to_the_next_customer_who_asks()
    {
        var (book, branch) = await NewLibraryBook(copies: 1);
        var reservation = await Reserve(await api.NewCustomerClient(), book, branch);
        var next = await api.NewCustomerClient();

        api.Clock.StoppedAt = Time(reservation, "pickupDeadline");

        await Reserve(next, book, branch);
    }

    [Fact]
    public async Task An_expired_reservation_cant_be_picked_up()
    {
        var (book, branch) = await NewLibraryBook(copies: 1);
        var customer = await api.NewCustomerClient();
        var reservation = await Reserve(customer, book, branch);

        api.Clock.StoppedAt = Time(reservation, "pickupDeadline");

        Assert.Equal(HttpStatusCode.BadRequest, await (await api.Employee()).Status(HttpMethod.Post, "/api/Loans",
            new { bookId = book, customerId = reservation.Number("customerId"), reservationId = reservation.Number() }));
        Assert.Equal(1, await FreeCopies(book, branch));
    }

    [Fact]
    public async Task The_job_returns_expired_copies_and_running_it_again_changes_nothing()
    {
        var (book, branch) = await NewLibraryBook(copies: 1);
        var customer = await api.NewCustomerClient();
        var reservation = await Reserve(customer, book, branch);
        var admin = await api.Admin();
        api.Clock.StoppedAt = Time(reservation, "pickupDeadline");

        Assert.True(await RunJob(admin) >= 1);
        Assert.Equal(0, await RunJob(admin));

        Assert.Equal(1, await FreeCopies(book, branch));
        Assert.Single(await PenaltyPoints(customer));
    }

    [Fact]
    public async Task The_fourth_library_copy_is_refused_counting_reservations_and_loans()
    {
        var employee = await api.Employee();
        var customer = await api.NewCustomerClient();
        var customerId = (await customer.Json("/api/Account/me")).Number();
        var (walkIn, branch) = await NewLibraryBook(copies: 1);
        var (pickedUp, _) = await NewLibraryBook(copies: 1);
        var (waiting, _) = await NewLibraryBook(copies: 1);
        var (fourth, _) = await NewLibraryBook(copies: 1);
        await employee.Create("/api/Loans", new { bookId = walkIn, customerId });
        var claimed = await Reserve(customer, pickedUp, branch);
        await employee.Create("/api/Loans", new { bookId = pickedUp, customerId, reservationId = claimed.Number() });
        var third = await Reserve(customer, waiting, branch); // the picked-up one counts once, so there is room

        Assert.Contains("3 library copies", await WhyRefused(customer, fourth, branch));
        Assert.Equal(1, await FreeCopies(fourth, branch));

        await Cancel(customer, third);
        await Reserve(customer, fourth, branch);
    }

    [Fact]
    public async Task A_second_copy_of_the_same_book_is_refused_at_any_branch()
    {
        var (home, away) = await api.Branches();
        var book = await api.NewBook(warehouseStock: 2);
        await api.Restock(await api.Employee(), book, copiesForSale: 0, libraryCopies: 1);
        await api.Restock((await api.NewEmployee(away)).App, book, copiesForSale: 0, libraryCopies: 1);
        var customer = await api.NewCustomerClient();
        var customerId = (await customer.Json("/api/Account/me")).Number();
        var reservation = await Reserve(customer, book, home);

        Assert.Contains("already have this book", await WhyRefused(customer, book, away));

        var loan = await (await api.Employee()).Create("/api/Loans",
            new { bookId = book, customerId, reservationId = reservation.Number() });
        Assert.Contains("already have this book", await WhyRefused(customer, book, away));

        await (await api.Employee()).PostAsync($"/api/Loans/{loan.Number()}/return", null);
        await Reserve(customer, book, away);
    }

    [Fact]
    public async Task A_walk_in_loan_is_refused_by_the_same_rules()
    {
        var employee = await api.Employee();
        var customer = await api.NewCustomerClient();
        var customerId = (await customer.Json("/api/Account/me")).Number();
        var (reserved, branch) = await NewLibraryBook(copies: 2);
        var (second, _) = await NewLibraryBook(copies: 1);
        var (third, _) = await NewLibraryBook(copies: 1);
        var (fourth, _) = await NewLibraryBook(copies: 1);
        await Reserve(customer, reserved, branch);

        var again = await employee.PostAsJsonAsync("/api/Loans", new { bookId = reserved, customerId });
        Assert.Contains("already has this book", await again.Content.ReadAsStringAsync());
        Assert.Equal(1, await FreeCopies(reserved, branch));

        await employee.Create("/api/Loans", new { bookId = second, customerId });
        await employee.Create("/api/Loans", new { bookId = third, customerId });
        var tooMany = await employee.PostAsJsonAsync("/api/Loans", new { bookId = fourth, customerId });
        Assert.Contains("3 library copies", await tooMany.Content.ReadAsStringAsync());
        Assert.Equal(1, await FreeCopies(fourth, branch));
    }

    [Fact]
    public async Task A_point_for_an_expired_reservation_is_dated_at_the_deadline_however_late_it_is_noticed()
    {
        var (book, branch) = await NewLibraryBook(copies: 1);
        var customer = await api.NewCustomerClient();
        var reservation = await Reserve(customer, book, branch);
        var deadline = Time(reservation, "pickupDeadline");

        api.Clock.StoppedAt = deadline.AddDays(3);
        var expired = await customer.Json($"/api/Reservations/{reservation.Number()}");

        // Postgres keeps microseconds, .NET a little more.
        var tolerance = TimeSpan.FromMilliseconds(1);
        Assert.Equal(deadline, Time(expired, "expiredAt"), tolerance);
        Assert.Equal(deadline, Time(Assert.Single(await PenaltyPoints(customer)), "createdAt"), tolerance);
    }

    [Fact]
    public async Task A_reservation_with_no_free_copy_says_why()
    {
        var (lent, branch) = await NewLibraryBook(copies: 1);
        var forSale = await api.NewBook(warehouseStock: 1);
        await api.Restock(await api.Employee(), forSale, copiesForSale: 1);
        await Reserve(await api.NewCustomerClient(), lent, branch);
        var customer = await api.NewCustomerClient();

        Assert.Contains("are taken", await WhyRefused(customer, lent, branch));
        Assert.Contains("doesn't lend", await WhyRefused(customer, forSale, branch));
        Assert.Empty(await customer.Items("/api/Reservations"));
    }

    [Fact]
    public async Task Two_customers_reserving_the_last_copy_at_the_same_moment_get_it_once()
    {
        HttpClient[] customers = [await api.NewCustomerClient(), await api.NewCustomerClient()];

        for (var round = 0; round < ApiCalls.RaceRounds; round++)
        {
            var (book, branch) = await NewLibraryBook(copies: 1);

            var statuses = await Task.WhenAll(customers.Select(c => TryReserve(c, book, branch)));

            Assert.Equal([HttpStatusCode.OK, HttpStatusCode.BadRequest], statuses.Order());
            Assert.Equal(0, await FreeCopies(book, branch));
            foreach (var customer in customers)
                await CancelAll(customer);
        }
    }

    [Fact]
    public async Task Asking_twice_at_the_same_moment_reserves_a_book_once()
    {
        var customer = await api.NewCustomerClient();
        var (book, branch) = await NewLibraryBook(copies: 2);

        for (var round = 0; round < ApiCalls.RaceRounds; round++)
        {
            var statuses = await Task.WhenAll(TryReserve(customer, book, branch), TryReserve(customer, book, branch));

            Assert.Equal([HttpStatusCode.OK, HttpStatusCode.BadRequest], statuses.Order());
            await CancelAll(customer);
        }
    }

    [Fact]
    public async Task Two_reservations_at_the_same_moment_cant_pass_the_limit()
    {
        var customer = await api.NewCustomerClient();
        var (first, branch) = await NewLibraryBook(copies: 1);
        var (second, _) = await NewLibraryBook(copies: 1);
        var (third, _) = await NewLibraryBook(copies: 1);
        var (fourth, _) = await NewLibraryBook(copies: 1);
        await Reserve(customer, first, branch);
        await Reserve(customer, second, branch);

        for (var round = 0; round < ApiCalls.RaceRounds; round++)
        {
            var statuses = await Task.WhenAll(TryReserve(customer, third, branch), TryReserve(customer, fourth, branch));

            Assert.Equal([HttpStatusCode.OK, HttpStatusCode.BadRequest], statuses.Order());
            foreach (var extra in (await customer.Items("/api/Reservations"))
                         .Where(r => r.Number("bookId") == third || r.Number("bookId") == fourth))
                await Cancel(customer, extra);
        }
    }

    [Fact]
    public async Task Two_jobs_at_the_same_moment_return_a_copy_once()
    {
        var admin = await api.Admin();

        for (var round = 0; round < ApiCalls.RaceRounds; round++)
        {
            var (book, branch) = await NewLibraryBook(copies: 1);
            var customer = await api.NewCustomerClient();
            var reservation = await Reserve(customer, book, branch);
            api.Clock.StoppedAt = Time(reservation, "pickupDeadline");

            await Task.WhenAll(RunJob(admin), RunJob(admin));

            Assert.Equal(1, await FreeCopies(book, branch));
            Assert.Single(await PenaltyPoints(customer));
            api.Clock.StoppedAt = null;
        }
    }

    [Fact]
    public async Task Filtering_reservations_by_status_ignores_capital_letters()
    {
        var (book, branch) = await NewLibraryBook(copies: 1);
        await Reserve(await api.NewCustomerClient(), book, branch);
        var admin = await api.Admin();

        var found = await admin.GetFromJsonAsync<JsonElement>("/api/Reservations?status=pending");

        var items = found.GetProperty("items").EnumerateArray().ToList();
        Assert.NotEmpty(items);
        Assert.All(items, r => Assert.Equal("Pending", r.GetProperty("status").GetString()));
    }

    /// <summary>A book of the test's own, with this many library copies at the employee's branch.</summary>
    private async Task<(int Book, int Branch)> NewLibraryBook(int copies)
    {
        var (home, _) = await api.Branches();
        var book = await api.NewBook(warehouseStock: copies);
        await api.Restock(await api.Employee(), book, copiesForSale: 0, libraryCopies: copies);
        return (book, home);
    }

    private static Task<JsonElement> Reserve(HttpClient customer, int bookId, int branchId) =>
        customer.Create("/api/Reservations", new { bookId, branchId });

    private static Task<HttpStatusCode> TryReserve(HttpClient customer, int bookId, int branchId) =>
        customer.Status(HttpMethod.Post, "/api/Reservations", new { bookId, branchId });

    private static async Task CancelAll(HttpClient customer)
    {
        foreach (var reservation in await customer.Items("/api/Reservations"))
            await Cancel(customer, reservation);
    }

    private static async Task<string> WhyRefused(HttpClient customer, int bookId, int branchId)
    {
        var response = await customer.PostAsJsonAsync("/api/Reservations", new { bookId, branchId });
        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
        return (await response.Content.ReadFromJsonAsync<JsonElement>()).GetProperty("message").GetString()!;
    }

    private static async Task<int> RunJob(HttpClient admin) =>
        (await admin.Create("/api/Reservations/expire", new { })).Number("expired");

    private static async Task<string?> StatusOf(HttpClient app, JsonElement reservation) =>
        (await app.Json($"/api/Reservations/{reservation.Number()}")).GetProperty("status").GetString();

    private static Task<HttpStatusCode> Cancel(HttpClient app, JsonElement reservation) =>
        app.Status(HttpMethod.Delete, $"/api/Reservations/{reservation.Number()}/cancel");

    private static async Task<List<JsonElement>> PenaltyPoints(HttpClient customer) =>
        await customer.Items($"/api/penalty-points/{(await customer.Json("/api/Account/me")).Number()}");

    private async Task<int> FreeCopies(int bookId, int branchId) =>
        (await (await api.Employee()).Stock(branchId, bookId)).Library;

    private static DateTimeOffset Time(JsonElement record, string property) =>
        record.GetProperty(property).GetDateTimeOffset();
}
