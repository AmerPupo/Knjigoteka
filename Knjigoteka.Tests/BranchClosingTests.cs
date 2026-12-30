using System.Net;
using System.Text.Json;

namespace Knjigoteka.Tests;

/// <summary>A branch is closed in two steps: a notice, and at least a week later its removal.</summary>
[Collection(ApiCollection.Name)]
public class BranchClosingTests(ApiFixture api) : IDisposable
{
    private const int Rejected = 3, Returned = 4; // a restock request's status

    // The clock is shared with every other test, so a test that stops it starts it again.
    public void Dispose() => api.Clock.StoppedAt = null;

    [Fact]
    public async Task A_branch_is_removed_no_sooner_than_a_week_after_its_closing_notice()
    {
        var admin = await api.Admin();
        var url = $"/api/Branches/{await api.NewBranch()}";
        var noticed = new DateTimeOffset(DateTime.UtcNow.Date, TimeSpan.Zero);
        Assert.Equal(HttpStatusCode.BadRequest, await admin.Status(HttpMethod.Delete, url));

        api.Clock.StoppedAt = noticed;
        var closing = await admin.Create($"{url}/closing-notice", new { });

        Assert.Equal(noticed.AddDays(7), closing.GetProperty("closesAt").GetDateTimeOffset());
        api.Clock.StoppedAt = noticed.AddDays(7).AddSeconds(-1);
        Assert.Equal(HttpStatusCode.BadRequest, await admin.Status(HttpMethod.Delete, url));
        api.Clock.StoppedAt = noticed.AddDays(7);
        Assert.Equal(HttpStatusCode.NoContent, await admin.Status(HttpMethod.Delete, url));
    }

    [Fact]
    public async Task A_repeated_notice_keeps_its_date_and_a_withdrawn_one_is_forgotten()
    {
        var admin = await api.Admin();
        var (branch, staff) = await NewStaffedBranch();
        var book = await NewStockedBook(staff, copiesForSale: 0, libraryCopies: 1);
        var url = $"/api/Branches/{branch}";
        var first = await admin.Create($"{url}/closing-notice", new { });

        api.Clock.StoppedAt = DateTimeOffset.UtcNow.AddDays(1);
        var again = await admin.Create($"{url}/closing-notice", new { });
        Assert.Equal(ClosesAt(first), ClosesAt(again));

        Assert.Equal(HttpStatusCode.NoContent, await admin.Status(HttpMethod.Delete, $"{url}/closing-notice"));

        api.Clock.StoppedAt = DateTimeOffset.UtcNow.AddDays(8);
        Assert.Equal(JsonValueKind.Null, (await admin.Json(url)).GetProperty("closesAt").ValueKind);
        Assert.Equal(HttpStatusCode.BadRequest, await admin.Status(HttpMethod.Delete, url));
        await (await api.NewCustomerClient()).Create("/api/Reservations", new { bookId = book, branchId = branch });
    }

    [Fact]
    public async Task A_closing_branch_takes_on_nothing_new_but_still_sells()
    {
        var (branch, staff) = await NewStaffedBranch();
        var book = await NewStockedBook(staff, copiesForSale: 1, libraryCopies: 1);
        var customer = await api.NewCustomerClient();

        await Announce(branch);

        Assert.Equal(HttpStatusCode.BadRequest,
            await customer.Status(HttpMethod.Post, "/api/Reservations", new { bookId = book, branchId = branch }));
        Assert.Equal(HttpStatusCode.BadRequest, await customer.Status(HttpMethod.Post, "/api/AvailabilityAlert",
            new { bookId = book, branchId = branch }));
        Assert.Equal(HttpStatusCode.BadRequest, await staff.Status(HttpMethod.Post, "/api/Loans",
            new { bookId = book, customerEmail = await customer.Email() }));
        Assert.Equal(HttpStatusCode.BadRequest, await staff.Status(HttpMethod.Post, "/api/RestockRequests",
            new { bookId = book, quantityRequested = 1 }));
        await staff.Create("/api/Sale", new { items = new[] { new { bookId = book, quantity = 1 } } });
    }

    [Fact]
    public async Task What_was_reserved_before_the_notice_is_still_picked_up_and_returned()
    {
        var (branch, staff) = await NewStaffedBranch();
        var book = await NewStockedBook(staff, copiesForSale: 0, libraryCopies: 1);
        var reservation = await (await api.NewCustomerClient())
            .Create("/api/Reservations", new { bookId = book, branchId = branch });

        await Announce(branch);

        var loan = (await staff.Create("/api/Loans", new { reservationId = reservation.Number() })).Number();
        Assert.Equal(HttpStatusCode.OK, await staff.Status(HttpMethod.Post, $"/api/Loans/{loan}/return"));
    }

