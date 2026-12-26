using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Vatowiec.Core.Infrastructure.Persistence.Migrations.Company
{
    /// <inheritdoc />
    public partial class NumberContinuityAdr092 : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<bool>(
                name: "CheckContinuity",
                schema: "doc",
                table: "NumberingSeries",
                type: "bit",
                nullable: false,
                defaultValue: false);

            migrationBuilder.AddColumn<int>(
                name: "DefaultPurchaseVatRateId",
                schema: "core",
                table: "CompanyProfile",
                type: "int",
                nullable: true);

            migrationBuilder.CreateIndex(
                name: "IX_CompanyProfile_DefaultPurchaseVatRateId",
                schema: "core",
                table: "CompanyProfile",
                column: "DefaultPurchaseVatRateId");

            migrationBuilder.AddForeignKey(
                name: "FK_CompanyProfile_VatRates_DefaultPurchaseVatRateId",
                schema: "core",
                table: "CompanyProfile",
                column: "DefaultPurchaseVatRateId",
                principalSchema: "ref",
                principalTable: "VatRates",
                principalColumn: "Id");
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropForeignKey(
                name: "FK_CompanyProfile_VatRates_DefaultPurchaseVatRateId",
                schema: "core",
                table: "CompanyProfile");

            migrationBuilder.DropIndex(
                name: "IX_CompanyProfile_DefaultPurchaseVatRateId",
                schema: "core",
                table: "CompanyProfile");

            migrationBuilder.DropColumn(
                name: "CheckContinuity",
                schema: "doc",
                table: "NumberingSeries");

            migrationBuilder.DropColumn(
                name: "DefaultPurchaseVatRateId",
                schema: "core",
                table: "CompanyProfile");
        }
    }
}
