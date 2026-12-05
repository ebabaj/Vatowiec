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

    // ADR-062: NIP/IDWew kontrahenta z dokumentami zablokowane, VAT UE polskiego nie; bez dokumentów — poprawka
    // dozwolona. Stałe ostrzeżenie zapisanego błędnego NIP. Komórka adresu rejestrowego: nowy adres, zmiana, konflikt pola.
    [PreservedVatSqlFact]
    public async Task FieldWriter_LocksIdentityWithDocuments_WritesRegisteredAddressCells()
    {
        await using var central = await PreservedSystemTransaction.Open();
        await using var company = await PreservedSystemTransaction.Open("Vatowiec_Company_A_Dev");
        await using var system = central.Context();
        await using var db = new CompanyDbContext(company.CompanyOptions, new CompanyContext(A));
        var prefix = "LOCK" + Guid.NewGuid().ToString("N")[..6].ToUpperInvariant();
        var used = new Contractor(prefix + "1", "Na dokumencie", "PL", taxId: "1234563219");
        var free = new Contractor(prefix + "2", "Bez dokumentów", "PL", taxId: "1234563219");
        db.Contractors.AddRange(used, free); await db.SaveChangesAsync();
        var kinds = await db.DocumentKinds.ToDictionaryAsync(x => x.Symbol, x => x.Id);
        var document = new Document { DocumentKindId = kinds["FS"], AuthorContractorId = Contractor.OwnCompanyId, Number = "FX/" + prefix, IssueDate = new(2099, 3, 10) };
        db.Documents.Add(document); await db.SaveChangesAsync();
        db.DocumentParties.Add(new DocumentParty { DocumentId = document.Id, PartyRoleId = 2, ContractorId = used.Id }); await db.SaveChangesAsync();
        Assert.True(await ContractorIdentityLock.HasDocuments(db, used.Id, default));
        Assert.False(await ContractorIdentityLock.HasDocuments(db, free.Id, default));

        var checks = new IdentifierChecks(system, OfficialVatRulesTests.Validator(), TimeProvider.System);
        var writer = new ContractorFieldWriter(checks, TimeProvider.System);
        var actor = new ContractorFieldActor(Guid.NewGuid(), Guid.NewGuid(), "fixture-cell", "fixture-trace");
        Task<ContractorFieldOutcome> Write(Contractor row, string field, string? value, string? seen) =>
            writer.Write(db, A, row.Id, new(field, value, seen, Convert.ToBase64String(row.RowVersion)), canPesel: false, true, actor, default);

        var locked = Assert.IsType<ContractorFieldOutcome.IdentityLocked>(await Write(used, "TaxId", "1234563218", "1234563219"));
        Assert.Equal(["TaxId"], locked.Fields);
        Assert.IsType<ContractorFieldOutcome.IdentityLocked>(await Write(used, "KsefIdWew", "1234563218-00001", null));
        Assert.Equal("1234563219", (await db.Contractors.AsNoTracking().SingleAsync(x => x.Id == used.Id)).TaxId);
        // Numer VAT UE polskiego kontrahenta to rejestracja do VAT UE, nie tożsamość; nazwa — zawsze.
        Assert.IsType<ContractorFieldOutcome.Saved>(await Write(used, "VatEuId", "PL1234563219", null));
        Assert.IsType<ContractorFieldOutcome.Saved>(await Write(used, "Name", "Nowa nazwa", "Na dokumencie"));
        Assert.IsType<ContractorFieldOutcome.Saved>(await Write(free, "TaxId", "1234563218", "1234563219"));
        Assert.Equal("1234563218", free.TaxId);
        Assert.Equal(["TaxId", "KsefIdWew"], ContractorIdentityLock.Changed(used, "1", "X", "2"));

        // Stałe ostrzeżenie: zapisany błędny NIP (suma kontrolna), poprawny — bez ostrzeżeń.
        var warnings = await checks.Warnings([new ContractorResponse(used.Id, A, used.Code, used.Name, "PL", "1234563219"),
            new ContractorResponse(free.Id, A, free.Code, free.Name, "PL", "1234563218")], default);
        Assert.True(warnings[0]!.ContainsKey("TaxId")); Assert.Null(warnings[1]);

        // Komórka adresu: brak adresu rejestrowego — zakłada preferowany adres rodzaju 1 z krajem kontrahenta.
        Assert.IsType<ContractorFieldOutcome.Saved>(await Write(free, "AddressCity", "Gdańsk", null));
        var address = await db.ContractorAddresses.AsNoTracking().SingleAsync(x => x.ContractorId == free.Id);
        Assert.Equal((1, "Gdańsk", "PL", true), (address.AddressTypeId, address.City, address.CountryCode, address.IsDefault));
        Assert.IsType<ContractorFieldOutcome.Saved>(await Write(free, "AddressStreet", "Długa", null));
        Assert.IsType<ContractorFieldOutcome.Saved>(await Write(free, "AddressCountryCode", "de", "PL"));
        address = await db.ContractorAddresses.AsNoTracking().SingleAsync(x => x.ContractorId == free.Id);
        Assert.Equal(("Długa", "DE"), (address.Street, address.CountryCode));
        // Inna osoba zmieniła miasto — konflikt pola z wartością serwera; walidacja długości jak w karcie.
        var conflict = Assert.IsType<ContractorFieldOutcome.Conflict>(await Write(free, "AddressCity", "Sopot", "Gdynia"));
        Assert.Equal("Gdańsk", conflict.Server);
        Assert.IsType<ContractorFieldOutcome.Invalid>(await Write(free, "AddressCountryCode", "DEU", "DE"));
        var audit = await db.ContractorChanges.AsNoTracking()
            .Where(x => x.ContractorId == free.Id && x.RecordType == "ContractorAddress" && x.RecordId == address.Id).ToListAsync();
        Assert.Equal(3, audit.Count); Assert.Single(audit, x => x.BeforeJson == null);
    }
}
