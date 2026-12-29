using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Text;
using SkiaSharp;

namespace Knjigoteka.Tests;

/// <summary>A book's cover is accepted for what is in the file, and only its own address sends it out.</summary>
[Collection(ApiCollection.Name)]
public class CoverTests(ApiFixture api)
{
    private const int TwoMegabytes = 2 * 1024 * 1024;

    [Theory]
    [InlineData(SKEncodedImageFormat.Jpeg, "image/jpeg")]
    [InlineData(SKEncodedImageFormat.Png, "image/png")]
    [InlineData(SKEncodedImageFormat.Webp, "image/webp")]
    public async Task An_admin_adds_a_book_with_a_cover(SKEncodedImageFormat format, string type)
    {
        var picture = Picture(40, 60, format);

        var book = await api.NewBook(0, new() { ["bookImage"] = picture });

        Assert.True(await HasImage(book));
        await AssertCover(book, picture, type);
    }

    [Fact]
    public async Task An_uploaded_cover_is_served_as_what_it_is_whatever_the_sender_calls_it()
    {
        var admin = await api.Admin();
        var book = await api.NewBook(0);
        Assert.False(await HasImage(book));
        var picture = Picture(40, 60, SKEncodedImageFormat.Png);

        Assert.Equal(HttpStatusCode.OK, await Upload(book, picture, "page.html", "text/html"));

        Assert.True(await HasImage(book));
        await AssertCover(book, picture, "image/png");
    }

    [Fact]
    public async Task Editing_a_book_replaces_its_cover_only_when_one_is_sent()
    {
        var admin = await api.Admin();
        var first = Picture(40, 60, SKEncodedImageFormat.Png);
        var book = await api.NewBook(0, new() { ["bookImage"] = first });
        var edit = await api.NewBookRequest();

        (await admin.PutAsJsonAsync($"/api/Books/{book}", edit)).EnsureSuccessStatusCode();
        await AssertCover(book, first, "image/png");

        var second = Picture(50, 70, SKEncodedImageFormat.Jpeg);
        edit["bookImage"] = second;
        (await admin.PutAsJsonAsync($"/api/Books/{book}", edit)).EnsureSuccessStatusCode();
        await AssertCover(book, second, "image/jpeg");
    }

    public static TheoryData<string, byte[]> NotCovers()
    {
        var png = Picture(40, 60, SKEncodedImageFormat.Png);
        return new()
        {
            { "text", Encoding.UTF8.GetBytes("<script>alert(1)</script>") },
            { "only the start of a PNG", [.. png[..8], .. new byte[100]] },
            { "a picture cut short", png[..(png.Length / 2)] },
            { "a GIF", Convert.FromBase64String("R0lGODlhAQABAIAAAP///wAAACH5BAEAAAAALAAAAAABAAEAAAICRAEAOw==") },
            { "one byte too large", Padded(png, TwoMegabytes + 1) },
            { "too many pixels", Picture(4001, 1, SKEncodedImageFormat.Png) },
        };
    }

    [Theory]
    [MemberData(nameof(NotCovers), DisableDiscoveryEnumeration = true)]
    public async Task What_isnt_a_picture_of_a_sensible_size_is_refused(string what, byte[] file)
    {
        var admin = await api.Admin();
        var cover = Picture(40, 60, SKEncodedImageFormat.Png);
        var book = await api.NewBook(0, new() { ["bookImage"] = cover });
        var request = await api.NewBookRequest();
        request["bookImage"] = file;

        var add = await admin.Status(HttpMethod.Post, "/api/Books", request);
        var edit = await admin.Status(HttpMethod.Put, $"/api/Books/{book}", request);
        var upload = await Upload(book, file, "cover.jpg", "image/jpeg");

        Assert.True((add, edit, upload) ==
            (HttpStatusCode.BadRequest, HttpStatusCode.BadRequest, HttpStatusCode.BadRequest),
            $"{what}: added {add}, edited {edit}, uploaded {upload}");
        Assert.Empty(await admin.Items($"/api/Books?fts={request["title"]}"));
        await AssertCover(book, cover, "image/png");
    }

    [Theory]
    [InlineData(TwoMegabytes, 40, 60)]
    [InlineData(0, 4000, 1)]
    public async Task A_cover_at_the_limit_is_accepted(int bytes, int width, int height)
    {
        var picture = Picture(width, height, SKEncodedImageFormat.Png);

        var book = await api.NewBook(0, new() { ["bookImage"] = Padded(picture, bytes) });

        Assert.True(await HasImage(book));
    }

