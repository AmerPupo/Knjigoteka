using Knjigoteka.Model.Entities;
using Knjigoteka.Model.Requests;
using Knjigoteka.Model.Responses;
using Knjigoteka.Services.Database;
using Knjigoteka.Services.Interfaces;
using Knjigoteka.Services.Services;
using Knjigoteka.Services.Utilities;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;

public class LoanService : ILoanService
{
    private readonly DatabaseContext _context;
    private readonly IAccountContext _accountContext;
    private readonly IPenaltyPointService _penaltyPointService;
    private readonly IRabbitMQService _rabbitMQ;
    private readonly IReservationService _reservations;
    private readonly TimeProvider _time;
    public LoanService(DatabaseContext context, IAccountContext accountContext, IPenaltyPointService penaltyPointService, IRabbitMQService rabbitMQ, IReservationService reservations, TimeProvider time)
    {
        _time = time;
        _context = context;
        _accountContext = accountContext;
        _penaltyPointService = penaltyPointService;
        _rabbitMQ = rabbitMQ;
        _reservations = reservations;
    }
    public async Task<LoanResponse> CreateAsync(LoanCreate req)
    {
        var branchId = _accountContext.BranchId ?? throw new UnauthorizedAccessException();
        await _reservations.ExpirePendingReservationsAsync();

        // All or nothing: the copy or the reservation is taken only if the loan is saved.
        await using var transaction = await _context.Database.BeginTransactionAsync();

        int bookId, customerId;
        if (req.ReservationId is int reservationId)
        {
            var reservation = await _context.Reservations.AsNoTracking()
                .FirstOrDefaultAsync(r => r.Id == reservationId && r.BranchId == branchId);
            // Claimed in one step, so one reservation can't become two loans.
            if (reservation == null || !await _reservations.ClaimAsync(reservationId))
                throw new InvalidOperationException("This reservation is not waiting for pickup at your branch.");
            (bookId, customerId) = (reservation.BookId, reservation.CustomerId);
        }
        else
        {
            var email = req.CustomerEmail?.Trim();
            customerId = await _context.Accounts
                .Where(a => a.Email == email && !a.IsDeactivated)
                .Select(a => (int?)a.Id)
                .FirstOrDefaultAsync()
                ?? throw new InvalidOperationException("No customer has this email address.");
            bookId = req.BookId;

            var shelf = _context.Shelf(branchId, bookId).OnOffer().Where(bb => bb.SupportsLoans);
            if (!await shelf.AnyAsync())
                throw new InvalidOperationException("Book is not borrowable at this branch.");
            await _reservations.EnsureCanHoldAsync(customerId, bookId, "This customer already has");
            await _context.EnsureNotClosingAsync(branchId);
            if (!await shelf.TakeLibraryCopyAsync())
                throw new InvalidOperationException("No library copies are available at this branch.");
        }

        var now = _time.GetUtcNow().UtcDateTime;
        var loan = new Loan
        {
            BookId = bookId,
            CustomerId = customerId,
            BranchId = branchId,
            ReservationId = req.ReservationId,
            BorrowedAt = now,
            DueDate = now.AddDays(30)
        };

        _context.Loans.Add(loan);
        await _context.SaveChangesAsync();
        await transaction.CommitAsync();

        var full = await _context.Loans
            .Include(l => l.Book)
            .Include(l => l.Customer)
            .Include(l => l.Branch)
            .FirstAsync(l => l.Id == loan.Id);

        return MapToDto(full);
    }


    public async Task<bool> ReturnAsync(int loanId)
    {
        var branchId = _accountContext.BranchId ?? throw new UnauthorizedAccessException();

        var loan = await _context.Loans.AsNoTracking().Include(l => l.Branch).FirstOrDefaultAsync(l => l.Id == loanId);

        // A removed branch may have no staff left, so its books come back at any branch.
        // shortcut: the copy counts on the removed branch's shelf; counting it here needs stock transfers.
        if (loan == null || (loan.BranchId != branchId && !loan.Branch.IsRemoved)) return false;

        var returnedAt = _time.GetUtcNow().UtcDateTime;
        await using (var transaction = await _context.Database.BeginTransactionAsync())
        {
            // Marked only if still out at this moment, so two returns can't add the copy twice.
            var marked = await _context.Loans
                .Where(l => l.Id == loanId && l.ReturnedAt == null)
                .ExecuteUpdateAsync(set => set.SetProperty(l => l.ReturnedAt, returnedAt));
            if (marked == 0) throw new InvalidOperationException("Book already returned.");

            await _context.Shelf(loan.BranchId, loan.BookId).ReturnLibraryCopyAsync();

            if (returnedAt > loan.DueDate && !loan.Branch.IsRemoved)
                await _penaltyPointService.AddAsync(loan.CustomerId, "Returned after the due date", returnedAt);

            await transaction.CommitAsync();
        }

        var alerts = await _context.AvailabilityAlerts
           .Where(a => a.BookId == loan.BookId && a.BranchId == loan.BranchId)
           .Include(a => a.Customer)
           .ToListAsync();

        foreach (var alert in alerts)
        {
            if (_rabbitMQ.Publish(alert.Customer.Email))
                _context.AvailabilityAlerts.Remove(alert);
        }

        await _context.SaveChangesAsync();
        return true;
    }

