using Knjigoteka.Model.Entities;
using Knjigoteka.Services.Database;
using Microsoft.EntityFrameworkCore;

namespace Knjigoteka.Services.Utilities
{
    // The database changes the number of library copies in one step, so no change can overwrite another.
    public static class LibraryCopyChanges
    {
        /// <summary>A branch's copies of one book.</summary>
        public static IQueryable<BookBranch> Shelf(this DatabaseContext db, int branchId, int bookId) =>
            db.BookBranches.Where(b => b.BranchId == branchId && b.BookId == bookId);

        /// <summary>What can still be found, sold or lent: neither the book nor the branch has been removed.</summary>
        public static IQueryable<BookBranch> OnOffer(this IQueryable<BookBranch> shelf) =>
            shelf.Where(b => !b.Book.IsRemoved && !b.Branch.IsRemoved);

        /// <summary>False when no copy is free, so the last one goes to only one person.</summary>
        public static async Task<bool> TakeLibraryCopyAsync(this IQueryable<BookBranch> shelf) =>
            await shelf.Where(b => b.LibraryCopies > 0)
                .ExecuteUpdateAsync(set => set.SetProperty(b => b.LibraryCopies, b => b.LibraryCopies - 1)) > 0;

        public static Task ReturnLibraryCopyAsync(this IQueryable<BookBranch> shelf) =>
            shelf.ExecuteUpdateAsync(set => set.SetProperty(b => b.LibraryCopies, b => b.LibraryCopies + 1));
    }
}
