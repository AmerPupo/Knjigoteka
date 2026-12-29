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
        private const int MaxHeldPerCustomer = 3; // reservations and loans together

        private readonly IAccountContext _accountContext;
        private readonly DatabaseContext _context;
        private readonly IPenaltyPointService _penaltyPointService;
        private readonly ILogger<ReservationService> _logger;
        private readonly TimeProvider _time;
        public ReservationService(
               DatabaseContext context,
               IAccountContext accountContext,
               IPenaltyPointService penaltyPointService,
               ILogger<ReservationService> logger,
               TimeProvider time)
               : base(context)
        {
            _context = context;
            _accountContext = accountContext;
            _penaltyPointService = penaltyPointService;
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

            await EnsureCanHoldAsync(customerId, request.BookId, "You already have");

            var shelf = _context.Shelf(request.BranchId, request.BookId).OnOffer().Where(b => b.SupportsLoans);
            if (!await shelf.TakeLibraryCopyAsync())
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

        public async Task EnsureCanHoldAsync(int customerId, int bookId, string whoHas)
        {
            // Locks the customer's own account row, so two of their requests at once are counted one after the other.
            await _context.Database.ExecuteSqlAsync(
                $"""SELECT 1 FROM "Accounts" WHERE "Id" = {customerId} FOR NO KEY UPDATE""");

            if ((await _penaltyPointService.GetActiveAsync(customerId)).IsBlocked)
                throw new InvalidOperationException($"{whoHas} {PenaltyPoint.ActiveToBlock} or more active penalty points.");

            var now = _time.GetUtcNow().UtcDateTime;
            if (await _context.Loans.AnyAsync(l => l.CustomerId == customerId && l.ReturnedAt == null && l.DueDate < now))
                throw new InvalidOperationException($"{whoHas} an overdue loan.");

            var heldBookIds = await _context.Reservations
                .Where(r => r.CustomerId == customerId && r.Status == ReservationStatus.Pending)
                .Select(r => r.BookId)
                .Concat(_context.Loans.Where(l => l.CustomerId == customerId && l.ReturnedAt == null).Select(l => l.BookId))
                .ToListAsync();
            if (heldBookIds.Contains(bookId))
                throw new InvalidOperationException($"{whoHas} this book, reserved or on loan.");
            if (heldBookIds.Count >= MaxHeldPerCustomer)
                throw new InvalidOperationException($"{whoHas} {MaxHeldPerCustomer} library copies, counting reservations and loans.");
        }

        public async Task<bool> ClaimAsync(int id) =>
            await StillWaiting(id)
                .ExecuteUpdateAsync(set => set
                    .SetProperty(r => r.Status, ReservationStatus.Claimed)
                    .SetProperty(r => r.ClaimedAt, _time.GetUtcNow().UtcDateTime)) > 0;

        // The opposite of claiming, for a pickup recorded by mistake.
        public async Task<bool> UnclaimAsync(int id)
        {
            var reservedAfter = _time.GetUtcNow().UtcDateTime - Reservation.PickupWindow;
            return await _context.Reservations
                .Where(r => r.Id == id && r.Status == ReservationStatus.Claimed && r.ReservedAt > reservedAfter)
                .ExecuteUpdateAsync(set => set
                    .SetProperty(r => r.Status, ReservationStatus.Pending)
                    .SetProperty(r => r.ClaimedAt, (DateTime?)null)) > 0;
        }

        // Not yet picked up and inside its 48 hours, judged by the database at the moment of the change.
        private IQueryable<Reservation> StillWaiting(int id)
        {
            var reservedAfter = _time.GetUtcNow().UtcDateTime - Reservation.PickupWindow;
            return _context.Reservations.Where(r =>
                r.Id == id && r.Status == ReservationStatus.Pending && r.ReservedAt > reservedAfter);
        }

        // Cancelling removes the reservation and puts its copy back.
        public override async Task<bool> Delete(int id)
        {
            await ExpirePendingReservationsAsync(); // past the deadline there is nothing left to cancel

            var reservation = await Visible(_context.Reservations.AsNoTracking()).FirstOrDefaultAsync(r => r.Id == id);
            if (reservation == null) return false;

            await using var transaction = await _context.Database.BeginTransactionAsync();

            // Removed only if still waiting at this moment, so its copy can't come back twice.
            var removed = await StillWaiting(id).ExecuteDeleteAsync();
            if (removed == 0)
                throw new InvalidOperationException("Only a reservation still waiting for pickup can be cancelled.");

            await _context.Shelf(reservation.BranchId, reservation.BookId).ReturnLibraryCopyAsync();
            await transaction.CommitAsync();
            return true;
        }

        // Every reservation past its deadline: the copy goes back and the customer gets a penalty point.
        // Whatever shows reservations, penalty points or branch stock, or lends a library copy, calls this first,
        // so nothing waits for a job to run.
        // Safe to call any number of times, also at the same moment.
        public async Task<int> ExpirePendingReservationsAsync()
        {
            // Reserved then or earlier: too late.
            var reservedBy = _time.GetUtcNow().UtcDateTime - Reservation.PickupWindow;
            var due = await _context.Reservations.AsNoTracking()
                .Where(r => r.Status == ReservationStatus.Pending && r.ReservedAt <= reservedBy)
                .ToListAsync();

            var expired = 0;
            foreach (var reservation in due)
            {
                // All or nothing: the new status, the copy and the point are saved together.
                await using var transaction = await _context.Database.BeginTransactionAsync();

                var deadline = reservation.PickupDeadline; // when it expired, however late that is noticed
                // Marked only if still waiting at this moment, so two callers can't both return the copy.
                var marked = await _context.Reservations
                    .Where(r => r.Id == reservation.Id && r.Status == ReservationStatus.Pending)
                    .ExecuteUpdateAsync(set => set
                        .SetProperty(r => r.Status, ReservationStatus.Expired)
                        .SetProperty(r => r.ExpiredAt, deadline));
                if (marked == 0) continue;

                await _context.Shelf(reservation.BranchId, reservation.BookId).ReturnLibraryCopyAsync();
                // A removed branch can't be expected to hand the book over, so not coming costs nothing.
                if (!await _context.Branches.AnyAsync(b => b.Id == reservation.BranchId && b.IsRemoved))
                    await _penaltyPointService.AddAsync(reservation.CustomerId, "Unclaimed reservation", deadline);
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
