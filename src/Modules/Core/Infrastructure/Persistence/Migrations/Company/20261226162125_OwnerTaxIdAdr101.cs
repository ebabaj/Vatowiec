using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Vatowiec.Core.Infrastructure.Persistence.Migrations.Company
{
    /// <inheritdoc />
    public partial class OwnerTaxIdAdr101 : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<string>(
                name: "TaxId",
                schema: "core",
                table: "ContractorContacts",
                type: "char(10)",
                nullable: true,
                collation: "Latin1_General_100_BIN2");

            migrationBuilder.AddCheckConstraint(
                name: "CK_ContractorContacts_TaxId",
                schema: "core",
                table: "ContractorContacts",
                sql: "[TaxId] IS NULL OR ([TaxId] NOT LIKE '%[^0-9]%' AND LEN([TaxId]) = 10)");
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropCheckConstraint(
                name: "CK_ContractorContacts_TaxId",
                schema: "core",
                table: "ContractorContacts");

            migrationBuilder.DropColumn(
                name: "TaxId",
                schema: "core",
                table: "ContractorContacts");
        }
    }
}
