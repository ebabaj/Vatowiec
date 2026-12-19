using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Vatowiec.Core.Infrastructure.Persistence.Migrations.Company
{
    /// <inheritdoc />
    public partial class LegacyAssetsAdr080 : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<int>(
                name: "DocumentId",
                schema: "asset",
                table: "AssetWriteOffs",
                type: "int",
                nullable: true);

            migrationBuilder.CreateIndex(
                name: "IX_AssetWriteOffs_DocumentId",
                schema: "asset",
                table: "AssetWriteOffs",
                column: "DocumentId");

            migrationBuilder.AddCheckConstraint(
                name: "CK_AssetWriteOffs_Document",
                schema: "asset",
                table: "AssetWriteOffs",
                sql: "[DocumentId] IS NULL OR [Kind] = 'Opening'");

            migrationBuilder.AddForeignKey(
                name: "FK_AssetWriteOffs_Documents_DocumentId",
                schema: "asset",
                table: "AssetWriteOffs",
                column: "DocumentId",
                principalSchema: "doc",
                principalTable: "Documents",
                principalColumn: "Id");
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropForeignKey(
                name: "FK_AssetWriteOffs_Documents_DocumentId",
                schema: "asset",
                table: "AssetWriteOffs");

            migrationBuilder.DropIndex(
                name: "IX_AssetWriteOffs_DocumentId",
                schema: "asset",
                table: "AssetWriteOffs");

            migrationBuilder.DropCheckConstraint(
                name: "CK_AssetWriteOffs_Document",
                schema: "asset",
                table: "AssetWriteOffs");

            migrationBuilder.DropColumn(
                name: "DocumentId",
                schema: "asset",
                table: "AssetWriteOffs");
        }
    }
}
