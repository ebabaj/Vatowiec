using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Vatowiec.Core.Infrastructure.Persistence.Migrations.Company
{
    /// <inheritdoc />
    public partial class TaxRulesAdr086 : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<string>(
                name: "Method",
                schema: "core",
                table: "LumpSumYears",
                type: "varchar(16)",
                unicode: false,
                maxLength: 16,
                nullable: true);

            migrationBuilder.AddColumn<string>(
                name: "Method",
                schema: "tax",
                table: "LumpSumCalculations",
                type: "varchar(16)",
                unicode: false,
                maxLength: 16,
                nullable: true);

            migrationBuilder.AddColumn<string>(
                name: "RulesJson",
                schema: "tax",
                table: "LumpSumCalculations",
                type: "nvarchar(max)",
                nullable: true);

            migrationBuilder.AddColumn<string>(
                name: "StepsJson",
                schema: "tax",
                table: "LumpSumCalculations",
                type: "nvarchar(max)",
                nullable: true);

            migrationBuilder.AddColumn<string>(
                name: "RulesJson",
                schema: "tax",
                table: "IncomeTaxCalculations",
                type: "nvarchar(max)",
                nullable: true);

            migrationBuilder.AddColumn<string>(
                name: "StepsJson",
                schema: "tax",
                table: "IncomeTaxCalculations",
                type: "nvarchar(max)",
                nullable: true);

            migrationBuilder.CreateTable(
                name: "TaxOwnValues",
                schema: "core",
                columns: table => new
                {
                    Id = table.Column<int>(type: "int", nullable: false)
                        .Annotation("SqlServer:Identity", "1, 1"),
                    ContactId = table.Column<int>(type: "int", nullable: false),
                    Year = table.Column<short>(type: "smallint", nullable: false),
                    Month = table.Column<byte>(type: "tinyint", nullable: true),
                    Name = table.Column<string>(type: "nvarchar(64)", maxLength: 64, nullable: false),
                    Amount = table.Column<decimal>(type: "decimal(18,4)", precision: 18, scale: 4, nullable: false),
                    Notes = table.Column<string>(type: "nvarchar(2000)", maxLength: 2000, nullable: true),
                    CreatedAtUtc = table.Column<DateTimeOffset>(type: "datetimeoffset(7)", nullable: false),
                    UpdatedAtUtc = table.Column<DateTimeOffset>(type: "datetimeoffset(7)", nullable: false),
                    RowVersion = table.Column<byte[]>(type: "rowversion", rowVersion: true, nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_TaxOwnValues", x => x.Id);
                    table.CheckConstraint("CK_TaxOwnValues_Month", "[Month] IS NULL OR [Month] BETWEEN 1 AND 12");
                    table.CheckConstraint("CK_TaxOwnValues_Year", "[Year] BETWEEN 2000 AND 9999");
                    table.ForeignKey(
                        name: "FK_TaxOwnValues_ContractorContacts_ContactId",
                        column: x => x.ContactId,
                        principalSchema: "core",
                        principalTable: "ContractorContacts",
                        principalColumn: "Id");
                });

            migrationBuilder.AddCheckConstraint(
                name: "CK_LumpSumYears_Method",
                schema: "core",
                table: "LumpSumYears",
                sql: "[Method] IS NULL OR [Method] IN ('YearToDate', 'SeparateCarry', 'Separate')");

            migrationBuilder.AddCheckConstraint(
                name: "CK_LumpSumCalculations_Method",
                schema: "tax",
                table: "LumpSumCalculations",
                sql: "[Method] IS NULL OR [Method] IN ('YearToDate', 'SeparateCarry', 'Separate')");

            migrationBuilder.AddCheckConstraint(
                name: "CK_LumpSumCalculations_Rules",
                schema: "tax",
                table: "LumpSumCalculations",
                sql: "([RulesJson] IS NULL OR ISJSON([RulesJson]) = 1) AND ([StepsJson] IS NULL OR ISJSON([StepsJson]) = 1)");

            migrationBuilder.AddCheckConstraint(
                name: "CK_IncomeTaxCalculations_Rules",
                schema: "tax",
                table: "IncomeTaxCalculations",
                sql: "([RulesJson] IS NULL OR ISJSON([RulesJson]) = 1) AND ([StepsJson] IS NULL OR ISJSON([StepsJson]) = 1)");

            migrationBuilder.CreateIndex(
                name: "IX_TaxOwnValues_ContactId_Year_Name_Month",
                schema: "core",
                table: "TaxOwnValues",
                columns: new[] { "ContactId", "Year", "Name", "Month" },
                unique: true);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropTable(
                name: "TaxOwnValues",
                schema: "core");

            migrationBuilder.DropCheckConstraint(
                name: "CK_LumpSumYears_Method",
                schema: "core",
                table: "LumpSumYears");

            migrationBuilder.DropCheckConstraint(
                name: "CK_LumpSumCalculations_Method",
                schema: "tax",
                table: "LumpSumCalculations");

            migrationBuilder.DropCheckConstraint(
                name: "CK_LumpSumCalculations_Rules",
                schema: "tax",
                table: "LumpSumCalculations");

            migrationBuilder.DropCheckConstraint(
                name: "CK_IncomeTaxCalculations_Rules",
                schema: "tax",
                table: "IncomeTaxCalculations");

            migrationBuilder.DropColumn(
                name: "Method",
                schema: "core",
                table: "LumpSumYears");

            migrationBuilder.DropColumn(
                name: "Method",
                schema: "tax",
                table: "LumpSumCalculations");

            migrationBuilder.DropColumn(
                name: "RulesJson",
                schema: "tax",
                table: "LumpSumCalculations");

            migrationBuilder.DropColumn(
                name: "StepsJson",
                schema: "tax",
                table: "LumpSumCalculations");

            migrationBuilder.DropColumn(
                name: "RulesJson",
                schema: "tax",
                table: "IncomeTaxCalculations");

            migrationBuilder.DropColumn(
                name: "StepsJson",
                schema: "tax",
                table: "IncomeTaxCalculations");
        }
    }
}
