using Knjigoteka.Model;
using Knjigoteka.Model.Entities;
using Knjigoteka.Model.Helpers;
using Knjigoteka.Model.Requests;
using Knjigoteka.Model.Responses;
using Knjigoteka.Model.SearchObjects;
using Knjigoteka.Services.Database;
using Knjigoteka.Services.Interfaces;
using Knjigoteka.Services.Utilities;
using Microsoft.EntityFrameworkCore;
using System.Net;

namespace Knjigoteka.Services.Services
{
    public class BranchInventoryService : IBranchInventoryService
    {
        private readonly DatabaseContext _context;
        private readonly IRabbitMQService _rabbitMQ;
        private readonly IReservationService _reservations;

        public BranchInventoryService(DatabaseContext context, IRabbitMQService rabbitMQ, IReservationService reservations)
        {
            _context = context;
            _rabbitMQ = rabbitMQ;
            _reservations = reservations;
        }

        public async Task<PagedResult<BranchInventoryResponse>> GetAsync(BranchInventorySearchObject search)
        {
            await _reservations.ExpirePendingReservationsAsync(); // so an expired hold shows as free

            var q = _context.BookBranches
                .Include(bb => bb.Book).ThenInclude(b => b.Genre)
                .Include(bb => bb.Book).ThenInclude(b => b.Language)
                .Include(bb => bb.Branch).ThenInclude(b => b.City)
                .OnOffer();
            if (string.IsNullOrWhiteSpace(search.FTS)
                && search.BranchId <= 0
                && search.BookId <= 0)
            {
                throw new ArgumentException("At least one search parameter expected.");
            }


            if (search != null)
            {
                if (!string.IsNullOrWhiteSpace(search.FTS))
                {
                    q = q.Where(bb =>
                        bb.Book.Title.Contains(search.FTS) ||
                        bb.Book.Author.Contains(search.FTS));
                }
                if (search.BranchId > 0)
                    q = q.Where(bb => bb.BranchId == search.BranchId);

                if (search.BookId > 0)
                    q = q.Where(bb => bb.BookId == search.BookId);
                if (search.SupportsLoans.HasValue)
                    q = q.Where(bb => bb.SupportsLoans == search.SupportsLoans);
            }

            var page = search?.Page ?? 1;
            var pageSize = search?.PageSize ?? 10;
            var skip = (page - 1) * pageSize;

            var total = await q.CountAsync();

            var items = await q
                .OrderBy(bb => bb.Book.Title)
                .Skip(skip)
                .Take(pageSize)
                .Select(bb => new BranchInventoryResponse
                {
                    BookId = bb.BookId,
                    BranchId = bb.BranchId,
                    BranchName = bb.Branch.Name ?? "Unknown branch",
                    BranchAddress = (bb.Branch.Address ?? "Unknown address")
                                    + ((bb.Branch.City != null && bb.Branch.City.Name != null) ? ", " + bb.Branch.City.Name : ""),
                    Title = bb.Book.Title ?? "Unknown title",
                    Author = bb.Book.Author ?? "Unknown author",
                    GenreName = bb.Book.Genre != null ? bb.Book.Genre.Name ?? "Unknown genre" : "Unknown genre",
                    LanguageName = bb.Book.Language != null ? bb.Book.Language.Name ?? "Unknown language" : "Unknown language",
                    Price = bb.Book.Price,
                    PhotoEndpoint = $"/books/{bb.BookId}/photo",
                    SupportsLoans = bb.SupportsLoans,
                    LibraryCopies = bb.LibraryCopies,
                    CopiesForSale = bb.CopiesForSale
                })
                .ToListAsync();

            return new PagedResult<BranchInventoryResponse>
            {
                Items = items,
                TotalCount = total
            };
        }

