using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Vatowiec.Core.Infrastructure.Persistence.Migrations.Company
{
    // Stabilizacja 3 / ADR-078: core.ContractorCreateOperations → core.IdempotentOperations. Tabela przechowuje
    // wyniki idempotentnych zapisów wszystkich kartotek, dokumentów, ewidencji i deklaracji, nie tylko tworzenia
    // kontrahenta. Zmiana nazwy (sp_rename) zachowuje wszystkie wiersze; EF wygenerował usunięcie i utworzenie
    // tabeli, które gubiłoby zapisane wyniki — świadomie zastąpione zmianą nazw tabeli, klucza i indeksu.
    /// <inheritdoc />
    public partial class IdempotentOperationsRename : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropForeignKey(
                name: "FK_ContractorCreateOperations_Contractors_ContractorId",
                schema: "core",
                table: "ContractorCreateOperations");

            migrationBuilder.DropPrimaryKey(
                name: "PK_ContractorCreateOperations",
                schema: "core",
                table: "ContractorCreateOperations");

            migrationBuilder.RenameTable(
                name: "ContractorCreateOperations",
                schema: "core",
                newName: "IdempotentOperations",
                newSchema: "core");

            migrationBuilder.RenameIndex(
                name: "IX_ContractorCreateOperations_ContractorId",
                schema: "core",
                table: "IdempotentOperations",
                newName: "IX_IdempotentOperations_ContractorId");

            migrationBuilder.AddPrimaryKey(
                name: "PK_IdempotentOperations",
                schema: "core",
                table: "IdempotentOperations",
                columns: new[] { "ActorIssuerId", "ActorId", "OperationKind", "OperationId" });

            migrationBuilder.AddForeignKey(
                name: "FK_IdempotentOperations_Contractors_ContractorId",
                schema: "core",
                table: "IdempotentOperations",
                column: "ContractorId",
                principalSchema: "core",
                principalTable: "Contractors",
                principalColumn: "Id");
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropForeignKey(
                name: "FK_IdempotentOperations_Contractors_ContractorId",
                schema: "core",
                table: "IdempotentOperations");

            migrationBuilder.DropPrimaryKey(
                name: "PK_IdempotentOperations",
                schema: "core",
                table: "IdempotentOperations");

            migrationBuilder.RenameTable(
                name: "IdempotentOperations",
                schema: "core",
                newName: "ContractorCreateOperations",
                newSchema: "core");

            migrationBuilder.RenameIndex(
                name: "IX_IdempotentOperations_ContractorId",
                schema: "core",
                table: "ContractorCreateOperations",
                newName: "IX_ContractorCreateOperations_ContractorId");

            migrationBuilder.AddPrimaryKey(
                name: "PK_ContractorCreateOperations",
                schema: "core",
                table: "ContractorCreateOperations",
                columns: new[] { "ActorIssuerId", "ActorId", "OperationKind", "OperationId" });

            migrationBuilder.AddForeignKey(
                name: "FK_ContractorCreateOperations_Contractors_ContractorId",
                schema: "core",
                table: "ContractorCreateOperations",
                column: "ContractorId",
                principalSchema: "core",
                principalTable: "Contractors",
                principalColumn: "Id");
        }
    }
}
