using Knjigoteka.Model.Entities;
using Knjigoteka.Model.Requests;
using Knjigoteka.Model.Responses;
using Knjigoteka.Services.Database;
using Knjigoteka.Services.Interfaces;
using Knjigoteka.Services.Services;
using Knjigoteka.Services.Utilities;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;
using RabbitMQ.Client;
using System.Text;

public class LoanService : ILoanService
{
    private readonly DatabaseContext _context;
    private readonly IAccountContext _accountContext;
    private readonly IPenaltyPointService _penaltyPointService;
    private readonly IRabbitMQService _rabbitMQ;
    private readonly RabbitMQ.Client.IModel _channel;
    private readonly string _queueName = Environment.GetEnvironmentVariable("RABBITMQ_QUEUE") ?? "mailqueue";
    public LoanService(DatabaseContext context, IAccountContext accountContext, IPenaltyPointService penaltyPointService, IRabbitMQService rabbitMQ)
    {
        _context = context;
        _accountContext = accountContext;
        _penaltyPointService = penaltyPointService;
        _rabbitMQ = rabbitMQ;
        _channel = rabbitMQ.GetChannel();
    }
    public async Task<LoanResponse> CreateAsync(LoanCreate req)
    {
        var branchId = _accountContext.BranchId ?? throw new UnauthorizedAccessException();
        var bookBranch = await _context.BookBranches
            .FirstOrDefaultAsync(bb => bb.BranchId == branchId && bb.BookId == req.BookId);
        if (bookBranch == null || !bookBranch.SupportsLoans)
            throw new InvalidOperationException("Book is not borrowable at this branch.");

        if (req.ReservationId.HasValue)
        {
            var reservation = await _context.Reservations.FindAsync(req.ReservationId.Value);
            if (reservation == null || reservation.CustomerId != req.CustomerId
                || reservation.BookId != req.BookId || reservation.BranchId != branchId
                || reservation.Status != ReservationStatus.Pending)
            {
                throw new InvalidOperationException("Invalid reservation for this loan.");
            }
            reservation.Status = ReservationStatus.Claimed;
            reservation.ClaimedAt = DateTime.UtcNow;
        }
        else
        {
            if (bookBranch.LibraryCopies <= 0)
                throw new InvalidOperationException("No library copies are available at this branch.");
            bookBranch.LibraryCopies -= 1;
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

        var loan = await _context.Loans
            .Include(l => l.Book)
            .Include(l => l.Customer)
            .Include(l => l.Branch)
            .FirstOrDefaultAsync(l => l.Id == loanId);

        if (loan == null) return false;
        if(loan.BranchId != branchId) throw new UnauthorizedAccessException("You are not employed at this branch.");
        if (loan.ReturnedAt != null) throw new InvalidOperationException("Book already returned.");

        loan.ReturnedAt = DateTime.UtcNow;

        var bookBranch = await _context.BookBranches
            .FirstOrDefaultAsync(bb => bb.BranchId == loan.BranchId && bb.BookId == loan.BookId);
        if (bookBranch != null)
            bookBranch.LibraryCopies += 1;

        if (loan.ReturnedAt > loan.DueDate)
            await _penaltyPointService.AddAsync(loan.CustomerId, "Returned after the due date");

        await _context.SaveChangesAsync();
        var alerts = await _context.AvailabilityAlerts
           .Where(a => a.BookId == loan.BookId && a.BranchId == branchId)
           .Include(a => a.Customer)
           .ToListAsync();

        foreach (var alert in alerts)
        {
            var payload = alert.Customer.Email;
            var body = Encoding.UTF8.GetBytes(payload);

            _channel.BasicPublish(
                exchange: "",
                routingKey: _queueName,
                basicProperties: null,
                body: body
            );
            Console.WriteLine($"[RabbitMQ] Published payload='{payload}' to queue='{_queueName}'");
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
        var loan = await _context.Loans.FirstOrDefaultAsync(l => l.Id == id && l.BranchId == branchId);
        if (loan == null) return false;
        if (loan.ReturnedAt == null)
        {
            var bookBranch = await _context.BookBranches.FirstOrDefaultAsync(bb => bb.BranchId == loan.BranchId && bb.BookId == loan.BookId);
            if (bookBranch != null)
                bookBranch.LibraryCopies += 1;
        }
        _context.Loans.Remove(loan);
        await _context.SaveChangesAsync();
        return true;
    }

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
