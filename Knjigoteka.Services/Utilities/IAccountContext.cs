using System;
using System.Collections.Generic;
using System.Linq;
using System.Text;
using System.Threading.Tasks;

namespace Knjigoteka.Services.Utilities
{
    public interface IAccountContext
    {
        int AccountId { get; }
        string? Role { get; }
        string? Email { get; }
        string? FullName { get; }
        int? BranchId { get; }
        int? EmployeeId { get; }
    }
}
