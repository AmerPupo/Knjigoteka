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
    public LoanService(DatabaseContext context, IAccountContext accountContext, IPenaltyPointService penaltyPointService, IRabbitMQService rabbitMQ, IReservationService reservations)
    {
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

        var shelf = Shelf(branchId, req.BookId);
        if (!await shelf.AnyAsync(bb => bb.SupportsLoans))
            throw new InvalidOperationException("Book is not borrowable at this branch.");

        if (req.ReservationId.HasValue)
        {
            // Claimed only if still waiting at this moment, so one reservation can't become two loans.
            var claimed = await _context.Reservations
                .Where(r => r.Id == req.ReservationId.Value && r.CustomerId == req.CustomerId
                    && r.BookId == req.BookId && r.BranchId == branchId && r.Status == ReservationStatus.Pending)
                .ExecuteUpdateAsync(set => set
                    .SetProperty(r => r.Status, ReservationStatus.Claimed)
                    .SetProperty(r => r.ClaimedAt, DateTime.UtcNow));
            if (claimed == 0)
                throw new InvalidOperationException("Invalid reservation for this loan.");
        }
        else
        {
            // The database checks and takes in one step, as a reservation does.
            var taken = await shelf.Where(bb => bb.LibraryCopies > 0)
                .ExecuteUpdateAsync(set => set.SetProperty(bb => bb.LibraryCopies, bb => bb.LibraryCopies - 1));
            if (taken == 0)
                throw new InvalidOperationException("No library copies are available at this branch.");
        }

        var loan = new Loan
        {
            BookId = req.BookId,
            CustomerId = req.CustomerId,
            BranchId = branchId,
            ReservationId = req.ReservationId,
            BorrowedAt = DateTime.UtcNow,
            DueDate = DateTime.UtcNow.AddDays(30)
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

        var loan = await _context.Loans.AsNoTracking().FirstOrDefaultAsync(l => l.Id == loanId);

        if (loan == null || loan.BranchId != branchId) return false;

        var returnedAt = DateTime.UtcNow;
        await using (var transaction = await _context.Database.BeginTransactionAsync())
        {
            // Marked only if still out at this moment, so two returns can't add the copy twice.
            var marked = await _context.Loans
                .Where(l => l.Id == loanId && l.ReturnedAt == null)
                .ExecuteUpdateAsync(set => set.SetProperty(l => l.ReturnedAt, returnedAt));
            if (marked == 0) throw new InvalidOperationException("Book already returned.");

            await ReturnCopyAsync(loan);

            if (returnedAt > loan.DueDate)
                await _penaltyPointService.AddAsync(loan.CustomerId, "Returned after the due date");

            await transaction.CommitAsync();
        }

        var alerts = await _context.AvailabilityAlerts
           .Where(a => a.BookId == loan.BookId && a.BranchId == branchId)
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
            .Where(l => l.CustomerId == customerId && l.BranchId == branchId)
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

        // Only the call that removes a loan still out gives its copy back.
        if (await mine.Where(l => l.ReturnedAt == null).ExecuteDeleteAsync() > 0)
            await ReturnCopyAsync(loan);
        else
            await mine.ExecuteDeleteAsync();

        await transaction.CommitAsync();
        return true;
    }

    private IQueryable<BookBranch> Shelf(int branchId, int bookId) =>
        _context.BookBranches.Where(bb => bb.BranchId == branchId && bb.BookId == bookId);

    private Task ReturnCopyAsync(Loan loan) => Shelf(loan.BranchId, loan.BookId)
        .ExecuteUpdateAsync(set => set.SetProperty(bb => bb.LibraryCopies, bb => bb.LibraryCopies + 1));

    private static LoanResponse MapToDto(Loan l) => new()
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
        ReturnedAfterDueDate = l.ReturnedAt.HasValue && l.ReturnedAt > l.DueDate,
        PhotoEndpoint = $"/api/books/{l.BookId}/photo",
    };
}
