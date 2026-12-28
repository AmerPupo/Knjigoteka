using System.Net;
using System.Text.Json;
using Knjigoteka.Model.Entities;
using Npgsql;

namespace Knjigoteka.Tests;

/// <summary>Stock can always be trusted: every change is saved with what caused it, or not at all.</summary>
[Collection(ApiCollection.Name)]
public class StockTests(ApiFixture api)
{
    [Theory]
    [InlineData("Books", "WarehouseStock")]
    [InlineData("BookBranches", "CopiesForSale")]
    [InlineData("BookBranches", "LibraryCopies")]
    public async Task The_database_itself_refuses_negative_stock(string table, string column)
    {
        var refused = await Assert.ThrowsAsync<PostgresException>(
            () => api.RunSql($"""UPDATE "{table}" SET "{column}" = -1"""));

        Assert.Equal(PostgresErrorCodes.CheckViolation, refused.SqlState);
    }

    [Fact]
    public async Task A_book_with_a_negative_warehouse_stock_is_refused_with_a_reason()
    {
        var admin = await api.Admin();
        var id = await api.NewBook(warehouseStock: 1);
        var book = (await admin.Json($"/api/Books/{id}")).Deserialize<Dictionary<string, object>>()!;
        book["bookImage"] = "";
        book["warehouseStock"] = -1;

        Assert.Equal(HttpStatusCode.BadRequest, await admin.Status(HttpMethod.Post, "/api/Books", book));
        Assert.Equal(HttpStatusCode.BadRequest, await admin.Status(HttpMethod.Put, $"/api/Books/{id}", book));
        Assert.Equal(1, await InWarehouse(admin, id));
    }

    [Fact]
    public async Task Approval_is_refused_when_the_warehouse_no_longer_has_enough_copies()
    {
        var admin = await api.Admin();
        var employee = await api.Employee();
        var book = await api.NewBook(warehouseStock: 3);
        var first = await Request(employee, book, 2);
        var second = await Request(employee, book, 2);
        Assert.Equal(HttpStatusCode.OK, await Approve(admin, first));

        var refused = await admin.PostAsync($"/api/RestockRequests/{second}/approve", null);

        Assert.Equal(HttpStatusCode.BadRequest, refused.StatusCode);
        Assert.Contains("central warehouse", await refused.Content.ReadAsStringAsync());
        Assert.Equal(1, await InWarehouse(admin, book));
        Assert.Equal(HttpStatusCode.OK, await Reject(admin, second)); // it is still pending
    }

    [Fact]
    public async Task Two_approvals_at_the_same_moment_never_take_more_than_the_warehouse_has()
    {
        var admin = await api.Admin();
        var employee = await api.Employee();

        for (var round = 0; round < ApiCalls.RaceRounds; round++)
        {
            var book = await api.NewBook(warehouseStock: 3);
            var requests = new[] { await Request(employee, book, 2), await Request(employee, book, 2) };

            var statuses = await Task.WhenAll(requests.Select(id => Approve(admin, id)));

            Assert.Equal([HttpStatusCode.OK, HttpStatusCode.BadRequest], statuses.Order());
            Assert.Equal(1, await InWarehouse(admin, book));
        }
    }

    [Theory]
    [InlineData("reject")]
    [InlineData("cancel")]
    public async Task An_approval_and_a_reject_or_cancel_at_the_same_moment_dont_both_happen(string rival)
    {
        var admin = await api.Admin();
        var employee = await api.Employee();

        for (var round = 0; round < ApiCalls.RaceRounds; round++)
        {
            var book = await api.NewBook(warehouseStock: 3);
            var request = await Request(employee, book, 2);

            var approval = Approve(admin, request);
            var other = rival == "reject"
                ? Reject(admin, request)
                : employee.Status(HttpMethod.Delete, $"/api/RestockRequests/{request}");
            await Task.WhenAll(approval, other);

            var approved = await approval == HttpStatusCode.OK;
            Assert.NotEqual(approved, await other is HttpStatusCode.OK or HttpStatusCode.NoContent);
            Assert.Equal(approved ? 1 : 3, await InWarehouse(admin, book));
        }
    }

