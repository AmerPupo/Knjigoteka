using Knjigoteka.Model.Helpers;
using Knjigoteka.Model.SearchObjects;
using Knjigoteka.Services.Database;
using Knjigoteka.Services.Interfaces;
using Microsoft.EntityFrameworkCore;

namespace Knjigoteka.Services.Services
{
    public class BaseService<T, TSearch, TEntity> : IService<T, TSearch>
        where T : class
        where TSearch : BaseSearchObject
        where TEntity : class
    {
        protected readonly DatabaseContext _context;

        public BaseService(DatabaseContext context)
        {
            _context = context;
        }

        public virtual async Task<PagedResult<T>> Get(TSearch? search = null)
        {
            // Postgres promises no order of its own, and pages need one. A filter's own OrderBy replaces this.
            var query = _context.Set<TEntity>().OrderBy(e => EF.Property<int>(e, "Id")).AsQueryable();
            query = ApplyFilter(query, search);
            query = AddInclude(query);

            var totalCount = search?.IncludeTotalCount == true ? await query.CountAsync() : 0;

            if (search?.Page > 0 && search?.PageSize > 0)
            {
                query = query
                    .Skip((search.Page - 1) * search.PageSize)
                    .Take(search.PageSize);
            }

            var list = await query.ToListAsync();

            return new PagedResult<T>
            {
                Items = list.Select(MapToDto).ToList(),
                TotalCount = totalCount
            };
        }

        public virtual async Task<T> GetById(int id)
        {
            // Read afresh, so it also shows what the database worked out while saving.
            var entity = await Findable(id).AsNoTracking().FirstOrDefaultAsync()
                ?? throw new KeyNotFoundException();

            return MapToDto(entity);
        }

        // With the same related records as a list, and what a list hides isn't found by its id either.
        protected IQueryable<TEntity> Findable(int id) =>
            ApplyFilter(AddInclude(_context.Set<TEntity>()), null).Where(e => EF.Property<int>(e, "Id") == id);

        protected virtual IQueryable<TEntity> ApplyFilter(IQueryable<TEntity> query, TSearch? search)
        {
            return query;
        }
        protected virtual IQueryable<TEntity> AddInclude(IQueryable<TEntity> query)
        {
            return query;
        }
        protected virtual T MapToDto(TEntity entity)
        {
            throw new NotImplementedException("You must override MapToDto in your service.");
        }
    }
}
