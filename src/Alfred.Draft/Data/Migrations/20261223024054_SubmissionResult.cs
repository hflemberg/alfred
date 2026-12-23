using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Alfred.Draft.Data.Migrations
{
    /// <inheritdoc />
    public partial class SubmissionResult : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<string>(
                name: "Result",
                table: "ReceiptSubmission",
                type: "nvarchar(20)",
                maxLength: 20,
                nullable: true);

            // Earlier sends are not known to be lost, so they must not count as a common cause.
            migrationBuilder.Sql("UPDATE ReceiptSubmission SET Result = N'Read';");
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropColumn(
                name: "Result",
                table: "ReceiptSubmission");
        }
    }
}
