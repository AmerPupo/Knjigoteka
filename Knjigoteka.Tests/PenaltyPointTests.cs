using System.Net;
using System.Net.Http.Json;
using System.Text.Json;

namespace Knjigoteka.Tests;

/// <summary>A point for a late return or an expired reservation. Three active ones block.</summary>
[Collection(ApiCollection.Name)]
public class PenaltyPointTests(ApiFixture api) : IDisposable
{
    // The clock is shared with every other test, so a test that stops it starts it again.
    public void Dispose() => api.Clock.StoppedAt = null;

    [Fact]
    public async Task A_point_is_active_for_6_months_and_shows_when_it_ends()
    {
        var customer = await api.NewCustomerClient();
        await LetReservationsExpire(customer, 1);

        var point = Assert.Single(await Points(customer));
        var ends = Time(point, "endsAt");
        Assert.Equal(Time(point, "createdAt").AddMonths(6), ends);

        api.Clock.StoppedAt = ends.AddSeconds(-1);
        Assert.Single(await Points(customer));
        api.Clock.StoppedAt = ends;
        Assert.Empty(await Points(customer));
        api.Clock.StoppedAt = ends.AddSeconds(1);
        Assert.Empty(await Points(customer));
    }

    [Fact]
    public async Task The_third_point_stops_new_reservations_and_walk_in_loans_the_second_does_not()
    {
        var customer = await api.NewCustomerClient();
        var customerEmail = await customer.Email();
        var employee = await api.Employee();
        var (book, branch) = (await NewLibraryBook(), (await api.Branches()).Home);

        await LetReservationsExpire(customer, 2);
        Assert.False(await IsBlocked(customer));
        var allowed = await Reserve(customer, book);
        await customer.DeleteAsync($"/api/Reservations/{allowed.Number()}/cancel");
        var lent = await employee.Create("/api/Loans", new { bookId = book, customerEmail });
        await employee.DeleteAsync($"/api/Loans/{lent.Number()}");

        await LetReservationsExpire(customer, 1);
        Assert.True(await IsBlocked(customer));
        var reserve = await customer.PostAsJsonAsync("/api/Reservations", new { bookId = book, branchId = branch });
        var walkIn = await employee.PostAsJsonAsync("/api/Loans", new { bookId = book, customerEmail });

        foreach (var refused in new[] { reserve, walkIn })
        {
            Assert.Equal(HttpStatusCode.BadRequest, refused.StatusCode);
            Assert.Contains("penalty points", await refused.Content.ReadAsStringAsync());
        }
        Assert.Equal(1, (await employee.Stock(branch, book)).Library);
    }

    [Fact]
    public async Task A_blocked_customer_still_logs_in_buys_sees_loans_and_picks_up()
    {
        var customer = await api.NewCustomerClient();
        var email = await customer.Email();
        var employee = await api.Employee();
        var lent = await employee.Create("/api/Loans", new { bookId = await NewLibraryBook(), customerEmail = email });
        var due = Time(lent, "dueDate");
        await LetReservationsExpire(customer, 2);
        api.Clock.StoppedAt = due.AddHours(-1);
        var reservation = await Reserve(customer, await NewLibraryBook());
        api.Clock.StoppedAt = due.AddSeconds(1);
        await employee.PostAsync($"/api/Loans/{lent.Number()}/return", null); // late: the third point
        Assert.True(await IsBlocked(customer));

        await ApiFixture.LogIn(customer, email);
        (await customer.PostAsJsonAsync("/api/Cart", new { bookId = await api.NewBook(warehouseStock: 1), quantity = 1 }))
            .EnsureSuccessStatusCode();
        Assert.Equal(HttpStatusCode.Created, await customer.Status(HttpMethod.Post, "/api/Order/checkout",
            new { deliveryAddress = "Test 1", paymentMethod = "CashOnDelivery" }));
        Assert.Single(await customer.Items("/api/Loans/mine"));
        await employee.Create("/api/Loans", new { reservationId = reservation.Number() });
        // Staff still find them.
        Assert.Single(await employee.Items($"/api/Customers?email={email}"));
        Assert.Single(await (await api.Admin()).Items($"/api/Customers?fts={email}"));
    }

