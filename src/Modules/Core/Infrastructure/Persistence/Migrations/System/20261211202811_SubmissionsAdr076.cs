using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Vatowiec.Core.Infrastructure.Persistence.Migrations.System
{
    /// <inheritdoc />
    public partial class SubmissionsAdr076 : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropCheckConstraint(
                name: "CK_RegistryConfigurations_Source",
                schema: "security",
                table: "RegistryConfigurations");

            migrationBuilder.DropCheckConstraint(
                name: "CK_CompanyAccess_Permissions",
                schema: "security",
                table: "CompanyAccess");

            migrationBuilder.InsertData(
                schema: "security",
                table: "RegistryConfigurations",
                columns: new[] { "Source", "Environment", "ProductionUrl", "ProductionWl2Url", "TestUrl", "TestWl2Url" },
                values: new object[] { "JPK", "Test", "https://e-dokumenty.mf.gov.pl/", null, "https://test-e-dokumenty.mf.gov.pl/", null });

            migrationBuilder.AddCheckConstraint(
                name: "CK_RegistryConfigurations_Source",
                schema: "security",
                table: "RegistryConfigurations",
                sql: "[Source] IN ('GUS','MF','VIES','JPK')");

            migrationBuilder.AddCheckConstraint(
                name: "CK_CompanyAccess_Permissions",
                schema: "security",
                table: "CompanyAccess",
                sql: "[Permissions] > 0 AND [Permissions] <= 32767");
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropCheckConstraint(
                name: "CK_RegistryConfigurations_Source",
                schema: "security",
                table: "RegistryConfigurations");

            migrationBuilder.DropCheckConstraint(
                name: "CK_CompanyAccess_Permissions",
                schema: "security",
                table: "CompanyAccess");

            migrationBuilder.DeleteData(
                schema: "security",
                table: "RegistryConfigurations",
                keyColumn: "Source",
                keyValue: "JPK");

            migrationBuilder.AddCheckConstraint(
                name: "CK_RegistryConfigurations_Source",
                schema: "security",
                table: "RegistryConfigurations",
                sql: "[Source] IN ('GUS','MF','VIES')");

            migrationBuilder.AddCheckConstraint(
                name: "CK_CompanyAccess_Permissions",
                schema: "security",
                table: "CompanyAccess",
                sql: "[Permissions] > 0 AND [Permissions] <= 16383");
        }
    }
}
