using Knjigoteka.Model.Requests;
using Knjigoteka.Model.Responses;
using System;
using System.Collections.Generic;
using System.Linq;
using System.Text;
using System.Threading.Tasks;

namespace Knjigoteka.Services.Interfaces
{
    public interface IAvailabilityAlertService
    {
        Task<AvailabilityAlertResponse> CreateAsync(AvailabilityAlertCreate dto);
        Task<List<AvailabilityAlertResponse>> GetMyAlertsAsync();
        Task<List<AvailabilityAlertResponse>> GetAllAsync();
        Task<bool> DeleteAsync(int id);

        /// <summary>
        /// A library copy became free: emails everyone waiting for it and removes their alerts.
        /// Call after that change is saved. Never fails it.
        /// </summary>
        Task SendAsync(int bookId, int branchId);
    }

}
