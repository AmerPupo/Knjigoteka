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
        await EnsureBranchExistsAsync(request.BranchId);
        var account = await _context.Accounts
            .FirstOrDefaultAsync(a => a.Id == request.AccountId && !a.IsDeactivated)
            ?? throw new RefusedException("This account doesn't exist.");
        // An account has one role, so this would take the admin's rights away.
        if (account.RoleId == RoleIds.Admin)
            throw new RefusedException("An admin can't also be an employee.");
        // A login carries one branch, so an account is never an employee of two.
        if (await _context.Employees.AnyAsync(e => e.AccountId == request.AccountId && e.IsActive))
            throw new RefusedException("This account is already an employee.");
        account.RoleId = RoleIds.Employee; // saved together with the new employee

        return await base.Insert(request);
    }

    public override async Task<EmployeeResponse> Update(int id, EmployeeUpdate request)
    {
        await EnsureBranchExistsAsync(request.BranchId);
        return await base.Update(id, request);
    }

    public override async Task<bool> Delete(int id)
    {
        // Only a current employee: removing an old record again must not touch the account.
        var employee = await Findable(id).FirstOrDefaultAsync();
        if (employee == null)
            return false;

        employee.IsActive = false;
        employee.Account.RoleId = RoleIds.Customer;

        await _context.SaveChangesAsync();
        return true;
    }

    private async Task EnsureBranchExistsAsync(int branchId)
    {
        if (!await _context.Branches.AnyAsync(b => b.Id == branchId && !b.IsRemoved))
            throw new RefusedException("This branch doesn't exist.");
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
