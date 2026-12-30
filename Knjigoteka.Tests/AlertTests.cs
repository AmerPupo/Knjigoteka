using System.Net;
using System.Net.Http.Json;
using System.Text.Json;

namespace Knjigoteka.Tests;

/// <summary>A customer asks to be told when a library copy is free at a branch, and is emailed.</summary>
[Collection(ApiCollection.Name)]
public class AlertTests(ApiFixture api) : IDisposable
{
    // Both are shared with every other test.
    public void Dispose()
    {
        api.Clock.StoppedAt = null;
        api.Queue.Down = false;
    }

    [Fact]
    public async Task Returning_the_only_copy_emails_everyone_waiting_once_and_removes_their_alerts()
    {
        var (book, branch) = await NewLibraryBook();
        var (loan, employee) = await LendToAWalkIn(book);
        var (first, second) = (await Waiting(book, branch), await Waiting(book, branch));
        var demo = await api.DemoCustomer();
        await Alert(demo, book, branch);

        Assert.Equal(HttpStatusCode.OK, await Return(employee, loan));

        var admin = await api.Admin();
        var title = (await admin.Json($"/api/Books/{book}")).GetProperty("title").GetString();
        var branchName = (await admin.Json($"/api/Branches/{branch}")).GetProperty("name").GetString();
        foreach (var customer in new[] { first, second })
        {
            var message = Assert.Single(api.Queue.To(await customer.Email()));
            Assert.Equal("availability-alert", message.GetProperty("type").GetString());
            Assert.Equal(title, message.GetProperty("book").GetString());
            Assert.Equal(branchName, message.GetProperty("branch").GetString());
            Assert.Empty(await customer.Items("/api/AvailabilityAlert/mine"));
        }
        var sent = api.Queue.Published.Last();
        Assert.Equal($"{FakeQueue.Url}/v2/publish/{FakeQueue.EmailServiceUrl}", sent.Url);
        Assert.Equal(FakeQueue.Token, sent.Token);

        // Nothing goes to a demo account, and its alert is finished all the same.
        Assert.Empty(api.Queue.To(ApiFixture.DemoCustomerEmail));
        Assert.DoesNotContain(await demo.Items("/api/AvailabilityAlert/mine"), a => a.Number("bookId") == book);

        // The alert held nothing: whoever reserves first gets the copy.
        await Reserve(await api.NewCustomerClient(), book, branch);
    }

    [Fact]
    public async Task Only_alerts_for_that_book_at_that_branch_are_sent()
    {
        var (book, branch) = await NewLibraryBook();
        var (_, away) = await api.Branches();
        var (otherBook, _) = await NewLibraryBook();
        await api.Restock((await api.NewEmployee(away)).App, book, 0, 1);
        await api.TakeCopy(book, away);
        await api.TakeCopy(otherBook, branch);
        var (loan, employee) = await LendToAWalkIn(book);
        var customer = await Waiting(book, away);
        await Alert(customer, otherBook, branch);

        await Return(employee, loan);

        Assert.Empty(api.Queue.To(await customer.Email()));
        Assert.Equal(2, (await customer.Items("/api/AvailabilityAlert/mine")).Count);
    }

    [Fact]
    public async Task Cancelling_a_reservation_sends_the_alert()
    {
        var (book, branch) = await NewLibraryBook();
        var holder = await api.NewCustomerClient();
        var reservation = await Reserve(holder, book, branch);
        var customer = await Waiting(book, branch);

        Assert.Equal(HttpStatusCode.NoContent,
            await holder.Status(HttpMethod.Delete, $"/api/Reservations/{reservation.Number()}/cancel"));

        Assert.Single(api.Queue.To(await customer.Email()));
    }

    [Fact]
    public async Task An_expired_reservation_sends_the_alert()
    {
        var (book, branch) = await NewLibraryBook();
        var reservation = await Reserve(await api.NewCustomerClient(), book, branch);
        var customer = await Waiting(book, branch);
        api.Clock.StoppedAt = reservation.GetProperty("pickupDeadline").GetDateTimeOffset();

        await customer.Items("/api/Reservations"); // nothing expires until someone looks

        Assert.Single(api.Queue.To(await customer.Email()));
    }

    [Fact]
    public async Task Undoing_a_loan_sends_the_alert()
    {
        var (book, _) = await NewLibraryBook();
        var (loan, employee) = await LendToAWalkIn(book);
        var customer = await Waiting(book, (await api.Branches()).Home);

        Assert.Equal(HttpStatusCode.OK, await employee.Status(HttpMethod.Delete, $"/api/Loans/{loan}"));

        Assert.Single(api.Queue.To(await customer.Email()));
    }

    [Fact]
    public async Task Undoing_a_pickup_frees_nothing_so_nothing_is_sent()
    {
        var (book, branch) = await NewLibraryBook();
        var reservation = await Reserve(await api.NewCustomerClient(), book, branch);
        var employee = await api.Employee();
        var loan = await employee.Create("/api/Loans", new { reservationId = reservation.Number() });
        var customer = await Waiting(book, branch);

        Assert.Equal(HttpStatusCode.OK, await employee.Status(HttpMethod.Delete, $"/api/Loans/{loan.Number()}"));

        Assert.Empty(api.Queue.To(await customer.Email()));
    }

