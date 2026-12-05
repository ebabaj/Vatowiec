using Microsoft.EntityFrameworkCore;
using Vatowiec.Core.Application;
using Vatowiec.Core.Domain;
using Vatowiec.Core.Infrastructure.Persistence;
using Vatowiec.Core.Infrastructure.Persistence.Migrations.Company;

namespace Vatowiec.Tests;

// ADR-058: kod kontrahenta opcjonalny; migracja czyści tylko kody nadane automatycznie przez import.
// Prawdziwy SQL Server, transakcja wycofywana, dane fikcyjne.
[Collection("LocalSql")]
[Trait("Category", "SqlIntegration")]
public sealed class ContractorRegisterSqlTests
{
    private static readonly Guid A = Guid.Parse("aaaaaaaa-0000-4000-8000-000000000001");

    [PreservedVatSqlFact]
    public async Task ClearImportCodes_OnlyCountryAndNumberCodesOfImportedContractors()
    {
        await using var transaction = await PreservedSystemTransaction.Open("Vatowiec_Company_A_Dev");
        await using var db = new CompanyDbContext(transaction.CompanyOptions, new CompanyContext(A));
        string Nip() => "9" + Random.Shared.NextInt64(100_000_000, 999_999_999);
        var (n1, n2, n3, n4, n5) = (Nip(), Nip(), Nip(), Nip(), Nip());
        var vat = "DE" + Random.Shared.NextInt64(100_000_000, 999_999_999);
        var import = new VatRegisterImport
        {
            Period = 209912,
            FormCode = "JPK_V7M (3)",
            FileHash = Guid.NewGuid().ToString("N") + Guid.NewGuid().ToString("N"),
            ActorId = Guid.NewGuid(),
            ActorIssuerId = Guid.NewGuid(),
            ActorName = "fikcyjny"
        };
        db.VatRegisterImports.Add(import);
        Contractor[] imported =
        [
            new("PL" + n1, "Fikcyjny 1", "PL", n1),           // kraj+NIP — czyścimy
            new($"PL{n2}-2", "Fikcyjny 2", "PL", n2),         // z sufiksem liczbowym — czyścimy
            new(vat, "Fikcyjny 3", "DE", null, vat),          // numer VAT UE — czyścimy
            new("ALFA" + n3, "Fikcyjny 4", "PL", n3),         // kod nadany przez użytkownika — zostaje
            new($"PL{n4}-X", "Fikcyjny 5", "PL", n4),         // sufiks nieliczbowy — zostaje
        ];
        var manual = new Contractor("PL" + n5, "Fikcyjny ręczny", "PL", n5); // nie z importu — zostaje
        db.Contractors.AddRange([.. imported, manual]);
        await db.SaveChangesAsync();
        foreach (var contractor in imported)
            db.VatRegisterImportContractors.Add(new VatRegisterImportContractor { ImportId = import.Id, ContractorId = contractor.Id });
        await db.SaveChangesAsync();

        await db.Database.ExecuteSqlRawAsync(ContractorCodeOptional.ClearImportCodesSql);
        var ids = imported.Select(x => x.Id).Append(manual.Id).ToArray();
        var codes = await db.Contractors.AsNoTracking().Where(x => ids.Contains(x.Id)).ToDictionaryAsync(x => x.Id, x => x.Code);
        Assert.Null(codes[imported[0].Id]); Assert.Null(codes[imported[1].Id]); Assert.Null(codes[imported[2].Id]);
        Assert.Equal("ALFA" + n3, codes[imported[3].Id]);
        Assert.Equal($"PL{n4}-X", codes[imported[4].Id]);
        Assert.Equal("PL" + n5, codes[manual.Id]);

        // Wielu kontrahentów bez kodu jest dozwolonych; wpisany kod nadal unikalny.
        db.Contractors.AddRange(new Contractor(null, "Fikcyjny bez kodu A", "PL"), new Contractor(null, "Fikcyjny bez kodu B", "PL"));
        await db.SaveChangesAsync();
        db.Contractors.Add(new Contractor("ALFA" + n3, "Duplikat kodu", "PL"));
        await Assert.ThrowsAsync<DbUpdateException>(() => db.SaveChangesAsync());
    }
}
