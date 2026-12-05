using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Vatowiec.Core.Infrastructure.Persistence.Migrations.Company
{
    /// <inheritdoc />
    public partial class ContractorCodeOptional : Migration
    {
        // ADR-058: osobna stała — test SQL wykonuje ją w transakcji wycofywanej na danych fikcyjnych.
        public const string ClearImportCodesSql = """
            UPDATE c SET Code = NULL
                FROM core.Contractors c
                CROSS APPLY (SELECT UPPER(REPLACE(REPLACE(COALESCE(c.VatEuId, c.CountryCode + c.TaxId), N' ', N''), N'-', N'')) AS Generated) g
                WHERE c.Id <> 0 AND c.Code IS NOT NULL AND g.Generated IS NOT NULL
                  AND EXISTS (SELECT 1 FROM doc.VatRegisterImportContractors i WHERE i.ContractorId = c.Id)
                  AND (c.Code = g.Generated OR (c.Code LIKE g.Generated + N'-%' AND TRY_CONVERT(int, SUBSTRING(c.Code, LEN(g.Generated) + 2, 10)) IS NOT NULL));
            """;

        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            // ADR-058: kod kontrahenta opcjonalny — kartoteka to kontrahenci z kodem. Indeks (IsActive, Code)
            // zależy od kolumny, więc odtwarzamy go wokół zmiany NULL.
            migrationBuilder.DropIndex(
                name: "IX_Contractors_IsActive_Code",
                schema: "core",
                table: "Contractors");

            migrationBuilder.DropIndex(
                name: "IX_Contractors_Code",
                schema: "core",
                table: "Contractors");

            migrationBuilder.DropCheckConstraint(
                name: "CK_Contractors_Code",
                schema: "core",
                table: "Contractors");

            migrationBuilder.AlterColumn<string>(
                name: "Code",
                schema: "core",
                table: "Contractors",
                type: "nvarchar(64)",
                maxLength: 64,
                nullable: true,
                oldClrType: typeof(string),
                oldType: "nvarchar(64)",
                oldMaxLength: 64);

            migrationBuilder.CreateIndex(
                name: "IX_Contractors_Code",
                schema: "core",
                table: "Contractors",
                column: "Code",
                unique: true,
                filter: "[Code] IS NOT NULL");

            migrationBuilder.AddCheckConstraint(
                name: "CK_Contractors_Code",
                schema: "core",
                table: "Contractors",
                sql: "[Code] IS NULL OR LEN(LTRIM(RTRIM([Code]))) > 0");

            migrationBuilder.CreateIndex(
                name: "IX_Contractors_IsActive_Code",
                schema: "core",
                table: "Contractors",
                columns: new[] { "IsActive", "Code" });

            // ADR-058: kody nadane automatycznie przez import (kraj+NIP albo numer VAT UE, ewentualnie z sufiksem
            // „-2”, „-3”…) czyścimy — wyłącznie u kontrahentów założonych przez import (doc.VatRegisterImportContractors).
            // Kontrahent bez kodu zostaje w bazie i przy dokumentach, ale nie w kartotece.
            migrationBuilder.Sql(ClearImportCodesSql);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            // Powrót do kodu wymaganego: kontrahenci bez kodu dostają kod techniczny „K<Id>”.
            migrationBuilder.Sql("UPDATE core.Contractors SET Code = CONCAT(N'K', Id) WHERE Code IS NULL;");
            migrationBuilder.DropIndex(
                name: "IX_Contractors_IsActive_Code",
                schema: "core",
                table: "Contractors");

            migrationBuilder.DropIndex(
                name: "IX_Contractors_Code",
                schema: "core",
                table: "Contractors");

            migrationBuilder.DropCheckConstraint(
                name: "CK_Contractors_Code",
                schema: "core",
                table: "Contractors");

            migrationBuilder.AlterColumn<string>(
                name: "Code",
                schema: "core",
                table: "Contractors",
                type: "nvarchar(64)",
                maxLength: 64,
                nullable: false,
                defaultValue: "",
                oldClrType: typeof(string),
                oldType: "nvarchar(64)",
                oldMaxLength: 64,
                oldNullable: true);

            migrationBuilder.CreateIndex(
                name: "IX_Contractors_Code",
                schema: "core",
                table: "Contractors",
                column: "Code",
                unique: true);

            migrationBuilder.AddCheckConstraint(
                name: "CK_Contractors_Code",
                schema: "core",
                table: "Contractors",
                sql: "LEN(LTRIM(RTRIM([Code]))) > 0");

            migrationBuilder.CreateIndex(
                name: "IX_Contractors_IsActive_Code",
                schema: "core",
                table: "Contractors",
                columns: new[] { "IsActive", "Code" });
        }
    }
}
