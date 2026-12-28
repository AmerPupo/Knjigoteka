using System.ComponentModel.DataAnnotations;
using System.ComponentModel.DataAnnotations.Schema;
using System.Text.Json.Serialization;

namespace Knjigoteka.Model.Entities
{
    public class Reservation
    {
        [Key]
        public int Id { get; set; }
        [Required]
        public int BookId { get; set; }
        [Required]
        public int CustomerId { get; set; }
        [Required]
        public int BranchId { get; set; }
        [Required]
        public DateTime ReservedAt { get; set; }

        public static readonly TimeSpan PickupWindow = TimeSpan.FromHours(48);
        // Worked out from ReservedAt, not stored, so the two can't disagree.
        public DateTime PickupDeadline => ReservedAt + PickupWindow;

        public DateTime? ClaimedAt { get; set; }
        public DateTime? ReturnedAt { get; set; }
        public DateTime? ExpiredAt { get; set; }
        [Required]
        public ReservationStatus Status { get; set; } = ReservationStatus.Pending;

        [ForeignKey(nameof(BookId))]
        public Book Book { get; set; } = null!;
        [ForeignKey(nameof(CustomerId))]
        public Account Customer { get; set; } = null!;
        [ForeignKey(nameof(BranchId))]
        public Branch Branch { get; set; } = null!;
    }
    public enum ReservationStatus
    {
        Pending,
        Claimed,
        Returned,
        Expired
    }
}
