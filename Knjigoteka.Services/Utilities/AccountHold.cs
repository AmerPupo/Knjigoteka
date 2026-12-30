using Knjigoteka.Services.Database;
using Microsoft.EntityFrameworkCore;

namespace Knjigoteka.Services.Utilities
{
    public static class AccountHold
    {
        /// <summary>
        /// Locks the account's own row until the transaction ends, so two requests from one customer
        /// at once are handled one after the other.
        /// </summary>
        public static Task HoldAccountAsync(this DatabaseContext db, int accountId) =>
            db.Database.ExecuteSqlAsync($"""SELECT 1 FROM "Accounts" WHERE "Id" = {accountId} FOR NO KEY UPDATE""");
    }
}
