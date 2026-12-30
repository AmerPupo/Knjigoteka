using Knjigoteka.Model.Entities;
using Knjigoteka.Model.Requests;
using Knjigoteka.Model.Responses;
using Knjigoteka.Services.Database;
using Knjigoteka.Services.Interfaces;
using Knjigoteka.Services.Utilities;
using Microsoft.EntityFrameworkCore;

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
            if (dto.PaymentMethod != Order.CashOnDelivery)
                throw new RefusedException("Only cash on delivery is available.");

            // All or nothing: leaving before the commit puts back every copy already taken.
            await using var transaction = await _context.Database.BeginTransactionAsync();
            await _context.LockAccountAsync(customerId); // one cart can't become two orders

            // Always in the same order, so two orders for the same books can't wait for each other forever.
            var cart = await _context.CartItems
                .Where(ci => ci.CustomerId == customerId)
                .OrderBy(ci => ci.BookId)
                .ToListAsync();
            if (cart.Count == 0)
                throw new RefusedException("Your cart is empty.");

            var order = new Order
            {
                CustomerId = customerId,
                OrderDate = DateTime.UtcNow,
                Status = OrderStatus.Pending,
                PaymentMethod = dto.PaymentMethod,
                DeliveryAddress = dto.DeliveryAddress
            };

            foreach (var item in cart)
            {
                var books = _context.Books.Where(b => b.Id == item.BookId && !b.IsRemoved);

                // The database checks and takes in one step, so the last copy can't be ordered twice.
                var taken = await books
                    .Where(b => b.WarehouseStock >= item.Quantity)
                    .ExecuteUpdateAsync(set => set.SetProperty(b => b.WarehouseStock, b => b.WarehouseStock - item.Quantity));

                var book = await books.AsNoTracking().FirstOrDefaultAsync()
                    ?? throw new RefusedException("A book in your cart is no longer in the catalogue.");
                if (taken == 0)
                    throw new RefusedException($"Not enough copies of '{book.Title}' (at most {book.WarehouseStock}).");

                order.OrderItems.Add(new OrderItem { BookId = item.BookId, Quantity = item.Quantity, UnitPrice = book.Price });
            }

            var booksTotal = order.OrderItems.Sum(i => i.UnitPrice * i.Quantity);
            order.DeliveryFee = Order.DeliveryFeeFor(booksTotal);
            order.TotalAmount = booksTotal + order.DeliveryFee;

            _context.Orders.Add(order);
            _context.CartItems.RemoveRange(cart);
            await _context.SaveChangesAsync();
            await transaction.CommitAsync();

            return MapOrder(await Orders().FirstAsync(o => o.Id == order.Id));
        }

        private IQueryable<Order> Orders() => _context.Orders
            .Include(o => o.OrderItems).ThenInclude(oi => oi.Book)
            .Include(o => o.Customer);

        private static OrderResponse MapOrder(Order o) => new()
        {
            Id = o.Id,
            CreatedAt = o.OrderDate,
            CustomerName = o.Customer != null ? o.Customer.FirstName + " " + o.Customer.LastName : "",
            Status = o.Status,
            PaymentMethod = o.PaymentMethod,
            DeliveryAddress = o.DeliveryAddress,
            DeliveryFee = o.DeliveryFee,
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
            var orders = await Orders()
                .Where(o => o.CustomerId == _accountContext.AccountId)
                .OrderByDescending(o => o.OrderDate)
                .ToListAsync();

            return orders.Select(MapOrder).ToList();
        }

        public async Task<List<OrderResponse>> GetAllAsync(OrderStatus? status)
        {
            var orders = await Orders()
                .Where(o => status == null || o.Status == status)
                .OrderByDescending(o => o.OrderDate)
                .ToListAsync();

            return orders.Select(MapOrder).ToList();
        }

        public Task ApproveAsync(int id) => MoveAsync(id, OrderStatus.Pending, OrderStatus.Approved);

        public Task ShipAsync(int id) => MoveAsync(id, OrderStatus.Approved, OrderStatus.Shipped);

        public Task DeliverAsync(int id) => MoveAsync(id, OrderStatus.Shipped, OrderStatus.Delivered);

        public Task RejectAsync(int id) => CloseAsync(id, OrderStatus.Rejected);

        public async Task CancelAsync(int id)
        {
            // Someone else's order is not found.
            var customerId = _accountContext.AccountId;
            if (!await _context.Orders.AnyAsync(o => o.Id == id && o.CustomerId == customerId))
                throw new KeyNotFoundException("Order not found.");

            await CloseAsync(id, OrderStatus.Canceled);
        }

        // Ends a pending order without delivering it, so its books go back to the central warehouse.
        private async Task CloseAsync(int id, OrderStatus end)
        {
            await using var transaction = await _context.Database.BeginTransactionAsync();
            await MoveAsync(id, OrderStatus.Pending, end); // only one caller gets past this, so the books go back once

            var items = await _context.OrderItems.AsNoTracking()
                .Where(i => i.OrderId == id)
                .OrderBy(i => i.BookId) // the order checkout takes them in
                .ToListAsync();
            foreach (var item in items)
                await _context.Books.Where(b => b.Id == item.BookId).ExecuteUpdateAsync(set =>
                    set.SetProperty(b => b.WarehouseStock, b => b.WarehouseStock + item.Quantity));

            await transaction.CommitAsync();
        }

        // Changes only an order that is still at the expected stage at that moment.
        private async Task MoveAsync(int id, OrderStatus from, OrderStatus to)
        {
            var moved = await _context.Orders
                .Where(o => o.Id == id && o.Status == from)
                .ExecuteUpdateAsync(set => set.SetProperty(o => o.Status, to));
            if (moved > 0) return;

            var current = await _context.Orders.Where(o => o.Id == id).Select(o => (OrderStatus?)o.Status).FirstOrDefaultAsync()
                ?? throw new KeyNotFoundException("Order not found.");
            throw new RefusedException($"This order is {current.ToString().ToLower()}, so it can't become {to.ToString().ToLower()}.");
        }

    }
}
