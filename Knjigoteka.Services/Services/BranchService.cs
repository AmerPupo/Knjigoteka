using Knjigoteka.Model.Entities;
using Knjigoteka.Model.Requests;
using Knjigoteka.Model.Responses;
using Knjigoteka.Model.SearchObjects;
using Knjigoteka.Services.Database;
using Knjigoteka.Services.Interfaces;
using Knjigoteka.Services.Utilities;
using Microsoft.EntityFrameworkCore;

namespace Knjigoteka.Services.Services
{
    public class BranchService
        : BaseCRUDService<BranchResponse, BranchSearchObject, BranchInsert, BranchUpdate, Branch>, IBranchService
    {
        private readonly IReservationService _reservations;
        private readonly TimeProvider _time;

        public BranchService(DatabaseContext context, IReservationService reservations, TimeProvider time)
            : base(context)
        {
            _reservations = reservations;
            _time = time;
        }

        protected override IQueryable<Branch> ApplyFilter(IQueryable<Branch> query, BranchSearchObject? search)
        {
            query = query.Where(b => !b.IsRemoved);
            if (search == null) return query;

            if (!string.IsNullOrWhiteSpace(search.FTS))
                query = query.Where(b => b.Name.Contains(search.FTS) || 
                b.Address.Contains(search.FTS) ||
                b.City.Name.Contains(search.FTS));

            return query;
        }
        protected override IQueryable<Branch> AddInclude(IQueryable<Branch> query)
        {
            return query
                .Include(b => b.City);
        }
        public async Task<BranchResponse> AnnounceClosingAsync(int id)
        {
            var now = _time.GetUtcNow().UtcDateTime;
            await using (var transaction = await _context.Database.BeginTransactionAsync())
            {
                // Only the first notice counts, so saying it again doesn't put the date off.
                var announced = await _context.Branches
                    .Where(b => b.Id == id && !b.IsRemoved && b.ClosingAnnouncedAt == null)
                    .ExecuteUpdateAsync(set => set.SetProperty(b => b.ClosingAnnouncedAt, now));
                if (announced > 0)
                {
                    await _context.AvailabilityAlerts.Where(a => a.BranchId == id).ExecuteDeleteAsync();
                    await _context.CancelRestocksAsync(r => r.BranchId == id);
                }
                await transaction.CommitAsync();
            }
            return await GetById(id); // 404 for a branch that isn't there
        }

        public async Task<bool> WithdrawClosingAsync(int id) =>
            await _context.Branches.Where(b => b.Id == id && !b.IsRemoved)
                .ExecuteUpdateAsync(set => set.SetProperty(b => b.ClosingAnnouncedAt, (DateTime?)null)) > 0;

        // Hidden, not deleted: its sales, loans and reports stay.
        public override async Task<bool> Delete(int id)
        {
            // A hold that already ran out is settled first, so it doesn't count as waiting.
            await _reservations.ExpirePendingReservationsAsync();

            // Leaving before the commit keeps the branch.
            await using var transaction = await _context.Database.BeginTransactionAsync();

            // Checked and removed in one step, so a notice withdrawn at the same moment counts.
            var noticedBy = _time.GetUtcNow().UtcDateTime - Branch.ClosingNotice;
            var removed = await _context.Branches
                .Where(b => b.Id == id && !b.IsRemoved && b.ClosingAnnouncedAt <= noticedBy)
                .ExecuteUpdateAsync(set => set.SetProperty(b => b.IsRemoved, true));
            if (removed == 0)
                return await Findable(id).AnyAsync()
                    ? throw new RefusedException("A branch can be removed a week after its closing notice.")
                    : false;

            if (await _context.Reservations.AnyAsync(r => r.BranchId == id && r.Status == ReservationStatus.Pending))
                throw new RefusedException("Cancel the reservations waiting at this branch first.");

            await transaction.CommitAsync();
            return true;
        }

        public async Task<BranchReportResponse> GetBranchReportAsync(BranchReportRequest req)
        {
            var branch = await _context.Branches.FindAsync(req.BranchId)
                ?? throw new Exception("Branch not found!");

            var from = (req.From ?? DateTime.MinValue).AsUtc();
            var to = (req.To ?? DateTime.MaxValue).AsUtc();

            var sold = await _context.Sales
                .Include(s => s.Items)
                .Where(x => x.BranchId == req.BranchId && x.SaleDate >= from && x.SaleDate <= to)
                .ToListAsync();

            var borrowed = await _context.Loans
                .Where(x => x.BranchId == req.BranchId && x.BorrowedAt >= from && x.BorrowedAt <= to)
                .ToListAsync();

            var totalSold = sold.Sum(s => s.Items.Sum(si => si.Quantity));
            var totalBorrowed = borrowed.Count;

            var soldPerDay = sold
                .GroupBy(s => s.SaleDate.Date)
                .Select(g => new { Date = g.Key, Count = g.Sum(s => s.Items.Sum(si => si.Quantity)) })
                .ToDictionary(x => x.Date, x => x.Count);

            var borrowedPerDay = borrowed
                .GroupBy(b => b.BorrowedAt.Date)
                .Select(g => new { Date = g.Key, Count = g.Count() })
                .ToDictionary(x => x.Date, x => x.Count);

            var allDates = soldPerDay.Keys.Union(borrowedPerDay.Keys).Distinct().OrderBy(d => d).ToList();

            var entries = allDates
                .Select(d => new BranchReportEntry
                {
                    Date = d,
                    Sold = soldPerDay.ContainsKey(d) ? soldPerDay[d] : 0,
                    Borrowed = borrowedPerDay.ContainsKey(d) ? borrowedPerDay[d] : 0
                }).ToList();

            return new BranchReportResponse
            {
                BranchId = branch.Id,
                BranchName = branch.Name,
                TotalSold = totalSold,
                TotalBorrowed = totalBorrowed,
                Entries = entries
            };
        }


        protected override BranchResponse MapToDto(Branch entity) => new()
        {
            Id = entity.Id,
            Name = entity.Name,
            CityId = entity.CityId,
            CityName = entity.City.Name,
            Address = entity.Address,
            PhoneNumber = entity.PhoneNumber,
            OpeningTime = entity.OpeningTime,
            ClosingTime = entity.ClosingTime,
            ClosesAt = entity.ClosesAt
        };

        protected override Branch MapToEntity(BranchInsert request) => new()
        {
            Name = request.Name,
            CityId = request.CityId,
            Address = request.Address,
            PhoneNumber = request.PhoneNumber,
            OpeningTime = request.OpeningTime,
            ClosingTime = request.ClosingTime
        };

        protected override void MapToEntity(BranchUpdate request, Branch entity)
        {
            entity.Name = request.Name;
            entity.CityId = request.CityId;
            entity.Address = request.Address;
            entity.PhoneNumber = request.PhoneNumber;
            entity.OpeningTime = request.OpeningTime;
            entity.ClosingTime = request.ClosingTime;
        }
    }
}
