using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Vatowiec.Core.Infrastructure.Persistence.Migrations.System
{
    /// <inheritdoc />
    public partial class DocumentPermissions : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropCheckConstraint(
                name: "CK_CompanyAccess_Permissions",
                schema: "security",
                table: "CompanyAccess");

            migrationBuilder.AddCheckConstraint(
                name: "CK_CompanyAccess_Permissions",
                schema: "security",
                table: "CompanyAccess",
                sql: "[Permissions] > 0 AND [Permissions] <= 8191");

            // ADR-049: pełne prawa do firmy obejmują też dokumenty. Dostęp z kompletem
            // dotychczasowych praw (1791 = wszystkie bity poza wycofanym 256) dostaje
            // odczyt i edycję dokumentów (2048 | 4096); pozostałe nadaje administrator.
            migrationBuilder.Sql("UPDATE security.CompanyAccess SET Permissions = Permissions | 6144 WHERE (Permissions & 1791) = 1791;");
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.Sql("UPDATE security.CompanyAccess SET Permissions = Permissions & 2047;");
            migrationBuilder.DropCheckConstraint(
                name: "CK_CompanyAccess_Permissions",
                schema: "security",
                table: "CompanyAccess");

            migrationBuilder.AddCheckConstraint(
                name: "CK_CompanyAccess_Permissions",
                schema: "security",
                table: "CompanyAccess",
                sql: "[Permissions] > 0 AND [Permissions] <= 2047");
        }
    }
}
