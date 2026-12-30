using Knjigoteka.Model.Entities;
using System;
using System.Collections.Generic;
using System.Linq;
using System.Text;
using System.Text.Json.Serialization;
using System.Threading.Tasks;

namespace Knjigoteka.Model.Responses
{
    public class OrderResponse
    {
        public int Id { get; set; }
        public DateTime CreatedAt { get; set; }
        public string CustomerName { get; set; } = null!;
        public OrderStatus Status { get; set; }
        public string DeliveryAddress { get; set; } = null!;
        public decimal DeliveryFee { get; set; }
        public decimal TotalAmount { get; set; }
        public string PaymentMethod { get; set; } = null!;
        public string? ClientSecret { get; set; } // only in the answer to a card checkout: the app pays with it
        public List<OrderItemResponse> Items { get; set; } = new();
    }
}
