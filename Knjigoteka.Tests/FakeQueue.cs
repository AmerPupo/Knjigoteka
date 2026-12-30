using System.Collections.Concurrent;
using System.Net;
using System.Text;
using System.Text.Json;

namespace Knjigoteka.Tests;

/// <summary>The queue is faked where the API's calls leave it, so what would be sent is what a test sees.</summary>
public class FakeQueue : HttpMessageHandler
{
    public const string Url = "https://qstash.test";
    public const string Token = "a-token-used-only-by-the-automatic-tests";
    public const string EmailServiceUrl = "https://email.test/emails";

    /// <summary>Every message the queue took: where it was posted, with which token, and what it says.</summary>
    public ConcurrentQueue<(string Url, string? Token, string Body)> Published { get; } = new();

    /// <summary>While on, no call gets through at all.</summary>
    public bool Down { get; set; }

    /// <summary>How many calls were tried while it was down.</summary>
    public int Failed { get; private set; }

    /// <summary>The messages for one address.</summary>
    public List<JsonElement> To(string email) => Published
        .Select(sent => JsonSerializer.Deserialize<JsonElement>(sent.Body))
        .Where(message => message.GetProperty("to").GetString() == email)
        .ToList();

    protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
    {
        if (Down)
        {
            Failed++;
            throw new HttpRequestException("No route to the queue.");
        }

        Published.Enqueue((request.RequestUri!.ToString(), request.Headers.Authorization?.Parameter,
            await request.Content!.ReadAsStringAsync(cancellationToken)));
        return new(HttpStatusCode.Created)
        {
            Content = new StringContent("""{"messageId":"msg_test"}""", Encoding.UTF8, "application/json"),
        };
    }
}
