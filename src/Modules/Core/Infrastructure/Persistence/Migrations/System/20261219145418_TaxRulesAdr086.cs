using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Vatowiec.Core.Infrastructure.Persistence.Migrations.System
{
    /// <inheritdoc />
    public partial class TaxRulesAdr086 : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.EnsureSchema(
                name: "tax");

            migrationBuilder.CreateTable(
                name: "TaxRuleSetChanges",
                schema: "audit",
                columns: table => new
                {
                    Id = table.Column<long>(type: "bigint", nullable: false)
                        .Annotation("SqlServer:Identity", "1, 1"),
                    SetId = table.Column<int>(type: "int", nullable: false),
                    Operation = table.Column<string>(type: "varchar(32)", nullable: false),
                    ActorId = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    ActorIssuerId = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    ActorName = table.Column<string>(type: "nvarchar(256)", maxLength: 256, nullable: false),
                    OccurredAtUtc = table.Column<DateTimeOffset>(type: "datetimeoffset", nullable: false),
                    BeforeJson = table.Column<string>(type: "nvarchar(max)", nullable: true),
                    AfterJson = table.Column<string>(type: "nvarchar(max)", nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_TaxRuleSetChanges", x => x.Id);
                });

            migrationBuilder.CreateTable(
                name: "TaxRuleSets",
                schema: "tax",
                columns: table => new
                {
                    Id = table.Column<int>(type: "int", nullable: false)
                        .Annotation("SqlServer:Identity", "1, 1"),
                    Status = table.Column<string>(type: "varchar(16)", nullable: false),
                    Form = table.Column<string>(type: "varchar(16)", nullable: false),
                    FromPeriod = table.Column<int>(type: "int", nullable: false),
                    ToPeriod = table.Column<int>(type: "int", nullable: false),
                    Name = table.Column<string>(type: "nvarchar(200)", maxLength: 200, nullable: false),
                    ContentJson = table.Column<string>(type: "nvarchar(max)", nullable: false),
                    ReplacesId = table.Column<int>(type: "int", nullable: true),
                    UpdatedAtUtc = table.Column<DateTimeOffset>(type: "datetimeoffset", nullable: false),
                    UpdatedBy = table.Column<string>(type: "nvarchar(256)", maxLength: 256, nullable: false),
                    RowVersion = table.Column<byte[]>(type: "rowversion", rowVersion: true, nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_TaxRuleSets", x => x.Id);
                    table.CheckConstraint("CK_TaxRuleSets_Json", "ISJSON([ContentJson]) = 1");
                    table.CheckConstraint("CK_TaxRuleSets_Status", "[Status] IN ('Draft', 'Approved')");
                });

            migrationBuilder.CreateIndex(
                name: "IX_TaxRuleSetChanges_SetId_OccurredAtUtc",
                schema: "audit",
                table: "TaxRuleSetChanges",
                columns: new[] { "SetId", "OccurredAtUtc" });

            migrationBuilder.CreateIndex(
                name: "IX_TaxRuleSets_Status_Form_FromPeriod",
                schema: "tax",
                table: "TaxRuleSets",
                columns: new[] { "Status", "Form", "FromPeriod" });

            // ADR-086 §4: zatwierdzonego zestawu się nie zmienia (tylko zastępuje kopią albo usuwa), a historia zmian jest niezmienna.
            migrationBuilder.Sql("""
                EXEC(N'CREATE TRIGGER tax.TR_TaxRuleSets_Approved
                ON tax.TaxRuleSets AFTER UPDATE AS
                BEGIN
                    SET NOCOUNT ON;
                    IF EXISTS (SELECT 1 FROM deleted WHERE [Status] = ''Approved'')
                        THROW 51086, ''Approved tax rule set is immutable'', 1;
                END;');
                """);
            migrationBuilder.Sql("""
                EXEC(N'CREATE TRIGGER audit.TR_TaxRuleSetChanges_Immutable
                ON audit.TaxRuleSetChanges AFTER UPDATE, DELETE AS
                BEGIN
                    SET NOCOUNT ON;
                    IF EXISTS (SELECT 1 FROM deleted)
                        THROW 51000, ''Tax rule audit is immutable'', 1;
                END;');
                """);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
            => throw new global::System.NotSupportedException("Reguły podatkowe instalacji i historia ich zmian nie są usuwane przez downgrade. Zastosuj nową migrację zachowującą historię.");
    }
}
