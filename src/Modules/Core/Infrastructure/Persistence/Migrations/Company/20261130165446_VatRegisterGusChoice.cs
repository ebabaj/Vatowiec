using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Vatowiec.Core.Infrastructure.Persistence.Migrations.Company
{
    /// <inheritdoc />
    public partial class VatRegisterGusChoice : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropCheckConstraint(
                name: "CK_VatRegisterImportContractors_GusStatus",
                schema: "doc",
                table: "VatRegisterImportContractors");

            migrationBuilder.AddCheckConstraint(
                name: "CK_VatRegisterImportContractors_GusStatus",
                schema: "doc",
                table: "VatRegisterImportContractors",
                sql: "[GusStatus] IN ('Pending','Done','NotFound','Failed','Skipped','Choice')");
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            // Stan „do wyboru” nie istnieje w poprzedniej wersji — wraca jako błąd uzupełniania.
            migrationBuilder.Sql("UPDATE doc.VatRegisterImportContractors SET GusStatus = 'Failed' WHERE GusStatus = 'Choice';");
            migrationBuilder.DropCheckConstraint(
                name: "CK_VatRegisterImportContractors_GusStatus",
                schema: "doc",
                table: "VatRegisterImportContractors");

            migrationBuilder.AddCheckConstraint(
                name: "CK_VatRegisterImportContractors_GusStatus",
                schema: "doc",
                table: "VatRegisterImportContractors",
                sql: "[GusStatus] IN ('Pending','Done','NotFound','Failed','Skipped')");
        }
    }
}
