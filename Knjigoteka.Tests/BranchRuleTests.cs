using System.Net;

namespace Knjigoteka.Tests;

/// <summary>An employee acts only for their own branch, and as themselves.</summary>
[Collection(ApiCollection.Name)]
public class BranchRuleTests(ApiFixture api)
{
    [Fact]
    public async Task A_sale_is_recorded_under_the_employee_who_is_logged_in()
    {
        var (home, away) = await api.Branches();
        var someoneElse = await api.NewEmployee(away);
        var employee = await api.Employee();

        var sale = await employee.Create("/api/Sale",
            new { employeeId = someoneElse.AccountId, items = new[] { new { bookId = await BookId(0), quantity = 1 } } });

        Assert.Equal(home, sale.Number("branchId"));
    }

    [Fact]
    public async Task An_employee_sees_only_their_own_branchs_sales()
    {
        var (home, away) = await api.Branches();
        await (await api.Employee()).Create("/api/Sale",
            new { items = new[] { new { bookId = await BookId(0), quantity = 1 } } });
        var visitor = (await api.NewEmployee(away)).App;

        Assert.Empty(await visitor.Items("/api/Sale"));
        Assert.Empty(await visitor.Items($"/api/Sale?branchId={home}"));
        Assert.NotEmpty(await (await api.Admin()).Items($"/api/Sale?branchId={home}"));
    }

    [Fact]
    public async Task Another_branchs_loans_are_out_of_reach()
    {
        var (home, away) = await api.Branches();
        var employee = await api.Employee();
        var visitor = (await api.NewEmployee(away)).App;
        var app = await api.NewCustomerClient();
        var customer = await app.Json("/api/Account/me");

        // The branch named in the request is ignored.
        var loan = await employee.Create("/api/Loans",
            new { bookId = await BookId(1), customerEmail = await app.Email(), branchId = away });
        var url = $"/api/Loans/{loan.Number()}";

        Assert.Equal(home, loan.Number("branchId"));
        Assert.Equal(HttpStatusCode.NotFound, await visitor.Status(HttpMethod.Post, $"{url}/return"));
        Assert.Equal(HttpStatusCode.NotFound, await visitor.Status(HttpMethod.Delete, url));
        Assert.DoesNotContain(await visitor.Items($"/api/Loans/branch/{home}"), l => l.Number() == loan.Number());
        Assert.Empty(await visitor.Items($"/api/Loans/customer/{customer.Number()}"));

        Assert.Equal(HttpStatusCode.OK, await employee.Status(HttpMethod.Post, $"{url}/return"));
    }

    [Fact]
    public async Task Another_branchs_reservations_are_out_of_reach()
    {
        var (home, away) = await api.Branches();
        var employee = await api.Employee();
        var visitor = (await api.NewEmployee(away)).App;
        var reservation = await (await api.NewCustomerClient()).Create("/api/Reservations",
            new { bookId = await BookId(0), branchId = home });
        var url = $"/api/Reservations/{reservation.Number()}";

        Assert.DoesNotContain(await visitor.Items($"/api/Reservations?branchId={home}&pageSize=1000"),
            r => r.Number("branchId") == home);
        Assert.Equal(HttpStatusCode.NotFound, await visitor.Status(HttpMethod.Get, url));
        Assert.Equal(HttpStatusCode.NotFound, await visitor.Status(HttpMethod.Delete, $"{url}/cancel"));

        Assert.Contains(await employee.Items("/api/Reservations?pageSize=1000"), r => r.Number() == reservation.Number());
        Assert.Equal(HttpStatusCode.NoContent, await employee.Status(HttpMethod.Delete, $"{url}/cancel"));
    }

