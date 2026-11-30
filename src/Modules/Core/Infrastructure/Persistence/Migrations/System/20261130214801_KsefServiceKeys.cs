using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Vatowiec.Core.Infrastructure.Persistence.Migrations.System
{
    /// <inheritdoc />
    public partial class KsefServiceKeys : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.CreateTable(
                name: "KsefSchedules",
                schema: "ops",
                columns: table => new
                {
                    CompanyId = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    NextRunAtUtc = table.Column<DateTimeOffset>(type: "datetimeoffset", nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_KsefSchedules", x => x.CompanyId);
                });

            migrationBuilder.CreateTable(
                name: "ServiceKeys",
                schema: "ops",
                columns: table => new
                {
                    Purpose = table.Column<string>(type: "varchar(30)", nullable: false),
                    PublicKey = table.Column<byte[]>(type: "varbinary(2048)", nullable: false),
                    KeyId = table.Column<string>(type: "char(44)", nullable: false),
                    CreatedAtUtc = table.Column<DateTimeOffset>(type: "datetimeoffset", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_ServiceKeys", x => x.Purpose);
                    table.CheckConstraint("CK_ServiceKeys_KeyId", "LEN([KeyId]) = 44");
                });

            migrationBuilder.CreateIndex(
                name: "IX_KsefSchedules_NextRunAtUtc",
                schema: "ops",
                table: "KsefSchedules",
                column: "NextRunAtUtc");
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropTable(
                name: "KsefSchedules",
                schema: "ops");

            migrationBuilder.DropTable(
                name: "ServiceKeys",
                schema: "ops");
        }
    }
}
