using System.Globalization;
using System.Net.Http.Json;
using System.Text.Json;

namespace Knjigoteka.Tests;

[Collection(ApiCollection.Name)]
public class TimeTests(ApiFixture api)
{
    [Fact]
    public async Task A_sale_is_saved_with_the_current_UTC_time()
    {
        var employee = await api.Employee();
        var me = await employee.GetFromJsonAsync<JsonElement>("/api/Account/me");
        var bookId = await FirstBookId(employee);

        await AssertSavedNow("saleDate", () => employee.PostAsJsonAsync("/api/Sale",
            new { employeeId = me.GetProperty("id").GetInt32(), items = new[] { new { bookId, quantity = 1 } } }));
    }

    [Fact]
    public async Task A_reservation_is_saved_with_the_current_UTC_time()
    {
        var branchId = await EmployeeBranchId();
        var customer = await api.NewCustomerClient();
        var bookId = await FirstBookId(customer);

        await AssertSavedNow("reservedAt",
            () => customer.PostAsJsonAsync("/api/Reservations", new { bookId, branchId }));
    }

    [Fact]
    public async Task A_restock_request_is_saved_with_the_current_UTC_time()
    {
        var employee = await api.Employee();
        var bookId = await FirstBookId(employee);

        await AssertSavedNow("requestedAt", () => employee.PostAsJsonAsync("/api/RestockRequests",
            new { bookId, quantityRequested = 1 }));
    }

    [Fact]
    public async Task A_rating_is_saved_with_the_current_UTC_time()
    {
        var customer = await api.NewCustomerClient();
        var bookId = await FirstBookId(customer);

        await AssertSavedNow("createdAt",
            () => customer.PostAsJsonAsync("/api/Rating", new { bookId, score = 4 }));
    }

    [Theory]
    [InlineData("/api/Sale?dateFrom=2000-01-01&dateTo=2100-01-01")]
    [InlineData("/api/Employee?hiredAfter=2000-01-01&hiredBefore=2100-01-01")]
    public async Task Lists_accept_dates_without_a_time_zone(string url)
    {
        var admin = await api.Admin();

        var response = await admin.GetAsync(url);

        response.EnsureSuccessStatusCode();
    }

    [Theory]
    [InlineData("{}")]
    [InlineData("""{ "from": "2000-01-01", "to": "2100-01-01" }""")]
    [InlineData("""{ "from": "2000-01-01T00:00:00+02:00" }""")]
    public async Task The_branch_report_counts_loans_in_the_chosen_period(string period)
    {
        var branchId = await EmployeeBranchId();
        var admin = await api.Admin();

        var response = await admin.PostAsync($"/api/Branches/{branchId}/report",
            new StringContent(period, System.Text.Encoding.UTF8, "application/json"));

        response.EnsureSuccessStatusCode();
        var report = await response.Content.ReadFromJsonAsync<JsonElement>();
        Assert.True(report.GetProperty("totalBorrowed").GetInt32() > 0);
    }

    private async Task<int> EmployeeBranchId()
    {
        var me = await (await api.Employee()).GetFromJsonAsync<JsonElement>("/api/Account/me");
        return me.GetProperty("branchId").GetInt32();
    }

    private static async Task<int> FirstBookId(HttpClient client)
    {
        var books = await client.GetFromJsonAsync<JsonElement>("/api/Books");
        return books.GetProperty("items")[0].GetProperty("id").GetInt32();
    }

    private static async Task AssertSavedNow(string property, Func<Task<HttpResponseMessage>> save)
    {
        // Postgres keeps microseconds, .NET keeps a little more.
        var before = DateTime.UtcNow.AddSeconds(-1);

        var response = await save();

        Assert.True(response.IsSuccessStatusCode, await response.Content.ReadAsStringAsync());
        var saved = (await response.Content.ReadFromJsonAsync<JsonElement>()).GetProperty(property).GetString()!;
        Assert.EndsWith("Z", saved);
        Assert.InRange(DateTime.Parse(saved, null, DateTimeStyles.RoundtripKind), before, DateTime.UtcNow.AddSeconds(1));
    }
}
