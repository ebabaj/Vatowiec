using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Vatowiec.Core.Infrastructure.Persistence.Migrations.Company
{
    /// <inheritdoc />
    public partial class SmsPlanAdr105 : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<DateTimeOffset>(
                name: "ScheduledAtUtc",
                schema: "tax",
                table: "TaxNotifications",
                type: "datetimeoffset",
                nullable: true);

            migrationBuilder.AddColumn<byte>(
                name: "DaysBefore",
                schema: "core",
                table: "SmsSettings",
                type: "tinyint",
                nullable: true);

            migrationBuilder.AddColumn<TimeOnly>(
                name: "SendTime",
                schema: "core",
                table: "SmsSettings",
                type: "time(0)",
                nullable: true);

            // ADR-105 §11: zaplanowana chwila jest niezmienna jak treść — serwis już ją zna.
            migrationBuilder.Sql("""
                CREATE OR ALTER TRIGGER tax.TR_TaxNotifications_Content
                ON tax.TaxNotifications AFTER UPDATE, DELETE AS
                BEGIN
                    SET NOCOUNT ON;
                    IF EXISTS (SELECT 1 FROM deleted) AND (NOT EXISTS (SELECT 1 FROM inserted) OR UPDATE([ContactId]) OR UPDATE([Recipient]) OR UPDATE([PhoneNumber]) OR UPDATE([Text])
                        OR UPDATE([Parts]) OR UPDATE([Provider]) OR UPDATE([SenderName]) OR UPDATE([CreatedAtUtc]) OR UPDATE([ActorId]) OR UPDATE([ActorIssuerId]) OR UPDATE([ActorName]) OR UPDATE([ScheduledAtUtc]))
                        THROW 51105, N'Odbiorca, treść i autor SMS-a o podatkach są niezmienne.', 1;
                END;
                """);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            // Wyzwalacz sprzed planowania; kolumny nie da się usunąć, dopóki ją wymienia.
            migrationBuilder.Sql("""
                CREATE OR ALTER TRIGGER tax.TR_TaxNotifications_Content
                ON tax.TaxNotifications AFTER UPDATE, DELETE AS
                BEGIN
                    SET NOCOUNT ON;
                    IF EXISTS (SELECT 1 FROM deleted) AND (NOT EXISTS (SELECT 1 FROM inserted) OR UPDATE([ContactId]) OR UPDATE([Recipient]) OR UPDATE([PhoneNumber]) OR UPDATE([Text])
                        OR UPDATE([Parts]) OR UPDATE([Provider]) OR UPDATE([SenderName]) OR UPDATE([CreatedAtUtc]) OR UPDATE([ActorId]) OR UPDATE([ActorIssuerId]) OR UPDATE([ActorName]))
                        THROW 51105, N'Odbiorca, treść i autor SMS-a o podatkach są niezmienne.', 1;
                END;
                """);

            migrationBuilder.DropColumn(
                name: "ScheduledAtUtc",
                schema: "tax",
                table: "TaxNotifications");

            migrationBuilder.DropColumn(
                name: "DaysBefore",
                schema: "core",
                table: "SmsSettings");

            migrationBuilder.DropColumn(
                name: "SendTime",
                schema: "core",
                table: "SmsSettings");
        }
    }
}
