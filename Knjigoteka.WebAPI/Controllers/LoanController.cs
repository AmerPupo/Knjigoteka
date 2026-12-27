using Knjigoteka.Model.Requests;
using Knjigoteka.Model.Responses;
using Knjigoteka.Services.Interfaces;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;

[ApiController]
[Route("api/[controller]")]
public class LoansController : ControllerBase
{
    private readonly ILoanService _service;
    public LoansController(ILoanService service) => _service = service;

    [HttpPost]
    [Authorize(Roles = "Employee")]
    public async Task<ActionResult<LoanResponse>> Create(LoanCreate req)
    {
        try
        {
            var result = await _service.CreateAsync(req);
            return Ok(result);
        }
        catch (Exception ex)
        {
            return BadRequest(ex.Message);
        }
    }

    [HttpPost("{id:int}/return")]
    [Authorize(Roles = "Employee")]
    public async Task<IActionResult> Return(int id)
    {
        try
        {
            var ok = await _service.ReturnAsync(id);
            return ok ? Ok() : NotFound();
        }
        catch (Exception ex)
        {
            return BadRequest(ex.Message);
        }
    }

    [HttpGet("mine")]
    [Authorize]
    public async Task<List<LoanResponse>> Mine() => await _service.GetMineAsync();

    [HttpGet("customer/{customerId:int}")]
    [Authorize(Roles = "Employee")]
    public async Task<List<LoanResponse>> ByCustomer(int customerId) => await _service.GetByCustomerAsync(customerId);

    [HttpGet("branch/{branchId:int}")]
    [Authorize(Roles = "Admin, Employee")]
    public async Task<List<LoanResponse>> ByBranch(int? branchId) => await _service.GetByBranchAsync(branchId);

    [HttpGet]
    [Authorize(Roles = "Admin")]
    public async Task<List<LoanResponse>> All() => await _service.GetAllAsync();
    [HttpDelete("{id:int}")]
    [Authorize(Roles = "Employee")]
    public async Task<IActionResult> Delete(int id) =>
        await _service.DeleteAsync(id) ? Ok(true) : NotFound();
}
