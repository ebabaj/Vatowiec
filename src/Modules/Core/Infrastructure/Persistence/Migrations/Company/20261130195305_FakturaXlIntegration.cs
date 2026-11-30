using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Vatowiec.Core.Infrastructure.Persistence.Migrations.Company
{
    /// <inheritdoc />
    public partial class FakturaXlIntegration : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.CreateTable(
                name: "FakturaXlConfiguration",
                schema: "security",
                columns: table => new
                {
                    SingletonKey = table.Column<int>(type: "int", nullable: false),
                    ProtectedApiToken = table.Column<string>(type: "nvarchar(max)", nullable: true),
                    RowVersion = table.Column<byte[]>(type: "rowversion", rowVersion: true, nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_FakturaXlConfiguration", x => x.SingletonKey);
                    table.CheckConstraint("CK_FakturaXl_Singleton", "[SingletonKey] = 1");
                });

            migrationBuilder.CreateTable(
                name: "FakturaXlDocuments",
                schema: "doc",
                columns: table => new
                {
                    Id = table.Column<int>(type: "int", nullable: false)
                        .Annotation("SqlServer:Identity", "1, 1"),
                    DocumentId = table.Column<int>(type: "int", nullable: false),
                    ExternalId = table.Column<long>(type: "bigint", nullable: false),
                    IsCost = table.Column<bool>(type: "bit", nullable: false),
                    ContentHash = table.Column<string>(type: "char(64)", nullable: false, collation: "Latin1_General_100_BIN2"),
                    ImportId = table.Column<int>(type: "int", nullable: true),
                    CreatedAtUtc = table.Column<DateTimeOffset>(type: "datetimeoffset(7)", nullable: false),
                    UpdatedAtUtc = table.Column<DateTimeOffset>(type: "datetimeoffset(7)", nullable: false),
                    RowVersion = table.Column<byte[]>(type: "rowversion", rowVersion: true, nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_FakturaXlDocuments", x => x.Id);
                    table.CheckConstraint("CK_FakturaXlDocuments_Hash", "LEN([ContentHash]) = 64");
                    table.ForeignKey(
                        name: "FK_FakturaXlDocuments_Documents_DocumentId",
                        column: x => x.DocumentId,
                        principalSchema: "doc",
                        principalTable: "Documents",
                        principalColumn: "Id");
                    table.ForeignKey(
                        name: "FK_FakturaXlDocuments_VatRegisterImports_ImportId",
                        column: x => x.ImportId,
                        principalSchema: "doc",
                        principalTable: "VatRegisterImports",
                        principalColumn: "Id");
                });

            migrationBuilder.CreateTable(
                name: "FakturaXlFetches",
                schema: "doc",
                columns: table => new
                {
                    Id = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    Period = table.Column<int>(type: "int", nullable: false),
                    IncludeReceipts = table.Column<bool>(type: "bit", nullable: false),
                    Status = table.Column<string>(type: "varchar(16)", nullable: false, collation: "Latin1_General_100_BIN2"),
                    Total = table.Column<int>(type: "int", nullable: false),
                    Done = table.Column<int>(type: "int", nullable: false),
                    Error = table.Column<string>(type: "nvarchar(1000)", maxLength: 1000, nullable: true),
                    ActorId = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    ActorIssuerId = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    ActorName = table.Column<string>(type: "nvarchar(256)", maxLength: 256, nullable: false),
                    ImportId = table.Column<int>(type: "int", nullable: true),
                    CreatedAtUtc = table.Column<DateTimeOffset>(type: "datetimeoffset(7)", nullable: false),
                    UpdatedAtUtc = table.Column<DateTimeOffset>(type: "datetimeoffset(7)", nullable: false),
                    RowVersion = table.Column<byte[]>(type: "rowversion", rowVersion: true, nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_FakturaXlFetches", x => x.Id);
                    table.CheckConstraint("CK_FakturaXlFetches_Actor", "[ActorId] <> '00000000-0000-0000-0000-000000000000' AND [ActorIssuerId] <> '00000000-0000-0000-0000-000000000000'");
                    table.CheckConstraint("CK_FakturaXlFetches_Period", "[Period] BETWEEN 200001 AND 999912 AND [Period] % 100 BETWEEN 1 AND 12");
                    table.CheckConstraint("CK_FakturaXlFetches_Progress", "[Total] >= 0 AND [Done] >= 0");
                    table.CheckConstraint("CK_FakturaXlFetches_Status", "[Status] IN ('Running','Ready','Failed','Saved')");
                    table.ForeignKey(
                        name: "FK_FakturaXlFetches_VatRegisterImports_ImportId",
                        column: x => x.ImportId,
                        principalSchema: "doc",
                        principalTable: "VatRegisterImports",
                        principalColumn: "Id");
                });

            migrationBuilder.CreateTable(
                name: "FakturaXlFetchDocuments",
                schema: "doc",
                columns: table => new
                {
                    Id = table.Column<int>(type: "int", nullable: false)
                        .Annotation("SqlServer:Identity", "1, 1"),
                    FetchId = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    ExternalId = table.Column<long>(type: "bigint", nullable: false),
                    IsCost = table.Column<bool>(type: "bit", nullable: false),
                    ContentXml = table.Column<string>(type: "nvarchar(max)", nullable: false),
                    ContentHash = table.Column<string>(type: "char(64)", nullable: false, collation: "Latin1_General_100_BIN2")
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_FakturaXlFetchDocuments", x => x.Id);
                    table.CheckConstraint("CK_FakturaXlFetchDocuments_Hash", "LEN([ContentHash]) = 64");
                    table.ForeignKey(
                        name: "FK_FakturaXlFetchDocuments_FakturaXlFetches_FetchId",
                        column: x => x.FetchId,
                        principalSchema: "doc",
                        principalTable: "FakturaXlFetches",
                        principalColumn: "Id");
                });

            migrationBuilder.CreateIndex(
                name: "IX_FakturaXlDocuments_DocumentId",
                schema: "doc",
                table: "FakturaXlDocuments",
                column: "DocumentId",
                unique: true);

            migrationBuilder.CreateIndex(
                name: "IX_FakturaXlDocuments_ExternalId",
                schema: "doc",
                table: "FakturaXlDocuments",
                column: "ExternalId",
                unique: true);

            migrationBuilder.CreateIndex(
                name: "IX_FakturaXlDocuments_ImportId",
                schema: "doc",
                table: "FakturaXlDocuments",
                column: "ImportId");

            migrationBuilder.CreateIndex(
                name: "IX_FakturaXlFetchDocuments_FetchId_ExternalId",
                schema: "doc",
                table: "FakturaXlFetchDocuments",
                columns: new[] { "FetchId", "ExternalId" },
                unique: true);

            migrationBuilder.CreateIndex(
                name: "IX_FakturaXlFetches_ImportId",
                schema: "doc",
                table: "FakturaXlFetches",
                column: "ImportId");

            migrationBuilder.CreateIndex(
                name: "IX_FakturaXlFetches_Period_CreatedAtUtc",
                schema: "doc",
                table: "FakturaXlFetches",
                columns: new[] { "Period", "CreatedAtUtc" });
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropTable(
                name: "FakturaXlConfiguration",
                schema: "security");

            migrationBuilder.DropTable(
                name: "FakturaXlDocuments",
                schema: "doc");

            migrationBuilder.DropTable(
                name: "FakturaXlFetchDocuments",
                schema: "doc");

            migrationBuilder.DropTable(
                name: "FakturaXlFetches",
                schema: "doc");
        }
    }
}
