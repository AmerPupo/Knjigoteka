using Microsoft.EntityFrameworkCore;
using System.ComponentModel.DataAnnotations;
using System.ComponentModel.DataAnnotations.Schema;
using System.Text.Json.Serialization;

namespace Knjigoteka.Model.Entities
{
    public class Order
    {
        [Key]
        public int Id { get; set; }
        [Required]
        public int CustomerId { get; set; }
        [Required]
        public DateTime OrderDate { get; set; } = DateTime.UtcNow;
        [Precision(18, 2)]
        public decimal TotalAmount { get; set; }
        [Precision(18, 2)]
        public decimal DeliveryFee { get; set; } // part of TotalAmount
        [Required]
        public string PaymentMethod { get; set; } = null!; // only CashOnDelivery so far
        [Required]
        public string DeliveryAddress { get; set; } = null!;
        [Required]
        public OrderStatus Status { get; set; } = OrderStatus.Pending;

        [ForeignKey(nameof(CustomerId))]
        public Account Customer { get; set; } = null!;
        public ICollection<OrderItem> OrderItems { get; set; } = new List<OrderItem>();

        public const string CashOnDelivery = "CashOnDelivery";

        /// <summary>Books costing this much or more are delivered free.</summary>
        public static decimal DeliveryFeeFor(decimal booksTotal) => booksTotal >= 50m ? 0m : 5m;
    }
    public enum OrderStatus
    {
        Pending,
        Approved,
        Shipped,
        Canceled,
        Delivered,
        Rejected
    }

}
