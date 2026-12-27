using MailKit.Net.Smtp;
using Microsoft.Extensions.Configuration;
using MimeKit;
using System.Net.Mail;

public class EmailService
{
    private readonly IConfiguration _configuration;

    public EmailService(IConfiguration configuration)
    {
        _configuration = configuration;
    }

    public void SendEmail(string recipientEmail, string subject, string message)
    {
        var emailMessage = new MimeMessage();
        var smtpPort = int.Parse(_configuration["SMTP_PORT"] ?? throw new InvalidOperationException("SMTP_PORT is not set"));
        var smtpHost = Environment.GetEnvironmentVariable("SMTP_HOST") ?? throw new InvalidOperationException("SMTP_HOST is not set");


        var fromEmail = _configuration["SMTP_USERNAME"] ?? throw new InvalidOperationException("SMTP_USERNAME is not set");

        emailMessage.From.Add(new MailboxAddress("Knjigoteka notifications", fromEmail));
        emailMessage.To.Add(new MailboxAddress("Customer", recipientEmail));
        emailMessage.Subject = subject;
        emailMessage.Body = new TextPart("plain")
        {
            Text = message
        };

        using var client = new MailKit.Net.Smtp.SmtpClient();
        try
        {
            client.Connect(smtpHost, smtpPort, false);

            var smtpPass = _configuration["SMTP_PASSWORD"] ?? throw new InvalidOperationException("SMTP_PASSWORD is not set");
            var smtpUser = _configuration["SMTP_USERNAME"] ?? throw new InvalidOperationException("SMTP_USERNAME is not set");

            client.Authenticate(smtpUser, smtpPass);

            client.Send(emailMessage);
        }
        catch (Exception ex)
        {
            Console.WriteLine($"An error occurred while sending email to {recipientEmail}: {ex.Message}");
        }
        finally
        {
            client.Disconnect(true);
            client.Dispose();
        }
    }
}