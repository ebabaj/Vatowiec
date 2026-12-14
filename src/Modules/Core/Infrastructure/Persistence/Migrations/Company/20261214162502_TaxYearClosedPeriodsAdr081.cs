using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Vatowiec.Core.Infrastructure.Persistence.Migrations.Company
{
    /// <inheritdoc />
    public partial class TaxYearClosedPeriodsAdr081 : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.CreateTable(
                name: "ClosedPeriods",
                schema: "core",
                columns: table => new
                {
                    Id = table.Column<int>(type: "int", nullable: false)
                        .Annotation("SqlServer:Identity", "1, 1"),
                    Area = table.Column<string>(type: "varchar(8)", unicode: false, maxLength: 8, nullable: false),
                    Period = table.Column<int>(type: "int", nullable: false),
                    Notes = table.Column<string>(type: "nvarchar(500)", maxLength: 500, nullable: true),
                    ActorId = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    ActorIssuerId = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    ActorName = table.Column<string>(type: "nvarchar(256)", maxLength: 256, nullable: false),
                    ClosedAtUtc = table.Column<DateTimeOffset>(type: "datetimeoffset(7)", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_ClosedPeriods", x => x.Id);
                    table.CheckConstraint("CK_ClosedPeriods_Area", "[Area] IN ('VAT', 'PIT')");
                    table.CheckConstraint("CK_ClosedPeriods_Period", "[Period] / 100 BETWEEN 2000 AND 9999 AND [Period] % 100 BETWEEN 1 AND 12");
                });

            migrationBuilder.CreateTable(
                name: "SocialContributions",
                schema: "core",
                columns: table => new
                {
                    Id = table.Column<int>(type: "int", nullable: false)
                        .Annotation("SqlServer:Identity", "1, 1"),
                    Period = table.Column<int>(type: "int", nullable: false),
                    PaidOn = table.Column<DateOnly>(type: "date", nullable: false),
                    Kind = table.Column<string>(type: "varchar(16)", unicode: false, maxLength: 16, nullable: false),
                    Amount = table.Column<decimal>(type: "decimal(18,2)", precision: 18, scale: 2, nullable: false),
                    PersonName = table.Column<string>(type: "nvarchar(256)", maxLength: 256, nullable: true),
                    Notes = table.Column<string>(type: "nvarchar(2000)", maxLength: 2000, nullable: true),
                    CreatedAtUtc = table.Column<DateTimeOffset>(type: "datetimeoffset(7)", nullable: false),
                    UpdatedAtUtc = table.Column<DateTimeOffset>(type: "datetimeoffset(7)", nullable: false),
                    RowVersion = table.Column<byte[]>(type: "rowversion", rowVersion: true, nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_SocialContributions", x => x.Id);
                    table.CheckConstraint("CK_SocialContributions_Amount", "[Amount] > 0");
                    table.CheckConstraint("CK_SocialContributions_Kind", "[Kind] IN ('Social', 'Health')");
                    table.CheckConstraint("CK_SocialContributions_Period", "[Period] / 100 BETWEEN 2000 AND 9999 AND [Period] % 100 BETWEEN 1 AND 12");
                });

            migrationBuilder.CreateTable(
                name: "TaxYearSettings",
                schema: "core",
                columns: table => new
                {
                    Id = table.Column<int>(type: "int", nullable: false)
                        .Annotation("SqlServer:Identity", "1, 1"),
                    Year = table.Column<short>(type: "smallint", nullable: false),
                    FromMonth = table.Column<byte>(type: "tinyint", nullable: false),
                    IncomeTaxForm = table.Column<string>(type: "varchar(16)", unicode: false, maxLength: 16, nullable: false),
                    AdvancePayments = table.Column<string>(type: "varchar(16)", unicode: false, maxLength: 16, nullable: true),
                    VatStatus = table.Column<string>(type: "varchar(16)", unicode: false, maxLength: 16, nullable: true),
                    Notes = table.Column<string>(type: "nvarchar(2000)", maxLength: 2000, nullable: true),
                    CreatedAtUtc = table.Column<DateTimeOffset>(type: "datetimeoffset(7)", nullable: false),
                    UpdatedAtUtc = table.Column<DateTimeOffset>(type: "datetimeoffset(7)", nullable: false),
                    RowVersion = table.Column<byte[]>(type: "rowversion", rowVersion: true, nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_TaxYearSettings", x => x.Id);
                    table.CheckConstraint("CK_TaxYearSettings_Advance", "[AdvancePayments] IS NULL OR [AdvancePayments] IN ('Monthly', 'Quarterly')");
                    table.CheckConstraint("CK_TaxYearSettings_Form", "[IncomeTaxForm] IN ('Scale', 'Linear', 'LumpSum', 'TaxCard', 'Accounts', 'None')");
                    table.CheckConstraint("CK_TaxYearSettings_FromMonth", "[FromMonth] BETWEEN 1 AND 12");
                    table.CheckConstraint("CK_TaxYearSettings_VatStatus", "[VatStatus] IS NULL OR [VatStatus] IN ('Active', 'Exempt')");
                    table.CheckConstraint("CK_TaxYearSettings_Year", "[Year] BETWEEN 2000 AND 9999");
                });

            migrationBuilder.CreateIndex(
                name: "IX_ClosedPeriods_Area_Period",
                schema: "core",
                table: "ClosedPeriods",
                columns: new[] { "Area", "Period" },
                unique: true);

            migrationBuilder.CreateIndex(
                name: "IX_SocialContributions_Period_Kind",
                schema: "core",
                table: "SocialContributions",
                columns: new[] { "Period", "Kind" });

            migrationBuilder.CreateIndex(
                name: "IX_TaxYearSettings_Year_FromMonth",
                schema: "core",
                table: "TaxYearSettings",
                columns: new[] { "Year", "FromMonth" },
                unique: true);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropTable(
                name: "ClosedPeriods",
                schema: "core");

            migrationBuilder.DropTable(
                name: "SocialContributions",
                schema: "core");

            migrationBuilder.DropTable(
                name: "TaxYearSettings",
                schema: "core");
        }
    }
}
