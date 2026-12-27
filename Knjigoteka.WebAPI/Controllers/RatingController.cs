using Knjigoteka.Model.Requests;
using Knjigoteka.Model.Responses;
using Knjigoteka.Model.SearchObjects;
using Knjigoteka.Services.Interfaces;
using Knjigoteka.Services.Utilities;
using Knjigoteka.WebAPI.Controllers;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;

[ApiController]
[Route("api/[controller]")]
[Authorize]
public class RatingController : BaseCRUDController<RatingResponse, RatingSearchObject, RatingInsert, RatingUpdate>
{
    private readonly IRatingService _service;
    private readonly IAccountContext _accountContext;

    public RatingController(
        ILogger<BaseController<RatingResponse, RatingSearchObject>> logger,
        IRatingService service,
        IAccountContext accountContext)
        : base(logger, service)
    {
        _service = service;
        _accountContext = accountContext;
    }

    [HttpGet("book/{bookId:int}")]
    [AllowAnonymous]
    public async Task<List<RatingResponse>> GetByBook(int bookId)
        => await _service.GetByBookAsync(bookId);

    [HttpGet("mine")]
    public async Task<List<RatingResponse>> GetMine()
        => await _service.GetByCustomerAsync(_accountContext.AccountId);
 


}
