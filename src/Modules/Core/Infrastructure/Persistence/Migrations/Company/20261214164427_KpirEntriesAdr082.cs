using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Vatowiec.Core.Infrastructure.Persistence.Migrations.Company
{
    /// <inheritdoc />
    public partial class KpirEntriesAdr082 : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.CreateTable(
                name: "KpirEntries",
                schema: "doc",
                columns: table => new
                {
                    Id = table.Column<int>(type: "int", nullable: false)
                        .Annotation("SqlServer:Identity", "1, 1"),
                    DocumentId = table.Column<int>(type: "int", nullable: false),
                    Period = table.Column<int>(type: "int", nullable: false),
                    EventDate = table.Column<DateOnly>(type: "date", nullable: false),
                    EntryKind = table.Column<string>(type: "varchar(16)", unicode: false, maxLength: 16, nullable: false),
                    KsefNumber = table.Column<string>(type: "nvarchar(64)", maxLength: 64, nullable: true),
                    ProofNumber = table.Column<string>(type: "nvarchar(256)", maxLength: 256, nullable: true),
                    CounterpartyTaxId = table.Column<string>(type: "nvarchar(100)", maxLength: 100, nullable: true),
                    CounterpartyName = table.Column<string>(type: "nvarchar(512)", maxLength: 512, nullable: true),
                    CounterpartyAddress = table.Column<string>(type: "nvarchar(512)", maxLength: 512, nullable: true),
                    Description = table.Column<string>(type: "nvarchar(1000)", maxLength: 1000, nullable: true),
                    SalesRevenue = table.Column<decimal>(type: "decimal(18,2)", precision: 18, scale: 2, nullable: true),
                    OtherRevenue = table.Column<decimal>(type: "decimal(18,2)", precision: 18, scale: 2, nullable: true),
                    PurchaseGoods = table.Column<decimal>(type: "decimal(18,2)", precision: 18, scale: 2, nullable: true),
                    IncidentalCosts = table.Column<decimal>(type: "decimal(18,2)", precision: 18, scale: 2, nullable: true),
                    Salaries = table.Column<decimal>(type: "decimal(18,2)", precision: 18, scale: 2, nullable: true),
                    OtherExpenses = table.Column<decimal>(type: "decimal(18,2)", precision: 18, scale: 2, nullable: true),
                    FreeAmount = table.Column<decimal>(type: "decimal(18,2)", precision: 18, scale: 2, nullable: true),
                    FreeText = table.Column<string>(type: "nvarchar(500)", maxLength: 500, nullable: true),
                    ResearchAmount = table.Column<decimal>(type: "decimal(18,2)", precision: 18, scale: 2, nullable: true),
                    ResearchDescription = table.Column<string>(type: "nvarchar(500)", maxLength: 500, nullable: true),
                    Notes = table.Column<string>(type: "nvarchar(2000)", maxLength: 2000, nullable: true),
                    CreatedAtUtc = table.Column<DateTimeOffset>(type: "datetimeoffset(7)", nullable: false),
                    UpdatedAtUtc = table.Column<DateTimeOffset>(type: "datetimeoffset(7)", nullable: false),
                    RowVersion = table.Column<byte[]>(type: "rowversion", rowVersion: true, nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_KpirEntries", x => x.Id);
                    table.CheckConstraint("CK_KpirEntries_EntryKind", "[EntryKind] IN ('Regular', 'Correction', 'Manual')");
                    table.CheckConstraint("CK_KpirEntries_Period", "[Period] / 100 BETWEEN 2000 AND 9999 AND [Period] % 100 BETWEEN 1 AND 12");
                    table.ForeignKey(
                        name: "FK_KpirEntries_Documents_DocumentId",
                        column: x => x.DocumentId,
                        principalSchema: "doc",
                        principalTable: "Documents",
                        principalColumn: "Id");
                });

            migrationBuilder.CreateIndex(
                name: "IX_KpirEntries_DocumentId",
                schema: "doc",
                table: "KpirEntries",
                column: "DocumentId");

            migrationBuilder.CreateIndex(
                name: "IX_KpirEntries_Period_EventDate",
                schema: "doc",
                table: "KpirEntries",
                columns: new[] { "Period", "EventDate" });
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropTable(
                name: "KpirEntries",
                schema: "doc");
        }
    }
}
