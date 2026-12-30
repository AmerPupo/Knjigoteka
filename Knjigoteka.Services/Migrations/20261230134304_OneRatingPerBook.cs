using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Knjigoteka.Services.Migrations
{
    /// <inheritdoc />
    public partial class OneRatingPerBook : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            // The unique index can't be built over doubled ratings, so only the newest of each stays.
            migrationBuilder.Sql("""
                DELETE FROM "Ratings" older USING "Ratings" newer
                WHERE older."CustomerId" = newer."CustomerId" AND older."BookId" = newer."BookId"
                  AND older."Id" < newer."Id";
                """);

            migrationBuilder.DropIndex(
                name: "IX_Ratings_CustomerId",
                table: "Ratings");

            migrationBuilder.CreateIndex(
                name: "IX_Ratings_CustomerId_BookId",
                table: "Ratings",
                columns: new[] { "CustomerId", "BookId" },
                unique: true);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropIndex(
                name: "IX_Ratings_CustomerId_BookId",
                table: "Ratings");

            migrationBuilder.CreateIndex(
                name: "IX_Ratings_CustomerId",
                table: "Ratings",
                column: "CustomerId");
        }
    }
}
