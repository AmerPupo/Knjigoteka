using Knjigoteka.Model.Entities;
using Microsoft.EntityFrameworkCore;

namespace Knjigoteka.Services.Database
{
    public class DatabaseContext : DbContext
    {
        public DatabaseContext(DbContextOptions options) : base(options) { }

        public DbSet<Book> Books { get; set; } = null!;
        public DbSet<BookCover> BookCovers { get; set; } = null!;
        public DbSet<BookBranch> BookBranches { get; set; } = null!;
        public DbSet<Loan> Loans { get; set; } = null!;
        public DbSet<Branch> Branches { get; set; } = null!;
        public DbSet<CartItem> CartItems { get; set; } = null!;
        public DbSet<City> Cities { get; set; } = null!;
        public DbSet<Employee> Employees { get; set; } = null!;
        public DbSet<Genre> Genres { get; set; } = null!;
        public DbSet<Language> Languages { get; set; } = null!;
        public DbSet<AvailabilityAlert> AvailabilityAlerts { get; set; } = null!;
        public DbSet<Order> Orders { get; set; } = null!;
        public DbSet<OrderItem> OrderItems { get; set; } = null!;
        public DbSet<Payment> Payments { get; set; } = null!;
        public DbSet<PenaltyPoint> PenaltyPoints { get; set; } = null!;
        public DbSet<Reservation> Reservations { get; set; } = null!;
        public DbSet<RestockRequest> RestockRequests { get; set; } = null!;
        public DbSet<Rating> Ratings { get; set; } = null!;
        public DbSet<Role> Roles { get; set; } = null!;
        public DbSet<Sale> Sales { get; set; } = null!;
        public DbSet<SaleItem> SalesItems { get; set; } = null!;
        public DbSet<Account> Accounts { get; set; } = null!;


        protected override void OnModelCreating(ModelBuilder modelBuilder)
        {
            modelBuilder.Entity<RestockRequest>(entity =>
            {
                entity.HasKey(rr => rr.Id);

                entity.HasOne(rr => rr.Book)
                      .WithMany()
                      .HasForeignKey(rr => rr.BookId)
                      .OnDelete(DeleteBehavior.Cascade);

                entity.HasOne(rr => rr.Branch)
                      .WithMany(br => br.RestockRequests)
                      .HasForeignKey(rr => rr.BranchId)
                      .OnDelete(DeleteBehavior.Cascade);

                entity.HasOne(rr => rr.Employee)
                      .WithMany()
                      .HasForeignKey(rr => rr.EmployeeId)
                      .OnDelete(DeleteBehavior.Restrict);

                entity.Property(rr => rr.QuantityRequested).IsRequired();
                entity.Property(rr => rr.Status).IsRequired();
            });

            modelBuilder.Entity<BookBranch>(entity =>
            {
                entity.HasKey(bb => new { bb.BookId, bb.BranchId });

                entity.HasOne(bb => bb.Book)
                      .WithMany(b => b.BookBranches)
                      .HasForeignKey(bb => bb.BookId)
                      .OnDelete(DeleteBehavior.Cascade);

                entity.HasOne(bb => bb.Branch)
                      .WithMany(br => br.BookBranches)
                      .HasForeignKey(bb => bb.BranchId)
                      .OnDelete(DeleteBehavior.Cascade);

                entity.Property(bb => bb.LibraryCopies).HasDefaultValue(0);
                entity.Property(bb => bb.CopiesForSale).HasDefaultValue(0);
            });
            modelBuilder.Entity<Reservation>()
            .HasIndex(r => new {
                r.BookId,
                r.BranchId,
                r.CustomerId,
                r.Status
            });
            // One rating per customer per book, whatever the code does.
            modelBuilder.Entity<Rating>()
                .HasIndex(r => new { r.CustomerId, r.BookId })
                .IsUnique();
            // Deleting a branch must not delete its sales.
            modelBuilder.Entity<Sale>()
                .HasOne(s => s.Branch)
                .WithMany()
                .HasForeignKey(s => s.BranchId)
                .OnDelete(DeleteBehavior.Restrict);
            IgnoreCapitals(modelBuilder);
            RefuseNegativeStock(modelBuilder);
            KeepWhatIsInUse(modelBuilder);
            KeepCoversApart(modelBuilder);
            base.OnModelCreating(modelBuilder);
        }

