using Knjigoteka.Model.Entities;
using System;
using System.Collections.Generic;
using System.Linq;
using System.Text;
using System.Threading.Tasks;

namespace Knjigoteka.Services.Interfaces
{
    public interface IPenaltyPointService
    {
        Task AddAsync(int customerId, string reason);
        Task<int> GetPointsAsync(int customerId);
        Task<List<PenaltyPoint>> GetByCustomerAsync(int customerId);
    }

}
