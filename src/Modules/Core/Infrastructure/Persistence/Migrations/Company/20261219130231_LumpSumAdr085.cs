using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Vatowiec.Core.Infrastructure.Persistence.Migrations.Company
{
    /// <inheritdoc />
    public partial class LumpSumAdr085 : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<decimal>(
                name: "LumpSumRate",
                schema: "core",
                table: "TaxYearSettings",
                type: "decimal(5,2)",
                precision: 5,
                scale: 2,
                nullable: true);

            migrationBuilder.CreateTable(
                name: "LumpSumAdjustments",
                schema: "core",
                columns: table => new
                {
                    Id = table.Column<int>(type: "int", nullable: false)
                        .Annotation("SqlServer:Identity", "1, 1"),
                    ContactId = table.Column<int>(type: "int", nullable: false),
                    Period = table.Column<int>(type: "int", nullable: false),
                    Kind = table.Column<string>(type: "varchar(32)", unicode: false, maxLength: 32, nullable: false),
                    Amount = table.Column<decimal>(type: "decimal(18,2)", precision: 18, scale: 2, nullable: false),
                    Rate = table.Column<decimal>(type: "decimal(5,2)", precision: 5, scale: 2, nullable: true),
                    DocumentId = table.Column<int>(type: "int", nullable: true),
                    Description = table.Column<string>(type: "nvarchar(500)", maxLength: 500, nullable: true),
                    Notes = table.Column<string>(type: "nvarchar(2000)", maxLength: 2000, nullable: true),
                    CreatedAtUtc = table.Column<DateTimeOffset>(type: "datetimeoffset(7)", nullable: false),
                    UpdatedAtUtc = table.Column<DateTimeOffset>(type: "datetimeoffset(7)", nullable: false),
                    RowVersion = table.Column<byte[]>(type: "rowversion", rowVersion: true, nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_LumpSumAdjustments", x => x.Id);
                    table.CheckConstraint("CK_LumpSumAdjustments_Amount", "[Amount] > 0");
                    table.CheckConstraint("CK_LumpSumAdjustments_Kind", "[Kind] IN ('OtherRevenue', 'OpeningRevenue', 'OpeningRent', 'OpeningSocial', 'OpeningHealth', 'OpeningDue', 'OtherDeduction', 'UnpaidLiability', 'LiabilityPaid', 'UnpaidReceivable', 'ReceivablePaid')");
                    table.CheckConstraint("CK_LumpSumAdjustments_Period", "[Period] / 100 BETWEEN 2000 AND 9999 AND [Period] % 100 BETWEEN 1 AND 12");
                    table.CheckConstraint("CK_LumpSumAdjustments_Rate", "[Rate] IS NULL OR ([Rate] > 0 AND [Rate] < 100)");
                    table.ForeignKey(
                        name: "FK_LumpSumAdjustments_ContractorContacts_ContactId",
                        column: x => x.ContactId,
                        principalSchema: "core",
                        principalTable: "ContractorContacts",
                        principalColumn: "Id");
                    table.ForeignKey(
                        name: "FK_LumpSumAdjustments_Documents_DocumentId",
                        column: x => x.DocumentId,
                        principalSchema: "doc",
                        principalTable: "Documents",
                        principalColumn: "Id");
                });

            migrationBuilder.CreateTable(
                name: "LumpSumCalculations",
                schema: "tax",
                columns: table => new
                {
                    Id = table.Column<int>(type: "int", nullable: false)
                        .Annotation("SqlServer:Identity", "1, 1"),
                    ContactId = table.Column<int>(type: "int", nullable: false),
                    Period = table.Column<int>(type: "int", nullable: false),
                    Version = table.Column<int>(type: "int", nullable: false),
                    Mode = table.Column<string>(type: "varchar(16)", unicode: false, maxLength: 16, nullable: false),
                    RulesVersion = table.Column<string>(type: "varchar(32)", unicode: false, maxLength: 32, nullable: false),
                    BusinessRevenue = table.Column<decimal>(type: "decimal(18,2)", precision: 18, scale: 2, nullable: false),
                    RentRevenue = table.Column<decimal>(type: "decimal(18,2)", precision: 18, scale: 2, nullable: false),
                    LossDeduction = table.Column<decimal>(type: "decimal(18,2)", precision: 18, scale: 2, nullable: false),
                    SocialDeduction = table.Column<decimal>(type: "decimal(18,2)", precision: 18, scale: 2, nullable: false),
                    OtherDeduction = table.Column<decimal>(type: "decimal(18,2)", precision: 18, scale: 2, nullable: false),
                    HealthDeduction = table.Column<decimal>(type: "decimal(18,2)", precision: 18, scale: 2, nullable: false),
                    UnpaidIncrease = table.Column<decimal>(type: "decimal(18,2)", precision: 18, scale: 2, nullable: false),
                    UnpaidDecrease = table.Column<decimal>(type: "decimal(18,2)", precision: 18, scale: 2, nullable: false),
                    TaxBase = table.Column<decimal>(type: "decimal(18,2)", precision: 18, scale: 2, nullable: false),
                    Tax = table.Column<decimal>(type: "decimal(18,2)", precision: 18, scale: 2, nullable: false),
                    DueEarlier = table.Column<decimal>(type: "decimal(18,2)", precision: 18, scale: 2, nullable: false),
                    Due = table.Column<decimal>(type: "decimal(18,2)", precision: 18, scale: 2, nullable: false),
                    PaidEarlier = table.Column<decimal>(type: "decimal(18,2)", precision: 18, scale: 2, nullable: false),
                    ToPay = table.Column<decimal>(type: "decimal(18,2)", precision: 18, scale: 2, nullable: false),
                    RowsJson = table.Column<string>(type: "nvarchar(max)", nullable: false),
                    InputJson = table.Column<string>(type: "nvarchar(max)", nullable: false),
                    ActorId = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    ActorIssuerId = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    ActorName = table.Column<string>(type: "nvarchar(256)", maxLength: 256, nullable: false),
                    SavedAtUtc = table.Column<DateTimeOffset>(type: "datetimeoffset(7)", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_LumpSumCalculations", x => x.Id);
                    table.CheckConstraint("CK_LumpSumCalculations_Actor", "[ActorId] <> '00000000-0000-0000-0000-000000000000' AND [ActorIssuerId] <> '00000000-0000-0000-0000-000000000000'");
                    table.CheckConstraint("CK_LumpSumCalculations_Json", "ISJSON([RowsJson]) = 1 AND ISJSON([InputJson]) = 1");
                    table.CheckConstraint("CK_LumpSumCalculations_Mode", "[Mode] IN ('Monthly', 'Quarterly')");
                    table.CheckConstraint("CK_LumpSumCalculations_Period", "[Period] / 100 BETWEEN 2000 AND 9999 AND [Period] % 100 BETWEEN 1 AND 12");
                    table.CheckConstraint("CK_LumpSumCalculations_Version", "[Version] > 0");
                    table.ForeignKey(
                        name: "FK_LumpSumCalculations_ContractorContacts_ContactId",
                        column: x => x.ContactId,
                        principalSchema: "core",
                        principalTable: "ContractorContacts",
                        principalColumn: "Id");
                });

            migrationBuilder.CreateTable(
                name: "LumpSumPayments",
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
                    table.PrimaryKey("PK_LumpSumPayments", x => x.Id);
                    table.CheckConstraint("CK_LumpSumPayments_Amount", "[Amount] > 0");
                    table.CheckConstraint("CK_LumpSumPayments_Period", "[Period] / 100 BETWEEN 2000 AND 9999 AND [Period] % 100 BETWEEN 1 AND 12");
                    table.ForeignKey(
                        name: "FK_LumpSumPayments_ContractorContacts_ContactId",
                        column: x => x.ContactId,
                        principalSchema: "core",
                        principalTable: "ContractorContacts",
                        principalColumn: "Id");
                });

            migrationBuilder.CreateTable(
                name: "LumpSumYears",
                schema: "core",
                columns: table => new
                {
                    Id = table.Column<int>(type: "int", nullable: false)
                        .Annotation("SqlServer:Identity", "1, 1"),
                    ContactId = table.Column<int>(type: "int", nullable: false),
                    Year = table.Column<short>(type: "smallint", nullable: false),
                    Mode = table.Column<string>(type: "varchar(16)", unicode: false, maxLength: 16, nullable: true),
                    JointRent = table.Column<bool>(type: "bit", nullable: false),
                    Notes = table.Column<string>(type: "nvarchar(2000)", maxLength: 2000, nullable: true),
                    CreatedAtUtc = table.Column<DateTimeOffset>(type: "datetimeoffset(7)", nullable: false),
                    UpdatedAtUtc = table.Column<DateTimeOffset>(type: "datetimeoffset(7)", nullable: false),
                    RowVersion = table.Column<byte[]>(type: "rowversion", rowVersion: true, nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_LumpSumYears", x => x.Id);
                    table.CheckConstraint("CK_LumpSumYears_Mode", "[Mode] IS NULL OR [Mode] IN ('Monthly', 'Quarterly')");
                    table.CheckConstraint("CK_LumpSumYears_Year", "[Year] BETWEEN 2000 AND 9999");
                    table.ForeignKey(
                        name: "FK_LumpSumYears_ContractorContacts_ContactId",
                        column: x => x.ContactId,
                        principalSchema: "core",
                        principalTable: "ContractorContacts",
                        principalColumn: "Id");
                });

            migrationBuilder.CreateTable(
                name: "PrivateRentRevenues",
                schema: "core",
                columns: table => new
                {
                    Id = table.Column<int>(type: "int", nullable: false)
                        .Annotation("SqlServer:Identity", "1, 1"),
                    ContactId = table.Column<int>(type: "int", nullable: false),
                    ReceivedOn = table.Column<DateOnly>(type: "date", nullable: false),
                    Amount = table.Column<decimal>(type: "decimal(18,2)", precision: 18, scale: 2, nullable: false),
                    Description = table.Column<string>(type: "nvarchar(500)", maxLength: 500, nullable: true),
                    RelatedParty = table.Column<bool>(type: "bit", nullable: false),
                    Notes = table.Column<string>(type: "nvarchar(2000)", maxLength: 2000, nullable: true),
                    CreatedAtUtc = table.Column<DateTimeOffset>(type: "datetimeoffset(7)", nullable: false),
                    UpdatedAtUtc = table.Column<DateTimeOffset>(type: "datetimeoffset(7)", nullable: false),
                    RowVersion = table.Column<byte[]>(type: "rowversion", rowVersion: true, nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_PrivateRentRevenues", x => x.Id);
                    table.CheckConstraint("CK_PrivateRentRevenues_Amount", "[Amount] > 0");
                    table.ForeignKey(
                        name: "FK_PrivateRentRevenues_ContractorContacts_ContactId",
                        column: x => x.ContactId,
                        principalSchema: "core",
                        principalTable: "ContractorContacts",
                        principalColumn: "Id");
                });

            migrationBuilder.CreateTable(
                name: "RevenueEntries",
                schema: "doc",
                columns: table => new
                {
                    Id = table.Column<int>(type: "int", nullable: false)
                        .Annotation("SqlServer:Identity", "1, 1"),
                    DocumentId = table.Column<int>(type: "int", nullable: true),
                    Period = table.Column<int>(type: "int", nullable: false),
                    EntryDate = table.Column<DateOnly>(type: "date", nullable: false),
                    RevenueDate = table.Column<DateOnly>(type: "date", nullable: false),
                    EntryKind = table.Column<string>(type: "varchar(16)", unicode: false, maxLength: 16, nullable: false),
                    KsefNumber = table.Column<string>(type: "nvarchar(64)", maxLength: 64, nullable: true),
                    ProofNumber = table.Column<string>(type: "nvarchar(256)", maxLength: 256, nullable: true),
                    CounterpartyTaxId = table.Column<string>(type: "nvarchar(100)", maxLength: 100, nullable: true),
                    Notes = table.Column<string>(type: "nvarchar(2000)", maxLength: 2000, nullable: true),
                    CreatedAtUtc = table.Column<DateTimeOffset>(type: "datetimeoffset(7)", nullable: false),
                    UpdatedAtUtc = table.Column<DateTimeOffset>(type: "datetimeoffset(7)", nullable: false),
                    RowVersion = table.Column<byte[]>(type: "rowversion", rowVersion: true, nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_RevenueEntries", x => x.Id);
                    table.CheckConstraint("CK_RevenueEntries_EntryKind", "[EntryKind] IN ('Regular', 'Correction', 'Manual')");
                    table.CheckConstraint("CK_RevenueEntries_Period", "[Period] / 100 BETWEEN 2000 AND 9999 AND [Period] % 100 BETWEEN 1 AND 12");
                    table.ForeignKey(
                        name: "FK_RevenueEntries_Documents_DocumentId",
                        column: x => x.DocumentId,
                        principalSchema: "doc",
                        principalTable: "Documents",
                        principalColumn: "Id");
                });

            migrationBuilder.CreateTable(
                name: "RevenueEntryAmounts",
                schema: "doc",
                columns: table => new
                {
                    Rate = table.Column<decimal>(type: "decimal(5,2)", precision: 5, scale: 2, nullable: false),
                    EntryId = table.Column<int>(type: "int", nullable: false),
                    Amount = table.Column<decimal>(type: "decimal(18,2)", precision: 18, scale: 2, nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_RevenueEntryAmounts", x => new { x.EntryId, x.Rate });
                    table.CheckConstraint("CK_RevenueEntryAmounts_Rate", "[Rate] > 0 AND [Rate] < 100");
                    table.ForeignKey(
                        name: "FK_RevenueEntryAmounts_RevenueEntries_EntryId",
                        column: x => x.EntryId,
                        principalSchema: "doc",
                        principalTable: "RevenueEntries",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Cascade);
                });

            migrationBuilder.AddCheckConstraint(
                name: "CK_TaxYearSettings_LumpSumRate",
                schema: "core",
                table: "TaxYearSettings",
                sql: "[LumpSumRate] IS NULL OR ([IncomeTaxForm] = 'LumpSum' AND [LumpSumRate] > 0 AND [LumpSumRate] < 100)");

            migrationBuilder.CreateIndex(
                name: "IX_LumpSumAdjustments_ContactId_Period",
                schema: "core",
                table: "LumpSumAdjustments",
                columns: new[] { "ContactId", "Period" });

            migrationBuilder.CreateIndex(
                name: "IX_LumpSumAdjustments_DocumentId",
                schema: "core",
                table: "LumpSumAdjustments",
                column: "DocumentId");

            migrationBuilder.CreateIndex(
                name: "IX_LumpSumCalculations_ContactId_Period_Version",
                schema: "tax",
                table: "LumpSumCalculations",
                columns: new[] { "ContactId", "Period", "Version" },
                unique: true);

            migrationBuilder.CreateIndex(
                name: "IX_LumpSumPayments_ContactId_Period",
                schema: "tax",
                table: "LumpSumPayments",
                columns: new[] { "ContactId", "Period" });

            migrationBuilder.CreateIndex(
                name: "IX_LumpSumYears_ContactId_Year",
                schema: "core",
                table: "LumpSumYears",
                columns: new[] { "ContactId", "Year" },
                unique: true);

            migrationBuilder.CreateIndex(
                name: "IX_PrivateRentRevenues_ContactId_ReceivedOn",
                schema: "core",
                table: "PrivateRentRevenues",
                columns: new[] { "ContactId", "ReceivedOn" });

            migrationBuilder.CreateIndex(
                name: "IX_RevenueEntries_DocumentId",
                schema: "doc",
                table: "RevenueEntries",
                column: "DocumentId");

            migrationBuilder.CreateIndex(
                name: "IX_RevenueEntries_Period_RevenueDate",
                schema: "doc",
                table: "RevenueEntries",
                columns: new[] { "Period", "RevenueDate" });

            // ADR-085 §4.1: zapisane rozliczenie ryczałtu jest niezmienne — poprawka danych to kolejna wersja.
            migrationBuilder.Sql("""
                CREATE TRIGGER tax.TR_LumpSumCalculations_Immutable
                ON tax.LumpSumCalculations AFTER UPDATE, DELETE AS
                BEGIN
                    SET NOCOUNT ON;
                    IF EXISTS (SELECT 1 FROM deleted)
                        THROW 51085, N'Zapisane rozliczenie ryczałtu jest niezmienne.', 1;
                END;
                """);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.Sql("DROP TRIGGER IF EXISTS tax.TR_LumpSumCalculations_Immutable;");
            migrationBuilder.DropTable(
                name: "LumpSumAdjustments",
                schema: "core");

            migrationBuilder.DropTable(
                name: "LumpSumCalculations",
                schema: "tax");

            migrationBuilder.DropTable(
                name: "LumpSumPayments",
                schema: "tax");

            migrationBuilder.DropTable(
                name: "LumpSumYears",
                schema: "core");

            migrationBuilder.DropTable(
                name: "PrivateRentRevenues",
                schema: "core");

            migrationBuilder.DropTable(
                name: "RevenueEntryAmounts",
                schema: "doc");

            migrationBuilder.DropTable(
                name: "RevenueEntries",
                schema: "doc");

            migrationBuilder.DropCheckConstraint(
                name: "CK_TaxYearSettings_LumpSumRate",
                schema: "core",
                table: "TaxYearSettings");

            migrationBuilder.DropColumn(
                name: "LumpSumRate",
                schema: "core",
                table: "TaxYearSettings");
        }
    }
}
