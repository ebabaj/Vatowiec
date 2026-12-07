using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

#pragma warning disable CA1814 // Prefer jagged arrays over multidimensional

namespace Vatowiec.Core.Infrastructure.Persistence.Migrations.Company
{
    /// <inheritdoc />
    public partial class TaxProfileAdr067 : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<string>(
                name: "FirstName",
                schema: "core",
                table: "ContractorContacts",
                type: "nvarchar(100)",
                maxLength: 100,
                nullable: true);

            migrationBuilder.AddColumn<bool>(
                name: "IsRelatedParty",
                schema: "core",
                table: "Contractors",
                type: "bit",
                nullable: false,
                defaultValue: false);

            migrationBuilder.AddColumn<int>(
                name: "LegalFormId",
                schema: "core",
                table: "Contractors",
                type: "int",
                nullable: true);

            migrationBuilder.AddColumn<DateOnly>(
                name: "BirthDate",
                schema: "core",
                table: "ContractorContacts",
                type: "date",
                nullable: true);

            migrationBuilder.AddColumn<int>(
                name: "PositionId",
                schema: "core",
                table: "ContractorContacts",
                type: "int",
                nullable: true);

            migrationBuilder.AddColumn<string>(
                name: "IncomeTaxOfficeCode",
                schema: "core",
                table: "CompanyProfile",
                type: "char(4)",
                nullable: true,
                collation: "Latin1_General_100_BIN2");

            migrationBuilder.AddColumn<byte>(
                name: "JpkVatForm",
                schema: "core",
                table: "CompanyProfile",
                type: "tinyint",
                nullable: true);

            migrationBuilder.AddColumn<string>(
                name: "VatTaxOfficeCode",
                schema: "core",
                table: "CompanyProfile",
                type: "char(4)",
                nullable: true,
                collation: "Latin1_General_100_BIN2");

