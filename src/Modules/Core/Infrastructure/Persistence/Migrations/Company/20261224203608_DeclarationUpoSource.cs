using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Vatowiec.Core.Infrastructure.Persistence.Migrations.Company
{
    /// <inheritdoc />
    public partial class DeclarationUpoSource : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<bool>(
                name: "UpoFromGateway",
                schema: "tax",
                table: "Declarations",
                type: "bit",
                nullable: false,
                defaultValue: false);

            // UPO zapisane wcześniej przez usługę Operations: kod 200 bramki i dane UPO albo nazwa pliku, które nadaje tylko ona.
            migrationBuilder.Sql("""
                UPDATE [tax].[Declarations] SET [UpoFromGateway] = 1
                WHERE [GatewayStatusCode] = 200 AND [UpoSha256] IS NOT NULL
                    AND ([UpoReferenceNumber] IS NOT NULL OR [UpoFileName] = N'UPO_' + [ReferenceNumber] + N'.xml');
                """);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropColumn(
                name: "UpoFromGateway",
                schema: "tax",
                table: "Declarations");
        }
    }
}