    [Theory]
    [InlineData("9789958002341")]
    [InlineData("978-9958-00-234-1")]
    [InlineData("080442957X")] // an ISBN-10's last character can be X
    [InlineData("0-8044-2957-x")]
    public async Task A_real_isbn_is_accepted(string isbn)
    {
        var book = await api.NewBook(0, new() { ["isbn"] = isbn });

        Assert.Equal(isbn, (await (await api.Admin()).Json($"/api/Books/{book}")).GetProperty("isbn").GetString());
    }

    [Theory]
    [InlineData("title", "")]
    [InlineData("author", "")]
    [InlineData("shortDescription", "")]
    [InlineData("isbn", "12345")]
    [InlineData("year", 3000)]
    [InlineData("price", 0)]
    [InlineData("price", -5)]
    [InlineData("warehouseStock", -1)]
    [InlineData("genreId", 999999)]
    [InlineData("languageId", 999999)]
    public async Task A_book_with_wrong_details_is_refused(string field, object value)
    {
        var admin = await api.Admin();
        var book = await api.NewBook(0);
        var request = await api.NewBookRequest();
        request[field] = value;

        Assert.Equal(HttpStatusCode.BadRequest, await admin.Status(HttpMethod.Post, "/api/Books", request));
        Assert.Equal(HttpStatusCode.BadRequest, await admin.Status(HttpMethod.Put, $"/api/Books/{book}", request));
    }

    [Fact]
    public async Task No_list_reads_a_covers_bytes_from_the_database()
    {
        var (home, _) = await api.Branches();
        var admin = await api.Admin();
        var employee = await api.Employee();
        var customer = await api.DemoCustomer(); // has a loan, a reservation, an order and a rating
        var book = (await admin.Items("/api/Books"))[0].Number();
        api.Sql.Clear();

        foreach (var url in new[]
        {
            "/api/Books", $"/api/Books/{book}", $"/api/Books/{book}/recommend",
            $"/api/branches/inventory?branchId={home}", $"/api/branches/inventory/availability/{book}",
            "/api/Cart", "/api/Order/mine", "/api/Loans/mine", "/api/Reservations", "/api/Rating/mine",
            "/api/AvailabilityAlert/mine",
        })
            (await customer.GetAsync(url)).EnsureSuccessStatusCode();
        foreach (var url in new[] { $"/api/Loans/branch/{home}", "/api/Sale", "/api/RestockRequests/bybranch" })
            (await employee.GetAsync(url)).EnsureSuccessStatusCode();
        foreach (var url in new[] { "/api/Order", "/api/Loans", "/api/RestockRequests", "/api/AvailabilityAlert" })
            (await admin.GetAsync(url)).EnsureSuccessStatusCode();

        Assert.NotEmpty(api.Sql.Reads);
        Assert.DoesNotContain(api.Sql.Reads, sql => sql.Contains("\"BookImage"));
    }

    private static byte[] Picture(int width, int height, SKEncodedImageFormat format)
    {
        using var bitmap = new SKBitmap(width, height);
        bitmap.Erase(SKColors.Teal);
        using var data = bitmap.Encode(format, 90);
        return data.ToArray();
    }

    /// <summary>The same picture in a file of this many bytes: what follows a PNG's end is ignored.</summary>
    private static byte[] Padded(byte[] picture, int bytes) =>
        bytes <= picture.Length ? picture : [.. picture, .. new byte[bytes - picture.Length]];

    private async Task<bool> HasImage(int book) =>
        (await (await api.Admin()).Json($"/api/Books/{book}")).GetProperty("hasImage").GetBoolean();

    /// <summary>Asked the way a picture on a screen is: with nobody logged in.</summary>
    private async Task AssertCover(int book, byte[] picture, string type)
    {
        var response = await api.NewClient().GetAsync($"/api/Books/{book}/photo");

        Assert.Equal(type, response.Content.Headers.ContentType?.MediaType);
        Assert.Equal(picture, await response.Content.ReadAsByteArrayAsync());
    }

    private async Task<HttpStatusCode> Upload(int book, byte[] file, string name, string claimedType)
    {
        var part = new ByteArrayContent(file);
        part.Headers.ContentType = new MediaTypeHeaderValue(claimedType);
        using var form = new MultipartFormDataContent { { part, "file", name } };

        return (await (await api.Admin()).PostAsync($"/api/Books/{book}/photo", form)).StatusCode;
    }
}
