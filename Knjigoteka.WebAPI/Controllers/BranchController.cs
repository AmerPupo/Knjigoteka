using Knjigoteka.Model.Requests;
using Knjigoteka.Model.Responses;
using Knjigoteka.Model.SearchObjects;
using Knjigoteka.Services.Interfaces;
using Knjigoteka.Services.Services;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;

namespace Knjigoteka.WebAPI.Controllers
{
    [Route("api/[controller]")]
    [ApiController]
    [Authorize(Roles = "Admin")]
    public class BranchesController
        : BaseCRUDController<BranchResponse, BranchSearchObject, BranchInsert, BranchUpdate>
    {
        public readonly IBranchService _service;

        public BranchesController(
            ILogger<BaseController<BranchResponse, BranchSearchObject>> logger,
            IBranchService service)
            : base(logger, service) {
            _service = service;
        }
        /// <summary>Says the branch will close. It can be removed a week later.</summary>
        [HttpPost("{id}/closing-notice")]
        public Task<BranchResponse> AnnounceClosing(int id) => _service.AnnounceClosingAsync(id);

        [HttpDelete("{id}/closing-notice")]
        public async Task<IActionResult> WithdrawClosing(int id) =>
            await _service.WithdrawClosingAsync(id) ? NoContent() : NotFound();

        [HttpPost("{id}/report")]
        [Authorize(Roles = "Admin")]
        public async Task<BranchReportResponse> GetReport(int id, [FromBody] BranchReportRequest req)
        {
            req.BranchId = id;
            return await _service.GetBranchReportAsync(req);
        }

    }
}
