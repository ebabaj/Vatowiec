using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Vatowiec.Core.Infrastructure.Persistence.Migrations.Company
{
    /// <inheritdoc />
    public partial class IncomeTaxAdr084 : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropCheckConstraint(
                name: "CK_TaxYearSettings_Advance",
                schema: "core",
                table: "TaxYearSettings");

            migrationBuilder.DropCheckConstraint(
                name: "CK_ContactOwnerTerms_Advance",
                schema: "core",
                table: "ContactOwnerTerms");

            migrationBuilder.AddColumn<int>(
                name: "ContactId",
                schema: "core",
                table: "SocialContributions",
                type: "int",
                nullable: true);

            migrationBuilder.AddColumn<string>(
                name: "Treatment",
                schema: "core",
                table: "SocialContributions",
                type: "varchar(16)",
                unicode: false,
                maxLength: 16,
                nullable: false,
                defaultValue: "Deduct");

            migrationBuilder.CreateTable(
                name: "IncomeTaxCalculations",
                schema: "tax",
                columns: table => new
                {
                    Id = table.Column<int>(type: "int", nullable: false)
                        .Annotation("SqlServer:Identity", "1, 1"),
                    ContactId = table.Column<int>(type: "int", nullable: false),
                    Period = table.Column<int>(type: "int", nullable: false),
                    Version = table.Column<int>(type: "int", nullable: false),
                    Form = table.Column<string>(type: "varchar(16)", unicode: false, maxLength: 16, nullable: false),
                    Mode = table.Column<string>(type: "varchar(16)", unicode: false, maxLength: 16, nullable: false),
                    RulesVersion = table.Column<string>(type: "varchar(32)", unicode: false, maxLength: 32, nullable: false),
                    Revenue = table.Column<decimal>(type: "decimal(18,2)", precision: 18, scale: 2, nullable: false),
                    Costs = table.Column<decimal>(type: "decimal(18,2)", precision: 18, scale: 2, nullable: false),
                    OtherRevenue = table.Column<decimal>(type: "decimal(18,2)", precision: 18, scale: 2, nullable: false),
                    OtherCosts = table.Column<decimal>(type: "decimal(18,2)", precision: 18, scale: 2, nullable: false),
                    InventoryDifference = table.Column<decimal>(type: "decimal(18,2)", precision: 18, scale: 2, nullable: false),
                    YearEndInventory = table.Column<bool>(type: "bit", nullable: false),
                    Income = table.Column<decimal>(type: "decimal(18,2)", precision: 18, scale: 2, nullable: false),
                    LossDeduction = table.Column<decimal>(type: "decimal(18,2)", precision: 18, scale: 2, nullable: false),
                    SocialDeduction = table.Column<decimal>(type: "decimal(18,2)", precision: 18, scale: 2, nullable: false),
                    HealthDeduction = table.Column<decimal>(type: "decimal(18,2)", precision: 18, scale: 2, nullable: false),
                    OtherDeduction = table.Column<decimal>(type: "decimal(18,2)", precision: 18, scale: 2, nullable: false),
                    UnpaidIncrease = table.Column<decimal>(type: "decimal(18,2)", precision: 18, scale: 2, nullable: false),
                    UnpaidDecrease = table.Column<decimal>(type: "decimal(18,2)", precision: 18, scale: 2, nullable: false),
                    TaxBase = table.Column<decimal>(type: "decimal(18,2)", precision: 18, scale: 2, nullable: false),
                    Tax = table.Column<decimal>(type: "decimal(18,2)", precision: 18, scale: 2, nullable: false),
                    DueEarlier = table.Column<decimal>(type: "decimal(18,2)", precision: 18, scale: 2, nullable: false),
                    Due = table.Column<decimal>(type: "decimal(18,2)", precision: 18, scale: 2, nullable: false),
                    PaidEarlier = table.Column<decimal>(type: "decimal(18,2)", precision: 18, scale: 2, nullable: false),
                    ToPay = table.Column<decimal>(type: "decimal(18,2)", precision: 18, scale: 2, nullable: false),
                    SimplifiedIncome = table.Column<decimal>(type: "decimal(18,2)", precision: 18, scale: 2, nullable: true),
                    SimplifiedReturnYear = table.Column<short>(type: "smallint", nullable: true),
                    InputJson = table.Column<string>(type: "nvarchar(max)", nullable: false),
                    ActorId = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    ActorIssuerId = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    ActorName = table.Column<string>(type: "nvarchar(256)", maxLength: 256, nullable: false),
                    SavedAtUtc = table.Column<DateTimeOffset>(type: "datetimeoffset(7)", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_IncomeTaxCalculations", x => x.Id);
                    table.CheckConstraint("CK_IncomeTaxCalculations_Actor", "[ActorId] <> '00000000-0000-0000-0000-000000000000' AND [ActorIssuerId] <> '00000000-0000-0000-0000-000000000000'");
                    table.CheckConstraint("CK_IncomeTaxCalculations_Form", "[Form] IN ('Scale', 'Linear')");
                    table.CheckConstraint("CK_IncomeTaxCalculations_Input", "ISJSON([InputJson]) = 1");
                    table.CheckConstraint("CK_IncomeTaxCalculations_Mode", "[Mode] IN ('Monthly', 'Quarterly', 'Simplified')");
                    table.CheckConstraint("CK_IncomeTaxCalculations_Period", "[Period] / 100 BETWEEN 2000 AND 9999 AND [Period] % 100 BETWEEN 1 AND 12");
                    table.CheckConstraint("CK_IncomeTaxCalculations_Version", "[Version] > 0");
                    table.ForeignKey(
                        name: "FK_IncomeTaxCalculations_ContractorContacts_ContactId",
                        column: x => x.ContactId,
                        principalSchema: "core",
                        principalTable: "ContractorContacts",
                        principalColumn: "Id");
                });

            migrationBuilder.CreateTable(
                name: "IncomeTaxPayments",
                schema: "tax",
                columns: table => new
                {
                    Id = table.Column<int>(type: "int", nullable: false)
                        .Annotation("SqlServer:Identity", "1, 1"),
                    ContactId = table.Column<int>(type: "int", nullable: false),
                    Period = table.Column<int>(type: "int", nullable: false),
                    PaidOn = table.Column<DateOnly>(type: "date", nullable: false),
                    Amount = table.Column<decimal>(type: "decimal(18,2)", precision: 18, scale: 2, nullable: false),
                    Notes = table.Column<string>(type: "nvarchar(2000)", maxLength: 2000, nullable: true),
                    CreatedAtUtc = table.Column<DateTimeOffset>(type: "datetimeoffset(7)", nullable: false),
                    UpdatedAtUtc = table.Column<DateTimeOffset>(type: "datetimeoffset(7)", nullable: false),
                    RowVersion = table.Column<byte[]>(type: "rowversion", rowVersion: true, nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_IncomeTaxPayments", x => x.Id);
                    table.CheckConstraint("CK_IncomeTaxPayments_Amount", "[Amount] > 0");
                    table.CheckConstraint("CK_IncomeTaxPayments_Period", "[Period] / 100 BETWEEN 2000 AND 9999 AND [Period] % 100 BETWEEN 1 AND 12");
                    table.ForeignKey(
                        name: "FK_IncomeTaxPayments_ContractorContacts_ContactId",
                        column: x => x.ContactId,
                        principalSchema: "core",
                        principalTable: "ContractorContacts",
                        principalColumn: "Id");
                });

            migrationBuilder.CreateTable(
                name: "TaxAdjustments",
                schema: "core",
                columns: table => new
                {
                    Id = table.Column<int>(type: "int", nullable: false)
                        .Annotation("SqlServer:Identity", "1, 1"),
                    ContactId = table.Column<int>(type: "int", nullable: false),
                    Period = table.Column<int>(type: "int", nullable: false),
                    Kind = table.Column<string>(type: "varchar(32)", unicode: false, maxLength: 32, nullable: false),
                    Amount = table.Column<decimal>(type: "decimal(18,2)", precision: 18, scale: 2, nullable: false),
                    DocumentId = table.Column<int>(type: "int", nullable: true),
                    Description = table.Column<string>(type: "nvarchar(500)", maxLength: 500, nullable: true),
                    Notes = table.Column<string>(type: "nvarchar(2000)", maxLength: 2000, nullable: true),
                    CreatedAtUtc = table.Column<DateTimeOffset>(type: "datetimeoffset(7)", nullable: false),
                    UpdatedAtUtc = table.Column<DateTimeOffset>(type: "datetimeoffset(7)", nullable: false),
                    RowVersion = table.Column<byte[]>(type: "rowversion", rowVersion: true, nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_TaxAdjustments", x => x.Id);
                    table.CheckConstraint("CK_TaxAdjustments_Amount", "[Amount] > 0");
                    table.CheckConstraint("CK_TaxAdjustments_Kind", "[Kind] IN ('OtherRevenue', 'OtherCosts', 'OpeningRevenue', 'OpeningCosts', 'OpeningSocial', 'OpeningHealth', 'OpeningAdvance', 'UnpaidLiability', 'LiabilityPaid', 'UnpaidReceivable', 'ReceivablePaid', 'OtherDeduction')");
                    table.CheckConstraint("CK_TaxAdjustments_Period", "[Period] / 100 BETWEEN 2000 AND 9999 AND [Period] % 100 BETWEEN 1 AND 12");
                    table.ForeignKey(
                        name: "FK_TaxAdjustments_ContractorContacts_ContactId",
                        column: x => x.ContactId,
                        principalSchema: "core",
                        principalTable: "ContractorContacts",
                        principalColumn: "Id");
                    table.ForeignKey(
                        name: "FK_TaxAdjustments_Documents_DocumentId",
                        column: x => x.DocumentId,
                        principalSchema: "doc",
                        principalTable: "Documents",
                        principalColumn: "Id");
                });

            migrationBuilder.CreateTable(
                name: "TaxLosses",
                schema: "core",
                columns: table => new
                {
                    Id = table.Column<int>(type: "int", nullable: false)
                        .Annotation("SqlServer:Identity", "1, 1"),
                    ContactId = table.Column<int>(type: "int", nullable: false),
                    Year = table.Column<short>(type: "smallint", nullable: false),
                    Amount = table.Column<decimal>(type: "decimal(18,2)", precision: 18, scale: 2, nullable: false),
                    DeductedBefore = table.Column<decimal>(type: "decimal(18,2)", precision: 18, scale: 2, nullable: false),
                    OneTimeUsed = table.Column<bool>(type: "bit", nullable: false),
                    Notes = table.Column<string>(type: "nvarchar(2000)", maxLength: 2000, nullable: true),
                    CreatedAtUtc = table.Column<DateTimeOffset>(type: "datetimeoffset(7)", nullable: false),
                    UpdatedAtUtc = table.Column<DateTimeOffset>(type: "datetimeoffset(7)", nullable: false),
                    RowVersion = table.Column<byte[]>(type: "rowversion", rowVersion: true, nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_TaxLosses", x => x.Id);
                    table.CheckConstraint("CK_TaxLosses_Amount", "[Amount] > 0 AND [DeductedBefore] BETWEEN 0 AND [Amount]");
                    table.CheckConstraint("CK_TaxLosses_Year", "[Year] BETWEEN 2000 AND 9999");
                    table.ForeignKey(
                        name: "FK_TaxLosses_ContractorContacts_ContactId",
                        column: x => x.ContactId,
                        principalSchema: "core",
                        principalTable: "ContractorContacts",
                        principalColumn: "Id");
                });

            migrationBuilder.CreateTable(
                name: "TaxSimplifiedBases",
                schema: "core",
                columns: table => new
                {
                    Id = table.Column<int>(type: "int", nullable: false)
                        .Annotation("SqlServer:Identity", "1, 1"),
                    ContactId = table.Column<int>(type: "int", nullable: false),
                    FromPeriod = table.Column<int>(type: "int", nullable: false),
                    ReturnYear = table.Column<short>(type: "smallint", nullable: false),
                    Income = table.Column<decimal>(type: "decimal(18,2)", precision: 18, scale: 2, nullable: false),
                    Notes = table.Column<string>(type: "nvarchar(2000)", maxLength: 2000, nullable: true),
                    CreatedAtUtc = table.Column<DateTimeOffset>(type: "datetimeoffset(7)", nullable: false),
                    UpdatedAtUtc = table.Column<DateTimeOffset>(type: "datetimeoffset(7)", nullable: false),
                    RowVersion = table.Column<byte[]>(type: "rowversion", rowVersion: true, nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_TaxSimplifiedBases", x => x.Id);
                    table.CheckConstraint("CK_TaxSimplifiedBases_FromPeriod", "[FromPeriod] / 100 BETWEEN 2000 AND 9999 AND [FromPeriod] % 100 BETWEEN 1 AND 12");
                    table.CheckConstraint("CK_TaxSimplifiedBases_Income", "[Income] >= 0");
                    table.CheckConstraint("CK_TaxSimplifiedBases_ReturnYear", "[ReturnYear] BETWEEN 2000 AND 9999");
                    table.ForeignKey(
                        name: "FK_TaxSimplifiedBases_ContractorContacts_ContactId",
                        column: x => x.ContactId,
                        principalSchema: "core",
                        principalTable: "ContractorContacts",
                        principalColumn: "Id");
                });

            migrationBuilder.CreateTable(
                name: "TaxLossDeductions",
                schema: "core",
                columns: table => new
                {
                    Year = table.Column<short>(type: "smallint", nullable: false),
                    LossId = table.Column<int>(type: "int", nullable: false),
                    Amount = table.Column<decimal>(type: "decimal(18,2)", precision: 18, scale: 2, nullable: false),
                    Kind = table.Column<string>(type: "varchar(16)", unicode: false, maxLength: 16, nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_TaxLossDeductions", x => new { x.LossId, x.Year });
                    table.CheckConstraint("CK_TaxLossDeductions_Amount", "[Amount] > 0");
                    table.CheckConstraint("CK_TaxLossDeductions_Kind", "[Kind] IN ('Half', 'OneTime')");
                    table.CheckConstraint("CK_TaxLossDeductions_Year", "[Year] BETWEEN 2000 AND 9999");
                    table.ForeignKey(
                        name: "FK_TaxLossDeductions_TaxLosses_LossId",
                        column: x => x.LossId,
                        principalSchema: "core",
                        principalTable: "TaxLosses",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Cascade);
                });

            migrationBuilder.AddCheckConstraint(
                name: "CK_TaxYearSettings_Advance",
                schema: "core",
                table: "TaxYearSettings",
                sql: "[AdvancePayments] IS NULL OR [AdvancePayments] IN ('Monthly', 'Quarterly', 'Simplified')");

            migrationBuilder.CreateIndex(
                name: "IX_SocialContributions_ContactId",
                schema: "core",
                table: "SocialContributions",
                column: "ContactId");

            migrationBuilder.AddCheckConstraint(
                name: "CK_SocialContributions_Treatment",
                schema: "core",
                table: "SocialContributions",
                sql: "[Treatment] IN ('Deduct', 'InCosts', 'Elsewhere')");

            migrationBuilder.AddCheckConstraint(
                name: "CK_ContactOwnerTerms_Advance",
                schema: "core",
                table: "ContactOwnerTerms",
                sql: "[AdvancePayments] IS NULL OR [AdvancePayments] IN ('Monthly', 'Quarterly', 'Simplified')");

            migrationBuilder.CreateIndex(
                name: "IX_IncomeTaxCalculations_ContactId_Period_Version",
                schema: "tax",
                table: "IncomeTaxCalculations",
                columns: new[] { "ContactId", "Period", "Version" },
                unique: true);

            migrationBuilder.CreateIndex(
                name: "IX_IncomeTaxPayments_ContactId_Period",
                schema: "tax",
                table: "IncomeTaxPayments",
                columns: new[] { "ContactId", "Period" });

            migrationBuilder.CreateIndex(
                name: "IX_TaxAdjustments_ContactId_Period",
                schema: "core",
                table: "TaxAdjustments",
                columns: new[] { "ContactId", "Period" });

            migrationBuilder.CreateIndex(
                name: "IX_TaxAdjustments_DocumentId",
                schema: "core",
                table: "TaxAdjustments",
                column: "DocumentId");

            migrationBuilder.CreateIndex(
                name: "IX_TaxLosses_ContactId_Year",
                schema: "core",
                table: "TaxLosses",
                columns: new[] { "ContactId", "Year" },
                unique: true);

            migrationBuilder.CreateIndex(
                name: "IX_TaxSimplifiedBases_ContactId_FromPeriod",
                schema: "core",
                table: "TaxSimplifiedBases",
                columns: new[] { "ContactId", "FromPeriod" },
                unique: true);

            migrationBuilder.AddForeignKey(
                name: "FK_SocialContributions_ContractorContacts_ContactId",
                schema: "core",
                table: "SocialContributions",
                column: "ContactId",
                principalSchema: "core",
                principalTable: "ContractorContacts",
                principalColumn: "Id");

            // ADR-084 §3 pkt 2: zapisane rozliczenie jest niezmienne — kolejny zapis tworzy nową wersję.
            migrationBuilder.Sql("""
                CREATE TRIGGER tax.TR_IncomeTaxCalculations_Immutable
                ON tax.IncomeTaxCalculations AFTER UPDATE, DELETE AS
                BEGIN
                    SET NOCOUNT ON;
                    IF EXISTS (SELECT 1 FROM deleted)
                        THROW 51084, N'Zapisane rozliczenie podatku jest niezmienne.', 1;
                END;
                """);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.Sql("DROP TRIGGER IF EXISTS tax.TR_IncomeTaxCalculations_Immutable;");
            migrationBuilder.DropForeignKey(
                name: "FK_SocialContributions_ContractorContacts_ContactId",
                schema: "core",
                table: "SocialContributions");

            migrationBuilder.DropTable(
                name: "IncomeTaxCalculations",
                schema: "tax");

            migrationBuilder.DropTable(
                name: "IncomeTaxPayments",
                schema: "tax");

            migrationBuilder.DropTable(
                name: "TaxAdjustments",
                schema: "core");

            migrationBuilder.DropTable(
                name: "TaxLossDeductions",
                schema: "core");

            migrationBuilder.DropTable(
                name: "TaxSimplifiedBases",
                schema: "core");

            migrationBuilder.DropTable(
                name: "TaxLosses",
                schema: "core");

            migrationBuilder.DropCheckConstraint(
                name: "CK_TaxYearSettings_Advance",
                schema: "core",
                table: "TaxYearSettings");

            migrationBuilder.DropIndex(
                name: "IX_SocialContributions_ContactId",
                schema: "core",
                table: "SocialContributions");

            migrationBuilder.DropCheckConstraint(
                name: "CK_SocialContributions_Treatment",
                schema: "core",
                table: "SocialContributions");

            migrationBuilder.DropCheckConstraint(
                name: "CK_ContactOwnerTerms_Advance",
                schema: "core",
                table: "ContactOwnerTerms");

            migrationBuilder.DropColumn(
                name: "ContactId",
                schema: "core",
                table: "SocialContributions");

            migrationBuilder.DropColumn(
                name: "Treatment",
                schema: "core",
                table: "SocialContributions");

            migrationBuilder.AddCheckConstraint(
                name: "CK_TaxYearSettings_Advance",
                schema: "core",
                table: "TaxYearSettings",
                sql: "[AdvancePayments] IS NULL OR [AdvancePayments] IN ('Monthly', 'Quarterly')");

            migrationBuilder.AddCheckConstraint(
                name: "CK_ContactOwnerTerms_Advance",
                schema: "core",
                table: "ContactOwnerTerms",
                sql: "[AdvancePayments] IS NULL OR [AdvancePayments] IN ('Monthly', 'Quarterly')");
        }
    }
}