        public async Task UpsertAsync(int branchId, BranchInventoryUpsert request)
        {
            if (request.LibraryCopies < 0 || request.CopiesForSale < 0)
                throw new InvalidOperationException("The number of copies can't be negative.");

            if (!await _context.Books.AnyAsync(b => b.Id == request.BookId))
                throw new KeyNotFoundException("Book not found.");

            var restockRequest = await _context.RestockRequests
                .AsNoTracking()
                .Where(r => r.BranchId == branchId
                         && r.BookId == request.BookId
                         && r.Status == RestockRequestStatus.Approved)
                .OrderBy(r => r.RequestDate)
                .FirstOrDefaultAsync();

            if (restockRequest == null)
                throw new InvalidOperationException("There is no approved restock request for this book.");

            if (request.LibraryCopies + request.CopiesForSale != restockRequest.QuantityRequested)
                throw new InvalidOperationException($"You must enter exactly {restockRequest.QuantityRequested} copies.");

            var shelf = _context.BookBranches.Where(x => x.BranchId == branchId && x.BookId == request.BookId);

            // All or nothing: the request is received only if its copies reach the branch.
            await using (var transaction = await _context.Database.BeginTransactionAsync())
            {
                // Marked only if still approved, so two receipts at once can't add the copies twice.
                var marked = await _context.RestockRequests
                    .Where(r => r.Id == restockRequest.Id && r.Status == RestockRequestStatus.Approved)
                    .ExecuteUpdateAsync(set => set.SetProperty(r => r.Status, RestockRequestStatus.Received));
                if (marked == 0)
                    throw new InvalidOperationException("These copies have already been received.");

                // Added by the database to what is there now, so a sale at the same moment isn't overwritten.
                var added = await shelf
                    .ExecuteUpdateAsync(set => set
                        .SetProperty(x => x.LibraryCopies, x => x.LibraryCopies + request.LibraryCopies)
                        .SetProperty(x => x.CopiesForSale, x => x.CopiesForSale + request.CopiesForSale)
                        .SetProperty(x => x.SupportsLoans, x => x.SupportsLoans || request.LibraryCopies > 0));

                if (added == 0)
                {
                    _context.BookBranches.Add(new BookBranch
                    {
                        BranchId = branchId,
                        BookId = request.BookId,
                        SupportsLoans = request.LibraryCopies > 0,
                        LibraryCopies = request.LibraryCopies,
                        CopiesForSale = request.CopiesForSale
                    });
                    await _context.SaveChangesAsync();
                }

                await transaction.CommitAsync();
            }

            if (await shelf.AnyAsync(x => x.LibraryCopies > 0 && x.CopiesForSale > 0))
            {
                var alerts = await _context.AvailabilityAlerts
                    .Where(a => a.BookId == request.BookId && a.BranchId == branchId)
                    .Include(a => a.Customer)
                    .ToListAsync();

                foreach (var alert in alerts)
                {
                    var payload = alert.Customer?.Email ?? "";
                    if (!string.IsNullOrEmpty(payload) && !_rabbitMQ.Publish(payload))
                        continue;
                    _context.AvailabilityAlerts.Remove(alert);
                }

                await _context.SaveChangesAsync();
            }
        }

        public async Task<List<BranchInventoryResponse>> GetAvailabilityByBookIdAsync(int bookId)
        {
            await _reservations.ExpirePendingReservationsAsync();

            var query = _context.BookBranches
                .Include(bb => bb.Book).ThenInclude(b => b.Genre)
                .Include(bb => bb.Book).ThenInclude(b => b.Language)
                .Include(bb => bb.Branch).ThenInclude(b => b.City)
                .OnOffer()
                .Where(bb => bb.BookId == bookId && (bb.CopiesForSale > 0 || bb.LibraryCopies > 0));

            var result = await query
                .OrderBy(bb => bb.BranchId)
                .Select(bb => new BranchInventoryResponse
                {
                    BookId = bb.BookId,
                    BranchId = bb.BranchId,
                    BranchName = bb.Branch.Name ?? "Unknown branch",
                    BranchAddress = (bb.Branch.Address ?? "Unknown address") +
                                   ((bb.Branch.City != null && bb.Branch.City.Name != null) ? ", " + bb.Branch.City.Name : ""),
                    Title = bb.Book.Title ?? "Unknown title",
                    Author = bb.Book.Author ?? "Unknown author",
                    GenreName = bb.Book.Genre != null ? bb.Book.Genre.Name ?? "Unknown genre" : "Unknown genre",
                    LanguageName = bb.Book.Language != null ? bb.Book.Language.Name ?? "Unknown language" : "Unknown language",
                    Price = bb.Book.Price,
                    PhotoEndpoint = $"/api/books/{bb.BookId}/photo",
                    SupportsLoans = bb.SupportsLoans,
                    LibraryCopies = bb.LibraryCopies,
                    CopiesForSale = bb.CopiesForSale
                })
                .ToListAsync();

            return result;
        }


        protected BranchInventoryResponse MapToDto(BookBranch bb)
        {
            if (bb == null)
                throw new ArgumentNullException(nameof(bb), "BookBranch cannot be null");

            return new BranchInventoryResponse
            {
                BookId = bb.BookId,
                BranchId = bb.BranchId,
                BranchName = bb.Branch?.Name ?? "Unknown branch",
                BranchAddress = (bb.Branch?.Address ?? "Unknown address") +
                              ((bb.Branch?.City?.Name != null) ? ", " + bb.Branch.City.Name : ""),
                Title = bb.Book?.Title ?? "Unknown title",
                Author = bb.Book?.Author ?? "Unknown author",
                GenreName = bb.Book?.Genre?.Name ?? "Unknown genre",
                LanguageName = bb.Book?.Language?.Name ?? "Unknown language",
                Price = bb.Book?.Price ?? 0,
                PhotoEndpoint = $"/books/{bb.BookId}/photo",
                SupportsLoans = bb.SupportsLoans,
                LibraryCopies = bb.LibraryCopies,
                CopiesForSale = bb.CopiesForSale
            };
        }
    }
}