            migrationBuilder.CreateTable(
                name: "CompanyProfileChanges",
                schema: "audit",
                columns: table => new
                {
                    Id = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    ActorId = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    ActorIssuerId = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    ActorName = table.Column<string>(type: "nvarchar(256)", maxLength: 256, nullable: false),
                    OccurredAtUtc = table.Column<DateTimeOffset>(type: "datetimeoffset(7)", nullable: false),
                    CorrelationId = table.Column<string>(type: "nvarchar(128)", maxLength: 128, nullable: false),
                    BeforeJson = table.Column<string>(type: "nvarchar(max)", nullable: false),
                    AfterJson = table.Column<string>(type: "nvarchar(max)", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_CompanyProfileChanges", x => x.Id);
                    table.CheckConstraint("CK_CompanyProfileChanges_Actor", "[ActorId] <> '00000000-0000-0000-0000-000000000000' AND [ActorIssuerId] <> '00000000-0000-0000-0000-000000000000'");
                    table.CheckConstraint("CK_CompanyProfileChanges_Json", "ISJSON([AfterJson]) = 1 AND ISJSON([BeforeJson]) = 1");
                });

            migrationBuilder.CreateTable(
                name: "ContactPositions",
                schema: "ref",
                columns: table => new
                {
                    Id = table.Column<int>(type: "int", nullable: false)
                        .Annotation("SqlServer:Identity", "1, 1"),
                    Code = table.Column<string>(type: "varchar(32)", nullable: true, collation: "Latin1_General_100_BIN2"),
                    Name = table.Column<string>(type: "nvarchar(100)", maxLength: 100, nullable: false),
                    IsActive = table.Column<bool>(type: "bit", nullable: false),
                    RowVersion = table.Column<byte[]>(type: "rowversion", rowVersion: true, nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_ContactPositions", x => x.Id);
                    table.CheckConstraint("CK_ContactPositions_Name", "LEN(LTRIM(RTRIM([Name]))) > 0");
                    table.CheckConstraint("CK_ContactPositions_SystemActive", "[Code] IS NULL OR [IsActive] = 1");
                });

            migrationBuilder.CreateTable(
                name: "LegalForms",
                schema: "ref",
                columns: table => new
                {
                    Id = table.Column<int>(type: "int", nullable: false)
                        .Annotation("SqlServer:Identity", "1, 1"),
                    Code = table.Column<string>(type: "varchar(32)", nullable: true, collation: "Latin1_General_100_BIN2"),
                    Name = table.Column<string>(type: "nvarchar(100)", maxLength: 100, nullable: false),
                    IsActive = table.Column<bool>(type: "bit", nullable: false),
                    RowVersion = table.Column<byte[]>(type: "rowversion", rowVersion: true, nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_LegalForms", x => x.Id);
                    table.CheckConstraint("CK_LegalForms_Name", "LEN(LTRIM(RTRIM([Name]))) > 0");
                    table.CheckConstraint("CK_LegalForms_SystemActive", "[Code] IS NULL OR [IsActive] = 1");
                });

            migrationBuilder.InsertData(
                schema: "ref",
                table: "ContactPositions",
                columns: new[] { "Id", "Code", "IsActive", "Name" },
                values: new object[,]
                {
                    { 1, "OWNER", true, "Właściciel" },
                    { 2, "JPK_CONTACT", true, "Dla JPK" }
                });

            migrationBuilder.InsertData(
                schema: "ref",
                table: "LegalForms",
                columns: new[] { "Id", "Code", "IsActive", "Name" },
                values: new object[,]
                {
                    { 1, "PERSON", true, "Osoba fizyczna" },
                    { 2, null, true, "Sp. cywilna" },
                    { 3, null, true, "Sp. z o.o." },
                    { 4, null, true, "S.A." },
                    { 5, null, true, "Stowarzyszenie" },
                    { 6, null, true, "Fundacja" }
                });

            // ADR-067: dotychczasowe stanowiska (tekst) przechodzą do otwartego słownika — bez względu na wielkość
            // liter („właściciel” = stała pozycja „Właściciel”). Kontakt „Dla JPK” najwyżej jeden na kontrahenta:
            // kolejne zachowują tekst w uwagach zamiast stanowiska.
            migrationBuilder.Sql("""
                INSERT INTO [ref].[ContactPositions] ([Name], [IsActive])
                SELECT DISTINCT LEFT(LTRIM(RTRIM(c.[Position])), 100), 1
                FROM [core].[ContractorContacts] c
                WHERE LEN(LTRIM(RTRIM(c.[Position]))) > 0
                  AND NOT EXISTS (SELECT 1 FROM [ref].[ContactPositions] p WHERE p.[Name] = LEFT(LTRIM(RTRIM(c.[Position])), 100));
                """);
            migrationBuilder.Sql("""
                WITH matched AS (
                    SELECT c.[Id], p.[Id] AS [PositionId], c.[Position],
                           ROW_NUMBER() OVER (PARTITION BY c.[ContractorId], p.[Id] ORDER BY c.[Id]) AS [Number]
                    FROM [core].[ContractorContacts] c
                    JOIN [ref].[ContactPositions] p ON p.[Name] = LEFT(LTRIM(RTRIM(c.[Position])), 100))
                UPDATE c SET
                    [PositionId] = CASE WHEN m.[PositionId] = 2 AND m.[Number] > 1 THEN NULL ELSE m.[PositionId] END,
                    [Notes] = CASE WHEN m.[PositionId] = 2 AND m.[Number] > 1
                        THEN LEFT(CONCAT(c.[Notes], CASE WHEN c.[Notes] IS NULL THEN N'' ELSE N' ' END, N'Stanowisko: ', LTRIM(RTRIM(m.[Position]))), 2000)
                        ELSE c.[Notes] END
                FROM [core].[ContractorContacts] c
                JOIN matched m ON m.[Id] = c.[Id];
                """);

            migrationBuilder.DropColumn(
                name: "Position",
                schema: "core",
                table: "ContractorContacts");

            migrationBuilder.Sql("""
                CREATE TRIGGER [audit].[TR_CompanyProfileChanges_Immutable] ON [audit].[CompanyProfileChanges]
                AFTER UPDATE, DELETE AS
                BEGIN
                    SET NOCOUNT ON;
                    THROW 51002, N'Historia parametrów firmy jest niezmienna.', 1;
                END;
                """);

            migrationBuilder.CreateIndex(
                name: "IX_Contractors_LegalFormId",
                schema: "core",
                table: "Contractors",
                column: "LegalFormId");

            migrationBuilder.CreateIndex(
                name: "IX_ContractorContacts_PositionId",
                schema: "core",
                table: "ContractorContacts",
                column: "PositionId");

            migrationBuilder.CreateIndex(
                name: "UX_ContractorContacts_JpkContact",
                schema: "core",
                table: "ContractorContacts",
                column: "ContractorId",
                unique: true,
                filter: "[PositionId] = 2");

            migrationBuilder.AddCheckConstraint(
                name: "CK_CompanyProfile_JpkVatForm",
                schema: "core",
                table: "CompanyProfile",
                sql: "[JpkVatForm] IS NULL OR [JpkVatForm] IN (0, 1, 2)");

            migrationBuilder.AddCheckConstraint(
                name: "CK_CompanyProfile_TaxOffices",
                schema: "core",
                table: "CompanyProfile",
                sql: "([VatTaxOfficeCode] IS NULL OR [VatTaxOfficeCode] COLLATE Latin1_General_100_BIN2 NOT LIKE '%[^0-9]%') AND ([IncomeTaxOfficeCode] IS NULL OR [IncomeTaxOfficeCode] COLLATE Latin1_General_100_BIN2 NOT LIKE '%[^0-9]%')");

            migrationBuilder.CreateIndex(
                name: "IX_CompanyProfileChanges_OccurredAtUtc",
                schema: "audit",
                table: "CompanyProfileChanges",
                column: "OccurredAtUtc");

            migrationBuilder.CreateIndex(
                name: "IX_ContactPositions_Code",
                schema: "ref",
                table: "ContactPositions",
                column: "Code",
                unique: true,
                filter: "[Code] IS NOT NULL");

            migrationBuilder.CreateIndex(
                name: "IX_ContactPositions_Name",
                schema: "ref",
                table: "ContactPositions",
                column: "Name",
                unique: true);

            migrationBuilder.CreateIndex(
                name: "IX_LegalForms_Code",
                schema: "ref",
                table: "LegalForms",
                column: "Code",
                unique: true,
                filter: "[Code] IS NOT NULL");

            migrationBuilder.CreateIndex(
                name: "IX_LegalForms_Name",
                schema: "ref",
                table: "LegalForms",
                column: "Name",
                unique: true);

            migrationBuilder.AddForeignKey(
                name: "FK_ContractorContacts_ContactPositions_PositionId",
                schema: "core",
                table: "ContractorContacts",
                column: "PositionId",
                principalSchema: "ref",
                principalTable: "ContactPositions",
                principalColumn: "Id");

            migrationBuilder.AddForeignKey(
                name: "FK_Contractors_LegalForms_LegalFormId",
                schema: "core",
                table: "Contractors",
                column: "LegalFormId",
                principalSchema: "ref",
                principalTable: "LegalForms",
                principalColumn: "Id");
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<string>(
                name: "Position",
                schema: "core",
                table: "ContractorContacts",
                type: "nvarchar(100)",
                maxLength: 100,
                nullable: true);

            migrationBuilder.Sql("""
                UPDATE c SET [Position] = p.[Name]
                FROM [core].[ContractorContacts] c
                JOIN [ref].[ContactPositions] p ON p.[Id] = c.[PositionId];
                """);

            migrationBuilder.DropForeignKey(
                name: "FK_ContractorContacts_ContactPositions_PositionId",
                schema: "core",
                table: "ContractorContacts");

            migrationBuilder.DropForeignKey(
                name: "FK_Contractors_LegalForms_LegalFormId",
                schema: "core",
                table: "Contractors");

            migrationBuilder.DropTable(
                name: "CompanyProfileChanges",
                schema: "audit");

            migrationBuilder.DropTable(
                name: "ContactPositions",
                schema: "ref");

            migrationBuilder.DropTable(
                name: "LegalForms",
                schema: "ref");

            migrationBuilder.DropIndex(
                name: "IX_Contractors_LegalFormId",
                schema: "core",
                table: "Contractors");

            migrationBuilder.DropIndex(
                name: "IX_ContractorContacts_PositionId",
                schema: "core",
                table: "ContractorContacts");

            migrationBuilder.DropIndex(
                name: "UX_ContractorContacts_JpkContact",
                schema: "core",
                table: "ContractorContacts");

            migrationBuilder.DropCheckConstraint(
                name: "CK_CompanyProfile_JpkVatForm",
                schema: "core",
                table: "CompanyProfile");

            migrationBuilder.DropCheckConstraint(
                name: "CK_CompanyProfile_TaxOffices",
                schema: "core",
                table: "CompanyProfile");

            migrationBuilder.DropColumn(
                name: "IsRelatedParty",
                schema: "core",
                table: "Contractors");

            migrationBuilder.DropColumn(
                name: "LegalFormId",
                schema: "core",
                table: "Contractors");

            migrationBuilder.DropColumn(
                name: "BirthDate",
                schema: "core",
                table: "ContractorContacts");

            migrationBuilder.DropColumn(
                name: "PositionId",
                schema: "core",
                table: "ContractorContacts");

            migrationBuilder.DropColumn(
                name: "IncomeTaxOfficeCode",
                schema: "core",
                table: "CompanyProfile");

            migrationBuilder.DropColumn(
                name: "JpkVatForm",
                schema: "core",
                table: "CompanyProfile");

            migrationBuilder.DropColumn(
                name: "VatTaxOfficeCode",
                schema: "core",
                table: "CompanyProfile");

            migrationBuilder.DropColumn(
                name: "FirstName",
                schema: "core",
                table: "ContractorContacts");
        }
    }
}
