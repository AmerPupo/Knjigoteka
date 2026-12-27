using Knjigoteka.Model.Responses;
using Knjigoteka.Model.Requests;
using System;
using System.Collections.Generic;
using System.Linq;
using System.Text;
using System.Threading.Tasks;
using Knjigoteka.Model.SearchObjects;

namespace Knjigoteka.Services.Interfaces
{
    public interface IAccountService
    {
        Task RegisterAsync(RegisterRequest dto);
        Task<LoginResponse> LoginAsync(LoginRequest dto);
        Task<bool> IsCustomerBlocked (int  customerId);
        Task BlockIfExceededPenaltyThreshold(int customerId);
        Task<AccountResponse> GetCurrentAccountAsync ();
        Task<List<AccountResponse>> GetCustomersAsync(CustomerSearchObject? search);
        Task<ChangePasswordResponse> ChangePasswordAsync(ChangePasswordRequest dto);
        Task<EditProfileResponse> EditProfileAsync(EditProfileRequest dto);

    }

}
