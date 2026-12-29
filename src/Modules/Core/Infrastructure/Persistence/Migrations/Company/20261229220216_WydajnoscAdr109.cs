using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Vatowiec.Core.Infrastructure.Persistence.Migrations.Company
{
    /// <inheritdoc />
    public partial class WydajnoscAdr109 : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.CreateIndex(
                name: "IX_VatRegisterEntryBases_EntryId",
                schema: "doc",
                table: "VatRegisterEntryBases",
                column: "EntryId")
                .Annotation("SqlServer:Include", new[] { "VatCategoryId", "VatRateId", "NetAmount", "VatAmount" });

            migrationBuilder.CreateIndex(
                name: "IX_ContractorAddresses_ContractorId",
                schema: "core",
                table: "ContractorAddresses",
                column: "ContractorId");
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropIndex(
                name: "IX_VatRegisterEntryBases_EntryId",
                schema: "doc",
                table: "VatRegisterEntryBases");

            migrationBuilder.DropIndex(
                name: "IX_ContractorAddresses_ContractorId",
                schema: "core",
                table: "ContractorAddresses");
        }
    }
}
