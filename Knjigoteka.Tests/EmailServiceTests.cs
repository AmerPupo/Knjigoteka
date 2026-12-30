using System.Buffers.Text;
using System.Collections.Concurrent;
using System.Net;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using Knjigoteka.EmailService;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.AspNetCore.TestHost;
using Microsoft.Extensions.DependencyInjection;

namespace Knjigoteka.Tests;

/// <summary>The email service, called the way the queue calls it, with the sending of email faked.</summary>
[Collection(ApiCollection.Name)]
public class EmailServiceTests : IDisposable
{
    private const string CurrentKey = "sig_current_key_of_the_automatic_tests";
    private const string NextKey = "sig_next_key_of_the_automatic_tests___";

    private readonly ApiFixture _api;
    private readonly FakeMailer _mail = new();
    private readonly WebApplicationFactory<EmailService.Program> _service;
    private readonly HttpClient _queue;

    public EmailServiceTests(ApiFixture api)
    {
        _api = api;
        _service = new WebApplicationFactory<EmailService.Program>().WithWebHostBuilder(host => host
            .UseSetting("ConnectionStrings:DefaultConnection", api.ConnectionString) // the API's database, as online
            .UseSetting("QSTASH_CURRENT_SIGNING_KEY", CurrentKey)
            .UseSetting("QSTASH_NEXT_SIGNING_KEY", NextKey)
            .UseSetting("EMAIL_SERVICE_URL", FakeQueue.EmailServiceUrl)
            .ConfigureTestServices(services => services.AddSingleton<IMailer>(_mail)));
        _queue = _service.CreateClient();
    }

    public void Dispose() => _service.Dispose();

    [Fact]
    public async Task The_message_the_API_publishes_becomes_one_email_naming_the_book_and_the_branch()
    {
        var admin = await _api.Admin();
        var book = await _api.NewBook(warehouseStock: 1);
        var (branch, _) = await _api.Branches();
        await _api.Restock(await _api.Employee(), book, 0, 1);
        var holder = await _api.NewCustomerClient();
        var reservation = await holder.Create("/api/Reservations", new { bookId = book, branchId = branch });
        var customer = await _api.NewCustomerClient();
        await customer.Create("/api/AvailabilityAlert", new { bookId = book, branchId = branch });
        await holder.DeleteAsync($"/api/Reservations/{reservation.Number()}/cancel");
        var address = await customer.Email();
        var published = _api.Queue.Published.Single(sent => sent.Body.Contains(address)).Body;

        Assert.Equal(HttpStatusCode.OK, await Deliver(published));

        var email = Assert.Single(_mail.Sent);
        Assert.Equal(address, email.To);
        var title = (await admin.Json($"/api/Books/{book}")).GetProperty("title").GetString()!;
        var branchName = (await admin.Json($"/api/Branches/{branch}")).GetProperty("name").GetString()!;
        Assert.Contains(title, email.Subject);
        Assert.Contains(branchName, email.Subject);
        Assert.Contains(title, email.Text);
        Assert.Contains(branchName, email.Text);
    }

    [Fact]
    public async Task The_same_message_delivered_again_sends_nothing_more()
    {
        var message = Message();

        Assert.Equal(HttpStatusCode.OK, await Deliver(message));
        Assert.Equal(HttpStatusCode.OK, await Deliver(message));

        Assert.Single(_mail.Sent);
    }

    [Fact]
    public async Task The_same_message_delivered_twice_at_once_sends_one_email()
    {
        for (var round = 0; round < ApiCalls.RaceRounds; round++)
        {
            var message = Message();

            await Task.WhenAll(Deliver(message), Deliver(message));

            Assert.Equal(round + 1, _mail.Sent.Count);
        }
    }

