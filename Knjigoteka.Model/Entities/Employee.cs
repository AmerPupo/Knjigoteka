using System.ComponentModel.DataAnnotations;
using System.ComponentModel.DataAnnotations.Schema;

namespace Knjigoteka.Model.Entities
{
    public class Employee
    {
        [Key]
        public int Id { get; set; }
        [Required]
        public int AccountId { get; set; }
        [Required]
        public int BranchId { get; set; }
        [Required]
        public DateTime EmploymentDate { get; set; } = DateTime.UtcNow;
        [Required]
        public bool IsActive { get; set; }
        [ForeignKey(nameof(AccountId))]
        public Account Account { get; set; } = null!;
        [ForeignKey(nameof(BranchId))]
        public Branch Branch { get; set; } = null!;
    }
}
