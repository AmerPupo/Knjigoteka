using System.ComponentModel.DataAnnotations;
using System.ComponentModel.DataAnnotations.Schema;

namespace Knjigoteka.Model.Entities
{
    public class BookBranch
    {
        [Required]
        public int BookId { get; set; }
        [Required]

        public int BranchId { get; set; }
        public bool SupportsLoans { get; set; }

        [Required]
        [Range(0, int.MaxValue, ErrorMessage = "Library copies must be zero or more.")]
        public int LibraryCopies { get; set; }
        [Required]
        [Range(0, int.MaxValue, ErrorMessage = "Copies for sale must be zero or more.")]
        public int CopiesForSale { get; set; }
        [ForeignKey(nameof(BookId))]
        public Book Book { get; set; } = null!;
        [ForeignKey(nameof(BranchId))]
        public Branch Branch { get; set; } = null!;
    }
}
