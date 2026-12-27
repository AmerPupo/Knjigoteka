using System;
using System.Collections.Generic;
using System.Linq;
using System.Text;
using System.Threading.Tasks;

namespace Knjigoteka.Model.SearchObjects
{
    public class RatingSearchObject : BaseSearchObject
    {
        public int? BookId { get; set; }
        public int? CustomerId { get; set; }
        public int? MinScore { get; set; }
        public int? MaxScore { get; set; }
    }

}
