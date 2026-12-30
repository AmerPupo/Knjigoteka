using Knjigoteka.Model.SearchObjects;
using Knjigoteka.Services.Utilities;
using Npgsql;
using Knjigoteka.Services.Interfaces;
using Knjigoteka.Services.Database;
using Microsoft.EntityFrameworkCore;

namespace Knjigoteka.Services.Services
{
    public class BaseCRUDService<T, TSearch, TInsert, TUpdate, TEntity>
        : BaseService<T, TSearch, TEntity>, ICRUDService<T, TSearch, TInsert, TUpdate>
        where T : class
        where TSearch : BaseSearchObject
        where TInsert : class
        where TUpdate : class
        where TEntity : class, new()
    {
        public BaseCRUDService(DatabaseContext context) : base(context) { }

        public virtual async Task<T> Insert(TInsert request)
        {
            var entity = MapToEntity(request);
            _context.Set<TEntity>().Add(entity);
            await SaveAsync(MissingReference);
            return await GetById(_context.Entry(entity).Property<int>("Id").CurrentValue);
        }

        public virtual async Task<T> Update(int id, TUpdate request)
        {
            var entity = await Findable(id).FirstOrDefaultAsync()
                ?? throw new KeyNotFoundException();

            MapToEntity(request, entity);
            await SaveAsync(MissingReference);
            return await GetById(id);
        }

        public virtual async Task<bool> Delete(int id)
        {
            var entity = await _context.Set<TEntity>().FindAsync(id);

            if (entity == null)
                return false;

            _context.Set<TEntity>().Remove(entity);
            await SaveAsync("It is in use, so it can't be deleted.");
            return true;
        }

        private const string MissingReference = "It refers to something that doesn't exist.";

        // The database has the last word on what may point at what. Its refusal becomes ours.
        private async Task SaveAsync(string refusal)
        {
            try
            {
                await _context.SaveChangesAsync();
            }
            // Postgres 18 answers a refused delete with "restrict violation", 17 with "foreign key violation".
            catch (DbUpdateException e) when (e.InnerException is PostgresException
            {
                SqlState: PostgresErrorCodes.ForeignKeyViolation or PostgresErrorCodes.RestrictViolation
            })
            {
                throw new RefusedException(refusal);
            }
        }

        protected virtual TEntity MapToEntity(TInsert request)
        {
            throw new NotImplementedException("Override MapToEntity in your service.");
        }

        protected virtual void MapToEntity(TUpdate request, TEntity entity)
        {
            throw new NotImplementedException("Override MapToEntity in your service.");
        }
    }
}
