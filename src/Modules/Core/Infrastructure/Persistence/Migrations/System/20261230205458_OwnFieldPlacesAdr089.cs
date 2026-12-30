using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Vatowiec.Core.Infrastructure.Persistence.Migrations.System
{
    /// <inheritdoc />
    public partial class OwnFieldPlacesAdr089 : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropCheckConstraint(
                name: "CK_OwnFields_Place",
                schema: "tax",
                table: "OwnFields");

            migrationBuilder.AddCheckConstraint(
                name: "CK_OwnFields_Place",
                schema: "tax",
                table: "OwnFields",
                sql: "[Place] IN ('Document', 'DocumentLine', 'Contractor', 'Address', 'Contact', 'BankAccount', 'Product', 'ProductGroup', 'Asset', 'Kpir', 'Revenue', 'VatEntry', 'Inventory', 'File')");
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropCheckConstraint(
                name: "CK_OwnFields_Place",
                schema: "tax",
                table: "OwnFields");

            migrationBuilder.AddCheckConstraint(
                name: "CK_OwnFields_Place",
                schema: "tax",
                table: "OwnFields",
                sql: "[Place] IN ('File', 'Kpir', 'Revenue', 'Asset', 'Contractor')");
        }
    }
}
