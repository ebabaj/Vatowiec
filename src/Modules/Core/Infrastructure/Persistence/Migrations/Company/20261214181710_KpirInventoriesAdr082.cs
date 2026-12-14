using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Vatowiec.Core.Infrastructure.Persistence.Migrations.Company
{
    /// <inheritdoc />
    public partial class KpirInventoriesAdr082 : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.CreateTable(
                name: "KpirInventories",
                schema: "doc",
                columns: table => new
                {
                    Id = table.Column<int>(type: "int", nullable: false)
                        .Annotation("SqlServer:Identity", "1, 1"),
                    Date = table.Column<DateOnly>(type: "date", nullable: false),
                    Reason = table.Column<string>(type: "varchar(16)", unicode: false, maxLength: 16, nullable: false),
                    OwnerName = table.Column<string>(type: "nvarchar(512)", maxLength: 512, nullable: true),
                    Participants = table.Column<string>(type: "nvarchar(1000)", maxLength: 1000, nullable: true),
                    Reduction22p = table.Column<decimal>(type: "decimal(18,2)", precision: 18, scale: 2, nullable: true),
                    ReductionUnpaid = table.Column<decimal>(type: "decimal(18,2)", precision: 18, scale: 2, nullable: true),
                    Notes = table.Column<string>(type: "nvarchar(2000)", maxLength: 2000, nullable: true),
                    CreatedAtUtc = table.Column<DateTimeOffset>(type: "datetimeoffset(7)", nullable: false),
                    UpdatedAtUtc = table.Column<DateTimeOffset>(type: "datetimeoffset(7)", nullable: false),
                    RowVersion = table.Column<byte[]>(type: "rowversion", rowVersion: true, nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_KpirInventories", x => x.Id);
                    table.CheckConstraint("CK_KpirInventories_Reason", "[Reason] IN ('YearStart', 'YearEnd', 'BusinessStart', 'LumpSumLoss', 'PartnerChange', 'ShareChange', 'Liquidation', 'Monthly', 'TaxOffice')");
                });

            migrationBuilder.CreateTable(
                name: "KpirInventoryItems",
                schema: "doc",
                columns: table => new
                {
                    Id = table.Column<int>(type: "int", nullable: false)
                        .Annotation("SqlServer:Identity", "1, 1"),
                    InventoryId = table.Column<int>(type: "int", nullable: false),
                    Ordinal = table.Column<int>(type: "int", nullable: false),
                    Kind = table.Column<string>(type: "varchar(16)", unicode: false, maxLength: 16, nullable: false),
                    Name = table.Column<string>(type: "nvarchar(1000)", maxLength: 1000, nullable: false),
                    Unit = table.Column<string>(type: "nvarchar(32)", maxLength: 32, nullable: true),
                    Quantity = table.Column<decimal>(type: "decimal(19,4)", precision: 19, scale: 4, nullable: true),
                    UnitPrice = table.Column<decimal>(type: "decimal(18,2)", precision: 18, scale: 2, nullable: true),
                    OriginalUnitPrice = table.Column<decimal>(type: "decimal(18,2)", precision: 18, scale: 2, nullable: true),
                    IsForeign = table.Column<bool>(type: "bit", nullable: false),
                    ForeignOwner = table.Column<string>(type: "nvarchar(512)", maxLength: 512, nullable: true),
                    Notes = table.Column<string>(type: "nvarchar(1000)", maxLength: 1000, nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_KpirInventoryItems", x => x.Id);
                    table.CheckConstraint("CK_KpirInventoryItems_Kind", "[Kind] IN ('TradeGoods', 'Materials', 'SemiFinished', 'WorkInProgress', 'FinishedGoods', 'Rejects', 'Waste', 'Currency', 'Animals')");
                    table.ForeignKey(
                        name: "FK_KpirInventoryItems_KpirInventories_InventoryId",
                        column: x => x.InventoryId,
                        principalSchema: "doc",
                        principalTable: "KpirInventories",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Cascade);
                });

            migrationBuilder.CreateIndex(
                name: "IX_KpirInventories_Date",
                schema: "doc",
                table: "KpirInventories",
                column: "Date");

            migrationBuilder.CreateIndex(
                name: "IX_KpirInventoryItems_InventoryId_Ordinal",
                schema: "doc",
                table: "KpirInventoryItems",
                columns: new[] { "InventoryId", "Ordinal" },
                unique: true);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropTable(
                name: "KpirInventoryItems",
                schema: "doc");

            migrationBuilder.DropTable(
                name: "KpirInventories",
                schema: "doc");
        }
    }
}
