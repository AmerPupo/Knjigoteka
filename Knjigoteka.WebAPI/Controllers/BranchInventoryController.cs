using Knjigoteka.Model;
using Knjigoteka.Model.Helpers;
using Knjigoteka.Model.Requests;
using Knjigoteka.Model.Responses;
using Knjigoteka.Model.SearchObjects;
using Knjigoteka.Services.Interfaces;
using Knjigoteka.Services.Services;
using Knjigoteka.Services.Utilities;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;

namespace Knjigoteka.WebAPI.Controllers
{
    [Route("api/branches/inventory")]
    [ApiController]
    public class BranchInventoryController : ControllerBase
    {
        private readonly IBranchInventoryService _service;
        private readonly ILogger<BranchInventoryController> _logger;

        private readonly IAccountContext _accountContext;

        public BranchInventoryController(IBranchInventoryService service, ILogger<BranchInventoryController> logger,
            IAccountContext accountContext)
        {
            _service = service;
            _logger = logger;
            _accountContext = accountContext;
        }

        [HttpGet]
        public async Task<PagedResult<BranchInventoryResponse>> Get([FromQuery] BranchInventorySearchObject search)
            => await _service.GetAsync(search);


        [HttpPut]
        [Authorize(Roles = "Employee")]
        public async Task<IActionResult> Upsert([FromBody] BranchInventoryUpsert request)
        {
            var branchId = _accountContext.BranchId ?? throw new UnauthorizedAccessException();
            try
            {
                if (request == null)
                {
                    return BadRequest("Request body cannot be null");
                }

                await _service.UpsertAsync(branchId, request);
                return Ok("Inventory updated successfully");
            }
            catch (KeyNotFoundException ex)
            {
                _logger.LogWarning(ex, "Book not found for branch {BranchId}, book {BookId}", branchId, request?.BookId);
                return NotFound(ex.Message);
            }
            catch (InvalidOperationException ex)
            {
                _logger.LogWarning(ex, "Invalid operation for branch {BranchId}, book {BookId}", branchId, request?.BookId);
                return BadRequest(ex.Message);
            }
            catch (Exception ex)
            {
                _logger.LogError(ex, "Error occurred while upserting inventory for branch {BranchId}", branchId);
                return StatusCode(500, "An error occurred while processing your request");
            }
        }
        [HttpGet("availability/{bookId}")]
        public async Task<IActionResult> GetAvailabilityByBookId(int bookId)
        {
            var result = await _service.GetAvailabilityByBookIdAsync(bookId);
            return Ok(result);
        }

    }
}
