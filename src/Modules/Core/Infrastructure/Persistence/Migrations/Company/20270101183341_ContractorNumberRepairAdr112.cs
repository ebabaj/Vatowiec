using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Vatowiec.Core.Infrastructure.Persistence.Migrations.Company
{
    /// <inheritdoc />
    public partial class ContractorNumberRepairAdr112 : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<bool>(
                name: "IsVatEu",
                schema: "legacy",
                table: "ContractorDecisions",
                type: "bit",
                nullable: true);

            migrationBuilder.CreateTable(
                name: "DocumentPartyNumbers",
                schema: "doc",
                columns: table => new
                {
                    Id = table.Column<int>(type: "int", nullable: false)
                        .Annotation("SqlServer:Identity", "1, 1"),
                    DocumentId = table.Column<int>(type: "int", nullable: false),
                    ContractorId = table.Column<int>(type: "int", nullable: false),
                    TaxId = table.Column<string>(type: "nvarchar(100)", maxLength: 100, nullable: true),
                    VatEuId = table.Column<string>(type: "nvarchar(100)", maxLength: 100, nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_DocumentPartyNumbers", x => x.Id);
                    table.ForeignKey(
                        name: "FK_DocumentPartyNumbers_Contractors_ContractorId",
                        column: x => x.ContractorId,
                        principalSchema: "core",
                        principalTable: "Contractors",
                        principalColumn: "Id");
                    table.ForeignKey(
                        name: "FK_DocumentPartyNumbers_Documents_DocumentId",
                        column: x => x.DocumentId,
                        principalSchema: "doc",
                        principalTable: "Documents",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Cascade);
                });

            migrationBuilder.CreateIndex(
                name: "IX_DocumentPartyNumbers_ContractorId",
                schema: "doc",
                table: "DocumentPartyNumbers",
                column: "ContractorId");

            migrationBuilder.CreateIndex(
                name: "IX_DocumentPartyNumbers_DocumentId_ContractorId",
                schema: "doc",
                table: "DocumentPartyNumbers",
                columns: new[] { "DocumentId", "ContractorId" },
                unique: true);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropTable(
                name: "DocumentPartyNumbers",
                schema: "doc");

            migrationBuilder.DropColumn(
                name: "IsVatEu",
                schema: "legacy",
                table: "ContractorDecisions");
        }
    }
}
