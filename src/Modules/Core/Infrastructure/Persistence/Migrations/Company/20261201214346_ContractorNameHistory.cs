using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Vatowiec.Core.Infrastructure.Persistence.Migrations.Company
{
    /// <summary>
    /// ADR-050: historia nazwy kontrahenta. Nazwa przechodzi do core.ContractorNames
    /// (wpis z datą „obowiązuje od”, do 512 znaków); core.Contractors.Name staje się kolumną
    /// wyliczaną funkcją core.ContractorNameOn — nazwą obowiązującą dziś, bez drugiej kopii.
    /// Istniejące nazwy dostają datę 1900-01-01 („od zawsze”).
    /// </summary>
    public partial class ContractorNameHistory : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.CreateTable(
                name: "ContractorNames",
                schema: "core",
                columns: table => new
                {
                    Id = table.Column<int>(type: "int", nullable: false)
                        .Annotation("SqlServer:Identity", "1, 1"),
                    ContractorId = table.Column<int>(type: "int", nullable: false),
                    ValidFrom = table.Column<DateOnly>(type: "date", nullable: false),
                    Name = table.Column<string>(type: "nvarchar(512)", maxLength: 512, nullable: false),
                    CreatedAtUtc = table.Column<DateTimeOffset>(type: "datetimeoffset", nullable: false),
                    UpdatedAtUtc = table.Column<DateTimeOffset>(type: "datetimeoffset", nullable: false),
                    RowVersion = table.Column<byte[]>(type: "rowversion", rowVersion: true, nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_ContractorNames", x => x.Id);
                    table.CheckConstraint("CK_ContractorNames_Dates", "[UpdatedAtUtc] >= [CreatedAtUtc]");
                    table.CheckConstraint("CK_ContractorNames_Name", "LEN(LTRIM(RTRIM([Name]))) > 0");
                    table.CheckConstraint("CK_ContractorNames_ValidFrom", "[ValidFrom] >= '19000101'");
                    table.ForeignKey(
                        name: "FK_ContractorNames_Contractors_ContractorId",
                        column: x => x.ContractorId,
                        principalSchema: "core",
                        principalTable: "Contractors",
                        principalColumn: "Id");
                });

            migrationBuilder.CreateIndex(
                name: "IX_ContractorNames_ContractorId_ValidFrom",
                schema: "core",
                table: "ContractorNames",
                columns: new[] { "ContractorId", "ValidFrom" },
                unique: true);

            migrationBuilder.Sql("""
                INSERT core.ContractorNames (ContractorId, ValidFrom, Name, CreatedAtUtc, UpdatedAtUtc)
                SELECT Id, '19000101', Name, CreatedAtUtc, UpdatedAtUtc FROM core.Contractors;
                """);

            migrationBuilder.DropCheckConstraint(
                name: "CK_Contractors_Name",
                schema: "core",
                table: "Contractors");

            migrationBuilder.DropColumn(
                name: "Name",
                schema: "core",
                table: "Contractors");

            // Nazwa na dzień: wpis z największą datą nie późniejszą od dnia; dzień wcześniejszy
            // od wszystkich wpisów — najwcześniejszy wpis. Bez dnia — dziś w czasie polskim.
            // Ta sama reguła jest w ContractorHistory.NameOn.
            migrationBuilder.Sql("""
                CREATE FUNCTION core.ContractorNameOn(@ContractorId int, @Day date)
                RETURNS nvarchar(512)
                AS
                BEGIN
                    DECLARE @on date = COALESCE(@Day, CAST(SYSDATETIMEOFFSET() AT TIME ZONE 'Central European Standard Time' AS date));
                    RETURN COALESCE(
                        (SELECT TOP (1) Name FROM core.ContractorNames
                         WHERE ContractorId = @ContractorId AND ValidFrom <= @on ORDER BY ValidFrom DESC),
                        (SELECT TOP (1) Name FROM core.ContractorNames
                         WHERE ContractorId = @ContractorId ORDER BY ValidFrom));
                END;
                """);

            migrationBuilder.Sql("ALTER TABLE core.Contractors ADD [Name] AS [core].[ContractorNameOn]([Id], NULL);");
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.Sql("ALTER TABLE core.Contractors DROP COLUMN [Name];");

            migrationBuilder.AddColumn<string>(
                name: "Name",
                schema: "core",
                table: "Contractors",
                type: "nvarchar(256)",
                maxLength: 256,
                nullable: false,
                defaultValue: "");

            migrationBuilder.Sql("UPDATE core.Contractors SET Name = LEFT(COALESCE(core.ContractorNameOn(Id, NULL), N'?'), 256);");

            migrationBuilder.Sql("DROP FUNCTION core.ContractorNameOn;");

            migrationBuilder.AddCheckConstraint(
                name: "CK_Contractors_Name",
                schema: "core",
                table: "Contractors",
                sql: "LEN(LTRIM(RTRIM([Name]))) > 0");

            migrationBuilder.DropTable(
                name: "ContractorNames",
                schema: "core");
        }
    }
}
