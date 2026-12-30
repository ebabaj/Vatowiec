using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Vatowiec.Core.Infrastructure.Persistence.Migrations.Company
{
    /// <inheritdoc />
    public partial class SmsAdr105 : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.CreateTable(
                name: "SmsSettings",
                schema: "core",
                columns: table => new
                {
                    Id = table.Column<int>(type: "int", nullable: false),
                    IsEnabled = table.Column<bool>(type: "bit", nullable: false),
                    SenderName = table.Column<string>(type: "varchar(11)", nullable: true),
                    RowVersion = table.Column<byte[]>(type: "rowversion", rowVersion: true, nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_SmsSettings", x => x.Id);
                    table.CheckConstraint("CK_SmsSettings_Singleton", "[Id] = 1");
                });

            migrationBuilder.CreateTable(
                name: "TaxNotifications",
                schema: "tax",
                columns: table => new
                {
                    Id = table.Column<int>(type: "int", nullable: false)
                        .Annotation("SqlServer:Identity", "1, 1"),
                    ContactId = table.Column<int>(type: "int", nullable: false),
                    Recipient = table.Column<string>(type: "nvarchar(512)", maxLength: 512, nullable: false),
                    PhoneNumber = table.Column<string>(type: "varchar(20)", nullable: false),
                    Text = table.Column<string>(type: "nvarchar(1000)", maxLength: 1000, nullable: false),
                    Parts = table.Column<byte>(type: "tinyint", nullable: false),
                    Provider = table.Column<string>(type: "varchar(20)", nullable: false),
                    SenderName = table.Column<string>(type: "varchar(11)", nullable: false),
                    CreatedAtUtc = table.Column<DateTimeOffset>(type: "datetimeoffset", nullable: false),
                    ActorId = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    ActorIssuerId = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    ActorName = table.Column<string>(type: "nvarchar(256)", maxLength: 256, nullable: false),
                    Status = table.Column<string>(type: "varchar(16)", nullable: false, collation: "Latin1_General_100_BIN2"),
                    StatusCode = table.Column<string>(type: "nvarchar(60)", maxLength: 60, nullable: true),
                    StatusText = table.Column<string>(type: "nvarchar(400)", maxLength: 400, nullable: true),
                    StatusAtUtc = table.Column<DateTimeOffset>(type: "datetimeoffset", nullable: false),
                    ProviderMessageId = table.Column<string>(type: "varchar(60)", nullable: true, collation: "Latin1_General_100_BIN2"),
                    Cost = table.Column<decimal>(type: "decimal(9,4)", precision: 9, scale: 4, nullable: true),
                    RequestHash = table.Column<byte[]>(type: "binary(32)", nullable: true),
                    FirstAttemptAtUtc = table.Column<DateTimeOffset>(type: "datetimeoffset", nullable: true),
                    LastAttemptAtUtc = table.Column<DateTimeOffset>(type: "datetimeoffset", nullable: true),
                    AcceptedAtUtc = table.Column<DateTimeOffset>(type: "datetimeoffset", nullable: true),
                    NextAttemptAtUtc = table.Column<DateTimeOffset>(type: "datetimeoffset", nullable: true),
                    RowVersion = table.Column<byte[]>(type: "rowversion", rowVersion: true, nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_TaxNotifications", x => x.Id);
                    table.CheckConstraint("CK_TaxNotifications_Status", "[Status] IN ('Queued', 'Sending', 'Accepted', 'Sent', 'Delivered', 'Undelivered', 'NotSent', 'Unknown')");
                    table.CheckConstraint("CK_TaxNotifications_Text", "LEN(LTRIM(RTRIM([Text]))) > 0");
                });

            migrationBuilder.CreateTable(
                name: "TaxNotificationDeadlines",
                schema: "tax",
                columns: table => new
                {
                    Id = table.Column<int>(type: "int", nullable: false)
                        .Annotation("SqlServer:Identity", "1, 1"),
                    NotificationId = table.Column<int>(type: "int", nullable: false),
                    Kind = table.Column<string>(type: "varchar(32)", unicode: false, maxLength: 32, nullable: false),
                    Period = table.Column<int>(type: "int", nullable: false),
                    TaxpayerId = table.Column<int>(type: "int", nullable: true),
                    Date = table.Column<DateOnly>(type: "date", nullable: false),
                    Amount = table.Column<decimal>(type: "decimal(18,2)", precision: 18, scale: 2, nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_TaxNotificationDeadlines", x => x.Id);
                    table.CheckConstraint("CK_TaxNotificationDeadlines_Amount", "[Amount] > 0");
                    table.CheckConstraint("CK_TaxNotificationDeadlines_Kind", "LEN(LTRIM(RTRIM([Kind]))) > 0");
                    table.CheckConstraint("CK_TaxNotificationDeadlines_Period", "[Period] / 100 BETWEEN 2000 AND 9999 AND [Period] % 100 BETWEEN 1 AND 12");
                    table.ForeignKey(
                        name: "FK_TaxNotificationDeadlines_TaxNotifications_NotificationId",
                        column: x => x.NotificationId,
                        principalSchema: "tax",
                        principalTable: "TaxNotifications",
                        principalColumn: "Id");
                });

            migrationBuilder.CreateIndex(
                name: "IX_TaxNotificationDeadlines_NotificationId",
                schema: "tax",
                table: "TaxNotificationDeadlines",
                column: "NotificationId");

            migrationBuilder.CreateIndex(
                name: "IX_TaxNotificationDeadlines_Period_Kind_TaxpayerId",
                schema: "tax",
                table: "TaxNotificationDeadlines",
                columns: new[] { "Period", "Kind", "TaxpayerId" });

            migrationBuilder.CreateIndex(
                name: "IX_TaxNotifications_PhoneNumber_CreatedAtUtc",
                schema: "tax",
                table: "TaxNotifications",
                columns: new[] { "PhoneNumber", "CreatedAtUtc" });

            migrationBuilder.CreateIndex(
                name: "IX_TaxNotifications_Provider_ProviderMessageId",
                schema: "tax",
                table: "TaxNotifications",
                columns: new[] { "Provider", "ProviderMessageId" },
                unique: true,
                filter: "[ProviderMessageId] IS NOT NULL");

            migrationBuilder.CreateIndex(
                name: "IX_TaxNotifications_Status_NextAttemptAtUtc",
                schema: "tax",
                table: "TaxNotifications",
                columns: new[] { "Status", "NextAttemptAtUtc" });

            // Wysłanej wiadomości nie zmienia się ani nie usuwa; usługa zapisuje tylko przebieg wysyłki (kolumny spoza tej listy).
            migrationBuilder.Sql("""
                CREATE TRIGGER tax.TR_TaxNotifications_Content
                ON tax.TaxNotifications AFTER UPDATE, DELETE AS
                BEGIN
                    SET NOCOUNT ON;
                    IF EXISTS (SELECT 1 FROM deleted) AND (NOT EXISTS (SELECT 1 FROM inserted) OR UPDATE([ContactId]) OR UPDATE([Recipient]) OR UPDATE([PhoneNumber]) OR UPDATE([Text])
                        OR UPDATE([Parts]) OR UPDATE([Provider]) OR UPDATE([SenderName]) OR UPDATE([CreatedAtUtc]) OR UPDATE([ActorId]) OR UPDATE([ActorIssuerId]) OR UPDATE([ActorName]))
                        THROW 51105, N'Odbiorca, treść i autor SMS-a o podatkach są niezmienne.', 1;
                END;
                """);
            migrationBuilder.Sql("""
                CREATE TRIGGER tax.TR_TaxNotificationDeadlines_Immutable
                ON tax.TaxNotificationDeadlines AFTER UPDATE, DELETE AS
                BEGIN
                    SET NOCOUNT ON;
                    IF EXISTS (SELECT 1 FROM deleted)
                        THROW 51105, N'Terminy podane w SMS-ie są niezmienne.', 1;
                END;
                """);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropTable(
                name: "SmsSettings",
                schema: "core");

            migrationBuilder.DropTable(
                name: "TaxNotificationDeadlines",
                schema: "tax");

            migrationBuilder.DropTable(
                name: "TaxNotifications",
                schema: "tax");
        }
    }
}
