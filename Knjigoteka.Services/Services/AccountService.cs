using Knjigoteka.Model.Entities;
using Knjigoteka.Model.Requests;
using Knjigoteka.Model.Responses;
using Knjigoteka.Model.SearchObjects;
using Knjigoteka.Services.Database;
using Knjigoteka.Services.Interfaces;
using Knjigoteka.Services.Services;
using Knjigoteka.Services.Utilities;
using Microsoft.AspNetCore.Identity;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Configuration;
using Microsoft.IdentityModel.Tokens;
using System.IdentityModel.Tokens.Jwt;
using System.Security.Claims;
using System.Text;
using static System.Net.WebRequestMethods;

public class AccountService : IAccountService
{
    private readonly DatabaseContext _context;
    private readonly IConfiguration _config;
    private IPenaltyPointService _penaltyPointService;
    private IAccountContext _accountContext;

    public AccountService(DatabaseContext context, IConfiguration config, IPenaltyPointService ps, IAccountContext accountContext)
    {
        _context = context;
        _config = config;
        _penaltyPointService = ps;
        _accountContext = accountContext;
    }
    public async Task<List<AccountResponse>> GetCustomersAsync(CustomerSearchObject? search)
    {
        var isAdmin = _accountContext.Role == "Admin";
        var email = search?.Email?.Trim();

        // Employees don't browse: they find one walk-in customer by the exact address.
        if (!isAdmin && string.IsNullOrEmpty(email))
            return new();

        var query = _context.Accounts
            .Where(a => !a.IsBlocked && !a.IsDeactivated)
            .Include(a => a.Role)
            .AsQueryable();

        // Staff borrow and buy too, so an exact address finds any account. The list is customers only.
        query = string.IsNullOrEmpty(email)
            ? query.Where(a => a.Role.Name == "Customer")
            : query.Where(a => a.Email == email);

        if (search != null && !string.IsNullOrWhiteSpace(search.FTS))
        {
            var fts = search.FTS.ToLower();
            query = query.Where(a =>
                a.FirstName.ToLower().Contains(fts) ||
                a.LastName.ToLower().Contains(fts) ||
                a.Email.ToLower().Contains(fts)
            );
        }

        var customers = await query.OrderBy(a => a.Id).ToListAsync();
        return customers.Select(a => new AccountResponse
        {
            Id = a.Id,
            FullName = $"{a.FirstName} {a.LastName}",
            Email = isAdmin ? a.Email : null,
            Role = isAdmin ? a.Role.Name : null,
        }).ToList();
    }


    public async Task RegisterAsync(RegisterRequest dto)
    {

        if (!ValidationUtils.IsValidEmail(dto.Email))
            throw new Exception("The email address is not valid.");
        if (await _context.Accounts.AnyAsync(a => a.Email == dto.Email))
            throw new Exception("Email already in use.");
        if (!ValidationUtils.IsValidPassword(dto.Password))
            throw new Exception("The password needs at least 8 characters, with an upper-case letter, a lower-case letter, a number and a special character.");
        var hasher = new PasswordHasher<Account>();
        var account = new Account
        {
            FirstName = dto.FirstName,
            LastName = dto.LastName,
            Email = dto.Email,
            RoleId = 3
        };
        account.PasswordHash = hasher.HashPassword(account, dto.Password);

        _context.Accounts.Add(account);
        await _context.SaveChangesAsync();
    }

