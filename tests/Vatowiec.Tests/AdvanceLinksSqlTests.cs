using System.Net.Http.Json;
using System.Text.Json;
using Microsoft.EntityFrameworkCore;
using Vatowiec.Core.Application;
using Vatowiec.Core.Domain;
using Vatowiec.Core.Infrastructure;
using Vatowiec.Core.Infrastructure.Documents;
using Vatowiec.Core.Infrastructure.Imports;
using Vatowiec.SharedContracts;
using static Vatowiec.Tests.DocumentFieldsApiSqlTests;

namespace Vatowiec.Tests;

// ADR-049 §7.4: faktury zaliczkowe rozliczane fakturą końcową z KSeF — powiązanie od razu albo później, bez zgadywania i bez wpływu na VAT,
// księgę i kursy. Dane fikcyjne, rok 2099, wszystko w transakcjach wycofywanych na końcu.
[Collection("LocalSql")]
[Trait("Category", "SqlIntegration")]
public sealed class AdvanceLinksSqlTests
{
    private static readonly JsonSerializerOptions Web = new(JsonSerializerDefaults.Web);
    private static readonly string Root = "/api/v1/companies/aaaaaaaa-0000-4000-8000-000000000001";

    private static string Ksef(string day) => $"5555555555-{day}-{Guid.NewGuid().ToString("N")[..12].ToUpperInvariant()}-01";
    private static string Number(string prefix) => $"{prefix}/{Guid.NewGuid().ToString("N")[..8]}";
    private static string ByKsef(string ksef) => $"<FakturaZaliczkowa><NrKSeFFaZaliczkowej>{ksef}</NrKSeFFaZaliczkowej></FakturaZaliczkowa>";
    private static string ByNumber(string number) => $"<FakturaZaliczkowa><NrKSeFZN>1</NrKSeFZN><NrFaZaliczkowej>{number}</NrFaZaliczkowej></FakturaZaliczkowa>";
    private static Func<string, string> Kind(string kind, string rest = "") => xml => xml.Replace("<RodzajFaktury>VAT</RodzajFaktury>", $"<RodzajFaktury>{kind}</RodzajFaktury>{rest}");
    private static Task<DocumentResponse> Read(Fixture f, int id) => Ok<DocumentResponse>(f.Read.GetAsync(Root + $"/documents/{id}"));
    private static Task<int> Symbol(Fixture f, string symbol) => f.Db.DocumentKinds.AsNoTracking().Where(x => x.Symbol == symbol).Select(x => x.Id).SingleAsync();
    private static Task<int> Relation(Fixture f, string code) => f.Db.DocumentRelationKinds.AsNoTracking().Where(x => x.Code == code).Select(x => x.Id).SingleAsync();

    [PreservedVatSqlFact]
    public async Task FinalInvoice_LinksManyAdvances_AndLaterTheMissingOne()
    {
        await using var f = await Fixture.Open();
        var (firstKsef, lateKsef, unknown) = (Ksef("20990105"), Ksef("20990110"), Ksef("20990112"));
        var (firstNumber, paperNumber, lateNumber) = (Number("ZAL"), Number("ZAL"), Number("ZAL"));
        var first = await Review20261224SqlTests.FromKsef(f, firstNumber, new(2099, 1, 5), Kind("ZAL"), ksef: firstKsef);
        var paper = await Review20261224SqlTests.FromKsef(f, paperNumber, new(2099, 1, 7), Kind("ZAL"));
        var final = await Review20261224SqlTests.FromKsef(f, Number("ROZ"), new(2099, 3, 5), Kind("ROZ", ByKsef(firstKsef) + ByNumber(paperNumber) + ByKsef(lateKsef) + ByKsef(unknown)));

        Assert.Equal([first.Id, paper.Id, null, null], final.Data.Relations!.Select(x => x.RelatedDocumentId));
        Assert.All(final.Data.Relations!, x => Assert.Null(x.RelatedIssueDate)); // faktura daty nie podaje
        Assert.Equal([firstKsef, null, lateKsef, unknown], final.Data.Relations!.Select(x => x.RelatedKsefNumber));
        Assert.Equal([
            new(DocumentAdvanceSources.Document, firstNumber, new(2099, 1, 5), firstKsef, 123m, "PLN", first.Id),
            new(DocumentAdvanceSources.Document, paperNumber, new(2099, 1, 7), paper.Data.Header.KsefNumber, 123m, "PLN", paper.Id),
            new(DocumentAdvanceSources.Missing, null, null, lateKsef, null, null, null),
            new DocumentAdvanceView(DocumentAdvanceSources.Missing, null, null, unknown, null, null, null)], final.Advances);
        Assert.Equal(123m, final.Data.Header.TotalAmount);
        Assert.Null(final.Data.Header.Attention);

        // Zaliczka dodana po fakturze końcowej: powiązanie powstaje samo, wersja i historia treści dokumentu się nie zmieniają.
        var changes = await f.Db.DocumentChanges.CountAsync(x => x.RecordType == "Document" && x.RecordId == final.Id);
        var late = await Review20261224SqlTests.FromKsef(f, lateNumber, new(2099, 1, 10), Kind("ZAL"), 123m, lateKsef);
        var linked = await Read(f, final.Id);
        Assert.Equal(new DocumentAdvanceView(DocumentAdvanceSources.Document, lateNumber, new(2099, 1, 10), lateKsef, 123m, "PLN", late.Id), linked.Advances[2]);
        Assert.Equal(DocumentAdvanceSources.Missing, linked.Advances[3].Source);
        Assert.Equal(final.RowVersion, linked.RowVersion);
        Assert.Equal(changes, await f.Db.DocumentChanges.CountAsync(x => x.RecordType == "Document" && x.RecordId == final.Id));
        var audit = await f.Db.DocumentChanges.AsNoTracking().SingleAsync(x => x.RecordType == AdvanceLinks.RecordType && x.RecordId == final.Id);
        Assert.Contains($"\"relatedDocumentId\":{late.Id}", audit.AfterJson);

        // Zaliczki, którą wskazuje faktura końcowa, nie da się usunąć.
        await Refused(f.Edit.DeleteAsync(Root + $"/documents/{late.Id}?rowVersion={Uri.EscapeDataString(late.RowVersion)}"), "document_referenced");
    }

