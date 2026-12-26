using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Vatowiec.Core.Infrastructure.Persistence.Migrations.Company
{
    /// <inheritdoc />
    public partial class KsefCertificateAdr099 : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<string>(
                name: "CertificateName",
                schema: "security",
                table: "KsefConfiguration",
                type: "nvarchar(256)",
                maxLength: 256,
                nullable: true);

            migrationBuilder.AddColumn<DateTimeOffset>(
                name: "CertificateSavedAtUtc",
                schema: "security",
                table: "KsefConfiguration",
                type: "datetimeoffset",
                nullable: true);

            migrationBuilder.AddColumn<DateTimeOffset>(
                name: "CertificateValidToUtc",
                schema: "security",
                table: "KsefConfiguration",
                type: "datetimeoffset",
                nullable: true);

            migrationBuilder.AddColumn<byte[]>(
                name: "ProtectedCertificate",
                schema: "security",
                table: "KsefConfiguration",
                type: "varbinary(max)",
                nullable: true);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropColumn(
                name: "CertificateName",
                schema: "security",
                table: "KsefConfiguration");

            migrationBuilder.DropColumn(
                name: "CertificateSavedAtUtc",
                schema: "security",
                table: "KsefConfiguration");

            migrationBuilder.DropColumn(
                name: "CertificateValidToUtc",
                schema: "security",
                table: "KsefConfiguration");

            migrationBuilder.DropColumn(
                name: "ProtectedCertificate",
                schema: "security",
                table: "KsefConfiguration");
        }
    }
}
