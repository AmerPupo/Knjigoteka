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
        /// Refuses a customer with an overdue loan, a second copy of a book, or a fourth library copy. Call inside the transaction that
        /// gives the copy: the customer stays locked until it ends.
        /// </summary>
        Task EnsureCanHoldAsync(int customerId, int bookId, string whoHas);

        /// <summary>Marks the reservation picked up. False if it is no longer waiting.</summary>
        Task<bool> ClaimAsync(int id);

        /// <summary>Puts a picked-up reservation back to waiting. False if its 48 hours are over.</summary>
        Task<bool> UnclaimAsync(int id);
    }
}
