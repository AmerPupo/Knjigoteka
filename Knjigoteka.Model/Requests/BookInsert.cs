using System;
using System.Collections.Generic;
using System.ComponentModel.DataAnnotations;
using System.Linq;
using System.Text;
using System.Threading.Tasks;
using Knjigoteka.Model.Helpers;

namespace Knjigoteka.Model.Requests
{
    public class BookInsert
    {
        [Required, MaxLength(200)]
        public string Title { get; set; } = null!;
        [Required, MaxLength(150)]
        public string Author { get; set; } = null!;
        public int GenreId { get; set; }
        public int LanguageId { get; set; }
        // 10 characters, the last of which may be X, or 13 digits. Hyphens may separate them.
        [Required, RegularExpression(@"^(?:(?:[0-9]-?){9}[0-9Xx]|(?:[0-9]-?){12}[0-9])$",
            ErrorMessage = "An ISBN has 10 or 13 digits.")]
        public string ISBN { get; set; } = null!;
        [CurrentYearRange(0)]
        public int Year { get; set; }
        [Range(0, int.MaxValue)]
        public int WarehouseStock { get; set; }
        [Required, MaxLength(1000)]
        public string ShortDescription { get; set; } = null!;
        [Range(0.01, 10000.00)]
        public decimal Price { get; set; }
        /// <summary>The cover. Left out, a book has none, or keeps the one it has.</summary>
        public byte[]? BookImage { get; set; }
    }
}
