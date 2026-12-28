using System.Net;
using System.Net.Http.Json;

namespace Knjigoteka.Tests;

[Collection(ApiCollection.Name)]
public class SaleTests(ApiFixture api)
{
    [Fact]
    public async Task If_one_book_cant_be_sold_nothing_is_saved_and_no_stock_changes()
    {
        var (home, _) = await api.Branches();
        var employee = await api.Employee();
        var plenty = await api.NewBook(warehouseStock: 5);
        var scarce = await api.NewBook(warehouseStock: 5);
        await api.Restock(employee, plenty, copiesForSale: 2);
        await api.Restock(employee, scarce, copiesForSale: 1);
        var salesBefore = (await employee.Items("/api/Sale")).Count;

        var status = await employee.Status(HttpMethod.Post, "/api/Sale",
            Sale((plenty, 1), (scarce, 2)));

        Assert.Equal(HttpStatusCode.BadRequest, status);
        Assert.Equal(2, (await employee.Stock(home, plenty)).ForSale);
        Assert.Equal(1, (await employee.Stock(home, scarce)).ForSale);
        Assert.Equal(salesBefore, (await employee.Items("/api/Sale")).Count);
    }

    [Fact]
    public async Task When_two_employees_sell_the_last_copy_at_the_same_moment_one_sale_succeeds()
    {
        var (home, _) = await api.Branches();
        var first = await api.Employee();
        var second = (await api.NewEmployee(home)).App;

        for (var round = 0; round < ApiCalls.RaceRounds; round++)
        {
            var book = await api.NewBook(warehouseStock: 1);
            await api.Restock(first, book, copiesForSale: 1);

            var statuses = await Task.WhenAll(new[] { first, second }
                .Select(app => app.Status(HttpMethod.Post, "/api/Sale", Sale((book, 1)))));

            Assert.Equal([HttpStatusCode.OK, HttpStatusCode.BadRequest], statuses.Order());
            Assert.Equal(0, (await first.Stock(home, book)).ForSale);
        }
    }

    [Fact]
    public async Task A_sale_stays_with_its_branch_when_the_employee_moves()
    {
        var (home, away) = await api.Branches();
        var admin = await api.Admin();
        var employee = await api.NewEmployee(home);
        var book = await api.NewBook(warehouseStock: 1);
        await api.Restock(employee.App, book, copiesForSale: 1);
        var sale = (await employee.App.Create("/api/Sale", Sale((book, 1)))).Number();
        var soldAtHome = await SoldAt(admin, home);
        var soldAway = await SoldAt(admin, away);

        (await admin.PutAsJsonAsync($"/api/Employee/{employee.EmployeeId}", new { branchId = away }))
            .EnsureSuccessStatusCode();

        var listed = Assert.Single(await admin.Items($"/api/Sale?branchId={home}"), s => s.Number() == sale);
        Assert.Equal(home, listed.Number("branchId"));
        Assert.DoesNotContain(await admin.Items($"/api/Sale?branchId={away}"), s => s.Number() == sale);
        Assert.Equal(soldAtHome, await SoldAt(admin, home));
        Assert.Equal(soldAway, await SoldAt(admin, away));
    }

    [Fact]
    public async Task Deleting_a_branch_does_not_delete_its_sales()
    {
        var admin = await api.Admin();
        var cityId = (await admin.Items("/api/City"))[0].Number();
        var branch = (await admin.Create("/api/Branches", new
        {
            name = $"Branch {Guid.NewGuid():N}", cityId, address = "Test 1", phoneNumber = "035-000-000",
        })).Number();
        var employee = await api.NewEmployee(branch);
        var book = await api.NewBook(warehouseStock: 1);
        await api.Restock(employee.App, book, copiesForSale: 1);
        var sale = (await employee.App.Create("/api/Sale", Sale((book, 1)))).Number();

        var status = await admin.Status(HttpMethod.Delete, $"/api/Branches/{branch}");

        Assert.NotEqual(HttpStatusCode.NoContent, status);
        Assert.Contains(await admin.Items($"/api/Sale?branchId={branch}"), s => s.Number() == sale);
    }

    private static async Task<int> SoldAt(HttpClient admin, int branchId) =>
        (await admin.Create($"/api/Branches/{branchId}/report", new { })).Number("totalSold");

    private static object Sale(params (int BookId, int Quantity)[] items) =>
        new { items = items.Select(i => new { bookId = i.BookId, quantity = i.Quantity }) };
}
