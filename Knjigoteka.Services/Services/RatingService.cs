using Knjigoteka.Model;
using Knjigoteka.Model.Entities;
using Knjigoteka.Model.Requests;
using Knjigoteka.Model.Responses;
using Knjigoteka.Model.SearchObjects;
using Knjigoteka.Services.Database;
using Knjigoteka.Services.Interfaces;
using Knjigoteka.Services.Services;
using Knjigoteka.Services.Utilities;
using Microsoft.EntityFrameworkCore;

public class RatingService
    : BaseCRUDService<RatingResponse, RatingSearchObject, RatingInsert, RatingUpdate, Rating>, IRatingService
{
    private readonly DatabaseContext _context;
    private readonly IAccountContext _accountContext;

    public RatingService(DatabaseContext context, IAccountContext accountContext)
        : base(context)
    {
        _context = context;
        _accountContext = accountContext;
    }

    protected override IQueryable<Rating> AddInclude(IQueryable<Rating> query)
    {
        return query.Include(r => r.Book).Include(r => r.Customer);
    }

    // Ratings carry names, so only an admin sees other people's.
    private IQueryable<Rating> Visible(IQueryable<Rating> query)
    {
        if (_accountContext.Role == "Admin") return query;

        var accountId = _accountContext.AccountId;
        return query.Where(r => r.CustomerId == accountId);
    }

    // Delivered to this customer, or borrowed by them and returned.
    private IQueryable<int> EligibleBookIds(int customerId) =>
        _context.OrderItems
            .Where(i => i.Order.CustomerId == customerId && i.Order.Status == OrderStatus.Delivered)
            .Select(i => i.BookId)
            .Union(_context.Loans
                .Where(l => l.CustomerId == customerId && l.ReturnedAt != null)
                .Select(l => l.BookId));

    public Task<List<int>> GetEligibleBookIdsAsync() => EligibleBookIds(_accountContext.AccountId).ToListAsync();

    private async Task EnsureEligibleAsync(int bookId)
    {
        if (!await EligibleBookIds(_accountContext.AccountId).AnyAsync(id => id == bookId))
            throw new RefusedException("You can rate a book after it was delivered to you or you returned it.");
    }

    public override async Task<RatingResponse> Insert(RatingInsert req)
    {
        var customerId = _accountContext.AccountId;
        await EnsureEligibleAsync(req.BookId);

        await using var transaction = await _context.Database.BeginTransactionAsync();
        await _context.LockAccountAsync(customerId); // a double tap must change the rating, not add a second

        var rating = await _context.Ratings
            .FirstOrDefaultAsync(r => r.CustomerId == customerId && r.BookId == req.BookId);
        if (rating == null)
            _context.Ratings.Add(rating = MapToEntity(req));
        else
            rating.Score = req.Score;

        await _context.SaveChangesAsync();
        await transaction.CommitAsync();
        return await GetById(rating.Id);
    }

    public override async Task<RatingResponse> GetById(int id)
    {
        var entity = await Visible(AddInclude(_context.Ratings)).FirstOrDefaultAsync(r => r.Id == id)
            ?? throw new KeyNotFoundException("Rating not found.");

        return MapToDto(entity);
    }

    protected override IQueryable<Rating> ApplyFilter(IQueryable<Rating> query, RatingSearchObject? search)
    {
        query = Visible(query);
        if (search == null) return query;
        if (search.BookId.HasValue)
            query = query.Where(r => r.BookId == search.BookId.Value);
        if (search.CustomerId.HasValue)
            query = query.Where(r => r.CustomerId == search.CustomerId.Value);
        if (search.MinScore.HasValue)
            query = query.Where(r => r.Score >= search.MinScore.Value);
        if (search.MaxScore.HasValue)
            query = query.Where(r => r.Score <= search.MaxScore.Value);
        return query;
    }
    public override async Task<RatingResponse> Update(int id, RatingUpdate req)
    {
        var entity = await _context.Ratings.Include(r => r.Customer)
            .FirstOrDefaultAsync(r => r.Id == id && r.CustomerId == _accountContext.AccountId)
            ?? throw new KeyNotFoundException("Rating not found.");

        await EnsureEligibleAsync(entity.BookId);
        MapToEntity(req, entity);
        await _context.SaveChangesAsync();
        return MapToDto(entity);
    }

    public override async Task<bool> Delete(int id)
    {
        var entity = await _context.Ratings.FindAsync(id);
        if (entity == null || entity.CustomerId != _accountContext.AccountId)
            return false;

        _context.Ratings.Remove(entity);
        await _context.SaveChangesAsync();
        return true;
    }

    protected override RatingResponse MapToDto(Rating r)
    {
        return new RatingResponse
        {
            Id = r.Id,
            BookId = r.BookId,
            BookTitle = r.Book?.Title ?? "",
            CustomerId = r.CustomerId,
            CustomerFullName = r.Customer != null ? $"{r.Customer.FirstName} {r.Customer.LastName}" : "",
            Score = r.Score,
            CreatedAt = r.CreatedAt
        };
    }

    protected override Rating MapToEntity(RatingInsert req)
    {
        return new Rating
        {
            BookId = req.BookId,
            CustomerId = _accountContext.AccountId,
            Score = req.Score,
            CreatedAt = DateTime.UtcNow
        };
    }

    protected override void MapToEntity(RatingUpdate req, Rating entity)
    {
        entity.Score = req.Score;
    }

    public async Task<List<RatingResponse>> GetByCustomerAsync(int customerId)
    {
        var items = await _context.Ratings
            .Include(r => r.Book)
            .Include(r => r.Customer)
            .Where(r => r.CustomerId == customerId)
            .OrderByDescending(r => r.CreatedAt)
            .ToListAsync();

        return items.Select(MapToDto).ToList();
    }
}
