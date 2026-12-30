using Knjigoteka.Model.Requests;
using Knjigoteka.Model.Responses;
using Knjigoteka.Model.SearchObjects;
using Knjigoteka.Services.Database;
using Knjigoteka.Services.Interfaces;
using Knjigoteka.Services.Utilities;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;

namespace Knjigoteka.WebAPI.Controllers
{
    [Route("api/[controller]")]
    public class BooksController
        : BaseCRUDController<BookResponse, BookSearchObject, BookInsert, BookUpdate>
    {
        public readonly IBookService _service;
        public BooksController(
            ILogger<BaseController<BookResponse, BookSearchObject>> logger,
            IBookService service)
            : base(logger, service)
        {
            _service = service;
        }
        [HttpGet("{id:int}/photo")]
        [AllowAnonymous]
        public async Task<IActionResult> GetPhoto(int id, [FromServices] DatabaseContext db)
        {
            var cover = await db.BookCovers.AsNoTracking().FirstOrDefaultAsync(c => c.BookId == id);
            if (cover == null)
                return NotFound();

            return File(cover.Image, cover.ContentType ?? "image/png");
        }

        [HttpPost("{id:int}/photo")]
        [Authorize(Roles = "Admin")]
        public async Task<IActionResult> UploadPhoto(int id, IFormFile file, [FromServices] DatabaseContext db)
        {
            var book = await db.Books.FirstOrDefaultAsync(b => b.Id == id && !b.IsRemoved);
            if (book == null) return NotFound();
            if (file == null || file.Length == 0) return BadRequest("No file.");

            using var ms = new MemoryStream();
            await file.CopyToAsync(ms);
            book.Cover = CoverImage.From(ms.ToArray()); // what the sender calls the file is ignored

            await db.SaveChangesAsync();
            return Ok();
        }
        [Authorize(Roles = "Admin")]
        [HttpPost]
        public override Task<BookResponse> Insert([FromBody] BookInsert insert)
            => base.Insert(insert);

        [Authorize(Roles = "Admin")]
        [HttpPut("{id}")]
        public override Task<BookResponse> Update(int id, [FromBody] BookUpdate update)
            => base.Update(id, update);

        [Authorize(Roles = "Admin")]
        [HttpDelete("{id}")]
        public override Task<IActionResult> Delete(int id) => base.Delete(id);

        [Authorize]
        [HttpGet("{id}/recommend")]
        public async Task<List<BookResponse>> Recommend(int id, [FromQuery] int take = 3)
       => await _service.RecommendAsync(id, take);
    }
}
