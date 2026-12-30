using System.Net;
using System.Net.Http.Json;
using System.Text.Json;

namespace Knjigoteka.Tests;

/// <summary>Finding books, and what stays behind when the admin removes one.</summary>
[Collection(ApiCollection.Name)]
public class CatalogueTests(ApiFixture api)
{
    [Fact]
    public async Task A_customer_searches_by_title_or_by_author()
    {
        var word = Guid.NewGuid().ToString("N");
        var byTitle = await api.NewBook(0, new() { ["title"] = $"The {word} Garden" });
        var byAuthor = await api.NewBook(0, new() { ["author"] = $"Ana {word}" });
        var customer = await api.NewCustomerClient();

        var found = await customer.Items($"/api/Books?fts={word.ToUpperInvariant()}");

        Assert.Equal([byTitle, byAuthor], found.Select(b => b.Number()));
    }

    [Fact]
    public async Task A_customer_filters_by_genre_and_language()
    {
        var genre = await NewGenre();
        var language = (await (await api.Admin())
            .Create("/api/Languages", new { name = $"Language {Guid.NewGuid():N}" })).Number();
        var both = await api.NewBook(0, new() { ["genreId"] = genre, ["languageId"] = language });
        var genreOnly = await api.NewBook(0, new() { ["genreId"] = genre });
        var languageOnly = await api.NewBook(0, new() { ["languageId"] = language });
        var customer = await api.NewCustomerClient();

        Assert.Equal([both, genreOnly], (await customer.Items($"/api/Books?genreId={genre}")).Select(b => b.Number()));
        Assert.Equal([both, languageOnly],
            (await customer.Items($"/api/Books?languageId={language}")).Select(b => b.Number()));
        Assert.Equal([both],
            (await customer.Items($"/api/Books?genreId={genre}&languageId={language}")).Select(b => b.Number()));
    }

    [Fact]
    public async Task Books_load_in_pages()
    {
        var genre = await NewGenre();
        var books = new List<int>();
        for (var i = 0; i < 3; i++)
            books.Add(await api.NewBook(0, new() { ["genreId"] = genre }));
        var customer = await api.NewCustomerClient();

        var first = await customer.Json($"/api/Books?genreId={genre}&page=1&pageSize=2");
        var second = await customer.Json($"/api/Books?genreId={genre}&page=2&pageSize=2");

        Assert.Equal(books[..2], first.GetProperty("items").EnumerateArray().Select(b => b.Number()));
        Assert.Equal(books[2..], second.GetProperty("items").EnumerateArray().Select(b => b.Number()));
        Assert.Equal(3, second.Number("totalCount"));
    }

    [Fact]
    public async Task A_books_details_have_its_price_rating_and_branches()
    {
        var (home, _) = await api.Branches();
        var book = await api.NewBook(warehouseStock: 2);
        await api.Restock(await api.Employee(), book, copiesForSale: 1);
        var customer = await api.NewCustomerClient();
        await api.Deliver(customer, book);
        await customer.Create("/api/Rating", new { bookId = book, score = 4 });

        var details = await customer.Json($"/api/Books/{book}");
        var branches = await customer.Items($"/api/branches/inventory/availability/{book}");

        Assert.Equal(10, details.GetProperty("price").GetDecimal());
        Assert.Equal(4, details.GetProperty("averageRating").GetDouble());
        Assert.Equal(home, Assert.Single(branches).Number("branchId"));
    }

    [Fact]
    public async Task A_removed_book_cant_be_found()
    {
        var (home, _) = await api.Branches();
        var admin = await api.Admin();
        var word = Guid.NewGuid().ToString("N");
        var book = await api.NewBook(warehouseStock: 2, new() { ["title"] = word });
        await api.Restock(await api.Employee(), book, copiesForSale: 1);
        var customer = await api.NewCustomerClient();
        await Order(customer, book, await api.NewBook(warehouseStock: 1)); // suggestions are built from orders

        Assert.Equal(HttpStatusCode.NoContent, await admin.Status(HttpMethod.Delete, $"/api/Books/{book}"));

        Assert.Equal(HttpStatusCode.NotFound, await customer.Status(HttpMethod.Get, $"/api/Books/{book}"));
        Assert.Empty(await customer.Items($"/api/Books?fts={word}"));
        Assert.Empty(await customer.Items($"/api/branches/inventory/availability/{book}"));
        Assert.Empty(await customer.Items($"/api/branches/inventory?bookId={book}"));
        Assert.DoesNotContain(await customer.Items($"/api/Books/{await OtherBook(book)}/recommend?take=1000"),
            b => b.Number() == book);
        Assert.Equal(HttpStatusCode.NotFound, await admin.Status(HttpMethod.Delete, $"/api/Books/{book}"));
        Assert.Equal(HttpStatusCode.NotFound,
            await admin.Status(HttpMethod.Put, $"/api/Books/{book}", await api.NewBookRequest()));
    }

