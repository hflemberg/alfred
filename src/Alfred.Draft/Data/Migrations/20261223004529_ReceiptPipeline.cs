using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Alfred.Draft.Data.Migrations
{
    /// <inheritdoc />
    public partial class ReceiptPipeline : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.CreateSequence(
                name: "ReceiptSequence");

            // Receipts stored before the sequence existed keep their IDs, so continue above the highest one.
            migrationBuilder.Sql("""
                DECLARE @start bigint = (SELECT MAX(ReceiptId) + 1 FROM Receipt);
                IF @start > 1
                BEGIN
                    DECLARE @sql nvarchar(100) = CONCAT(N'ALTER SEQUENCE ReceiptSequence RESTART WITH ', @start);
                    EXEC (@sql);
                END
                """);

            migrationBuilder.AlterColumn<long>(
                name: "ReceiptId",
                table: "Receipt",
                type: "bigint",
                nullable: false,
                defaultValueSql: "NEXT VALUE FOR [ReceiptSequence]",
                oldClrType: typeof(long),
                oldType: "bigint");

            migrationBuilder.CreateTable(
                name: "ReceiptSubmission",
                columns: table => new
                {
                    ReceiptSubmissionId = table.Column<long>(type: "bigint", nullable: false)
                        .Annotation("SqlServer:Identity", "1, 1"),
                    ReceiptImageId = table.Column<long>(type: "bigint", nullable: false),
                    SubmittedUtc = table.Column<DateTime>(type: "datetime2", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_ReceiptSubmission", x => x.ReceiptSubmissionId);
                    table.ForeignKey(
                        name: "FK_ReceiptSubmission_ReceiptImage_ReceiptImageId",
                        column: x => x.ReceiptImageId,
                        principalTable: "ReceiptImage",
                        principalColumn: "ReceiptImageId",
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.CreateIndex(
                name: "IX_ReceiptSubmission_ReceiptImageId",
                table: "ReceiptSubmission",
                column: "ReceiptImageId");

            migrationBuilder.CreateIndex(
                name: "IX_ReceiptSubmission_SubmittedUtc",
                table: "ReceiptSubmission",
                column: "SubmittedUtc");
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropTable(
                name: "ReceiptSubmission");

            migrationBuilder.AlterColumn<long>(
                name: "ReceiptId",
                table: "Receipt",
                type: "bigint",
                nullable: false,
                oldClrType: typeof(long),
                oldType: "bigint",
                oldDefaultValueSql: "NEXT VALUE FOR [ReceiptSequence]");

            // Only after the column default that uses it is gone.
            migrationBuilder.DropSequence(
                name: "ReceiptSequence");
        }
    }
}