    public async Task<List<LoanResponse>> GetMineAsync()
    {
        var customerId = _accountContext.AccountId;
        var items = await _context.Loans
            .Include(l => l.Book).Include(l => l.Branch).Include(l => l.Customer)
            .Where(l => l.CustomerId == customerId)
            .OrderByDescending(l => l.BorrowedAt)
            .ToListAsync();
        return items.Select(MapToDto).ToList();
    }

    public async Task<List<LoanResponse>> GetByCustomerAsync(int customerId)
    {
        var branchId = _accountContext.BranchId ?? throw new UnauthorizedAccessException();
        var items = await _context.Loans
            .Include(l => l.Book).Include(l => l.Branch).Include(l => l.Customer)
            // and what is still out from a removed branch, so it can be returned here
            .Where(l => l.CustomerId == customerId
                && (l.BranchId == branchId || (l.Branch.IsRemoved && l.ReturnedAt == null)))
            .OrderByDescending(l => l.BorrowedAt)
            .ToListAsync();
        return items.Select(MapToDto).ToList();
    }

    public async Task<List<LoanResponse>> GetByBranchAsync(int? branchId)
    {
        if(_accountContext.Role == "Employee")
             branchId = _accountContext.BranchId ?? throw new UnauthorizedAccessException();
        else if (branchId == null)
            throw new ArgumentException("BranchId is required for admins.");
        var items = await _context.Loans
            .Include(l => l.Book).Include(l => l.Branch).Include(l => l.Customer)
            .Where(l => l.BranchId == branchId)
            .OrderByDescending(l => l.BorrowedAt)
            .ToListAsync();
        return items.Select(MapToDto).ToList();
    }

    public async Task<List<LoanResponse>> GetAllAsync()
    {
        var items = await _context.Loans
            .Include(l => l.Book).Include(l => l.Branch).Include(l => l.Customer)
            .OrderByDescending(l => l.BorrowedAt)
            .ToListAsync();
        return items.Select(MapToDto).ToList();
    }
    public async Task<bool> DeleteAsync(int id)
    {
        var branchId = _accountContext.BranchId ?? throw new UnauthorizedAccessException();
        var mine = _context.Loans.Where(l => l.Id == id && l.BranchId == branchId);
        var loan = await mine.AsNoTracking().FirstOrDefaultAsync();
        if (loan == null) return false;

        await using var transaction = await _context.Database.BeginTransactionAsync();

        // Undoing at a removed branch would leave a reservation or a copy where nobody can get it.
        if (loan.ReturnedAt == null) await _context.EnsureNotRemovedAsync(branchId);

        // Only the call that removes a loan still out decides what happens to its copy.
        if (await mine.Where(l => l.ReturnedAt == null).ExecuteDeleteAsync() > 0)
        {
            // A pickup undone in time waits again and keeps holding the copy. Otherwise the copy goes back.
            if (loan.ReservationId is not int reservationId || !await _reservations.UnclaimAsync(reservationId))
                await _context.Shelf(loan.BranchId, loan.BookId).ReturnLibraryCopyAsync();
        }
        else
            await mine.ExecuteDeleteAsync();

        await transaction.CommitAsync();
        return true;
    }

    private LoanResponse MapToDto(Loan l) => new()
    {
        Id = l.Id,
        BookId = l.BookId,
        BookTitle = l.Book?.Title ?? "",
        Author = l.Book?.Author ?? "",
        CustomerId = l.CustomerId,
        CustomerFullName = l.Customer != null ? $"{l.Customer.FirstName} {l.Customer.LastName}" : "",
        BranchId = l.BranchId,
        BranchName = l.Branch?.Name ?? "",
        ReservationId = l.ReservationId,
        BorrowedAt = l.BorrowedAt,
        DueDate = l.DueDate,
        ReturnedAt = l.ReturnedAt,
        ReturnedAfterDueDate = l.ReturnedAfterDueDate,
        IsOverdue = l.ReturnedAt == null && l.DueDate < _time.GetUtcNow().UtcDateTime && l.Branch?.IsRemoved != true,
        BranchClosesAt = l.Branch?.ClosesAt,
        CanKeep = l.ReturnedAt == null && l.Branch?.IsRemoved == true,
        PhotoEndpoint = $"/api/books/{l.BookId}/photo",
    };
}