    [Fact]
    public async Task Received_copies_are_split_between_sale_and_lending()
    {
        var (home, _) = await api.Branches();
        var employee = await api.Employee();
        var book = await api.NewBook(warehouseStock: 7);

        await api.Restock(employee, book, copiesForSale: 3, libraryCopies: 2); // the branch's first copies
        Assert.Equal((3, 2), await employee.Stock(home, book));

        await api.Restock(employee, book, copiesForSale: 1, libraryCopies: 1); // added to what is there
        Assert.Equal((4, 3), await employee.Stock(home, book));
    }

    [Fact]
    public async Task A_split_with_a_negative_number_is_refused()
    {
        var (home, _) = await api.Branches();
        var admin = await api.Admin();
        var employee = await api.Employee();
        var book = await api.NewBook(warehouseStock: 4);
        await api.Restock(employee, book, copiesForSale: 0, libraryCopies: 2);
        await Approve(admin, await Request(employee, book, 2));

        var status = await Receive(employee, book, copiesForSale: 2, libraryCopies: -1);

        Assert.Equal(HttpStatusCode.BadRequest, status);
        Assert.Equal((0, 2), await employee.Stock(home, book));
    }

    [Fact]
    public async Task Two_receipts_at_the_same_moment_add_the_copies_once()
    {
        var (home, _) = await api.Branches();
        var admin = await api.Admin();
        var first = await api.Employee();
        var second = (await api.NewEmployee(home)).App;

        for (var round = 0; round < ApiCalls.RaceRounds; round++)
        {
            var book = await api.NewBook(warehouseStock: 3);
            await api.Restock(first, book, copiesForSale: 1);
            await Approve(admin, await Request(first, book, 2));

            var statuses = await Task.WhenAll(new[] { first, second }
                .Select(app => Receive(app, book, copiesForSale: 1, libraryCopies: 1)));

            Assert.Equal([HttpStatusCode.OK, HttpStatusCode.BadRequest], statuses.Order());
            Assert.Equal((2, 1), await first.Stock(home, book));
        }
    }

    [Fact]
    public async Task An_employee_sees_their_pending_request_and_cancels_it()
    {
        var employee = await api.Employee();
        var request = await Request(employee, await api.NewBook(warehouseStock: 1), 1);

        var listed = Assert.Single(await employee.Items("/api/RestockRequests/bybranch"), r => r.Number() == request);
        Assert.Equal((int)RestockRequestStatus.Pending, listed.Number("status"));

        Assert.Equal(HttpStatusCode.NoContent,
            await employee.Status(HttpMethod.Delete, $"/api/RestockRequests/{request}"));
        Assert.DoesNotContain(await employee.Items("/api/RestockRequests/bybranch"), r => r.Number() == request);
    }

    [Fact]
    public async Task A_walk_in_loan_and_a_reservation_at_the_same_moment_dont_both_get_the_last_copy()
    {
        var (home, _) = await api.Branches();
        var employee = await api.Employee();

        for (var round = 0; round < ApiCalls.RaceRounds; round++)
        {
            var book = await LibraryBook(copies: 1);
            var customer = await api.NewCustomerClient();
            var walkIn = await CustomerId(await api.NewCustomerClient());

            var statuses = await Task.WhenAll(
                employee.Status(HttpMethod.Post, "/api/Loans", new { bookId = book, customerId = walkIn }),
                customer.Status(HttpMethod.Post, "/api/Reservations", new { bookId = book, branchId = home }));

            Assert.Equal([HttpStatusCode.OK, HttpStatusCode.BadRequest], statuses.Order());
            Assert.Equal((0, 0), await employee.Stock(home, book));
        }
    }

