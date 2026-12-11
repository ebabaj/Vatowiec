using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Vatowiec.Core.Infrastructure.Persistence.Migrations.Company
{
    /// <inheritdoc />
    public partial class DeclarationsAdr072 : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.EnsureSchema(
                name: "tax");

            migrationBuilder.CreateTable(
                name: "Declarations",
                schema: "tax",
                columns: table => new
                {
                    Id = table.Column<int>(type: "int", nullable: false)
                        .Annotation("SqlServer:Identity", "1, 1"),
                    FormCode = table.Column<string>(type: "varchar(30)", nullable: false, collation: "Latin1_General_100_BIN2"),
                    FormVariant = table.Column<string>(type: "varchar(30)", nullable: true, collation: "Latin1_General_100_BIN2"),
                    Period = table.Column<int>(type: "int", nullable: true),
                    Purpose = table.Column<byte>(type: "tinyint", nullable: true),
                    DocumentNumber = table.Column<string>(type: "nvarchar(60)", maxLength: 60, nullable: true),
                    TaxId = table.Column<string>(type: "nvarchar(30)", maxLength: 30, nullable: true),
                    TaxOfficeCode = table.Column<string>(type: "varchar(4)", nullable: true, collation: "Latin1_General_100_BIN2"),
                    SystemName = table.Column<string>(type: "nvarchar(256)", maxLength: 256, nullable: true),
                    IsExternal = table.Column<bool>(type: "bit", nullable: false),
                    FileName = table.Column<string>(type: "nvarchar(260)", maxLength: 260, nullable: true),
                    FilePath = table.Column<string>(type: "nvarchar(1000)", maxLength: 1000, nullable: true),
                    ComputerName = table.Column<string>(type: "nvarchar(100)", maxLength: 100, nullable: true),
                    FileSha256 = table.Column<byte[]>(type: "binary(32)", nullable: true),
                    FileSize = table.Column<long>(type: "bigint", nullable: true),
                    FileStoreYear = table.Column<short>(type: "smallint", nullable: true),
                    FileCreatedAt = table.Column<DateTimeOffset>(type: "datetimeoffset(7)", nullable: true),
                    ActorId = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    ActorIssuerId = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    ActorName = table.Column<string>(type: "nvarchar(256)", maxLength: 256, nullable: false),
                    Status = table.Column<string>(type: "varchar(16)", nullable: false, collation: "Latin1_General_100_BIN2"),
                    StatusChangedAtUtc = table.Column<DateTimeOffset>(type: "datetimeoffset(7)", nullable: true),
                    ReferenceNumber = table.Column<string>(type: "nvarchar(100)", maxLength: 100, nullable: true),
                    SentAtUtc = table.Column<DateTimeOffset>(type: "datetimeoffset(7)", nullable: true),
                    GatewayStatusCode = table.Column<int>(type: "int", nullable: true),
                    GatewayStatusText = table.Column<string>(type: "nvarchar(1000)", maxLength: 1000, nullable: true),
                    UpoReceivedAtUtc = table.Column<DateTimeOffset>(type: "datetimeoffset(7)", nullable: true),
                    UpoReceiptDate = table.Column<DateTimeOffset>(type: "datetimeoffset(7)", nullable: true),
                    UpoReferenceNumber = table.Column<string>(type: "nvarchar(100)", maxLength: 100, nullable: true),
                    UpoDocumentHash = table.Column<string>(type: "nvarchar(200)", maxLength: 200, nullable: true),
                    UpoTaxOfficeCode = table.Column<string>(type: "varchar(4)", nullable: true, collation: "Latin1_General_100_BIN2"),
                    UpoFileName = table.Column<string>(type: "nvarchar(260)", maxLength: 260, nullable: true),
                    UpoSha256 = table.Column<byte[]>(type: "binary(32)", nullable: true),
                    UpoPdfFileName = table.Column<string>(type: "nvarchar(260)", maxLength: 260, nullable: true),
                    UpoPdfSha256 = table.Column<byte[]>(type: "binary(32)", nullable: true),
                    TaxDue = table.Column<decimal>(type: "decimal(18,2)", precision: 18, scale: 2, nullable: true),
                    Surplus = table.Column<decimal>(type: "decimal(18,2)", precision: 18, scale: 2, nullable: true),
                    CarryForward = table.Column<decimal>(type: "decimal(18,2)", precision: 18, scale: 2, nullable: true),
                    PreviousSurplus = table.Column<decimal>(type: "decimal(18,2)", precision: 18, scale: 2, nullable: true),
                    Notes = table.Column<string>(type: "nvarchar(2000)", maxLength: 2000, nullable: true),
                    CreatedAtUtc = table.Column<DateTimeOffset>(type: "datetimeoffset(7)", nullable: false),
                    UpdatedAtUtc = table.Column<DateTimeOffset>(type: "datetimeoffset(7)", nullable: false),
                    RowVersion = table.Column<byte[]>(type: "rowversion", rowVersion: true, nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_Declarations", x => x.Id);
                    table.CheckConstraint("CK_Declarations_Actor", "[ActorId] <> '00000000-0000-0000-0000-000000000000' AND [ActorIssuerId] <> '00000000-0000-0000-0000-000000000000'");
                    table.CheckConstraint("CK_Declarations_FileStore", "([FileSha256] IS NULL AND [UpoSha256] IS NULL AND [UpoPdfSha256] IS NULL) OR [FileStoreYear] IS NOT NULL");
                    table.CheckConstraint("CK_Declarations_FormCode", "LEN(LTRIM(RTRIM([FormCode]))) > 0");
                    table.CheckConstraint("CK_Declarations_Period", "[Period] IS NULL OR ([Period] BETWEEN 200001 AND 999912 AND [Period] % 100 BETWEEN 1 AND 12)");
                    table.CheckConstraint("CK_Declarations_Status", "[Status] IN ('Created', 'Sent', 'Processing', 'Accepted', 'Rejected')");
                });

            migrationBuilder.CreateTable(
                name: "FileStores",
                schema: "core",
                columns: table => new
                {
                    Year = table.Column<short>(type: "smallint", nullable: false),
                    DatabaseName = table.Column<string>(type: "nvarchar(128)", maxLength: 128, nullable: false),
                    OperationId = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    State = table.Column<string>(type: "varchar(16)", nullable: false, collation: "Latin1_General_100_BIN2"),
                    DeletedAtUtc = table.Column<DateTimeOffset>(type: "datetimeoffset(7)", nullable: true),
                    DeletedByName = table.Column<string>(type: "nvarchar(256)", maxLength: 256, nullable: true),
                    CreatedAtUtc = table.Column<DateTimeOffset>(type: "datetimeoffset(7)", nullable: false),
                    UpdatedAtUtc = table.Column<DateTimeOffset>(type: "datetimeoffset(7)", nullable: false),
                    RowVersion = table.Column<byte[]>(type: "rowversion", rowVersion: true, nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_FileStores", x => x.Year);
                    table.CheckConstraint("CK_FileStores_Deleted", "([State] = 'Deleted' AND [DeletedAtUtc] IS NOT NULL) OR ([State] = 'Active' AND [DeletedAtUtc] IS NULL)");
                    table.CheckConstraint("CK_FileStores_State", "[State] IN ('Active', 'Deleted')");
                    table.CheckConstraint("CK_FileStores_Year", "[Year] BETWEEN 2000 AND 9999");
                });

            migrationBuilder.CreateIndex(
                name: "IX_Declarations_FileSha256",
                schema: "tax",
                table: "Declarations",
                column: "FileSha256",
                unique: true,
                filter: "[FileSha256] IS NOT NULL");

            migrationBuilder.CreateIndex(
                name: "IX_Declarations_Period_Id",
                schema: "tax",
                table: "Declarations",
                columns: new[] { "Period", "Id" });

            migrationBuilder.CreateIndex(
                name: "IX_FileStores_DatabaseName",
                schema: "core",
                table: "FileStores",
                column: "DatabaseName",
                unique: true);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropTable(
                name: "Declarations",
                schema: "tax");

            migrationBuilder.DropTable(
                name: "FileStores",
                schema: "core");
        }
    }
}
