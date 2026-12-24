using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Vatowiec.Core.Infrastructure.Persistence.Migrations.Company
{
    /// <inheritdoc />
    public partial class LegacyReceiptInvoicesAdr080 : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<bool>(
                name: "IsReceiptInvoice",
                schema: "legacy",
                table: "Mappings",
                type: "bit",
                nullable: false,
                defaultValue: false);

            migrationBuilder.AddCheckConstraint(
                name: "CK_Mappings_ReceiptInvoice",
                schema: "legacy",
                table: "Mappings",
                sql: "[IsReceiptInvoice] = 0 OR [Kind] = 'DocumentKind'");
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropCheckConstraint(
                name: "CK_Mappings_ReceiptInvoice",
                schema: "legacy",
                table: "Mappings");

            migrationBuilder.DropColumn(
                name: "IsReceiptInvoice",
                schema: "legacy",
                table: "Mappings");
        }
    }
}
