using Knjigoteka.Model.Entities;
using Knjigoteka.Services.Database;
using Knjigoteka.Services.Utilities;
using Microsoft.AspNetCore.Identity;
using Microsoft.EntityFrameworkCore;

namespace Knjigoteka.WebAPI
{
    /// <summary>The admin comes from private settings; no admin password is in the code.</summary>
    public static class FirstAdmin
    {
        public static async Task EnsureAsync(DatabaseContext db, IConfiguration config)
        {
            await AddRolesAsync(db);
            if (await db.Accounts.AnyAsync(a => a.RoleId == Accounts.Admin && !a.IsDeactivated))
                return;

            var admin = FromSettings(config);
            if (await db.Accounts.AnyAsync(a => a.Email == admin.Email))
                throw new InvalidOperationException("Admin__Email already belongs to an account that isn't an admin.");

            db.Accounts.Add(admin);
            await db.SaveChangesAsync();
        }

        public static Account FromSettings(IConfiguration config)
        {
            var email = config["Admin:Email"]?.Trim() ?? "";
            var password = config["Admin:Password"] ?? "";

            var wrong = new List<string>();
            if (!ValidationUtils.IsValidEmail(email))
                wrong.Add("Admin__Email (an email address)");
            if (!ValidationUtils.IsValidPassword(password))
                wrong.Add("Admin__Password (at least 8 characters, with an upper-case letter, a lower-case letter, a number and a special character)");
            if (wrong.Count > 0)
                throw new InvalidOperationException(
                    "The admin account can't be created. Set these in .env: " + string.Join(" and ", wrong) + ".");

            return Accounts.Create(Accounts.Admin, email, "Admin", "Knjigoteka", password);
        }

        public static async Task AddRolesAsync(DatabaseContext db)
        {
            if (await db.Roles.AnyAsync())
                return;

            // The order matters: it gives the ids in Accounts.
            db.Roles.AddRange(new Role { Name = "Admin" }, new Role { Name = "Employee" }, new Role { Name = "Customer" });
            await db.SaveChangesAsync();
        }
    }

    internal static class Accounts
    {
        public const int Admin = 1, Employee = 2, Customer = 3;

        public static Account Create(int roleId, string email, string first, string last, string password, bool isDemo = false)
        {
            var account = new Account { Email = email, FirstName = first, LastName = last, RoleId = roleId, IsDemo = isDemo };
            account.PasswordHash = new PasswordHasher<Account>().HashPassword(account, password);
            return account;
        }
    }
}