    [Fact]
    public async Task A_notice_turns_back_the_restocks_that_havent_arrived()
    {
        var admin = await api.Admin();
        var (branch, staff) = await NewStaffedBranch();
        var book = await NewStockedBook(staff, copiesForSale: 0, libraryCopies: 1); // leaves 4 in the warehouse
        await api.TakeCopy(book, branch);
        var customer = await api.NewCustomerClient();
        await customer.Create("/api/AvailabilityAlert", new { bookId = book, branchId = branch });
        var pending = (await staff.Create("/api/RestockRequests", new { bookId = book, quantityRequested = 1 }))
            .Number();
        var onTheWay = (await staff.Create("/api/RestockRequests", new { bookId = book, quantityRequested = 3 }))
            .Number();
        Assert.Equal(HttpStatusCode.OK,
            await admin.Status(HttpMethod.Post, $"/api/RestockRequests/{onTheWay}/approve"));

        await Announce(branch);

        Assert.Equal(Rejected, (await admin.Json($"/api/RestockRequests/{pending}")).Number("status"));
        Assert.Equal(Returned, (await admin.Json($"/api/RestockRequests/{onTheWay}")).Number("status"));
        Assert.Equal(4, (await admin.Json($"/api/Books/{book}")).Number("warehouseStock"));
        Assert.Equal(HttpStatusCode.BadRequest, await staff.Status(HttpMethod.Put, "/api/branches/inventory",
            new { bookId = book, copiesForSale = 3, libraryCopies = 0 }));
        Assert.Empty(await customer.Items("/api/AvailabilityAlert/mine"));
    }

    [Fact]
    public async Task A_removed_books_restocks_are_turned_back_too()
    {
        var admin = await api.Admin();
        var staff = await api.Employee();
        var book = await api.NewBook(warehouseStock: 5);
        var onTheWay = (await staff.Create("/api/RestockRequests", new { bookId = book, quantityRequested = 3 }))
            .Number();
        await admin.Status(HttpMethod.Post, $"/api/RestockRequests/{onTheWay}/approve");

        Assert.Equal(HttpStatusCode.NoContent, await admin.Status(HttpMethod.Delete, $"/api/Books/{book}"));

        Assert.Equal(Returned, (await admin.Json($"/api/RestockRequests/{onTheWay}")).Number("status"));
    }

    [Fact]
    public async Task A_branch_with_a_reservation_waiting_cant_be_removed()
    {
        var admin = await api.Admin();
        var (branch, staff) = await NewStaffedBranch();
        var book = await NewStockedBook(staff, copiesForSale: 0, libraryCopies: 1);
        var reservation = (await (await api.NewCustomerClient())
            .Create("/api/Reservations", new { bookId = book, branchId = branch })).Number();
        await api.GiveClosingNoticeAWeekAgo(branch);

        Assert.Equal(HttpStatusCode.BadRequest, await admin.Status(HttpMethod.Delete, $"/api/Branches/{branch}"));

        Assert.Equal(HttpStatusCode.NoContent,
            await staff.Status(HttpMethod.Delete, $"/api/Reservations/{reservation}/cancel"));
        Assert.Equal(HttpStatusCode.NoContent, await admin.Status(HttpMethod.Delete, $"/api/Branches/{branch}"));
    }

    [Fact]
    public async Task A_book_still_out_from_a_removed_branch_is_the_customers_to_keep()
    {
        var (home, _) = await api.Branches();
        var admin = await api.Admin();
        var homeStaff = await api.Employee();
        var (branch, staff) = await NewStaffedBranch();
        var book = await NewStockedBook(staff, copiesForSale: 0, libraryCopies: 1);
        var customer = await api.NewCustomerClient();
        var loan = (await staff.Create("/api/Loans", new { bookId = book, customerEmail = await customer.Email() }))
            .Number();
        await api.GiveClosingNoticeAWeekAgo(branch);
        var warned = await OnlyLoan(customer);
        Assert.Equal(JsonValueKind.String, warned.GetProperty("branchClosesAt").ValueKind);
        Assert.False(warned.GetProperty("canKeep").GetBoolean());

        Assert.Equal(HttpStatusCode.NoContent, await admin.Status(HttpMethod.Delete, $"/api/Branches/{branch}"));
        api.Clock.StoppedAt = warned.GetProperty("dueDate").GetDateTimeOffset().AddDays(1);

        var kept = await OnlyLoan(customer);
        Assert.True(kept.GetProperty("canKeep").GetBoolean());
        Assert.False(kept.GetProperty("isOverdue").GetBoolean());
        // Neither an overdue loan nor one of the three they may hold, so the same title can be had again.
        await api.Restock(homeStaff, book, copiesForSale: 0, libraryCopies: 1);
        await customer.Create("/api/Reservations", new { bookId = book, branchId = home });
        for (var i = 0; i < 2; i++)
        {
            var other = await NewStockedBook(homeStaff, copiesForSale: 0, libraryCopies: 1);
            await customer.Create("/api/Reservations", new { bookId = other, branchId = home });
        }

        // Handing it in is still possible, and costs nothing however late it is.
        Assert.Equal(HttpStatusCode.OK, await homeStaff.Status(HttpMethod.Post, $"/api/Loans/{loan}/return"));
        var me = (await customer.Json("/api/Account/me")).Number();
        Assert.Empty(await customer.Items($"/api/penalty-points/{me}"));
    }

