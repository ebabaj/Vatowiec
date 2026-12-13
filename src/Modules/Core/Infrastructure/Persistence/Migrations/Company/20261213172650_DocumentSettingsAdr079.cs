using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Vatowiec.Core.Infrastructure.Persistence.Migrations.Company
{
    /// <inheritdoc />
    public partial class DocumentSettingsAdr079 : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<string>(
                name: "DocumentHiddenFields",
                schema: "core",
                table: "CompanyProfile",
                type: "nvarchar(400)",
                maxLength: 400,
                nullable: true);

            migrationBuilder.AddColumn<byte>(
                name: "DocumentPriceDecimals",
                schema: "core",
                table: "CompanyProfile",
                type: "tinyint",
                nullable: false,
                defaultValue: (byte)2);

            migrationBuilder.AddColumn<byte>(
                name: "DocumentQuantityDecimals",
                schema: "core",
                table: "CompanyProfile",
                type: "tinyint",
                nullable: false,
                defaultValue: (byte)2);

            migrationBuilder.AddCheckConstraint(
                name: "CK_CompanyProfile_DocumentDecimals",
                schema: "core",
                table: "CompanyProfile",
                sql: "[DocumentQuantityDecimals] <= 6 AND [DocumentPriceDecimals] <= 8");
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropCheckConstraint(
                name: "CK_CompanyProfile_DocumentDecimals",
                schema: "core",
                table: "CompanyProfile");

            migrationBuilder.DropColumn(
                name: "DocumentHiddenFields",
                schema: "core",
                table: "CompanyProfile");

            migrationBuilder.DropColumn(
                name: "DocumentPriceDecimals",
                schema: "core",
                table: "CompanyProfile");

            migrationBuilder.DropColumn(
                name: "DocumentQuantityDecimals",
                schema: "core",
                table: "CompanyProfile");
        }
    }
}
