using System.Collections.Concurrent;
using System.Data.Common;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Text.Json;
using Knjigoteka.Services.Database;
using Knjigoteka.Services.Services;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.AspNetCore.Routing;
using Microsoft.AspNetCore.TestHost;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Diagnostics;
using Microsoft.Extensions.DependencyInjection;
using Testcontainers.PostgreSql;

namespace Knjigoteka.Tests;

/// <summary>The real API, running in memory against a new, empty Postgres in Docker.</summary>
public class ApiFixture : IAsyncLifetime
{
    private readonly PostgreSqlContainer _db = new PostgreSqlBuilder("postgres:18").Build(); // the version online
    private WebApplicationFactory<Program> _api = null!;

    public const string AdminEmail = "owner@example.com";
    public const string AdminPassword = "Private-passw0rd!";

    /// <summary>The private setting the first admin is created from.</summary>
    public string AdminPasswordSetting { get; init; } = AdminPassword;

    /// <summary>Off for a test that wants to see an empty database, or a start that fails.</summary>
    public bool WithSampleData { get; init; } = true;

    /// <summary>Off for a test of the API with no queue set up.</summary>
    public bool WithQueue { get; init; } = true;

    public string StripeKey { get; init; } = "sk_test_not_a_real_key";
    public string WebhookSecret { get; init; } = FakeStripe.WebhookSecret;

    public async Task InitializeAsync()
    {
        await _db.StartAsync();

        Environment.SetEnvironmentVariable("ConnectionStrings__DefaultConnection", _db.GetConnectionString());
        Environment.SetEnvironmentVariable("Jwt__Key", "a-key-used-only-by-the-automatic-tests");
        Environment.SetEnvironmentVariable("Jwt__Issuer", "KnjigotekaApi");
        Environment.SetEnvironmentVariable("Jwt__Audience", "KnjigotekaClient");
        Environment.SetEnvironmentVariable("Jwt__ExpireMinutes", "60");
        Environment.SetEnvironmentVariable("Stripe__SecretKey", StripeKey);
        Environment.SetEnvironmentVariable("Stripe__WebhookSecret", WebhookSecret);
        // A space, not nothing: nothing would let a developer's .env give a test with no queue a real one.
        Environment.SetEnvironmentVariable("QSTASH_TOKEN", WithQueue ? FakeQueue.Token : " ");
        Environment.SetEnvironmentVariable("QSTASH_URL", FakeQueue.Url);
        Environment.SetEnvironmentVariable("EMAIL_SERVICE_URL", FakeQueue.EmailServiceUrl);
        Environment.SetEnvironmentVariable("Admin__Email", AdminEmail);
        Environment.SetEnvironmentVariable("Admin__Password", AdminPasswordSetting);

        if (WithSampleData)
            await ResetData();

        _api = new WebApplicationFactory<Program>().WithWebHostBuilder(host =>
            host.ConfigureTestServices(services =>
            {
                services
                    .ConfigureDbContext<DatabaseContext>(options => options.AddInterceptors(Sql))
                    .AddSingleton<TimeProvider>(Clock)
                    .AddSingleton<Stripe.IHttpClient>(new Stripe.SystemNetHttpClient(
                        new HttpClient(Payments), maxNetworkRetries: 0, enableTelemetry: false));
                services.AddHttpClient<EmailQueue>().ConfigurePrimaryHttpMessageHandler(() => Queue);
            }));

        // Started now, while the settings above are this fixture's: another one would change them.
        // Without sample data the start is left to the test, which may expect it to fail.
        if (WithSampleData)
            _ = _api.Server;
    }

    /// <summary>What the API asked the queue to deliver.</summary>
    public FakeQueue Queue { get; } = new();

    public string ConnectionString => _db.GetConnectionString();

    /// <summary>The queries the API sends to its database.</summary>
    public SqlLog Sql { get; } = new();

    /// <summary>The clock the API reads for how long a reservation or an unpaid order lasts.</summary>
    public TestClock Clock { get; } = new();

    /// <summary>What the API asked Stripe to do.</summary>
    public FakeStripe Payments { get; } = new();

    /// <summary>The owner's command, run the way the container runs it.</summary>
    public static Task ResetData() => Task.Run(() =>
        typeof(Program).Assembly.EntryPoint!.Invoke(null, [new[] { "reset-data" }]));

    /// <summary>Every endpoint the running API answers, as "GET api/Books/{id}".</summary>
    public IEnumerable<string> Endpoints() => _api.Services.GetRequiredService<EndpointDataSource>().Endpoints
        .OfType<RouteEndpoint>()
        .SelectMany(e => e.Metadata.GetRequiredMetadata<HttpMethodMetadata>().HttpMethods
            .Select(method => $"{method} {e.RoutePattern.RawText}"));

