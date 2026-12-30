using Knjigoteka.Model.Entities;
using Knjigoteka.Model.Requests;
using Knjigoteka.Model.Responses;
using Knjigoteka.Services.Interfaces;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;

namespace Knjigoteka.WebAPI.Controllers
{
    [ApiController]
    [Route("api/[controller]")]
    public class OrderController : ControllerBase
    {
        private readonly IOrderService _service;
        public OrderController(IOrderService service) => _service = service;

        [Authorize(Roles = "Customer,Admin,Employee")]
        [HttpPost("checkout")]
        public async Task<ActionResult<OrderResponse>> Checkout([FromBody] OrderCreate dto)
            => CreatedAtAction(nameof(GetMyOrders), new { }, await _service.CheckoutAsync(dto));

        [Authorize(Roles = "Customer,Admin,Employee")]
        [HttpGet("mine")]
        public Task<List<OrderResponse>> GetMyOrders() => _service.GetMyOrdersAsync();

        [Authorize(Roles = "Customer,Admin,Employee")]
        [HttpPost("{id:int}/cancel")]
        public Task Cancel(int id) => _service.CancelAsync(id);

        [Authorize(Roles = "Admin")]
        [HttpGet]
        public Task<List<OrderResponse>> GetAll([FromQuery] OrderStatus? status) => _service.GetAllAsync(status);

        // Unpaid card orders are also cancelled by the requests that need their books; this is for the hourly job.
        [Authorize(Roles = "Admin")]
        [HttpPost("expire")]
        public async Task<IActionResult> Expire() => Ok(new { expired = await _service.ExpireUnpaidOrdersAsync() });

        [Authorize(Roles = "Admin")]
        [HttpPost("{id:int}/approve")]
        public Task Approve(int id) => _service.ApproveAsync(id);

        [Authorize(Roles = "Admin")]
        [HttpPost("{id:int}/reject")]
        public Task Reject(int id) => _service.RejectAsync(id);

        [Authorize(Roles = "Admin")]
        [HttpPost("{id:int}/ship")]
        public Task Ship(int id) => _service.ShipAsync(id);

        [Authorize(Roles = "Admin")]
        [HttpPost("{id:int}/deliver")]
        public Task Deliver(int id) => _service.DeliverAsync(id);
    }
}