    public async Task<LoginResponse> LoginAsync(LoginRequest dto)
    {
        var account = await _context.Accounts
            .Include(a => a.Role)
            .FirstOrDefaultAsync(a => a.Email == dto.Email.Trim()); // SQL Server ignored trailing spaces; Postgres does not

        if (account == null || account.IsDeactivated)
            throw new UnauthorizedAccessException("Invalid credentials.");

        var hasher = new PasswordHasher<Account>();
        var result = hasher.VerifyHashedPassword(account, account.PasswordHash, dto.Password);
        if (result == PasswordVerificationResult.Failed)
            throw new UnauthorizedAccessException("Invalid credentials.");

        var (token, expires) = await IssueTokenAsync(account);

        return new LoginResponse
        {
            Token = token,
            Expires = expires
        };
    }
    public async Task<bool> IsCustomerBlocked(int customerId)
    {
        var count = await _penaltyPointService.GetCountAsync(customerId);
        return count >= 3;
    }
    public async Task BlockIfExceededPenaltyThreshold(int customerId)
    {
        var count = await _context.PenaltyPoints.CountAsync(p => p.CustomerId == customerId);
        if (count >= 3)
        {
            var account = await _context.Accounts.FindAsync(customerId);
            if (account != null && !account.IsBlocked)
            {
                account.IsBlocked = true;
                await _context.SaveChangesAsync();
            }
        }
    }
    public async Task<ChangePasswordResponse> ChangePasswordAsync(ChangePasswordRequest dto)
    {
        var account = await _context.Accounts.Include(a => a.Role)
            .FirstOrDefaultAsync(a => a.Id == _accountContext.AccountId);

        if (account == null)
            throw new UnauthorizedAccessException("Account not found.");

        if (account.IsDemo)
            throw new ArgumentException("A demo account can't change its password.");

        var hasher = new PasswordHasher<Account>();
        var result = hasher.VerifyHashedPassword(account, account.PasswordHash, dto.OldPassword);
        if (result == PasswordVerificationResult.Failed)
            throw new UnauthorizedAccessException("The current password is wrong.");

        if (!ValidationUtils.IsValidPassword(dto.NewPassword))
            throw new Exception("The password needs at least 8 characters, with an upper-case letter, a lower-case letter, a number and a special character.");
        account.PasswordHash = hasher.HashPassword(account, dto.NewPassword);
        account.TokenVersion++;
        await _context.SaveChangesAsync();

        var (token, expires) = await IssueTokenAsync(account);

        return new ChangePasswordResponse
        {
            Token = token,
            Expires = expires
        };
    }
    public async Task<EditProfileResponse> EditProfileAsync(EditProfileRequest dto)
    {
        var account = await _context.Accounts.Include(a => a.Role)
            .FirstOrDefaultAsync(a => a.Id == _accountContext.AccountId);

        if (account == null)
            throw new UnauthorizedAccessException("Account not found.");

        if (account.IsDemo && account.Email != dto.Email)
            throw new ArgumentException("A demo account can't change its email.");
        if (!ValidationUtils.IsValidEmail(dto.Email))
            throw new Exception("The email address is not valid.");
        if (account.Email != dto.Email)
        {
            bool exists = await _context.Accounts.AnyAsync(a => a.Email == dto.Email && a.Id != account.Id);
            if (exists)
                throw new Exception("Email already in use.");
        }

        account.FirstName = dto.FirstName;
        account.LastName = dto.LastName;
        account.Email = dto.Email;

        await _context.SaveChangesAsync();

        var (token, expires) = await IssueTokenAsync(account);

        return new EditProfileResponse
        {
            Token = token,
            Expires = expires
        };
    }

    private async Task<(string Token, DateTime Expires)> IssueTokenAsync(Account account)
    {
        var jwt = _config.GetSection("Jwt");
        var key = new SymmetricSecurityKey(Encoding.UTF8.GetBytes(jwt["Key"]!));
        var expires = DateTime.UtcNow.AddMinutes(double.Parse(jwt["ExpireMinutes"]!));

        var token = new JwtSecurityToken(
            issuer: jwt["Issuer"],
            audience: jwt["Audience"],
            claims: await LoginClaims.ForAsync(_context, account),
            expires: expires,
            signingCredentials: new SigningCredentials(key, SecurityAlgorithms.HmacSha256));

        return (new JwtSecurityTokenHandler().WriteToken(token), expires);
    }

    public async Task<AccountResponse> GetCurrentAccountAsync()
    {
        return new AccountResponse
        {
            Id = _accountContext.AccountId,
            FullName = _accountContext.FullName,
            Email = _accountContext.Email,
            Role = _accountContext.Role,
            BranchId = _accountContext.BranchId,
        };

    }
}