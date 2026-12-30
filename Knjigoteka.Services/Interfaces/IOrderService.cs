using Knjigoteka.Model.Entities;
using Knjigoteka.Model.Requests;
using Knjigoteka.Model.Responses;
using Knjigoteka.Model.SearchObjects;
using Microsoft.AspNetCore.Mvc;
using System;
using System.Collections.Generic;
using System.Linq;
using System.Text;
using System.Threading.Tasks;

namespace Knjigoteka.Services.Interfaces
{
    public interface IOrderService
    {
        Task<OrderResponse> CheckoutAsync(OrderCreate dto);
        Task<List<OrderResponse>> GetMyOrdersAsync();
        Task<List<OrderResponse>> GetAllAsync(OrderStatus? status);
        Task ApproveAsync(int id);
        Task ShipAsync(int id);
        Task DeliverAsync(int id);
        Task RejectAsync(int id);
        Task CancelAsync(int id);
        Task ConfirmPaymentAsync(string paymentIntentId);
        Task<int> ExpireUnpaidOrdersAsync();
    }
}
