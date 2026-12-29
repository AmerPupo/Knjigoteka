using Knjigoteka.Model.Entities;
using Knjigoteka.Model.Requests;
using Knjigoteka.Model.Responses;
using Knjigoteka.Services.Database;
using Knjigoteka.Services.Interfaces;
using Knjigoteka.Services.Utilities;
using Microsoft.EntityFrameworkCore;
using System.Data;

namespace Knjigoteka.Services.Services
{
    public class OrderService : IOrderService
    {
        private readonly DatabaseContext _context;
        private readonly IAccountContext _accountContext;

        public OrderService(DatabaseContext context, IAccountContext accountContext)
        {
            _context = context;
            _accountContext = accountContext;
        }

        public async Task<OrderResponse> CheckoutAsync(OrderCreate dto)
        {
            var customerId = _accountContext.AccountId;

            var cart = await _context.CartItems
                .Include(ci => ci.Book)
                .Where(ci => ci.CustomerId == customerId)
                .ToListAsync();

            if (cart.Count == 0)
                throw new InvalidOperationException("Cart is empty.");

            if (cart.Any(ci => ci.Quantity <= 0))
                throw new InvalidOperationException("Invalid quantity in cart.");

            // Stops two orders changing the same stock. Serializable would also refuse orders for different books on Postgres.
            await using var tx = await _context.Database.BeginTransactionAsync(IsolationLevel.RepeatableRead);
            try
            {
                foreach (var ci in cart)
                {
                    var book = await _context.Books.SingleOrDefaultAsync(b => b.Id == ci.BookId && !b.IsRemoved);
                    if (book == null)
                        throw new KeyNotFoundException($"Book (Id={ci.BookId}) not found.");

                    if (book.WarehouseStock < ci.Quantity)
                        throw new InvalidOperationException($"Not enough stock for '{book.Title}'. Requested: {ci.Quantity}, available: {book.WarehouseStock}.");
                }

                var total = cart.Sum(i => i.Book.Price * i.Quantity);

                var order = new Order
                {
                    CustomerId = customerId,
                    OrderDate = DateTime.UtcNow,
                    Status = OrderStatus.Pending,
                    PaymentMethod = dto.PaymentMethod,
                    DeliveryAddress = dto.DeliveryAddress,
                    TotalAmount = total
                };

                _context.Orders.Add(order);
                await _context.SaveChangesAsync();

                var orderItems = new List<OrderItem>();
                foreach (var ci in cart)
                {
                    var book = await _context.Books.SingleAsync(b => b.Id == ci.BookId);
                    book.WarehouseStock -= ci.Quantity;
                    if (book.WarehouseStock < 0)
                        throw new InvalidOperationException($"Stock underflow for '{book.Title}'.");

                    orderItems.Add(new OrderItem
                    {
                        OrderId = order.Id,
                        BookId = ci.BookId,
                        Quantity = ci.Quantity,
                        UnitPrice = ci.Book.Price
                    });
                }

                _context.OrderItems.AddRange(orderItems);

                _context.CartItems.RemoveRange(cart);

                await _context.SaveChangesAsync();

                await tx.CommitAsync();

                return MapOrder(order);
            }
            catch
            {
                await tx.RollbackAsync();
                throw;
            }
        }

        private static OrderResponse MapOrder(Order o) => new()
        {
            Id = o.Id,
            CreatedAt = o.OrderDate,
            CustomerName = o.Customer != null ? o.Customer.FirstName + " " + o.Customer.LastName : "",
            Status = o.Status,
            PaymentMethod = o.PaymentMethod,
            TotalAmount = o.TotalAmount,
            Items = o.OrderItems.Select(oi => new OrderItemResponse
            {
                BookId = oi.BookId,
                Title = oi.Book.Title,
                Author = oi.Book.Author,
                Quantity = oi.Quantity,
                UnitPrice = oi.UnitPrice,
                PhotoEndpoint = $"/api/books/{oi.BookId}/photo",
            }).ToList()
        };

        public async Task<List<OrderResponse>> GetMyOrdersAsync()
        {
            var orders = await _context.Orders
                .Include(o => o.OrderItems).ThenInclude(oi => oi.Book)
                .Include(o => o.Customer)
                .Where(o => o.CustomerId == _accountContext.AccountId)
                .OrderByDescending(o => o.OrderDate)
                .ToListAsync();

            return orders.Select(MapOrder).ToList();
        }

        public async Task<List<OrderResponse>> GetAllAsync()
        {
            var orders = await _context.Orders
                .Include(o => o.OrderItems).ThenInclude(oi => oi.Book)
                .Include(o => o.Customer)
                .OrderByDescending(o => o.OrderDate)
                .ToListAsync();

            return orders.Select(MapOrder).ToList();
        }
        public async Task<bool> ApproveAsync(int id)
        {
            var order = await _context.Orders.FindAsync(id);
            if (order == null)
                return false;
            if (order.Status != OrderStatus.Pending)
                throw new InvalidOperationException("This order has already been processed.");

            order.Status = OrderStatus.Approved;
            await _context.SaveChangesAsync();
            return true;
        }

        public async Task<bool> RejectAsync(int id)
        {
            var order = await _context.Orders.FindAsync(id);
            if (order == null)
                return false;
            if (order.Status != OrderStatus.Pending)
                throw new InvalidOperationException("This order has already been processed.");

            order.Status = OrderStatus.Rejected;
            await _context.SaveChangesAsync();
            return true;
        }

    }
}
