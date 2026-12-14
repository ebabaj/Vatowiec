using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Vatowiec.Core.Infrastructure.Persistence.Migrations.Company
{
    /// <inheritdoc />
    public partial class AccountingCategoriesAdr082 : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<string>(
                name: "KpirField",
                schema: "ref",
                table: "AccountingCategories",
                type: "varchar(32)",
                unicode: false,
                maxLength: 32,
                nullable: true);

            migrationBuilder.AddColumn<decimal>(
                name: "LumpSumRate",
                schema: "ref",
                table: "AccountingCategories",
                type: "decimal(5,2)",
                precision: 5,
                scale: 2,
                nullable: true);

            migrationBuilder.AddColumn<bool>(
                name: "ResearchCost",
                schema: "ref",
                table: "AccountingCategories",
                type: "bit",
                nullable: false,
                defaultValue: false);

            migrationBuilder.AddCheckConstraint(
                name: "CK_AccountingCategories_KpirField",
                schema: "ref",
                table: "AccountingCategories",
                sql: "[KpirField] IS NULL OR [KpirField] IN ('SalesRevenue', 'OtherRevenue', 'PurchaseGoods', 'IncidentalCosts', 'Salaries', 'OtherExpenses', 'FreeColumn')");

            migrationBuilder.AddCheckConstraint(
                name: "CK_AccountingCategories_LumpSumRate",
                schema: "ref",
                table: "AccountingCategories",
                sql: "[LumpSumRate] IS NULL OR ([LumpSumRate] > 0 AND [LumpSumRate] <= 100)");

            migrationBuilder.AddCheckConstraint(
                name: "CK_AccountingCategories_ResearchCost",
                schema: "ref",
                table: "AccountingCategories",
                sql: "[ResearchCost] = 0 OR [KpirField] IN ('PurchaseGoods', 'IncidentalCosts', 'Salaries', 'OtherExpenses')");

            // ADR-082 §2 (polecenie właściciela 2026-12-14): domyślne kategorie — każda kolumna przychodów i kosztów KPiR
            // (wzory Dz.U. 2019 poz. 2544 i Dz.U. 2025 poz. 1299) oraz każda stawka ryczałtu z art. 12 ust. 1 ustawy
            // o zryczałtowanym podatku dochodowym (t.j. Dz.U. 2025 poz. 843). Tylko brakujące kody — bez zmiany wpisów firmy.
            migrationBuilder.Sql("""
                DECLARE @now datetimeoffset(7) = SYSDATETIMEOFFSET();
                INSERT INTO [ref].[AccountingCategories] ([Code], [Name], [KpirField], [ResearchCost], [LumpSumRate], [IsActive], [CreatedAtUtc], [UpdatedAtUtc])
                SELECT v.[Code], v.[Name], v.[KpirField], v.[ResearchCost], v.[LumpSumRate], 1, @now, @now
                FROM (VALUES
                    ('KPIR-SPRZEDAZ', N'Sprzedaż towarów i usług', 'SalesRevenue', 0, NULL),
                    ('KPIR-PRZYCHODY', N'Pozostałe przychody', 'OtherRevenue', 0, NULL),
                    ('KPIR-TOWARY', N'Zakup towarów handlowych i materiałów', 'PurchaseGoods', 0, NULL),
                    ('KPIR-UBOCZNE', N'Koszty uboczne zakupu', 'IncidentalCosts', 0, NULL),
                    ('KPIR-WYNAGR', N'Wynagrodzenia w gotówce i w naturze', 'Salaries', 0, NULL),
                    ('KPIR-WYDATKI', N'Pozostałe wydatki', 'OtherExpenses', 0, NULL),
                    ('KPIR-BR', N'Koszty działalności badawczo-rozwojowej (pozostałe wydatki i kolumna B+R)', 'OtherExpenses', 1, NULL),
                    ('KPIR-WOLNA', N'Kolumna wolna — inne zdarzenia gospodarcze', 'FreeColumn', 0, NULL),
                    ('NKUP', N'Wydatki niestanowiące kosztów uzyskania przychodów', NULL, 0, NULL),
                    ('RYC-17', N'Ryczałt 17% — wolne zawody (art. 12 ust. 1 pkt 1)', NULL, 0, 17.00),
                    ('RYC-15', N'Ryczałt 15% — usługi z art. 12 ust. 1 pkt 2', NULL, 0, 15.00),
                    ('RYC-14', N'Ryczałt 14% — usługi z art. 12 ust. 1 pkt 2a', NULL, 0, 14.00),
                    ('RYC-12.5', N'Ryczałt 12,5% — nadwyżka ponad 100 000 zł (art. 12 ust. 1 pkt 4)', NULL, 0, 12.50),
                    ('RYC-12', N'Ryczałt 12% — usługi z art. 12 ust. 1 pkt 2b', NULL, 0, 12.00),
                    ('RYC-10', N'Ryczałt 10% — art. 12 ust. 1 pkt 3', NULL, 0, 10.00),
                    ('RYC-8.5', N'Ryczałt 8,5% — art. 12 ust. 1 pkt 4 (do 100 000 zł) i pkt 5', NULL, 0, 8.50),
                    ('RYC-5.5', N'Ryczałt 5,5% — art. 12 ust. 1 pkt 6', NULL, 0, 5.50),
                    ('RYC-3', N'Ryczałt 3% — art. 12 ust. 1 pkt 7', NULL, 0, 3.00),
                    ('RYC-2', N'Ryczałt 2% — art. 12 ust. 1 pkt 8 (osobna ewidencja sprzedaży)', NULL, 0, 2.00)
                ) AS v ([Code], [Name], [KpirField], [ResearchCost], [LumpSumRate])
                WHERE NOT EXISTS (SELECT 1 FROM [ref].[AccountingCategories] c WHERE c.[Code] = v.[Code]);
                """);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            // Kategorie domyślne zostają (mogą być już użyte w dokumentach); cofamy tylko nowe kolumny.
            migrationBuilder.DropCheckConstraint(
                name: "CK_AccountingCategories_KpirField",
                schema: "ref",
                table: "AccountingCategories");

            migrationBuilder.DropCheckConstraint(
                name: "CK_AccountingCategories_LumpSumRate",
                schema: "ref",
                table: "AccountingCategories");

            migrationBuilder.DropCheckConstraint(
                name: "CK_AccountingCategories_ResearchCost",
                schema: "ref",
                table: "AccountingCategories");

            migrationBuilder.DropColumn(
                name: "KpirField",
                schema: "ref",
                table: "AccountingCategories");

            migrationBuilder.DropColumn(
                name: "LumpSumRate",
                schema: "ref",
                table: "AccountingCategories");

            migrationBuilder.DropColumn(
                name: "ResearchCost",
                schema: "ref",
                table: "AccountingCategories");
        }
    }
}
