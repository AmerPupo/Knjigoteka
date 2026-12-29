using System.Net;
using System.Net.Http.Json;
using System.Text.Json;

namespace Knjigoteka.Tests;

/// <summary>The calls an app makes, in the words the tests use.</summary>
public static class ApiCalls
{
    public static Task<JsonElement> Json(this HttpClient app, string url) => app.GetFromJsonAsync<JsonElement>(url);

    /// <summary>A list, whether the endpoint returns it bare or one page at a time.</summary>
    public static async Task<List<JsonElement>> Items(this HttpClient app, string url)
    {
        var json = await app.Json(url);
        return (json.ValueKind == JsonValueKind.Array ? json : json.GetProperty("items")).EnumerateArray().ToList();
    }

    public static async Task<JsonElement> Create(this HttpClient app, string url, object body)
    {
        var response = await app.PostAsJsonAsync(url, body);
        Assert.True(response.IsSuccessStatusCode, await response.Content.ReadAsStringAsync());
        return await response.Content.ReadFromJsonAsync<JsonElement>();
    }

    public static async Task<HttpStatusCode> Status(this HttpClient app, HttpMethod method, string url, object? body = null)
    {
        var request = new HttpRequestMessage(method, url);
        if (body != null)
            request.Content = JsonContent.Create(body);
        return (await app.SendAsync(request)).StatusCode;
    }

    /// <summary>A branch's copies of one book.</summary>
    public static async Task<(int ForSale, int Library)> Stock(this HttpClient app, int branchId, int bookId)
    {
        var stock = Assert.Single(await app.Items($"/api/branches/inventory?branchId={branchId}&bookId={bookId}"));
        return (stock.Number("copiesForSale"), stock.Number("libraryCopies"));
    }

    /// <summary>The address an employee asks a walk-in customer for.</summary>
    public static async Task<string> Email(this HttpClient customer) =>
        (await customer.Json("/api/Account/me")).GetProperty("email").GetString()!;

    /// <summary>Races are run over several books, so that one lucky ordering of two calls can't pass the test.</summary>
    public const int RaceRounds = 10;

    public static int Number(this JsonElement record, string property = "id") => record.GetProperty(property).GetInt32();
}
