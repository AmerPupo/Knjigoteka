using Knjigoteka.Model;
using Knjigoteka.Model.Entities;
using Knjigoteka.Model.Helpers;
using Knjigoteka.Model.Requests;
using Knjigoteka.Model.Responses;
using Knjigoteka.Model.SearchObjects;
using Knjigoteka.Services.Database;
using Knjigoteka.Services.Interfaces;
using Microsoft.EntityFrameworkCore;
using RabbitMQ.Client;
using System.Net;
using System.Text;

namespace Knjigoteka.Services.Services
{
    public class BranchInventoryService : IBranchInventoryService
    {
        private readonly DatabaseContext _context;
        private readonly IRabbitMQService _rabbitMQ;
        private readonly RabbitMQ.Client.IModel _channel;
        private readonly string _queueName = Environment.GetEnvironmentVariable("RABBITMQ_QUEUE") ?? "mailqueue";

        public BranchInventoryService(DatabaseContext context, IRabbitMQService rabbitMQ)
        {
            _context = context;
            _rabbitMQ = rabbitMQ;
            _channel = rabbitMQ.GetChannel();
        }

        public async Task<PagedResult<BranchInventoryResponse>> GetAsync(BranchInventorySearchObject search)
        {
            var q = _context.BookBranches
                .Include(bb => bb.Book).ThenInclude(b => b.Genre)
                .Include(bb => bb.Book).ThenInclude(b => b.Language)
                .Include(bb => bb.Branch).ThenInclude(b => b.City)
                .AsQueryable();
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
            var book = await _context.Books
                .Include(b => b.BookBranches)
                .FirstOrDefaultAsync(b => b.Id == request.BookId)
                ?? throw new KeyNotFoundException("Book not found.");

            var bb = await _context.BookBranches
                .Include(b => b.Branch)
                .FirstOrDefaultAsync(x => x.BranchId == branchId && x.BookId == request.BookId)
                ;

            var restockRequest = await _context.RestockRequests
                .Where(r => r.BranchId == branchId
                         && r.BookId == request.BookId
                         && r.Status == RestockRequestStatus.Approved)
                .OrderBy(r => r.RequestDate)
                .FirstOrDefaultAsync();

            if (restockRequest == null)
                throw new InvalidOperationException("There is no approved restock request for this book.");

            int totalAdd = (request.LibraryCopies > 0 ? request.LibraryCopies : 0)
                         + (request.CopiesForSale > 0 ? request.CopiesForSale : 0);

            if (totalAdd != restockRequest.QuantityRequested)
                throw new InvalidOperationException($"You must enter exactly {restockRequest.QuantityRequested} copies.");

            if (bb == null)
            {
                bb = new BookBranch
                {
                    BranchId = branchId,
                    BookId = request.BookId,
                    SupportsLoans = request.LibraryCopies > 0,
                    LibraryCopies = request.LibraryCopies,
                    CopiesForSale = request.CopiesForSale
                };
                _context.BookBranches.Add(bb);
            }
            else
            {
                bb.LibraryCopies += request.LibraryCopies;
                bb.CopiesForSale += request.CopiesForSale;
                if (request.LibraryCopies > 0)
                    bb.SupportsLoans = true;
            }

            restockRequest.Status = RestockRequestStatus.Received;
            await _context.SaveChangesAsync();
            if (bb.LibraryCopies > 0 && bb.CopiesForSale > 0)
            {
                var alerts = await _context.AvailabilityAlerts
                    .Where(a => a.BookId == request.BookId && a.BranchId == branchId)
                    .Include(a => a.Customer)
                    .ToListAsync();

                foreach (var alert in alerts)
                {
                    var payload = alert.Customer?.Email ?? "";
                    if (!string.IsNullOrEmpty(payload))
                    {
                        var body = Encoding.UTF8.GetBytes(payload);

                        _channel.BasicPublish(
                            exchange: "",
                            routingKey: _queueName,
                            basicProperties: null,
                            body: body
                        );
                        Console.WriteLine($"[RabbitMQ] Published payload='{payload}' to queue='{_queueName}'");
                    }
                    _context.AvailabilityAlerts.Remove(alert);
                }

                await _context.SaveChangesAsync();
            }
        }

        public async Task<List<BranchInventoryResponse>> GetAvailabilityByBookIdAsync(int bookId)
        {
            var query = _context.BookBranches
                .Include(bb => bb.Book).ThenInclude(b => b.Genre)
                .Include(bb => bb.Book).ThenInclude(b => b.Language)
                .Include(bb => bb.Branch).ThenInclude(b => b.City)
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


        public async Task<bool> DeleteAsync(int branchId, int bookId)
        {
            var bb = await _context.BookBranches
                .FirstOrDefaultAsync(x => x.BranchId == branchId && x.BookId == bookId);
            if (bb == null) return false;

            _context.BookBranches.Remove(bb);
            await _context.SaveChangesAsync();
            return true;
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