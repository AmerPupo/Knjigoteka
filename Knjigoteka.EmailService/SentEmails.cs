using Npgsql;

namespace Knjigoteka.EmailService;

/// <summary>
/// Which messages have been sent. The queue can deliver one twice, and this service sleeps when idle,
/// so it is kept in the database, in a table only this service uses.
/// </summary>
public class SentEmails(IConfiguration config) : IAsyncDisposable
{
    private readonly NpgsqlDataSource _db = NpgsqlDataSource.Create(
        config.GetConnectionString("DefaultConnection") is { Length: > 0 } connection
            ? connection
            : throw new InvalidOperationException("ConnectionStrings__DefaultConnection is not set."));

    public async Task CreateTableAsync()
    {
        await using var create = _db.CreateCommand(
            """CREATE TABLE IF NOT EXISTS "SentEmails" ("Key" text PRIMARY KEY, "SentAt" timestamptz NOT NULL DEFAULT now())""");
        await create.ExecuteNonQueryAsync();
    }

    /// <summary>
    /// Runs <paramref name="send"/> unless this key has been sent. The key is taken in a transaction that is
    /// only committed when the email went out, so a failed one can be tried again, and a second delivery
    /// at the same moment waits and then finds it taken.
    /// </summary>
    public async Task OnceAsync(string key, Func<Task> send)
    {
        await using var connection = await _db.OpenConnectionAsync();
        await using var transaction = await connection.BeginTransactionAsync();
        await using var take = new NpgsqlCommand(
            """INSERT INTO "SentEmails" ("Key") VALUES ($1) ON CONFLICT DO NOTHING""", connection, transaction)
        {
            Parameters = { new() { Value = key } },
        };
        if (await take.ExecuteNonQueryAsync() == 0)
            return;

        await send();
        // shortcut: a crash right here sends the email once more; SMTP can't be asked what it already sent.
        await transaction.CommitAsync();
    }

    public ValueTask DisposeAsync() => _db.DisposeAsync();
}
