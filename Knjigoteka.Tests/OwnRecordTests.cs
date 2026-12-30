using System.Net;

namespace Knjigoteka.Tests;

/// <summary>One customer can't read or change what belongs to another.</summary>
[Collection(ApiCollection.Name)]
public class OwnRecordTests(ApiFixture api)
{
    [Fact]
    public async Task A_customer_sees_and_cancels_only_their_own_reservations()
    {
        var owner = await api.NewCustomerClient();
        var other = await api.NewCustomerClient();
        var me = await (await api.Employee()).Json("/api/Account/me");
        var reservation = await owner.Create("/api/Reservations",
            new { bookId = await BookId(owner, 0), branchId = me.Number("branchId") });
        var url = $"/api/Reservations/{reservation.Number()}";

        Assert.Empty(await other.Items("/api/Reservations"));
        Assert.Empty(await other.Items($"/api/Reservations?customerId={reservation.Number("customerId")}"));
        Assert.Equal(HttpStatusCode.NotFound, await other.Status(HttpMethod.Get, url));
        Assert.Equal(HttpStatusCode.NotFound, await other.Status(HttpMethod.Delete, $"{url}/cancel"));

        Assert.Equal([reservation.Number()], (await owner.Items("/api/Reservations")).Select(r => r.Number()));
        Assert.Equal(HttpStatusCode.OK, await owner.Status(HttpMethod.Get, url));
        Assert.Equal(HttpStatusCode.NoContent, await owner.Status(HttpMethod.Delete, $"{url}/cancel"));
    }

    [Fact]
    public async Task A_customer_sees_and_changes_only_their_own_ratings()
    {
        var owner = await api.NewCustomerClient();
        var other = await api.NewCustomerClient();
        var bookId = await api.NewBook(warehouseStock: 1);
        await api.Deliver(owner, bookId);
        var rating = await owner.Create("/api/Rating", new { bookId, score = 5 });
        var url = $"/api/Rating/{rating.Number()}";

        Assert.Empty(await other.Items("/api/Rating"));
        Assert.Empty(await other.Items($"/api/Rating?bookId={bookId}"));
        Assert.Equal(HttpStatusCode.NotFound, await other.Status(HttpMethod.Get, url));
        Assert.Equal(HttpStatusCode.NotFound, await other.Status(HttpMethod.Put, url, new { score = 1 }));
        Assert.Equal(HttpStatusCode.NotFound, await other.Status(HttpMethod.Delete, url));

        Assert.Equal(5, (await owner.Json(url)).Number("score"));
        var admin = await api.Admin();
        Assert.Contains(await admin.Items("/api/Rating?pageSize=1000"), r => r.Number() == rating.Number());
    }

    [Fact]
    public async Task A_customer_reads_only_their_own_penalty_points()
    {
        var owner = await api.DemoCustomer(); // sample data gives this customer a point
        var url = $"/api/penalty-points/{(await owner.Json("/api/Account/me")).Number()}";
        var other = await api.NewCustomerClient();
        var admin = await api.Admin();

        Assert.Equal(HttpStatusCode.NotFound, await other.Status(HttpMethod.Get, url));
        Assert.NotEmpty(await owner.Items(url));
        Assert.NotEmpty(await admin.Items(url));
    }

    [Fact]
    public async Task A_customers_cart_and_availability_alerts_are_their_own()
    {
        var owner = await api.NewCustomerClient();
        var other = await api.NewCustomerClient();
        var bookId = await api.NewBook(warehouseStock: 5);
        var employee = await api.Employee();
        await api.Restock(employee, bookId, 0, 1);
        var me = await employee.Json("/api/Account/me");
        await api.TakeCopy(bookId, me.Number("branchId"));
        await owner.Create("/api/Cart", new { bookId, quantity = 1 });
        var alert = await owner.Create("/api/AvailabilityAlert", new { bookId, branchId = me.Number("branchId") });

        Assert.Empty(await other.Items("/api/Cart"));
        Assert.Empty(await other.Items("/api/AvailabilityAlert/mine"));
        Assert.Equal(HttpStatusCode.NotFound, await other.Status(HttpMethod.Delete, $"/api/Cart/{bookId}"));
        Assert.Equal(HttpStatusCode.NotFound,
            await other.Status(HttpMethod.Delete, $"/api/AvailabilityAlert/{alert.Number()}"));

        Assert.Single(await owner.Items("/api/Cart"));
        Assert.Single(await owner.Items("/api/AvailabilityAlert/mine"));
    }

    private static async Task<int> BookId(HttpClient app, int position) =>
        (await app.Items("/api/Books"))[position].Number();
}
