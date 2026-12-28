using Knjigoteka.Model.Entities;
using Knjigoteka.Services.Database;
using Knjigoteka.Services.Interfaces;
using Microsoft.EntityFrameworkCore;
using System;
using System.Collections.Generic;
using System.Linq;
using System.Text;
using System.Threading.Tasks;

namespace Knjigoteka.Services.Services
{
    public class PenaltyPointService : IPenaltyPointService
    {
        private readonly DatabaseContext _context;

        public PenaltyPointService(DatabaseContext context)
        {
            _context = context;
        }

        public async Task AddAsync(int customerId, string reason, DateTime? givenAt = null)
        {
            var point = new PenaltyPoint
            {
                CustomerId = customerId,
                Reason = reason,
                CreatedAt = givenAt ?? DateTime.UtcNow
            };

            _context.PenaltyPoints.Add(point);
            await _context.SaveChangesAsync();
        }

        public async Task<int> GetCountAsync(int customerId)
        {
            return await _context.PenaltyPoints.CountAsync(p => p.CustomerId == customerId);
        }

        public async Task<List<PenaltyPoint>> GetByCustomerAsync(int customerId)
        {
            return await _context.PenaltyPoints
                .Where(p => p.CustomerId == customerId)
                .OrderByDescending(p => p.CreatedAt)
                .ToListAsync();
        }
    }

}
