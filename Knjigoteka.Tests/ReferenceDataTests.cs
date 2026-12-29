using System.Net;
using System.Net.Http.Json;

namespace Knjigoteka.Tests;

/// <summary>The lists books and branches are described with: genres, languages and cities.</summary>
[Collection(ApiCollection.Name)]
public class ReferenceDataTests(ApiFixture api)
{
    [Theory]
    [InlineData("/api/Genres")]
    [InlineData("/api/Languages")]
    [InlineData("/api/City")]
    public async Task An_admin_adds_renames_and_deletes_one_that_nothing_uses(string url)
    {
        var admin = await api.Admin();

        var added = await admin.Create(url, new { name = NewName() });
        var one = $"{url}/{added.Number()}";
        var renamed = NewName();
        (await admin.PutAsJsonAsync(one, new { name = renamed })).EnsureSuccessStatusCode();

        Assert.Equal(renamed, (await admin.Json(one)).GetProperty("name").GetString());
        Assert.Equal(HttpStatusCode.NoContent, await admin.Status(HttpMethod.Delete, one));
        Assert.Equal(HttpStatusCode.NotFound, await admin.Status(HttpMethod.Get, one));
    }

    [Theory]
    [InlineData("/api/Genres", "genreId")]
    [InlineData("/api/Languages", "languageId")]
    public async Task A_genre_or_language_that_a_book_uses_cant_be_deleted(string url, string field)
    {
        var admin = await api.Admin();
        var used = (await admin.Create(url, new { name = NewName() })).Number();
        var book = await api.NewBook(warehouseStock: 0, new() { [field] = used });

        var status = await admin.Status(HttpMethod.Delete, $"{url}/{used}");

        Assert.Equal(HttpStatusCode.BadRequest, status);
        Assert.Equal(HttpStatusCode.OK, await admin.Status(HttpMethod.Get, $"/api/Books/{book}"));
    }

    [Fact]
    public async Task A_city_that_a_branch_is_in_cant_be_deleted()
    {
        var admin = await api.Admin();
        var city = (await admin.Create("/api/City", new { name = NewName() })).Number();
        var branch = await api.NewBranch(city);

        var status = await admin.Status(HttpMethod.Delete, $"/api/City/{city}");

        Assert.Equal(HttpStatusCode.BadRequest, status);
        Assert.Equal(HttpStatusCode.OK, await admin.Status(HttpMethod.Get, $"/api/Branches/{branch}"));
    }

    [Theory]
    [InlineData("/api/Genres")]
    [InlineData("/api/Languages")]
    [InlineData("/api/City")]
    public async Task A_name_is_needed_and_at_most_50_characters(string url)
    {
        var admin = await api.Admin();

        Assert.Equal(HttpStatusCode.BadRequest, await admin.Status(HttpMethod.Post, url, new { name = "" }));
        Assert.Equal(HttpStatusCode.BadRequest,
            await admin.Status(HttpMethod.Post, url, new { name = new string('a', 51) }));
    }

    private static string NewName() => $"Name {Guid.NewGuid():N}";
}
