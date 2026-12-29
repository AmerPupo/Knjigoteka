using System;
using System.Collections.Generic;
using System.Linq;
using System.Text;
using System.Threading.Tasks;

namespace Knjigoteka.Model.Responses
{
    public class LoanResponse
    {
        public int Id { get; set; }
        public int BookId { get; set; }
        public string BookTitle { get; set; } = null!;
        public string? Author { get; set; }
        public string? PhotoEndpoint { get; set; }
        public int CustomerId { get; set; }
        public string CustomerFullName { get; set; } = null!;
        public int BranchId { get; set; }
        public string BranchName { get; set; } = null!;
        public int? ReservationId { get; set; }
        public DateTime BorrowedAt { get; set; }
        public DateTime DueDate { get; set; }
        public DateTime? ReturnedAt { get; set; }
        public bool ReturnedAfterDueDate { get; set; }
        public bool IsOverdue { get; set; }
        /// <summary>Set when the loan's branch is closing, for the app to warn the customer.</summary>
        public DateTime? BranchClosesAt { get; set; }
        /// <summary>The branch has been removed: the book needn't be returned.</summary>
        public bool CanKeep { get; set; }
    }

}
