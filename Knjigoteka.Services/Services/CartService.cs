using Knjigoteka.Model.Entities;
using Knjigoteka.Model.Requests;
using Knjigoteka.Model.Responses;
using Knjigoteka.Services.Database;
using Knjigoteka.Services.Interfaces;
using Knjigoteka.Services.Utilities;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Storage;

namespace Knjigoteka.Services.Services
{
    public class CartService : ICartService
    {
        private readonly DatabaseContext _db;
        private readonly IAccountContext _accountContext;
        private readonly IOrderService _orders;

        public CartService(DatabaseContext db, IAccountContext accountContext, IOrderService orders)
        {
            _db = db;
            _accountContext = accountContext;
            _orders = orders;
        }

        public async Task<CartResponse> GetAsync()
        {
            var items = await _db.CartItems
                .Include(ci => ci.Book)
                .Where(ci => ci.CustomerId == _accountContext.AccountId)
                .OrderByDescending(ci => ci.AddedAt)
                .ToListAsync();

            return new CartResponse
            {
                Items = items.Select(ci => new CartItemResponse
                {
                    BookId = ci.BookId,
                    Title = ci.Book.Title,
                    Author = ci.Book.Author,
                    UnitPrice = ci.Book.Price,
                    Quantity = ci.Quantity,
                    PhotoEndpoint = $"/books/{ci.BookId}/photo",
                }).ToList()
            };
        }

        public async Task<CartResponse> UpsertAsync(CartItemUpsert dto)
        {
            if (dto.Quantity < 0)
                throw new RefusedException("The number of copies can't be negative.");

            await _orders.ExpireUnpaidOrdersAsync(); // so a book nobody paid for can be added

            await using var transaction = await LockCartAsync(); // a double tap must not add a second line

            var book = await _db.Books.FirstOrDefaultAsync(b => b.Id == dto.BookId && !b.IsRemoved)
                       ?? throw new KeyNotFoundException("Book not found.");

            var item = await _db.CartItems
                .FirstOrDefaultAsync(ci => ci.CustomerId == _accountContext.AccountId && ci.BookId == dto.BookId);

            if (dto.Quantity == 0)
            {
                if (item != null)
                {
                    _db.CartItems.Remove(item);
                    await _db.SaveChangesAsync();
                    await transaction.CommitAsync();
                }
                return await GetAsync();
            }

            if (dto.Quantity > book.WarehouseStock)
                throw new RefusedException($"Only {book.WarehouseStock} of '{book.Title}' can be ordered.");

            if (item == null)
            {
                item = new CartItem
                {
                    CustomerId = _accountContext.AccountId,
                    BookId = dto.BookId,
                    Quantity = dto.Quantity,
                    AddedAt = DateTime.UtcNow
                };
                _db.CartItems.Add(item);
            }
            else
            {
                item.Quantity = dto.Quantity;
            }

            await _db.SaveChangesAsync();
            await transaction.CommitAsync();
            return await GetAsync();
        }

        public async Task<bool> RemoveAsync(int bookId)
        {
            await using var transaction = await LockCartAsync();
            var item = await _db.CartItems
                .FirstOrDefaultAsync(ci => ci.CustomerId == _accountContext.AccountId && ci.BookId == bookId);
            if (item == null) return false;

            _db.CartItems.Remove(item);
            await _db.SaveChangesAsync();
            await transaction.CommitAsync();
            return true;
        }

        public async Task ClearAsync()
        {
            await using var transaction = await LockCartAsync();
            var items = _db.CartItems.Where(ci => ci.CustomerId == _accountContext.AccountId);
            _db.CartItems.RemoveRange(items);
            await _db.SaveChangesAsync();
            await transaction.CommitAsync();
        }

        // Every change to a cart waits its turn, so none can overlap another one or a checkout.
        private async Task<IDbContextTransaction> LockCartAsync()
        {
            var transaction = await _db.Database.BeginTransactionAsync();
            await _db.LockAccountAsync(_accountContext.AccountId);
            return transaction;
        }
    }
}
