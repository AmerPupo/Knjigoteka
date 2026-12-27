using System.ComponentModel.DataAnnotations;
using System.ComponentModel.DataAnnotations.Schema;

namespace Knjigoteka.Model.Entities
{
    public class PenaltyPoint
    {
        [Key]
        public int Id { get; set; }
        [Required]
        public int CustomerId { get; set; }
        [Required]
        [MaxLength(50)]
        public string Reason { get; set; } = null!; // e.g. "Returned after the due date", "Unclaimed reservation"
        [Required]
        public DateTime CreatedAt { get; set; } = DateTime.UtcNow;

        [ForeignKey(nameof(CustomerId))]
        public Account Customer { get; set; } = null!;
    }
}
