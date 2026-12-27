using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Text.Json;
using Microsoft.AspNetCore.Mvc.Testing;
using Testcontainers.PostgreSql;

namespace Knjigoteka.Tests;

/// <summary>The real API, running in memory against a new, empty Postgres in Docker.</summary>
public class ApiFixture : IAsyncLifetime
{
    private readonly PostgreSqlContainer _db = new PostgreSqlBuilder("postgres:17").Build();
    private WebApplicationFactory<Program> _api = null!;

    public async Task InitializeAsync()
    {
        await _db.StartAsync();

        Environment.SetEnvironmentVariable("ConnectionStrings__DefaultConnection", _db.GetConnectionString());
        Environment.SetEnvironmentVariable("Jwt__Key", "a-key-used-only-by-the-automatic-tests");
        Environment.SetEnvironmentVariable("Jwt__Issuer", "KnjigotekaApi");
        Environment.SetEnvironmentVariable("Jwt__Audience", "KnjigotekaClient");
        Environment.SetEnvironmentVariable("Jwt__ExpireMinutes", "60");
        Environment.SetEnvironmentVariable("Stripe__SecretKey", "sk_test_not_a_real_key");

        _api = new WebApplicationFactory<Program>();
    }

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

    public Task<HttpClient> Admin() => ClientFor("admin@knjigoteka.local", "Admin123!");

    public Task<HttpClient> Employee() => ClientFor("employee@knjigoteka.local", "Employee123!");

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

[CollectionDefinition(Name)]
public class ApiCollection : ICollectionFixture<ApiFixture>
{
    public const string Name = "api";
}
