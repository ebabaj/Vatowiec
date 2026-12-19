using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Vatowiec.Core.Infrastructure.Persistence.Migrations.Company
{
    /// <inheritdoc />
    public partial class LegacyMappingsAdr080 : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.CreateTable(
                name: "ContractorDecisions",
                schema: "legacy",
                columns: table => new
                {
                    Id = table.Column<int>(type: "int", nullable: false)
                        .Annotation("SqlServer:Identity", "1, 1"),
                    SourceKey = table.Column<string>(type: "nvarchar(64)", maxLength: 64, nullable: false, collation: "Latin1_General_100_BIN2"),
                    Action = table.Column<string>(type: "varchar(16)", nullable: false, collation: "Latin1_General_100_BIN2"),
                    ContractorId = table.Column<int>(type: "int", nullable: true),
                    SameAsKey = table.Column<string>(type: "nvarchar(64)", maxLength: 64, nullable: true, collation: "Latin1_General_100_BIN2"),
                    Code = table.Column<string>(type: "nvarchar(64)", maxLength: 64, nullable: true),
                    CreatedAtUtc = table.Column<DateTimeOffset>(type: "datetimeoffset(7)", nullable: false),
                    UpdatedAtUtc = table.Column<DateTimeOffset>(type: "datetimeoffset(7)", nullable: false),
                    RowVersion = table.Column<byte[]>(type: "rowversion", rowVersion: true, nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_ContractorDecisions", x => x.Id);
                    table.CheckConstraint("CK_ContractorDecisions_Action", "([Action] = 'Create' AND [ContractorId] IS NULL AND [SameAsKey] IS NULL) OR ([Action] = 'Link' AND [ContractorId] IS NOT NULL AND [SameAsKey] IS NULL) OR ([Action] = 'SameAs' AND [ContractorId] IS NULL AND [SameAsKey] IS NOT NULL AND [SameAsKey] <> [SourceKey])");
                    table.ForeignKey(
                        name: "FK_ContractorDecisions_Contractors_ContractorId",
                        column: x => x.ContractorId,
                        principalSchema: "core",
                        principalTable: "Contractors",
                        principalColumn: "Id");
                });

            migrationBuilder.CreateTable(
                name: "Mappings",
                schema: "legacy",
                columns: table => new
                {
                    Id = table.Column<int>(type: "int", nullable: false)
                        .Annotation("SqlServer:Identity", "1, 1"),
                    Kind = table.Column<string>(type: "varchar(32)", nullable: false, collation: "Latin1_General_100_BIN2"),
                    SourceKey = table.Column<string>(type: "nvarchar(100)", maxLength: 100, nullable: false, collation: "Latin1_General_100_BIN2"),
                    DocumentKindId = table.Column<int>(type: "int", nullable: true),
                    AccountingCategoryId = table.Column<int>(type: "int", nullable: true),
                    VatCategoryId = table.Column<int>(type: "int", nullable: true),
                    VatRateId = table.Column<int>(type: "int", nullable: true),
                    VatRegisterId = table.Column<int>(type: "int", nullable: true),
                    CountryCode = table.Column<string>(type: "char(2)", nullable: true, collation: "Latin1_General_100_BIN2"),
                    CreatedAtUtc = table.Column<DateTimeOffset>(type: "datetimeoffset(7)", nullable: false),
                    UpdatedAtUtc = table.Column<DateTimeOffset>(type: "datetimeoffset(7)", nullable: false),
                    RowVersion = table.Column<byte[]>(type: "rowversion", rowVersion: true, nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_Mappings", x => x.Id);
                    table.CheckConstraint("CK_Mappings_CountryCode", "[CountryCode] IS NULL OR [CountryCode] LIKE '[A-Z][A-Z]'");
                    table.CheckConstraint("CK_Mappings_Kind", "[Kind] IN ('DocumentKind', 'AccountingCategory', 'Vat', 'Country')");
                    table.CheckConstraint("CK_Mappings_Target", "([Kind] = 'DocumentKind' AND [DocumentKindId] IS NOT NULL AND [AccountingCategoryId] IS NULL AND [VatCategoryId] IS NULL AND [VatRateId] IS NULL AND [VatRegisterId] IS NULL AND [CountryCode] IS NULL) OR ([Kind] = 'AccountingCategory' AND [DocumentKindId] IS NULL AND [VatCategoryId] IS NULL AND [VatRateId] IS NULL AND [VatRegisterId] IS NULL AND [CountryCode] IS NULL) OR ([Kind] = 'Vat' AND [VatCategoryId] IS NOT NULL AND [DocumentKindId] IS NULL AND [AccountingCategoryId] IS NULL AND [CountryCode] IS NULL) OR ([Kind] = 'Country' AND [CountryCode] IS NOT NULL AND [DocumentKindId] IS NULL AND [AccountingCategoryId] IS NULL AND [VatCategoryId] IS NULL AND [VatRateId] IS NULL AND [VatRegisterId] IS NULL)");
                    table.ForeignKey(
                        name: "FK_Mappings_AccountingCategories_AccountingCategoryId",
                        column: x => x.AccountingCategoryId,
                        principalSchema: "ref",
                        principalTable: "AccountingCategories",
                        principalColumn: "Id");
                    table.ForeignKey(
                        name: "FK_Mappings_DocumentKinds_DocumentKindId",
                        column: x => x.DocumentKindId,
                        principalSchema: "doc",
                        principalTable: "DocumentKinds",
                        principalColumn: "Id");
                    table.ForeignKey(
                        name: "FK_Mappings_VatCategories_VatCategoryId",
                        column: x => x.VatCategoryId,
                        principalSchema: "ref",
                        principalTable: "VatCategories",
                        principalColumn: "Id");
                    table.ForeignKey(
                        name: "FK_Mappings_VatRates_VatRateId",
                        column: x => x.VatRateId,
                        principalSchema: "ref",
                        principalTable: "VatRates",
                        principalColumn: "Id");
                    table.ForeignKey(
                        name: "FK_Mappings_VatRegisters_VatRegisterId",
                        column: x => x.VatRegisterId,
                        principalSchema: "ref",
                        principalTable: "VatRegisters",
                        principalColumn: "Id");
                });

            migrationBuilder.CreateTable(
                name: "RecordLinks",
                schema: "legacy",
                columns: table => new
                {
                    Id = table.Column<int>(type: "int", nullable: false)
                        .Annotation("SqlServer:Identity", "1, 1"),
                    SourceTable = table.Column<string>(type: "varchar(16)", nullable: false, collation: "Latin1_General_100_BIN2"),
                    SourceKey = table.Column<string>(type: "nvarchar(64)", maxLength: 64, nullable: false, collation: "Latin1_General_100_BIN2"),
                    SourceHash = table.Column<byte[]>(type: "binary(32)", nullable: false),
                    TargetType = table.Column<string>(type: "varchar(32)", nullable: false, collation: "Latin1_General_100_BIN2"),
                    TargetId = table.Column<int>(type: "int", nullable: false),
                    IsCreated = table.Column<bool>(type: "bit", nullable: false),
                    ImportBatchId = table.Column<int>(type: "int", nullable: false),
                    CreatedAtUtc = table.Column<DateTimeOffset>(type: "datetimeoffset(7)", nullable: false),
                    UpdatedAtUtc = table.Column<DateTimeOffset>(type: "datetimeoffset(7)", nullable: false),
                    RowVersion = table.Column<byte[]>(type: "rowversion", rowVersion: true, nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_RecordLinks", x => x.Id);
                    table.CheckConstraint("CK_RecordLinks_SourceKey", "LEN(LTRIM(RTRIM([SourceKey]))) > 0");
                    table.ForeignKey(
                        name: "FK_RecordLinks_ImportBatches_ImportBatchId",
                        column: x => x.ImportBatchId,
                        principalSchema: "legacy",
                        principalTable: "ImportBatches",
                        principalColumn: "Id");
                });

            migrationBuilder.CreateIndex(
                name: "IX_ContractorDecisions_ContractorId",
                schema: "legacy",
                table: "ContractorDecisions",
                column: "ContractorId");

            migrationBuilder.CreateIndex(
                name: "IX_ContractorDecisions_SourceKey",
                schema: "legacy",
                table: "ContractorDecisions",
                column: "SourceKey",
                unique: true);

            migrationBuilder.CreateIndex(
                name: "IX_Mappings_AccountingCategoryId",
                schema: "legacy",
                table: "Mappings",
                column: "AccountingCategoryId");

            migrationBuilder.CreateIndex(
                name: "IX_Mappings_DocumentKindId",
                schema: "legacy",
                table: "Mappings",
                column: "DocumentKindId");

            migrationBuilder.CreateIndex(
                name: "IX_Mappings_Kind_SourceKey",
                schema: "legacy",
                table: "Mappings",
                columns: new[] { "Kind", "SourceKey" },
                unique: true);

            migrationBuilder.CreateIndex(
                name: "IX_Mappings_VatCategoryId",
                schema: "legacy",
                table: "Mappings",
                column: "VatCategoryId");

            migrationBuilder.CreateIndex(
                name: "IX_Mappings_VatRateId",
                schema: "legacy",
                table: "Mappings",
                column: "VatRateId");

            migrationBuilder.CreateIndex(
                name: "IX_Mappings_VatRegisterId",
                schema: "legacy",
                table: "Mappings",
                column: "VatRegisterId");

            migrationBuilder.CreateIndex(
                name: "IX_RecordLinks_ImportBatchId",
                schema: "legacy",
                table: "RecordLinks",
                column: "ImportBatchId");

            migrationBuilder.CreateIndex(
                name: "IX_RecordLinks_SourceTable_SourceKey",
                schema: "legacy",
                table: "RecordLinks",
                columns: new[] { "SourceTable", "SourceKey" },
                unique: true);

            migrationBuilder.CreateIndex(
                name: "IX_RecordLinks_TargetType_TargetId",
                schema: "legacy",
                table: "RecordLinks",
                columns: new[] { "TargetType", "TargetId" });
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropTable(
                name: "ContractorDecisions",
                schema: "legacy");

            migrationBuilder.DropTable(
                name: "Mappings",
                schema: "legacy");

            migrationBuilder.DropTable(
                name: "RecordLinks",
                schema: "legacy");
        }
    }
}
