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
        private readonly StripeService _stripe;
        private readonly TimeProvider _time;

        public OrderService(DatabaseContext context, IAccountContext accountContext, StripeService stripe, TimeProvider time)
        {
            _context = context;
            _accountContext = accountContext;
            _stripe = stripe;
            _time = time;
        }

        public async Task<OrderResponse> CheckoutAsync(OrderCreate dto)
        {
            var customerId = _accountContext.AccountId;
            var byCard = dto.PaymentMethod == Order.Card;
            if (!byCard && dto.PaymentMethod != Order.CashOnDelivery)
                throw new RefusedException("Pay by card or cash on delivery.");

            await ExpireUnpaidOrdersAsync(); // their books are for sale again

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
                OrderDate = _time.GetUtcNow().UtcDateTime,
                Status = byCard ? OrderStatus.AwaitingPayment : OrderStatus.Pending,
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

            // Inside the transaction, so if Stripe can't take the payment the cart and the stock stay as they were.
            // shortcut: the books stay locked while Stripe answers; ask after the commit if checkouts start to queue.
            string? clientSecret = null;
            if (byCard)
            {
                (order.PaymentIntentId, clientSecret) = await _stripe.CreatePaymentAsync(order.Id, order.TotalAmount);
                await _context.SaveChangesAsync();
            }
            await transaction.CommitAsync();

            var response = MapOrder(await Orders().FirstAsync(o => o.Id == order.Id));
            response.ClientSecret = clientSecret;
            return response;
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
            await ExpireUnpaidOrdersAsync();
            var orders = await Orders()
                .Where(o => o.CustomerId == _accountContext.AccountId)
                .OrderByDescending(o => o.OrderDate)
                .ToListAsync();

            return orders.Select(MapOrder).ToList();
        }

        public async Task<List<OrderResponse>> GetAllAsync(OrderStatus? status)
        {
            await ExpireUnpaidOrdersAsync();
            var orders = await Orders()
                .Where(o => status == null || o.Status == status)
                .OrderByDescending(o => o.OrderDate)
                .ToListAsync();

            return orders.Select(MapOrder).ToList();
        }

        public Task ApproveAsync(int id) => MoveAsync(id, OrderStatus.Pending, OrderStatus.Approved);

        public Task ShipAsync(int id) => MoveAsync(id, OrderStatus.Approved, OrderStatus.Shipped);

        public Task DeliverAsync(int id) => MoveAsync(id, OrderStatus.Shipped, OrderStatus.Delivered);

        public Task RejectAsync(int id) => EndPendingAsync(id, OrderStatus.Rejected);

        public async Task CancelAsync(int id)
        {
            // Someone else's order is not found.
            var customerId = _accountContext.AccountId;
            if (!await _context.Orders.AnyAsync(o => o.Id == id && o.CustomerId == customerId))
                throw new KeyNotFoundException("Order not found.");

            await EndPendingAsync(id, OrderStatus.Canceled);
        }

        // Only Stripe's signed confirmation leads here: what an app says about a payment is never taken.
        public async Task ConfirmPaymentAsync(string paymentIntentId)
        {
            await ExpireUnpaidOrdersAsync(); // past the hour it is cancelled, whether or not anything had noticed

            var matching = _context.Orders.Where(o => o.PaymentIntentId == paymentIntentId);
            var paid = await matching.Where(o => o.Status == OrderStatus.AwaitingPayment)
                .ExecuteUpdateAsync(set => set.SetProperty(o => o.Status, OrderStatus.Pending));

            // Money for a cancelled order goes back. Anything else was handled before, or isn't a payment of ours.
            if (paid == 0 && await matching.AnyAsync(o => o.Status == OrderStatus.Canceled))
                await _stripe.RefundAsync(paymentIntentId);
        }

        // Safe to call any number of times, also at the same moment.
        public async Task<int> ExpireUnpaidOrdersAsync()
        {
            var cutoff = _time.GetUtcNow().UtcDateTime - Order.PaymentWindow;
            var due = await _context.Orders
                .Where(o => o.Status == OrderStatus.AwaitingPayment && o.OrderDate <= cutoff)
                .Select(o => o.Id)
                .ToListAsync();

            var expired = 0;
            foreach (var id in due)
                if (await CloseAsync(id, OrderStatus.AwaitingPayment, OrderStatus.Canceled))
                    expired++;
            return expired;
        }

        private async Task EndPendingAsync(int id, OrderStatus end)
        {
            if (!await CloseAsync(id, OrderStatus.Pending, end))
                await RefuseMoveAsync(id, end);
        }

        // Ends an order without delivering it, so its books go back to the central warehouse.
        // False if it had already left that stage.
        private async Task<bool> CloseAsync(int id, OrderStatus from, OrderStatus end)
        {
            await using var transaction = await _context.Database.BeginTransactionAsync();
            if (!await TryMoveAsync(id, from, end))
                return false; // only one caller gets past this, so the books go back once

            var items = await _context.OrderItems.AsNoTracking()
                .Where(i => i.OrderId == id)
                .OrderBy(i => i.BookId) // the order checkout takes them in
                .ToListAsync();
            foreach (var item in items)
                await _context.Books.Where(b => b.Id == item.BookId).ExecuteUpdateAsync(set =>
                    set.SetProperty(b => b.WarehouseStock, b => b.WarehouseStock + item.Quantity));

            // A pending card order is a paid one. If the refund fails, nothing above is saved.
            // shortcut: if Stripe refunds but its answer or the commit is lost, the order stays pending and can still
            // be approved; record refunds from Stripe's charge.refunded event before taking real money.
            if (from == OrderStatus.Pending)
            {
                var payment = await _context.Orders.Where(o => o.Id == id).Select(o => o.PaymentIntentId).FirstAsync();
                if (payment != null)
                    await _stripe.RefundAsync(payment);
            }

            await transaction.CommitAsync();
            return true;
        }

        // Changes only an order that is still at the expected stage at that moment.
        private async Task<bool> TryMoveAsync(int id, OrderStatus from, OrderStatus to) =>
            await _context.Orders
                .Where(o => o.Id == id && o.Status == from)
                .ExecuteUpdateAsync(set => set.SetProperty(o => o.Status, to)) > 0;

        private async Task MoveAsync(int id, OrderStatus from, OrderStatus to)
        {
            if (!await TryMoveAsync(id, from, to))
                await RefuseMoveAsync(id, to);
        }

        private async Task RefuseMoveAsync(int id, OrderStatus to)
        {
            var current = await _context.Orders.Where(o => o.Id == id).Select(o => (OrderStatus?)o.Status).FirstOrDefaultAsync()
                ?? throw new KeyNotFoundException("Order not found.");
            var stage = current == OrderStatus.AwaitingPayment ? "awaiting payment" : current.ToString().ToLower();
            throw new RefusedException($"This order is {stage}, so it can't become {to.ToString().ToLower()}.");
        }

    }
}
