using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using Knjigoteka.Model.Entities;

namespace Knjigoteka.Tests;

[Collection(ApiCollection.Name)]
public class PaymentTests(ApiFixture api) : IDisposable
{
    public void Dispose() => api.Clock.StoppedAt = null;

    [Theory]
    [InlineData(49.99, "5499")]
    [InlineData(50.00, "5000")]
    public async Task A_card_order_holds_its_stock_and_asks_stripe_for_the_servers_total(double price, string cents)
    {
        var book = await api.NewBook(warehouseStock: 2, new() { ["price"] = (decimal)price });
        var (customer, order, payment) = await CardOrder(book);

        var sent = api.Payments.Payments[payment];
        Assert.Equal((cents, "eur"), (sent["amount"], sent["currency"]));
        Assert.Equal("card", sent["payment_method_types[0]"]); // nothing that takes days to confirm
        Assert.Equal("sk_test_not_a_real_key", api.Payments.Key);
        Assert.Equal(OrderStatus.AwaitingPayment, await StatusOf(customer, order));
        Assert.Equal(1, await InWarehouse(book));
        Assert.Empty(await customer.Items("/api/Cart"));

        Assert.Equal(HttpStatusCode.OK, await Confirm(payment));

        Assert.Equal(OrderStatus.Pending, await StatusOf(customer, order));
        Assert.Equal(1, await InWarehouse(book));
    }

    [Fact]
    public async Task Only_stripes_own_confirmation_makes_an_order_paid()
    {
        var (customer, order, payment) = await CardOrder(await api.NewBook(1));
        var unsigned = FakeStripe.Confirmation(payment);
        unsigned.Headers.Remove("Stripe-Signature");
        var changed = FakeStripe.Confirmation(payment);
        changed.Content = new StringContent((await changed.Content!.ReadAsStringAsync()) + " ");
        HttpRequestMessage[] forged =
        [
            unsigned,
            changed,
            FakeStripe.Confirmation(payment, secret: "whsec_a_guess"),
            FakeStripe.Confirmation(payment, signedAt: DateTimeOffset.UtcNow.AddHours(-1)), // an old one sent again
        ];

        foreach (var request in forged)
            Assert.Equal(HttpStatusCode.BadRequest, (await api.NewClient().SendAsync(request)).StatusCode);

        Assert.Equal(OrderStatus.AwaitingPayment, await StatusOf(customer, order));
        // Nothing the customer's own app can call says it is paid either.
        foreach (var step in new[] { "approve", "reject", "ship", "deliver" })
            Assert.Equal(HttpStatusCode.BadRequest,
                await (await api.Admin()).Status(HttpMethod.Post, $"/api/Order/{order}/{step}"));
        var refused = await customer.PostAsync($"/api/Order/{order}/cancel", null);
        Assert.Equal(HttpStatusCode.BadRequest, refused.StatusCode);
        Assert.Contains("awaiting payment", await refused.Content.ReadAsStringAsync());
    }

    [Fact]
    public async Task Without_a_webhook_secret_no_confirmation_is_believed()
    {
        var own = new ApiFixture { WebhookSecret = "" };
        await own.InitializeAsync();
        try
        {
            var (customer, order, payment) = await CardOrder(await own.NewBook(1), own);

            // Anyone can sign with an empty secret.
            var answer = await own.NewClient().SendAsync(FakeStripe.Confirmation(payment, secret: ""));

            Assert.Equal(HttpStatusCode.BadRequest, answer.StatusCode);
            Assert.Equal(OrderStatus.AwaitingPayment, await StatusOf(customer, order));
        }
        finally
        {
            await own.DisposeAsync();
        }
    }

    [Fact]
    public async Task The_same_confirmation_twice_changes_nothing_the_second_time()
    {
        var book = await api.NewBook(2);
        var (customer, order, payment) = await CardOrder(book);
        await Confirm(payment);
        await Move(await api.Admin(), order, "approve");

        Assert.Equal(HttpStatusCode.OK, await Confirm(payment));

        Assert.Equal(OrderStatus.Approved, await StatusOf(customer, order));
        Assert.Equal(1, await InWarehouse(book));
        Assert.Equal(0, api.Payments.RefundsOf(payment));
    }