    [Fact]
    public async Task A_removed_book_cant_be_ordered_reserved_borrowed_bought_or_restocked()
    {
        var (home, _) = await api.Branches();
        var employee = await api.Employee();
        var book = await api.NewBook(warehouseStock: 5);
        await api.Restock(employee, book, copiesForSale: 1, libraryCopies: 1);
        var customer = await api.NewCustomerClient();

        await Remove($"/api/Books/{book}");

        Assert.Equal(HttpStatusCode.NotFound,
            await customer.Status(HttpMethod.Post, "/api/Cart", new { bookId = book, quantity = 1 }));
        Assert.Equal(HttpStatusCode.BadRequest,
            await customer.Status(HttpMethod.Post, "/api/Reservations", new { bookId = book, branchId = home }));
        Assert.Equal(HttpStatusCode.BadRequest, await customer.Status(HttpMethod.Post, "/api/AvailabilityAlert",
            new { bookId = book, branchId = home }));
        Assert.Equal(HttpStatusCode.BadRequest, await employee.Status(HttpMethod.Post, "/api/Loans",
            new { bookId = book, customerEmail = await customer.Email() }));
        Assert.Equal(HttpStatusCode.BadRequest, await employee.Status(HttpMethod.Post, "/api/Sale",
            new { items = new[] { new { bookId = book, quantity = 1 } } }));
        Assert.Equal(HttpStatusCode.BadRequest, await employee.Status(HttpMethod.Post, "/api/RestockRequests",
            new { bookId = book, quantityRequested = 1 }));
    }

    [Fact]
    public async Task A_removed_book_leaves_carts_alerts_and_pending_restock_requests()
    {
        var (home, _) = await api.Branches();
        var employee = await api.Employee();
        var book = await api.NewBook(warehouseStock: 5);
        await api.Restock(employee, book, copiesForSale: 0, libraryCopies: 1);
        await employee.Create("/api/RestockRequests", new { bookId = book, quantityRequested = 1 });
        await api.TakeCopy(book, home);
        var customer = await api.NewCustomerClient();
        await customer.Create("/api/Cart", new { bookId = book, quantity = 1 });
        await customer.Create("/api/AvailabilityAlert", new { bookId = book, branchId = home });

        await Remove($"/api/Books/{book}");

        Assert.Empty(await customer.Items("/api/Cart"));
        Assert.Empty(await customer.Items("/api/AvailabilityAlert/mine"));
        var requests = await employee.Items($"/api/RestockRequests/bybranch?bookId={book}");
        Assert.Equal([Received, Rejected], requests.Select(r => r.Number("status")));
    }

    [Fact]
    public async Task A_removed_books_past_stays_and_its_loan_can_still_be_returned()
    {
        var (home, _) = await api.Branches();
        var employee = await api.Employee();
        var word = Guid.NewGuid().ToString("N");
        var book = await api.NewBook(warehouseStock: 3, new() { ["title"] = word });
        await api.Restock(employee, book, copiesForSale: 1, libraryCopies: 2);
        var borrower = await api.NewCustomerClient();
        var loan = (await employee.Create("/api/Loans",
            new { bookId = book, customerEmail = await borrower.Email() })).Number();
        var waiting = await api.NewCustomerClient();
        var reservation = (await waiting.Create("/api/Reservations", new { bookId = book, branchId = home })).Number();
        var sale = (await employee.Create("/api/Sale",
            new { items = new[] { new { bookId = book, quantity = 1 } } })).Number();

        await Remove($"/api/Books/{book}");

        Assert.Equal(word, Assert.Single(await borrower.Items("/api/Loans/mine")).GetProperty("bookTitle").GetString());
        Assert.Contains(await employee.Items("/api/Sale"), s => s.Number() == sale);
        Assert.Equal(HttpStatusCode.OK, await employee.Status(HttpMethod.Post, $"/api/Loans/{loan}/return"));
        // What was reserved before the removal is still handed over.
        await employee.Create("/api/Loans", new { reservationId = reservation });
    }

    private const int Received = 2, Rejected = 3; // a restock request's status

    private async Task Remove(string url) =>
        Assert.Equal(HttpStatusCode.NoContent, await (await api.Admin()).Status(HttpMethod.Delete, url));

    private async Task<int> NewGenre() =>
        (await (await api.Admin()).Create("/api/Genres", new { name = $"Genre {Guid.NewGuid():N}" })).Number();

    private async Task<int> OtherBook(int than) =>
        (await (await api.Admin()).Items("/api/Books")).Select(b => b.Number()).First(id => id != than);

    private static async Task Order(HttpClient customer, params int[] books)
    {
        foreach (var bookId in books)
            await customer.Create("/api/Cart", new { bookId, quantity = 1 });
        await customer.Create("/api/Order/checkout",
            new { deliveryAddress = "Test 1", paymentMethod = "CashOnDelivery" });
    }
}