    [Fact]
    public async Task Receiving_library_copies_sends_the_alert()
    {
        var (book, branch) = await NewLibraryBook();
        await Reserve(await api.NewCustomerClient(), book, branch); // none free now
        var customer = await Waiting(book, branch);
        var employee = await api.Employee();

        await api.Restock(employee, book, 1, 0); // copies for sale can't be borrowed
        Assert.Empty(api.Queue.To(await customer.Email()));
        await api.Restock(employee, book, 0, 1);

        Assert.Single(api.Queue.To(await customer.Email()));
    }

    [Fact]
    public async Task With_the_queue_down_the_return_still_happens_and_the_alert_goes_the_next_time()
    {
        var (book, branch) = await NewLibraryBook();
        var (loan, employee) = await LendToAWalkIn(book);
        var customer = await Waiting(book, branch);
        api.Queue.Down = true;

        Assert.Equal(HttpStatusCode.OK, await Return(employee, loan));

        Assert.Equal((0, 1), await employee.Stock(branch, book));
        Assert.Single(await customer.Items("/api/AvailabilityAlert/mine"));

        api.Queue.Down = false;
        await Return(employee, (await LendToAWalkIn(book)).Loan);

        Assert.Single(api.Queue.To(await customer.Email()));
        Assert.Empty(await customer.Items("/api/AvailabilityAlert/mine"));
    }

    [Fact]
    public async Task A_queue_that_is_down_is_waited_for_once_in_a_request()
    {
        var (first, branch) = await NewLibraryBook();
        var (second, _) = await NewLibraryBook();
        var holder = await api.NewCustomerClient();
        await Reserve(holder, first, branch);
        var reservation = await Reserve(holder, second, branch);
        var customer = await Waiting(first, branch);
        await Alert(customer, second, branch);
        api.Queue.Down = true;
        api.Clock.StoppedAt = reservation.GetProperty("pickupDeadline").GetDateTimeOffset();
        var before = api.Queue.Failed;

        await customer.Items("/api/Reservations"); // expires both holds

        Assert.Equal(before + 1, api.Queue.Failed);
        Assert.Equal(2, (await customer.Items("/api/AvailabilityAlert/mine")).Count);
    }

    [Fact]
    public async Task No_alert_is_taken_while_a_copy_is_free()
    {
        var (book, branch) = await NewLibraryBook();
        var customer = await api.NewCustomerClient();

        var response = await customer.PostAsJsonAsync("/api/AvailabilityAlert", new { bookId = book, branchId = branch });

        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
        Assert.Contains("reserve", await response.Content.ReadAsStringAsync());
        Assert.Empty(await customer.Items("/api/AvailabilityAlert/mine"));
    }

    [Fact]
    public async Task A_copy_coming_back_at_the_same_moment_is_not_missed()
    {
        var (book, branch) = await NewLibraryBook();
        await Reserve(await api.NewCustomerClient(), book, branch);
        var customer = await api.NewCustomerClient();

        var status = await api.SendDuring(
            $"""UPDATE "BookBranches" SET "LibraryCopies" = 1 WHERE "BookId" = {book} AND "BranchId" = {branch}""",
            () => customer.Status(HttpMethod.Post, "/api/AvailabilityAlert", new { bookId = book, branchId = branch }));

        Assert.Equal(HttpStatusCode.BadRequest, status); // it waited, and then saw the copy
    }

    [Fact]
    public async Task Asking_twice_at_once_makes_one_alert()
    {
        var (branch, _) = await api.Branches();
        for (var round = 0; round < ApiCalls.RaceRounds; round++)
        {
            var (book, _) = await NewLibraryBook();
            await api.TakeCopy(book, branch);
            var customer = await api.NewCustomerClient();
            var ask = () => customer.Status(HttpMethod.Post, "/api/AvailabilityAlert", new { bookId = book, branchId = branch });

            await Task.WhenAll(ask(), ask());

            Assert.Single(await customer.Items("/api/AvailabilityAlert/mine"));
        }
    }

    /// <summary>A book with one library copy at the sample employee's branch.</summary>
    private async Task<(int Book, int Branch)> NewLibraryBook()
    {
        var book = await api.NewBook(warehouseStock: 10);
        await api.Restock(await api.Employee(), book, 0, 1);
        return (book, (await api.Branches()).Home);
    }

    private async Task<(int Loan, HttpClient Employee)> LendToAWalkIn(int book)
    {
        var employee = await api.Employee();
        var customerEmail = await (await api.NewCustomerClient()).Email();
        return ((await employee.Create("/api/Loans", new { bookId = book, customerEmail })).Number(), employee);
    }

    private async Task<HttpClient> Waiting(int book, int branch)
    {
        var customer = await api.NewCustomerClient();
        await Alert(customer, book, branch);
        return customer;
    }

    private static Task<JsonElement> Alert(HttpClient customer, int book, int branch) =>
        customer.Create("/api/AvailabilityAlert", new { bookId = book, branchId = branch });

    private static Task<JsonElement> Reserve(HttpClient customer, int book, int branch) =>
        customer.Create("/api/Reservations", new { bookId = book, branchId = branch });

    private static Task<HttpStatusCode> Return(HttpClient employee, int loan) =>
        employee.Status(HttpMethod.Post, $"/api/Loans/{loan}/return");
}
