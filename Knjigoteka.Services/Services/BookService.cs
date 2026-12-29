using Knjigoteka.Model;
using Knjigoteka.Model.Entities;
using Knjigoteka.Model.Requests;
using Knjigoteka.Model.Responses;
using Knjigoteka.Model.SearchObjects;
using Knjigoteka.Services.Database;
using Knjigoteka.Services.Interfaces;
using Knjigoteka.Services.Utilities;
using Microsoft.EntityFrameworkCore;
using Microsoft.ML;
using System;
using System.Collections.Generic;
using System.Linq;
using System.Text;
using System.Threading.Tasks;
using Microsoft.ML.Data;
namespace Knjigoteka.Services.Services
{
    public class BookService
        : BaseCRUDService<BookResponse, BookSearchObject, BookInsert, BookUpdate, Book>, IBookService
    {
        protected readonly DatabaseContext _context;
        private static readonly object _lock = new();
        private static MLContext? _ml;
        private static ITransformer? _model;
        private static DataViewSchema? _modelSchema;
        private static DateTime _modelBuiltAt = DateTime.MinValue;
        public BookService(DatabaseContext context) : base(context) { _context = context; }

        protected override IQueryable<Book> ApplyFilter(IQueryable<Book> query, BookSearchObject? search)
        {
            query = query.Where(b => !b.IsRemoved);
            if (search == null) return query;

            if (!string.IsNullOrWhiteSpace(search.FTS))
            {
                query = query.Where(b => b.Title.Contains(search.FTS) ||
                    b.Author.Contains(search.FTS));
            }
            if (search.GenreId.HasValue)
            {
                query = query.Where(b => b.GenreId == search.GenreId.Value);
            }

            if (search.LanguageId.HasValue)
            {
                query = query.Where(b => b.LanguageId == search.LanguageId.Value);
            }

            return query;
        }
        protected override IQueryable<Book> AddInclude(IQueryable<Book> query)
        {
            return query
                .Include(b => b.Genre)
                .Include(b => b.Language)
                .Include(b => b.BookBranches)
                .Include(b => b.Ratings);
        }
        // Hidden, not deleted. What was only waiting for the book goes, since it can't be had any more.
        public override async Task<bool> Delete(int id)
        {
            await using var transaction = await _context.Database.BeginTransactionAsync();
            var removed = await _context.Books.Where(b => b.Id == id && !b.IsRemoved)
                .ExecuteUpdateAsync(set => set.SetProperty(b => b.IsRemoved, true));
            if (removed == 0) return false;

            await _context.CartItems.Where(c => c.BookId == id).ExecuteDeleteAsync();
            await _context.AvailabilityAlerts.Where(a => a.BookId == id).ExecuteDeleteAsync();
            await _context.RestockRequests
                .Where(r => r.BookId == id && r.Status == RestockRequestStatus.Pending)
                .ExecuteUpdateAsync(set => set.SetProperty(r => r.Status, RestockRequestStatus.Rejected));

            await transaction.CommitAsync();
            return true;
        }

        protected override BookResponse MapToDto(Book e)
        {
            var avg = (e.Ratings != null && e.Ratings.Any())
            ? (double?)Math.Round(e.Ratings.Average(r => r.Score), 2)
            : null;
            return new BookResponse
            {
                Id = e.Id,
                Title = e.Title,
                Author = e.Author,
                GenreId = e.GenreId,
                GenreName = e.Genre.Name,
                LanguageId = e.LanguageId,
                LanguageName = e.Language.Name,
                ISBN = e.ISBN,
                Year = e.Year,
                WarehouseStock = e.WarehouseStock,
                CalculatedTotalQuantity = (e.BookBranches?.Sum(bb => bb.LibraryCopies + bb.CopiesForSale) ?? 0) + e.WarehouseStock,
                ShortDescription = e.ShortDescription,
                Price = e.Price,
                HasImage = e.HasCover,
                PhotoEndpoint = $"/books/{e.Id}/photo",
                AverageRating = avg,
                RatingsCount = e.Ratings.Count(),
            };
        }

        private static BookCover? NewCover(BookInsert request) =>
            request.BookImage is { Length: > 0 } file ? CoverImage.From(file) : null;

        protected override Book MapToEntity(BookInsert request)
        {
            return new Book
            {
                Title = request.Title,
                Author = request.Author,
                GenreId = request.GenreId,
                LanguageId = request.LanguageId,
                ISBN = request.ISBN,
                Year = request.Year,
                WarehouseStock = request.WarehouseStock,
                ShortDescription = request.ShortDescription,
                Price = request.Price,
                Cover = NewCover(request)
            };
        }
        protected override void MapToEntity(BookUpdate request, Book entity)
        {
            entity.Title = request.Title;
            entity.Author = request.Author;
            entity.GenreId = request.GenreId;
            entity.LanguageId = request.LanguageId;
            entity.ISBN = request.ISBN;
            entity.Year = request.Year;
            entity.WarehouseStock = request.WarehouseStock;
            entity.ShortDescription = request.ShortDescription;
            entity.Price = request.Price;
            if (NewCover(request) is { } cover)
                entity.Cover = cover;
        }
        public async Task<List<BookResponse>> RecommendAsync(int bookId, int take = 3)
        {

            var orders = await _context.Orders
                .Include(o => o.OrderItems)
                .ToListAsync();

            var pairs = new List<BookPair>();
            foreach (var o in orders)
            {
                var items = o.OrderItems
                              .Select(oi => oi.BookId)
                              .Distinct()
                              .ToList();

                if (items.Count <= 1) continue;

                foreach (var a in items)
                {
                    foreach (var b in items)
                    {
                        if (a == b) continue;
                        pairs.Add(new BookPair
                        {
                            BookId = (uint)a,
                            OtherBookId = (uint)b,
                            Label = 1f
                        });
                    }
                }
            }

            if (pairs.Count == 0)
                return new List<BookResponse>();

            EnsureModel(pairs);

            if (_model is null || _ml is null)
                return new List<BookResponse>();
            var candidates = await _context.Books
                .Where(b => b.Id != bookId && !b.IsRemoved)
                .Include(b => b.Genre)
                .Include(b => b.Language)
                .Include(b => b.BookBranches)
                .Include(b => b.Ratings)
                .ToListAsync();


            if (candidates.Count == 0)
                return new List<BookResponse>();


            var inputs = candidates.Select(c => new BookPair
            {
                BookId = (uint)bookId,
                OtherBookId = (uint)c.Id,
                Label = 0f 
            });

            var inputView = _ml.Data.LoadFromEnumerable(inputs);
            var scored = _model.Transform(inputView);

            var scores = _ml.Data.CreateEnumerable<BookPairScore>(scored, reuseRowObject: false).ToList();

            var ranked = candidates.Zip(scores, (book, sc) => new { book, sc.Score })
                                          .OrderByDescending(x => x.Score)
                                          .Take(Math.Max(1, take))
                                          .Select(x => x.book)
                                          .ToList();

            return ranked.Select(MapToDto).ToList();
        }

        private void EnsureModel(List<BookPair> pairs)
        {
            var needRebuild = (_model == null) || (DateTime.UtcNow - _modelBuiltAt > TimeSpan.FromMinutes(30));
            if (!needRebuild) return;

            lock (_lock)
            {
                if (_model != null && (DateTime.UtcNow - _modelBuiltAt <= TimeSpan.FromMinutes(30)))
                    return;

                _ml ??= new MLContext(seed: 42);
                var data = _ml.Data.LoadFromEnumerable(pairs);

                var pipeline =
                    _ml.Transforms.Conversion.MapValueToKey("BookIdEncoded", nameof(BookPair.BookId))
                      .Append(_ml.Transforms.Conversion.MapValueToKey("OtherBookIdEncoded", nameof(BookPair.OtherBookId)))
                      .Append(_ml.Recommendation().Trainers.MatrixFactorization(new Microsoft.ML.Trainers.MatrixFactorizationTrainer.Options
                      {
                          MatrixColumnIndexColumnName = "BookIdEncoded",
                          MatrixRowIndexColumnName = "OtherBookIdEncoded",
                          LabelColumnName = nameof(BookPair.Label),
                          LossFunction = Microsoft.ML.Trainers.MatrixFactorizationTrainer.LossFunctionType.SquareLossOneClass,
                          Alpha = 0.01,
                          Lambda = 0.025,
                          NumberOfIterations = 100,
                          C = 0.00001
                      }));

                _model = pipeline.Fit(data);
                _modelSchema = data.Schema;
                _modelBuiltAt = DateTime.UtcNow;
            }
        }




        private sealed class BookPair
        {
            public uint BookId { get; set; }
            public uint OtherBookId { get; set; }
            public float Label { get; set; }
        }

        private sealed class BookPairScore
        {
            public float Score { get; set; }
        }

    }
}
