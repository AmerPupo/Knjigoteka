using System.Net;
using Npgsql;

namespace Knjigoteka.Tests;

/// <summary>A score from 1 to 5 for a book the customer has received or returned.</summary>
[Collection(ApiCollection.Name)]
public class RatingTests(ApiFixture api)
{
    [Fact]
    public async Task An_ordered_book_is_rated_only_once_it_was_delivered()
    {
        var admin = await api.Admin();
        var book = await api.NewBook(warehouseStock: 1);
        var customer = await api.NewCustomerClient();
        Assert.Equal(HttpStatusCode.BadRequest, await Rate(customer, book, 4));
        var order = await api.Order(customer, book);

        foreach (var step in new[] { "approve", "ship", "deliver" })
        {
            Assert.Equal(HttpStatusCode.BadRequest, await Rate(customer, book, 4));
            (await admin.PostAsync($"/api/Order/{order}/{step}", null)).EnsureSuccessStatusCode();
        }

        // Someone else's delivery gives nobody else the right.
        Assert.Equal(HttpStatusCode.BadRequest, await Rate(await api.NewCustomerClient(), book, 4));
        Assert.Equal(HttpStatusCode.OK, await Rate(customer, book, 4));
    }

    [Fact]
    public async Task A_borrowed_book_can_be_rated_before_it_is_returned()
    {
        var employee = await api.Employee();
        var book = await api.NewBook(warehouseStock: 1);
        await api.Restock(employee, book, copiesForSale: 0, libraryCopies: 1);
        var customer = await api.NewCustomerClient();
        // A reservation is not yet a loan: the book is still in the branch.
        var (branch, _) = await api.Branches();
        var reservation = await customer.Create("/api/Reservations", new { bookId = book, branchId = branch });
        Assert.Equal(HttpStatusCode.BadRequest, await Rate(customer, book, 4));

        await employee.Create("/api/Loans", new { reservationId = reservation.Number() });

        Assert.Equal(HttpStatusCode.OK, await Rate(customer, book, 4));
    }

    [Fact]
    public async Task A_rating_cant_be_changed_after_its_loan_turned_out_to_be_a_mistake()
    {
        var employee = await api.Employee();
        var book = await api.NewBook(warehouseStock: 1);
        await api.Restock(employee, book, copiesForSale: 0, libraryCopies: 1);
        var customer = await api.NewCustomerClient();
        var loan = await employee.Create("/api/Loans", new { bookId = book, customerEmail = await customer.Email() });
        (await employee.PostAsync($"/api/Loans/{loan.Number()}/return", null)).EnsureSuccessStatusCode();
        var rating = await customer.Create("/api/Rating", new { bookId = book, score = 4 });

        (await employee.DeleteAsync($"/api/Loans/{loan.Number()}")).EnsureSuccessStatusCode();

        Assert.Equal(HttpStatusCode.BadRequest,
            await customer.Status(HttpMethod.Put, $"/api/Rating/{rating.Number()}", new { score = 1 }));
    }

    [Theory]
    [InlineData(0)]
    [InlineData(6)]
    [InlineData(4.5)]
    [InlineData(null)]
    public async Task A_rating_is_a_whole_number_from_1_to_5(object? score)
    {
        var customer = await api.NewCustomerClient();
        var book = await api.NewBook(warehouseStock: 1);
        await api.Deliver(customer, book);

        Assert.Equal(HttpStatusCode.BadRequest, await Rate(customer, book, score));

        var rating = await customer.Create("/api/Rating", new { bookId = book, score = 1 });
        Assert.Equal(HttpStatusCode.BadRequest,
            await customer.Status(HttpMethod.Put, $"/api/Rating/{rating.Number()}", new { score }));
        Assert.Equal(HttpStatusCode.OK, await Rate(customer, book, 5));
    }

