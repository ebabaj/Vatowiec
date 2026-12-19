using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Vatowiec.Core.Infrastructure.Persistence.Migrations.Company
{
    /// <inheritdoc />
    public partial class LegacyLedgerAdr080 : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<int>(
                name: "LegacyNumber",
                schema: "doc",
                table: "RevenueEntries",
                type: "int",
                nullable: true);

            migrationBuilder.AddColumn<int>(
                name: "LegacyNumber",
                schema: "doc",
                table: "KpirEntries",
                type: "int",
                nullable: true);

            migrationBuilder.AddCheckConstraint(
                name: "CK_RevenueEntries_LegacyNumber",
                schema: "doc",
                table: "RevenueEntries",
                sql: "[LegacyNumber] >= 0");

            migrationBuilder.AddCheckConstraint(
                name: "CK_KpirEntries_LegacyNumber",
                schema: "doc",
                table: "KpirEntries",
                sql: "[LegacyNumber] >= 0");
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropCheckConstraint(
                name: "CK_RevenueEntries_LegacyNumber",
                schema: "doc",
                table: "RevenueEntries");

            migrationBuilder.DropCheckConstraint(
                name: "CK_KpirEntries_LegacyNumber",
                schema: "doc",
                table: "KpirEntries");

            migrationBuilder.DropColumn(
                name: "LegacyNumber",
                schema: "doc",
                table: "RevenueEntries");

            migrationBuilder.DropColumn(
                name: "LegacyNumber",
                schema: "doc",
                table: "KpirEntries");
        }
    }
}
