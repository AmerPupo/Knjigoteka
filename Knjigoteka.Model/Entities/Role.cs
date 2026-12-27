using System.ComponentModel.DataAnnotations;

namespace Knjigoteka.Model.Entities
{
    public class Role
    {
        [Key]
        public int Id { get; set; }
        [Required]
        public string Name { get; set; } = null!; // Admin, Employee, Customer

        public ICollection<Account> Accounts { get; set; } = new List<Account>();
    }
}