    [Fact]
    public async Task Rating_again_changes_the_rating_and_the_books_average()
    {
        var book = await api.NewBook(warehouseStock: 2);
        var (first, second) = (await api.NewCustomerClient(), await api.NewCustomerClient());
        await api.Deliver(first, book);
        await api.Deliver(second, book);
        var rating = await first.Create("/api/Rating", new { bookId = book, score = 2 });
        await second.Create("/api/Rating", new { bookId = book, score = 5 });
        Assert.Equal((3.5, 2), await Average(first, book));

        var changed = await first.Create("/api/Rating", new { bookId = book, score = 4 });

        Assert.Equal(rating.Number(), changed.Number());
        Assert.Equal(4, Assert.Single(await first.Items("/api/Rating/mine")).Number("score"));
        Assert.Equal((4.5, 2), await Average(first, book));
    }

    [Fact]
    public async Task Rating_a_book_twice_at_the_same_time_leaves_one_rating()
    {
        for (var round = 0; round < ApiCalls.RaceRounds; round++)
        {
            var book = await api.NewBook(warehouseStock: 1);
            var customer = await api.NewCustomerClient();
            await api.Deliver(customer, book);

            var answers = await Task.WhenAll(Rate(customer, book, 3), Rate(customer, book, 5));

            Assert.Equal([HttpStatusCode.OK, HttpStatusCode.OK], answers);
            Assert.Single(await customer.Items("/api/Rating/mine"));
        }
    }

    [Fact]
    public async Task The_app_is_told_which_books_the_customer_may_rate()
    {
        var employee = await api.Employee();
        var customer = await api.NewCustomerClient();
        var (delivered, ordered) = (await api.NewBook(warehouseStock: 1), await api.NewBook(warehouseStock: 1));
        var (returned, borrowed) = (await api.NewBook(warehouseStock: 1), await api.NewBook(warehouseStock: 1));
        await api.Deliver(customer, delivered);
        await api.Order(customer, ordered);
        foreach (var book in new[] { returned, borrowed })
        {
            await api.Restock(employee, book, copiesForSale: 0, libraryCopies: 1);
            var loan = await employee.Create("/api/Loans", new { bookId = book, customerEmail = await customer.Email() });
            if (book == returned)
                (await employee.PostAsync($"/api/Loans/{loan.Number()}/return", null)).EnsureSuccessStatusCode();
        }
        await customer.Create("/api/Rating", new { bookId = delivered, score = 3 }); // stays: it can be changed

        var books = await customer.Json("/api/Rating/eligible");

        Assert.Equal([delivered, returned, borrowed], books.EnumerateArray().Select(b => b.GetInt32()).Order());
    }

    [Fact]
    public async Task The_sample_ratings_are_of_books_the_customer_had()
    {
        var customer = await api.DemoCustomer();

        var had = (await customer.Json("/api/Rating/eligible")).EnumerateArray().Select(b => b.GetInt32()).ToList();

        var rated = (await customer.Items("/api/Rating/mine")).Select(r => r.Number("bookId")).ToList();
        Assert.NotEmpty(rated);
        Assert.Subset(had.ToHashSet(), rated.ToHashSet());
    }

    // Past every rule the code has, so only the database can be what refuses.
    [Fact]
    public async Task The_database_itself_refuses_a_second_rating_of_the_same_book()
    {
        var customer = await api.NewCustomerClient();
        var book = await api.NewBook(warehouseStock: 1);
        await api.Deliver(customer, book);
        var rating = await customer.Create("/api/Rating", new { bookId = book, score = 4 });

        var refused = await Assert.ThrowsAsync<PostgresException>(() => api.RunSql($"""
            INSERT INTO "Ratings" ("BookId", "CustomerId", "Score", "CreatedAt")
            VALUES ({book}, {rating.Number("customerId")}, 1, now())
            """));

        Assert.Equal(PostgresErrorCodes.UniqueViolation, refused.SqlState);
    }

    private static async Task<(double Score, int Count)> Average(HttpClient app, int book)
    {
        var details = await app.Json($"/api/Books/{book}");
        return (details.GetProperty("averageRating").GetDouble(), details.Number("ratingsCount"));
    }

    private static Task<HttpStatusCode> Rate(HttpClient customer, int book, object? score) =>
        customer.Status(HttpMethod.Post, "/api/Rating", new { bookId = book, score });
}
