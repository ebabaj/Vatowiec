using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Vatowiec.Core.Infrastructure.Persistence.Migrations.Company
{
    /// <inheritdoc />
    public partial class OwnFieldsAdr089 : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.CreateTable(
                name: "DeclarationDefinitions",
                schema: "tax",
                columns: table => new
                {
                    DeclarationId = table.Column<int>(type: "int", nullable: false),
                    DefinitionId = table.Column<int>(type: "int", nullable: true),
                    Name = table.Column<string>(type: "nvarchar(200)", maxLength: 200, nullable: false),
                    AuthData = table.Column<bool>(type: "bit", nullable: false),
                    ContentJson = table.Column<string>(type: "nvarchar(max)", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_DeclarationDefinitions", x => x.DeclarationId);
                    table.CheckConstraint("CK_DeclarationDefinitions_Json", "ISJSON([ContentJson]) = 1");
                    table.ForeignKey(
                        name: "FK_DeclarationDefinitions_Declarations_DeclarationId",
                        column: x => x.DeclarationId,
                        principalSchema: "tax",
                        principalTable: "Declarations",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Cascade);
                });

            migrationBuilder.CreateTable(
                name: "OwnFieldValues",
                schema: "core",
                columns: table => new
                {
                    Id = table.Column<int>(type: "int", nullable: false)
                        .Annotation("SqlServer:Identity", "1, 1"),
                    Name = table.Column<string>(type: "nvarchar(64)", maxLength: 64, nullable: false),
                    KpirEntryId = table.Column<int>(type: "int", nullable: true),
                    RevenueEntryId = table.Column<int>(type: "int", nullable: true),
                    AssetId = table.Column<int>(type: "int", nullable: true),
                    ContractorId = table.Column<int>(type: "int", nullable: true),
                    Amount = table.Column<decimal>(type: "decimal(24,8)", precision: 24, scale: 8, nullable: true),
                    Text = table.Column<string>(type: "nvarchar(2000)", maxLength: 2000, nullable: true),
                    Date = table.Column<DateOnly>(type: "date", nullable: true),
                    CreatedAtUtc = table.Column<DateTimeOffset>(type: "datetimeoffset(7)", nullable: false),
                    UpdatedAtUtc = table.Column<DateTimeOffset>(type: "datetimeoffset(7)", nullable: false),
                    RowVersion = table.Column<byte[]>(type: "rowversion", rowVersion: true, nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_OwnFieldValues", x => x.Id);
                    table.CheckConstraint("CK_OwnFieldValues_Record", "(CASE WHEN [KpirEntryId] IS NULL THEN 0 ELSE 1 END + CASE WHEN [RevenueEntryId] IS NULL THEN 0 ELSE 1 END + CASE WHEN [AssetId] IS NULL THEN 0 ELSE 1 END + CASE WHEN [ContractorId] IS NULL THEN 0 ELSE 1 END) = 1");
                    table.CheckConstraint("CK_OwnFieldValues_Value", "[Amount] IS NOT NULL OR [Text] IS NOT NULL OR [Date] IS NOT NULL");
                    table.ForeignKey(
                        name: "FK_OwnFieldValues_Assets_AssetId",
                        column: x => x.AssetId,
                        principalSchema: "asset",
                        principalTable: "Assets",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Cascade);
                    table.ForeignKey(
                        name: "FK_OwnFieldValues_Contractors_ContractorId",
                        column: x => x.ContractorId,
                        principalSchema: "core",
                        principalTable: "Contractors",
                        principalColumn: "Id");
                    table.ForeignKey(
                        name: "FK_OwnFieldValues_KpirEntries_KpirEntryId",
                        column: x => x.KpirEntryId,
                        principalSchema: "doc",
                        principalTable: "KpirEntries",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Cascade);
                    table.ForeignKey(
                        name: "FK_OwnFieldValues_RevenueEntries_RevenueEntryId",
                        column: x => x.RevenueEntryId,
                        principalSchema: "doc",
                        principalTable: "RevenueEntries",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Cascade);
                });

            migrationBuilder.CreateIndex(
                name: "IX_OwnFieldValues_AssetId_Name",
                schema: "core",
                table: "OwnFieldValues",
                columns: new[] { "AssetId", "Name" },
                unique: true,
                filter: "[AssetId] IS NOT NULL");

            migrationBuilder.CreateIndex(
                name: "IX_OwnFieldValues_ContractorId_Name",
                schema: "core",
                table: "OwnFieldValues",
                columns: new[] { "ContractorId", "Name" },
                unique: true,
                filter: "[ContractorId] IS NOT NULL");

            migrationBuilder.CreateIndex(
                name: "IX_OwnFieldValues_KpirEntryId_Name",
                schema: "core",
                table: "OwnFieldValues",
                columns: new[] { "KpirEntryId", "Name" },
                unique: true,
                filter: "[KpirEntryId] IS NOT NULL");

            migrationBuilder.CreateIndex(
                name: "IX_OwnFieldValues_RevenueEntryId_Name",
                schema: "core",
                table: "OwnFieldValues",
                columns: new[] { "RevenueEntryId", "Name" },
                unique: true,
                filter: "[RevenueEntryId] IS NOT NULL");
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropTable(
                name: "DeclarationDefinitions",
                schema: "tax");

            migrationBuilder.DropTable(
                name: "OwnFieldValues",
                schema: "core");
        }
    }
}
