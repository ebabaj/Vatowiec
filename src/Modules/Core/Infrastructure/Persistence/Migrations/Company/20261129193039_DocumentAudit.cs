using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Vatowiec.Core.Infrastructure.Persistence.Migrations.Company
{
    /// <inheritdoc />
    public partial class DocumentAudit : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.CreateTable(
                name: "DocumentChanges",
                schema: "audit",
                columns: table => new
                {
                    Id = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    RecordType = table.Column<string>(type: "varchar(32)", nullable: false, collation: "Latin1_General_100_BIN2"),
                    RecordId = table.Column<int>(type: "int", nullable: false),
                    ActorId = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    ActorIssuerId = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    ActorName = table.Column<string>(type: "nvarchar(256)", maxLength: 256, nullable: false),
                    OccurredAtUtc = table.Column<DateTimeOffset>(type: "datetimeoffset(7)", nullable: false),
                    CorrelationId = table.Column<string>(type: "nvarchar(128)", maxLength: 128, nullable: false),
                    Operation = table.Column<string>(type: "varchar(16)", nullable: false, collation: "Latin1_General_100_BIN2"),
                    BeforeJson = table.Column<string>(type: "nvarchar(max)", nullable: true),
                    AfterJson = table.Column<string>(type: "nvarchar(max)", nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_DocumentChanges", x => x.Id);
                    table.CheckConstraint("CK_DocumentChanges_Actor", "[ActorId] <> '00000000-0000-0000-0000-000000000000' AND [ActorIssuerId] <> '00000000-0000-0000-0000-000000000000'");
                    table.CheckConstraint("CK_DocumentChanges_Json", "([AfterJson] IS NULL OR ISJSON([AfterJson]) = 1) AND ([BeforeJson] IS NULL OR ISJSON([BeforeJson]) = 1)");
                    table.CheckConstraint("CK_DocumentChanges_Operation", "[Operation] IN ('Create','Update','Delete')");
                });

            migrationBuilder.CreateIndex(
                name: "IX_DocumentChanges_RecordType_RecordId_OccurredAtUtc",
                schema: "audit",
                table: "DocumentChanges",
                columns: new[] { "RecordType", "RecordId", "OccurredAtUtc" });

            migrationBuilder.Sql("""
                CREATE TRIGGER audit.TR_DocumentChanges_Immutable
                ON audit.DocumentChanges AFTER UPDATE, DELETE AS
                BEGIN
                    SET NOCOUNT ON;
                    THROW 51002, N'Historia dokumentów jest niezmienna.', 1;
                END;
                """);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropTable(
                name: "DocumentChanges",
                schema: "audit");
        }
    }
}