    [Fact]
    public async Task A_confirmation_for_a_payment_no_order_asked_for_changes_nothing()
    {
        Assert.Equal(HttpStatusCode.OK, await Confirm("pi_from_somewhere_else"));
        Assert.Equal(0, api.Payments.RefundsOf("pi_from_somewhere_else"));
    }

    [Fact]
    public async Task An_order_not_paid_within_an_hour_is_cancelled_and_its_stock_returned_once()
    {
        var admin = await api.Admin();
        var book = await api.NewBook(2);
        var now = api.Clock.GetUtcNow();
        api.Clock.StoppedAt = now.AddHours(1);
        await admin.Create("/api/Order/expire", new { }); // other tests' unpaid orders, so only this one is counted
        api.Clock.StoppedAt = now;
        var (customer, order, _) = await CardOrder(book);

        api.Clock.StoppedAt += TimeSpan.FromMinutes(59);
        await admin.Create("/api/Order/expire", new { });
        Assert.Equal(OrderStatus.AwaitingPayment, await StatusOf(customer, order));
        Assert.Equal(1, await InWarehouse(book));

        api.Clock.StoppedAt += TimeSpan.FromMinutes(1);
        var runs = await Task.WhenAll(Enumerable.Range(0, 2).Select(_ => admin.Create("/api/Order/expire", new { })));
        Assert.Equal(1, runs.Sum(r => r.Number("expired")));
        Assert.Equal(0, (await admin.Create("/api/Order/expire", new { })).Number("expired"));

        Assert.Equal(OrderStatus.Canceled, await StatusOf(customer, order));
        Assert.Equal(2, await InWarehouse(book));
    }

    // The hourly job is still to be built, so whatever needs the books notices by itself.
    [Theory]
    [InlineData("/api/Cart")]
    [InlineData("/api/RestockRequests")]
    public async Task A_book_held_by_an_unpaid_order_is_free_again_after_the_hour(string url)
    {
        var book = await api.NewBook(1);
        var (abandoned, order, _) = await CardOrder(book);
        var next = url == "/api/Cart" ? await api.NewCustomerClient() : await api.Employee();
        api.Clock.StoppedAt = api.Clock.GetUtcNow().AddHours(1);
        await next.Create(url, new { bookId = book, quantity = 1, quantityRequested = 1 });

        Assert.Equal(OrderStatus.Canceled, await StatusOf(abandoned, order));
    }

    [Theory]
    [InlineData(true)] // the job or someone's request has cancelled it already
    [InlineData(false)] // nothing has noticed yet
    public async Task A_payment_that_arrives_too_late_is_refunded(bool alreadyCancelled)
    {
        var book = await api.NewBook(1);
        var (customer, order, payment) = await CardOrder(book);
        api.Clock.StoppedAt = api.Clock.GetUtcNow().AddHours(1);
        if (alreadyCancelled)
            await (await api.Admin()).Create("/api/Order/expire", new { });

        Assert.Equal(HttpStatusCode.OK, await Confirm(payment));
        Assert.Equal(HttpStatusCode.OK, await Confirm(payment));

        Assert.Equal(OrderStatus.Canceled, await StatusOf(customer, order));
        Assert.Equal(1, await InWarehouse(book));
        Assert.Equal(1, api.Payments.RefundsOf(payment));
    }

    [Theory]
    [InlineData("cancel")]
    [InlineData("reject")]
    public async Task A_paid_order_that_is_cancelled_or_rejected_is_refunded_in_full(string step)
    {
        var book = await api.NewBook(1);
        var (customer, order, payment) = await CardOrder(book);
        await Confirm(payment);

        Assert.Equal(HttpStatusCode.OK, await Move(step == "cancel" ? customer : await api.Admin(), order, step));
        Assert.Equal(HttpStatusCode.OK, await Confirm(payment));

        // No amount is Stripe's way of saying all of it, the delivery fee included.
        var refund = Assert.Single(api.Payments.Refunds, r => r["payment_intent"] == payment);
        Assert.False(refund.ContainsKey("amount"));
        Assert.Equal(1, await InWarehouse(book));
    }

