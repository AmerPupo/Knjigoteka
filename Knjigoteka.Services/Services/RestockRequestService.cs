using Knjigoteka.Model.Entities;
using Knjigoteka.Model.Helpers;
using Knjigoteka.Model.Requests;
using Knjigoteka.Model.Responses;
using Knjigoteka.Model.SearchObjects;
using Knjigoteka.Services.Database;
using Knjigoteka.Services.Interfaces;
using Knjigoteka.Services.Utilities;
using Microsoft.EntityFrameworkCore;
using System;
using System.Collections.Generic;
using System.Linq;
using System.Text;
using System.Threading.Tasks;

namespace Knjigoteka.Services.Services
{
    public class RestockRequestService :
        BaseCRUDService<RestockRequestResponse, RestockRequestSearchObject, RestockRequestCreate, RestockRequestUpdate, RestockRequest>,
        IRestockRequestService
    {
        private readonly DatabaseContext _context;
        private readonly IAccountContext _accountContext;
        private readonly IOrderService _orders;

        public RestockRequestService(DatabaseContext context, IAccountContext accountContext, IOrderService orders)
            : base(context)
        {
            _context = context;
            _accountContext = accountContext;
            _orders = orders;
        }

        protected override IQueryable<RestockRequest> AddInclude(IQueryable<RestockRequest> query)
        {
            return query
                .Include(r => r.Book)
                .Include(r => r.Branch)
                .Include(r => r.Employee)
                .ThenInclude(e => e.Account);
        }

        protected override IQueryable<RestockRequest> ApplyFilter(IQueryable<RestockRequest> query, RestockRequestSearchObject? search)
        {
            query = query.OrderBy(o => o.Status).ThenBy(o => o.Id);

            if (search == null) return query;
            if (search.BookId.HasValue)
                query = query.Where(r => r.BookId == search.BookId.Value);
            if (search.BranchId.HasValue)
                query = query.Where(r => r.BranchId == search.BranchId.Value);
            if (search.EmployeeId.HasValue)
                query = query.Where(r => r.EmployeeId == search.EmployeeId.Value);
            if (search.Status.HasValue)
                query = query.Where(r => r.Status == search.Status.Value);
            return query;
        }
        public async Task<List<RestockRequestResponse>> GetByBranchAsync(int?  bookId)
        {
            var branchId = _accountContext.BranchId ?? throw new UnauthorizedAccessException("Employee must have a branch.");

            var query = AddInclude(_context.RestockRequests)
                .Where(r => r.BranchId == branchId);

            if (bookId.HasValue)
                query = query.Where(r => r.BookId == bookId.Value);

            var list = await query.OrderBy(r => r.Id).ToListAsync();
            return list.Select(MapToDto).ToList();
        }
        protected override RestockRequestResponse MapToDto(RestockRequest e)
        {
            return new RestockRequestResponse
            {
                Id = e.Id,
                BookId = e.BookId,
                BookTitle = e.Book?.Title ?? "",
                BranchId = e.BranchId,
                BranchName = e.Branch?.Name ?? "",
                EmployeeId = e.EmployeeId,
                EmployeeName = e.Employee?.Account != null
                ? $"{e.Employee.Account.FirstName} {e.Employee.Account.LastName}"
                : "",
                RequestedAt = e.RequestDate,
                QuantityRequested = e.QuantityRequested,
                Status = e.Status
            };
        }

        protected override RestockRequest MapToEntity(RestockRequestCreate req)
        {
            int employeeId = _accountContext.EmployeeId ?? throw new UnauthorizedAccessException();
            int branchId = _accountContext.BranchId ?? throw new UnauthorizedAccessException();

            return new RestockRequest
            {
                BookId = req.BookId,
                BranchId = branchId,
                EmployeeId = employeeId,
                RequestDate = DateTime.UtcNow,
                QuantityRequested = req.QuantityRequested,
                Status = RestockRequestStatus.Pending
            };
        }
        public override async Task<RestockRequestResponse> Insert(RestockRequestCreate request)
        {
            await _orders.ExpireUnpaidOrdersAsync();
            await using var transaction = await _context.Database.BeginTransactionAsync();
            await _context.EnsureNotClosingAsync(_accountContext.BranchId ?? throw new UnauthorizedAccessException());

            var warehouseStock = await _context.Books
                .Where(b => b.Id == request.BookId && !b.IsRemoved)
                .Select(b => (int?)b.WarehouseStock)
                .FirstOrDefaultAsync()
                ?? throw new RefusedException("This book isn't in the catalogue.");

            if (warehouseStock < request.QuantityRequested)
                throw new RefusedException($"Not enough copies in the central warehouse. At most {warehouseStock} available.");

            if (request.QuantityRequested <= 0)
                throw new RefusedException("The number of copies must be greater than zero.");

            var entity = MapToEntity(request);
            _context.RestockRequests.Add(entity);
            await _context.SaveChangesAsync();
            await transaction.CommitAsync();

            var full = await AddInclude(_context.RestockRequests)
                         .FirstOrDefaultAsync(r => r.Id == entity.Id)
                         ?? throw new Exception("Inserted entity not found.");

            return MapToDto(full);
        }

        public override async Task<PagedResult<RestockRequestResponse>> Get(RestockRequestSearchObject? search = null)
        {
            if (_accountContext.Role == "Admin")
            {
                return await base.Get(search);
            }

            throw new UnauthorizedAccessException("Role not allowed to view restock requests.");
        }

        protected override void MapToEntity(RestockRequestUpdate req, RestockRequest entity)
        {
            entity.QuantityRequested = req.QuantityRequested;
        }

        public async Task<bool> ApproveAsync(int id)
        {
            var request = await _context.RestockRequests.FindAsync(id)
                ?? throw new KeyNotFoundException("Request not found.");

            await _orders.ExpireUnpaidOrdersAsync(); // their books are in the warehouse again

            // All or nothing: leaving before the commit leaves the request pending.
            await using var transaction = await _context.Database.BeginTransactionAsync();
            await DecideAsync(id, RestockRequestStatus.Approved);

            // The database checks and takes in one step, so two approvals can't both get the same copies.
            var taken = await _context.Books
                .Where(b => b.Id == request.BookId && b.WarehouseStock >= request.QuantityRequested)
                .ExecuteUpdateAsync(set => set.SetProperty(b => b.WarehouseStock, b => b.WarehouseStock - request.QuantityRequested));
            if (taken == 0)
                throw new InvalidOperationException("The central warehouse no longer has enough copies.");

            await transaction.CommitAsync();
            return true;
        }

        public async Task<bool> RejectAsync(int id)
        {
            if (!await _context.RestockRequests.AnyAsync(r => r.Id == id))
                throw new KeyNotFoundException("Request not found.");

            await DecideAsync(id, RestockRequestStatus.Rejected);
            return true;
        }

        // Changes only a request that is still pending at that moment, so it is decided once.
        private async Task DecideAsync(int id, RestockRequestStatus decision)
        {
            var changed = await _context.RestockRequests
                .Where(r => r.Id == id && r.Status == RestockRequestStatus.Pending)
                .ExecuteUpdateAsync(set => set.SetProperty(r => r.Status, decision));
            if (changed == 0)
                throw new InvalidOperationException("Request already processed.");
        }

        public override async Task<bool> Delete(int id)
        {
            // Someone else's request, or one for a branch the employee has left, is not found.
            var mine = _context.RestockRequests.Where(r => r.Id == id
                && r.EmployeeId == _accountContext.EmployeeId && r.BranchId == _accountContext.BranchId);

            // Deleted only if still pending at that moment, so it can't remove a request just approved.
            if (await mine.Where(r => r.Status == RestockRequestStatus.Pending).ExecuteDeleteAsync() > 0)
                return true;

            if (await mine.AnyAsync())
                throw new InvalidOperationException("Only pending requests can be cancelled.");
            return false;
        }

    }

}
