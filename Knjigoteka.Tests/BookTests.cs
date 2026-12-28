using System.Net;
using System.Net.Http.Json;
using System.Text.Json;

namespace Knjigoteka.Tests;

[Collection(ApiCollection.Name)]
public class BookTests(ApiFixture api)
{
    private static readonly string[] SampleTitles =
        ["Derviš i smrt", "Na Drini ćuprija", "Prokleta avlija", "The Great Gatsby", "1984"];

    [Fact]
    public async Task Listing_books_needs_a_login()
    {
        var response = await api.NewClient().GetAsync("/api/Books");

        Assert.Equal(HttpStatusCode.Unauthorized, response.StatusCode);
    }

    [Fact]
    public async Task A_customer_sees_the_sample_books()
    {
        var client = await api.NewCustomerClient();

        var books = await Books(client, "/api/Books");

        // Other tests add books of their own, which come after these.
        Assert.Equal(SampleTitles, books.Take(SampleTitles.Length).Select(Title));
        Assert.Equal("Novel", books[0].GetProperty("genreName").GetString());
        Assert.Equal("Bosnian", books[0].GetProperty("languageName").GetString());
    }

    [Fact]
    public async Task Editing_a_book_does_not_move_it_to_another_page()
    {
        var admin = await api.Admin();
        const string firstPage = "/api/Books?page=1&pageSize=2";
        var book = (await Books(admin, firstPage))[0];

        // Any real change makes Postgres store the row somewhere else.
        var update = book.Deserialize<Dictionary<string, object>>()!;
        update["bookImage"] = "";
        update["shortDescription"] = "Edited by a test.";
        (await admin.PutAsJsonAsync($"/api/Books/{book.GetProperty("id")}", update)).EnsureSuccessStatusCode();

        Assert.Equal(SampleTitles[..2], (await Books(admin, firstPage)).Select(Title));
    }

    [Theory]
    [InlineData("DERVIŠ", new[] { "Derviš i smrt" })]
    [InlineData("andrić", new[] { "Na Drini ćuprija", "Prokleta avlija" })]
    public async Task Searching_ignores_capital_letters(string typed, string[] expected)
    {
        var client = await api.NewCustomerClient();

        var books = await Books(client, $"/api/Books?fts={Uri.EscapeDataString(typed)}");

        Assert.Equal(expected, books.Select(Title));
    }

    private static string Title(JsonElement book) => book.GetProperty("title").GetString()!;

    private static async Task<List<JsonElement>> Books(HttpClient client, string url) =>
        (await client.GetFromJsonAsync<JsonElement>(url)).GetProperty("items").EnumerateArray().ToList();
}
