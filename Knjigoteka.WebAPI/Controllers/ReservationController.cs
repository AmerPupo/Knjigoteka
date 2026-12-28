using Knjigoteka.Model.Requests;
using Knjigoteka.Model.Responses;
using Knjigoteka.Model.SearchObjects;
using Knjigoteka.Services.Interfaces;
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

        public ReservationsController(
            ILogger<BaseController<ReservationResponse, ReservationSearchObject>> logger,
            IReservationService service)
            : base(logger, service)
        {
            _reservationService = service;
        }

        // A reservation is cancelled, never edited or deleted.
        [NonAction]
        public override Task<ReservationResponse> Update(int id, ReservationRequest update)
            => base.Update(id, update);

        [NonAction]
        public override Task<IActionResult> Delete(int id) => base.Delete(id);

        // Replaced by Reserve, which can say why it refused.
        [NonAction]
        public override Task<ReservationResponse> Insert(ReservationRequest insert) => base.Insert(insert);

        [HttpPost]
        [Authorize]
        public async Task<IActionResult> Reserve(ReservationRequest request)
        {
            try
            {
                return Ok(await _reservationService.Insert(request));
            }
            catch (InvalidOperationException ex)
            {
                return BadRequest(new { message = ex.Message });
            }
        }

        [HttpDelete("{id:int}/cancel")]
        [Authorize]
        public async Task<IActionResult> Cancel(int id)
        {
            try
            {
                return await _reservationService.Delete(id) ? NoContent() : NotFound(); // not theirs to see: 404
            }
            catch (InvalidOperationException ex)
            {
                return BadRequest(new { message = ex.Message });
            }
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
