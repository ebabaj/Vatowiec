using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Vatowiec.Core.Infrastructure.Persistence.Migrations.Company
{
    /// <inheritdoc />
    public partial class OwnFieldsEverywhereAdr089 : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropCheckConstraint(
                name: "CK_OwnFieldValues_Record",
                schema: "core",
                table: "OwnFieldValues");

            migrationBuilder.DropCheckConstraint(
                name: "CK_Mappings_Kind",
                schema: "legacy",
                table: "Mappings");

            migrationBuilder.DropCheckConstraint(
                name: "CK_Mappings_Target",
                schema: "legacy",
                table: "Mappings");

            migrationBuilder.AddColumn<int>(
                name: "AddressId",
                schema: "core",
                table: "OwnFieldValues",
                type: "int",
                nullable: true);

            migrationBuilder.AddColumn<int>(
                name: "BankAccountId",
                schema: "core",
                table: "OwnFieldValues",
                type: "int",
                nullable: true);

            migrationBuilder.AddColumn<int>(
                name: "ContactId",
                schema: "core",
                table: "OwnFieldValues",
                type: "int",
                nullable: true);

            migrationBuilder.AddColumn<int>(
                name: "DocumentId",
                schema: "core",
                table: "OwnFieldValues",
                type: "int",
                nullable: true);

            migrationBuilder.AddColumn<int>(
                name: "DocumentLineId",
                schema: "core",
                table: "OwnFieldValues",
                type: "int",
                nullable: true);

            migrationBuilder.AddColumn<int>(
                name: "InventoryId",
                schema: "core",
                table: "OwnFieldValues",
                type: "int",
                nullable: true);

            migrationBuilder.AddColumn<int>(
                name: "ProductGroupId",
                schema: "core",
                table: "OwnFieldValues",
                type: "int",
                nullable: true);

            migrationBuilder.AddColumn<int>(
                name: "ProductId",
                schema: "core",
                table: "OwnFieldValues",
                type: "int",
                nullable: true);

            migrationBuilder.AddColumn<int>(
                name: "VatEntryId",
                schema: "core",
                table: "OwnFieldValues",
                type: "int",
                nullable: true);

            migrationBuilder.AddColumn<string>(
                name: "OwnFieldName",
                schema: "legacy",
                table: "Mappings",
                type: "nvarchar(64)",
                maxLength: 64,
                nullable: true);

            migrationBuilder.CreateIndex(
                name: "IX_OwnFieldValues_AddressId_Name",
                schema: "core",
                table: "OwnFieldValues",
                columns: new[] { "AddressId", "Name" },
                unique: true,
                filter: "[AddressId] IS NOT NULL");

            migrationBuilder.CreateIndex(
                name: "IX_OwnFieldValues_BankAccountId_Name",
                schema: "core",
                table: "OwnFieldValues",
                columns: new[] { "BankAccountId", "Name" },
                unique: true,
                filter: "[BankAccountId] IS NOT NULL");

            migrationBuilder.CreateIndex(
                name: "IX_OwnFieldValues_ContactId_Name",
                schema: "core",
                table: "OwnFieldValues",
                columns: new[] { "ContactId", "Name" },
                unique: true,
                filter: "[ContactId] IS NOT NULL");

            migrationBuilder.CreateIndex(
                name: "IX_OwnFieldValues_DocumentId_Name",
                schema: "core",
                table: "OwnFieldValues",
                columns: new[] { "DocumentId", "Name" },
                unique: true,
                filter: "[DocumentId] IS NOT NULL");

            migrationBuilder.CreateIndex(
                name: "IX_OwnFieldValues_DocumentLineId_Name",
                schema: "core",
                table: "OwnFieldValues",
                columns: new[] { "DocumentLineId", "Name" },
                unique: true,
                filter: "[DocumentLineId] IS NOT NULL");

            migrationBuilder.CreateIndex(
                name: "IX_OwnFieldValues_InventoryId_Name",
                schema: "core",
                table: "OwnFieldValues",
                columns: new[] { "InventoryId", "Name" },
                unique: true,
                filter: "[InventoryId] IS NOT NULL");

            migrationBuilder.CreateIndex(
                name: "IX_OwnFieldValues_ProductGroupId_Name",
                schema: "core",
                table: "OwnFieldValues",
                columns: new[] { "ProductGroupId", "Name" },
                unique: true,
                filter: "[ProductGroupId] IS NOT NULL");

            migrationBuilder.CreateIndex(
                name: "IX_OwnFieldValues_ProductId_Name",
                schema: "core",
                table: "OwnFieldValues",
                columns: new[] { "ProductId", "Name" },
                unique: true,
                filter: "[ProductId] IS NOT NULL");

            migrationBuilder.CreateIndex(
                name: "IX_OwnFieldValues_VatEntryId_Name",
                schema: "core",
                table: "OwnFieldValues",
                columns: new[] { "VatEntryId", "Name" },
                unique: true,
                filter: "[VatEntryId] IS NOT NULL");

            migrationBuilder.AddCheckConstraint(
                name: "CK_OwnFieldValues_Record",
                schema: "core",
                table: "OwnFieldValues",
                sql: "(CASE WHEN [KpirEntryId] IS NULL THEN 0 ELSE 1 END + CASE WHEN [RevenueEntryId] IS NULL THEN 0 ELSE 1 END + CASE WHEN [AssetId] IS NULL THEN 0 ELSE 1 END + CASE WHEN [ContractorId] IS NULL THEN 0 ELSE 1 END + CASE WHEN [AddressId] IS NULL THEN 0 ELSE 1 END + CASE WHEN [ContactId] IS NULL THEN 0 ELSE 1 END + CASE WHEN [BankAccountId] IS NULL THEN 0 ELSE 1 END + CASE WHEN [ProductId] IS NULL THEN 0 ELSE 1 END + CASE WHEN [ProductGroupId] IS NULL THEN 0 ELSE 1 END + CASE WHEN [DocumentId] IS NULL THEN 0 ELSE 1 END + CASE WHEN [DocumentLineId] IS NULL THEN 0 ELSE 1 END + CASE WHEN [VatEntryId] IS NULL THEN 0 ELSE 1 END + CASE WHEN [InventoryId] IS NULL THEN 0 ELSE 1 END) = 1");

            migrationBuilder.AddCheckConstraint(
                name: "CK_Mappings_Kind",
                schema: "legacy",
                table: "Mappings",
                sql: "[Kind] IN ('DocumentKind', 'AccountingCategory', 'Vat', 'Country', 'OwnField')");

            migrationBuilder.AddCheckConstraint(
                name: "CK_Mappings_OwnField",
                schema: "legacy",
                table: "Mappings",
                sql: "[OwnFieldName] IS NULL OR [Kind] = 'OwnField'");

            migrationBuilder.AddCheckConstraint(
                name: "CK_Mappings_Target",
                schema: "legacy",
                table: "Mappings",
                sql: "([Kind] = 'DocumentKind' AND [DocumentKindId] IS NOT NULL AND [AccountingCategoryId] IS NULL AND [VatCategoryId] IS NULL AND [VatRateId] IS NULL AND [VatRegisterId] IS NULL AND [CountryCode] IS NULL) OR ([Kind] = 'AccountingCategory' AND [DocumentKindId] IS NULL AND [VatCategoryId] IS NULL AND [VatRateId] IS NULL AND [VatRegisterId] IS NULL AND [CountryCode] IS NULL) OR ([Kind] = 'Vat' AND [VatCategoryId] IS NOT NULL AND [DocumentKindId] IS NULL AND [AccountingCategoryId] IS NULL AND [CountryCode] IS NULL) OR ([Kind] = 'Country' AND [CountryCode] IS NOT NULL AND [DocumentKindId] IS NULL AND [AccountingCategoryId] IS NULL AND [VatCategoryId] IS NULL AND [VatRateId] IS NULL AND [VatRegisterId] IS NULL) OR ([Kind] = 'OwnField' AND [DocumentKindId] IS NULL AND [AccountingCategoryId] IS NULL AND [VatCategoryId] IS NULL AND [VatRateId] IS NULL AND [VatRegisterId] IS NULL AND [CountryCode] IS NULL)");

            migrationBuilder.AddForeignKey(
                name: "FK_OwnFieldValues_ContractorAddresses_AddressId",
                schema: "core",
                table: "OwnFieldValues",
                column: "AddressId",
                principalSchema: "core",
                principalTable: "ContractorAddresses",
                principalColumn: "Id",
                onDelete: ReferentialAction.Cascade);

            migrationBuilder.AddForeignKey(
                name: "FK_OwnFieldValues_ContractorBankAccounts_BankAccountId",
                schema: "core",
                table: "OwnFieldValues",
                column: "BankAccountId",
                principalSchema: "core",
                principalTable: "ContractorBankAccounts",
                principalColumn: "Id",
                onDelete: ReferentialAction.Cascade);

            migrationBuilder.AddForeignKey(
                name: "FK_OwnFieldValues_ContractorContacts_ContactId",
                schema: "core",
                table: "OwnFieldValues",
                column: "ContactId",
                principalSchema: "core",
                principalTable: "ContractorContacts",
                principalColumn: "Id",
                onDelete: ReferentialAction.Cascade);

            migrationBuilder.AddForeignKey(
                name: "FK_OwnFieldValues_DocumentLines_DocumentLineId",
                schema: "core",
                table: "OwnFieldValues",
                column: "DocumentLineId",
                principalSchema: "doc",
                principalTable: "DocumentLines",
                principalColumn: "Id",
                onDelete: ReferentialAction.Cascade);

            migrationBuilder.AddForeignKey(
                name: "FK_OwnFieldValues_Documents_DocumentId",
                schema: "core",
                table: "OwnFieldValues",
                column: "DocumentId",
                principalSchema: "doc",
                principalTable: "Documents",
                principalColumn: "Id",
                onDelete: ReferentialAction.Cascade);

            migrationBuilder.AddForeignKey(
                name: "FK_OwnFieldValues_KpirInventories_InventoryId",
                schema: "core",
                table: "OwnFieldValues",
                column: "InventoryId",
                principalSchema: "doc",
                principalTable: "KpirInventories",
                principalColumn: "Id",
                onDelete: ReferentialAction.Cascade);

            migrationBuilder.AddForeignKey(
                name: "FK_OwnFieldValues_ProductGroups_ProductGroupId",
                schema: "core",
                table: "OwnFieldValues",
                column: "ProductGroupId",
                principalSchema: "core",
                principalTable: "ProductGroups",
                principalColumn: "Id",
                onDelete: ReferentialAction.Cascade);

            migrationBuilder.AddForeignKey(
                name: "FK_OwnFieldValues_Products_ProductId",
                schema: "core",
                table: "OwnFieldValues",
                column: "ProductId",
                principalSchema: "core",
                principalTable: "Products",
                principalColumn: "Id",
                onDelete: ReferentialAction.Cascade);

            migrationBuilder.AddForeignKey(
                name: "FK_OwnFieldValues_VatRegisterEntries_VatEntryId",
                schema: "core",
                table: "OwnFieldValues",
                column: "VatEntryId",
                principalSchema: "doc",
                principalTable: "VatRegisterEntries",
                principalColumn: "Id",
                onDelete: ReferentialAction.Cascade);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropForeignKey(
                name: "FK_OwnFieldValues_ContractorAddresses_AddressId",
                schema: "core",
                table: "OwnFieldValues");

            migrationBuilder.DropForeignKey(
                name: "FK_OwnFieldValues_ContractorBankAccounts_BankAccountId",
                schema: "core",
                table: "OwnFieldValues");

            migrationBuilder.DropForeignKey(
                name: "FK_OwnFieldValues_ContractorContacts_ContactId",
                schema: "core",
                table: "OwnFieldValues");

            migrationBuilder.DropForeignKey(
                name: "FK_OwnFieldValues_DocumentLines_DocumentLineId",
                schema: "core",
                table: "OwnFieldValues");

            migrationBuilder.DropForeignKey(
                name: "FK_OwnFieldValues_Documents_DocumentId",
                schema: "core",
                table: "OwnFieldValues");

            migrationBuilder.DropForeignKey(
                name: "FK_OwnFieldValues_KpirInventories_InventoryId",
                schema: "core",
                table: "OwnFieldValues");

            migrationBuilder.DropForeignKey(
                name: "FK_OwnFieldValues_ProductGroups_ProductGroupId",
                schema: "core",
                table: "OwnFieldValues");

            migrationBuilder.DropForeignKey(
                name: "FK_OwnFieldValues_Products_ProductId",
                schema: "core",
                table: "OwnFieldValues");

            migrationBuilder.DropForeignKey(
                name: "FK_OwnFieldValues_VatRegisterEntries_VatEntryId",
                schema: "core",
                table: "OwnFieldValues");

            migrationBuilder.DropIndex(
                name: "IX_OwnFieldValues_AddressId_Name",
                schema: "core",
                table: "OwnFieldValues");

            migrationBuilder.DropIndex(
                name: "IX_OwnFieldValues_BankAccountId_Name",
                schema: "core",
                table: "OwnFieldValues");

            migrationBuilder.DropIndex(
                name: "IX_OwnFieldValues_ContactId_Name",
                schema: "core",
                table: "OwnFieldValues");

            migrationBuilder.DropIndex(
                name: "IX_OwnFieldValues_DocumentId_Name",
                schema: "core",
                table: "OwnFieldValues");

            migrationBuilder.DropIndex(
                name: "IX_OwnFieldValues_DocumentLineId_Name",
                schema: "core",
                table: "OwnFieldValues");

            migrationBuilder.DropIndex(
                name: "IX_OwnFieldValues_InventoryId_Name",
                schema: "core",
                table: "OwnFieldValues");

            migrationBuilder.DropIndex(
                name: "IX_OwnFieldValues_ProductGroupId_Name",
                schema: "core",
                table: "OwnFieldValues");

            migrationBuilder.DropIndex(
                name: "IX_OwnFieldValues_ProductId_Name",
                schema: "core",
                table: "OwnFieldValues");

            migrationBuilder.DropIndex(
                name: "IX_OwnFieldValues_VatEntryId_Name",
                schema: "core",
                table: "OwnFieldValues");

            migrationBuilder.DropCheckConstraint(
                name: "CK_OwnFieldValues_Record",
                schema: "core",
                table: "OwnFieldValues");

            migrationBuilder.DropCheckConstraint(
                name: "CK_Mappings_Kind",
                schema: "legacy",
                table: "Mappings");

            migrationBuilder.DropCheckConstraint(
                name: "CK_Mappings_OwnField",
                schema: "legacy",
                table: "Mappings");

            migrationBuilder.DropCheckConstraint(
                name: "CK_Mappings_Target",
                schema: "legacy",
                table: "Mappings");

            migrationBuilder.DropColumn(
                name: "AddressId",
                schema: "core",
                table: "OwnFieldValues");

            migrationBuilder.DropColumn(
                name: "BankAccountId",
                schema: "core",
                table: "OwnFieldValues");

            migrationBuilder.DropColumn(
                name: "ContactId",
                schema: "core",
                table: "OwnFieldValues");

            migrationBuilder.DropColumn(
                name: "DocumentId",
                schema: "core",
                table: "OwnFieldValues");

            migrationBuilder.DropColumn(
                name: "DocumentLineId",
                schema: "core",
                table: "OwnFieldValues");

            migrationBuilder.DropColumn(
                name: "InventoryId",
                schema: "core",
                table: "OwnFieldValues");

            migrationBuilder.DropColumn(
                name: "ProductGroupId",
                schema: "core",
                table: "OwnFieldValues");

            migrationBuilder.DropColumn(
                name: "ProductId",
                schema: "core",
                table: "OwnFieldValues");

            migrationBuilder.DropColumn(
                name: "VatEntryId",
                schema: "core",
                table: "OwnFieldValues");

            migrationBuilder.DropColumn(
                name: "OwnFieldName",
                schema: "legacy",
                table: "Mappings");

            migrationBuilder.AddCheckConstraint(
                name: "CK_OwnFieldValues_Record",
                schema: "core",
                table: "OwnFieldValues",
                sql: "(CASE WHEN [KpirEntryId] IS NULL THEN 0 ELSE 1 END + CASE WHEN [RevenueEntryId] IS NULL THEN 0 ELSE 1 END + CASE WHEN [AssetId] IS NULL THEN 0 ELSE 1 END + CASE WHEN [ContractorId] IS NULL THEN 0 ELSE 1 END) = 1");

            migrationBuilder.AddCheckConstraint(
                name: "CK_Mappings_Kind",
                schema: "legacy",
                table: "Mappings",
                sql: "[Kind] IN ('DocumentKind', 'AccountingCategory', 'Vat', 'Country')");

            migrationBuilder.AddCheckConstraint(
                name: "CK_Mappings_Target",
                schema: "legacy",
                table: "Mappings",
                sql: "([Kind] = 'DocumentKind' AND [DocumentKindId] IS NOT NULL AND [AccountingCategoryId] IS NULL AND [VatCategoryId] IS NULL AND [VatRateId] IS NULL AND [VatRegisterId] IS NULL AND [CountryCode] IS NULL) OR ([Kind] = 'AccountingCategory' AND [DocumentKindId] IS NULL AND [VatCategoryId] IS NULL AND [VatRateId] IS NULL AND [VatRegisterId] IS NULL AND [CountryCode] IS NULL) OR ([Kind] = 'Vat' AND [VatCategoryId] IS NOT NULL AND [DocumentKindId] IS NULL AND [AccountingCategoryId] IS NULL AND [CountryCode] IS NULL) OR ([Kind] = 'Country' AND [CountryCode] IS NOT NULL AND [DocumentKindId] IS NULL AND [AccountingCategoryId] IS NULL AND [VatCategoryId] IS NULL AND [VatRateId] IS NULL AND [VatRegisterId] IS NULL)");
        }
    }
}