    [Fact]
    public async Task A_cash_order_that_is_cancelled_asks_stripe_for_nothing()
    {
        var customer = await CustomerWithInCart(await api.NewBook(1), api);
        var order = await customer.Create("/api/Order/checkout", new { deliveryAddress = "Test 1" });
        var refunds = api.Payments.Refunds.Count;

        Assert.Equal(HttpStatusCode.OK, await Move(customer, order.Number(), "cancel"));

        Assert.Equal(refunds, api.Payments.Refunds.Count);
    }

    [Theory]
    [InlineData(false)] // Stripe answers with an error
    [InlineData(true)] // the call never gets there
    public async Task While_stripe_is_down_a_card_order_is_refused_and_a_paid_one_stays_as_it_is(bool unreachable)
    {
        var admin = await api.Admin();
        var book = await api.NewBook(2);
        var (customer, order, payment) = await CardOrder(book);
        await Confirm(payment);
        var next = await CustomerWithInCart(book, api);
        api.Payments.Down = !unreachable;
        api.Payments.Unreachable = unreachable;
        try
        {
            var checkout = await next.PostAsJsonAsync("/api/Order/checkout",
                new { deliveryAddress = "Test 1", paymentMethod = "Card" });
            Assert.Equal(HttpStatusCode.BadRequest, checkout.StatusCode);
            Assert.Single(await next.Items("/api/Cart"));
            Assert.Empty(await next.Items("/api/Order/mine"));

            Assert.Equal(HttpStatusCode.BadRequest, await Move(admin, order, "reject"));
            Assert.Equal(OrderStatus.Pending, await StatusOf(customer, order));
            Assert.Equal(1, await InWarehouse(book));
        }
        finally
        {
            api.Payments.Down = api.Payments.Unreachable = false;
        }
    }

    [Theory]
    [InlineData("sk_live_not_a_real_key")]
    [InlineData("rk_live_not_a_real_key")]
    public async Task With_a_key_that_moves_real_money_the_api_does_not_start(string key)
    {
        var broken = new ApiFixture { StripeKey = key, WithSampleData = false };
        await broken.InitializeAsync();
        try
        {
            var error = Assert.ThrowsAny<Exception>(() => broken.NewClient());

            Assert.Contains("Stripe__SecretKey", error.ToString());
            Assert.DoesNotContain(key, error.ToString());
        }
        finally
        {
            await broken.DisposeAsync();
        }
    }

    /// <summary>A customer's card order for one copy of the book, and the payment Stripe was asked for.</summary>
    private async Task<(HttpClient Customer, int Order, string Payment)> CardOrder(int book, ApiFixture? on = null)
    {
        var customer = await CustomerWithInCart(book, on ?? api);
        var order = await customer.Create("/api/Order/checkout",
            new { deliveryAddress = "Test 1", paymentMethod = "Card" });
        var secret = order.GetProperty("clientSecret").GetString()!; // what the app pays with
        return (customer, order.Number(), secret.Split("_secret_")[0]);
    }

    private static async Task<HttpClient> CustomerWithInCart(int book, ApiFixture on)
    {
        var customer = await on.NewCustomerClient();
        await customer.Create("/api/Cart", new { bookId = book, quantity = 1 });
        return customer;
    }

    private async Task<HttpStatusCode> Confirm(string payment) =>
        (await api.NewClient().SendAsync(FakeStripe.Confirmation(payment))).StatusCode;

    private static Task<HttpStatusCode> Move(HttpClient app, int order, string step) =>
        app.Status(HttpMethod.Post, $"/api/Order/{order}/{step}");

    private static async Task<OrderStatus> StatusOf(HttpClient customer, int order) =>
        (OrderStatus)Assert.Single(await customer.Items("/api/Order/mine"), o => o.Number() == order).Number("status");

    private async Task<int> InWarehouse(int book) =>
        (await (await api.Admin()).Json($"/api/Books/{book}")).Number("warehouseStock");
}
