using Knjigoteka.Model.Entities;
using Knjigoteka.Services.Database;
using Microsoft.EntityFrameworkCore;
using System.IdentityModel.Tokens.Jwt;
using System.Security.Claims;

namespace Knjigoteka.Services.Utilities
{
    /// <summary>What a login token says about an account, and whether that is still true.</summary>
    public static class LoginClaims
    {
        private const string Version = "version";

        /// <summary>The account must come with its role loaded.</summary>
        public static async Task<List<Claim>> ForAsync(DatabaseContext db, Account account)
        {
            var claims = new List<Claim>
            {
                new(ClaimTypes.NameIdentifier, account.Id.ToString()),
                new(JwtRegisteredClaimNames.Sub, account.Id.ToString()),
                new(ClaimTypes.Name, $"{account.FirstName} {account.LastName}"),
                new(ClaimTypes.Email, account.Email),
                new(ClaimTypes.Role, account.Role.Name),
                new(Version, account.TokenVersion.ToString()),
                new(JwtRegisteredClaimNames.Jti, Guid.NewGuid().ToString())
            };

            if (account.Role.Name == "Employee")
            {
                var employee = await db.Employees.AsNoTracking()
                    .FirstOrDefaultAsync(e => e.AccountId == account.Id && e.IsActive);
                if (employee != null)
                {
                    claims.Add(new Claim("branchId", employee.BranchId.ToString()));
                    claims.Add(new Claim("employeeId", employee.Id.ToString()));
                }
            }

            return claims;
        }

        /// <summary>
        /// Asked on every request, so removing or moving an employee, changing a password
        /// or deactivating an account takes effect at once.
        /// </summary>
        public static async Task<bool> StillTrueAsync(DatabaseContext db, ClaimsPrincipal login)
        {
            if (!int.TryParse(login.FindFirstValue(ClaimTypes.NameIdentifier), out var id))
                return false;

            var account = await db.Accounts.AsNoTracking().Include(a => a.Role).FirstOrDefaultAsync(a => a.Id == id);
            if (account == null || account.IsDeactivated)
                return false;

            var now = await ForAsync(db, account);
            return new[] { Version, ClaimTypes.Role, "branchId", "employeeId" }.All(type =>
                now.FirstOrDefault(c => c.Type == type)?.Value == login.FindFirstValue(type));
        }
    }
}
