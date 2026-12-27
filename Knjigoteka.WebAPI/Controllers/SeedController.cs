using Knjigoteka.Model.Entities;
using Knjigoteka.Services.Database;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Identity;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Threading.Tasks;

namespace Knjigoteka.WebAPI.Controllers
{
    [ApiController]
    [Authorize(Roles = "Admin")]
    [Route("[controller]")]
    public class SeedController : ControllerBase
    {
        private readonly DatabaseContext _db;

        private const int RES_STATUS_REJECTED = 0;
        private const int RES_STATUS_CONFIRMED = 1;
        private const int RES_STATUS_PENDING = 2;
        private readonly string _webRoot;
        private readonly string _contentRoot;
       public SeedController(DatabaseContext db, IWebHostEnvironment env)
        {
            _db = db;
            _webRoot = string.IsNullOrWhiteSpace(env.WebRootPath)
                ? Path.Combine(env.ContentRootPath, "wwwroot")
                : env.WebRootPath;
            _contentRoot = env.ContentRootPath;
        }

        [HttpPost("init")]
        public async Task<IActionResult> Init()
        {
            if (!await _db.Roles.AnyAsync())
            {
                await _db.Roles.AddRangeAsync(new[]
                {
                    new Role { Name = "Admin" },
                    new Role { Name = "Employee" },
                    new Role { Name = "Customer" }
                });
                await _db.SaveChangesAsync();
            }

            if (!await _db.Cities.AnyAsync())
            {
                await _db.Cities.AddRangeAsync(new[]
                {
                    new City { Name = "Tuzla" },
                    new City { Name = "Sarajevo" },
                    new City { Name = "Mostar" }
                });
                await _db.SaveChangesAsync();
            }

            if (!await _db.Branches.AnyAsync())
            {
                var cityTuzla = await _db.Cities.FirstAsync();
                var citySa = await _db.Cities.OrderBy(x => x.Id).Skip(1).FirstAsync();
                await _db.Branches.AddRangeAsync(new[]
                {
                    new Branch { Name = "Tuzla", Address = "Zlatnih ljiljana 1", CityId = cityTuzla.Id, PhoneNumber = "035-123-456" },
                    new Branch { Name = "Sarajevo", Address = "Titova 22", CityId = citySa.Id, PhoneNumber = "033-987-654" }
                });
                await _db.SaveChangesAsync();
            }

            var hasher = new PasswordHasher<Account>();
            if (!await _db.Accounts.AnyAsync())
            {
                await _db.Accounts.AddRangeAsync(new[]
                {
                    MakeAccount(1, "admin@knjigoteka.local", "Admin", "Knjigoteka", "Admin123!", hasher),
                    MakeAccount(2, "employee@knjigoteka.local", "Emir", "Employee", "Employee123!", hasher),
                    MakeAccount(3, "pupo@knjigoteka.local", "Pupo", "Customer", "Pupo123!", hasher),
                    MakeAccount(3, "ana@knjigoteka.local", "Ana", "Reader", "Ana123!", hasher)
                });
                await _db.SaveChangesAsync();
            }

            var firstBranch = await _db.Branches.FirstAsync();
            var employeeAccount = await _db.Accounts.FirstOrDefaultAsync(a => a.Email == "employee@knjigoteka.local");
            if (employeeAccount != null && !await _db.Employees.AnyAsync(e => e.AccountId == employeeAccount.Id))
            {
                await _db.Employees.AddAsync(new Employee
                {
                    AccountId = employeeAccount.Id,
                    EmploymentDate = DateTime.UtcNow.AddYears(-1),
                    BranchId = firstBranch.Id,
                    IsActive = true
                });
                await _db.SaveChangesAsync();
            }

            if (!await _db.Genres.AnyAsync())
            {
                await _db.Genres.AddRangeAsync(new[]
                {
                    new Genre { Name = "Novel" },
                    new Genre { Name = "Science fiction" },
                    new Genre { Name = "Drama" },
                    new Genre { Name = "Psychology" }
                });
                await _db.SaveChangesAsync();
            }
            if (!await _db.Languages.AnyAsync())
            {
                await _db.Languages.AddRangeAsync(new[]
                {
                    new Language { Name = "Bosnian" },
                    new Language { Name = "English" },
                    new Language { Name = "German" }
                });
                await _db.SaveChangesAsync();
            }

            var genreNovel = await _db.Genres.FirstAsync();
            var langBos = await _db.Languages.FirstAsync();
            if (!await _db.Books.AnyAsync())
            {
                await _db.Books.AddRangeAsync(new[]
                {
                    new Book {
                        Title = "Derviš i smrt",
                        Author = "Meša Selimović",
                        GenreId = genreNovel.Id,
                        LanguageId = langBos.Id,
                        ISBN = "9789958002341",
                        Year = 1966,
                        Price = 21,
                        WarehouseStock = 14,
                        ShortDescription = "A cult novel and philosophical drama.",
                        BookImage = LoadImageOrNull("dervis.jpg")
                    },
                    new Book {
                        Title = "Na Drini ćuprija",
                        Author = "Ivo Andrić",
                        GenreId = genreNovel.Id,
                        LanguageId = langBos.Id,
                        ISBN = "9789958001234",
                        Year = 1945,
                        Price = 19,
                        WarehouseStock = 10,
                        ShortDescription = "An epic about a bridge and a town.",
                        BookImage = LoadImageOrNull("cuprija.jpg")
                    },
                    new Book {
                        Title = "Prokleta avlija",
                        Author = "Ivo Andrić",
                        GenreId = genreNovel.Id,
                        LanguageId = langBos.Id,
                        ISBN = "9789958004321",
                        Year = 1954,
                        Price = 18,
                        WarehouseStock = 7,
                        ShortDescription = "A novel about prison and guilt.",
                        BookImage = LoadImageOrNull("avlija.jpg")
                    },
                    new Book {
                        Title = "The Great Gatsby",
                        Author = "F. Scott Fitzgerald",
                        GenreId = genreNovel.Id,
                        LanguageId = langBos.Id,
                        ISBN = "9780743273565",
                        Year = 1925,
                        Price = 25,
                        WarehouseStock = 12,
                        ShortDescription = "A cult novel about wealth and ruin in the Jazz Age.",
                        BookImage = LoadImageOrNull("gatsby.jpg")
                    },
                    new Book {
                        Title = "1984",
                        Author = "George Orwell",
                        GenreId = genreNovel.Id,
                        LanguageId = langBos.Id,
                        ISBN = "9780451524935",
                        Year = 1949,
                        Price = 20,
                        WarehouseStock = 16,
                        ShortDescription = "A dystopian novel about totalitarian control and the loss of freedom.",
                        BookImage = LoadImageOrNull("1984.jpg")
                    }
                });
                await _db.SaveChangesAsync();
            }

            var branch1 = await _db.Branches.FirstAsync();
            var branch2 = await _db.Branches.OrderBy(x => x.Id).Skip(1).FirstAsync();
            var books = await _db.Books.ToListAsync();
            if (!await _db.BookBranches.AnyAsync())
            {
                await _db.BookBranches.AddRangeAsync(new[]
                {
                    new BookBranch { BranchId = branch1.Id, BookId = books[0].Id, CopiesForSale = 5, LibraryCopies = 4, SupportsLoans = true },
                    new BookBranch { BranchId = branch1.Id, BookId = books[1].Id, CopiesForSale = 2, LibraryCopies = 3, SupportsLoans = true },
                    new BookBranch { BranchId = branch2.Id, BookId = books[2].Id, CopiesForSale = 6, LibraryCopies = 1, SupportsLoans = true }
                });
                await _db.SaveChangesAsync();
            }

            var customerPupo = await _db.Accounts.FirstAsync(a => a.FirstName.ToLower() == "pupo");
            var branchInv = await _db.BookBranches.FirstAsync();
            // --- Sample reservations ---
            if (!await _db.Reservations.AnyAsync())
            {
                var accounts = await _db.Accounts.OrderBy(x => x.Id).ToListAsync();
                var bookList = await _db.Books.ToListAsync();
                var reservations = new List<Reservation>
    {
        new Reservation
        {
            CustomerId = accounts[2].Id, // Pupo
            BookId = bookList[0].Id, // Derviš i smrt
            BranchId = branch1.Id,
            ReservedAt = DateTime.UtcNow.AddDays(-2),
            Status = ReservationStatus.Pending
        },
        new Reservation
        {
            CustomerId = accounts[3].Id, // Ana
            BookId = bookList[1].Id, // Na Drini ćuprija
            BranchId = branch1.Id,
            ReservedAt = DateTime.UtcNow.AddDays(-1),
            Status = ReservationStatus.Claimed,
            ClaimedAt = DateTime.UtcNow.AddHours(-22)
        },
    };
                await _db.Reservations.AddRangeAsync(reservations);
                await _db.SaveChangesAsync();
            }

            // --- Sample loans ---
            if (!await _db.Loans.AnyAsync())
            {
                var accounts = await _db.Accounts.OrderBy(x => x.Id).ToListAsync();
                var bookList = await _db.Books.ToListAsync();
                var reservationAna = await _db.Reservations.FirstOrDefaultAsync(r => r.Status == ReservationStatus.Claimed);

                var loans = new List<Loan>
    {
        new Loan
        {
            CustomerId = accounts[2].Id, // Pupo
            BookId = bookList[0].Id, // Derviš i smrt
            BranchId = branch1.Id,
            BorrowedAt = DateTime.UtcNow.AddDays(-5),
            DueDate = DateTime.UtcNow.AddDays(10)
        },
        new Loan
        {
            CustomerId = accounts[3].Id, // Ana
            BookId = bookList[1].Id, // Na Drini ćuprija
            BranchId = branch1.Id,
            BorrowedAt = DateTime.UtcNow.AddDays(-7),
            DueDate = DateTime.UtcNow.AddDays(-1),
            ReturnedAt = DateTime.UtcNow.AddDays(-2), // returned before the due date
            ReservationId = reservationAna?.Id // linked to the reservation
        },
        new Loan
        {
            CustomerId = accounts[2].Id, // Pupo
            BookId = bookList[2].Id, // Prokleta avlija
            BranchId = branch2.Id,
            BorrowedAt = DateTime.UtcNow.AddDays(-10),
            DueDate = DateTime.UtcNow.AddDays(-2),
            ReturnedAt = null // not returned, overdue
        }
    };
                await _db.Loans.AddRangeAsync(loans);
                await _db.SaveChangesAsync();
            }


            if (!await _db.Orders.AnyAsync())
            {
                await _db.Orders.AddAsync(new Order
                {
                    CustomerId = customerPupo.Id,
                    OrderDate = DateTime.UtcNow.AddDays(-2),
                    DeliveryAddress = "Sample Street 123, Tuzla",
                    PaymentMethod = "CashOnDelivery",
                    TotalAmount = 41.40m
                });
                await _db.SaveChangesAsync();
            }

            if (!await _db.PenaltyPoints.AnyAsync())
            {
                await _db.PenaltyPoints.AddAsync(new PenaltyPoint
                {
                    CustomerId = customerPupo.Id,
                    Reason = "Returned after the due date",
                    CreatedAt = DateTime.UtcNow.AddDays(-2)
                });
                await _db.SaveChangesAsync();
            }

            if (!await _db.Ratings.AnyAsync())
            {
                await _db.Ratings.AddAsync(new Rating
                {
                    CustomerId = customerPupo.Id,
                    BookId = books[0].Id,
                    Score = 5,
                    CreatedAt = DateTime.UtcNow
                });
                await _db.SaveChangesAsync();
            }
            // --- Sample restock requests ---
            if (!await _db.RestockRequests.AnyAsync())
            {
                var bookList = await _db.Books.ToListAsync();
                var employee = await _db.Employees.FirstAsync();

                var restocks = new List<RestockRequest>
    {
        new RestockRequest
        {
            BookId = bookList[0].Id, // Derviš i smrt
            BranchId = branch1.Id,
            EmployeeId = employee.Id,
            RequestDate = DateTime.UtcNow.AddDays(-8),
            QuantityRequested = 5,
            Status = RestockRequestStatus.Pending
        },
        new RestockRequest
        {
            BookId = bookList[1].Id, // Na Drini ćuprija
            BranchId = branch2.Id,
            EmployeeId = employee.Id,
            RequestDate = DateTime.UtcNow.AddDays(-5),
            QuantityRequested = 3,
            Status = RestockRequestStatus.Approved
        },
        new RestockRequest
        {
            BookId = bookList[2].Id, // Prokleta avlija
            BranchId = branch1.Id,
            EmployeeId = employee.Id,
            RequestDate = DateTime.UtcNow.AddDays(-2),
            QuantityRequested = 4,
            Status = RestockRequestStatus.Received
        },
        new RestockRequest
        {
            BookId = bookList[3].Id, // The Great Gatsby
            BranchId = branch2.Id,
            EmployeeId = employee.Id,
            RequestDate = DateTime.UtcNow.AddDays(-12),
            QuantityRequested = 2,
            Status = RestockRequestStatus.Rejected
        }
    };

                await _db.RestockRequests.AddRangeAsync(restocks);
                await _db.SaveChangesAsync();
            }

            return Ok("Knjigoteka SEED complete!");
        }

        private static Account MakeAccount(int roleId, string email, string first, string last, string pass, PasswordHasher<Account> hasher)
        {
            var account = new Account
            {
                Email = email,
                FirstName = first,
                LastName = last,
                RoleId = roleId
            };
            account.PasswordHash = hasher.HashPassword(account, pass);
            return account;
        }

        private byte[]? LoadImageOrNull(string fileName)
        {
            var path = Path.Combine(_webRoot, "pics", fileName);
            if (System.IO.File.Exists(path))
                return System.IO.File.ReadAllBytes(path);
            var path2 = Path.Combine(_contentRoot, "wwwroot", "pics", fileName);
            if (System.IO.File.Exists(path2))
                return System.IO.File.ReadAllBytes(path2);
            return null;
        }
    }
}
