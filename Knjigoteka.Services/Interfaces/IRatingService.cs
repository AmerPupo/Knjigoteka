using Knjigoteka.Model.Requests;
using Knjigoteka.Model.Responses;
using Knjigoteka.Model.SearchObjects;
using System;
using System.Collections.Generic;
using System.Linq;
using System.Text;
using System.Threading.Tasks;

namespace Knjigoteka.Services.Interfaces
{
    public interface IRatingService : ICRUDService<RatingResponse, RatingSearchObject, RatingInsert, RatingUpdate>
    {
        Task<List<RatingResponse>> GetByBookAsync(int bookId);
        Task<List<RatingResponse>> GetByCustomerAsync(int customerId);
    }

}