    // Faktura o tym numerze KSeF jest dopiero w skrzynce: jej dane widać, a dokumentu program nie udaje.
    [PreservedVatSqlFact]
    public async Task AdvanceWaitingInInbox_IsShownWithItsOwnData()
    {
        await using var f = await Fixture.Open();
        var ksef = Ksef("20990105");
        var advance = await Review20261224SqlTests.FromKsef(f, Number("ZAL"), new(2099, 1, 5), Kind("ZAL"), 246m, ksef);
        await f.Db.KsefInvoices.Where(x => x.KsefNumber == ksef).ExecuteUpdateAsync(u => u.SetProperty(x => x.DocumentId, (int?)null));
        await f.Db.Documents.Where(x => x.Id == advance.Id).ExecuteUpdateAsync(u => u.SetProperty(x => x.KsefNumber, (string?)null));
        var final = await Review20261224SqlTests.FromKsef(f, Number("ROZ"), new(2099, 3, 5), Kind("ROZ", ByKsef(ksef)));
        Assert.Equal([new DocumentAdvanceView(DocumentAdvanceSources.Ksef, advance.Data.Header.Number, new(2099, 1, 5), ksef, 246m, "PLN", null)], final.Advances);

        // Numer KSeF wpisany w dokumencie zaliczki przez użytkownika też kończy oczekiwanie.
        var stored = await Read(f, advance.Id);
        await Ok<DocumentResponse>(f.Edit.PutAsJsonAsync(Root + $"/documents/{advance.Id}",
            new DocumentWriteRequest(stored.Data with { Header = stored.Data.Header with { KsefNumber = ksef } }, stored.RowVersion), Web));
        var shown = Assert.Single((await Read(f, final.Id)).Advances);
        Assert.Equal((DocumentAdvanceSources.Document, (int?)advance.Id), (shown.Source, shown.DocumentId));
    }

    [PreservedVatSqlFact]
    public async Task AmbiguousOrDifferentInvoice_IsNotLinked()
    {
        await using var f = await Fixture.Open();
        var (twice, later, correction, foreign) = (Number("ZAL"), Number("ZAL"), Number("ZAL"), Number("ZAL"));
        await Review20261224SqlTests.FromKsef(f, twice, new(2098, 1, 5), Kind("ZAL"));
        await Review20261224SqlTests.FromKsef(f, twice, new(2099, 1, 5), Kind("ZAL"));
        await Review20261224SqlTests.FromKsef(f, later, new(2099, 4, 5), Kind("ZAL"));
        await Review20261224SqlTests.FromKsef(f, correction, new(2099, 1, 5), Kind("KOR_ZAL"));
        // Ten sam numer u innego wystawcy — własna sprzedaż.
        var own = f.Data(f.Sale, new(2099, 1, 5));
        await f.Create(own with { Header = own.Header with { Number = foreign, AuthorContractorId = Contractor.OwnCompanyId } });
        var final = await Review20261224SqlTests.FromKsef(f, Number("ROZ"), new(2099, 3, 5), Kind("ROZ", ByNumber(twice) + ByNumber(later) + ByNumber(correction) + ByNumber(foreign)));
        Assert.Equal([twice, later, correction, foreign], final.Advances.Select(x => x.Number));
        Assert.All(final.Advances, x => Assert.Equal((DocumentAdvanceSources.Missing, null, null, null), (x.Source, x.IssueDate, x.GrossAmount, x.DocumentId)));
    }

