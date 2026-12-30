using System.Text;
using System.Text.Json;

namespace Knjigoteka.EmailService;

/// <summary>What happened, as the API publishes it. The key is the same for the same event.</summary>
public record EmailMessage(string Key, string Type, string To, string Name, string Book, string Branch);

public class Program
{
    public static async Task Main(string[] args)
    {
        var builder = WebApplication.CreateBuilder(args);
        builder.Services.AddSingleton<QueueSignature>();
        builder.Services.AddSingleton<SentEmails>();
        builder.Services.AddSingleton<IMailer, SmtpMailer>(); // a test swaps in a fake one

        var app = builder.Build();

        // Both at once, not on the first message: a service that can't work must not look like it is running.
        app.Services.GetRequiredService<QueueSignature>();
        await app.Services.GetRequiredService<SentEmails>().CreateTableAsync();

        // The queue calls this for every message. Anything but success makes it try again later.
        app.MapPost("/emails", async (HttpRequest request, QueueSignature queue, SentEmails sent, IMailer mailer) =>
        {
            using var body = new MemoryStream();
            await request.Body.CopyToAsync(body); // signed exactly as sent
            var bytes = body.ToArray();
            if (!await queue.IsSignedAsync(request.Headers["Upstash-Signature"].ToString(), bytes))
                return Results.Unauthorized();

            var message = JsonSerializer.Deserialize<EmailMessage>(Encoding.UTF8.GetString(bytes), JsonSerializerOptions.Web)!;
            var (subject, text) = Compose(message);
            await sent.OnceAsync(message.Key, () => mailer.SendAsync(message.To, subject, text));
            return Results.Ok();
        });

        await app.RunAsync();
    }

    private static (string Subject, string Text) Compose(EmailMessage message) => message.Type switch
    {
        "availability-alert" => (
            $"\"{message.Book}\" is free at {message.Branch}",
            $"""
            Hi {message.Name},

            A library copy of "{message.Book}" is free at the {message.Branch} branch.

            This email doesn't hold it: whoever reserves it first gets it.

            Knjigoteka
            """),
        _ => throw new InvalidOperationException($"There is no email for \"{message.Type}\"."),
    };
}
