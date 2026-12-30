using System.Collections.Concurrent;
using System.Net;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;

namespace Knjigoteka.Tests;

/// <summary>Stripe is faked where the API's calls leave it, so what would be sent is what a test sees.</summary>
public class FakeStripe : HttpMessageHandler
{
    public const string WebhookSecret = "whsec_used_only_by_the_automatic_tests";

    /// <summary>The payments asked for: what was sent for each, by its id.</summary>
    public ConcurrentDictionary<string, Dictionary<string, string>> Payments { get; } = new();

    /// <summary>What was sent for each refund that went through.</summary>
    public ConcurrentQueue<Dictionary<string, string>> Refunds { get; } = new();

    /// <summary>The key the last call was made with.</summary>
    public string? Key { get; private set; }

    /// <summary>While on, every call fails.</summary>
    public bool Down { get; set; }

    /// <summary>While on, no call gets through at all.</summary>
    public bool Unreachable { get; set; }

    public int RefundsOf(string payment) => Refunds.Count(r => r["payment_intent"] == payment);

    protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
    {
        Key = request.Headers.Authorization?.Parameter;
        var sent = (await request.Content!.ReadAsStringAsync(cancellationToken)).Split('&')
            .Select(pair => pair.Split('=', 2).Select(part => Uri.UnescapeDataString(part.Replace('+', ' '))).ToArray())
            .ToDictionary(pair => pair[0], pair => pair[1]);

        if (Unreachable)
            throw new HttpRequestException("No route to Stripe.");
        if (Down)
            return Error(HttpStatusCode.InternalServerError, "api_error");

        switch (request.RequestUri!.AbsolutePath)
        {
            case "/v1/payment_intents":
                var id = $"pi_{Guid.NewGuid():N}";
                Payments[id] = sent;
                return Answer(HttpStatusCode.OK, new { id, @object = "payment_intent", client_secret = $"{id}_secret_test" });
            case "/v1/refunds":
                if (RefundsOf(sent["payment_intent"]) > 0)
                    return Error(HttpStatusCode.BadRequest, "charge_already_refunded");
                Refunds.Enqueue(sent);
                return Answer(HttpStatusCode.OK, new { id = $"re_{Guid.NewGuid():N}", @object = "refund" });
            default:
                return Error(HttpStatusCode.NotFound, "resource_missing");
        }
    }

    private static HttpResponseMessage Error(HttpStatusCode status, string code) =>
        Answer(status, new { error = new { type = "invalid_request_error", code, message = code } });

    private static HttpResponseMessage Answer(HttpStatusCode status, object body) =>
        new(status) { Content = new StringContent(JsonSerializer.Serialize(body), Encoding.UTF8, "application/json") };

    /// <summary>What Stripe sends the API when a payment goes through, signed the way Stripe signs it.</summary>
    public static HttpRequestMessage Confirmation(string payment, string secret = WebhookSecret,
        DateTimeOffset? signedAt = null)
    {
        var body = JsonSerializer.Serialize(new
        {
            id = $"evt_{Guid.NewGuid():N}",
            @object = "event",
            api_version = "2020-08-27", // an account's version is rarely the library's
            type = "payment_intent.succeeded",
            request = new { id = (string?)null }, // every real event has it, and the library reads it
            data = new { @object = new { id = payment, @object = "payment_intent" } },
        });
        var time = (signedAt ?? DateTimeOffset.UtcNow).ToUnixTimeSeconds();
        var signature = Convert.ToHexStringLower(
            HMACSHA256.HashData(Encoding.UTF8.GetBytes(secret), Encoding.UTF8.GetBytes($"{time}.{body}")));

        var request = new HttpRequestMessage(HttpMethod.Post, "/api/Stripe/webhook")
        {
            Content = new StringContent(body, Encoding.UTF8, "application/json"),
        };
        request.Headers.Add("Stripe-Signature", $"t={time},v1={signature}");
        return request;
    }
}
