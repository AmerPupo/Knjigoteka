using Knjigoteka.Model.Entities;
using Knjigoteka.Model.Requests;
using Knjigoteka.Model.Responses;
using Knjigoteka.Model.SearchObjects;
using Knjigoteka.Services.Database;
using Knjigoteka.Services.Interfaces;
using Knjigoteka.Services.Utilities;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging;

namespace Knjigoteka.Services.Services
{
    public class ReservationService
        : BaseCRUDService<ReservationResponse, ReservationSearchObject, ReservationRequest, ReservationRequest, Reservation>, IReservationService
    {
        private readonly IAccountContext _accountContext;
        private readonly DatabaseContext _context;
        private readonly IPenaltyPointService _penaltyPointService;
        private readonly IAccountService _accountService;
        private readonly ILogger<ReservationService> _logger;
        public ReservationService(
               DatabaseContext context,
               IAccountContext accountContext,
               IPenaltyPointService penaltyPointService,
               IAccountService accountService,
               ILogger<ReservationService> logger)
               : base(context)
        {
            _context = context;
            _accountContext = accountContext;
            _penaltyPointService = penaltyPointService;
            _accountService = accountService;
            _logger = logger;
        }

        protected override IQueryable<Reservation> AddInclude(IQueryable<Reservation> query)
        {
            return query
                .Include(r => r.Book)
                .Include(r => r.Branch)
                .Include(r => r.Customer);
        }

        // Everyone sees their own, an employee also their branch's, an admin all.
        private IQueryable<Reservation> Visible(IQueryable<Reservation> query)
        {
            if (_accountContext.Role == "Admin") return query;

            var accountId = _accountContext.AccountId;
            var branchId = _accountContext.BranchId; // only employees have one
            return query.Where(r => r.CustomerId == accountId || r.BranchId == branchId);
        }

        public override async Task<ReservationResponse> GetById(int id)
        {
            var entity = await Visible(AddInclude(_context.Reservations)).FirstOrDefaultAsync(r => r.Id == id)
                ?? throw new KeyNotFoundException("Reservation not found.");

            return MapToDto(entity);
        }

        protected override IQueryable<Reservation> ApplyFilter(IQueryable<Reservation> query, ReservationSearchObject? search)
        {
            query = Visible(query);
            if (search == null) return query;

            if (search.CustomerId.HasValue)
                query = query.Where(r => r.CustomerId == search.CustomerId.Value);

            if(!string.IsNullOrWhiteSpace(search.CustomerName))
                query = query.Where(r => r.Customer.FirstName.ToLower().StartsWith(search.CustomerName.ToLower()) || r.Customer.LastName.ToLower().StartsWith(search.CustomerName.ToLower()));

            if (search.BranchId.HasValue)
                query = query.Where(r => r.BranchId == search.BranchId.Value);

            if (!string.IsNullOrWhiteSpace(search.Status))
                query = query.Where(r => r.Status.ToString().ToLower() == search.Status.ToLower());

            if (search.ActiveOnly)
                query = query.Where(r =>
                    r.Status == ReservationStatus.Pending || r.Status == ReservationStatus.Claimed);

            query = query
       .OrderBy(r => r.Status == ReservationStatus.Pending ? 0 : 1)
       .ThenByDescending(r => r.ReservedAt)
       .ThenBy(r => r.Id);
            return query;
        }

        public override async Task<ReservationResponse> Insert(ReservationRequest request)
        {
            var customerId = _accountContext.AccountId;

            var existing = await _context.Reservations.AnyAsync(r =>
                r.CustomerId == customerId &&
                r.BookId == request.BookId &&
                r.Status == ReservationStatus.Pending);

            if (existing)
                throw new InvalidOperationException("You already have an active reservation for this book.");
            var bookBranch = await _context.BookBranches
            .FirstOrDefaultAsync(bb => bb.BranchId == request.BranchId && bb.BookId == request.BookId);

            if (bookBranch == null || !bookBranch.SupportsLoans || bookBranch.LibraryCopies <= 0)
                throw new InvalidOperationException("This book can't be reserved at this branch.");

            bookBranch.LibraryCopies -= 1;
            var entity = new Reservation
            {
                BookId = request.BookId,
                BranchId = request.BranchId,
                ReservedAt = DateTime.UtcNow,
                Status = ReservationStatus.Pending,
                CustomerId = customerId
            };

            _context.Reservations.Add(entity);
            await _context.SaveChangesAsync();

            var full = await _context.Reservations
                .Include(r => r.Book)
                .Include(r => r.Branch)
                .Include(r => r.Customer)
                .FirstAsync(r => r.Id == entity.Id);

            return MapToDto(full);
        }
        public async Task<int> ExpirePendingReservationsAsync()
        {
            var now = DateTime.UtcNow;
            var toExpire = await _context.Reservations
                .Where(r => r.Status == ReservationStatus.Pending && r.ExpiredAt != null && r.ExpiredAt < now)
                .ToListAsync();

            if (!toExpire.Any()) return 0;

            using var tx = await _context.Database.BeginTransactionAsync();
            try
            {
                foreach (var r in toExpire)
                {
                    r.Status = ReservationStatus.Expired;
                    r.ExpiredAt = r.ExpiredAt ?? now;

                    var bookBranch = await _context.BookBranches
                        .FirstOrDefaultAsync(bb => bb.BookId == r.BookId && bb.BranchId == r.BranchId);

                    if (bookBranch != null)
                        bookBranch.LibraryCopies += 1;

                    await _penaltyPointService.AddAsync(r.CustomerId, "Unclaimed reservation");
                    await _accountService.BlockIfExceededPenaltyThreshold(r.CustomerId);
                }

                await _context.SaveChangesAsync();
                await tx.CommitAsync();

                _logger.LogInformation("Expired {Count} reservations.", toExpire.Count);
                return toExpire.Count;
            }
            catch (Exception ex)
            {
                await tx.RollbackAsync();
                _logger.LogError(ex, "Error while expiring reservations.");
                throw;
            }
        }

        protected override ReservationResponse MapToDto(Reservation entity)
        {
            return new ReservationResponse
            {
                Id = entity.Id,
                CustomerId = entity.CustomerId,
                CustomerName = entity.Customer.FirstName + " " + entity.Customer.LastName,
                BookId = entity.BookId,
                BookTitle = entity.Book?.Title ?? "",
                BranchId = entity.BranchId,
                BranchName = entity.Branch?.Name ?? "",
                ReservedAt = entity.ReservedAt,
                ClaimedAt = entity.ClaimedAt,
                ReturnedAt = entity.ReturnedAt,
                ExpiredAt = entity.ExpiredAt,
                Status = entity.Status.ToString()
            };
        }

        protected override Reservation MapToEntity(ReservationRequest request)
        {
            return new Reservation
            {
                BookId = request.BookId,
                BranchId = request.BranchId,
                ReservedAt = DateTime.UtcNow,
                Status = ReservationStatus.Pending,
                CustomerId = _accountContext.AccountId
            };
        }

        protected override void MapToEntity(ReservationRequest request, Reservation entity)
        {

        }
    }
}
