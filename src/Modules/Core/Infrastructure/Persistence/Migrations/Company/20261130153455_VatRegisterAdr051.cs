using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Vatowiec.Core.Infrastructure.Persistence.Migrations.Company
{
    /// <inheritdoc />
    public partial class VatRegisterAdr051 : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.CreateTable(
                name: "VatRegisterImports",
                schema: "doc",
                columns: table => new
                {
                    Id = table.Column<int>(type: "int", nullable: false)
                        .Annotation("SqlServer:Identity", "1, 1"),
                    Period = table.Column<int>(type: "int", nullable: false),
                    FormCode = table.Column<string>(type: "varchar(32)", nullable: false, collation: "Latin1_General_100_BIN2"),
                    FormVariant = table.Column<string>(type: "varchar(16)", nullable: true, collation: "Latin1_General_100_BIN2"),
                    Purpose = table.Column<byte>(type: "tinyint", nullable: true),
                    FileName = table.Column<string>(type: "nvarchar(260)", maxLength: 260, nullable: true),
                    FileHash = table.Column<string>(type: "char(64)", nullable: false, collation: "Latin1_General_100_BIN2"),
                    SystemName = table.Column<string>(type: "nvarchar(256)", maxLength: 256, nullable: true),
                    FileCreatedAt = table.Column<DateTimeOffset>(type: "datetimeoffset(7)", nullable: true),
                    ActorId = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    ActorIssuerId = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    ActorName = table.Column<string>(type: "nvarchar(256)", maxLength: 256, nullable: false),
                    SaleRows = table.Column<int>(type: "int", nullable: false),
                    PurchaseRows = table.Column<int>(type: "int", nullable: false),
                    DocumentsCreated = table.Column<int>(type: "int", nullable: false),
                    ContractorsCreated = table.Column<int>(type: "int", nullable: false),
                    EnrichFromGus = table.Column<bool>(type: "bit", nullable: false),
                    ReplacedByImportId = table.Column<int>(type: "int", nullable: true),
                    CreatedAtUtc = table.Column<DateTimeOffset>(type: "datetimeoffset(7)", nullable: false),
                    UpdatedAtUtc = table.Column<DateTimeOffset>(type: "datetimeoffset(7)", nullable: false),
                    RowVersion = table.Column<byte[]>(type: "rowversion", rowVersion: true, nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_VatRegisterImports", x => x.Id);
                    table.CheckConstraint("CK_VatRegisterImports_Actor", "[ActorId] <> '00000000-0000-0000-0000-000000000000' AND [ActorIssuerId] <> '00000000-0000-0000-0000-000000000000'");
                    table.CheckConstraint("CK_VatRegisterImports_FileHash", "LEN([FileHash]) = 64");
                    table.CheckConstraint("CK_VatRegisterImports_FormCode", "LEN(LTRIM(RTRIM([FormCode]))) > 0");
                    table.CheckConstraint("CK_VatRegisterImports_Period", "[Period] BETWEEN 200001 AND 999912 AND [Period] % 100 BETWEEN 1 AND 12");
                    table.CheckConstraint("CK_VatRegisterImports_Replaced", "[ReplacedByImportId] IS NULL OR [ReplacedByImportId] <> [Id]");
                    table.ForeignKey(
                        name: "FK_VatRegisterImports_VatRegisterImports_ReplacedByImportId",
                        column: x => x.ReplacedByImportId,
                        principalSchema: "doc",
                        principalTable: "VatRegisterImports",
                        principalColumn: "Id");
                });

            migrationBuilder.CreateTable(
                name: "VatRegisterEntries",
                schema: "doc",
                columns: table => new
                {
                    Id = table.Column<int>(type: "int", nullable: false)
                        .Annotation("SqlServer:Identity", "1, 1"),
                    DocumentId = table.Column<int>(type: "int", nullable: false),
                    Register = table.Column<string>(type: "varchar(16)", nullable: false, collation: "Latin1_General_100_BIN2"),
                    Period = table.Column<int>(type: "int", nullable: false),
                    ImportId = table.Column<int>(type: "int", nullable: true),
                    LineNumber = table.Column<int>(type: "int", nullable: true),
                    PaymentDueDate = table.Column<DateOnly>(type: "date", nullable: true),
                    PaidDate = table.Column<DateOnly>(type: "date", nullable: true),
                    CreatedAtUtc = table.Column<DateTimeOffset>(type: "datetimeoffset(7)", nullable: false),
                    UpdatedAtUtc = table.Column<DateTimeOffset>(type: "datetimeoffset(7)", nullable: false),
                    RowVersion = table.Column<byte[]>(type: "rowversion", rowVersion: true, nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_VatRegisterEntries", x => x.Id);
                    table.CheckConstraint("CK_VatRegisterEntries_Period", "[Period] BETWEEN 200001 AND 999912 AND [Period] % 100 BETWEEN 1 AND 12");
                    table.CheckConstraint("CK_VatRegisterEntries_Register", "[Register] IN ('Sale','Purchase')");
                    table.ForeignKey(
                        name: "FK_VatRegisterEntries_Documents_DocumentId",
                        column: x => x.DocumentId,
                        principalSchema: "doc",
                        principalTable: "Documents",
                        principalColumn: "Id");
                    table.ForeignKey(
                        name: "FK_VatRegisterEntries_VatRegisterImports_ImportId",
                        column: x => x.ImportId,
                        principalSchema: "doc",
                        principalTable: "VatRegisterImports",
                        principalColumn: "Id");
                });

            migrationBuilder.CreateTable(
                name: "VatRegisterImportContractors",
                schema: "doc",
                columns: table => new
                {
                    Id = table.Column<int>(type: "int", nullable: false)
                        .Annotation("SqlServer:Identity", "1, 1"),
                    ImportId = table.Column<int>(type: "int", nullable: false),
                    ContractorId = table.Column<int>(type: "int", nullable: false),
                    GusStatus = table.Column<string>(type: "varchar(16)", nullable: false, collation: "Latin1_General_100_BIN2"),
                    CheckedAtUtc = table.Column<DateTimeOffset>(type: "datetimeoffset(7)", nullable: true),
                    RowVersion = table.Column<byte[]>(type: "rowversion", rowVersion: true, nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_VatRegisterImportContractors", x => x.Id);
                    table.CheckConstraint("CK_VatRegisterImportContractors_GusStatus", "[GusStatus] IN ('Pending','Done','NotFound','Failed','Skipped')");
                    table.ForeignKey(
                        name: "FK_VatRegisterImportContractors_Contractors_ContractorId",
                        column: x => x.ContractorId,
                        principalSchema: "core",
                        principalTable: "Contractors",
                        principalColumn: "Id");
                    table.ForeignKey(
                        name: "FK_VatRegisterImportContractors_VatRegisterImports_ImportId",
                        column: x => x.ImportId,
                        principalSchema: "doc",
                        principalTable: "VatRegisterImports",
                        principalColumn: "Id");
                });

            migrationBuilder.CreateTable(
                name: "VatRegisterAmounts",
                schema: "doc",
                columns: table => new
                {
                    Id = table.Column<int>(type: "int", nullable: false)
                        .Annotation("SqlServer:Identity", "1, 1"),
                    EntryId = table.Column<int>(type: "int", nullable: false),
                    Field = table.Column<string>(type: "varchar(16)", nullable: false, collation: "Latin1_General_100_BIN2"),
                    Amount = table.Column<decimal>(type: "decimal(18,2)", precision: 18, scale: 2, nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_VatRegisterAmounts", x => x.Id);
                    table.CheckConstraint("CK_VatRegisterAmounts_Field", "LEN(LTRIM(RTRIM([Field]))) > 0");
                    table.ForeignKey(
                        name: "FK_VatRegisterAmounts_VatRegisterEntries_EntryId",
                        column: x => x.EntryId,
                        principalSchema: "doc",
                        principalTable: "VatRegisterEntries",
                        principalColumn: "Id");
                });

            migrationBuilder.CreateTable(
                name: "VatRegisterMarkers",
                schema: "doc",
                columns: table => new
                {
                    Id = table.Column<int>(type: "int", nullable: false)
                        .Annotation("SqlServer:Identity", "1, 1"),
                    EntryId = table.Column<int>(type: "int", nullable: false),
                    Code = table.Column<string>(type: "varchar(32)", nullable: false, collation: "Latin1_General_100_BIN2")
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_VatRegisterMarkers", x => x.Id);
                    table.CheckConstraint("CK_VatRegisterMarkers_Code", "LEN(LTRIM(RTRIM([Code]))) > 0");
                    table.ForeignKey(
                        name: "FK_VatRegisterMarkers_VatRegisterEntries_EntryId",
                        column: x => x.EntryId,
                        principalSchema: "doc",
                        principalTable: "VatRegisterEntries",
                        principalColumn: "Id");
                });

            migrationBuilder.CreateIndex(
                name: "IX_VatRegisterAmounts_EntryId_Field",
                schema: "doc",
                table: "VatRegisterAmounts",
                columns: new[] { "EntryId", "Field" },
                unique: true);

            migrationBuilder.CreateIndex(
                name: "IX_VatRegisterEntries_DocumentId",
                schema: "doc",
                table: "VatRegisterEntries",
                column: "DocumentId");

            migrationBuilder.CreateIndex(
                name: "IX_VatRegisterEntries_ImportId",
                schema: "doc",
                table: "VatRegisterEntries",
                column: "ImportId");

            migrationBuilder.CreateIndex(
                name: "IX_VatRegisterEntries_Period_Register_LineNumber",
                schema: "doc",
                table: "VatRegisterEntries",
                columns: new[] { "Period", "Register", "LineNumber" });

            migrationBuilder.CreateIndex(
                name: "IX_VatRegisterImportContractors_ContractorId",
                schema: "doc",
                table: "VatRegisterImportContractors",
                column: "ContractorId");

            migrationBuilder.CreateIndex(
                name: "IX_VatRegisterImportContractors_GusStatus",
                schema: "doc",
                table: "VatRegisterImportContractors",
                column: "GusStatus",
                filter: "[GusStatus] = 'Pending'");

            migrationBuilder.CreateIndex(
                name: "IX_VatRegisterImportContractors_ImportId_ContractorId",
                schema: "doc",
                table: "VatRegisterImportContractors",
                columns: new[] { "ImportId", "ContractorId" },
                unique: true);

            migrationBuilder.CreateIndex(
                name: "IX_VatRegisterImports_Period_Id",
                schema: "doc",
                table: "VatRegisterImports",
                columns: new[] { "Period", "Id" },
                descending: new[] { false, true });

            migrationBuilder.CreateIndex(
                name: "IX_VatRegisterImports_ReplacedByImportId",
                schema: "doc",
                table: "VatRegisterImports",
                column: "ReplacedByImportId");

            migrationBuilder.CreateIndex(
                name: "IX_VatRegisterMarkers_EntryId_Code",
                schema: "doc",
                table: "VatRegisterMarkers",
                columns: new[] { "EntryId", "Code" },
                unique: true);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropTable(
                name: "VatRegisterAmounts",
                schema: "doc");

            migrationBuilder.DropTable(
                name: "VatRegisterImportContractors",
                schema: "doc");

            migrationBuilder.DropTable(
                name: "VatRegisterMarkers",
                schema: "doc");

            migrationBuilder.DropTable(
                name: "VatRegisterEntries",
                schema: "doc");

            migrationBuilder.DropTable(
                name: "VatRegisterImports",
                schema: "doc");
        }
    }
}
