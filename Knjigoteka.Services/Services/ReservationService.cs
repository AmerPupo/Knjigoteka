using Knjigoteka.Model.Entities;
using Knjigoteka.Model.Helpers;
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
        private const int MaxLibraryCopies = 3;

        private readonly IAccountContext _accountContext;
        private readonly DatabaseContext _context;
        private readonly IPenaltyPointService _penaltyPointService;
        private readonly IAccountService _accountService;
        private readonly ILogger<ReservationService> _logger;
        private readonly TimeProvider _time;
        public ReservationService(
               DatabaseContext context,
               IAccountContext accountContext,
               IPenaltyPointService penaltyPointService,
               IAccountService accountService,
               ILogger<ReservationService> logger,
               TimeProvider time)
               : base(context)
        {
            _context = context;
            _accountContext = accountContext;
            _penaltyPointService = penaltyPointService;
            _accountService = accountService;
            _logger = logger;
            _time = time;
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

        public override async Task<PagedResult<ReservationResponse>> Get(ReservationSearchObject? search = null)
        {
            await ExpirePendingReservationsAsync();
            return await base.Get(search);
        }

        public override async Task<ReservationResponse> GetById(int id)
        {
            await ExpirePendingReservationsAsync();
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
            await ExpirePendingReservationsAsync();

            var customerId = _accountContext.AccountId;

            // All or nothing: the copy leaves the shelf only if the reservation is saved.
            await using var transaction = await _context.Database.BeginTransactionAsync();

            // Locks the customer's own account row, so two of their requests at once are counted one after the other.
            await _context.Database.ExecuteSqlAsync(
                $"""SELECT 1 FROM "Accounts" WHERE "Id" = {customerId} FOR NO KEY UPDATE""");

            var held = await _context.Reservations
                .Where(r => r.CustomerId == customerId && r.Status == ReservationStatus.Pending)
                .Select(r => r.BookId)
                .Concat(_context.Loans.Where(l => l.CustomerId == customerId && l.ReturnedAt == null).Select(l => l.BookId))
                .ToListAsync();
            if (held.Contains(request.BookId))
                throw new InvalidOperationException("You already have this book, reserved or on loan.");
            if (held.Count >= MaxLibraryCopies)
                throw new InvalidOperationException($"You already have {MaxLibraryCopies} library copies, counting reservations and loans.");

            var shelf = _context.BookBranches.Where(b =>
                b.BookId == request.BookId && b.BranchId == request.BranchId && b.SupportsLoans);

            // The database checks and takes in one step, so the last copy goes to only one person.
            var taken = await shelf.Where(b => b.LibraryCopies > 0)
                .ExecuteUpdateAsync(set => set.SetProperty(b => b.LibraryCopies, b => b.LibraryCopies - 1));
            if (taken == 0)
                throw new InvalidOperationException(await shelf.AnyAsync()
                    ? "All library copies of this book at this branch are taken."
                    : "This branch doesn't lend this book.");

            var entity = MapToEntity(request);
            _context.Reservations.Add(entity);
            await _context.SaveChangesAsync();
            await transaction.CommitAsync();

            var full = await AddInclude(_context.Reservations).FirstAsync(r => r.Id == entity.Id);
            return MapToDto(full);
        }

        // Cancelling removes the reservation and puts its copy back.
        public override async Task<bool> Delete(int id)
        {
            await ExpirePendingReservationsAsync(); // past the deadline there is nothing left to cancel

            var reservation = await Visible(_context.Reservations.AsNoTracking()).FirstOrDefaultAsync(r => r.Id == id);
            if (reservation == null) return false;

            await using var transaction = await _context.Database.BeginTransactionAsync();

            // Removed only if still waiting at this moment, so its copy can't come back twice.
            var removed = await _context.Reservations
                .Where(r => r.Id == id && r.Status == ReservationStatus.Pending)
                .ExecuteDeleteAsync();
            if (removed == 0)
                throw new InvalidOperationException("Only a reservation still waiting for pickup can be cancelled.");

            await ReturnCopyAsync(reservation);
            await transaction.CommitAsync();
            return true;
        }

        private Task ReturnCopyAsync(Reservation reservation) => _context.BookBranches
            .Where(b => b.BookId == reservation.BookId && b.BranchId == reservation.BranchId)
            .ExecuteUpdateAsync(set => set.SetProperty(b => b.LibraryCopies, b => b.LibraryCopies + 1));

        // Every reservation past its deadline: the copy goes back and the customer gets a penalty point.
        // Whatever reads or lends library copies calls this first, so nothing waits for a job to run.
        // Safe to call any number of times, also at the same moment.
        public async Task<int> ExpirePendingReservationsAsync()
        {
            var now = _time.GetUtcNow().UtcDateTime;
            var reservedBy = now - Reservation.PickupWindow; // reserved then or earlier: too late
            var due = await _context.Reservations.AsNoTracking()
                .Where(r => r.Status == ReservationStatus.Pending && r.ReservedAt <= reservedBy)
                .ToListAsync();

            var expired = 0;
            foreach (var reservation in due)
            {
                // All or nothing: the new status, the copy and the point are saved together.
                await using var transaction = await _context.Database.BeginTransactionAsync();

                // Marked only if still waiting at this moment, so two callers can't both return the copy.
                var marked = await _context.Reservations
                    .Where(r => r.Id == reservation.Id && r.Status == ReservationStatus.Pending)
                    .ExecuteUpdateAsync(set => set
                        .SetProperty(r => r.Status, ReservationStatus.Expired)
                        .SetProperty(r => r.ExpiredAt, now));
                if (marked == 0) continue;

                await ReturnCopyAsync(reservation);
                await _penaltyPointService.AddAsync(reservation.CustomerId, "Unclaimed reservation");
                await _accountService.BlockIfExceededPenaltyThreshold(reservation.CustomerId);
                await transaction.CommitAsync();
                expired++;
            }

            if (expired > 0) _logger.LogInformation("Expired {Count} reservations.", expired);
            return expired;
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
                PickupDeadline = entity.PickupDeadline,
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
                ReservedAt = _time.GetUtcNow().UtcDateTime,
                Status = ReservationStatus.Pending,
                CustomerId = _accountContext.AccountId
            };
        }

        protected override void MapToEntity(ReservationRequest request, Reservation entity)
        {

        }
    }
}
