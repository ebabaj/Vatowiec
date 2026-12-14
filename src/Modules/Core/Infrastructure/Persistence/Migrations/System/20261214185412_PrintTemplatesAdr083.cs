using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Vatowiec.Core.Infrastructure.Persistence.Migrations.System
{
    /// <inheritdoc />
    public partial class PrintTemplatesAdr083 : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.EnsureSchema(
                name: "print");

            migrationBuilder.CreateTable(
                name: "PrintTemplateChanges",
                schema: "audit",
                columns: table => new
                {
                    Id = table.Column<long>(type: "bigint", nullable: false)
                        .Annotation("SqlServer:Identity", "1, 1"),
                    Code = table.Column<string>(type: "varchar(64)", nullable: false),
                    ActorId = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    ActorIssuerId = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    ActorName = table.Column<string>(type: "nvarchar(256)", maxLength: 256, nullable: false),
                    OccurredAtUtc = table.Column<DateTimeOffset>(type: "datetimeoffset", nullable: false),
                    BeforeContent = table.Column<string>(type: "nvarchar(max)", nullable: true),
                    AfterContent = table.Column<string>(type: "nvarchar(max)", nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_PrintTemplateChanges", x => x.Id);
                });

            migrationBuilder.CreateTable(
                name: "PrintTemplates",
                schema: "print",
                columns: table => new
                {
                    Code = table.Column<string>(type: "varchar(64)", nullable: false, collation: "Latin1_General_100_BIN2"),
                    Content = table.Column<string>(type: "nvarchar(max)", nullable: false),
                    UpdatedAtUtc = table.Column<DateTimeOffset>(type: "datetimeoffset", nullable: false),
                    UpdatedBy = table.Column<string>(type: "nvarchar(256)", maxLength: 256, nullable: false),
                    RowVersion = table.Column<byte[]>(type: "rowversion", rowVersion: true, nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_PrintTemplates", x => x.Code);
                });

            migrationBuilder.CreateIndex(
                name: "IX_PrintTemplateChanges_Code_OccurredAtUtc",
                schema: "audit",
                table: "PrintTemplateChanges",
                columns: new[] { "Code", "OccurredAtUtc" });
            migrationBuilder.Sql("""
                EXEC(N'CREATE TRIGGER audit.TR_PrintTemplateChanges_Immutable
                ON audit.PrintTemplateChanges AFTER UPDATE, DELETE AS
                BEGIN
                    SET NOCOUNT ON;
                    THROW 51000, ''Print template audit is immutable'', 1;
                END;');
                """);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
            => throw new global::System.NotSupportedException("Historia zmian szablonów wydruków nie jest usuwana przez downgrade. Zastosuj nową migrację zachowującą historię.");
    }
}
