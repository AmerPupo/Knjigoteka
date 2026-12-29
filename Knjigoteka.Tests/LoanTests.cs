using System.Net;
using System.Net.Http.Json;
using System.Text.Json;

namespace Knjigoteka.Tests;

/// <summary>A library copy taken home for 30 days, until it is returned or the loan is undone.</summary>
[Collection(ApiCollection.Name)]
public class LoanTests(ApiFixture api) : IDisposable
{
    // The clock is shared with every other test, so a test that stops it starts it again.
    public void Dispose() => api.Clock.StoppedAt = null;

    [Fact]
    public async Task A_walk_in_customer_is_lent_to_by_their_exact_email_and_nothing_less()
    {
        var (book, branch) = await NewLibraryBook(copies: 1);
        var employee = await api.Employee();
        var customer = await api.NewCustomerClient();
        var (id, email) = await Me(customer);

        // Not part of the address, and not the account number: either would let names be collected.
        foreach (var body in new object[] { new { bookId = book, customerEmail = email[..10] }, new { bookId = book, customerId = id } })
            Assert.Equal(HttpStatusCode.BadRequest, await employee.Status(HttpMethod.Post, "/api/Loans", body));
        Assert.Equal(1, await FreeCopies(book, branch));

        var loan = await employee.Create("/api/Loans", new { bookId = book, customerEmail = $" {email.ToUpperInvariant()} " });

        Assert.Equal(id, loan.Number("customerId"));
        Assert.Equal(0, await FreeCopies(book, branch));
    }

    [Fact]
    public async Task A_deactivated_account_is_not_lent_to()
    {
        var (book, branch) = await NewLibraryBook(copies: 1);
        var (id, email) = await Me(await api.NewCustomerClient());
        await api.Deactivate(id);

        Assert.Equal(HttpStatusCode.BadRequest, await (await api.Employee()).Status(HttpMethod.Post, "/api/Loans",
            new { bookId = book, customerEmail = email }));
        Assert.Equal(1, await FreeCopies(book, branch));
    }

    [Fact]
    public async Task Picking_up_takes_only_the_reservations_id_and_only_at_its_branch()
    {
        var (book, branch) = await NewLibraryBook(copies: 1);
        var customer = await api.NewCustomerClient();
        var reservation = await customer.Create("/api/Reservations", new { bookId = book, branchId = branch });
        var pickUp = new { reservationId = reservation.Number() };
        var visitor = (await api.NewEmployee((await api.Branches()).Away)).App;

        Assert.Equal(HttpStatusCode.BadRequest, await visitor.Status(HttpMethod.Post, "/api/Loans", pickUp));
        var loan = await (await api.Employee()).Create("/api/Loans", pickUp);

        Assert.Equal(book, loan.Number("bookId"));
        Assert.Equal(reservation.Number("customerId"), loan.Number("customerId"));
        Assert.Equal(0, await FreeCopies(book, branch)); // the held copy, not a second one
    }

    [Fact]
    public async Task A_loan_is_due_after_30_days_and_the_customer_sees_when()
    {
        var (book, _) = await NewLibraryBook(copies: 1);
        var customer = await api.NewCustomerClient();
        var now = StopClockAtMidnight();

        await Lend(book, customer);

        var mine = Assert.Single(await customer.Items("/api/Loans/mine"));
        Assert.Equal(now, Time(mine, "borrowedAt"));
        Assert.Equal(now.AddDays(30), Time(mine, "dueDate"));
    }

    [Fact]
    public async Task A_loan_past_its_due_date_is_marked_overdue_until_it_is_returned()
    {
        var (book, branch) = await NewLibraryBook(copies: 1);
        var employee = await api.Employee();
        var due = StopClockAtMidnight().AddDays(30);
        var loan = await Lend(book, await api.NewCustomerClient());
        async Task<bool> Overdue() => (await employee.Items($"/api/Loans/branch/{branch}"))
            .Single(l => l.Number() == loan.Number()).GetProperty("isOverdue").GetBoolean();

        api.Clock.StoppedAt = due;
        Assert.False(await Overdue());
        api.Clock.StoppedAt = due.AddSeconds(1);
        Assert.True(await Overdue());

        Assert.Equal(HttpStatusCode.OK, await employee.Status(HttpMethod.Post, $"/api/Loans/{loan.Number()}/return"));
        Assert.False(await Overdue());
        Assert.Equal(1, await FreeCopies(book, branch));
    }

