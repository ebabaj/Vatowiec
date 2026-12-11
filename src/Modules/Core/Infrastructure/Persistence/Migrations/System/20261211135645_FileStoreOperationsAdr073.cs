using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Vatowiec.Core.Infrastructure.Persistence.Migrations.System
{
    /// <inheritdoc />
    public partial class FileStoreOperationsAdr073 : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropCheckConstraint(
                name: "CK_CompanyOperations_BackupFile",
                schema: "ops",
                table: "CompanyOperations");

            migrationBuilder.DropCheckConstraint(
                name: "CK_CompanyOperations_Kind",
                schema: "ops",
                table: "CompanyOperations");

            migrationBuilder.DropCheckConstraint(
                name: "CK_CompanyOperations_Requester",
                schema: "ops",
                table: "CompanyOperations");

            migrationBuilder.CreateIndex(
                name: "IX_CompanyOperations_ActiveFileStore",
                schema: "ops",
                table: "CompanyOperations",
                columns: new[] { "ServerName", "DatabaseName" },
                unique: true,
                filter: "[Kind] = N'FileStore' AND [Status] IN (N'Pending', N'Running')");

            migrationBuilder.AddCheckConstraint(
                name: "CK_CompanyOperations_BackupFile",
                schema: "ops",
                table: "CompanyOperations",
                sql: "([Kind] IN (N'Backup', N'Restore') AND [BackupFileName] IS NOT NULL) OR ([Kind] IN (N'Provision', N'FileStore') AND [BackupFileName] IS NULL) OR ([Kind] = N'Delete' AND [CreateArchive] IS NOT NULL AND (([CreateArchive] = 1 AND [BackupFileName] IS NOT NULL) OR ([CreateArchive] = 0 AND [BackupFileName] IS NULL)))");

            migrationBuilder.AddCheckConstraint(
                name: "CK_CompanyOperations_Kind",
                schema: "ops",
                table: "CompanyOperations",
                sql: "[Kind] IN (N'Provision', N'Backup', N'Delete', N'Restore', N'FileStore')");

            migrationBuilder.AddCheckConstraint(
                name: "CK_CompanyOperations_Requester",
                schema: "ops",
                table: "CompanyOperations",
                sql: "[Kind] IN (N'Backup', N'FileStore') OR [RequestedById] IS NOT NULL");
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropIndex(
                name: "IX_CompanyOperations_ActiveFileStore",
                schema: "ops",
                table: "CompanyOperations");

            migrationBuilder.DropCheckConstraint(
                name: "CK_CompanyOperations_BackupFile",
                schema: "ops",
                table: "CompanyOperations");

            migrationBuilder.DropCheckConstraint(
                name: "CK_CompanyOperations_Kind",
                schema: "ops",
                table: "CompanyOperations");

            migrationBuilder.DropCheckConstraint(
                name: "CK_CompanyOperations_Requester",
                schema: "ops",
                table: "CompanyOperations");

            migrationBuilder.AddCheckConstraint(
                name: "CK_CompanyOperations_BackupFile",
                schema: "ops",
                table: "CompanyOperations",
                sql: "([Kind] IN (N'Backup', N'Restore') AND [BackupFileName] IS NOT NULL) OR ([Kind] = N'Provision' AND [BackupFileName] IS NULL) OR ([Kind] = N'Delete' AND [CreateArchive] IS NOT NULL AND (([CreateArchive] = 1 AND [BackupFileName] IS NOT NULL) OR ([CreateArchive] = 0 AND [BackupFileName] IS NULL)))");

            migrationBuilder.AddCheckConstraint(
                name: "CK_CompanyOperations_Kind",
                schema: "ops",
                table: "CompanyOperations",
                sql: "[Kind] IN (N'Provision', N'Backup', N'Delete', N'Restore')");

            migrationBuilder.AddCheckConstraint(
                name: "CK_CompanyOperations_Requester",
                schema: "ops",
                table: "CompanyOperations",
                sql: "[Kind] = N'Backup' OR [RequestedById] IS NOT NULL");
        }
    }
}