    /// <summary>
    /// A database that has been in use has statistics about its tables, and Postgres then reads small ones
    /// differently. Gathers them now, so a test sees what a running system would.
    /// </summary>
    public Task GatherDatabaseStatistics() => _db.ExecScriptAsync("ANALYZE;");

    /// <summary>An app with nobody logged in.</summary>
    public HttpClient NewClient() => _api.CreateClient();

    /// <summary>Registers a new customer and returns an app logged in as them.</summary>
    public async Task<HttpClient> NewCustomerClient()
    {
        var client = NewClient();
        var email = $"{Guid.NewGuid():N}@example.com";

        (await Register(client, email)).EnsureSuccessStatusCode();
        await LogIn(client, email);
        return client;
    }

    /// <summary>Registers a new account, makes it an employee of the branch and logs it in.</summary>
    public async Task<TestEmployee> NewEmployee(int branchId)
    {
        var app = NewClient();
        var email = $"{Guid.NewGuid():N}@example.com";
        (await Register(app, email)).EnsureSuccessStatusCode();
        await LogIn(app, email);

        var accountId = (await app.Json("/api/Account/me")).Number();
        var employee = await (await Admin()).Create("/api/Employee", new { accountId, branchId });
        await LogIn(app, email); // a new role needs a new login

        return new TestEmployee(app, email, accountId, employee.Number());
    }

    /// <summary>The branch of the sample employee, and the other one.</summary>
    public async Task<(int Home, int Away)> Branches()
    {
        var home = (await (await Employee()).Json("/api/Account/me")).Number("branchId");
        var away = (await (await Admin()).Items("/api/Branches")).Select(b => b.Number()).First(id => id != home);
        return (home, away);
    }

    /// <summary>A book of its own, so a test's stock isn't shared with other tests.</summary>
    public async Task<int> NewBook(int warehouseStock, Dictionary<string, object?>? changes = null)
    {
        var admin = await Admin();
        var book = await NewBookRequest(warehouseStock);
        foreach (var (field, value) in changes ?? [])
            book[field] = value;
        return (await admin.Create("/api/Books", book)).Number();
    }

    /// <summary>What the admin's app sends to add a book.</summary>
    public async Task<Dictionary<string, object?>> NewBookRequest(int warehouseStock = 0)
    {
        var admin = await Admin();
        return new()
        {
            ["title"] = $"Book {Guid.NewGuid():N}",
            ["author"] = "Test Author",
            ["genreId"] = (await admin.Items("/api/Genres"))[0].Number(),
            ["languageId"] = (await admin.Items("/api/Languages"))[0].Number(),
            ["isbn"] = "9789958000000",
            ["year"] = 2000,
            ["warehouseStock"] = warehouseStock,
            ["shortDescription"] = "For a test.",
            ["price"] = 10,
        };
    }

    /// <summary>A branch of its own, so a test can remove it.</summary>
    public async Task<int> NewBranch(int? cityId = null)
    {
        var branch = await NewBranchRequest();
        branch["cityId"] = cityId ?? branch["cityId"];
        return (await (await Admin()).Create("/api/Branches", branch)).Number();
    }

    /// <summary>What the admin's app sends to add a branch.</summary>
    public async Task<Dictionary<string, object?>> NewBranchRequest() => new()
    {
        ["name"] = $"Branch {Guid.NewGuid():N}",
        ["cityId"] = (await (await Admin()).Items("/api/City"))[0].Number(),
        ["address"] = "Test 1",
        ["phoneNumber"] = "035-000-000",
        ["openingTime"] = "08:00:00",
        ["closingTime"] = "20:00:00",
    };

    /// <summary>Gives the closing notice as if it had been a week ago, so the branch can be removed now.</summary>
    public async Task GiveClosingNoticeAWeekAgo(int branch)
    {
        var admin = await Admin();
        var stopped = Clock.StoppedAt;
        Clock.StoppedAt = Clock.GetUtcNow().AddDays(-7);
        (await admin.PostAsync($"/api/Branches/{branch}/closing-notice", null)).EnsureSuccessStatusCode();
        Clock.StoppedAt = stopped;
    }

    /// <summary>Moves copies from the central warehouse to the employee's branch, the way staff do it.</summary>
    public async Task Restock(HttpClient employee, int bookId, int copiesForSale, int libraryCopies = 0)
    {
        var request = await employee.Create("/api/RestockRequests",
            new { bookId, quantityRequested = copiesForSale + libraryCopies });
        (await (await Admin()).PostAsync($"/api/RestockRequests/{request.Number()}/approve", null))
            .EnsureSuccessStatusCode();
        (await employee.PutAsJsonAsync("/api/branches/inventory", new { bookId, copiesForSale, libraryCopies }))
            .EnsureSuccessStatusCode();
    }

