using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Vatowiec.Core.Infrastructure.Persistence.Migrations.Company
{
    /// <inheritdoc />
    public partial class SmsTemplatesAdr105 : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<DateTimeOffset>(
                name: "ChangedAtUtc",
                schema: "core",
                table: "SmsSettings",
                type: "datetimeoffset",
                nullable: true);

            migrationBuilder.AddColumn<string>(
                name: "DateFormat",
                schema: "core",
                table: "SmsSettings",
                type: "varchar(20)",
                nullable: true);

            migrationBuilder.CreateTable(
                name: "SmsItems",
                schema: "core",
                columns: table => new
                {
                    Code = table.Column<string>(type: "varchar(40)", nullable: false, collation: "Latin1_General_100_BIN2"),
                    Position = table.Column<int>(type: "int", nullable: false),
                    Name = table.Column<string>(type: "nvarchar(60)", maxLength: 60, nullable: false),
                    Type = table.Column<string>(type: "varchar(10)", nullable: false, collation: "Latin1_General_100_BIN2"),
                    Thousands = table.Column<string>(type: "nvarchar(1)", maxLength: 1, nullable: false),
                    Decimals = table.Column<byte>(type: "tinyint", nullable: false),
                    DecimalSeparator = table.Column<string>(type: "nvarchar(1)", maxLength: 1, nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_SmsItems", x => x.Code);
                    table.CheckConstraint("CK_SmsItems_Decimals", "[Decimals] <= 2");
                    table.CheckConstraint("CK_SmsItems_Name", "LEN(LTRIM(RTRIM([Name]))) > 0");
                    table.CheckConstraint("CK_SmsItems_Type", "[Type] IN ('Amount', 'Text', 'Date')");
                });

            migrationBuilder.CreateTable(
                name: "SmsTemplates",
                schema: "core",
                columns: table => new
                {
                    Id = table.Column<int>(type: "int", nullable: false)
                        .Annotation("SqlServer:Identity", "1, 1"),
                    Name = table.Column<string>(type: "nvarchar(100)", maxLength: 100, nullable: false),
                    Content = table.Column<string>(type: "nvarchar(4000)", maxLength: 4000, nullable: false),
                    IsDefault = table.Column<bool>(type: "bit", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_SmsTemplates", x => x.Id);
                    table.CheckConstraint("CK_SmsTemplates_Name", "LEN(LTRIM(RTRIM([Name]))) > 0");
                });

            migrationBuilder.CreateIndex(
                name: "IX_SmsTemplates_IsDefault",
                schema: "core",
                table: "SmsTemplates",
                column: "IsDefault",
                unique: true,
                filter: "[IsDefault] = 1");

            migrationBuilder.CreateIndex(
                name: "IX_SmsTemplates_Name",
                schema: "core",
                table: "SmsTemplates",
                column: "Name",
                unique: true);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropTable(
                name: "SmsItems",
                schema: "core");

            migrationBuilder.DropTable(
                name: "SmsTemplates",
                schema: "core");

            migrationBuilder.DropColumn(
                name: "ChangedAtUtc",
                schema: "core",
                table: "SmsSettings");

            migrationBuilder.DropColumn(
                name: "DateFormat",
                schema: "core",
                table: "SmsSettings");
        }
    }
}
