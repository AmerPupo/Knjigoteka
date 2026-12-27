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
    private readonly IAccountContext _account;
    private readonly IPenaltyPointService _penaltyPoints;
    private readonly IRabbitMQService _rabbitMQ;
    private readonly RabbitMQ.Client.IModel _channel;
    private readonly string _queueName = Environment.GetEnvironmentVariable("RABBITMQ_QUEUE") ?? "mailqueue";
    public LoanService(DatabaseContext context, IAccountContext account, IPenaltyPointService penaltyPoints, IRabbitMQService rabbitMQ)
    {
        _context = context;
        _account = account;
        _penaltyPoints = penaltyPoints;
        _rabbitMQ = rabbitMQ;
        _channel = rabbitMQ.GetChannel();
    }
    public async Task<LoanResponse> CreateAsync(LoanCreate req)
    {
        var branchId = _account.BranchId ?? throw new UnauthorizedAccessException();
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
            .Include(b => b.Book)
            .Include(b => b.Customer)
            .Include(b => b.Branch)
            .FirstAsync(b => b.Id == loan.Id);

        return MapToDto(full);
    }


    public async Task<bool> ReturnAsync(int loanId)
    {
        var branchId = _account.BranchId ?? throw new UnauthorizedAccessException();

        var loan = await _context.Loans
            .Include(b => b.Book)
            .Include(b => b.Customer)
            .Include(b => b.Branch)
            .FirstOrDefaultAsync(b => b.Id == loanId);

        if (loan == null) return false;
        if(loan.BranchId != branchId) throw new UnauthorizedAccessException("You are not employed at this branch.");
        if (loan.ReturnedAt != null) throw new InvalidOperationException("Book already returned.");

        loan.ReturnedAt = DateTime.UtcNow;

        var bookBranch = await _context.BookBranches
            .FirstOrDefaultAsync(bb => bb.BranchId == loan.BranchId && bb.BookId == loan.BookId);
        if (bookBranch != null)
            bookBranch.LibraryCopies += 1;

        if (loan.ReturnedAt > loan.DueDate)
            await _penaltyPoints.AddAsync(loan.CustomerId, "Returned after the due date");

        await _context.SaveChangesAsync();
        var subs = await _context.AvailabilityAlerts
           .Where(n => n.BookId == loan.BookId && n.BranchId == branchId)
           .Include(n => n.Customer)
           .ToListAsync();

        foreach (var sub in subs)
        {
            var payload = sub.Customer.Email;
            var body = Encoding.UTF8.GetBytes(payload);

            _channel.BasicPublish(
                exchange: "",
                routingKey: _queueName,
                basicProperties: null,
                body: body
            );
            Console.WriteLine($"[RabbitMQ] Published payload='{payload}' to queue='{_queueName}'");
            _context.AvailabilityAlerts.Remove(sub);
        }

        await _context.SaveChangesAsync();
        return true;
    }

    public async Task<List<LoanResponse>> GetMineAsync()
    {
        var customerId = _account.AccountId;
        var items = await _context.Loans
            .Include(b => b.Book).Include(b => b.Branch).Include(b => b.Customer)
            .Where(b => b.CustomerId == customerId)
            .OrderByDescending(b => b.BorrowedAt)
            .ToListAsync();
        return items.Select(MapToDto).ToList();
    }

    public async Task<List<LoanResponse>> GetByCustomerAsync(int customerId)
    {
        var branchId = _account.BranchId ?? throw new UnauthorizedAccessException();
        var items = await _context.Loans
            .Include(b => b.Book).Include(b => b.Branch).Include(b => b.Customer)
            .Where(b => b.CustomerId == customerId && b.BranchId == branchId)
            .OrderByDescending(b => b.BorrowedAt)
            .ToListAsync();
        return items.Select(MapToDto).ToList();
    }

    public async Task<List<LoanResponse>> GetByBranchAsync(int? branchId)
    {
        if(_account.Role == "Employee")
             branchId = _account.BranchId ?? throw new UnauthorizedAccessException();
        else if (branchId == null)
            throw new ArgumentException("BranchId is required for admins.");
        var items = await _context.Loans
            .Include(b => b.Book).Include(b => b.Branch).Include(b => b.Customer)
            .Where(b => b.BranchId == branchId)
            .OrderByDescending(b => b.BorrowedAt)
            .ToListAsync();
        return items.Select(MapToDto).ToList();
    }

    public async Task<List<LoanResponse>> GetAllAsync()
    {
        var items = await _context.Loans
            .Include(b => b.Book).Include(b => b.Branch).Include(b => b.Customer)
            .OrderByDescending(b => b.BorrowedAt)
            .ToListAsync();
        return items.Select(MapToDto).ToList();
    }
    public async Task<bool> DeleteAsync(int id)
    {
        var branchId = _account.BranchId ?? throw new UnauthorizedAccessException();
        var loan = await _context.Loans.FirstOrDefaultAsync(b => b.Id == id && b.BranchId == branchId);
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

    private static LoanResponse MapToDto(Loan b) => new()
    {
        Id = b.Id,
        BookId = b.BookId,
        BookTitle = b.Book?.Title ?? "",
        Author = b.Book?.Author ?? "",
        CustomerId = b.CustomerId,
        CustomerFullName = b.Customer != null ? $"{b.Customer.FirstName} {b.Customer.LastName}" : "",
        BranchId = b.BranchId,
        BranchName = b.Branch?.Name ?? "",
        ReservationId = b.ReservationId,
        BorrowedAt = b.BorrowedAt,
        DueDate = b.DueDate,
        ReturnedAt = b.ReturnedAt,
        ReturnedAfterDueDate = b.ReturnedAt.HasValue && b.ReturnedAt > b.DueDate,
        PhotoEndpoint = $"/api/books/{b.BookId}/photo",
    };
}
