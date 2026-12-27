using Knjigoteka.Model.Entities;
using Knjigoteka.Services.Interfaces;
using Microsoft.AspNetCore.Mvc;

namespace Knjigoteka.WebAPI.Controllers
{
    [Route("api/penalty-points")]
    [ApiController]
    public class PenaltyPointController : ControllerBase
    {
        private readonly IPenaltyPointService _penaltyPointService;

        public PenaltyPointController(IPenaltyPointService penaltyPointService)
        {
            _penaltyPointService = penaltyPointService;
        }

        [HttpGet("{customerId:int}/count")]
        public async Task<int> GetPoints(int customerId)
            => await _penaltyPointService.GetPointsAsync(customerId);

        [HttpGet("{customerId:int}")]
        public async Task<List<PenaltyPoint>> GetByCustomer(int customerId)
            => await _penaltyPointService.GetByCustomerAsync(customerId);
    }

}
