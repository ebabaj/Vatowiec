using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Vatowiec.Core.Infrastructure.Persistence.Migrations.Company
{
    /// <inheritdoc />
    public partial class KpirCostPercentAdr082 : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<decimal>(
                name: "CostPercent",
                schema: "ref",
                table: "AccountingCategories",
                type: "decimal(7,4)",
                precision: 7,
                scale: 4,
                nullable: true);

            migrationBuilder.AddCheckConstraint(
                name: "CK_AccountingCategories_CostPercent",
                schema: "ref",
                table: "AccountingCategories",
                sql: "[CostPercent] IS NULL OR ([CostPercent] > 0 AND [CostPercent] <= 100 AND [KpirField] IN ('PurchaseGoods', 'IncidentalCosts', 'Salaries', 'OtherExpenses'))");

            // ADR-082 §9 (polecenie właściciela 2026-12-24): koszty używania samochodu osobowego — art. 23 ust. 1 pkt 46 i 46a ustawy o PIT
            // (t.j. Dz.U. 2025 poz. 163). Tylko brakujące kody — bez zmiany wpisów firmy.
            migrationBuilder.Sql("""
                DECLARE @now datetimeoffset(7) = SYSDATETIMEOFFSET();
                INSERT INTO [ref].[AccountingCategories] ([Code], [Name], [KpirField], [ResearchCost], [CostPercent], [IsActive], [CreatedAtUtc], [UpdatedAtUtc])
                SELECT v.[Code], v.[Name], 'OtherExpenses', 0, v.[CostPercent], 1, @now, @now
                FROM (VALUES
                    ('AUTO-75', N'Samochód osobowy firmowy używany także prywatnie — 75% kosztu', 75.0000),
                    ('AUTO-20', N'Samochód osobowy prywatny (spoza majątku firmy) — 20% kosztu', 20.0000)
                ) AS v ([Code], [Name], [CostPercent])
                WHERE NOT EXISTS (SELECT 1 FROM [ref].[AccountingCategories] c WHERE c.[Code] = v.[Code]);
                """);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            // Kategorie zostają — mogą być już użyte w dokumentach; cofamy tylko kolumnę.
            migrationBuilder.DropCheckConstraint(
                name: "CK_AccountingCategories_CostPercent",
                schema: "ref",
                table: "AccountingCategories");

            migrationBuilder.DropColumn(
                name: "CostPercent",
                schema: "ref",
                table: "AccountingCategories");
        }
    }
}
