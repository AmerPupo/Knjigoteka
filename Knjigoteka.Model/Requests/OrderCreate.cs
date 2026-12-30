using Knjigoteka.Model.Entities;
using System;
using System.ComponentModel.DataAnnotations;
using System.Collections.Generic;
using System.Linq;
using System.Text;
using System.Threading.Tasks;

namespace Knjigoteka.Model.Requests
{
    public class OrderCreate
    {
        [Required, MaxLength(500)]
        public string DeliveryAddress { get; set; } = null!;
        public string PaymentMethod { get; set; } = Order.CashOnDelivery;
    }
}
