using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Vatowiec.Core.Infrastructure.Persistence.Migrations.Company
{
    /// <inheritdoc />
    public partial class DocumentImportJpkFa : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<DateOnly>(
                name: "DateFrom",
                schema: "doc",
                table: "VatRegisterImports",
                type: "date",
                nullable: true);

            migrationBuilder.AddColumn<DateOnly>(
                name: "DateTo",
                schema: "doc",
                table: "VatRegisterImports",
                type: "date",
                nullable: true);

            migrationBuilder.AddColumn<int>(
                name: "DocumentsCompleted",
                schema: "doc",
                table: "VatRegisterImports",
                type: "int",
                nullable: false,
                defaultValue: 0);

            migrationBuilder.AddColumn<DateOnly>(
                name: "ValidFrom",
                schema: "core",
                table: "ContractorAddresses",
                type: "date",
                nullable: true);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropColumn(
                name: "DateFrom",
                schema: "doc",
                table: "VatRegisterImports");

            migrationBuilder.DropColumn(
                name: "DateTo",
                schema: "doc",
                table: "VatRegisterImports");

            migrationBuilder.DropColumn(
                name: "DocumentsCompleted",
                schema: "doc",
                table: "VatRegisterImports");

            migrationBuilder.DropColumn(
                name: "ValidFrom",
                schema: "core",
                table: "ContractorAddresses");
        }
    }
}
