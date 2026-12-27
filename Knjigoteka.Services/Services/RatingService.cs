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
