using System;
using System.Collections.Generic;
using System.ComponentModel.DataAnnotations;
using System.Linq;
using System.Text;
using System.Threading.Tasks;

namespace Knjigoteka.Model.Requests
{
    public class BranchInsert : IValidatableObject
    {
        [Required]
        public string Name { get; set; } = null!;
        public int CityId { get; set; }
        [Required]
        public string Address { get; set; } = null!;
        [Required, Phone(ErrorMessage = "This isn't a phone number.")]
        public string PhoneNumber { get; set; } = null!;
        public TimeOnly OpeningTime { get; set; }
        public TimeOnly ClosingTime { get; set; }

        // Hours left out are both midnight, so this refuses them too.
        public IEnumerable<ValidationResult> Validate(ValidationContext validationContext)
        {
            if (ClosingTime <= OpeningTime)
                yield return new("The branch must close after it opens.", [nameof(ClosingTime)]);
        }
    }
}
