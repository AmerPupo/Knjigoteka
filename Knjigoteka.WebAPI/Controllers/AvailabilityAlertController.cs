namespace Knjigoteka.WebAPI.Controllers
{
    using Knjigoteka.Model.Requests;
    using Knjigoteka.Model.Responses;
    using Knjigoteka.Services.Interfaces;
    using Microsoft.AspNetCore.Authorization;
    using Microsoft.AspNetCore.Mvc;

    [ApiController]
    [Route("api/[controller]")]
    [Authorize]
    public class AvailabilityAlertController : ControllerBase
    {
        private readonly IAvailabilityAlertService _service;
        public AvailabilityAlertController(IAvailabilityAlertService service) => _service = service;

        [HttpPost]
        public async Task<ActionResult<AvailabilityAlertResponse>> Create(AvailabilityAlertCreate dto)
        {
            try
            {
                var result = await _service.CreateAsync(dto);
                return Ok(result);
            }
            catch (Exception ex)
            {
                return BadRequest(ex.Message);
            }
        }

        [HttpGet("mine")]
        public Task<List<AvailabilityAlertResponse>> MyAlerts() => _service.GetMyAlertsAsync();

        [Authorize(Roles = "Admin,Employee")]
        [HttpGet]
        public Task<List<AvailabilityAlertResponse>> All() => _service.GetAllAsync();

        [HttpDelete("{id:int}")]
        public async Task<IActionResult> Delete(int id)
        {
            var ok = await _service.DeleteAsync(id);
            return ok ? NoContent() : NotFound();
        }
    }

}
