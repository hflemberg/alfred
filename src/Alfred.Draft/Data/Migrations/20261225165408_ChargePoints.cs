using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Alfred.Draft.Data.Migrations
{
    /// <inheritdoc />
    public partial class ChargePoints : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.CreateTable(
                name: "ChargePoint",
                columns: table => new
                {
                    LocationId = table.Column<string>(type: "nvarchar(200)", maxLength: 200, nullable: false),
                    Name = table.Column<string>(type: "nvarchar(400)", maxLength: 400, nullable: false),
                    Latitude = table.Column<double>(type: "float", nullable: false),
                    Longitude = table.Column<double>(type: "float", nullable: false),
                    ProviderCode = table.Column<string>(type: "nvarchar(10)", maxLength: 10, nullable: false),
                    Provider = table.Column<string>(type: "nvarchar(400)", maxLength: 400, nullable: false),
                    Address = table.Column<string>(type: "nvarchar(400)", maxLength: 400, nullable: true),
                    StandardConnectors = table.Column<int>(type: "int", nullable: false),
                    FastConnectors = table.Column<int>(type: "int", nullable: false),
                    RapidConnectors = table.Column<int>(type: "int", nullable: false),
                    Plugs = table.Column<string>(type: "nvarchar(400)", maxLength: 400, nullable: false),
                    MaxPowerKw = table.Column<double>(type: "float", nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_ChargePoint", x => x.LocationId);
                });

            migrationBuilder.CreateTable(
                name: "ChargePointImport",
                columns: table => new
                {
                    ImportId = table.Column<int>(type: "int", nullable: false),
                    AttemptedUtc = table.Column<DateTime>(type: "datetime2", nullable: true),
                    SucceededUtc = table.Column<DateTime>(type: "datetime2", nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_ChargePointImport", x => x.ImportId);
                    table.CheckConstraint("CK_ChargePointImport_Singleton", "[ImportId] = 1");
                });
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropTable(
                name: "ChargePoint");

            migrationBuilder.DropTable(
                name: "ChargePointImport");
        }
    }
}
