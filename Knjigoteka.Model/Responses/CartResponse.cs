using Knjigoteka.Model.Entities;
using System;
using System.Collections.Generic;
using System.Linq;
using System.Text;
using System.Threading.Tasks;

namespace Knjigoteka.Model.Responses
{
    public class CartResponse
    {
        public List<CartItemResponse> Items { get; set; } = new();
        public decimal DeliveryFee => Items.Count == 0 ? 0 : Order.DeliveryFeeFor(BooksTotal);
        public decimal Total => BooksTotal + DeliveryFee;
        private decimal BooksTotal => Items.Sum(i => i.LineTotal);
    }

}
