using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Vatowiec.Core.Infrastructure.Persistence.Migrations.Files
{
    /// <inheritdoc />
    public partial class FileStoreInitialAdr073 : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.EnsureSchema(
                name: "files");

            migrationBuilder.CreateTable(
                name: "Files",
                schema: "files",
                columns: table => new
                {
                    Sha256 = table.Column<byte[]>(type: "binary(32)", nullable: false),
                    Content = table.Column<byte[]>(type: "varbinary(max)", nullable: false),
                    Size = table.Column<long>(type: "bigint", nullable: false),
                    ContentType = table.Column<string>(type: "varchar(100)", nullable: true),
                    FileName = table.Column<string>(type: "nvarchar(260)", maxLength: 260, nullable: true),
                    ActorId = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    ActorIssuerId = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    ActorName = table.Column<string>(type: "nvarchar(256)", maxLength: 256, nullable: false),
                    CreatedAtUtc = table.Column<DateTimeOffset>(type: "datetimeoffset(7)", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_Files", x => x.Sha256);
                    table.CheckConstraint("CK_Files_Size", "[Size] = DATALENGTH([Content])");
                });

            migrationBuilder.CreateTable(
                name: "Store",
                schema: "files",
                columns: table => new
                {
                    Id = table.Column<byte>(type: "tinyint", nullable: false),
                    CompanyId = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    Year = table.Column<short>(type: "smallint", nullable: false),
                    OperationId = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    CreatedAtUtc = table.Column<DateTimeOffset>(type: "datetimeoffset(7)", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_Store", x => x.Id);
                    table.CheckConstraint("CK_Store_Single", "[Id] = 1");
                    table.CheckConstraint("CK_Store_Year", "[Year] BETWEEN 2000 AND 9999");
                });

            // ADR-073: plik w magazynie jest niezmienny; tożsamości bazy nie zmienia się ani nie usuwa.
            migrationBuilder.Sql(@"
                CREATE TRIGGER files.TR_Files_Immutable
                ON files.Files AFTER UPDATE AS
                BEGIN
                    SET NOCOUNT ON;
                    THROW 51073, N'Plik w magazynie jest niezmienny.', 1;
                END;");
            migrationBuilder.Sql(@"
                CREATE TRIGGER files.TR_Store_Immutable
                ON files.Store AFTER UPDATE, DELETE AS
                BEGIN
                    SET NOCOUNT ON;
                    THROW 51074, N'Tożsamości bazy plików nie zmienia się.', 1;
                END;");
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.Sql("DROP TRIGGER IF EXISTS files.TR_Files_Immutable;");
            migrationBuilder.Sql("DROP TRIGGER IF EXISTS files.TR_Store_Immutable;");
            migrationBuilder.DropTable(
                name: "Files",
                schema: "files");

            migrationBuilder.DropTable(
                name: "Store",
                schema: "files");
        }
    }
}
