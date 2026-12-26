using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Vatowiec.Core.Infrastructure.Persistence.Migrations.Company
{
    /// <inheritdoc />
    public partial class KsefInvoiceHashAdr055 : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<bool>(
                name: "HashMatches",
                schema: "ksef",
                table: "Invoices",
                type: "bit",
                nullable: true);

            // ADR-055 §13: od 17 do 22 grudnia 2026 KSeF podawał w metadanych paczki datę trwałego zapisu zamiast daty wystawienia.
            // Datę bierzemy z faktury (P_1), a skrót istniejących plików porównujemy z podanym przez KSeF. Oryginału nie zmieniamy.
            // EXEC: nowa kolumna powstaje w tej samej migracji.
            migrationBuilder.Sql("""
                EXEC(N'
                UPDATE i SET
                    IssueDate = COALESCE(p.IssueDate, i.IssueDate),
                    HashMatches = CASE WHEN i.InvoiceHash IS NULL OR i.Content IS NULL THEN NULL
                        WHEN RTRIM(i.InvoiceHash) COLLATE Latin1_General_BIN2 = h.Hash COLLATE Latin1_General_BIN2 THEN 1 ELSE 0 END
                FROM ksef.Invoices i
                CROSS APPLY (SELECT TRY_CONVERT(xml, i.Content) AS Doc, HASHBYTES(''SHA2_256'', i.Content) AS Bytes) c
                CROSS APPLY (SELECT TRY_CONVERT(date, c.Doc.value(''(/*:Faktura/*:Fa/*:P_1)[1]'', ''nvarchar(10)''), 23) AS IssueDate) p
                CROSS APPLY (SELECT CAST(N'''' AS xml).value(''xs:base64Binary(sql:column("c.Bytes"))'', ''varchar(44)'') AS Hash) h;');
                """);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropColumn(
                name: "HashMatches",
                schema: "ksef",
                table: "Invoices");
        }
    }
}
