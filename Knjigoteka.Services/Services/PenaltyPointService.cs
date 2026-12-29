using Knjigoteka.Model.Entities;
using Knjigoteka.Model.Responses;
using Knjigoteka.Services.Database;
using Knjigoteka.Services.Interfaces;
using Microsoft.EntityFrameworkCore;

namespace Knjigoteka.Services.Services
{
    public class PenaltyPointService : IPenaltyPointService
    {
        private readonly DatabaseContext _context;
        private readonly TimeProvider _time;

        public PenaltyPointService(DatabaseContext context, TimeProvider time)
        {
            _context = context;
            _time = time;
        }

        public async Task AddAsync(int customerId, string reason, DateTime givenAt)
        {
            var point = new PenaltyPoint
            {
                CustomerId = customerId,
                Reason = reason,
                CreatedAt = givenAt
            };

            _context.PenaltyPoints.Add(point);
            await _context.SaveChangesAsync();
        }

        public async Task<PenaltyPointsResponse> GetActiveAsync(int customerId)
        {
            var now = _time.GetUtcNow().UtcDateTime;
            // Filtered here rather than in the database: a customer has only a few, and EndsAt is the one rule.
            var active = (await _context.PenaltyPoints.AsNoTracking()
                    .Where(p => p.CustomerId == customerId)
                    .OrderByDescending(p => p.CreatedAt)
                    .ToListAsync())
                .Where(p => p.EndsAt > now)
                .Select(p => new PenaltyPointResponse(p.Id, p.Reason, p.CreatedAt, p.EndsAt))
                .ToList();

            return new PenaltyPointsResponse(active.Count >= PenaltyPoint.ActiveToBlock, active);
        }

        public async Task<bool> RemoveAsync(int id) =>
            await _context.PenaltyPoints.Where(p => p.Id == id).ExecuteDeleteAsync() > 0;
    }

}
