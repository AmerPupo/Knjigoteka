using System.Net;
using System.Net.Http.Json;
using System.Text.Json;

namespace Knjigoteka.Tests;

/// <summary>Managing branches, and what stays behind when the admin removes one.</summary>
[Collection(ApiCollection.Name)]
public class BranchTests(ApiFixture api) : IDisposable
{
    // The clock is shared with every other test, so a test that stops it starts it again.
    public void Dispose() => api.Clock.StoppedAt = null;

    [Fact]
    public async Task An_admin_adds_and_edits_a_branch_with_its_address_phone_and_opening_hours()
    {
        var admin = await api.Admin();
        var request = await BranchRequest();
        var url = $"/api/Branches/{(await admin.Create("/api/Branches", request)).Number()}";

        var otherCity = (await admin.Create("/api/City", new { name = $"City {Guid.NewGuid():N}" })).Number();
        request["cityId"] = otherCity;
        request["address"] = "Moved 2";
        request["phoneNumber"] = "036-222-333";
        request["openingTime"] = "09:30:00";
        (await admin.PutAsJsonAsync(url, request)).EnsureSuccessStatusCode();

        var branch = await admin.Json(url);
        Assert.Equal(otherCity, branch.Number("cityId"));
        Assert.StartsWith("City ", branch.GetProperty("cityName").GetString());
        Assert.Equal("Moved 2", branch.GetProperty("address").GetString());
        Assert.Equal("036-222-333", branch.GetProperty("phoneNumber").GetString());
        Assert.Equal("09:30:00", branch.GetProperty("openingTime").GetString());
        Assert.Equal("20:00:00", branch.GetProperty("closingTime").GetString());
    }

    [Theory]
    [InlineData("name", "")]
    [InlineData("address", "")]
    [InlineData("phoneNumber", "")]
    [InlineData("phoneNumber", "call us")]
    [InlineData("openingTime", null)] // no hours at all
    [InlineData("closingTime", "07:00:00")] // closes before it opens
    [InlineData("cityId", 999999)]
    public async Task A_branch_with_wrong_details_is_refused(string field, object? value)
    {
        var admin = await api.Admin();
        var request = await BranchRequest();
        var url = $"/api/Branches/{(await admin.Create("/api/Branches", request)).Number()}";
        request[field] = value;
        if (value == null)
        {
            request.Remove("openingTime");
            request.Remove("closingTime");
        }

        Assert.Equal(HttpStatusCode.BadRequest, await admin.Status(HttpMethod.Post, "/api/Branches", request));
        Assert.Equal(HttpStatusCode.BadRequest, await admin.Status(HttpMethod.Put, url, request));
    }

    [Fact]
    public async Task A_removed_branch_cant_be_found()
    {
        var admin = await api.Admin();
        var (branch, staff) = await NewStaffedBranch();
        var book = await NewStockedBook(staff, copiesForSale: 1, libraryCopies: 1);

        await Remove(branch);

        var customer = await api.NewCustomerClient();
        Assert.DoesNotContain(await admin.Items("/api/Branches?pageSize=1000"), b => b.Number() == branch);
        Assert.Equal(HttpStatusCode.NotFound, await admin.Status(HttpMethod.Get, $"/api/Branches/{branch}"));
        Assert.Equal(HttpStatusCode.NotFound,
            await admin.Status(HttpMethod.Put, $"/api/Branches/{branch}", await BranchRequest()));
        Assert.Equal(HttpStatusCode.NotFound, await admin.Status(HttpMethod.Delete, $"/api/Branches/{branch}"));
        Assert.Empty(await customer.Items($"/api/branches/inventory/availability/{book}"));
        Assert.Empty(await customer.Items($"/api/branches/inventory?branchId={branch}"));
    }

    [Fact]
    public async Task At_a_removed_branch_nothing_new_can_be_started()
    {
        var (home, _) = await api.Branches();
        var admin = await api.Admin();
        var (branch, staff) = await NewStaffedBranch();
        var book = await NewStockedBook(staff, copiesForSale: 1, libraryCopies: 1);
        var customer = await api.NewCustomerClient();
        var mover = await api.NewEmployee(home);

        await Remove(branch);

        Assert.Equal(HttpStatusCode.BadRequest,
            await customer.Status(HttpMethod.Post, "/api/Reservations", new { bookId = book, branchId = branch }));
        Assert.Equal(HttpStatusCode.BadRequest, await customer.Status(HttpMethod.Post, "/api/AvailabilityAlert",
            new { bookId = book, branchId = branch }));
        Assert.Equal(HttpStatusCode.BadRequest, await staff.Status(HttpMethod.Post, "/api/Loans",
            new { bookId = book, customerEmail = await customer.Email() }));
        Assert.Equal(HttpStatusCode.BadRequest, await staff.Status(HttpMethod.Post, "/api/Sale",
            new { items = new[] { new { bookId = book, quantity = 1 } } }));
        Assert.Equal(HttpStatusCode.BadRequest, await staff.Status(HttpMethod.Post, "/api/RestockRequests",
            new { bookId = book, quantityRequested = 1 }));
        Assert.Equal(HttpStatusCode.BadRequest, await admin.Status(HttpMethod.Post, "/api/Employee",
            new { accountId = (await customer.Json("/api/Account/me")).Number(), branchId = branch }));
        Assert.Equal(HttpStatusCode.BadRequest,
            await admin.Status(HttpMethod.Put, $"/api/Employee/{mover.EmployeeId}", new { branchId = branch }));
    }

