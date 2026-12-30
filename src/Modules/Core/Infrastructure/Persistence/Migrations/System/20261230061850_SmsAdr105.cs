using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Vatowiec.Core.Infrastructure.Persistence.Migrations.System
{
    /// <inheritdoc />
    public partial class SmsAdr105 : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropCheckConstraint(
                name: "CK_CompanyAccess_Permissions",
                schema: "security",
                table: "CompanyAccess");

            migrationBuilder.CreateTable(
                name: "SmsConfiguration",
                schema: "security",
                columns: table => new
                {
                    Id = table.Column<int>(type: "int", nullable: false),
                    ProtectedApiKey = table.Column<byte[]>(type: "varbinary(4000)", nullable: true),
                    KeySavedAtUtc = table.Column<DateTimeOffset>(type: "datetimeoffset", nullable: true),
                    SenderName = table.Column<string>(type: "varchar(11)", nullable: true),
                    RowVersion = table.Column<byte[]>(type: "rowversion", rowVersion: true, nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_SmsConfiguration", x => x.Id);
                    table.CheckConstraint("CK_SmsConfiguration_Singleton", "[Id] = 1");
                });

            migrationBuilder.CreateTable(
                name: "SmsGatewayState",
                schema: "ops",
                columns: table => new
                {
                    Id = table.Column<int>(type: "int", nullable: false),
                    RequestedAtUtc = table.Column<DateTimeOffset>(type: "datetimeoffset", nullable: true),
                    CheckedAtUtc = table.Column<DateTimeOffset>(type: "datetimeoffset", nullable: true),
                    Problem = table.Column<string>(type: "nvarchar(400)", maxLength: 400, nullable: true),
                    Balance = table.Column<decimal>(type: "decimal(18,4)", precision: 18, scale: 4, nullable: true),
                    SenderNames = table.Column<string>(type: "nvarchar(2200)", maxLength: 2200, nullable: true),
                    PartPrice = table.Column<decimal>(type: "decimal(9,4)", precision: 9, scale: 4, nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_SmsGatewayState", x => x.Id);
                    table.CheckConstraint("CK_SmsGatewayState_Singleton", "[Id] = 1");
                });

            migrationBuilder.InsertData(
                schema: "security",
                table: "SmsConfiguration",
                columns: new[] { "Id", "KeySavedAtUtc", "ProtectedApiKey", "SenderName" },
                values: new object[] { 1, null, null, null });

            migrationBuilder.InsertData(
                schema: "ops",
                table: "SmsGatewayState",
                columns: new[] { "Id", "Balance", "CheckedAtUtc", "PartPrice", "Problem", "RequestedAtUtc", "SenderNames" },
                values: new object[] { 1, null, null, null, null, null, null });

            migrationBuilder.AddCheckConstraint(
                name: "CK_CompanyAccess_Permissions",
                schema: "security",
                table: "CompanyAccess",
                sql: "[Permissions] > 0 AND [Permissions] <= 65535");
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropTable(
                name: "SmsConfiguration",
                schema: "security");

            migrationBuilder.DropTable(
                name: "SmsGatewayState",
                schema: "ops");

            migrationBuilder.DropCheckConstraint(
                name: "CK_CompanyAccess_Permissions",
                schema: "security",
                table: "CompanyAccess");

            migrationBuilder.AddCheckConstraint(
                name: "CK_CompanyAccess_Permissions",
                schema: "security",
                table: "CompanyAccess",
                sql: "[Permissions] > 0 AND [Permissions] <= 32767");
        }
    }
}
