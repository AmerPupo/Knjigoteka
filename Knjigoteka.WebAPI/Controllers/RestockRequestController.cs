using Knjigoteka.Model.Helpers;
using Knjigoteka.Model.Requests;
using Knjigoteka.Model.Responses;
using Knjigoteka.Model.SearchObjects;
using Knjigoteka.Services.Interfaces;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;

namespace Knjigoteka.WebAPI.Controllers
{
    [ApiController]
    [Route("api/[controller]")]
    public class RestockRequestsController : BaseCRUDController<
        RestockRequestResponse, RestockRequestSearchObject, RestockRequestCreate, RestockRequestUpdate>
    {
        private readonly IRestockRequestService _service;

        public RestockRequestsController(
            ILogger<BaseController<RestockRequestResponse, RestockRequestSearchObject>> logger,
            IRestockRequestService service)
            : base(logger, service)
        {
            _service = service;
        }
        [Authorize(Roles = "Admin")]
        [HttpGet]
        public override Task<PagedResult<RestockRequestResponse>> Get([FromQuery] RestockRequestSearchObject? search = null)
            => base.Get(search);

        [Authorize(Roles = "Admin")]
        [HttpGet("{id}")]
        public override Task<RestockRequestResponse> GetById(int id) => base.GetById(id);

        [Authorize(Roles = "Employee")]
        [HttpPost]
        public override Task<RestockRequestResponse> Insert([FromBody] RestockRequestCreate insert)
            => base.Insert(insert);

        // A request is cancelled and sent again, never edited.
        [NonAction]
        public override Task<RestockRequestResponse> Update(int id, RestockRequestUpdate update)
            => base.Update(id, update);

        [Authorize(Roles = "Admin")]
        [HttpPost("{id:int}/approve")]
        public async Task<IActionResult> Approve(int id)
        {
            try
            {
                var ok = await _service.ApproveAsync(id);
                return ok ? Ok() : NotFound();
            }
            catch (Exception ex)
            {
                return BadRequest(ex.Message);
            }
        }
        [Authorize(Roles = "Admin")]
        [HttpPost("{id:int}/reject")]
        public async Task<IActionResult> Reject(int id)
        {
            try
            {
                var ok = await _service.RejectAsync(id);
                return ok ? Ok() : NotFound();
            }
            catch (Exception ex)
            {
                return BadRequest(ex.Message);
            }
        }

        [HttpGet("bybranch")]
        [Authorize(Roles = "Employee")]
        public async Task<ActionResult<List<RestockRequestResponse>>> GetByBranch([FromQuery] int? bookId = null)
        {
            var result = await _service.GetByBranchAsync(bookId);
            return Ok(result);
        }
        [Authorize(Roles = "Employee")]
        [HttpDelete("{id:int}")]
        public override async Task<IActionResult> Delete(int id)
        {
            try
            {
                var deleted = await _service.Delete(id);
                return deleted ? NoContent() : NotFound();
            }
            catch (Exception ex)
            {
                return BadRequest(ex.Message);
            }
        }

    }

}
