using System.Buffers.Text;
using System.Security.Cryptography;
using System.Text;
using Microsoft.IdentityModel.JsonWebTokens;
using Microsoft.IdentityModel.Tokens;

namespace Knjigoteka.EmailService;

/// <summary>
/// Anyone can reach this service, so only what QStash signed is acted on:
/// https://upstash.com/docs/qstash/howto/signature
/// </summary>
public class QueueSignature
{
    private readonly string _url;
    private readonly TokenValidationParameters _rules;

    public QueueSignature(IConfiguration config)
    {
        string Setting(string name) => config[name] is { Length: > 0 } value
            ? value
            : throw new InvalidOperationException($"{name} is not set.");

        _url = Setting("EMAIL_SERVICE_URL");
        _rules = new()
        {
            ValidIssuer = "Upstash",
            ValidateAudience = false, // QStash names the destination as the subject instead
            // Two keys, so that one can be replaced without losing messages.
            IssuerSigningKeys = new[] { Setting("QSTASH_CURRENT_SIGNING_KEY"), Setting("QSTASH_NEXT_SIGNING_KEY") }
                .Select(key => new SymmetricSecurityKey(Encoding.UTF8.GetBytes(key))).ToList(),
            ValidAlgorithms = [SecurityAlgorithms.HmacSha256],
            ClockSkew = TimeSpan.FromSeconds(30),
        };
    }

    public async Task<bool> SignedAsync(string token, byte[] body)
    {
        var result = await new JsonWebTokenHandler().ValidateTokenAsync(token, _rules);

        // Signed for this address and for exactly this message, not one copied from somewhere else.
        return result.IsValid
            && result.Claims.TryGetValue("sub", out var subject) && subject as string == _url
            && result.Claims.TryGetValue("body", out var hash)
            && (hash as string)?.TrimEnd('=') == Base64Url.EncodeToString(SHA256.HashData(body));
    }
}
