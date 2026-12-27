using Knjigoteka.Model.Entities;
using Knjigoteka.Model.Requests;
using Knjigoteka.Model.Responses;
using Knjigoteka.Model.SearchObjects;
using Knjigoteka.Services.Interfaces;
using Knjigoteka.Services.Utilities;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;

namespace Knjigoteka.WebAPI.Controllers
{
    [Route("api/[controller]")]
    [ApiController]
    public class ReservationsController
        : BaseCRUDController<ReservationResponse, ReservationSearchObject, ReservationRequest, ReservationRequest>
    {
        private readonly IReservationService _reservationService;
        private readonly IAccountContext _accountContext;

        public ReservationsController(
            ILogger<BaseController<ReservationResponse, ReservationSearchObject>> logger,
            IReservationService service,
            IAccountContext accountContext)
            : base(logger, service)
        {
            _reservationService = service;
            _accountContext = accountContext;
        }

        // A reservation is cancelled, never edited or deleted.
        [NonAction]
        public override Task<ReservationResponse> Update(int id, ReservationRequest update)
            => base.Update(id, update);

        [NonAction]
        public override Task<IActionResult> Delete(int id) => base.Delete(id);

        [HttpDelete("{id:int}/cancel")]
        [Authorize] 
        public async Task<IActionResult> Cancel(int id)
        {
            var dto = await _reservationService.GetById(id); // 404 unless the caller may see it

            var isOwner = dto.CustomerId == _accountContext.AccountId;

            if (isOwner && !string.Equals(dto.Status, ReservationStatus.Pending.ToString(), StringComparison.OrdinalIgnoreCase))
                return BadRequest("You can only cancel reservations that are Pending.");

            var deleted = await _reservationService.Delete(id);
            return deleted ? NoContent() : NotFound();
        }





        [HttpPost("expire")]
        [Authorize(Roles = "Admin")]
        public async Task<IActionResult> ExpirePending()
        {
            try
            {
                var count = await _reservationService.ExpirePendingReservationsAsync();
                return Ok(new { expired = count });
            }
            catch (Exception ex)
            {
                return StatusCode(500, ex.Message);
            }
        }
    }
}