    // Korekta faktury końcowej: zaliczka nie jest fakturą korygowaną, więc nie zmienia miesiąca VAT, księgi ani kursu waluty.
    [PreservedVatSqlFact]
    public async Task CorrectionOfFinalInvoice_WithAdvances_KeepsVatLedgerAndRate()
    {
        await using var f = await Fixture.Open();
        await f.Form(2099, IncomeTaxForms.Scale);
        var (cor, adv) = (await Relation(f, "COR"), await Relation(f, AdvanceLinks.Kind));
        var rateKind = await f.Db.ExchangeRateKinds.AsNoTracking().Where(x => x.Code == DocumentRateKinds.Document).Select(x => x.Id).SingleAsync();
        async Task<int> Invoice(string kind, DateOnly date, int period, decimal rate)
        {
            var data = f.Data(await Symbol(f, kind), date, null, f.Line(1, 100, 23) with { AccountingCategoryId = f.SalesBook });
            var id = (await f.Create(data with { Header = data.Header with { CurrencyCode = "EUR", AuthorContractorId = Contractor.OwnCompanyId }, ExchangeRates = [new(rateKind, rate)] })).Id;
            f.Db.VatRegisterEntries.Add(new VatRegisterEntry { DocumentId = id, Register = VatRegisterKind.Sale, VatRegisterId = VatRegister.SaleId, Period = period, SaleDate = date, EventKind = VatEntryEventKind.Regular });
            await f.Db.SaveChangesAsync();
            return id;
        }
        var advance = await Invoice("FZS", new(2099, 1, 5), 209901, 4.10m);
        var final = await Invoice("FRS", new(2099, 3, 5), 209903, 4.30m);
        var corrected = f.Data(await Symbol(f, "FKRS"), new(2099, 4, 5), null, f.Line(1, 10, 2.3m) with { AccountingCategoryId = f.SalesBook });
        corrected = corrected with { Header = corrected.Header with { CurrencyCode = "EUR", AuthorContractorId = Contractor.OwnCompanyId }, Relations = [new(cor, final, CorrectionEffect: 1)] };
        async Task<string> Result(DocumentData data)
        {
            var document = await f.Create(data with { Header = data.Header with { Number = Number("KOR") } });
            var vat = await Ok<VatEntryProposal>(f.Edit.PostAsJsonAsync(Root + $"/documents/{document.Id}/vat-register/proposal", new VatEntryProposalRequest(), Web));
            var ledger = await Ok<KpirProposal>(f.Edit.PostAsJsonAsync(Root + $"/documents/{document.Id}/kpir/proposal", new { }, Web));
            Assert.Contains(document.Data.ExchangeRates!, x => x.Rate == 4.30m);
            return JsonSerializer.Serialize(new { document.Data.ExchangeRates, vat, ledger, document.Data.VatSummaries }, Web)
                .Replace(document.Id.ToString(System.Globalization.CultureInfo.InvariantCulture), "ID").Replace(document.Data.Header.Number!, "NR").Replace(document.RowVersion, "V");
        }
        static string Stable(string json) => System.Text.RegularExpressions.Regex.Replace(json, "\"[A-Za-z0-9+/]{11}=\"", "\"V\"");
        var without = Stable(await Result(corrected));
        var with = Stable(await Result(corrected with { Relations = [new(adv, advance), .. corrected.Relations!] }));
        Assert.Contains("209903", without);
        Assert.Equal(without, with);
    }

    // Dokument zaimportowany, zanim program czytał zaliczki: ponowne „Dodaj do dokumentów” je uzupełnia, a poprawionego ręcznie nie zmienia.
    [PreservedVatSqlFact]
    public async Task EarlierImportedInvoice_IsCompletedByAddingAgain_UnlessEdited()
    {
        await using var f = await Fixture.Open();
        var ksef = Ksef("20990105");
        var advance = await Review20261224SqlTests.FromKsef(f, Number("ZAL"), new(2099, 1, 5), Kind("ZAL"), ksef: ksef);
        var final = await Review20261224SqlTests.FromKsef(f, Number("ROZ"), new(2099, 3, 5), Kind("ROZ", ByKsef(ksef)));
        async Task<string> Again()
        {
            await f.Db.DocumentRelations.Where(x => x.DocumentId == final.Id).ExecuteDeleteAsync();
            var invoice = await f.Db.KsefInvoices.AsNoTracking().SingleAsync(x => x.DocumentId == final.Id);
            var importer = new KsefDocumentImporter(f.Db, new IbanNetBankAccountValidator());
            var plan = (await importer.Analyze([invoice.Id], default)).Plan!;
            var import = await f.Db.VatRegisterImports.AsNoTracking().OrderByDescending(x => x.Id).FirstAsync();
            await importer.Execute(plan, new FakeRates(), import.Id, f.Owner.Id, Guid.NewGuid(), "Fikcyjny", "ksef-test", DateTimeOffset.UtcNow, default);
            f.Db.ChangeTracker.Clear();
            return Assert.Single(plan.Items).Action;
        }
        Assert.Equal("Replace", await Again());
        Assert.Equal(advance.Id, Assert.Single((await Read(f, final.Id)).Advances).DocumentId);
        await f.Patch(final.Id, DocumentFields.Description, "Opis użytkownika", null);
        Assert.Equal("Edited", await Again());
        Assert.Empty((await Read(f, final.Id)).Advances);
    }
}
