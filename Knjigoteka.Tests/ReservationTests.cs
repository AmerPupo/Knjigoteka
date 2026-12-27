using System.Net.Http.Json;
using System.Text.Json;

namespace Knjigoteka.Tests;

[Collection(ApiCollection.Name)]
public class ReservationTests(ApiFixture api)
{
    [Fact]
    public async Task Filtering_reservations_by_status_ignores_capital_letters()
    {
        var admin = await api.Admin();

        var found = await admin.GetFromJsonAsync<JsonElement>("/api/Reservations?status=pending");

        var items = found.GetProperty("items").EnumerateArray().ToList();
        Assert.NotEmpty(items);
        Assert.All(items, r => Assert.Equal("Pending", r.GetProperty("status").GetString()));
    }
}
