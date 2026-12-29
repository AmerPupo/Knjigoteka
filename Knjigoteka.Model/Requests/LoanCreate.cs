using System;
using System.Collections.Generic;
using System.Linq;
using System.Text;
using System.Threading.Tasks;

namespace Knjigoteka.Model.Requests
{
    public class LoanCreate
    {
        // Picking up: the reservation says who takes which book, so nothing else is needed.
        public int? ReservationId { get; set; }

        // A walk-in. The customer is named by their exact email address, never by account number.
        public int BookId { get; set; }
        public string? CustomerEmail { get; set; }
    }

}
