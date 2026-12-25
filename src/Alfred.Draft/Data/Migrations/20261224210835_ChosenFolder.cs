using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Alfred.Draft.Data.Migrations
{
    // From here the setting holds only a folder the owner has chosen. What the import wrote there before was the
    // configured folder, which empty now stands for.
    public partial class ChosenFolder : Migration
    {
        protected override void Up(MigrationBuilder migrationBuilder) =>
            migrationBuilder.Sql("UPDATE ReceiptSetting SET FolderId = N''");

        // Migrations only go forward.
        protected override void Down(MigrationBuilder migrationBuilder) { }
    }
}
