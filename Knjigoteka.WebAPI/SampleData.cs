using Knjigoteka.Model.Entities;
using Knjigoteka.Services.Database;
using Knjigoteka.Services.Utilities;
using Microsoft.EntityFrameworkCore;

namespace Knjigoteka.WebAPI
{
    /// <summary>What `reset-data` fills the database with. Reachable only from the command line.</summary>
    public static class SampleData
    {
        // Published in the README, so visitors can look around. These accounts can't change them.
        private const string DemoCustomerPassword = "DemoCustomer1!";
        private const string DemoEmployeePassword = "DemoEmployee1!";

        /// <summary>Deletes everything, then creates the admin and the sample data, all or nothing.</summary>
        public static async Task ResetAsync(DatabaseContext db, IConfiguration config, IWebHostEnvironment env)
        {
            var admin = FirstAdmin.FromSettings(config); // before anything is deleted

            await using var transaction = await db.Database.BeginTransactionAsync();

            // Roles stay. Ids keep counting, so a login from before the reset never matches a new account.
            var tables = string.Join(", ", db.Model.GetEntityTypes()
                .Where(t => t.ClrType != typeof(Role))
                .Select(t => $"\"{t.GetTableName()}\"")
                .Distinct());
            // Built first: table names come from the model and can't be passed as SQL parameters.
            var truncate = "TRUNCATE " + tables;
            await db.Database.ExecuteSqlRawAsync(truncate);

            await FirstAdmin.AddRolesAsync(db);
            db.Accounts.Add(admin);
            await db.SaveChangesAsync();

            await AddAsync(db, env);
            await transaction.CommitAsync();
        }

