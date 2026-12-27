using System.Net;
using System.Net.Http.Json;
using System.Text.Json;

namespace Knjigoteka.Tests;

[Collection(ApiCollection.Name)]
public class OrderTests(ApiFixture api)
{
    [Fact]
    public async Task Customers_ordering_different_books_at_the_same_time_all_succeed()
    {
        var admin = await api.Admin();
        var customers = new List<HttpClient>();
        foreach (var book in await Books(admin))
        {
            await SetWarehouseStock(admin, book, 10);
            customers.Add(await CustomerWithInCart(book));
        }

        await api.GatherDatabaseStatistics();
        var orders = await Task.WhenAll(customers.Select(CheckOut));

        Assert.All(orders, order => Assert.Equal(HttpStatusCode.Created, order.StatusCode));
    }

    [Fact]
    public async Task Only_one_of_two_customers_gets_the_last_copy()
    {
        var admin = await api.Admin();
        var book = (await Books(admin))[0];
        await SetWarehouseStock(admin, book, 1);
        HttpClient[] customers = [await CustomerWithInCart(book), await CustomerWithInCart(book)];

        var orders = await Task.WhenAll(customers.Select(CheckOut));

        Assert.Single(orders, order => order.StatusCode == HttpStatusCode.Created);
        Assert.Equal(0, (await Books(admin))[0].GetProperty("warehouseStock").GetInt32());
    }

    private static async Task<List<JsonElement>> Books(HttpClient client) =>
        (await client.GetFromJsonAsync<JsonElement>("/api/Books")).GetProperty("items").EnumerateArray().ToList();

    private static async Task SetWarehouseStock(HttpClient admin, JsonElement book, int copies)
    {
        var update = book.Deserialize<Dictionary<string, object>>()!;
        update["bookImage"] = "";
        update["warehouseStock"] = copies;
        (await admin.PutAsJsonAsync($"/api/Books/{book.GetProperty("id")}", update)).EnsureSuccessStatusCode();
    }

    private async Task<HttpClient> CustomerWithInCart(JsonElement book)
    {
        var customer = await api.NewCustomerClient();
        (await customer.PostAsJsonAsync("/api/Cart",
            new { bookId = book.GetProperty("id").GetInt32(), quantity = 1 })).EnsureSuccessStatusCode();
        return customer;
    }

    private static Task<HttpResponseMessage> CheckOut(HttpClient customer) =>
        customer.PostAsJsonAsync("/api/Order/checkout",
            new { deliveryAddress = "Test 1", paymentMethod = "CashOnDelivery" });
}
