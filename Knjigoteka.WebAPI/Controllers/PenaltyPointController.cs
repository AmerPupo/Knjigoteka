using Knjigoteka.Model.Responses;
using Knjigoteka.Services.Interfaces;
using Knjigoteka.Services.Utilities;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;

namespace Knjigoteka.WebAPI.Controllers
{
    [Route("api/penalty-points")]
    [ApiController]
    [Authorize]
    public class PenaltyPointController : ControllerBase
    {
        private readonly IPenaltyPointService _penaltyPointService;
        private readonly IReservationService _reservations;
        private readonly IAccountContext _accountContext;

        public PenaltyPointController(IPenaltyPointService penaltyPointService, IReservationService reservations, IAccountContext accountContext)
        {
            _penaltyPointService = penaltyPointService;
            _reservations = reservations;
            _accountContext = accountContext;
        }

        // Your own points, or anyone's for an admin.
        [HttpGet("{customerId:int}")]
        public async Task<ActionResult<PenaltyPointsResponse>> GetByCustomer(int customerId)
        {
            if (_accountContext.Role != "Admin" && customerId != _accountContext.AccountId) return NotFound();
            await _reservations.ExpirePendingReservationsAsync(); // a hold that just ran out is a point already
            return await _penaltyPointService.GetActiveAsync(customerId);
        }

        [Authorize(Roles = "Admin")]
        [HttpDelete("{id:int}")]
        public async Task<IActionResult> Remove(int id) =>
            await _penaltyPointService.RemoveAsync(id) ? NoContent() : NotFound();
    }

}
