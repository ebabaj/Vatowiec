using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Vatowiec.Core.Infrastructure.Persistence.Migrations.Company
{
    /// <inheritdoc />
    public partial class JpkLedgerFilesAdr088 : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<string>(
                name: "CounterpartyCountryCode",
                schema: "doc",
                table: "RevenueEntries",
                type: "char(2)",
                nullable: true);

            migrationBuilder.AddColumn<string>(
                name: "CounterpartyCountryCode",
                schema: "doc",
                table: "KpirEntries",
                type: "char(2)",
                nullable: true);

            migrationBuilder.AddColumn<string>(
                name: "DocumentType",
                schema: "tax",
                table: "DeclarationSubmissions",
                type: "varchar(8)",
                nullable: false,
                defaultValue: "JPK",
                collation: "Latin1_General_100_BIN2");

            migrationBuilder.AddColumn<string>(
                name: "CaseNumber",
                schema: "tax",
                table: "Declarations",
                type: "nvarchar(100)",
                maxLength: 100,
                nullable: true);

            migrationBuilder.AddColumn<bool>(
                name: "IsOnDemand",
                schema: "tax",
                table: "Declarations",
                type: "bit",
                nullable: false,
                defaultValue: false);

            migrationBuilder.AddColumn<DateOnly>(
                name: "PeriodFrom",
                schema: "tax",
                table: "Declarations",
                type: "date",
                nullable: true);

            migrationBuilder.AddColumn<DateOnly>(
                name: "PeriodTo",
                schema: "tax",
                table: "Declarations",
                type: "date",
                nullable: true);

            migrationBuilder.AddCheckConstraint(
                name: "CK_RevenueEntries_CounterpartyCountryCode",
                schema: "doc",
                table: "RevenueEntries",
                sql: "[CounterpartyCountryCode] COLLATE Latin1_General_100_BIN2 LIKE '[A-Z][A-Z]'");

            migrationBuilder.AddCheckConstraint(
                name: "CK_KpirEntries_CounterpartyCountryCode",
                schema: "doc",
                table: "KpirEntries",
                sql: "[CounterpartyCountryCode] COLLATE Latin1_General_100_BIN2 LIKE '[A-Z][A-Z]'");

            migrationBuilder.AddCheckConstraint(
                name: "CK_DeclarationSubmissions_DocumentType",
                schema: "tax",
                table: "DeclarationSubmissions",
                sql: "[DocumentType] IN ('JPK', 'JPKAH')");

            migrationBuilder.AddCheckConstraint(
                name: "CK_Declarations_PeriodRange",
                schema: "tax",
                table: "Declarations",
                sql: "([PeriodFrom] IS NULL AND [PeriodTo] IS NULL) OR ([PeriodFrom] IS NOT NULL AND [PeriodTo] IS NOT NULL AND [PeriodFrom] <= [PeriodTo] AND YEAR([PeriodFrom]) = YEAR([PeriodTo]))");

            // ADR-088 §4.2: kraj we wpisach sprzed migracji — tylko gdy numer we wpisie jest dokładnie taki, jaki wynika z dokumentu
            // (KpirEntryCalculator.TaxId). Pozostałe zostają puste i program wskaże je przed wytworzeniem pliku. Bez wpisów audytu.
            foreach (var table in new[] { "KpirEntries", "RevenueEntries" })
                migrationBuilder.Sql($"""
                    UPDATE e SET [CounterpartyCountryCode] = CASE c.[CountryCode] WHEN 'EL' THEN 'GR' ELSE c.[CountryCode] END
                    FROM [doc].[{table}] e
                    JOIN [doc].[Documents] d ON d.[Id] = e.[DocumentId]
                    JOIN [doc].[DocumentKinds] k ON k.[Id] = d.[DocumentKindId] AND k.[Direction] <> 'Internal'
                    CROSS APPLY (SELECT TOP (1) p.[ContractorId] FROM [doc].[DocumentParties] p JOIN [doc].[DocumentPartyRoles] r ON r.[Id] = p.[PartyRoleId]
                        WHERE p.[DocumentId] = d.[Id] AND r.[Code] = CASE k.[Direction] WHEN 'Purchase' THEN 'Seller' ELSE 'Buyer' END ORDER BY p.[Id]) party
                    JOIN [core].[Contractors] c ON c.[Id] = party.[ContractorId]
                    WHERE e.[CounterpartyTaxId] COLLATE Latin1_General_100_BIN2 = (CASE
                        WHEN c.[CountryCode] = 'PL' THEN TRIM(c.[TaxId])
                        WHEN TRIM(c.[VatEuId]) <> '' THEN TRIM(c.[VatEuId])
                        WHEN TRIM(c.[TaxId]) <> '' THEN c.[CountryCode] + TRIM(c.[TaxId]) END) COLLATE Latin1_General_100_BIN2;
                    """);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropCheckConstraint(
                name: "CK_RevenueEntries_CounterpartyCountryCode",
                schema: "doc",
                table: "RevenueEntries");

            migrationBuilder.DropCheckConstraint(
                name: "CK_KpirEntries_CounterpartyCountryCode",
                schema: "doc",
                table: "KpirEntries");

            migrationBuilder.DropCheckConstraint(
                name: "CK_DeclarationSubmissions_DocumentType",
                schema: "tax",
                table: "DeclarationSubmissions");

            migrationBuilder.DropCheckConstraint(
                name: "CK_Declarations_PeriodRange",
                schema: "tax",
                table: "Declarations");

            migrationBuilder.DropColumn(
                name: "CounterpartyCountryCode",
                schema: "doc",
                table: "RevenueEntries");

            migrationBuilder.DropColumn(
                name: "CounterpartyCountryCode",
                schema: "doc",
                table: "KpirEntries");

            migrationBuilder.DropColumn(
                name: "DocumentType",
                schema: "tax",
                table: "DeclarationSubmissions");

            migrationBuilder.DropColumn(
                name: "CaseNumber",
                schema: "tax",
                table: "Declarations");

            migrationBuilder.DropColumn(
                name: "IsOnDemand",
                schema: "tax",
                table: "Declarations");

            migrationBuilder.DropColumn(
                name: "PeriodFrom",
                schema: "tax",
                table: "Declarations");

            migrationBuilder.DropColumn(
                name: "PeriodTo",
                schema: "tax",
                table: "Declarations");
        }
    }
}
