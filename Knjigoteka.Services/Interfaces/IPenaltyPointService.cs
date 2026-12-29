using Knjigoteka.Model.Responses;

namespace Knjigoteka.Services.Interfaces
{
    public interface IPenaltyPointService
    {
        Task AddAsync(int customerId, string reason, DateTime givenAt);
        Task<PenaltyPointsResponse> GetActiveAsync(int customerId);
        Task<bool> RemoveAsync(int id);
    }

}
