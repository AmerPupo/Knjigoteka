using System.Linq.Expressions;
using Knjigoteka.Model.Entities;
using Knjigoteka.Services.Database;
using Microsoft.EntityFrameworkCore;

namespace Knjigoteka.Services.Utilities
{
    /// <summary>What changes once a branch or a book is on its way out.</summary>
    public static class Closing
    {
        /// <summary>
        /// A branch under notice takes on nothing new, and neither does one already removed.
        /// Call inside the transaction that saves the new record.
        /// </summary>
        public static async Task EnsureNotClosingAsync(this DatabaseContext db, int branchId)
        {
            await db.HoldBranchAsync(branchId);
            if (await db.Branches.AnyAsync(b => b.Id == branchId && (b.ClosingAnnouncedAt != null || b.IsRemoved)))
                throw new RefusedException("This branch is closing.");
        }

        /// <summary>For changing what is already at a branch. Call inside the transaction that changes it.</summary>
        public static async Task EnsureNotRemovedAsync(this DatabaseContext db, int branchId)
        {
            await db.HoldBranchAsync(branchId);
            if (await db.Branches.AnyAsync(b => b.Id == branchId && b.IsRemoved))
                throw new RefusedException("This branch has been removed.");
        }

        // A notice or removal happening at the same moment is waited for, or waits until the transaction ends.
        private static Task HoldBranchAsync(this DatabaseContext db, int branchId) =>
            db.Database.ExecuteSqlAsync($"""SELECT 1 FROM "Branches" WHERE "Id" = {branchId} FOR SHARE""");

        /// <summary>
        /// The loans that have to come back. A removed branch's books are the customer's to keep,
        /// so nothing that limits, chases or penalises a customer counts them.
        /// </summary>
        public static IQueryable<Loan> ToReturn(this IQueryable<Loan> loans) =>
            loans.Where(l => l.ReturnedAt == null && !l.Branch.IsRemoved);

        /// <summary>
        /// For copies that shouldn't arrive any more: what is only asked for is rejected, and what was
        /// already sent goes back to the central warehouse. Call inside a transaction.
        /// </summary>
        public static async Task CancelRestocksAsync(this DatabaseContext db,
            Expression<Func<RestockRequest, bool>> which)
        {
            var requests = db.RestockRequests.Where(which);
            await requests.Where(r => r.Status == RestockRequestStatus.Pending)
                .ExecuteUpdateAsync(set => set.SetProperty(r => r.Status, RestockRequestStatus.Rejected));

            var sent = await requests.AsNoTracking()
                .Where(r => r.Status == RestockRequestStatus.Approved)
                .ToListAsync();
            foreach (var request in sent)
            {
                // Only if still on the way at this moment, so copies just received aren't counted twice.
                var turnedBack = await requests
                    .Where(r => r.Id == request.Id && r.Status == RestockRequestStatus.Approved)
                    .ExecuteUpdateAsync(set => set.SetProperty(r => r.Status, RestockRequestStatus.Returned));
                if (turnedBack > 0)
                    await db.Books.Where(b => b.Id == request.BookId).ExecuteUpdateAsync(set =>
                        set.SetProperty(b => b.WarehouseStock, b => b.WarehouseStock + request.QuantityRequested));
            }
        }
    }
}
