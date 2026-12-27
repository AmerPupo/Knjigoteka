using System;
using System.Collections.Generic;
using System.Linq;
using System.Text;
using System.Threading.Tasks;

namespace Knjigoteka.Model.Responses
{
    public class RatingResponse
    {
        public int Id { get; set; }
        public int BookId { get; set; }
        public string BookTitle { get; set; } = null!;
        public int CustomerId { get; set; }
        public string CustomerFullName { get; set; } = null!;
        public int Score { get; set; }
        public DateTime CreatedAt { get; set; }
    }
}
