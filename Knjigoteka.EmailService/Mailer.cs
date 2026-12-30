using MailKit;
using MailKit.Net.Smtp;
using MimeKit;

namespace Knjigoteka.EmailService;

public interface IMailer
{
    /// <summary>Throws when the email didn't go out.</summary>
    Task SendAsync(string to, string subject, string text);
}

public class SmtpMailer(IConfiguration config) : IMailer
{
    public async Task SendAsync(string to, string subject, string text)
    {
        string Setting(string name) => config[name] is { Length: > 0 } value
            ? value
            : throw new InvalidOperationException($"{name} is not set.");

        var username = Setting("SMTP_USERNAME");
        var email = new MimeMessage
        {
            Subject = subject,
            Body = new TextPart("plain") { Text = text },
        };
        email.From.Add(new MailboxAddress("Knjigoteka", username));
        email.To.Add(MailboxAddress.Parse(to));

        using var smtp = new SmtpClient { Timeout = 30_000 };
        await smtp.ConnectAsync(Setting("SMTP_HOST"), int.Parse(Setting("SMTP_PORT")));
        // A local mail catcher takes mail without a login, and offers none.
        if (smtp.Capabilities.Contains(SmtpCapability.Authentication))
        {
            if (!smtp.IsSecure)
                throw new InvalidOperationException("The mail server offers no encryption, so the password isn't sent.");
            await smtp.AuthenticateAsync(username, Setting("SMTP_PASSWORD"));
        }
        await smtp.SendAsync(new SendRequest(email));
        await smtp.DisconnectAsync(true);
    }
}
