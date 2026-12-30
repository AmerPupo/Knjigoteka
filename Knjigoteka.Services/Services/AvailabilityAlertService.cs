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
        private readonly IAccountContext _accountContext;

        public AvailabilityAlertService(DatabaseContext context, IAccountContext accountContext)
        {
            _context = context;
            _accountContext = accountContext;
        }

        public async Task<AvailabilityAlertResponse> CreateAsync(AvailabilityAlertCreate dto)
        {
            bool exists = await _context.AvailabilityAlerts.AnyAsync(
                a => a.CustomerId == _accountContext.AccountId && a.BookId == dto.BookId && a.BranchId == dto.BranchId);
            if (exists)
                throw new InvalidOperationException("You already have an availability alert for this book.");

            await using var transaction = await _context.Database.BeginTransactionAsync();
            await _context.EnsureNotClosingAsync(dto.BranchId);
            var bookBranch = await _context.Shelf(dto.BranchId, dto.BookId).OnOffer().FirstOrDefaultAsync();

            if (bookBranch == null || !bookBranch.SupportsLoans)
                throw new InvalidOperationException("This book can't be borrowed at the selected branch.");

            var alert = new AvailabilityAlert
            {
                CustomerId = _accountContext.AccountId,
                BookId = dto.BookId,
                BranchId = dto.BranchId,
                RequestedAt = DateTime.UtcNow
            };
            _context.AvailabilityAlerts.Add(alert);
            await _context.SaveChangesAsync();
            await transaction.CommitAsync();

            return await MapToResponse(alert.Id);
        }

        public async Task<List<AvailabilityAlertResponse>> GetMyAlertsAsync()
        {
            var alerts = await _context.AvailabilityAlerts
                .Where(a => a.CustomerId == _accountContext.AccountId)
                .Include(a => a.Book)
                .Include(a => a.Branch)
                .OrderByDescending(a => a.RequestedAt)
                .ToListAsync();

            return alerts.Select(MapToDto).ToList();
        }

        public async Task<List<AvailabilityAlertResponse>> GetAllAsync()
        {
            var alerts = await _context.AvailabilityAlerts
                .Include(a => a.Book)
                .Include(a => a.Branch)
                .OrderByDescending(a => a.RequestedAt)
                .ToListAsync();

            return alerts.Select(MapToDto).ToList();
        }

        public async Task<bool> DeleteAsync(int id)
        {
            var alert = await _context.AvailabilityAlerts.FindAsync(id);
            if (alert == null || alert.CustomerId != _accountContext.AccountId)
                return false;

            _context.AvailabilityAlerts.Remove(alert);
            await _context.SaveChangesAsync();
            return true;
        }

        private async Task<AvailabilityAlertResponse> MapToResponse(int id)
        {
            var alert = await _context.AvailabilityAlerts
                .Include(a => a.Book)
                .Include(a => a.Branch)
                .FirstAsync(a => a.Id == id);

            return MapToDto(alert);
        }

        private AvailabilityAlertResponse MapToDto(AvailabilityAlert a) => new()
        {
            Id = a.Id,
            CustomerId = a.CustomerId,
            BookId = a.BookId,
            BookTitle = a.Book?.Title ?? "",
            BranchId = a.BranchId,
            BranchName = a.Branch?.Name ?? "",
            RequestedAt = a.RequestedAt
        };
    }

}
