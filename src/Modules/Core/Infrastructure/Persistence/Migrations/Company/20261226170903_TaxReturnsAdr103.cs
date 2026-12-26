using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Vatowiec.Core.Infrastructure.Persistence.Migrations.Company
{
    /// <inheritdoc />
    public partial class TaxReturnsAdr103 : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.CreateTable(
                name: "ReturnEntries",
                schema: "tax",
                columns: table => new
                {
                    Id = table.Column<int>(type: "int", nullable: false)
                        .Annotation("SqlServer:Identity", "1, 1"),
                    ContactId = table.Column<int>(type: "int", nullable: false),
                    Year = table.Column<short>(type: "smallint", nullable: false),
                    Form = table.Column<string>(type: "varchar(10)", nullable: false, collation: "Latin1_General_100_BIN2"),
                    Field = table.Column<string>(type: "varchar(80)", nullable: false, collation: "Latin1_General_100_BIN2"),
                    Value = table.Column<string>(type: "nvarchar(4000)", maxLength: 4000, nullable: false),
                    CreatedAtUtc = table.Column<DateTimeOffset>(type: "datetimeoffset(7)", nullable: false),
                    UpdatedAtUtc = table.Column<DateTimeOffset>(type: "datetimeoffset(7)", nullable: false),
                    RowVersion = table.Column<byte[]>(type: "rowversion", rowVersion: true, nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_ReturnEntries", x => x.Id);
                    table.CheckConstraint("CK_ReturnEntries_Value", "LEN(LTRIM(RTRIM([Value]))) > 0");
                    table.CheckConstraint("CK_ReturnEntries_Year", "[Year] BETWEEN 2000 AND 9998");
                });

            migrationBuilder.CreateIndex(
                name: "IX_ReturnEntries_ContactId_Year_Form_Field",
                schema: "tax",
                table: "ReturnEntries",
                columns: new[] { "ContactId", "Year", "Form", "Field" },
                unique: true);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropTable(
                name: "ReturnEntries",
                schema: "tax");
        }
    }
}
