using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Vatowiec.Core.Infrastructure.Persistence.Migrations.Company
{
    /// <inheritdoc />
    public partial class SubmissionsAdr076 : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<string>(
                name: "GatewayEnvironment",
                schema: "tax",
                table: "Declarations",
                type: "varchar(16)",
                nullable: true,
                collation: "Latin1_General_100_BIN2");

            migrationBuilder.CreateTable(
                name: "AuthorizationIncomes",
                schema: "tax",
                columns: table => new
                {
                    Id = table.Column<int>(type: "int", nullable: false)
                        .Annotation("SqlServer:Identity", "1, 1"),
                    Year = table.Column<short>(type: "smallint", nullable: false),
                    Amount = table.Column<decimal>(type: "decimal(18,2)", precision: 18, scale: 2, nullable: false),
                    CreatedAtUtc = table.Column<DateTimeOffset>(type: "datetimeoffset(7)", nullable: false),
                    UpdatedAtUtc = table.Column<DateTimeOffset>(type: "datetimeoffset(7)", nullable: false),
                    RowVersion = table.Column<byte[]>(type: "rowversion", rowVersion: true, nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_AuthorizationIncomes", x => x.Id);
                    table.CheckConstraint("CK_AuthorizationIncomes_Amount", "[Amount] >= 0");
                    table.CheckConstraint("CK_AuthorizationIncomes_Year", "[Year] BETWEEN 2000 AND 9999");
                });

            migrationBuilder.CreateTable(
                name: "DeclarationSubmissions",
                schema: "tax",
                columns: table => new
                {
                    Id = table.Column<int>(type: "int", nullable: false)
                        .Annotation("SqlServer:Identity", "1, 1"),
                    DeclarationId = table.Column<int>(type: "int", nullable: false),
                    Environment = table.Column<string>(type: "varchar(16)", nullable: false, collation: "Latin1_General_100_BIN2"),
                    Method = table.Column<string>(type: "varchar(16)", nullable: false, collation: "Latin1_General_100_BIN2"),
                    Status = table.Column<string>(type: "varchar(16)", nullable: false, collation: "Latin1_General_100_BIN2"),
                    InitUpload = table.Column<byte[]>(type: "varbinary(max)", nullable: false),
                    SignedInitUpload = table.Column<byte[]>(type: "varbinary(max)", nullable: true),
                    SignerName = table.Column<string>(type: "nvarchar(256)", maxLength: 256, nullable: true),
                    SignatureForm = table.Column<string>(type: "varchar(16)", nullable: true, collation: "Latin1_General_100_BIN2"),
                    SignatureVerified = table.Column<bool>(type: "bit", nullable: true),
                    SignedAtUtc = table.Column<DateTimeOffset>(type: "datetimeoffset(7)", nullable: true),
                    AuthorizationYear = table.Column<short>(type: "smallint", nullable: true),
                    DocumentFileName = table.Column<string>(type: "nvarchar(60)", maxLength: 60, nullable: false),
                    PartCount = table.Column<int>(type: "int", nullable: false),
                    ReferenceNumber = table.Column<string>(type: "nvarchar(100)", maxLength: 100, nullable: true),
                    BlobNames = table.Column<string>(type: "nvarchar(4000)", maxLength: 4000, nullable: true),
                    SessionExpiresAtUtc = table.Column<DateTimeOffset>(type: "datetimeoffset(7)", nullable: true),
                    GatewayStatusCode = table.Column<int>(type: "int", nullable: true),
                    GatewayStatusText = table.Column<string>(type: "nvarchar(1000)", maxLength: 1000, nullable: true),
                    GatewayCheckedAtUtc = table.Column<DateTimeOffset>(type: "datetimeoffset(7)", nullable: true),
                    Error = table.Column<string>(type: "nvarchar(2000)", maxLength: 2000, nullable: true),
                    Attempts = table.Column<int>(type: "int", nullable: false),
                    NextAttemptAtUtc = table.Column<DateTimeOffset>(type: "datetimeoffset(7)", nullable: true),
                    SentAtUtc = table.Column<DateTimeOffset>(type: "datetimeoffset(7)", nullable: true),
                    ActorId = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    ActorIssuerId = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    ActorName = table.Column<string>(type: "nvarchar(256)", maxLength: 256, nullable: false),
                    CreatedAtUtc = table.Column<DateTimeOffset>(type: "datetimeoffset(7)", nullable: false),
                    UpdatedAtUtc = table.Column<DateTimeOffset>(type: "datetimeoffset(7)", nullable: false),
                    RowVersion = table.Column<byte[]>(type: "rowversion", rowVersion: true, nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_DeclarationSubmissions", x => x.Id);
                    table.CheckConstraint("CK_DeclarationSubmissions_Actor", "[ActorId] <> '00000000-0000-0000-0000-000000000000' AND [ActorIssuerId] <> '00000000-0000-0000-0000-000000000000'");
                    table.CheckConstraint("CK_DeclarationSubmissions_Environment", "[Environment] IN ('Production', 'Test')");
                    table.CheckConstraint("CK_DeclarationSubmissions_Method", "[Method] IN ('AuthData', 'Signature')");
                    table.CheckConstraint("CK_DeclarationSubmissions_Status", "[Status] IN ('ToSign', 'Ready', 'Sending', 'Sent', 'Failed', 'Cancelled')");
                    table.ForeignKey(
                        name: "FK_DeclarationSubmissions_Declarations_DeclarationId",
                        column: x => x.DeclarationId,
                        principalSchema: "tax",
                        principalTable: "Declarations",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Cascade);
                });

            migrationBuilder.CreateTable(
                name: "DeclarationSubmissionParts",
                schema: "tax",
                columns: table => new
                {
                    Id = table.Column<int>(type: "int", nullable: false)
                        .Annotation("SqlServer:Identity", "1, 1"),
                    SubmissionId = table.Column<int>(type: "int", nullable: false),
                    OrdinalNumber = table.Column<int>(type: "int", nullable: false),
                    FileName = table.Column<string>(type: "varchar(60)", nullable: false, collation: "Latin1_General_100_BIN2"),
                    Md5Base64 = table.Column<string>(type: "varchar(24)", nullable: false, collation: "Latin1_General_100_BIN2"),
                    Content = table.Column<byte[]>(type: "varbinary(max)", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_DeclarationSubmissionParts", x => x.Id);
                    table.CheckConstraint("CK_DeclarationSubmissionParts_OrdinalNumber", "[OrdinalNumber] > 0");
                    table.ForeignKey(
                        name: "FK_DeclarationSubmissionParts_DeclarationSubmissions_SubmissionId",
                        column: x => x.SubmissionId,
                        principalSchema: "tax",
                        principalTable: "DeclarationSubmissions",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Cascade);
                });

            migrationBuilder.AddCheckConstraint(
                name: "CK_Declarations_GatewayEnvironment",
                schema: "tax",
                table: "Declarations",
                sql: "[GatewayEnvironment] IS NULL OR [GatewayEnvironment] IN ('Production', 'Test')");

            migrationBuilder.CreateIndex(
                name: "IX_AuthorizationIncomes_Year",
                schema: "tax",
                table: "AuthorizationIncomes",
                column: "Year",
                unique: true);

            migrationBuilder.CreateIndex(
                name: "IX_DeclarationSubmissionParts_SubmissionId_OrdinalNumber",
                schema: "tax",
                table: "DeclarationSubmissionParts",
                columns: new[] { "SubmissionId", "OrdinalNumber" },
                unique: true);

            migrationBuilder.CreateIndex(
                name: "IX_DeclarationSubmissions_DeclarationId_Id",
                schema: "tax",
                table: "DeclarationSubmissions",
                columns: new[] { "DeclarationId", "Id" });

            migrationBuilder.CreateIndex(
                name: "IX_DeclarationSubmissions_Status",
                schema: "tax",
                table: "DeclarationSubmissions",
                column: "Status");
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropTable(
                name: "AuthorizationIncomes",
                schema: "tax");

            migrationBuilder.DropTable(
                name: "DeclarationSubmissionParts",
                schema: "tax");

            migrationBuilder.DropTable(
                name: "DeclarationSubmissions",
                schema: "tax");

            migrationBuilder.DropCheckConstraint(
                name: "CK_Declarations_GatewayEnvironment",
                schema: "tax",
                table: "Declarations");

            migrationBuilder.DropColumn(
                name: "GatewayEnvironment",
                schema: "tax",
                table: "Declarations");
        }
    }
}
