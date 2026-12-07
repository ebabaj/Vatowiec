using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Vatowiec.Core.Infrastructure.Persistence.Migrations.System
{
    /// <inheritdoc />
    public partial class KsefLighthouseAdr068 : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.CreateTable(
                name: "KsefLighthouseMessages",
                schema: "ref",
                columns: table => new
                {
                    MessageId = table.Column<string>(type: "varchar(64)", unicode: false, maxLength: 64, nullable: false, collation: "Latin1_General_100_BIN2"),
                    EventId = table.Column<int>(type: "int", nullable: false),
                    Category = table.Column<string>(type: "varchar(20)", unicode: false, maxLength: 20, nullable: false),
                    Type = table.Column<string>(type: "varchar(30)", unicode: false, maxLength: 30, nullable: false),
                    Title = table.Column<string>(type: "nvarchar(200)", maxLength: 200, nullable: false),
                    Text = table.Column<string>(type: "nvarchar(4000)", maxLength: 4000, nullable: false),
                    StartUtc = table.Column<DateTimeOffset>(type: "datetimeoffset", nullable: false),
                    EndUtc = table.Column<DateTimeOffset>(type: "datetimeoffset", nullable: true),
                    PublishedUtc = table.Column<DateTimeOffset>(type: "datetimeoffset", nullable: false),
                    Version = table.Column<int>(type: "int", nullable: false),
                    FetchedAtUtc = table.Column<DateTimeOffset>(type: "datetimeoffset", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_KsefLighthouseMessages", x => x.MessageId);
                    table.CheckConstraint("CK_KsefLighthouseMessages_Category", "[Category] IN ('MAINTENANCE', 'FAILURE', 'TOTAL_FAILURE')");
                    table.CheckConstraint("CK_KsefLighthouseMessages_Type", "[Type] IN ('MAINTENANCE_ANNOUNCEMENT', 'FAILURE_START', 'FAILURE_END')");
                });

            migrationBuilder.CreateTable(
                name: "KsefLighthouseSync",
                schema: "ops",
                columns: table => new
                {
                    Id = table.Column<int>(type: "int", nullable: false),
                    Environment = table.Column<string>(type: "varchar(20)", unicode: false, maxLength: 20, nullable: true),
                    Status = table.Column<string>(type: "varchar(20)", unicode: false, maxLength: 20, nullable: true),
                    LastAttemptUtc = table.Column<DateTimeOffset>(type: "datetimeoffset", nullable: true),
                    LastSuccessUtc = table.Column<DateTimeOffset>(type: "datetimeoffset", nullable: true),
                    ErrorText = table.Column<string>(type: "nvarchar(400)", maxLength: 400, nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_KsefLighthouseSync", x => x.Id);
                    table.CheckConstraint("CK_KsefLighthouseSync_Singleton", "[Id] = 1");
                });

            migrationBuilder.CreateIndex(
                name: "IX_KsefLighthouseMessages_EventId_Category",
                schema: "ref",
                table: "KsefLighthouseMessages",
                columns: new[] { "EventId", "Category" });
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropTable(
                name: "KsefLighthouseMessages",
                schema: "ref");

            migrationBuilder.DropTable(
                name: "KsefLighthouseSync",
                schema: "ops");
        }
    }
}
