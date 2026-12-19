using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Vatowiec.Core.Infrastructure.Persistence.Migrations.Company
{
    /// <inheritdoc />
    public partial class LegacyDocumentsAdr080 : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropCheckConstraint(
                name: "CK_VatRegisterEntries_Exclusion",
                schema: "doc",
                table: "VatRegisterEntries");

            migrationBuilder.AddColumn<short>(
                name: "StartYear",
                schema: "legacy",
                table: "ImportBatches",
                type: "smallint",
                nullable: true);

            migrationBuilder.CreateTable(
                name: "DocumentDecisions",
                schema: "legacy",
                columns: table => new
                {
                    Id = table.Column<int>(type: "int", nullable: false)
                        .Annotation("SqlServer:Identity", "1, 1"),
                    SourceKey = table.Column<string>(type: "nvarchar(64)", maxLength: 64, nullable: false, collation: "Latin1_General_100_BIN2"),
                    Action = table.Column<string>(type: "varchar(16)", nullable: false, collation: "Latin1_General_100_BIN2"),
                    DocumentId = table.Column<int>(type: "int", nullable: true),
                    CreatedAtUtc = table.Column<DateTimeOffset>(type: "datetimeoffset(7)", nullable: false),
                    UpdatedAtUtc = table.Column<DateTimeOffset>(type: "datetimeoffset(7)", nullable: false),
                    RowVersion = table.Column<byte[]>(type: "rowversion", rowVersion: true, nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_DocumentDecisions", x => x.Id);
                    table.CheckConstraint("CK_DocumentDecisions_Action", "([Action] IN ('Create', 'Replace', 'Keep') AND [DocumentId] IS NULL) OR ([Action] = 'Link' AND [DocumentId] IS NOT NULL)");
                });

            migrationBuilder.CreateTable(
                name: "VatSettlements",
                schema: "legacy",
                columns: table => new
                {
                    Id = table.Column<int>(type: "int", nullable: false)
                        .Annotation("SqlServer:Identity", "1, 1"),
                    Period = table.Column<int>(type: "int", nullable: false),
                    IsQuarterly = table.Column<bool>(type: "bit", nullable: false),
                    OutputTax = table.Column<decimal>(type: "decimal(18,2)", precision: 18, scale: 2, nullable: false),
                    InputTax = table.Column<decimal>(type: "decimal(18,2)", precision: 18, scale: 2, nullable: false),
                    CarryForward = table.Column<decimal>(type: "decimal(18,2)", precision: 18, scale: 2, nullable: false),
                    ImportBatchId = table.Column<int>(type: "int", nullable: false),
                    CreatedAtUtc = table.Column<DateTimeOffset>(type: "datetimeoffset(7)", nullable: false),
                    UpdatedAtUtc = table.Column<DateTimeOffset>(type: "datetimeoffset(7)", nullable: false),
                    RowVersion = table.Column<byte[]>(type: "rowversion", rowVersion: true, nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_VatSettlements", x => x.Id);
                    table.CheckConstraint("CK_VatSettlements_Period", "[Period] BETWEEN 199001 AND 210012 AND [Period] % 100 BETWEEN 1 AND 12 AND ([IsQuarterly] = 0 OR [Period] % 100 IN (3, 6, 9, 12))");
                    table.ForeignKey(
                        name: "FK_VatSettlements_ImportBatches_ImportBatchId",
                        column: x => x.ImportBatchId,
                        principalSchema: "legacy",
                        principalTable: "ImportBatches",
                        principalColumn: "Id");
                });

            migrationBuilder.AddCheckConstraint(
                name: "CK_VatRegisterEntries_Exclusion",
                schema: "doc",
                table: "VatRegisterEntries",
                sql: "([ExportToJpk] = 1 AND [ExclusionReason] IS NULL) OR ([ExportToJpk] = 0 AND [ExclusionReason] IN ('NoDeduction','OutsideJpk','Manual','Archive'))");

            migrationBuilder.AddCheckConstraint(
                name: "CK_ImportBatches_StartYear",
                schema: "legacy",
                table: "ImportBatches",
                sql: "[StartYear] IS NULL OR [StartYear] BETWEEN 1990 AND 2100");

            migrationBuilder.CreateIndex(
                name: "IX_DocumentDecisions_SourceKey",
                schema: "legacy",
                table: "DocumentDecisions",
                column: "SourceKey",
                unique: true);

            migrationBuilder.CreateIndex(
                name: "IX_VatSettlements_ImportBatchId",
                schema: "legacy",
                table: "VatSettlements",
                column: "ImportBatchId");

            migrationBuilder.CreateIndex(
                name: "IX_VatSettlements_Period_IsQuarterly",
                schema: "legacy",
                table: "VatSettlements",
                columns: new[] { "Period", "IsQuarterly" },
                unique: true);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropTable(
                name: "DocumentDecisions",
                schema: "legacy");

            migrationBuilder.DropTable(
                name: "VatSettlements",
                schema: "legacy");

            migrationBuilder.DropCheckConstraint(
                name: "CK_VatRegisterEntries_Exclusion",
                schema: "doc",
                table: "VatRegisterEntries");

            migrationBuilder.DropCheckConstraint(
                name: "CK_ImportBatches_StartYear",
                schema: "legacy",
                table: "ImportBatches");

            migrationBuilder.DropColumn(
                name: "StartYear",
                schema: "legacy",
                table: "ImportBatches");

            migrationBuilder.AddCheckConstraint(
                name: "CK_VatRegisterEntries_Exclusion",
                schema: "doc",
                table: "VatRegisterEntries",
                sql: "([ExportToJpk] = 1 AND [ExclusionReason] IS NULL) OR ([ExportToJpk] = 0 AND [ExclusionReason] IN ('NoDeduction','OutsideJpk','Manual'))");
        }
    }
}
