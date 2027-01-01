using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Alfred.Draft.Data.Migrations
{
    /// <inheritdoc />
    public partial class ReceiptCaptureAndSettings : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<DateTime>(
                name: "ConsentedUtc",
                table: "SourceConnection",
                type: "datetime2",
                nullable: true);

            migrationBuilder.AddColumn<DateTime>(
                name: "UploadedUtc",
                table: "ReceiptImage",
                type: "datetime2",
                nullable: true);

            migrationBuilder.CreateTable(
                name: "SettingsMenu",
                columns: table => new
                {
                    Id = table.Column<int>(type: "int", nullable: false),
                    Order = table.Column<string>(type: "nvarchar(1000)", maxLength: 1000, nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_SettingsMenu", x => x.Id);
                });
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropTable(
                name: "SettingsMenu");

            migrationBuilder.DropColumn(
                name: "ConsentedUtc",
                table: "SourceConnection");

            migrationBuilder.DropColumn(
                name: "UploadedUtc",
                table: "ReceiptImage");
        }
    }
}