    [Fact]
    public async Task A_return_and_a_reservation_at_the_same_moment_are_both_counted()
    {
        var (home, _) = await api.Branches();
        var employee = await api.Employee();

        for (var round = 0; round < ApiCalls.RaceRounds; round++)
        {
            var book = await LibraryBook(copies: 2);
            var loan = await Lend(employee, book, await CustomerId(await api.NewCustomerClient()));
            var customer = await api.NewCustomerClient();

            var statuses = await Task.WhenAll(
                employee.Status(HttpMethod.Post, $"/api/Loans/{loan}/return"),
                customer.Status(HttpMethod.Post, "/api/Reservations", new { bookId = book, branchId = home }));

            Assert.Equal([HttpStatusCode.OK, HttpStatusCode.OK], statuses);
            Assert.Equal((0, 1), await employee.Stock(home, book));
        }
    }

    [Theory]
    [InlineData("return")]
    [InlineData("undo")]
    public async Task A_loan_returned_while_it_is_returned_or_undone_gives_back_one_copy(string rival)
    {
        var (home, _) = await api.Branches();
        var employee = await api.Employee();

        for (var round = 0; round < ApiCalls.RaceRounds; round++)
        {
            var book = await LibraryBook(copies: 1);
            var loan = await Lend(employee, book, await CustomerId(await api.NewCustomerClient()));

            var back = employee.Status(HttpMethod.Post, $"/api/Loans/{loan}/return");
            var other = rival == "return"
                ? employee.Status(HttpMethod.Post, $"/api/Loans/{loan}/return")
                : employee.Status(HttpMethod.Delete, $"/api/Loans/{loan}");
            await Task.WhenAll(back, other);

            Assert.Equal((0, 1), await employee.Stock(home, book));
        }
    }

    [Fact]
    public async Task A_reservation_picked_up_twice_at_the_same_moment_becomes_one_loan()
    {
        var (home, _) = await api.Branches();
        var employee = await api.Employee();

        for (var round = 0; round < ApiCalls.RaceRounds; round++)
        {
            var book = await LibraryBook(copies: 1);
            var customer = await api.NewCustomerClient();
            var reservation = await customer.Create("/api/Reservations", new { bookId = book, branchId = home });
            var pickUp = new { bookId = book, customerId = await CustomerId(customer), reservationId = reservation.Number() };

            var statuses = await Task.WhenAll(
                employee.Status(HttpMethod.Post, "/api/Loans", pickUp),
                employee.Status(HttpMethod.Post, "/api/Loans", pickUp));

            Assert.Equal([HttpStatusCode.OK, HttpStatusCode.BadRequest], statuses.Order());
            Assert.Single(await customer.Items("/api/Loans/mine"));
        }
    }

    /// <summary>A book of its own with this many library copies at the employee's branch.</summary>
    private async Task<int> LibraryBook(int copies)
    {
        var book = await api.NewBook(warehouseStock: copies);
        await api.Restock(await api.Employee(), book, copiesForSale: 0, libraryCopies: copies);
        return book;
    }

    private static async Task<int> Lend(HttpClient employee, int bookId, int customerId) =>
        (await employee.Create("/api/Loans", new { bookId, customerId })).Number();

    private static async Task<int> CustomerId(HttpClient customer) => (await customer.Json("/api/Account/me")).Number();

    private static Task<HttpStatusCode> Receive(HttpClient employee, int bookId, int copiesForSale, int libraryCopies) =>
        employee.Status(HttpMethod.Put, "/api/branches/inventory", new { bookId, copiesForSale, libraryCopies });

    private static async Task<int> Request(HttpClient employee, int bookId, int quantityRequested) =>
        (await employee.Create("/api/RestockRequests", new { bookId, quantityRequested })).Number();

    private static Task<HttpStatusCode> Approve(HttpClient admin, int request) =>
        admin.Status(HttpMethod.Post, $"/api/RestockRequests/{request}/approve");

    private static Task<HttpStatusCode> Reject(HttpClient admin, int request) =>
        admin.Status(HttpMethod.Post, $"/api/RestockRequests/{request}/reject");

    private static async Task<int> InWarehouse(HttpClient app, int bookId) =>
        (await app.Json($"/api/Books/{bookId}")).Number("warehouseStock");
}
