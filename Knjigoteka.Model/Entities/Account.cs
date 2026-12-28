using System.ComponentModel.DataAnnotations;
using System.ComponentModel.DataAnnotations.Schema;

namespace Knjigoteka.Model.Entities
{
    public class Account
    {
        [Key]
        public int Id { get; set; }
        [Required]
        [MaxLength(50)]
        public string FirstName { get; set; } = null!;
        [Required]
        [MaxLength(100)]
        public string LastName { get; set; } = null!;
        [Required]
        [EmailAddress]
        public string Email { get; set; } = null!;
        [Required]
        public string PasswordHash { get; set; } = null!;
        [Required]
        public int RoleId { get; set; }
        public bool IsBlocked { get; set; } = false;

        // A new version ends every login made before it. A deactivated account has none at all.
        public int TokenVersion { get; set; }
        public bool IsDeactivated { get; set; }

        // Its password is published, so its email and password can't be changed.
        public bool IsDemo { get; set; }

        [ForeignKey(nameof(RoleId))]
        public Role Role { get; set; } = null!;
        public ICollection<Reservation> Reservations { get; set; } = new List<Reservation>();
        public ICollection<Loan> Loans { get; set; } = new List<Loan>();
        public ICollection<Order> Orders { get; set; } = new List<Order>();
        public ICollection<Rating> Ratings { get; set; } = new List<Rating>();
        public ICollection<PenaltyPoint> PenaltyPoints { get; set; } = new List<PenaltyPoint>();
    }
}

