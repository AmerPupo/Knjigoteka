using System.Globalization;
using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using Knjigoteka.Model.Entities;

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

        for (var round = 0; round < ApiCalls.RaceRounds; round++)
        {
            var book = await api.NewBook(warehouseStock: 1);
            HttpClient[] customers = [await CustomerWithInCart(book), await CustomerWithInCart(book)];

            var orders = await Task.WhenAll(customers.Select(CheckOut));

            Assert.Equal([HttpStatusCode.Created, HttpStatusCode.BadRequest], orders.Select(o => o.StatusCode).Order());
            Assert.Equal(0, await InWarehouse(admin, book));
        }
    }

    [Theory]
    [InlineData("49.99", "5", "54.99")]
    [InlineData("50.00", "0", "50.00")]
    public async Task Delivery_is_free_from_50_euros_and_the_fee_stays_with_the_order(
        string price, string fee, string total)
    {
        var admin = await api.Admin();
        var book = await api.NewBook(1, new() { ["price"] = Money(price) });
        var customer = await CustomerWithInCart(book);

        var cart = await customer.Json("/api/Cart");
        Assert.Equal((Money(fee), Money(total)), (Amount(cart, "deliveryFee"), Amount(cart, "total")));

        // An amount sent by the app changes nothing.
        var order = await customer.Create("/api/Order/checkout",
            new { deliveryAddress = "Test 1", totalAmount = 0.01m, deliveryFee = 0m });
        Assert.Equal((Money(fee), Money(total)), (Amount(order, "deliveryFee"), Amount(order, "totalAmount")));

        var saved = Assert.Single(await customer.Items("/api/Order/mine"));
        Assert.Equal((Money(fee), Money(total)), (Amount(saved, "deliveryFee"), Amount(saved, "totalAmount")));
    }

    [Fact]
    public async Task An_empty_cart_has_no_delivery_fee()
    {
        var cart = await (await api.NewCustomerClient()).Json("/api/Cart");

        Assert.Equal((0m, 0m), (Amount(cart, "deliveryFee"), Amount(cart, "total")));
    }

    [Fact]
    public async Task A_cart_never_holds_more_copies_than_the_central_warehouse_has()
    {
        var book = await api.NewBook(warehouseStock: 3);
        var customer = await CustomerWithInCart(book);

        var refused = await customer.PostAsJsonAsync("/api/Cart", new { bookId = book, quantity = 4 });

        Assert.Equal(HttpStatusCode.BadRequest, refused.StatusCode);
        Assert.Contains("3", await refused.Content.ReadAsStringAsync());
        Assert.Equal(1, Assert.Single(await customer.Items("/api/Cart")).Number("quantity"));
        await customer.Create("/api/Cart", new { bookId = book, quantity = 3 });
        Assert.Equal(3, Assert.Single(await customer.Items("/api/Cart")).Number("quantity"));
        Assert.Equal(HttpStatusCode.BadRequest,
            await customer.Status(HttpMethod.Post, "/api/Cart", new { bookId = book, quantity = -1 }));
    }

    [Fact]
    public async Task The_same_book_added_twice_at_the_same_moment_is_one_line_in_the_cart()
    {
        for (var round = 0; round < ApiCalls.RaceRounds; round++)
        {
            var book = await api.NewBook(warehouseStock: 3);
            var customer = await api.NewCustomerClient();

            await Task.WhenAll(Enumerable.Range(0, 2).Select(_ =>
                customer.PostAsJsonAsync("/api/Cart", new { bookId = book, quantity = 2 })));

            Assert.Single(await customer.Items("/api/Cart"));
        }
    }

    [Fact]
    public async Task An_order_is_approved_shipped_and_delivered_in_that_order_only()
    {
        var admin = await api.Admin();
        var (customer, order, _) = await NewOrder();
        Assert.Equal(OrderStatus.Pending, await StatusOf(customer, order));
        var listed = Assert.Single(await admin.Items("/api/Order"), o => o.Number() == order);
        Assert.Equal("Test 1", listed.GetProperty("deliveryAddress").GetString()); // where to ship it

        (string Step, OrderStatus After)[] steps =
            [("approve", OrderStatus.Approved), ("ship", OrderStatus.Shipped), ("deliver", OrderStatus.Delivered)];
        for (var next = 0; next < steps.Length; next++)
        {
            foreach (var (step, _) in steps.Where((_, position) => position != next))
                Assert.Equal(HttpStatusCode.BadRequest, await Move(admin, order, step));
            Assert.Equal(HttpStatusCode.OK, await Move(admin, order, steps[next].Step));
            Assert.Equal(steps[next].After, await StatusOf(customer, order));
        }

        foreach (var step in new[] { "approve", "reject", "ship", "deliver" })
            Assert.Equal(HttpStatusCode.BadRequest, await Move(admin, order, step));
        Assert.Equal(HttpStatusCode.BadRequest, await Move(customer, order, "cancel"));
        Assert.Equal(HttpStatusCode.NotFound, await Move(admin, 999999, "approve"));
    }

    [Fact]
    public async Task An_admin_filters_orders_by_status()
    {
        var admin = await api.Admin();
        var (_, pending, _) = await NewOrder();
        var (_, approved, _) = await NewOrder();
        await Move(admin, approved, "approve");

        var listed = (await admin.Items("/api/Order?status=Approved")).Select(o => o.Number()).ToList();

        Assert.Contains(approved, listed);
        Assert.DoesNotContain(pending, listed);
        Assert.Contains(pending, (await admin.Items("/api/Order")).Select(o => o.Number()));
    }

    [Theory]
    [InlineData("cancel", OrderStatus.Canceled)]
    [InlineData("reject", OrderStatus.Rejected)]
    public async Task A_cancelled_or_rejected_order_returns_its_books_once(string step, OrderStatus after)
    {
        var admin = await api.Admin();
        var (customer, order, book) = await NewOrder();
        var caller = step == "cancel" ? customer : admin;
        Assert.Equal(1, await InWarehouse(admin, book));

        Assert.Equal(HttpStatusCode.OK, await Move(caller, order, step));
        Assert.Equal(HttpStatusCode.BadRequest, await Move(caller, order, step));

        Assert.Equal(after, await StatusOf(customer, order));
        Assert.Equal(2, await InWarehouse(admin, book));
    }

    [Fact]
    public async Task A_customer_cant_cancel_after_approval_or_someone_elses_order()
    {
        var admin = await api.Admin();
        var (customer, order, book) = await NewOrder();

        Assert.Equal(HttpStatusCode.NotFound, await Move(await api.NewCustomerClient(), order, "cancel"));
        await Move(admin, order, "approve");
        Assert.Equal(HttpStatusCode.BadRequest, await Move(customer, order, "cancel"));

        Assert.Equal(1, await InWarehouse(admin, book));
    }

    [Theory]
    [InlineData("cancel")]
    [InlineData("reject")]
    [InlineData("approve")]
    public async Task Two_decisions_on_one_order_at_the_same_moment_dont_both_happen(string rival)
    {
        var admin = await api.Admin();

        for (var round = 0; round < ApiCalls.RaceRounds; round++)
        {
            var (customer, order, book) = await NewOrder();

            var statuses = await Task.WhenAll(
                Move(customer, order, "cancel"),
                Move(rival == "cancel" ? customer : admin, order, rival));

            Assert.Equal([HttpStatusCode.OK, HttpStatusCode.BadRequest], statuses.Order());
            Assert.Equal(await StatusOf(customer, order) == OrderStatus.Approved ? 1 : 2,
                await InWarehouse(admin, book));
        }
    }

    [Fact]
    public async Task A_failed_order_changes_no_stock_and_keeps_the_cart()
    {
        var admin = await api.Admin();
        var plenty = await api.NewBook(warehouseStock: 5);
        var scarce = await api.NewBook(warehouseStock: 1);
        var customer = await CustomerWithInCart(plenty);
        await customer.Create("/api/Cart", new { bookId = scarce, quantity = 1 });
        await CheckOut(await CustomerWithInCart(scarce)); // the last copy goes to someone else

        var refused = await CheckOut(customer);

        Assert.Equal(HttpStatusCode.BadRequest, refused.StatusCode);
        Assert.Contains("Not enough copies", await refused.Content.ReadAsStringAsync());
        Assert.Equal(5, await InWarehouse(admin, plenty));
        Assert.Equal(2, (await customer.Items("/api/Cart")).Count);
        Assert.Empty(await customer.Items("/api/Order/mine"));
    }

    [Fact]
    public async Task One_cart_checked_out_twice_at_the_same_moment_becomes_one_order()
    {
        var admin = await api.Admin();

        for (var round = 0; round < ApiCalls.RaceRounds; round++)
        {
            var book = await api.NewBook(warehouseStock: 2);
            var customer = await CustomerWithInCart(book);

            var answers = await Task.WhenAll(CheckOut(customer), CheckOut(customer));

            Assert.Equal([HttpStatusCode.Created, HttpStatusCode.BadRequest], answers.Select(a => a.StatusCode).Order());
            Assert.Equal(1, await InWarehouse(admin, book));
        }
    }

    [Theory]
    [InlineData("/api/Cart/{0}")]
    [InlineData("/api/Cart")]
    public async Task Emptying_the_cart_while_checking_out_is_never_a_server_error(string url)
    {
        for (var round = 0; round < ApiCalls.RaceRounds; round++)
        {
            var book = await api.NewBook(warehouseStock: 1);
            var customer = await CustomerWithInCart(book);

            var checkout = CheckOut(customer);
            var removal = customer.Status(HttpMethod.Delete, string.Format(url, book));
            await Task.WhenAll(checkout, removal);

            Assert.Contains((await checkout).StatusCode, new[] { HttpStatusCode.Created, HttpStatusCode.BadRequest });
            Assert.True((int)await removal < 500, $"removing answered {await removal}");
        }
    }

    [Fact]
    public async Task An_order_with_an_unknown_way_to_pay_or_no_address_is_refused()
    {
        var admin = await api.Admin();
        var book = await api.NewBook(warehouseStock: 1);
        var customer = await CustomerWithInCart(book);

        foreach (var body in new object[]
                 {
                     new { deliveryAddress = "Test 1", paymentMethod = "Stripe" },
                     new { deliveryAddress = "  " },
                 })
            Assert.Equal(HttpStatusCode.BadRequest,
                await customer.Status(HttpMethod.Post, "/api/Order/checkout", body));

        Assert.Equal(1, await InWarehouse(admin, book));
    }

    /// <summary>A customer's pending order for one of the two copies of a book of its own.</summary>
    private async Task<(HttpClient Customer, int Order, int Book)> NewOrder()
    {
        var book = await api.NewBook(warehouseStock: 2);
        var customer = await CustomerWithInCart(book);
        var order = await customer.Create("/api/Order/checkout", new { deliveryAddress = "Test 1" });
        return (customer, order.Number(), book);
    }

    private static Task<HttpStatusCode> Move(HttpClient app, int order, string step) =>
        app.Status(HttpMethod.Post, $"/api/Order/{order}/{step}");

    private static async Task<OrderStatus> StatusOf(HttpClient customer, int order) =>
        (OrderStatus)Assert.Single(await customer.Items("/api/Order/mine"), o => o.Number() == order).Number("status");

    private static async Task<int> InWarehouse(HttpClient app, int bookId) =>
        (await app.Json($"/api/Books/{bookId}")).Number("warehouseStock");

    private static decimal Money(string amount) => decimal.Parse(amount, CultureInfo.InvariantCulture);

    private static decimal Amount(JsonElement record, string property) => record.GetProperty(property).GetDecimal();

    private async Task<HttpClient> CustomerWithInCart(int bookId)
    {
        var customer = await api.NewCustomerClient();
        await customer.Create("/api/Cart", new { bookId, quantity = 1 });
        return customer;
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
