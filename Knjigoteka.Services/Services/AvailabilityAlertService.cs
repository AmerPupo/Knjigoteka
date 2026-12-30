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
    using Microsoft.Extensions.Logging;

    public class AvailabilityAlertService : IAvailabilityAlertService
    {
        private readonly DatabaseContext _context;
        private readonly IAccountContext _accountContext;
        private readonly EmailQueue _emails;
        private readonly ILogger<AvailabilityAlertService> _logger;
        private bool _queueDown; // for the rest of this request

        public AvailabilityAlertService(DatabaseContext context, IAccountContext accountContext, EmailQueue emails,
            ILogger<AvailabilityAlertService> logger)
        {
            _context = context;
            _accountContext = accountContext;
            _emails = emails;
            _logger = logger;
        }

        public async Task<AvailabilityAlertResponse> CreateAsync(AvailabilityAlertCreate dto)
        {
            await using var transaction = await _context.Database.BeginTransactionAsync();
            await _context.LockAccountAsync(_accountContext.AccountId); // a double tap makes one alert

            bool exists = await _context.AvailabilityAlerts.AnyAsync(
                a => a.CustomerId == _accountContext.AccountId && a.BookId == dto.BookId && a.BranchId == dto.BranchId);
            if (exists)
                throw new InvalidOperationException("You already have an availability alert for this book.");

            await _context.EnsureNotClosingAsync(dto.BranchId);
            // A copy coming back at this moment is waited for, or waits until the alert is there to be sent.
            await _context.Database.ExecuteSqlAsync(
                $"""SELECT 1 FROM "BookBranches" WHERE "BranchId" = {dto.BranchId} AND "BookId" = {dto.BookId} FOR SHARE""");
            var bookBranch = await _context.Shelf(dto.BranchId, dto.BookId).OnOffer().FirstOrDefaultAsync();

            if (bookBranch == null || !bookBranch.SupportsLoans)
                throw new InvalidOperationException("This book can't be borrowed at the selected branch.");
            if (bookBranch.LibraryCopies > 0)
                throw new InvalidOperationException("A copy is free at this branch now, so you can reserve it.");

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
            // In one step: the alert can be sent, and so removed, at the same moment.
            return await _context.AvailabilityAlerts
                .Where(a => a.Id == id && a.CustomerId == _accountContext.AccountId)
                .ExecuteDeleteAsync() > 0;
        }

        public async Task SendAsync(int bookId, int branchId)
        {
            try
            {
                var waiting = await _context.AvailabilityAlerts.AsNoTracking()
                    .Where(a => a.BookId == bookId && a.BranchId == branchId)
                    .Select(a => new { a.Id, a.Customer, Book = a.Book.Title, Branch = a.Branch.Name })
                    .ToListAsync();

                foreach (var alert in waiting)
                {
                    if (_queueDown)
                        break; // don't make the request wait for it again and again

                    var message = new EmailMessage($"availability-alert-{alert.Id}", "availability-alert",
                        alert.Customer.Email, alert.Customer.FirstName, alert.Book, alert.Branch);
                    // shortcut: an alert the queue didn't take waits for the next free copy; the hourly job (#17) could resend.
                    if (!await _emails.SendAsync(alert.Customer, message))
                    {
                        _queueDown = true;
                        break;
                    }
                    // Not tracked: another request may have sent and removed it at the same moment.
                    await _context.AvailabilityAlerts.Where(a => a.Id == alert.Id).ExecuteDeleteAsync();
                }
            }
            catch (Exception error)
            {
                // What freed the copy is already saved, and must not look as if it failed.
                _logger.LogError(error, "Alerts for book {BookId} at branch {BranchId} weren't sent.", bookId, branchId);
            }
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