        // By default, deleting a genre would delete its books with it, and their loans and sales.
        private static void KeepWhatIsInUse(ModelBuilder modelBuilder)
        {
            modelBuilder.Entity<Book>().HasOne(b => b.Genre).WithMany(g => g.Books)
                .HasForeignKey(b => b.GenreId).OnDelete(DeleteBehavior.Restrict);
            modelBuilder.Entity<Book>().HasOne(b => b.Language).WithMany(l => l.Books)
                .HasForeignKey(b => b.LanguageId).OnDelete(DeleteBehavior.Restrict);
            modelBuilder.Entity<Branch>().HasOne(b => b.City).WithMany()
                .HasForeignKey(b => b.CityId).OnDelete(DeleteBehavior.Restrict);
        }

        // A cover shares its book's row but is an entity of its own, so loading a book never loads the picture.
        private static void KeepCoversApart(ModelBuilder modelBuilder)
        {
            modelBuilder.Entity<Book>().Property(b => b.HasCover)
                .HasComputedColumnSql("\"BookImage\" IS NOT NULL", stored: true);

            modelBuilder.Entity<BookCover>(cover =>
            {
                cover.ToTable("Books");
                cover.HasKey(c => c.BookId);
                cover.Property(c => c.BookId).HasColumnName("Id");
                cover.Property(c => c.Image).HasColumnName("BookImage");
                cover.Property(c => c.ContentType).HasColumnName("BookImageContentType");
                cover.HasOne<Book>().WithOne(b => b.Cover).HasForeignKey<BookCover>(c => c.BookId);
            });
        }

        // Whatever the code does, the database itself never holds less than no copies.
        private static void RefuseNegativeStock(ModelBuilder modelBuilder)
        {
            (Type Entity, string Column)[] columns =
            [
                (typeof(Book), nameof(Book.WarehouseStock)),
                (typeof(BookBranch), nameof(BookBranch.CopiesForSale)),
                (typeof(BookBranch), nameof(BookBranch.LibraryCopies)),
            ];

            foreach (var (entity, column) in columns)
                modelBuilder.Entity(entity).ToTable(table => table.HasCheckConstraint(
                    $"CK_{entity.Name}_{column}_NotNegative", $"\"{column}\" >= 0"));
        }

        // Postgres compares text case-sensitively. These columns are searched or logged in with, so they use citext.
        private static void IgnoreCapitals(ModelBuilder modelBuilder)
        {
            modelBuilder.HasPostgresExtension("citext");

            (Type Entity, string Column)[] columns =
            [
                (typeof(Account), nameof(Account.Email)),
                (typeof(Account), nameof(Account.FirstName)),
                (typeof(Account), nameof(Account.LastName)),
                (typeof(Book), nameof(Book.Title)),
                (typeof(Book), nameof(Book.Author)),
                (typeof(Branch), nameof(Branch.Name)),
                (typeof(Branch), nameof(Branch.Address)),
                (typeof(City), nameof(City.Name)),
                (typeof(Genre), nameof(Genre.Name)),
                (typeof(Language), nameof(Language.Name)),
            ];

            foreach (var (entity, column) in columns)
            {
                var property = modelBuilder.Entity(entity).Property(column).HasColumnType("citext").Metadata;

                // citext has no length limit of its own, so a check keeps the one from [MaxLength].
                if (property.GetMaxLength() is int max)
                    modelBuilder.Entity(entity).ToTable(table => table.HasCheckConstraint(
                        $"CK_{entity.Name}_{column}_Length", $"char_length(\"{column}\") <= {max}"));
            }
        }
    }
}
