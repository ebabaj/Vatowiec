using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Vatowiec.Core.Infrastructure.Persistence.Migrations.Company
{
    /// <inheritdoc />
    public partial class DeclarationEntriesAdr075 : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<int>(
                name: "CorrectsDeclarationId",
                schema: "tax",
                table: "Declarations",
                type: "int",
                nullable: true);

            migrationBuilder.CreateTable(
                name: "DeclarationEntries",
                schema: "tax",
                columns: table => new
                {
                    Id = table.Column<int>(type: "int", nullable: false)
                        .Annotation("SqlServer:Identity", "1, 1"),
                    DeclarationId = table.Column<int>(type: "int", nullable: false),
                    EntryId = table.Column<int>(type: "int", nullable: false),
                    Register = table.Column<string>(type: "varchar(16)", nullable: false, collation: "Latin1_General_100_BIN2"),
                    LineNumber = table.Column<int>(type: "int", nullable: false),
                    KsefMarker = table.Column<string>(type: "varchar(64)", nullable: true, collation: "Latin1_General_100_BIN2")
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_DeclarationEntries", x => x.Id);
                    table.CheckConstraint("CK_DeclarationEntries_LineNumber", "[LineNumber] > 0");
                    table.CheckConstraint("CK_DeclarationEntries_Register", "[Register] IN ('Sale', 'Purchase')");
                    table.ForeignKey(
                        name: "FK_DeclarationEntries_Declarations_DeclarationId",
                        column: x => x.DeclarationId,
                        principalSchema: "tax",
                        principalTable: "Declarations",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Cascade);
                });

            migrationBuilder.CreateIndex(
                name: "IX_Declarations_CorrectsDeclarationId",
                schema: "tax",
                table: "Declarations",
                column: "CorrectsDeclarationId");

            migrationBuilder.CreateIndex(
                name: "IX_DeclarationEntries_DeclarationId_EntryId",
                schema: "tax",
                table: "DeclarationEntries",
                columns: new[] { "DeclarationId", "EntryId" },
                unique: true);

            migrationBuilder.CreateIndex(
                name: "IX_DeclarationEntries_EntryId",
                schema: "tax",
                table: "DeclarationEntries",
                column: "EntryId");

            migrationBuilder.AddForeignKey(
                name: "FK_Declarations_Declarations_CorrectsDeclarationId",
                schema: "tax",
                table: "Declarations",
                column: "CorrectsDeclarationId",
                principalSchema: "tax",
                principalTable: "Declarations",
                principalColumn: "Id");
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropForeignKey(
                name: "FK_Declarations_Declarations_CorrectsDeclarationId",
                schema: "tax",
                table: "Declarations");

            migrationBuilder.DropTable(
                name: "DeclarationEntries",
                schema: "tax");

            migrationBuilder.DropIndex(
                name: "IX_Declarations_CorrectsDeclarationId",
                schema: "tax",
                table: "Declarations");

            migrationBuilder.DropColumn(
                name: "CorrectsDeclarationId",
                schema: "tax",
                table: "Declarations");
        }
    }
}