    /// <summary>Someone else reserves a copy. An alert can only be asked for when none is free.</summary>
    public async Task TakeCopy(int bookId, int branchId) =>
        await (await NewCustomerClient()).Create("/api/Reservations", new { bookId, branchId });

    /// <summary>The customer orders one copy, paying cash. Returns the order's id.</summary>
    public async Task<int> Order(HttpClient customer, int bookId)
    {
        await customer.Create("/api/Cart", new { bookId, quantity = 1 });
        return (await customer.Create("/api/Order/checkout", new { deliveryAddress = "Test 1" })).Number();
    }

    /// <summary>The customer receives the book: they order it and the admin takes it to delivered.</summary>
    public async Task Deliver(HttpClient customer, int bookId)
    {
        var order = await Order(customer, bookId);
        var admin = await Admin();
        foreach (var step in new[] { "approve", "ship", "deliver" })
            (await admin.PostAsync($"/api/Order/{order}/{step}", null)).EnsureSuccessStatusCode();
    }

    /// <summary>Straight into the database, past every rule the code has.</summary>
    public async Task RunSql(string sql)
    {
        using var scope = _api.Services.CreateScope();
        await scope.ServiceProvider.GetRequiredService<DatabaseContext>().Database.ExecuteSqlRawAsync(sql);
    }

    /// <summary>
    /// Makes the change without saving it, as another request still in progress would, sends the requests,
    /// and then saves it.
    /// </summary>
    public async Task<T> SendDuring<T>(string uncommittedSql, Func<Task<T>> send)
    {
        using var scope = _api.Services.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<DatabaseContext>();
        await using var transaction = await db.Database.BeginTransactionAsync();
        await db.Database.ExecuteSqlRawAsync(uncommittedSql);
        var sent = send();
        await Task.WhenAny(sent, Task.Delay(TimeSpan.FromSeconds(2))); // long enough to get as far as waiting
        await transaction.CommitAsync();
        return await sent;
    }

    /// <summary>Straight into the database: no endpoint deactivates an account until deleting one is built.</summary>
    public async Task Deactivate(int accountId)
    {
        using var scope = _api.Services.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<DatabaseContext>();
        (await db.Accounts.FindAsync(accountId))!.IsDeactivated = true;
        await db.SaveChangesAsync();
    }

    public Task<HttpClient> Admin() => ClientFor(AdminEmail, AdminPassword);

    public Task<HttpClient> Employee() => ClientFor(DemoEmployeeEmail, DemoEmployeePassword);

    // Published in the README.
    public const string DemoEmployeeEmail = "demo.employee@knjigoteka.local";
    public const string DemoEmployeePassword = "DemoEmployee1!";
    public const string DemoCustomerEmail = "demo.customer@knjigoteka.local";
    public const string DemoCustomerPassword = "DemoCustomer1!";

    public Task<HttpClient> DemoCustomer() => ClientFor(DemoCustomerEmail, DemoCustomerPassword);

    private async Task<HttpClient> ClientFor(string email, string password)
    {
        var client = NewClient();
        await LogIn(client, email, password);
        return client;
    }

    public const string Password = "Passw0rd!";

    public static Task<HttpResponseMessage> Register(HttpClient client, string email) =>
        client.PostAsJsonAsync("/api/Account/register",
            new { firstName = "Test", lastName = "Customer", email, password = Password });

    public static async Task LogIn(HttpClient client, string email, string password = Password)
    {
        var response = await client.PostAsJsonAsync("/api/Account/login", new { email, password });
        response.EnsureSuccessStatusCode();
        var token = (await response.Content.ReadFromJsonAsync<JsonElement>()).GetProperty("token").GetString();
        client.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", token);
    }

    public async Task DisposeAsync()
    {
        await _api.DisposeAsync();
        await _db.DisposeAsync();
    }
}

public record TestEmployee(HttpClient App, string Email, int AccountId, int EmployeeId);

/// <summary>The real time, until a test stops the clock at a moment of its own.</summary>
public class TestClock : TimeProvider
{
    public DateTimeOffset? StoppedAt { get; set; }
    public override DateTimeOffset GetUtcNow() => StoppedAt ?? base.GetUtcNow();
}

/// <summary>For what no answer shows: which columns a request made the database read.</summary>
public class SqlLog : DbCommandInterceptor
{
    private readonly ConcurrentQueue<string> _reads = new();

    public IReadOnlyCollection<string> Reads => _reads;
    public void Clear() => _reads.Clear();

    public override ValueTask<InterceptionResult<DbDataReader>> ReaderExecutingAsync(DbCommand command,
        CommandEventData eventData, InterceptionResult<DbDataReader> result, CancellationToken cancellationToken = default)
    {
        _reads.Enqueue(command.CommandText);
        return ValueTask.FromResult(result);
    }
}

[CollectionDefinition(Name)]
public class ApiCollection : ICollectionFixture<ApiFixture>
{
    public const string Name = "api";
}