        private static async Task AddAsync(DatabaseContext db, IWebHostEnvironment env)
        {
            var demoCustomer = FirstAdmin.NewAccount(RoleIds.Customer, "demo.customer@knjigoteka.local", "Demo", "Customer", DemoCustomerPassword, isDemo: true);
            var demoEmployee = FirstAdmin.NewAccount(RoleIds.Employee, "demo.employee@knjigoteka.local", "Demo", "Employee", DemoEmployeePassword, isDemo: true);
            // Nobody logs in as Ana, so nobody knows the password.
            var ana = FirstAdmin.NewAccount(RoleIds.Customer, "ana@knjigoteka.local", "Ana", "Reader", Guid.NewGuid().ToString());
            db.Accounts.AddRange(demoEmployee, demoCustomer, ana);
            await db.SaveChangesAsync();

            City[] cities = [new() { Name = "Tuzla" }, new() { Name = "Sarajevo" }, new() { Name = "Mostar" }];
            db.Cities.AddRange(cities);
            await db.SaveChangesAsync();

            var tuzla = new Branch { Name = "Tuzla", Address = "Zlatnih ljiljana 1", CityId = cities[0].Id, PhoneNumber = "035-123-456", OpeningTime = new(8, 0), ClosingTime = new(20, 0) };
            var sarajevo = new Branch { Name = "Sarajevo", Address = "Titova 22", CityId = cities[1].Id, PhoneNumber = "033-987-654", OpeningTime = new(8, 0), ClosingTime = new(20, 0) };
            db.Branches.AddRange(tuzla, sarajevo);
            await db.SaveChangesAsync();

            var employee = new Employee
            {
                AccountId = demoEmployee.Id,
                EmploymentDate = DateTime.UtcNow.AddYears(-1),
                BranchId = tuzla.Id,
                IsActive = true
            };
            db.Employees.Add(employee);

            Genre[] genres = [new() { Name = "Novel" }, new() { Name = "Science fiction" }, new() { Name = "Drama" }, new() { Name = "Psychology" }];
            db.Genres.AddRange(genres);
            Language[] languages = [new() { Name = "Bosnian" }, new() { Name = "English" }, new() { Name = "German" }];
            db.Languages.AddRange(languages);
            await db.SaveChangesAsync();

            var novel = genres[0];
            var bosnian = languages[0];
                    Book[] books =
            [
                        new Book {
                            Title = "Derviš i smrt",
                            Author = "Meša Selimović",
                            GenreId = novel.Id,
                            LanguageId = bosnian.Id,
                            ISBN = "9789958002341",
                            Year = 1966,
                            Price = 21,
                            WarehouseStock = 14,
                            ShortDescription = "A cult novel and philosophical drama.",
                            Cover = CoverOf(env, "dervis.jpg")
                        },
                        new Book {
                            Title = "Na Drini ćuprija",
                            Author = "Ivo Andrić",
                            GenreId = novel.Id,
                            LanguageId = bosnian.Id,
                            ISBN = "9789958001234",
                            Year = 1945,
                            Price = 19,
                            WarehouseStock = 10,
                            ShortDescription = "An epic about a bridge and a town.",
                            Cover = CoverOf(env, "cuprija.jpg")
                        },
                        new Book {
                            Title = "Prokleta avlija",
                            Author = "Ivo Andrić",
                            GenreId = novel.Id,
                            LanguageId = bosnian.Id,
                            ISBN = "9789958004321",
                            Year = 1954,
                            Price = 18,
                            WarehouseStock = 7,
                            ShortDescription = "A novel about prison and guilt.",
                            Cover = CoverOf(env, "avlija.jpg")
                        },
                        new Book {
                            Title = "The Great Gatsby",
                            Author = "F. Scott Fitzgerald",
                            GenreId = novel.Id,
                            LanguageId = bosnian.Id,
                            ISBN = "9780743273565",
                            Year = 1925,
                            Price = 25,
                            WarehouseStock = 12,
                            ShortDescription = "A cult novel about wealth and ruin in the Jazz Age.",
                            Cover = CoverOf(env, "gatsby.jpg")
                        },
                        new Book {
                            Title = "1984",
                            Author = "George Orwell",
                            GenreId = novel.Id,
                            LanguageId = bosnian.Id,
                            ISBN = "9780451524935",
                            Year = 1949,
                            Price = 20,
                            WarehouseStock = 16,
                            ShortDescription = "A dystopian novel about totalitarian control and the loss of freedom.",
                            Cover = CoverOf(env, "1984.jpg")
                        }
            ];
            db.Books.AddRange(books);
            await db.SaveChangesAsync();

            db.BookBranches.AddRange(
                new BookBranch { BranchId = tuzla.Id, BookId = books[0].Id, CopiesForSale = 5, LibraryCopies = 4, SupportsLoans = true },
                new BookBranch { BranchId = tuzla.Id, BookId = books[1].Id, CopiesForSale = 2, LibraryCopies = 3, SupportsLoans = true },
                new BookBranch { BranchId = sarajevo.Id, BookId = books[2].Id, CopiesForSale = 6, LibraryCopies = 1, SupportsLoans = true });

            var pickedUp = new Reservation
            {
                CustomerId = ana.Id,
                BookId = books[1].Id,
                BranchId = tuzla.Id,
                ReservedAt = DateTime.UtcNow.AddDays(-1),
                Status = ReservationStatus.Claimed,
                ClaimedAt = DateTime.UtcNow.AddHours(-22)
            };
            db.Reservations.AddRange(
                new Reservation
                {
                    CustomerId = demoCustomer.Id,
                    BookId = books[1].Id,
                    BranchId = tuzla.Id,
                    ReservedAt = DateTime.UtcNow.AddHours(-2),
                    Status = ReservationStatus.Pending
                },
                pickedUp);
            await db.SaveChangesAsync();

            db.Loans.AddRange(
                new Loan
                {
                    CustomerId = demoCustomer.Id,
                    BookId = books[0].Id,
                    BranchId = tuzla.Id,
                    BorrowedAt = DateTime.UtcNow.AddDays(-5),
                    DueDate = DateTime.UtcNow.AddDays(10)
                },
                new Loan // returned after the due date: the penalty point and the rating below come from it
                {
                    CustomerId = demoCustomer.Id,
                    BookId = books[1].Id,
                    BranchId = tuzla.Id,
                    BorrowedAt = DateTime.UtcNow.AddDays(-35),
                    DueDate = DateTime.UtcNow.AddDays(-5),
                    ReturnedAt = DateTime.UtcNow.AddDays(-2)
                },
                new Loan // returned before the due date
                {
                    CustomerId = ana.Id,
                    BookId = books[1].Id,
                    BranchId = tuzla.Id,
                    BorrowedAt = DateTime.UtcNow.AddDays(-7),
                    DueDate = DateTime.UtcNow.AddDays(-1),
                    ReturnedAt = DateTime.UtcNow.AddDays(-2),
                    ReservationId = pickedUp.Id
                },
                new Loan // overdue
                {
                    CustomerId = ana.Id,
                    BookId = books[2].Id,
                    BranchId = sarajevo.Id,
                    BorrowedAt = DateTime.UtcNow.AddDays(-10),
                    DueDate = DateTime.UtcNow.AddDays(-2),
                    ReturnedAt = null
                });

            OrderItem[] ordered =
            [
                new() { BookId = books[0].Id, Quantity = 1, UnitPrice = books[0].Price },
                new() { BookId = books[1].Id, Quantity = 1, UnitPrice = books[1].Price },
            ];
            var booksTotal = ordered.Sum(i => i.UnitPrice * i.Quantity);
            db.Orders.Add(new Order
            {
                CustomerId = demoCustomer.Id,
                OrderDate = DateTime.UtcNow.AddDays(-2),
                DeliveryAddress = "Sample Street 123, Tuzla",
                PaymentMethod = Order.CashOnDelivery,
                DeliveryFee = Order.DeliveryFeeFor(booksTotal),
                TotalAmount = booksTotal + Order.DeliveryFeeFor(booksTotal),
                OrderItems = ordered
            });
            db.PenaltyPoints.Add(new PenaltyPoint
            {
                CustomerId = demoCustomer.Id,
                Reason = "Returned after the due date",
                CreatedAt = DateTime.UtcNow.AddDays(-2)
            });
            db.Ratings.Add(new Rating
            {
                CustomerId = demoCustomer.Id,
                BookId = books[1].Id,
                Score = 5,
                CreatedAt = DateTime.UtcNow
            });

            RestockRequest Restock(Book book, Branch branch, int daysAgo, int quantity, RestockRequestStatus status) => new()
            {
                BookId = book.Id,
                BranchId = branch.Id,
                EmployeeId = employee.Id,
                RequestDate = DateTime.UtcNow.AddDays(-daysAgo),
                QuantityRequested = quantity,
                Status = status
            };
            db.RestockRequests.AddRange(
                Restock(books[0], tuzla, 8, 5, RestockRequestStatus.Pending),
                Restock(books[1], sarajevo, 5, 3, RestockRequestStatus.Approved),
                Restock(books[2], tuzla, 2, 4, RestockRequestStatus.Received),
                Restock(books[3], sarajevo, 12, 2, RestockRequestStatus.Rejected));
            await db.SaveChangesAsync();
        }

        private static BookCover? CoverOf(IWebHostEnvironment env, string fileName)
        {
            var path = Path.Combine(env.ContentRootPath, "wwwroot", "pics", fileName);
            return File.Exists(path) ? CoverImage.From(File.ReadAllBytes(path)) : null;
        }
    }
}
