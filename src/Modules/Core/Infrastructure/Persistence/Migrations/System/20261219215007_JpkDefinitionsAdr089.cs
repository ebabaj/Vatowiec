using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Vatowiec.Core.Infrastructure.Persistence.Migrations.System
{
    /// <inheritdoc />
    public partial class JpkDefinitionsAdr089 : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.CreateTable(
                name: "JpkDefinitionChanges",
                schema: "audit",
                columns: table => new
                {
                    Id = table.Column<long>(type: "bigint", nullable: false)
                        .Annotation("SqlServer:Identity", "1, 1"),
                    RecordType = table.Column<string>(type: "varchar(16)", nullable: false),
                    RecordId = table.Column<int>(type: "int", nullable: false),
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
                    table.PrimaryKey("PK_JpkDefinitionChanges", x => x.Id);
                });

            migrationBuilder.CreateTable(
                name: "JpkDefinitions",
                schema: "tax",
                columns: table => new
                {
                    Id = table.Column<int>(type: "int", nullable: false)
                        .Annotation("SqlServer:Identity", "1, 1"),
                    Status = table.Column<string>(type: "varchar(16)", nullable: false),
                    Kind = table.Column<string>(type: "nvarchar(64)", maxLength: 64, nullable: false),
                    FromPeriod = table.Column<int>(type: "int", nullable: false),
                    ToPeriod = table.Column<int>(type: "int", nullable: false),
                    Name = table.Column<string>(type: "nvarchar(200)", maxLength: 200, nullable: false),
                    ContentJson = table.Column<string>(type: "nvarchar(max)", nullable: false),
                    BasedOn = table.Column<string>(type: "nvarchar(300)", maxLength: 300, nullable: true),
                    ChangesJson = table.Column<string>(type: "nvarchar(max)", nullable: true),
                    ReplacesId = table.Column<int>(type: "int", nullable: true),
                    TestedHash = table.Column<string>(type: "char(64)", nullable: true),
                    UpdatedAtUtc = table.Column<DateTimeOffset>(type: "datetimeoffset", nullable: false),
                    UpdatedBy = table.Column<string>(type: "nvarchar(256)", maxLength: 256, nullable: false),
                    RowVersion = table.Column<byte[]>(type: "rowversion", rowVersion: true, nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_JpkDefinitions", x => x.Id);
                    table.CheckConstraint("CK_JpkDefinitions_Json", "ISJSON([ContentJson]) = 1");
                    table.CheckConstraint("CK_JpkDefinitions_Status", "[Status] IN ('Draft', 'Approved')");
                });

            migrationBuilder.CreateTable(
                name: "JpkSchemas",
                schema: "tax",
                columns: table => new
                {
                    Id = table.Column<int>(type: "int", nullable: false)
                        .Annotation("SqlServer:Identity", "1, 1"),
                    FileName = table.Column<string>(type: "nvarchar(260)", maxLength: 260, nullable: false),
                    Sha256 = table.Column<byte[]>(type: "binary(32)", nullable: false),
                    Content = table.Column<byte[]>(type: "varbinary(max)", nullable: false),
                    Source = table.Column<string>(type: "nvarchar(1000)", maxLength: 1000, nullable: true),
                    AddedAtUtc = table.Column<DateTimeOffset>(type: "datetimeoffset", nullable: false),
                    AddedBy = table.Column<string>(type: "nvarchar(256)", maxLength: 256, nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_JpkSchemas", x => x.Id);
                });

            migrationBuilder.CreateTable(
                name: "OwnFields",
                schema: "tax",
                columns: table => new
                {
                    Id = table.Column<int>(type: "int", nullable: false)
                        .Annotation("SqlServer:Identity", "1, 1"),
                    Place = table.Column<string>(type: "varchar(16)", nullable: false),
                    Name = table.Column<string>(type: "nvarchar(64)", maxLength: 64, nullable: false),
                    Kind = table.Column<string>(type: "varchar(16)", nullable: false),
                    Label = table.Column<string>(type: "nvarchar(100)", maxLength: 100, nullable: false),
                    OptionsJson = table.Column<string>(type: "nvarchar(max)", nullable: true),
                    IsActive = table.Column<bool>(type: "bit", nullable: false),
                    UpdatedAtUtc = table.Column<DateTimeOffset>(type: "datetimeoffset", nullable: false),
                    RowVersion = table.Column<byte[]>(type: "rowversion", rowVersion: true, nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_OwnFields", x => x.Id);
                    table.CheckConstraint("CK_OwnFields_Kind", "[Kind] IN ('Amount', 'Text', 'Date', 'Choice')");
                    table.CheckConstraint("CK_OwnFields_Place", "[Place] IN ('File', 'Kpir', 'Revenue', 'Asset', 'Contractor')");
                });

            migrationBuilder.CreateTable(
                name: "JpkDefinitionSchemas",
                schema: "tax",
                columns: table => new
                {
                    DefinitionId = table.Column<int>(type: "int", nullable: false),
                    SchemaId = table.Column<int>(type: "int", nullable: false),
                    Position = table.Column<int>(type: "int", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_JpkDefinitionSchemas", x => new { x.DefinitionId, x.SchemaId });
                    table.ForeignKey(
                        name: "FK_JpkDefinitionSchemas_JpkDefinitions_DefinitionId",
                        column: x => x.DefinitionId,
                        principalSchema: "tax",
                        principalTable: "JpkDefinitions",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Cascade);
                    table.ForeignKey(
                        name: "FK_JpkDefinitionSchemas_JpkSchemas_SchemaId",
                        column: x => x.SchemaId,
                        principalSchema: "tax",
                        principalTable: "JpkSchemas",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.CreateIndex(
                name: "IX_JpkDefinitionChanges_RecordType_RecordId_OccurredAtUtc",
                schema: "audit",
                table: "JpkDefinitionChanges",
                columns: new[] { "RecordType", "RecordId", "OccurredAtUtc" });

            migrationBuilder.CreateIndex(
                name: "IX_JpkDefinitions_Status_Kind_FromPeriod",
                schema: "tax",
                table: "JpkDefinitions",
                columns: new[] { "Status", "Kind", "FromPeriod" });

            migrationBuilder.CreateIndex(
                name: "IX_JpkDefinitionSchemas_SchemaId",
                schema: "tax",
                table: "JpkDefinitionSchemas",
                column: "SchemaId");

            migrationBuilder.CreateIndex(
                name: "IX_JpkSchemas_Sha256_FileName",
                schema: "tax",
                table: "JpkSchemas",
                columns: new[] { "Sha256", "FileName" },
                unique: true);

            migrationBuilder.CreateIndex(
                name: "IX_OwnFields_Place_Name",
                schema: "tax",
                table: "OwnFields",
                columns: new[] { "Place", "Name" },
                unique: true);

            // ADR-089 §6: wczytanego schematu i zatwierdzonej definicji się nie zmienia, a historia zmian jest niezmienna.
            migrationBuilder.Sql("""
                EXEC(N'CREATE TRIGGER tax.TR_JpkSchemas_Immutable
                ON tax.JpkSchemas AFTER UPDATE AS
                BEGIN
                    SET NOCOUNT ON;
                    IF EXISTS (SELECT 1 FROM deleted)
                        THROW 51089, ''JPK schema file is immutable'', 1;
                END;');
                """);
            migrationBuilder.Sql("""
                EXEC(N'CREATE TRIGGER tax.TR_JpkDefinitions_Approved
                ON tax.JpkDefinitions AFTER UPDATE AS
                BEGIN
                    SET NOCOUNT ON;
                    IF EXISTS (SELECT 1 FROM deleted WHERE [Status] = ''Approved'')
                        THROW 51089, ''Approved JPK definition is immutable'', 1;
                END;');
                """);
            migrationBuilder.Sql("""
                EXEC(N'CREATE TRIGGER audit.TR_JpkDefinitionChanges_Immutable
                ON audit.JpkDefinitionChanges AFTER UPDATE, DELETE AS
                BEGIN
                    SET NOCOUNT ON;
                    IF EXISTS (SELECT 1 FROM deleted)
                        THROW 51000, ''JPK definition audit is immutable'', 1;
                END;');
                """);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
            => throw new global::System.NotSupportedException("Schematy i definicje plików JPK oraz historia ich zmian nie są usuwane przez downgrade. Zastosuj nową migrację zachowującą historię.");
    }
}
