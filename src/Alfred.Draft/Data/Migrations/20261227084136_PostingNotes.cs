using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Alfred.Draft.Data.Migrations
{
    /// <inheritdoc />
    public partial class PostingNotes : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AlterColumn<string>(
                name: "Comment",
                table: "Receipt",
                type: "nvarchar(max)",
                maxLength: -1,
                nullable: true,
                oldClrType: typeof(string),
                oldType: "nvarchar(2000)",
                oldMaxLength: 2000,
                oldNullable: true);

            migrationBuilder.AddColumn<string>(
                name: "Comment",
                table: "Posting",
                type: "nvarchar(500)",
                maxLength: 500,
                nullable: true);

            migrationBuilder.AddColumn<long>(
                name: "LinkedPostingId",
                table: "Posting",
                type: "bigint",
                nullable: true);

            migrationBuilder.CreateIndex(
                name: "IX_Posting_LinkedPostingId",
                table: "Posting",
                column: "LinkedPostingId",
                unique: true,
                filter: "[LinkedPostingId] IS NOT NULL");

            migrationBuilder.AddForeignKey(
                name: "FK_Posting_Posting_LinkedPostingId",
                table: "Posting",
                column: "LinkedPostingId",
                principalTable: "Posting",
                principalColumn: "PostingId",
                onDelete: ReferentialAction.Restrict);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropForeignKey(
                name: "FK_Posting_Posting_LinkedPostingId",
                table: "Posting");

            migrationBuilder.DropIndex(
                name: "IX_Posting_LinkedPostingId",
                table: "Posting");

            migrationBuilder.DropColumn(
                name: "Comment",
                table: "Posting");

            migrationBuilder.DropColumn(
                name: "LinkedPostingId",
                table: "Posting");

            migrationBuilder.AlterColumn<string>(
                name: "Comment",
                table: "Receipt",
                type: "nvarchar(2000)",
                maxLength: 2000,
                nullable: true,
                oldClrType: typeof(string),
                oldType: "nvarchar(max)",
                oldMaxLength: -1,
                oldNullable: true);
        }
    }
}
