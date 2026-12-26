using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Vatowiec.Core.Infrastructure.Persistence.Migrations.Company
{
    /// <inheritdoc />
    public partial class KsefSubmissionsAdr099 : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<bool>(
                name: "SendingEnabled",
                schema: "security",
                table: "KsefConfiguration",
                type: "bit",
                nullable: false,
                defaultValue: false);

            migrationBuilder.AlterColumn<int>(
                name: "DownloadId",
                schema: "ksef",
                table: "Invoices",
                type: "int",
                nullable: true,
                oldClrType: typeof(int),
                oldType: "int");

            migrationBuilder.CreateTable(
                name: "Submissions",
                schema: "ksef",
                columns: table => new
                {
                    Id = table.Column<int>(type: "int", nullable: false)
                        .Annotation("SqlServer:Identity", "1, 1"),
                    DocumentId = table.Column<int>(type: "int", nullable: true),
                    Environment = table.Column<string>(type: "varchar(10)", nullable: false, collation: "Latin1_General_100_BIN2"),
                    Status = table.Column<string>(type: "varchar(10)", nullable: false, collation: "Latin1_General_100_BIN2"),
                    InvoiceNumber = table.Column<string>(type: "nvarchar(256)", maxLength: 256, nullable: true),
                    Content = table.Column<byte[]>(type: "varbinary(max)", nullable: false),
                    ContentHash = table.Column<string>(type: "char(44)", nullable: false, collation: "Latin1_General_100_BIN2"),
                    SessionReference = table.Column<string>(type: "varchar(50)", nullable: true, collation: "Latin1_General_100_BIN2"),
                    InvoiceReference = table.Column<string>(type: "varchar(50)", nullable: true, collation: "Latin1_General_100_BIN2"),
                    StartedAtUtc = table.Column<DateTimeOffset>(type: "datetimeoffset", nullable: true),
                    StatusCode = table.Column<int>(type: "int", nullable: true),
                    StatusText = table.Column<string>(type: "nvarchar(1000)", maxLength: 1000, nullable: true),
                    KsefNumber = table.Column<string>(type: "varchar(36)", nullable: true, collation: "Latin1_General_100_BIN2"),
                    AcquiredAtUtc = table.Column<DateTimeOffset>(type: "datetimeoffset", nullable: true),
                    UpoYear = table.Column<short>(type: "smallint", nullable: true),
                    UpoSha256 = table.Column<byte[]>(type: "binary(32)", nullable: true),
                    NextAttemptAtUtc = table.Column<DateTimeOffset>(type: "datetimeoffset", nullable: true),
                    CreatedAtUtc = table.Column<DateTimeOffset>(type: "datetimeoffset", nullable: false),
                    FinishedAtUtc = table.Column<DateTimeOffset>(type: "datetimeoffset", nullable: true),
                    ActorId = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    ActorIssuerId = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    ActorName = table.Column<string>(type: "nvarchar(256)", maxLength: 256, nullable: false),
                    RowVersion = table.Column<byte[]>(type: "rowversion", rowVersion: true, nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_Submissions", x => x.Id);
                    table.CheckConstraint("CK_KsefSubmissions_Environment", "[Environment] IN ('Production','Demo','Test')");
                    table.CheckConstraint("CK_KsefSubmissions_Status", "[Status] IN ('Ready','Sending','Sent','Accepted','Rejected','Failed','Cancelled')");
                    table.ForeignKey(
                        name: "FK_Submissions_Documents_DocumentId",
                        column: x => x.DocumentId,
                        principalSchema: "doc",
                        principalTable: "Documents",
                        principalColumn: "Id");
                });

            migrationBuilder.CreateIndex(
                name: "IX_Submissions_DocumentId_Id",
                schema: "ksef",
                table: "Submissions",
                columns: new[] { "DocumentId", "Id" });

            migrationBuilder.CreateIndex(
                name: "IX_Submissions_Status_NextAttemptAtUtc",
                schema: "ksef",
                table: "Submissions",
                columns: new[] { "Status", "NextAttemptAtUtc" });

            migrationBuilder.CreateIndex(
                name: "UX_KsefSubmissions_Active",
                schema: "ksef",
                table: "Submissions",
                column: "DocumentId",
                unique: true,
                filter: "[DocumentId] IS NOT NULL AND [Status] IN ('Ready','Sending','Sent')");
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropTable(
                name: "Submissions",
                schema: "ksef");

            migrationBuilder.DropColumn(
                name: "SendingEnabled",
                schema: "security",
                table: "KsefConfiguration");

            migrationBuilder.AlterColumn<int>(
                name: "DownloadId",
                schema: "ksef",
                table: "Invoices",
                type: "int",
                nullable: false,
                defaultValue: 0,
                oldClrType: typeof(int),
                oldType: "int",
                oldNullable: true);
        }
    }
}
