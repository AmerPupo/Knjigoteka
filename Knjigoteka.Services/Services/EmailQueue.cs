using System.Net.Http.Headers;
using System.Net.Http.Json;
using Knjigoteka.Model.Entities;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.Logging;

namespace Knjigoteka.Services.Services
{
    /// <summary>
    /// What happened, for the email service to turn into an email. It has a copy of this record.
    /// The key is the same for the same event, so the email is sent once.
    /// </summary>
    public record EmailMessage(string Key, string Type, string To, string Name, string Book, string Branch);

    /// <summary>QStash takes the message, calls the email service with it and tries again if that fails.</summary>
    public class EmailQueue(HttpClient http, IConfiguration config, ILogger<EmailQueue> logger)
    {
        /// <summary>False when the queue didn't take the message, so it has to be sent again later.</summary>
        public async Task<bool> SendAsync(Account to, EmailMessage message)
        {
            // A demo password is published, so nothing is ever sent to those accounts.
            if (to.IsDemo || to.IsDeactivated)
                return true;

            var token = config["QSTASH_TOKEN"];
            var emailService = config["EMAIL_SERVICE_URL"];
            if (string.IsNullOrWhiteSpace(token) || string.IsNullOrWhiteSpace(emailService))
                return false; // no queue set up here
            var queue = config["QSTASH_URL"] is { Length: > 0 } url ? url : "https://qstash.upstash.io";

            using var request = new HttpRequestMessage(HttpMethod.Post, $"{queue.TrimEnd('/')}/v2/publish/{emailService}")
            {
                Content = JsonContent.Create(message),
            };
            request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", token);

            try
            {
                using var response = await http.SendAsync(request);
                if (response.IsSuccessStatusCode)
                    return true;
                logger.LogError("The queue refused {Key}: {Status}.", message.Key, response.StatusCode);
            }
            catch (Exception error) when (error is HttpRequestException or TaskCanceledException)
            {
                logger.LogError(error, "The queue couldn't be reached for {Key}.", message.Key);
            }
            return false;
        }
    }
}
