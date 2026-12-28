using Knjigoteka.Model.Entities;
using Knjigoteka.Model.Requests;
using Knjigoteka.Model.Responses;
using Knjigoteka.Services.Database;
using Knjigoteka.Services.Interfaces;
using Knjigoteka.Services.Utilities;
using Microsoft.EntityFrameworkCore;

public class SaleService : ISaleService
{
    private readonly DatabaseContext _db;
    private readonly IAccountContext _accountContext;

    public SaleService(DatabaseContext db, IAccountContext accountContext)
    {
        _db = db;
        _accountContext = accountContext;
    }

    public async Task<SaleResponse> InsertAsync(SaleInsert request)
    {
        if (request.Items == null || request.Items.Count == 0)
            throw new Exception("A sale needs at least one item.");
        if (request.Items.Any(i => i.Quantity <= 0))
            throw new Exception("Quantity must be greater than 0.");

        var branchId = _accountContext.BranchId ?? throw new UnauthorizedAccessException();

        var sale = new Sale
        {
            EmployeeId = _accountContext.EmployeeId ?? throw new UnauthorizedAccessException(),
            BranchId = branchId,
            SaleDate = DateTime.UtcNow
        };

        // All or nothing: leaving before the commit puts back every copy already taken.
        await using var transaction = await _db.Database.BeginTransactionAsync();

        // Always in the same order, so two sales of the same books can't wait for each other forever.
        foreach (var item in request.Items.OrderBy(i => i.BookId))
        {
            // The database checks and takes in one step, so the last copy can't be sold twice.
            var taken = await _db.BookBranches
                .Where(b => b.BranchId == branchId && b.BookId == item.BookId && b.CopiesForSale >= item.Quantity)
                .ExecuteUpdateAsync(set => set.SetProperty(b => b.CopiesForSale, b => b.CopiesForSale - item.Quantity));

            var stock = await _db.BookBranches
                .AsNoTracking()
                .Include(b => b.Book)
                .FirstOrDefaultAsync(b => b.BranchId == branchId && b.BookId == item.BookId)
                ?? throw new Exception($"Book (id={item.BookId}) is not available at this branch.");

            if (taken == 0)
                throw new Exception($"Not enough copies of '{stock.Book.Title}' in stock (at most {stock.CopiesForSale}).");

            sale.Items.Add(new SaleItem
            {
                BookId = item.BookId,
                Quantity = item.Quantity,
                UnitPrice = stock.Book.Price
            });
            sale.TotalAmount += stock.Book.Price * item.Quantity;
        }

        _db.Sales.Add(sale);
        await _db.SaveChangesAsync();
        await transaction.CommitAsync();

        var full = await _db.Sales
            .Include(s => s.Employee).ThenInclude(e => e.Account)
            .Include(s => s.Branch)
            .Include(s => s.Items).ThenInclude(si => si.Book)
            .FirstOrDefaultAsync(s => s.Id == sale.Id);

        return MapToDto(full!);
    }


    public async Task<List<SaleResponse>> GetAllAsync(int? branchId = null, DateTime? dateFrom = null, DateTime? dateTo = null)
    {
        var q = _db.Sales
            .Include(s => s.Employee).ThenInclude(e => e.Account)
            .Include(s => s.Branch)
            .Include(s => s.Items).ThenInclude(i => i.Book)
            .AsQueryable();

        if (_accountContext.Role == "Employee")
            branchId = _accountContext.BranchId ?? throw new UnauthorizedAccessException();
        if (branchId.HasValue)
            q = q.Where(s => s.BranchId == branchId.Value);
        if (dateFrom.HasValue)
            q = q.Where(s => s.SaleDate >= dateFrom.Value.AsUtc());
        if (dateTo.HasValue)
            q = q.Where(s => s.SaleDate <= dateTo.Value.AsUtc());

        var sales = await q.OrderByDescending(s => s.SaleDate).ToListAsync();
        return sales.Select(MapToDto).ToList();
    }


    private SaleResponse MapToDto(Sale sale) => new SaleResponse
    {
        Id = sale.Id,
        EmployeeId = sale.EmployeeId,
        EmployeeName = $"{sale.Employee.Account.FirstName} {sale.Employee.Account.LastName}",
        BranchId = sale.BranchId,
        BranchName = sale.Branch.Name,
        SaleDate = sale.SaleDate,
        TotalAmount = sale.TotalAmount,
        Items = sale.Items.Select(i => new SaleItemResponse
        {
            Id = i.Id,
            BookId = i.BookId,
            BookTitle = i.Book.Title,
            Quantity = i.Quantity,
            UnitPrice = i.UnitPrice
        }).ToList()
    };

}
