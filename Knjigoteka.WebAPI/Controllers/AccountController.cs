using Knjigoteka.Model.Requests;
using Knjigoteka.Model.Responses;
using Knjigoteka.Model.SearchObjects;
using Knjigoteka.Services.Interfaces;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;

[Route("api/[controller]")]
[ApiController]
public class AccountController : ControllerBase
{
    private readonly IAccountService _auth;

    public AccountController(IAccountService auth) => _auth = auth;

    [AllowAnonymous]
    [HttpPost("register")]
    public async Task<IActionResult> Register(RegisterRequest dto)
    {
        await _auth.RegisterAsync(dto);
        return Ok(new { message = "Registration successful." });
    }

    [AllowAnonymous]
    [HttpPost("login")]
    public async Task<ActionResult<LoginResponse>> Login(LoginRequest dto)
    {
        var result = await _auth.LoginAsync(dto);
        return Ok(result);
    }
    [HttpGet("me")]
    public async Task<ActionResult<AccountResponse>> GetCurrentAccount()
    {
        return await _auth.GetCurrentAccountAsync();
    }
    [Authorize(Roles = "Admin, Employee")]
    [HttpGet("~/api/Customers")]
    public async Task<ActionResult<List<AccountResponse>>> GetCustomers([FromQuery] CustomerSearchObject search)
    {
        var customers = await _auth.GetCustomersAsync(search);
        return Ok(new { items = customers });
    }
    [HttpPost("change-password")]
    public async Task<ActionResult<ChangePasswordResponse>> ChangePassword([FromBody] ChangePasswordRequest dto)
    {
        try
        {
            return Ok(await _auth.ChangePasswordAsync(dto));
        }
        catch (UnauthorizedAccessException ex)
        {
            return Unauthorized(new { message = ex.Message });
        }
        catch (ArgumentException ex)
        {
            return BadRequest(new { message = ex.Message });
        }
        catch (Exception ex)
        {
            return StatusCode(500, new { message = "Server error: " + ex.Message });
        }
    }
    [HttpPost("edit-profile")]
    public async Task<ActionResult<EditProfileResponse>> EditProfile([FromBody] EditProfileRequest dto)
    {
        try
        {
            return Ok(await _auth.EditProfileAsync(dto));
        }
        catch (ArgumentException ex)
        {
            return BadRequest(new { message = ex.Message });
        }
    }


}