    [Fact]
    public async Task Received_copies_go_to_the_employees_own_branch()
    {
        var (home, away) = await api.Branches();
        var employee = await api.Employee();
        var visitor = (await api.NewEmployee(away)).App;
        var bookId = await BookId(4);
        var request = await employee.Create("/api/RestockRequests", new { bookId, quantityRequested = 2 });
        Assert.Equal(HttpStatusCode.OK, await (await api.Admin())
            .Status(HttpMethod.Post, $"/api/RestockRequests/{request.Number()}/approve"));
        var received = new { bookId, copiesForSale = 1, libraryCopies = 1 };

        // Naming the other branch changes nothing: nothing is on its way to the visitor's own.
        Assert.Equal(HttpStatusCode.BadRequest,
            await visitor.Status(HttpMethod.Put, $"/api/branches/inventory?branchId={home}", received));
        Assert.Equal(HttpStatusCode.OK, await employee.Status(HttpMethod.Put, "/api/branches/inventory", received));
    }

    [Fact]
    public async Task A_restock_request_is_cancelled_only_by_the_employee_who_sent_it()
    {
        var (home, away) = await api.Branches();
        var employee = await api.Employee();
        var colleague = (await api.NewEmployee(home)).App;
        var visitor = (await api.NewEmployee(away)).App;
        var request = await employee.Create("/api/RestockRequests",
            new { bookId = await BookId(4), quantityRequested = 1 });
        var url = $"/api/RestockRequests/{request.Number()}";

        Assert.Equal(HttpStatusCode.NotFound, await colleague.Status(HttpMethod.Delete, url));
        Assert.Equal(HttpStatusCode.NotFound, await visitor.Status(HttpMethod.Delete, url));
        Assert.Equal(HttpStatusCode.NoContent, await employee.Status(HttpMethod.Delete, url));
    }

    [Fact]
    public async Task An_employees_lists_show_no_email_addresses()
    {
        var (home, _) = await api.Branches();
        var employee = await api.Employee();

        foreach (var url in new[]
        {
            "/api/Customers", "/api/Reservations", $"/api/Loans/branch/{home}", "/api/Sale",
            "/api/RestockRequests/bybranch",
        })
            Assert.DoesNotContain("@", await employee.GetStringAsync(url));
    }

    [Fact]
    public async Task An_employee_finds_a_customer_only_by_the_exact_email()
    {
        var email = $"walkin-{Guid.NewGuid():N}@example.com";
        var customer = api.NewClient();
        (await ApiFixture.Register(customer, email)).EnsureSuccessStatusCode();
        await ApiFixture.LogIn(customer, email);
        var id = (await customer.Json("/api/Account/me")).Number();
        var employee = await api.Employee();

        Assert.Empty(await employee.Items("/api/Customers?fts=walkin"));
        Assert.Empty(await employee.Items("/api/Customers?email=walkin"));

        var found = Assert.Single(await employee.Items($"/api/Customers?email={email.ToUpperInvariant()}"));
        Assert.Equal(id, found.Number());
        Assert.DoesNotContain("@", found.ToString());
        Assert.Null(found.GetProperty("role").GetString()); // nor who is staff

        var listed = Assert.Single(await (await api.Admin()).Items($"/api/Customers?fts={email}"));
        Assert.Equal(email, listed.GetProperty("email").GetString());
    }

    [Fact]
    public async Task An_employee_shops_like_a_customer_at_any_branch()
    {
        var (_, away) = await api.Branches();
        var employee = await api.Employee();

        var reservation = await employee.Create("/api/Reservations", new { bookId = await BookId(2), branchId = away });

        Assert.Contains(await employee.Items("/api/Reservations?pageSize=1000"), r => r.Number() == reservation.Number());
        Assert.Equal(HttpStatusCode.NoContent,
            await employee.Status(HttpMethod.Delete, $"/api/Reservations/{reservation.Number()}/cancel"));
    }

    [Fact]
    public async Task An_account_is_an_employee_of_one_branch_at_a_time()
    {
        var (home, away) = await api.Branches();
        var employee = await api.NewEmployee(home);

        var again = await (await api.Admin()).Status(HttpMethod.Post, "/api/Employee",
            new { accountId = employee.AccountId, branchId = away });

        Assert.NotEqual(HttpStatusCode.OK, again);
        Assert.Equal(home, (await employee.App.Json("/api/Account/me")).Number("branchId"));
    }

    private async Task<int> BookId(int position) => (await (await api.Admin()).Items("/api/Books"))[position].Number();
}