    [Fact]
    public async Task A_pickup_cant_be_undone_once_its_branch_is_removed()
    {
        var (branch, staff) = await NewStaffedBranch();
        var book = await NewStockedBook(staff, copiesForSale: 0, libraryCopies: 1);
        var customer = await api.NewCustomerClient();
        var reservation = (await customer.Create("/api/Reservations", new { bookId = book, branchId = branch }))
            .Number();
        var loan = (await staff.Create("/api/Loans", new { reservationId = reservation })).Number();
        await api.GiveClosingNoticeAWeekAgo(branch);
        await (await api.Admin()).Status(HttpMethod.Delete, $"/api/Branches/{branch}");

        // It would wait again at a branch that is gone, run out, and cost a penalty point.
        Assert.Equal(HttpStatusCode.BadRequest, await staff.Status(HttpMethod.Delete, $"/api/Loans/{loan}"));

        Assert.True((await OnlyLoan(customer)).GetProperty("canKeep").GetBoolean());
    }

    [Fact]
    public async Task A_notice_withdrawn_while_the_branch_is_being_removed_keeps_it()
    {
        var admin = await api.Admin();
        var branch = await api.NewBranch();
        await api.GiveClosingNoticeAWeekAgo(branch);

        var removal = await api.SendDuring(
            $"""UPDATE "Branches" SET "ClosingAnnouncedAt" = NULL WHERE "Id" = {branch}""",
            () => admin.Status(HttpMethod.Delete, $"/api/Branches/{branch}"));

        Assert.Equal(HttpStatusCode.BadRequest, removal);
        await admin.Json($"/api/Branches/{branch}");
    }

    [Fact]
    public async Task What_is_asked_while_the_notice_is_being_given_is_refused_too()
    {
        var (branch, staff) = await NewStaffedBranch();
        var book = await NewStockedBook(staff, copiesForSale: 0, libraryCopies: 1);
        var customer = await api.NewCustomerClient();
        var email = await customer.Email();

        var answers = await api.SendDuring(
            $"""UPDATE "Branches" SET "ClosingAnnouncedAt" = now() WHERE "Id" = {branch}""",
            () => Task.WhenAll(
                customer.Status(HttpMethod.Post, "/api/Reservations", new { bookId = book, branchId = branch }),
                customer.Status(HttpMethod.Post, "/api/AvailabilityAlert", new { bookId = book, branchId = branch }),
                staff.Status(HttpMethod.Post, "/api/Loans", new { bookId = book, customerEmail = email }),
                staff.Status(HttpMethod.Post, "/api/RestockRequests", new { bookId = book, quantityRequested = 1 })));

        Assert.All(answers, answer => Assert.Equal(HttpStatusCode.BadRequest, answer));
    }

    // Only a row removed by earlier code can be removed without a notice.
    [Fact]
    public async Task A_removed_branch_takes_on_nothing_even_without_a_notice()
    {
        var (branch, staff) = await NewStaffedBranch();
        var book = await api.NewBook(warehouseStock: 5);
        await api.RunSql($"""UPDATE "Branches" SET "IsRemoved" = TRUE WHERE "Id" = {branch}""");

        Assert.Equal(HttpStatusCode.BadRequest, await staff.Status(HttpMethod.Post, "/api/RestockRequests",
            new { bookId = book, quantityRequested = 1 }));
    }

    private static DateTimeOffset ClosesAt(JsonElement branch) => branch.GetProperty("closesAt").GetDateTimeOffset();

    private static async Task<JsonElement> OnlyLoan(HttpClient customer) =>
        Assert.Single(await customer.Items("/api/Loans/mine"));

    private async Task Announce(int branch) =>
        await (await api.Admin()).Create($"/api/Branches/{branch}/closing-notice", new { });

    private async Task<(int Branch, HttpClient Staff)> NewStaffedBranch()
    {
        var branch = await api.NewBranch();
        return (branch, (await api.NewEmployee(branch)).App);
    }

    private async Task<int> NewStockedBook(HttpClient staff, int copiesForSale, int libraryCopies)
    {
        var book = await api.NewBook(warehouseStock: 5);
        await api.Restock(staff, book, copiesForSale, libraryCopies);
        return book;
    }
}
