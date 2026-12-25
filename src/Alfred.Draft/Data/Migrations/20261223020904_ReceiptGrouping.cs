using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Alfred.Draft.Data.Migrations
{
    /// <inheritdoc />
    public partial class ReceiptGrouping : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropIndex(
                name: "IX_Receipt_PostingId",
                table: "Receipt");

            migrationBuilder.AddColumn<int>(
                name: "Pages",
                table: "ReceiptSubmission",
                type: "int",
                nullable: false,
                defaultValue: 1);

            migrationBuilder.AddColumn<int>(
                name: "PageCount",
                table: "ReceiptImage",
                type: "int",
                nullable: true);

            migrationBuilder.AddColumn<string>(
                name: "MatchState",
                table: "Receipt",
                type: "nvarchar(20)",
                maxLength: 20,
                nullable: true);

            migrationBuilder.CreateIndex(
                name: "IX_Receipt_PostingId",
                table: "Receipt",
                column: "PostingId",
                unique: true,
                filter: "[PostingId] IS NOT NULL");

            // Files refused for their size or format can now be converted, so they are read again.
            migrationBuilder.Sql("UPDATE ReceiptImage SET Status = N'Pending' WHERE Status = N'Unsupported';");
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropIndex(
                name: "IX_Receipt_PostingId",
                table: "Receipt");

            migrationBuilder.DropColumn(
                name: "Pages",
                table: "ReceiptSubmission");

            migrationBuilder.DropColumn(
                name: "PageCount",
                table: "ReceiptImage");

            migrationBuilder.DropColumn(
                name: "MatchState",
                table: "Receipt");

            migrationBuilder.CreateIndex(
                name: "IX_Receipt_PostingId",
                table: "Receipt",
                column: "PostingId");
        }
    }
}
