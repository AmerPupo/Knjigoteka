using System.ComponentModel.DataAnnotations;
using System.ComponentModel.DataAnnotations.Schema;

namespace Knjigoteka.Model.Entities
{
    public class Branch
    {
        [Key]
        public int Id { get; set; }
        [Required]
        public string Name { get; set; } = null!;
        [Required]
        public int CityId { get; set; }
        [Required]
        public string Address { get; set; } = null!;
        [Required]
        [Phone(ErrorMessage = "Invalid phone number format")]
        public string PhoneNumber { get; set; } = null!;
        [Required]
        public TimeOnly OpeningTime { get; set; }
        [Required]
        public TimeOnly ClosingTime { get; set; }

        // Closed for good. The row stays, so past sales and loans still know the branch.
        public bool IsRemoved { get; set; }

        // The admin's notice that the branch will close. It can be removed a week later.
        public static readonly TimeSpan ClosingNotice = TimeSpan.FromDays(7);
        public DateTime? ClosingAnnouncedAt { get; set; }
        // Worked out, not stored, so the two can't disagree.
        public DateTime? ClosesAt => ClosingAnnouncedAt + ClosingNotice;
        [ForeignKey(nameof(CityId))]
        public City City { get; set; } = null!;
        public ICollection<BookBranch> BookBranches { get; set; } = new List<BookBranch>();
        public ICollection<Employee> Employees { get; set; } = new List<Employee>();
        public ICollection<Reservation> Reservations { get; set; } = new List<Reservation>();
        public ICollection<RestockRequest> RestockRequests { get; set; } = new List<RestockRequest>();

    }
}