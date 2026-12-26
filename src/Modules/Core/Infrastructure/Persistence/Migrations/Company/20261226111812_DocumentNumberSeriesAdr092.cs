using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Vatowiec.Core.Infrastructure.Persistence.Migrations.Company
{
    /// <inheritdoc />
    public partial class DocumentNumberSeriesAdr092 : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<int>(
                name: "DocumentNumberSeriesId",
                schema: "doc",
                table: "DocumentKinds",
                type: "int",
                nullable: true);

            migrationBuilder.CreateIndex(
                name: "IX_DocumentKinds_DocumentNumberSeriesId",
                schema: "doc",
                table: "DocumentKinds",
                column: "DocumentNumberSeriesId");

            migrationBuilder.AddForeignKey(
                name: "FK_DocumentKinds_NumberingSeries_DocumentNumberSeriesId",
                schema: "doc",
                table: "DocumentKinds",
                column: "DocumentNumberSeriesId",
                principalSchema: "doc",
                principalTable: "NumberingSeries",
                principalColumn: "Id");
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropForeignKey(
                name: "FK_DocumentKinds_NumberingSeries_DocumentNumberSeriesId",
                schema: "doc",
                table: "DocumentKinds");

            migrationBuilder.DropIndex(
                name: "IX_DocumentKinds_DocumentNumberSeriesId",
                schema: "doc",
                table: "DocumentKinds");

            migrationBuilder.DropColumn(
                name: "DocumentNumberSeriesId",
                schema: "doc",
                table: "DocumentKinds");
        }
    }
}
