using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Knjigoteka.Services.Migrations
{
    /// <inheritdoc />
    public partial class SalesAndStock : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<int>(
                name: "BranchId",
                table: "Sales",
                type: "integer",
                nullable: false,
                defaultValue: 0);

            // Until now a sale belonged to its employee's current branch.
            migrationBuilder.Sql("""
                UPDATE "Sales" SET "BranchId" = "Employees"."BranchId"
                FROM "Employees" WHERE "Employees"."Id" = "Sales"."EmployeeId";
                """);

            // Older code could take stock below zero, and the checks below would then stop the API from starting.
            migrationBuilder.Sql("""
                UPDATE "Books" SET "WarehouseStock" = 0 WHERE "WarehouseStock" < 0;
                UPDATE "BookBranches" SET "CopiesForSale" = 0 WHERE "CopiesForSale" < 0;
                UPDATE "BookBranches" SET "LibraryCopies" = 0 WHERE "LibraryCopies" < 0;
                """);

            migrationBuilder.CreateIndex(
                name: "IX_Sales_BranchId",
                table: "Sales",
                column: "BranchId");

            migrationBuilder.AddCheckConstraint(
                name: "CK_Book_WarehouseStock_NotNegative",
                table: "Books",
                sql: "\"WarehouseStock\" >= 0");

            migrationBuilder.AddCheckConstraint(
                name: "CK_BookBranch_CopiesForSale_NotNegative",
                table: "BookBranches",
                sql: "\"CopiesForSale\" >= 0");

            migrationBuilder.AddCheckConstraint(
                name: "CK_BookBranch_LibraryCopies_NotNegative",
                table: "BookBranches",
                sql: "\"LibraryCopies\" >= 0");

            migrationBuilder.AddForeignKey(
                name: "FK_Sales_Branches_BranchId",
                table: "Sales",
                column: "BranchId",
                principalTable: "Branches",
                principalColumn: "Id",
                onDelete: ReferentialAction.Restrict);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropForeignKey(
                name: "FK_Sales_Branches_BranchId",
                table: "Sales");

            migrationBuilder.DropIndex(
                name: "IX_Sales_BranchId",
                table: "Sales");

            migrationBuilder.DropCheckConstraint(
                name: "CK_Book_WarehouseStock_NotNegative",
                table: "Books");

            migrationBuilder.DropCheckConstraint(
                name: "CK_BookBranch_CopiesForSale_NotNegative",
                table: "BookBranches");

            migrationBuilder.DropCheckConstraint(
                name: "CK_BookBranch_LibraryCopies_NotNegative",
                table: "BookBranches");

            migrationBuilder.DropColumn(
                name: "BranchId",
                table: "Sales");
        }
    }
}
