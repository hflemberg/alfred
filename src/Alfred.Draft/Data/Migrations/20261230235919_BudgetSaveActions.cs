using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Alfred.Draft.Data.Migrations
{
    /// <inheritdoc />
    public partial class BudgetSaveActions : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.CreateTable(
                name: "BudgetLock",
                columns: table => new
                {
                    Year = table.Column<int>(type: "int", nullable: false),
                    Month = table.Column<int>(type: "int", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_BudgetLock", x => new { x.Year, x.Month });
                    table.ForeignKey(
                        name: "FK_BudgetLock_BudgetYear_Year",
                        column: x => x.Year,
                        principalTable: "BudgetYear",
                        principalColumn: "Year",
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.CreateTable(
                name: "BudgetSuppressed",
                columns: table => new
                {
                    PostingId = table.Column<long>(type: "bigint", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_BudgetSuppressed", x => x.PostingId);
                    table.ForeignKey(
                        name: "FK_BudgetSuppressed_Posting_PostingId",
                        column: x => x.PostingId,
                        principalTable: "Posting",
                        principalColumn: "PostingId",
                        onDelete: ReferentialAction.Restrict);
                });
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropTable(
                name: "BudgetLock");

            migrationBuilder.DropTable(
                name: "BudgetSuppressed");
        }
    }
}
