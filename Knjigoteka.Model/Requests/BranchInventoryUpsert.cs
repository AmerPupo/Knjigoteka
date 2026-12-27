using System;
using System.Collections.Generic;
using System.Linq;
using System.Text;
using System.Threading.Tasks;

namespace Knjigoteka.Model.Requests
{
    public class BranchInventoryUpsert
    {
        public int BookId { get; set; }
        public bool SupportsLoans { get; set; }
        public int LibraryCopies { get; set; }
        public int CopiesForSale { get; set; }
    }
}
