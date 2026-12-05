using Microsoft.EntityFrameworkCore;
using Vatowiec.Core.Application;
using Vatowiec.Core.Domain;
using Vatowiec.Core.Infrastructure.Contractors;
using Vatowiec.Core.Infrastructure.Persistence;
using Vatowiec.SharedContracts;

namespace Vatowiec.Tests;

// ADR-057 krok 4: zapis komórki na prawdziwym SQL Server, w transakcjach wycofywanych po teście.
[Collection("LocalSql")]
[Trait("Category", "SqlIntegration")]
public sealed class ContractorFieldSqlTests
{
    private static readonly Guid A = Guid.Parse("aaaaaaaa-0000-4000-8000-000000000001");

    [PreservedVatSqlFact]
    public async Task FieldWriter_WarnsOnlyAboutNewProblems_DuplicatesNeedRight_CodeConflict()
    {
        await using var central = await PreservedSystemTransaction.Open();
        await using var company = await PreservedSystemTransaction.Open("Vatowiec_Company_A_Dev");
        await using var system = central.Context();
        await using var db = new CompanyDbContext(company.CompanyOptions, new CompanyContext(A));
        var prefix = "CELL" + Guid.NewGuid().ToString("N")[..6].ToUpperInvariant();
        // Fikcyjne numery: 1234563218 ma poprawną sumę NIP, 1234563219 — błędną.
        var bad = new Contractor(prefix + "1", "Zły NIP", "PL", taxId: "1234563219");
        var other = new Contractor(prefix + "2", "Wzorzec", "PL", taxId: "1234563218");
        db.Contractors.AddRange(bad, other); await db.SaveChangesAsync();
        var writer = new ContractorFieldWriter(new IdentifierChecks(system, OfficialVatRulesTests.Validator(), TimeProvider.System), TimeProvider.System);
        var actor = new ContractorFieldActor(Guid.NewGuid(), Guid.NewGuid(), "fixture-cell", "fixture-trace");
        Task<ContractorFieldOutcome> Write(string field, string? value, string? seen, bool accept) =>
            writer.Write(db, A, bad.Id, new(field, value, seen, Convert.ToBase64String(bad.RowVersion)), canPesel: false, accept, actor, default);

        // Zapisany wcześniej błędny NIP nie blokuje zmiany nazwy — ostrzega tylko nowy problem.
        var renamed = Assert.IsType<ContractorFieldOutcome.Saved>(await Write("Name", "Nowa nazwa", "Zły NIP", accept: false));
        Assert.Null(renamed.Warning); Assert.Equal("Nowa nazwa", bad.Name);
        // Duplikat NIP: bez prawa odmowa z nazwą drugiego kontrahenta, z prawem zapis i audyt ostrzeżenia.
        var denied = Assert.IsType<ContractorFieldOutcome.WarningDenied>(await Write("TaxId", "123-456-32-18", "1234563219", accept: false));
        Assert.Contains(prefix + "2", denied.Message);
        Assert.Equal("1234563219", (await db.Contractors.AsNoTracking().SingleAsync(x => x.Id == bad.Id)).TaxId);
        var accepted = Assert.IsType<ContractorFieldOutcome.Saved>(await Write("TaxId", "123-456-32-18", "1234563219", accept: true));
        Assert.Contains("NIP", accepted.Warning); Assert.Equal("1234563218", bad.TaxId); // normalizacja jak w formularzu
        var audit = await db.ContractorChanges.AsNoTracking().Where(x => x.ContractorId == bad.Id).OrderByDescending(x => x.OccurredAtUtc).FirstAsync();
        Assert.Contains("\"cell\":\"TaxId\"", audit.WarningJson); Assert.Contains(prefix + "2", audit.WarningJson);
        Assert.Equal(2, await db.ContractorChanges.CountAsync(x => x.ContractorId == bad.Id));
        // Status przyjmuje tylko true/false; pola spoza listy nie są edytowalne.
        Assert.IsType<ContractorFieldOutcome.Invalid>(await Write("IsActive", "może", "true", accept: true));
        Assert.IsType<ContractorFieldOutcome.Invalid>(await Write("ParentId", "1", null, accept: true));
        Assert.IsType<ContractorFieldOutcome.PeselDenied>(await Write("Pesel", null, null, accept: true));
        // Zajęty kod — konkretny błąd biznesowy zamiast wyjątku SQL.
        Assert.IsType<ContractorFieldOutcome.CodeExists>(await Write("Code", prefix + "2", prefix + "1", accept: true));
    }
}
