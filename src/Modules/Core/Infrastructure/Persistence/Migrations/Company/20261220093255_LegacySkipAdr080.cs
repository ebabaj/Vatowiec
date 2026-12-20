using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Vatowiec.Core.Infrastructure.Persistence.Migrations.Company
{
    /// <inheritdoc />
    public partial class LegacySkipAdr080 : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropCheckConstraint(
                name: "CK_DocumentDecisions_Action",
                schema: "legacy",
                table: "DocumentDecisions");

            migrationBuilder.DropCheckConstraint(
                name: "CK_ContractorDecisions_Action",
                schema: "legacy",
                table: "ContractorDecisions");

            migrationBuilder.AddCheckConstraint(
                name: "CK_DocumentDecisions_Action",
                schema: "legacy",
                table: "DocumentDecisions",
                sql: "([Action] IN ('Create', 'Replace', 'Keep', 'Skip') AND [DocumentId] IS NULL) OR ([Action] = 'Link' AND [DocumentId] IS NOT NULL)");

            migrationBuilder.AddCheckConstraint(
                name: "CK_ContractorDecisions_Action",
                schema: "legacy",
                table: "ContractorDecisions",
                sql: "([Action] IN ('Create', 'Skip') AND [ContractorId] IS NULL AND [SameAsKey] IS NULL) OR ([Action] = 'Link' AND [ContractorId] IS NOT NULL AND [SameAsKey] IS NULL) OR ([Action] = 'SameAs' AND [ContractorId] IS NULL AND [SameAsKey] IS NOT NULL AND [SameAsKey] <> [SourceKey])");
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropCheckConstraint(
                name: "CK_DocumentDecisions_Action",
                schema: "legacy",
                table: "DocumentDecisions");

            migrationBuilder.DropCheckConstraint(
                name: "CK_ContractorDecisions_Action",
                schema: "legacy",
                table: "ContractorDecisions");

            migrationBuilder.AddCheckConstraint(
                name: "CK_DocumentDecisions_Action",
                schema: "legacy",
                table: "DocumentDecisions",
                sql: "([Action] IN ('Create', 'Replace', 'Keep') AND [DocumentId] IS NULL) OR ([Action] = 'Link' AND [DocumentId] IS NOT NULL)");

            migrationBuilder.AddCheckConstraint(
                name: "CK_ContractorDecisions_Action",
                schema: "legacy",
                table: "ContractorDecisions",
                sql: "([Action] = 'Create' AND [ContractorId] IS NULL AND [SameAsKey] IS NULL) OR ([Action] = 'Link' AND [ContractorId] IS NOT NULL AND [SameAsKey] IS NULL) OR ([Action] = 'SameAs' AND [ContractorId] IS NULL AND [SameAsKey] IS NOT NULL AND [SameAsKey] <> [SourceKey])");
        }
    }
}
