using System.Net.Http.Json;
using System.Text.Json;

namespace Knjigoteka.Tests;

[Collection(ApiCollection.Name)]
public class EmployeeTests(ApiFixture api)
{
    [Fact]
    public async Task Searching_employees_by_full_name_ignores_capital_letters()
    {
        var admin = await api.Admin();

        var found = await admin.GetFromJsonAsync<JsonElement>("/api/Employee?nameFTS=EMIR%20employee");

        Assert.Equal(1, found.GetProperty("items").GetArrayLength());
    }
}
