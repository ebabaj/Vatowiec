using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Vatowiec.Core.Infrastructure.Persistence.Migrations.Company
{
    /// <inheritdoc />
    public partial class KsefInbox : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.EnsureSchema(
                name: "ksef");

            migrationBuilder.CreateTable(
                name: "Downloads",
                schema: "ksef",
                columns: table => new
                {
                    Id = table.Column<int>(type: "int", nullable: false)
                        .Annotation("SqlServer:Identity", "1, 1"),
                    Trigger = table.Column<string>(type: "varchar(10)", nullable: false, collation: "Latin1_General_100_BIN2"),
                    Status = table.Column<string>(type: "varchar(10)", nullable: false, collation: "Latin1_General_100_BIN2"),
                    RequestedAtUtc = table.Column<DateTimeOffset>(type: "datetimeoffset", nullable: false),
                    StartedAtUtc = table.Column<DateTimeOffset>(type: "datetimeoffset", nullable: true),
                    FinishedAtUtc = table.Column<DateTimeOffset>(type: "datetimeoffset", nullable: true),
                    SalesCount = table.Column<int>(type: "int", nullable: true),
                    CostsCount = table.Column<int>(type: "int", nullable: true),
                    ErrorCode = table.Column<string>(type: "varchar(50)", nullable: true),
                    ErrorText = table.Column<string>(type: "nvarchar(500)", maxLength: 500, nullable: true),
                    ActorId = table.Column<Guid>(type: "uniqueidentifier", nullable: true),
                    ActorIssuerId = table.Column<Guid>(type: "uniqueidentifier", nullable: true),
                    ActorName = table.Column<string>(type: "nvarchar(256)", maxLength: 256, nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_Downloads", x => x.Id);
                    table.CheckConstraint("CK_KsefDownloads_Status", "[Status] IN ('Requested','Running','Done','Failed')");
                    table.CheckConstraint("CK_KsefDownloads_Trigger", "[Trigger] IN ('Schedule','Manual')");
                });

            migrationBuilder.CreateTable(
                name: "KsefConfiguration",
                schema: "security",
                columns: table => new
                {
                    Id = table.Column<int>(type: "int", nullable: false),
                    Environment = table.Column<string>(type: "varchar(10)", nullable: false, collation: "Latin1_General_100_BIN2"),
                    ProtectedToken = table.Column<byte[]>(type: "varbinary(max)", nullable: true),
                    TokenSavedAtUtc = table.Column<DateTimeOffset>(type: "datetimeoffset", nullable: true),
                    IntervalMinutes = table.Column<int>(type: "int", nullable: false),
                    IsEnabled = table.Column<bool>(type: "bit", nullable: false),
                    DownloadFrom = table.Column<DateOnly>(type: "date", nullable: true),
                    SalesCheckpointUtc = table.Column<DateTimeOffset>(type: "datetimeoffset", nullable: true),
                    CostsCheckpointUtc = table.Column<DateTimeOffset>(type: "datetimeoffset", nullable: true),
                    NextRunAtUtc = table.Column<DateTimeOffset>(type: "datetimeoffset", nullable: true),
                    RowVersion = table.Column<byte[]>(type: "rowversion", rowVersion: true, nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_KsefConfiguration", x => x.Id);
                    table.CheckConstraint("CK_KsefConfiguration_Environment", "[Environment] IN ('Production','Demo','Test')");
                    table.CheckConstraint("CK_KsefConfiguration_Interval", "[IntervalMinutes] BETWEEN 15 AND 1440");
                    table.CheckConstraint("CK_KsefConfiguration_Singleton", "[Id] = 1");
                });

            migrationBuilder.CreateTable(
                name: "Invoices",
                schema: "ksef",
                columns: table => new
                {
                    Id = table.Column<int>(type: "int", nullable: false)
                        .Annotation("SqlServer:Identity", "1, 1"),
                    KsefNumber = table.Column<string>(type: "varchar(36)", nullable: false, collation: "Latin1_General_100_BIN2"),
                    Role = table.Column<string>(type: "varchar(10)", nullable: false, collation: "Latin1_General_100_BIN2"),
                    Content = table.Column<byte[]>(type: "varbinary(max)", nullable: true),
                    InvoiceHash = table.Column<string>(type: "char(44)", nullable: true, collation: "Latin1_General_100_BIN2"),
                    InvoiceNumber = table.Column<string>(type: "nvarchar(256)", maxLength: 256, nullable: true),
                    InvoiceType = table.Column<string>(type: "varchar(10)", nullable: true),
                    FormCode = table.Column<string>(type: "varchar(20)", nullable: true),
                    IssueDate = table.Column<DateOnly>(type: "date", nullable: true),
                    AcquisitionAtUtc = table.Column<DateTimeOffset>(type: "datetimeoffset", nullable: true),
                    PermanentStorageAtUtc = table.Column<DateTimeOffset>(type: "datetimeoffset", nullable: true),
                    SellerNip = table.Column<string>(type: "varchar(10)", nullable: true),
                    SellerName = table.Column<string>(type: "nvarchar(512)", maxLength: 512, nullable: true),
                    BuyerIdType = table.Column<string>(type: "varchar(10)", nullable: true),
                    BuyerId = table.Column<string>(type: "nvarchar(50)", maxLength: 50, nullable: true),
                    BuyerName = table.Column<string>(type: "nvarchar(512)", maxLength: 512, nullable: true),
                    NetAmount = table.Column<decimal>(type: "decimal(18,2)", precision: 18, scale: 2, nullable: true),
                    VatAmount = table.Column<decimal>(type: "decimal(18,2)", precision: 18, scale: 2, nullable: true),
                    GrossAmount = table.Column<decimal>(type: "decimal(18,2)", precision: 18, scale: 2, nullable: true),
                    Currency = table.Column<string>(type: "char(3)", nullable: true),
                    IsSelfInvoicing = table.Column<bool>(type: "bit", nullable: true),
                    HasAttachment = table.Column<bool>(type: "bit", nullable: true),
                    DownloadId = table.Column<int>(type: "int", nullable: false),
                    DocumentId = table.Column<int>(type: "int", nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_Invoices", x => x.Id);
                    table.CheckConstraint("CK_KsefInvoices_Role", "[Role] IN ('Seller','Buyer')");
                    table.ForeignKey(
                        name: "FK_Invoices_Documents_DocumentId",
                        column: x => x.DocumentId,
                        principalSchema: "doc",
                        principalTable: "Documents",
                        principalColumn: "Id");
                    table.ForeignKey(
                        name: "FK_Invoices_Downloads_DownloadId",
                        column: x => x.DownloadId,
                        principalSchema: "ksef",
                        principalTable: "Downloads",
                        principalColumn: "Id");
                });

            migrationBuilder.CreateIndex(
                name: "IX_Downloads_Status_RequestedAtUtc",
                schema: "ksef",
                table: "Downloads",
                columns: new[] { "Status", "RequestedAtUtc" });

            migrationBuilder.CreateIndex(
                name: "IX_Invoices_DocumentId",
                schema: "ksef",
                table: "Invoices",
                column: "DocumentId",
                unique: true,
                filter: "[DocumentId] IS NOT NULL");

            migrationBuilder.CreateIndex(
                name: "IX_Invoices_DownloadId",
                schema: "ksef",
                table: "Invoices",
                column: "DownloadId");

            migrationBuilder.CreateIndex(
                name: "IX_Invoices_KsefNumber_Role",
                schema: "ksef",
                table: "Invoices",
                columns: new[] { "KsefNumber", "Role" },
                unique: true);

            migrationBuilder.CreateIndex(
                name: "IX_Invoices_Role_AcquisitionAtUtc",
                schema: "ksef",
                table: "Invoices",
                columns: new[] { "Role", "AcquisitionAtUtc" });

            migrationBuilder.CreateIndex(
                name: "IX_Invoices_Role_IssueDate",
                schema: "ksef",
                table: "Invoices",
                columns: new[] { "Role", "IssueDate" });

            // ADR-055: oryginał faktury z KSeF jest dowodem treści — bez zmiany i bez usuwania.
            // Zmieniać wolno tylko powiązanie z dokumentem i dane listy.
            migrationBuilder.Sql("""
                CREATE TRIGGER ksef.TR_Invoices_Immutable
                ON ksef.Invoices AFTER UPDATE, DELETE AS
                BEGIN
                    SET NOCOUNT ON;
                    IF NOT EXISTS (SELECT 1 FROM inserted) AND EXISTS (SELECT 1 FROM deleted)
                        THROW 51055, N'Faktury z KSeF nie można usunąć.', 1;
                    IF UPDATE(KsefNumber) OR UPDATE(Role) OR UPDATE(Content) OR UPDATE(InvoiceHash)
                        THROW 51056, N'Oryginał faktury z KSeF jest niezmienny.', 1;
                END;
                """);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.Sql("DROP TRIGGER IF EXISTS ksef.TR_Invoices_Immutable;");
            migrationBuilder.DropTable(
                name: "Invoices",
                schema: "ksef");

            migrationBuilder.DropTable(
                name: "KsefConfiguration",
                schema: "security");

            migrationBuilder.DropTable(
                name: "Downloads",
                schema: "ksef");
        }
    }
}
