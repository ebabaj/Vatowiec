using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Vatowiec.Core.Infrastructure.Persistence.Migrations.Company
{
    /// <inheritdoc />
    public partial class ProductCategoriesAdr092 : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropForeignKey(
                name: "FK_ProductGroups_AccountingCategories_AccountingCategoryId",
                schema: "core",
                table: "ProductGroups");

            migrationBuilder.DropForeignKey(
                name: "FK_Products_AccountingCategories_AccountingCategoryId",
                schema: "core",
                table: "Products");

            migrationBuilder.RenameColumn(
                name: "AccountingCategoryId",
                schema: "core",
                table: "Products",
                newName: "SaleAccountingCategoryId");

            migrationBuilder.RenameIndex(
                name: "IX_Products_AccountingCategoryId",
                schema: "core",
                table: "Products",
                newName: "IX_Products_SaleAccountingCategoryId");

            migrationBuilder.RenameColumn(
                name: "AccountingCategoryId",
                schema: "core",
                table: "ProductGroups",
                newName: "SaleAccountingCategoryId");

            migrationBuilder.RenameIndex(
                name: "IX_ProductGroups_AccountingCategoryId",
                schema: "core",
                table: "ProductGroups",
                newName: "IX_ProductGroups_SaleAccountingCategoryId");

            migrationBuilder.AddColumn<int>(
                name: "PurchaseAccountingCategoryId",
                schema: "core",
                table: "Products",
                type: "int",
                nullable: true);

            migrationBuilder.AddColumn<int>(
                name: "PurchaseAccountingCategoryId",
                schema: "core",
                table: "ProductGroups",
                type: "int",
                nullable: true);

            // ADR-092 §9 pkt 3: dotychczasowa kategoria trafia do sprzedaży albo do zakupu według swojego pola księgi i stawki ryczałtu.
            // Gdy nic nie wskazuje strony (kategoria poza księgą, kolumna wolna) — do obu pól, bo działała dotąd bez rozróżnienia.
            foreach (var table in new[] { "Products", "ProductGroups" })
                migrationBuilder.Sql($"""
                    UPDATE p SET
                        [SaleAccountingCategoryId] = CASE WHEN s.[Sale] = 1 OR s.[Cost] = 0 THEN c.[Id] END,
                        [PurchaseAccountingCategoryId] = CASE WHEN s.[Cost] = 1 OR s.[Sale] = 0 THEN c.[Id] END
                    FROM [core].[{table}] p
                    JOIN [ref].[AccountingCategories] c ON c.[Id] = p.[SaleAccountingCategoryId]
                    CROSS APPLY (SELECT
                        CASE WHEN c.[LumpSumRate] IS NOT NULL OR c.[KpirField] IN ('SalesRevenue', 'OtherRevenue') THEN 1 ELSE 0 END AS [Sale],
                        CASE WHEN c.[KpirField] IN ('PurchaseGoods', 'IncidentalCosts', 'Salaries', 'OtherExpenses') THEN 1 ELSE 0 END AS [Cost]) s;
                    """);

            migrationBuilder.CreateIndex(
                name: "IX_Products_PurchaseAccountingCategoryId",
                schema: "core",
                table: "Products",
                column: "PurchaseAccountingCategoryId");

            migrationBuilder.CreateIndex(
                name: "IX_ProductGroups_PurchaseAccountingCategoryId",
                schema: "core",
                table: "ProductGroups",
                column: "PurchaseAccountingCategoryId");

            migrationBuilder.AddForeignKey(
                name: "FK_ProductGroups_AccountingCategories_PurchaseAccountingCategoryId",
                schema: "core",
                table: "ProductGroups",
                column: "PurchaseAccountingCategoryId",
                principalSchema: "ref",
                principalTable: "AccountingCategories",
                principalColumn: "Id");

            migrationBuilder.AddForeignKey(
                name: "FK_ProductGroups_AccountingCategories_SaleAccountingCategoryId",
                schema: "core",
                table: "ProductGroups",
                column: "SaleAccountingCategoryId",
                principalSchema: "ref",
                principalTable: "AccountingCategories",
                principalColumn: "Id");

            migrationBuilder.AddForeignKey(
                name: "FK_Products_AccountingCategories_PurchaseAccountingCategoryId",
                schema: "core",
                table: "Products",
                column: "PurchaseAccountingCategoryId",
                principalSchema: "ref",
                principalTable: "AccountingCategories",
                principalColumn: "Id");

            migrationBuilder.AddForeignKey(
                name: "FK_Products_AccountingCategories_SaleAccountingCategoryId",
                schema: "core",
                table: "Products",
                column: "SaleAccountingCategoryId",
                principalSchema: "ref",
                principalTable: "AccountingCategories",
                principalColumn: "Id");
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropForeignKey(
                name: "FK_ProductGroups_AccountingCategories_PurchaseAccountingCategoryId",
                schema: "core",
                table: "ProductGroups");

            migrationBuilder.DropForeignKey(
                name: "FK_ProductGroups_AccountingCategories_SaleAccountingCategoryId",
                schema: "core",
                table: "ProductGroups");

            migrationBuilder.DropForeignKey(
                name: "FK_Products_AccountingCategories_PurchaseAccountingCategoryId",
                schema: "core",
                table: "Products");

            migrationBuilder.DropForeignKey(
                name: "FK_Products_AccountingCategories_SaleAccountingCategoryId",
                schema: "core",
                table: "Products");

            foreach (var table in new[] { "Products", "ProductGroups" })
                migrationBuilder.Sql($"UPDATE [core].[{table}] SET [SaleAccountingCategoryId] = [PurchaseAccountingCategoryId] WHERE [SaleAccountingCategoryId] IS NULL;");

            migrationBuilder.DropIndex(
                name: "IX_Products_PurchaseAccountingCategoryId",
                schema: "core",
                table: "Products");

            migrationBuilder.DropIndex(
                name: "IX_ProductGroups_PurchaseAccountingCategoryId",
                schema: "core",
                table: "ProductGroups");

            migrationBuilder.DropColumn(
                name: "PurchaseAccountingCategoryId",
                schema: "core",
                table: "Products");

            migrationBuilder.DropColumn(
                name: "PurchaseAccountingCategoryId",
                schema: "core",
                table: "ProductGroups");

            migrationBuilder.RenameColumn(
                name: "SaleAccountingCategoryId",
                schema: "core",
                table: "Products",
                newName: "AccountingCategoryId");

            migrationBuilder.RenameIndex(
                name: "IX_Products_SaleAccountingCategoryId",
                schema: "core",
                table: "Products",
                newName: "IX_Products_AccountingCategoryId");

            migrationBuilder.RenameColumn(
                name: "SaleAccountingCategoryId",
                schema: "core",
                table: "ProductGroups",
                newName: "AccountingCategoryId");

            migrationBuilder.RenameIndex(
                name: "IX_ProductGroups_SaleAccountingCategoryId",
                schema: "core",
                table: "ProductGroups",
                newName: "IX_ProductGroups_AccountingCategoryId");

            migrationBuilder.AddForeignKey(
                name: "FK_ProductGroups_AccountingCategories_AccountingCategoryId",
                schema: "core",
                table: "ProductGroups",
                column: "AccountingCategoryId",
                principalSchema: "ref",
                principalTable: "AccountingCategories",
                principalColumn: "Id");

            migrationBuilder.AddForeignKey(
                name: "FK_Products_AccountingCategories_AccountingCategoryId",
                schema: "core",
                table: "Products",
                column: "AccountingCategoryId",
                principalSchema: "ref",
                principalTable: "AccountingCategories",
                principalColumn: "Id");
        }
    }
}
