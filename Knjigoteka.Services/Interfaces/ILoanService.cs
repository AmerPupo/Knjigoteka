using Knjigoteka.Model.Requests;
using Knjigoteka.Model.Responses;
using System;
using System.Collections.Generic;
using System.Linq;
using System.Text;
using System.Threading.Tasks;

namespace Knjigoteka.Services.Interfaces
{
    public interface ILoanService
    {
        Task<LoanResponse> CreateAsync(LoanCreate request);
        Task<bool> ReturnAsync(int loanId);
        Task<List<LoanResponse>> GetMineAsync();
        Task<List<LoanResponse>> GetByCustomerAsync(int customerId);
        Task<List<LoanResponse>> GetByBranchAsync(int? branchId);
        Task<List<LoanResponse>> GetAllAsync();
        Task<bool> DeleteAsync(int id);
    }


}
