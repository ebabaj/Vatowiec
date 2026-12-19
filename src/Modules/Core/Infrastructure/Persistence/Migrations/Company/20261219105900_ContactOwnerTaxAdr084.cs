using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Vatowiec.Core.Infrastructure.Persistence.Migrations.Company
{
    /// <inheritdoc />
    public partial class ContactOwnerTaxAdr084 : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<string>(
                name: "TaxOfficeCode",
                schema: "core",
                table: "ContractorContacts",
                type: "char(4)",
                nullable: true,
                collation: "Latin1_General_100_BIN2");

            migrationBuilder.CreateTable(
                name: "ContactOwnerTerms",
                schema: "core",
                columns: table => new
                {
                    FromPeriod = table.Column<int>(type: "int", nullable: false),
                    ContactId = table.Column<int>(type: "int", nullable: false),
                    ShareNumerator = table.Column<int>(type: "int", nullable: false),
                    ShareDenominator = table.Column<int>(type: "int", nullable: false),
                    IncomeTaxForm = table.Column<string>(type: "varchar(16)", unicode: false, maxLength: 16, nullable: true),
                    AdvancePayments = table.Column<string>(type: "varchar(16)", unicode: false, maxLength: 16, nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_ContactOwnerTerms", x => new { x.ContactId, x.FromPeriod });
                    table.CheckConstraint("CK_ContactOwnerTerms_Advance", "[AdvancePayments] IS NULL OR [AdvancePayments] IN ('Monthly', 'Quarterly')");
                    table.CheckConstraint("CK_ContactOwnerTerms_Form", "[IncomeTaxForm] IS NULL OR [IncomeTaxForm] IN ('Scale', 'Linear')");
                    table.CheckConstraint("CK_ContactOwnerTerms_FromPeriod", "[FromPeriod] / 100 BETWEEN 2000 AND 9999 AND [FromPeriod] % 100 BETWEEN 1 AND 12");
                    table.CheckConstraint("CK_ContactOwnerTerms_Share", "[ShareDenominator] BETWEEN 1 AND 1000000 AND [ShareNumerator] BETWEEN 0 AND [ShareDenominator]");
                    table.ForeignKey(
                        name: "FK_ContactOwnerTerms_ContractorContacts_ContactId",
                        column: x => x.ContactId,
                        principalSchema: "core",
                        principalTable: "ContractorContacts",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Cascade);
                });

            migrationBuilder.AddCheckConstraint(
                name: "CK_ContractorContacts_TaxOffice",
                schema: "core",
                table: "ContractorContacts",
                sql: "[TaxOfficeCode] IS NULL OR ([TaxOfficeCode] NOT LIKE '%[^0-9]%' AND LEN([TaxOfficeCode]) = 4)");
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropTable(
                name: "ContactOwnerTerms",
                schema: "core");

            migrationBuilder.DropCheckConstraint(
                name: "CK_ContractorContacts_TaxOffice",
                schema: "core",
                table: "ContractorContacts");

            migrationBuilder.DropColumn(
                name: "TaxOfficeCode",
                schema: "core",
                table: "ContractorContacts");
        }
    }
}