    [Fact]
    public async Task A_removed_branch_leaves_alerts_and_pending_restock_requests()
    {
        var (branch, staff) = await NewStaffedBranch();
        var book = await NewStockedBook(staff, copiesForSale: 0, libraryCopies: 1);
        var pending = (await staff.Create("/api/RestockRequests", new { bookId = book, quantityRequested = 1 }))
            .Number();
        var customer = await api.NewCustomerClient();
        await customer.Create("/api/AvailabilityAlert", new { bookId = book, branchId = branch });

        await Remove(branch);

        Assert.Empty(await customer.Items("/api/AvailabilityAlert/mine"));
        var rejected = await (await api.Admin()).Json($"/api/RestockRequests/{pending}");
        Assert.Equal(3, rejected.Number("status")); // Rejected
    }

    [Fact]
    public async Task A_removed_branchs_past_stays_and_its_loans_can_still_be_returned()
    {
        var admin = await api.Admin();
        var (branch, staff) = await NewStaffedBranch();
        var book = await NewStockedBook(staff, copiesForSale: 1, libraryCopies: 1);
        var borrower = await api.NewCustomerClient();
        var loan = (await staff.Create("/api/Loans", new { bookId = book, customerEmail = await borrower.Email() }))
            .Number();
        var sale = (await staff.Create("/api/Sale", new { items = new[] { new { bookId = book, quantity = 1 } } }))
            .Number();

        await Remove(branch);

        Assert.Contains(await admin.Items($"/api/Sale?branchId={branch}"), s => s.Number() == sale);
        Assert.Equal(1, (await admin.Create($"/api/Branches/{branch}/report", new { })).Number("totalSold"));
        Assert.Single(await borrower.Items("/api/Loans/mine"));
        Assert.Equal(HttpStatusCode.OK, await staff.Status(HttpMethod.Post, $"/api/Loans/{loan}/return"));
    }

    [Fact]
    public async Task A_removed_branchs_loan_can_be_returned_at_any_branch()
    {
        var (branch, staff) = await NewStaffedBranch();
        var book = await NewStockedBook(staff, copiesForSale: 0, libraryCopies: 1);
        var borrower = await api.NewCustomerClient();
        var borrowerId = (await borrower.Json("/api/Account/me")).Number();
        var loan = (await staff.Create("/api/Loans", new { bookId = book, customerEmail = await borrower.Email() }))
            .Number();
        var elsewhere = await api.Employee();
        Assert.Equal(HttpStatusCode.NotFound, await elsewhere.Status(HttpMethod.Post, $"/api/Loans/{loan}/return"));

        await Remove(branch);

        Assert.Equal(loan, Assert.Single(await elsewhere.Items($"/api/Loans/customer/{borrowerId}")).Number());
        Assert.Equal(HttpStatusCode.OK, await elsewhere.Status(HttpMethod.Post, $"/api/Loans/{loan}/return"));
        Assert.Equal(HttpStatusCode.BadRequest,
            await elsewhere.Status(HttpMethod.Post, $"/api/Loans/{loan}/return"));
        Assert.Empty(await elsewhere.Items($"/api/Loans/customer/{borrowerId}"));
    }

    [Fact]
    public async Task A_hold_that_runs_out_at_a_removed_branch_costs_no_penalty_point()
    {
        var (branch, staff) = await NewStaffedBranch();
        var book = await NewStockedBook(staff, copiesForSale: 0, libraryCopies: 1);
        var customer = await api.NewCustomerClient();
        var reservation = await customer.Create("/api/Reservations", new { bookId = book, branchId = branch });

        await Remove(branch);
        api.Clock.StoppedAt = Deadline(reservation);

        Assert.Empty(await PenaltyPoints(customer));
        Assert.Equal("Expired",
            (await customer.Json($"/api/Reservations/{reservation.Number()}")).GetProperty("status").GetString());
    }

    [Fact]
    public async Task A_hold_that_ran_out_before_the_branch_was_removed_still_costs_a_point()
    {
        var (branch, staff) = await NewStaffedBranch();
        var book = await NewStockedBook(staff, copiesForSale: 0, libraryCopies: 1);
        var customer = await api.NewCustomerClient();
        var reservation = await customer.Create("/api/Reservations", new { bookId = book, branchId = branch });

        api.Clock.StoppedAt = Deadline(reservation); // nobody has looked since
        await Remove(branch);

        Assert.Single(await PenaltyPoints(customer));
    }

    private static DateTimeOffset Deadline(JsonElement reservation) =>
        reservation.GetProperty("pickupDeadline").GetDateTimeOffset();

    private static async Task<List<JsonElement>> PenaltyPoints(HttpClient customer) =>
        await customer.Items($"/api/penalty-points/{(await customer.Json("/api/Account/me")).Number()}");

    private async Task<Dictionary<string, object?>> BranchRequest() => new()
    {
        ["name"] = $"Branch {Guid.NewGuid():N}",
        ["cityId"] = (await (await api.Admin()).Items("/api/City"))[0].Number(),
        ["address"] = "Test 1",
        ["phoneNumber"] = "035-000-000",
        ["openingTime"] = "08:00:00",
        ["closingTime"] = "20:00:00",
    };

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

    private async Task Remove(int branch) => Assert.Equal(HttpStatusCode.NoContent,
        await (await api.Admin()).Status(HttpMethod.Delete, $"/api/Branches/{branch}"));
}
