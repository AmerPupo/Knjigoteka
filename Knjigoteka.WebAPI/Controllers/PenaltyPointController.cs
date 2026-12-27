using Knjigoteka.Model.Entities;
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
        private readonly IAccountContext _accountContext;

        public PenaltyPointController(IPenaltyPointService penaltyPointService, IAccountContext accountContext)
        {
            _penaltyPointService = penaltyPointService;
            _accountContext = accountContext;
        }

        [HttpGet("{customerId:int}/count")]
        public async Task<ActionResult<int>> GetCount(int customerId)
        {
            if (!MayRead(customerId)) return NotFound();
            return await _penaltyPointService.GetCountAsync(customerId);
        }

        [HttpGet("{customerId:int}")]
        public async Task<ActionResult<List<PenaltyPoint>>> GetByCustomer(int customerId)
        {
            if (!MayRead(customerId)) return NotFound();
            return await _penaltyPointService.GetByCustomerAsync(customerId);
        }

        // Your own points, or anyone's for an admin.
        private bool MayRead(int customerId) =>
            _accountContext.Role == "Admin" || customerId == _accountContext.AccountId;
    }

}
