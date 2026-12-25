using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Alfred.Draft.Data.Migrations
{
    /// <inheritdoc />
    public partial class MatchingAndEdits : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<string>(
                name: "Comment",
                table: "ReceiptLine",
                type: "nvarchar(1000)",
                maxLength: 1000,
                nullable: true);

            migrationBuilder.AddColumn<string>(
                name: "Comment",
                table: "Receipt",
                type: "nvarchar(2000)",
                maxLength: 2000,
                nullable: true);

            migrationBuilder.AddColumn<long>(
                name: "BlockedReceiptId",
                table: "Posting",
                type: "bigint",
                nullable: true);

            migrationBuilder.AddColumn<string>(
                name: "Number",
                table: "Account",
                type: "nvarchar(40)",
                maxLength: 40,
                nullable: true);

            // Accounts imported before get their number at the next synchronization, which is brought forward once.
            migrationBuilder.Sql("UPDATE SourceConnection SET NextDueUtc = SYSUTCDATETIME() WHERE Provider = N'enablebanking' AND ProtectedSession IS NOT NULL AND Status <> N'RenewalRequired'");
        }

        // Migrations only go forward.
        protected override void Down(MigrationBuilder migrationBuilder) { }
    }
}
