using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Alfred.Draft.Data.Migrations
{
    /// <inheritdoc />
    public partial class Budget : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.CreateTable(
                name: "BudgetSetting",
                columns: table => new
                {
                    Id = table.Column<int>(type: "int", nullable: false),
                    AccountId = table.Column<long>(type: "bigint", nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_BudgetSetting", x => x.Id);
                    table.ForeignKey(
                        name: "FK_BudgetSetting_Account_AccountId",
                        column: x => x.AccountId,
                        principalTable: "Account",
                        principalColumn: "AccountId",
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.CreateTable(
                name: "BudgetYear",
                columns: table => new
                {
                    Year = table.Column<int>(type: "int", nullable: false),
                    Opening = table.Column<decimal>(type: "decimal(19,4)", precision: 19, scale: 4, nullable: true),
                    Revision = table.Column<int>(type: "int", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_BudgetYear", x => x.Year);
                });

            migrationBuilder.CreateTable(
                name: "BudgetLink",
                columns: table => new
                {
                    PostingId = table.Column<long>(type: "bigint", nullable: false),
                    Year = table.Column<int>(type: "int", nullable: false),
                    Month = table.Column<int>(type: "int", nullable: false),
                    BudgetCostId = table.Column<Guid>(type: "uniqueidentifier", nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_BudgetLink", x => x.PostingId);
                    table.ForeignKey(
                        name: "FK_BudgetLink_BudgetYear_Year",
                        column: x => x.Year,
                        principalTable: "BudgetYear",
                        principalColumn: "Year",
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "FK_BudgetLink_Posting_PostingId",
                        column: x => x.PostingId,
                        principalTable: "Posting",
                        principalColumn: "PostingId",
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.CreateTable(
                name: "BudgetMonth",
                columns: table => new
                {
                    Year = table.Column<int>(type: "int", nullable: false),
                    Month = table.Column<int>(type: "int", nullable: false),
                    Transfer = table.Column<decimal>(type: "decimal(19,4)", precision: 19, scale: 4, nullable: true),
                    Known = table.Column<decimal>(type: "decimal(19,4)", precision: 19, scale: 4, nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_BudgetMonth", x => new { x.Year, x.Month });
                    table.ForeignKey(
                        name: "FK_BudgetMonth_BudgetYear_Year",
                        column: x => x.Year,
                        principalTable: "BudgetYear",
                        principalColumn: "Year",
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.CreateTable(
                name: "BudgetSection",
                columns: table => new
                {
                    BudgetSectionId = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    Year = table.Column<int>(type: "int", nullable: false),
                    Name = table.Column<string>(type: "nvarchar(40)", maxLength: 40, nullable: false),
                    Position = table.Column<int>(type: "int", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_BudgetSection", x => x.BudgetSectionId);
                    table.ForeignKey(
                        name: "FK_BudgetSection_BudgetYear_Year",
                        column: x => x.Year,
                        principalTable: "BudgetYear",
                        principalColumn: "Year",
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.CreateTable(
                name: "BudgetCost",
                columns: table => new
                {
                    BudgetCostId = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    BudgetSectionId = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    ParentCostId = table.Column<Guid>(type: "uniqueidentifier", nullable: true),
                    Name = table.Column<string>(type: "nvarchar(60)", maxLength: 60, nullable: false),
                    Position = table.Column<int>(type: "int", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_BudgetCost", x => x.BudgetCostId);
                    table.ForeignKey(
                        name: "FK_BudgetCost_BudgetCost_ParentCostId",
                        column: x => x.ParentCostId,
                        principalTable: "BudgetCost",
                        principalColumn: "BudgetCostId",
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "FK_BudgetCost_BudgetSection_BudgetSectionId",
                        column: x => x.BudgetSectionId,
                        principalTable: "BudgetSection",
                        principalColumn: "BudgetSectionId",
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.CreateTable(
                name: "BudgetAmount",
                columns: table => new
                {
                    BudgetCostId = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    Month = table.Column<int>(type: "int", nullable: false),
                    Amount = table.Column<decimal>(type: "decimal(19,4)", precision: 19, scale: 4, nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_BudgetAmount", x => new { x.BudgetCostId, x.Month });
                    table.ForeignKey(
                        name: "FK_BudgetAmount_BudgetCost_BudgetCostId",
                        column: x => x.BudgetCostId,
                        principalTable: "BudgetCost",
                        principalColumn: "BudgetCostId",
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.CreateIndex(
                name: "IX_BudgetCost_BudgetSectionId",
                table: "BudgetCost",
                column: "BudgetSectionId");

            migrationBuilder.CreateIndex(
                name: "IX_BudgetCost_ParentCostId",
                table: "BudgetCost",
                column: "ParentCostId");

            migrationBuilder.CreateIndex(
                name: "IX_BudgetLink_Year_Month",
                table: "BudgetLink",
                columns: new[] { "Year", "Month" });

            migrationBuilder.CreateIndex(
                name: "IX_BudgetSection_Year",
                table: "BudgetSection",
                column: "Year");

            migrationBuilder.CreateIndex(
                name: "IX_BudgetSetting_AccountId",
                table: "BudgetSetting",
                column: "AccountId");
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropTable(
                name: "BudgetAmount");

            migrationBuilder.DropTable(
                name: "BudgetLink");

            migrationBuilder.DropTable(
                name: "BudgetMonth");

            migrationBuilder.DropTable(
                name: "BudgetSetting");

            migrationBuilder.DropTable(
                name: "BudgetCost");

            migrationBuilder.DropTable(
                name: "BudgetSection");

            migrationBuilder.DropTable(
                name: "BudgetYear");
        }
    }
}
