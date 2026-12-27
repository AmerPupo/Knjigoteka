using System;
using System.Collections.Generic;
using System.Linq;
using System.Text;
using System.Threading.Tasks;

namespace Knjigoteka.Services.Services
{
    using Knjigoteka.Model.Entities;
    using Knjigoteka.Model.Requests;
    using Knjigoteka.Model.Responses;
    using Knjigoteka.Services.Database;
    using Knjigoteka.Services.Interfaces;
    using Knjigoteka.Services.Utilities;
    using Microsoft.EntityFrameworkCore;

    public class AvailabilityAlertService : IAvailabilityAlertService
    {
        private readonly DatabaseContext _context;
        private readonly IAccountContext _account;

        public AvailabilityAlertService(DatabaseContext context, IAccountContext account)
        {
            _context = context;
            _account = account;
        }

        public async Task<AvailabilityAlertResponse> CreateAsync(AvailabilityAlertCreate dto)
        {
            bool exists = await _context.AvailabilityAlerts.AnyAsync(
                n => n.CustomerId == _account.AccountId && n.BookId == dto.BookId && n.BranchId == dto.BranchId);
            if (exists)
                throw new InvalidOperationException("You already have an availability alert for this book.");

            var bookBranch = await _context.BookBranches
                .FirstOrDefaultAsync(bb => bb.BookId == dto.BookId && bb.BranchId == dto.BranchId);

            if (bookBranch == null || !bookBranch.SupportsLoans)
                throw new InvalidOperationException("This book can't be borrowed at the selected branch.");

            var alert = new AvailabilityAlert
            {
                CustomerId = _account.AccountId,
                BookId = dto.BookId,
                BranchId = dto.BranchId,
                RequestedAt = DateTime.UtcNow
            };
            _context.AvailabilityAlerts.Add(alert);
            await _context.SaveChangesAsync();

            return await MapToResponse(alert.Id);
        }

        public async Task<List<AvailabilityAlertResponse>> GetMyAlertsAsync()
        {
            var alerts = await _context.AvailabilityAlerts
                .Where(r => r.CustomerId == _account.AccountId)
                .Include(r => r.Book)
                .Include(r => r.Branch)
                .OrderByDescending(r => r.RequestedAt)
                .ToListAsync();

            return alerts.Select(MapToDto).ToList();
        }

        public async Task<List<AvailabilityAlertResponse>> GetAllAsync()
        {
            var alerts = await _context.AvailabilityAlerts
                .Include(r => r.Book)
                .Include(r => r.Branch)
                .OrderByDescending(r => r.RequestedAt)
                .ToListAsync();

            return alerts.Select(MapToDto).ToList();
        }

        public async Task<bool> DeleteAsync(int id)
        {
            var alert = await _context.AvailabilityAlerts.FindAsync(id);
            if (alert == null || alert.CustomerId != _account.AccountId)
                return false;

            _context.AvailabilityAlerts.Remove(alert);
            await _context.SaveChangesAsync();
            return true;
        }

        private async Task<AvailabilityAlertResponse> MapToResponse(int id)
        {
            var alert = await _context.AvailabilityAlerts
                .Include(r => r.Book)
                .Include(r => r.Branch)
                .FirstAsync(r => r.Id == id);

            return MapToDto(alert);
        }

        private AvailabilityAlertResponse MapToDto(AvailabilityAlert r) => new()
        {
            Id = r.Id,
            CustomerId = r.CustomerId,
            BookId = r.BookId,
            BookTitle = r.Book?.Title ?? "",
            BranchId = r.BranchId,
            BranchName = r.Branch?.Name ?? "",
            RequestedAt = r.RequestedAt
        };
    }

}
