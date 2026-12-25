using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Vatowiec.Core.Infrastructure.Persistence.Migrations.Company
{
    /// <inheritdoc />
    public partial class DocumentRatesAdr095 : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AlterColumn<decimal>(
                name: "ExchangeRate",
                schema: "doc",
                table: "VatRegisterEntryLines",
                type: "decimal(20,8)",
                precision: 20,
                scale: 8,
                nullable: true,
                oldClrType: typeof(decimal),
                oldType: "decimal(18,6)",
                oldPrecision: 18,
                oldScale: 6,
                oldNullable: true);

            migrationBuilder.AlterColumn<decimal>(
                name: "ExchangeRate",
                schema: "doc",
                table: "VatRegisterEntries",
                type: "decimal(20,8)",
                precision: 20,
                scale: 8,
                nullable: true,
                oldClrType: typeof(decimal),
                oldType: "decimal(18,6)",
                oldPrecision: 18,
                oldScale: 6,
                oldNullable: true);

            migrationBuilder.AlterColumn<decimal>(
                name: "Rate",
                schema: "doc",
                table: "DocumentExchangeRates",
                type: "decimal(24,8)",
                precision: 24,
                scale: 8,
                nullable: true,
                oldClrType: typeof(decimal),
                oldType: "decimal(22,6)",
                oldPrecision: 22,
                oldScale: 6,
                oldNullable: true);

            migrationBuilder.AddColumn<bool>(
                name: "IsAutomatic",
                schema: "doc",
                table: "DocumentExchangeRates",
                type: "bit",
                nullable: false,
                defaultValue: false);

            // ADR-095 §3.1: rodzaj „kurs do podatku dochodowego”. Bez stałego Id — słownik mógł dostać wpisy użytkownika.
            migrationBuilder.Sql("""
                DECLARE @now datetimeoffset(7) = SYSDATETIMEOFFSET();
                IF NOT EXISTS (SELECT 1 FROM [ref].[ExchangeRateKinds] WHERE [Code] = 'INCOME')
                    INSERT INTO [ref].[ExchangeRateKinds] ([Code], [Name], [IsActive], [CreatedAtUtc], [UpdatedAtUtc])
                    VALUES ('INCOME', N'Kurs do podatku dochodowego', 1, @now, @now);
                """);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropColumn(
                name: "IsAutomatic",
                schema: "doc",
                table: "DocumentExchangeRates");

            migrationBuilder.AlterColumn<decimal>(
                name: "ExchangeRate",
                schema: "doc",
                table: "VatRegisterEntryLines",
                type: "decimal(18,6)",
                precision: 18,
                scale: 6,
                nullable: true,
                oldClrType: typeof(decimal),
                oldType: "decimal(20,8)",
                oldPrecision: 20,
                oldScale: 8,
                oldNullable: true);

            migrationBuilder.AlterColumn<decimal>(
                name: "ExchangeRate",
                schema: "doc",
                table: "VatRegisterEntries",
                type: "decimal(18,6)",
                precision: 18,
                scale: 6,
                nullable: true,
                oldClrType: typeof(decimal),
                oldType: "decimal(20,8)",
                oldPrecision: 20,
                oldScale: 8,
                oldNullable: true);

            migrationBuilder.AlterColumn<decimal>(
                name: "Rate",
                schema: "doc",
                table: "DocumentExchangeRates",
                type: "decimal(22,6)",
                precision: 22,
                scale: 6,
                nullable: true,
                oldClrType: typeof(decimal),
                oldType: "decimal(24,8)",
                oldPrecision: 24,
                oldScale: 8,
                oldNullable: true);
        }
    }
}