    [Fact]
    public async Task An_overdue_loan_stops_new_reservations_and_walk_in_loans_but_not_pickups()
    {
        var (overdue, branch) = await NewLibraryBook(copies: 1);
        var (held, _) = await NewLibraryBook(copies: 1);
        var (wanted, _) = await NewLibraryBook(copies: 1);
        var employee = await api.Employee();
        var customer = await api.NewCustomerClient();
        var due = Time(await Lend(overdue, customer), "dueDate");
        api.Clock.StoppedAt = due.AddHours(-1);
        var reservation = await customer.Create("/api/Reservations", new { bookId = held, branchId = branch });
        api.Clock.StoppedAt = due.AddSeconds(1);

        var reserve = await customer.PostAsJsonAsync("/api/Reservations", new { bookId = wanted, branchId = branch });
        var walkIn = await employee.PostAsJsonAsync("/api/Loans",
            new { bookId = wanted, customerEmail = await customer.Email() });

        foreach (var refused in new[] { reserve, walkIn })
        {
            Assert.Equal(HttpStatusCode.BadRequest, refused.StatusCode);
            Assert.Contains("overdue loan", await refused.Content.ReadAsStringAsync());
        }
        Assert.Equal(1, await FreeCopies(wanted, branch));
        await employee.Create("/api/Loans", new { reservationId = reservation.Number() });
    }

    [Fact]
    public async Task A_loan_recorded_by_mistake_is_undone_and_the_copy_is_free_again()
    {
        var (book, branch) = await NewLibraryBook(copies: 1);
        var customer = await api.NewCustomerClient();
        var loan = await Lend(book, customer);

        Assert.Equal(HttpStatusCode.OK,
            await (await api.Employee()).Status(HttpMethod.Delete, $"/api/Loans/{loan.Number()}"));

        Assert.Equal(1, await FreeCopies(book, branch));
        Assert.Empty(await customer.Items("/api/Loans/mine"));
    }

    [Fact]
    public async Task Undoing_a_pickup_puts_the_reservation_back_to_waiting()
    {
        var (book, branch) = await NewLibraryBook(copies: 1);
        var employee = await api.Employee();
        var customer = await api.NewCustomerClient();
        var reservation = await customer.Create("/api/Reservations", new { bookId = book, branchId = branch });
        var pickUp = new { reservationId = reservation.Number() };
        var loan = await employee.Create("/api/Loans", pickUp);

        Assert.Equal(HttpStatusCode.OK, await employee.Status(HttpMethod.Delete, $"/api/Loans/{loan.Number()}"));

        var waiting = Assert.Single(await customer.Items("/api/Reservations"));
        Assert.Equal("Pending", waiting.GetProperty("status").GetString());
        Assert.Equal(0, await FreeCopies(book, branch)); // still held for them
        await employee.Create("/api/Loans", pickUp);
    }

    [Fact]
    public async Task Undoing_a_pickup_after_the_48_hours_frees_the_copy_and_costs_nothing()
    {
        var (book, branch) = await NewLibraryBook(copies: 1);
        var employee = await api.Employee();
        var customer = await api.NewCustomerClient();
        var reservation = await customer.Create("/api/Reservations", new { bookId = book, branchId = branch });
        var loan = await employee.Create("/api/Loans", new { reservationId = reservation.Number() });
        api.Clock.StoppedAt = Time(reservation, "pickupDeadline").AddSeconds(1);

        Assert.Equal(HttpStatusCode.OK, await employee.Status(HttpMethod.Delete, $"/api/Loans/{loan.Number()}"));

        Assert.Equal(1, await FreeCopies(book, branch));
        Assert.Empty(await customer.Items($"/api/penalty-points/{(await Me(customer)).Id}"));
    }

    // A whole moment: Postgres stores times less finely than .NET, so "exactly on the due date" needs one.
    private DateTimeOffset StopClockAtMidnight()
    {
        var midnight = new DateTimeOffset(DateTime.UtcNow.Date, TimeSpan.Zero);
        api.Clock.StoppedAt = midnight;
        return midnight;
    }

    private async Task<JsonElement> Lend(int bookId, HttpClient customer) =>
        await (await api.Employee()).Create("/api/Loans", new { bookId, customerEmail = await customer.Email() });

    private static DateTimeOffset Time(JsonElement record, string property) =>
        record.GetProperty(property).GetDateTimeOffset();

    private static async Task<(int Id, string Email)> Me(HttpClient customer)
    {
        var me = await customer.Json("/api/Account/me");
        return (me.Number(), me.GetProperty("email").GetString()!);
    }

    /// <summary>A book of the test's own, with this many library copies at the employee's branch.</summary>
    private async Task<(int Book, int Branch)> NewLibraryBook(int copies)
    {
        var (home, _) = await api.Branches();
        var book = await api.NewBook(warehouseStock: copies);
        await api.Restock(await api.Employee(), book, copiesForSale: 0, libraryCopies: copies);
        return (book, home);
    }

    private async Task<int> FreeCopies(int bookId, int branchId) =>
        (await (await api.Employee()).Stock(branchId, bookId)).Library;
}
