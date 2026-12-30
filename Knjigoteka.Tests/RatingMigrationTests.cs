using Knjigoteka.Services.Database;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.EntityFrameworkCore.Migrations;
using Testcontainers.PostgreSql;

namespace Knjigoteka.Tests;

/// <summary>The API used to accept a second rating, so a database in use may hold some.</summary>
public class RatingMigrationTests
{
    [Fact]
    public async Task Of_a_doubled_rating_only_the_newest_is_kept()
    {
        await using var postgres = new PostgreSqlBuilder("postgres:18").Build();
        await postgres.StartAsync();
        await using var db = new DatabaseContext(
            new DbContextOptionsBuilder().UseNpgsql(postgres.GetConnectionString()).Options);
        var migrator = db.GetService<IMigrator>();
        await migrator.MigrateAsync("CardPayments"); // as it was before the rule
        await db.Database.ExecuteSqlRawAsync("""
            SET session_replication_role = replica; -- so no accounts or books are needed
            INSERT INTO "Ratings" ("BookId", "CustomerId", "Score", "CreatedAt")
            VALUES (1, 1, 2, now()), (1, 1, 5, now()), (2, 1, 3, now()), (1, 2, 4, now())
            """);

        await migrator.MigrateAsync();

        var kept = await db.Ratings.OrderBy(r => r.Id).Select(r => r.Score).ToListAsync();
        Assert.Equal([5, 3, 4], kept);
    }
}
