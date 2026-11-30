using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Vatowiec.Core.Infrastructure.Persistence.Migrations.System
{
    /// <inheritdoc />
    public partial class GusNameMatchThreshold : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<byte>(
                name: "NameMatchThreshold",
                schema: "security",
                table: "GusConfiguration",
                type: "tinyint",
                nullable: false,
                defaultValue: (byte)50);

            migrationBuilder.AddCheckConstraint(
                name: "CK_GusConfiguration_NameMatchThreshold",
                schema: "security",
                table: "GusConfiguration",
                sql: "[NameMatchThreshold] BETWEEN 1 AND 100");
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropCheckConstraint(
                name: "CK_GusConfiguration_NameMatchThreshold",
                schema: "security",
                table: "GusConfiguration");

            migrationBuilder.DropColumn(
                name: "NameMatchThreshold",
                schema: "security",
                table: "GusConfiguration");
        }
    }
}