    [Fact]
    public async Task An_email_that_fails_is_sent_when_the_queue_tries_again()
    {
        var message = Message();
        _mail.Down = true;

        Assert.Equal(HttpStatusCode.InternalServerError, await Deliver(message)); // what makes the queue retry
        _mail.Down = false;
        Assert.Equal(HttpStatusCode.OK, await Deliver(message));

        Assert.Single(_mail.Sent);
    }

    [Fact]
    public async Task The_queues_next_signing_key_is_accepted_too()
    {
        var message = Message();

        Assert.Equal(HttpStatusCode.OK, await Deliver(message, Signature(message, NextKey)));

        Assert.Single(_mail.Sent);
    }

    [Theory]
    [InlineData("no signature")]
    [InlineData("another key")]
    [InlineData("a changed message")]
    [InlineData("another destination")]
    [InlineData("an old signature")]
    [InlineData("another issuer")]
    public async Task What_the_queue_did_not_send_is_refused(string forgery)
    {
        var message = Message();
        var signature = forgery switch
        {
            "no signature" => null,
            "another key" => Signature(message, "sig_a_key_that_somebody_else_made_up_"),
            "a changed message" => Signature(Message()),
            "another destination" => Signature(message, url: "https://elsewhere.test/emails"),
            "an old signature" => Signature(message, signedAt: DateTimeOffset.UtcNow.AddHours(-1)),
            _ => Signature(message, issuer: "Somebody"),
        };

        Assert.Equal(HttpStatusCode.Unauthorized, await Deliver(message, signature));

        Assert.Empty(_mail.Sent);
    }

    private static string Message() => JsonSerializer.Serialize(new
    {
        key = Guid.NewGuid().ToString(),
        type = "availability-alert",
        to = "reader@example.com",
        name = "Ana",
        book = "Prokleta avlija",
        branch = "Tuzla",
    });

    private Task<HttpStatusCode> Deliver(string message) => Deliver(message, Signature(message));

    private async Task<HttpStatusCode> Deliver(string message, string? signature)
    {
        var request = new HttpRequestMessage(HttpMethod.Post, "/emails")
        {
            Content = new StringContent(message, Encoding.UTF8, "application/json"),
        };
        if (signature != null)
            request.Headers.Add("Upstash-Signature", signature);
        return (await _queue.SendAsync(request)).StatusCode;
    }

    /// <summary>A token signed the way QStash documents it, five minutes long.</summary>
    private static string Signature(string message, string key = CurrentKey, string url = FakeQueue.EmailServiceUrl,
        DateTimeOffset? signedAt = null, string issuer = "Upstash")
    {
        var at = (signedAt ?? DateTimeOffset.UtcNow).ToUnixTimeSeconds();
        var header = Encode(JsonSerializer.SerializeToUtf8Bytes(new { alg = "HS256", typ = "JWT" }));
        var claims = Encode(JsonSerializer.SerializeToUtf8Bytes(new
        {
            iss = issuer,
            sub = url,
            iat = at,
            nbf = at,
            exp = at + 300,
            jti = $"jwt_{Guid.NewGuid():N}",
            body = Encode(SHA256.HashData(Encoding.UTF8.GetBytes(message))) + "=", // QStash pads this one
        }));
        var signed = $"{header}.{claims}";
        return $"{signed}.{Encode(HMACSHA256.HashData(Encoding.UTF8.GetBytes(key), Encoding.UTF8.GetBytes(signed)))}";
    }

    private static string Encode(byte[] bytes) => Base64Url.EncodeToString(bytes);

    private class FakeMailer : IMailer
    {
        public ConcurrentQueue<(string To, string Subject, string Text)> Sent { get; } = new();

        /// <summary>While on, nothing can be sent.</summary>
        public bool Down { get; set; }

        public async Task SendAsync(string to, string subject, string text)
        {
            await Task.Delay(50); // sending takes a while, long enough for a second delivery to arrive
            if (Down)
                throw new IOException("No mail server.");
            Sent.Enqueue((to, subject, text));
        }
    }
}
