using System.ComponentModel.DataAnnotations;

namespace Knjigoteka.Model.Requests
{
    public class RatingUpdate
    {
        [Range(1, 5, ErrorMessage = "A rating is a whole number from 1 to 5.")]
        public int Score { get; set; }
    }
}
