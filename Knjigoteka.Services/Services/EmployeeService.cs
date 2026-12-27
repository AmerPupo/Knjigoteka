using Knjigoteka.Model.Entities;
using Knjigoteka.Model.Requests;
using Knjigoteka.Model.Responses;
using Knjigoteka.Model.SearchObjects;
using Knjigoteka.Services.Database;
using Knjigoteka.Services.Interfaces;
using Knjigoteka.Services.Services;
using Knjigoteka.Services.Utilities;
using Microsoft.EntityFrameworkCore;

public class EmployeeService
    : BaseCRUDService<EmployeeResponse, EmployeeSearchObject, EmployeeInsert, EmployeeUpdate, Employee>, IEmployeeService
{
    public EmployeeService(DatabaseContext context) : base(context) { }

    protected override IQueryable<Employee> AddInclude(IQueryable<Employee> query)
        => query.Include(e => e.Account).Include(e => e.Branch);

    protected override IQueryable<Employee> ApplyFilter(IQueryable<Employee> query, EmployeeSearchObject? search)
    {
        query = query.Where(e => e.IsActive);

        if (search == null) return query;

        if (!string.IsNullOrWhiteSpace(search.NameFTS))
        {
            query = query.Where(e =>
                (e.Account.FirstName + " " + e.Account.LastName).ToLower().Contains(search.NameFTS.ToLower()));
        }
        if (search.BranchId.HasValue)
            query = query.Where(e => e.BranchId == search.BranchId.Value);

        if (search.HiredAfter.HasValue)
            query = query.Where(e => e.EmploymentDate >= search.HiredAfter.Value.AsUtc());

        if (search.HiredBefore.HasValue)
            query = query.Where(e => e.EmploymentDate <= search.HiredBefore.Value.AsUtc());

        return query;
    }
    public override async Task<EmployeeResponse> Insert(EmployeeInsert request)
    {
        var employee = MapToEntity(request);

        var account = await _context.Accounts.FindAsync(request.AccountId)
            ?? throw new Exception("Account not found.");
        // A login carries one branch, so an account is never an employee of two.
        if (await _context.Employees.AnyAsync(e => e.AccountId == request.AccountId && e.IsActive))
            throw new Exception("This account is already an employee.");
        account.RoleId = 2;

        await _context.Employees.AddAsync(employee);
        await _context.SaveChangesAsync();

        var full = await _context.Employees
            .Include(e => e.Account)
            .Include(e => e.Branch)
            .FirstOrDefaultAsync(e => e.Id == employee.Id);

        return MapToDto(full!);
    }
    public override async Task<EmployeeResponse> Update(int id, EmployeeUpdate request)
    {
        var employee = await _context.Employees
            .Include(e => e.Account)   
            .Include(e => e.Branch) 
            .FirstOrDefaultAsync(e => e.Id == id)
            ?? throw new Exception("Employee not found.");

        MapToEntity(request, employee);
        await _context.SaveChangesAsync();

        if (employee.Account == null)
            employee.Account = await _context.Accounts.FindAsync(employee.AccountId);
        if (employee.Branch == null)
            employee.Branch = await _context.Branches.FindAsync(employee.BranchId);

        return MapToDto(employee);
    }

    public override async Task<bool> Delete(int id)
    {
        var employee = await _context.Employees.FindAsync(id);
        if (employee == null)
            return false;

        employee.IsActive = false;

        var account = await _context.Accounts.FindAsync(employee.AccountId);
        if (account != null)
            account.RoleId = 3;

        await _context.SaveChangesAsync();
        return true;
    }

    protected override EmployeeResponse MapToDto(Employee e)
        => new EmployeeResponse
        {
            Id = e.Id,
            AccountId = e.AccountId,
            FullName = $"{e.Account.FirstName} {e.Account.LastName}",
            BranchId = e.BranchId,
            BranchName = e.Branch.Name,
            EmploymentDate = e.EmploymentDate,
            IsActive = e.IsActive
        };

    protected override Employee MapToEntity(EmployeeInsert req)
        => new Employee
        {
            AccountId = req.AccountId,
            BranchId = req.BranchId,
            EmploymentDate = DateTime.UtcNow,
            IsActive = true
        };

    protected override void MapToEntity(EmployeeUpdate req, Employee entity)
    {
        entity.BranchId = req.BranchId;
    }
}