    [Fact]
    public async Task A_late_return_gives_one_point_however_often_it_is_recorded()
    {
        var customer = await api.NewCustomerClient();
        var employee = await api.Employee();
        var loan = await employee.Create("/api/Loans",
            new { bookId = await NewLibraryBook(), customerEmail = await customer.Email() });
        api.Clock.StoppedAt = Time(loan, "dueDate").AddSeconds(1);

        await employee.PostAsync($"/api/Loans/{loan.Number()}/return", null);
        await employee.PostAsync($"/api/Loans/{loan.Number()}/return", null);

        Assert.Single(await Points(customer));
        // Removing the loan's record afterwards leaves the point.
        await employee.DeleteAsync($"/api/Loans/{loan.Number()}");
        Assert.Single(await Points(customer));
    }

    [Fact]
    public async Task An_employees_cancellation_and_undoing_a_loan_give_no_point()
    {
        var customer = await api.NewCustomerClient();
        var employee = await api.Employee();
        var reservation = await Reserve(customer, await NewLibraryBook());
        var loan = await employee.Create("/api/Loans",
            new { bookId = await NewLibraryBook(), customerEmail = await customer.Email() });

        Assert.Equal(HttpStatusCode.NoContent,
            await employee.Status(HttpMethod.Delete, $"/api/Reservations/{reservation.Number()}/cancel"));
        api.Clock.StoppedAt = Time(loan, "dueDate").AddSeconds(1); // even an overdue one
        Assert.Equal(HttpStatusCode.OK, await employee.Status(HttpMethod.Delete, $"/api/Loans/{loan.Number()}"));

        Assert.Empty(await Points(customer));
    }

    [Fact]
    public async Task An_admin_removes_a_point_and_the_block_lifts()
    {
        var customer = await api.NewCustomerClient();
        await LetReservationsExpire(customer, 3);
        var admin = await api.Admin();
        var url = $"/api/penalty-points/{await Id(customer)}";
        var seen = await admin.Json(url);
        Assert.True(seen.GetProperty("isBlocked").GetBoolean());
        var point = $"/api/penalty-points/{(await admin.Items(url))[0].Number()}";

        Assert.Equal(HttpStatusCode.NoContent, await admin.Status(HttpMethod.Delete, point));
        Assert.Equal(HttpStatusCode.NotFound, await admin.Status(HttpMethod.Delete, point));

        Assert.False(await IsBlocked(customer));
        await Reserve(customer, await NewLibraryBook());
    }

    [Fact]
    public async Task The_block_lifts_by_itself_when_a_point_ends()
    {
        var customer = await api.NewCustomerClient();
        await LetReservationsExpire(customer, 3);
        var book = await NewLibraryBook();

        api.Clock.StoppedAt = (await Points(customer)).Min(p => Time(p, "endsAt"));

        Assert.False(await IsBlocked(customer));
        await Reserve(customer, book);
    }

    private static async Task<bool> IsBlocked(HttpClient customer) =>
        (await customer.Json($"/api/penalty-points/{await Id(customer)}")).GetProperty("isBlocked").GetBoolean();

    /// <summary>This many points at once: reserves that many books and lets every hold run out.</summary>
    private async Task LetReservationsExpire(HttpClient customer, int count)
    {
        var deadline = DateTimeOffset.MinValue;
        for (var i = 0; i < count; i++)
            deadline = Time(await Reserve(customer, await NewLibraryBook()), "pickupDeadline");

        api.Clock.StoppedAt = deadline;
        await Points(customer); // noticing that they ran out is what gives the points
        api.Clock.StoppedAt = null;
    }

    private static async Task<List<JsonElement>> Points(HttpClient customer) =>
        await customer.Items($"/api/penalty-points/{await Id(customer)}");

    private static async Task<int> Id(HttpClient customer) => (await customer.Json("/api/Account/me")).Number();

    private async Task<JsonElement> Reserve(HttpClient customer, int bookId) =>
        await customer.Create("/api/Reservations", new { bookId, branchId = (await api.Branches()).Home });

    /// <summary>A book of the test's own, with one library copy at the employee's branch.</summary>
    private async Task<int> NewLibraryBook()
    {
        var book = await api.NewBook(warehouseStock: 1);
        await api.Restock(await api.Employee(), book, copiesForSale: 0, libraryCopies: 1);
        return book;
    }

    private static DateTimeOffset Time(JsonElement record, string property) =>
        record.GetProperty(property).GetDateTimeOffset();
}
