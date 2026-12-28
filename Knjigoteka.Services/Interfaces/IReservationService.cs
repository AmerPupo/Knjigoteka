using Knjigoteka.Model.Requests;
using Knjigoteka.Model.Responses;
using Knjigoteka.Model.SearchObjects;

namespace Knjigoteka.Services.Interfaces
{
    public interface IReservationService 
        : ICRUDService<ReservationResponse, ReservationSearchObject, ReservationRequest, ReservationRequest>
    {
        Task<int> ExpirePendingReservationsAsync();

        /// <summary>
        /// Refuses a second copy of a book, or a fourth library copy. Call inside the transaction that
        /// gives the copy: the customer stays locked until it ends.
        /// </summary>
        Task EnsureCanHoldAsync(int customerId, int bookId, string whoHas);

        /// <summary>Marks the reservation picked up. False if it is no longer waiting, or isn't this one.</summary>
        Task<bool> ClaimAsync(int id, int customerId, int bookId, int branchId);
    }
}
