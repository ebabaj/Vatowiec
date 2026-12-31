using System.Net;
using System.Net.Http.Json;
using System.Text;
using System.Text.Json;
using Microsoft.EntityFrameworkCore;
using Vatowiec.Core.Application;
using Vatowiec.Core.Domain;
using Vatowiec.Core.Infrastructure;
using Vatowiec.Core.Infrastructure.Imports;
using Vatowiec.SharedContracts;
using static Vatowiec.Tests.DocumentFieldsApiSqlTests;

namespace Vatowiec.Tests;

// Przegląd 2026-12-24 (docs/przeglad-kodu-2026-12-24.md): przykłady z raportu na bazie danych. Dane fikcyjne, rok 2099,
// wszystko w transakcjach wycofywanych na końcu.
[Collection("LocalSql")]
[Trait("Category", "SqlIntegration")]
public sealed class Review20261224SqlTests
{
    private static readonly JsonSerializerOptions Web = new(JsonSerializerDefaults.Web);
    private static readonly string Root = "/api/v1/companies/aaaaaaaa-0000-4000-8000-000000000001";

    private static async Task<(DocumentResponse Document, VatEntryProposal Proposal)> Proposed(Fixture f, DocumentData data)
    {
        var document = await f.Create(data);
        return (document, await Ok<VatEntryProposal>(f.Edit.PostAsJsonAsync(Root + $"/documents/{document.Id}/vat-register/proposal", new VatEntryProposalRequest(), Web)));
    }

    private static Task<HttpResponseMessage> Save(Fixture f, int id, VatEntryProposal proposal, bool state = true) =>
        f.Edit.PostAsJsonAsync(Root + $"/documents/{id}/vat-register", new VatEntrySaveRequest(Guid.NewGuid(), proposal.DocumentRowVersion, proposal.Entries, state ? proposal.RegisterState : null), Web);

    // A5: dwie osoby zapisują tę samą propozycję dokumentu bez pozycji.
    [PreservedVatSqlFact]
    public async Task A5_SameProposalOfDocumentWithoutLines_IsNotSavedTwice()
    {
        await using var f = await Fixture.Open();
        var (document, proposal) = await Proposed(f, f.Data(f.Sale, new(2099, 3, 5)) with { Lines = [] });
        await Ok<VatDocumentRegister>(Save(f, document.Id, proposal));
        await Refused(Save(f, document.Id, proposal), "vat_register_changed");
        await Refused(Save(f, document.Id, proposal, false), "vat_register_changed"); // starszy klient, bez znacznika stanu
        Assert.Single(await f.Entries(document.Id));
    }

    // B1: ewidencja miesiąca z wysłanym JPK — pytanie o zgodę przy wpisie, zmianie i wycofaniu, bez zapisu.
    [PreservedVatSqlFact]
    public async Task B1_ChangeOfSentMonth_AsksForConsent()
    {
        await using var f = await Fixture.Open();
        var (saved, first) = await Proposed(f, f.Data(f.Sale, new(2099, 3, 5)));
        var entry = Assert.Single((await Ok<VatDocumentRegister>(Save(f, saved.Id, first))).Entries);
        var (other, second) = await Proposed(f, f.Data(f.Sale, new(2099, 3, 6)));
        f.Db.Declarations.Add(new Declaration { FormCode = "JPK_V7M", Period = 209903, Status = DeclarationStatus.Accepted, ActorId = f.Owner.Id, ActorIssuerId = Guid.NewGuid(), ActorName = "Fikcyjny" });
        await f.Db.SaveChangesAsync();

        var asked = new List<string>();
        async Task Ask(string what, Task<HttpResponseMessage> call)
        {
            using var response = await call;
            if (response.StatusCode == HttpStatusCode.Conflict && (await response.Content.ReadAsStringAsync()).Contains(DocumentConfirmation.Code)) asked.Add(what);
        }
        await Ask("wpis", Save(f, other.Id, second));
        await Ask("zmiana", f.Edit.PutAsJsonAsync(Root + $"/vat-register/entries/{entry.Id}",
            new VatEntryUpdateRequest(entry.RowVersion, 209904, entry.VatRegisterId, entry.SaleDate, entry.Amounts, entry.Markers), Web));
        var version = Convert.ToBase64String((await f.Entries(saved.Id)).Single().RowVersion);
        await Ask("wycofanie", f.Edit.DeleteAsync(Root + $"/vat-register/entries/{entry.Id}?rowVersion={Uri.EscapeDataString(version)}"));
        Assert.Equal(["wpis", "zmiana", "wycofanie"], asked);
        Assert.Equal(209903, (await f.Entries(saved.Id)).Single().Period);
        Assert.Empty(await f.Entries(other.Id));

        // Po zgodzie ta sama zmiana się zapisuje; zgoda na jedną zmianę nie działa dla innej.
        async Task<string> Token(Task<HttpResponseMessage> call)
        {
            using var response = await call;
            return JsonDocument.Parse(await response.Content.ReadAsStringAsync()).RootElement.GetProperty("confirmation").GetProperty("token").GetString()!;
        }
        var update = new VatEntryUpdateRequest(version, 209904, entry.VatRegisterId, entry.SaleDate, entry.Amounts, entry.Markers);
        var agreed = await Token(f.Edit.PutAsJsonAsync(Root + $"/vat-register/entries/{entry.Id}", update, Web));
        Assert.NotEqual(agreed, await Token(f.Edit.PutAsJsonAsync(Root + $"/vat-register/entries/{entry.Id}", update with { Period = 209905, Agreement = agreed }, Web)));
        await Ok<VatDocumentRegister>(f.Edit.PutAsJsonAsync(Root + $"/vat-register/entries/{entry.Id}", update with { Agreement = agreed }, Web));
        Assert.Equal(209904, (await f.Entries(saved.Id)).Single().Period);
        var save = new VatEntrySaveRequest(Guid.NewGuid(), second.DocumentRowVersion, second.Entries, second.RegisterState);
        var added = Assert.Single((await Ok<VatDocumentRegister>(f.Edit.PostAsJsonAsync(Root + $"/documents/{other.Id}/vat-register",
            save with { Agreement = await Token(f.Edit.PostAsJsonAsync(Root + $"/documents/{other.Id}/vat-register", save, Web)) }, Web))).Entries);
        // Sama uwaga nie zmienia pliku JPK, więc program nie pyta.
        added = Assert.Single((await Ok<VatDocumentRegister>(f.Edit.PutAsJsonAsync(Root + $"/vat-register/entries/{added.Id}",
            new VatEntryUpdateRequest(added.RowVersion, added.Period, added.VatRegisterId, added.SaleDate, added.Amounts, added.Markers, Notes: "notatka"), Web))).Entries);
        var path = Root + $"/vat-register/entries/{added.Id}?rowVersion={Uri.EscapeDataString(added.RowVersion)}";
        await Ok<VatDocumentRegister>(f.Edit.DeleteAsync(path + "&agreement=" + Uri.EscapeDataString(await Token(f.Edit.DeleteAsync(path)))));
        Assert.Empty(await f.Entries(other.Id));
    }

    // B2: dochód pliku JPK_PKPIR liczy się z miesięcy księgi, bez wpisów z miesięcy ryczałtu.
    [PreservedVatSqlFact]
    public async Task B2_IncomeOfKpirFile_SkipsLumpSumMonths()
    {
        await using var f = await Fixture.Open();
        await f.Db.Database.ExecuteSqlRawAsync("DELETE FROM doc.KpirEntries; DELETE FROM core.TaxYearSettings;");
        f.Db.TaxYearSettings.AddRange(new TaxYearSetting { Year = 2026, FromMonth = 1, IncomeTaxForm = IncomeTaxForms.LumpSum }, new TaxYearSetting { Year = 2026, FromMonth = 4, IncomeTaxForm = IncomeTaxForms.Scale });
        foreach (var (month, amount) in new[] { (1, 10000m), (4, 500m) })
        {
            var document = await f.Create(f.Data(f.Sale, new(2026, month, 5)));
            f.Db.KpirEntries.Add(new KpirEntry { DocumentId = document.Id, Period = 202600 + month, EventDate = new(2026, month, 5), ProofNumber = $"FIX/{month}", Description = "Sprzedaż", SalesRevenue = amount });
        }
        await f.Db.SaveChangesAsync();
        var preview = await Ok<JpkLedgerPreview>(f.Edit.PostAsJsonAsync(Root + "/jpk-ledgers/preview",
            new JpkLedgerRequest(JpkLedgerKinds.Kpir, true, new(2026, 4, 1), new(2026, 4, 30), new(Opening: 0, Closing: 0)), Web));
        Assert.Equal((500m, 500m), (preview.Total, preview.Income!.Revenue));
    }

    // B6: dokument z importu ujęty w księdze albo ewidencji przychodów nie jest po cichu zastępowany przez ponowny import (ADR-092 §11.30: pytanie).
    [PreservedVatSqlFact]
    public async Task B6_DocumentInLedger_IsNotReplacedByImport()
    {
        await using var f = await Fixture.Open();
        async Task<int> Imported()
        {
            var row = new Document { DocumentKindId = f.Sale, AuthorContractorId = Contractor.OwnCompanyId, Number = "FIX/" + Guid.NewGuid().ToString("N")[..8], IssueDate = new(2099, 3, 5) };
            f.Db.Documents.Add(row);
            await f.Db.SaveChangesAsync();
            f.Db.DocumentChanges.Add(new DocumentChange("Document", row.Id, f.Owner.Id, Guid.NewGuid(), "import", DateTimeOffset.UtcNow, "fakturaxl-test", null, "{}"));
            f.Db.DocumentLines.Add(new DocumentLine { DocumentId = row.Id, LineNumber = 1, Name = "Fikcyjna", NetAmount = 1 });
            await f.Db.SaveChangesAsync();
            return row.Id;
        }
        var (free, kpir, revenue) = (await Imported(), await Imported(), await Imported());
        f.Db.KpirEntries.Add(new KpirEntry { DocumentId = kpir, Period = 209903, EventDate = new(2099, 3, 5), SalesRevenue = 1000 });
        f.Db.RevenueEntries.Add(new RevenueEntry { DocumentId = revenue, Period = 209903, EntryDate = new(2099, 3, 5), RevenueDate = new(2099, 3, 5) });
        await f.Db.SaveChangesAsync();
        var targets = await ImportTargets.Load(f.Db, [free, kpir, revenue], false, default);
        Assert.Empty(targets[free].Reasons);
        Assert.Equal(["jest w księdze (03.2099)"], targets[kpir].Reasons);
        Assert.Equal(["jest w ewidencji przychodów (03.2099)"], targets[revenue].Reasons);
        // Bez pozycji nie ma treści do stracenia — import uzupełnia dokument od razu.
        await f.Db.DocumentLines.Where(x => x.DocumentId == kpir).ExecuteDeleteAsync();
        Assert.Empty((await ImportTargets.Load(f.Db, [kpir], false, default))[kpir].Reasons);
    }

    // Faktura kosztowa FA(3) w skrzynce i dokument zapisany z niej importem.
    internal static async Task<DocumentResponse> FromKsef(Fixture f, string number, DateOnly issued, Func<string, string> change, decimal gross = 123m, string? ksef = null)
    {
        const string supplier = "5555555555";
        var download = new KsefDownload { Status = KsefDownloadStatus.Done, RequestedAtUtc = DateTimeOffset.UtcNow };
        f.Db.KsefDownloads.Add(download);
        await f.Db.SaveChangesAsync();
        var xml = change(Encoding.UTF8.GetString(KsefApiSqlTests.Fa(supplier, "Fikcyjny Dostawca", KsefTests.CompanyNip, "Firma testowa", number, issued.ToString("yyyy-MM-dd", null))));
        var row = new KsefInvoice
        {
            KsefNumber = ksef ?? $"{supplier}-{issued:yyyyMMdd}-{Guid.NewGuid().ToString("N")[..12].ToUpperInvariant()}-01",
            Role = KsefRoles.Buyer,
            Content = Encoding.UTF8.GetBytes(xml),
            InvoiceNumber = number,
            FormCode = "FA (3)",
            IssueDate = issued,
            SellerNip = supplier,
            GrossAmount = gross,
            Currency = "PLN",
            DownloadId = download.Id
        };
        f.Db.KsefInvoices.Add(row);
        var import = new VatRegisterImport { Period = 209901, FormCode = "KSEF", FileName = "KSeF", FileHash = new string('A', 64), ActorId = f.Owner.Id, ActorIssuerId = Guid.NewGuid(), ActorName = "Fikcyjny" };
        f.Db.VatRegisterImports.Add(import);
        await f.Db.SaveChangesAsync();
        var importer = new KsefDocumentImporter(f.Db, new IbanNetBankAccountValidator());
        var (plan, error) = await importer.Analyze([row.Id], default);
        Assert.Null(error);
        await importer.Execute(plan!, new FakeRates(), import.Id, f.Owner.Id, Guid.NewGuid(), "Fikcyjny", "ksef-test", DateTimeOffset.UtcNow, default);
        var item = Assert.Single(plan!.Items);
        Assert.Null(item.Problem);
        f.Db.ChangeTracker.Clear();
        return await Ok<DocumentResponse>(f.Edit.GetAsync(Root + $"/documents/{item.DocumentId}"));
    }

    // C1: raty, kilka faktur korygowanych, typ i okres korekty oraz kurs waluty trafiają do dokumentu.
    [PreservedVatSqlFact]
    public async Task C1_InvoiceFromKsef_KeepsTermsCorrectionsAndRate()
    {
        await using var f = await Fixture.Open();
        var terms = await FromKsef(f, "RATY/" + Guid.NewGuid().ToString("N")[..6], new(2099, 1, 5), xml => xml.Replace("<TerminPlatnosci><Termin>2099-01-20</Termin></TerminPlatnosci>",
            "<TerminPlatnosci><Termin>2099-01-10</Termin></TerminPlatnosci><TerminPlatnosci><Termin>2099-03-10</Termin></TerminPlatnosci>"));
        var found = new List<string>();
        if (terms.Data.Payments!.Where(x => x.PaymentKind == DocumentPaymentKind.Due).Select(x => x.Date).Contains(new DateOnly(2099, 3, 10))) found.Add("drugi termin");

        var euro = await FromKsef(f, "EUR/" + Guid.NewGuid().ToString("N")[..6], new(2099, 1, 5), xml => xml.Replace("<KodWaluty>PLN</KodWaluty>", "<KodWaluty>EUR</KodWaluty>")
            .Replace("<GTU>GTU_12</GTU>", "<GTU>GTU_12</GTU><KursWaluty>4.2512</KursWaluty>"));
        if (euro.Data.ExchangeRates is { Length: > 0 } rates && rates[0].Rate == 4.2512m) found.Add("kurs");

        var correction = await FromKsef(f, "KOR/" + Guid.NewGuid().ToString("N")[..6], new(2099, 1, 5), xml => xml.Replace("<RodzajFaktury>VAT</RodzajFaktury>",
            "<RodzajFaktury>KOR</RodzajFaktury><PrzyczynaKorekty>Rabat</PrzyczynaKorekty><TypKorekty>2</TypKorekty>" +
            "<DaneFaKorygowanej><DataWystFaKorygowanej>2098-12-02</DataWystFaKorygowanej><NrFaKorygowanej>FV 1/2098</NrFaKorygowanej><NrKSeFN>1</NrKSeFN></DaneFaKorygowanej>" +
            "<DaneFaKorygowanej><DataWystFaKorygowanej>2098-12-03</DataWystFaKorygowanej><NrFaKorygowanej>FV 2/2098</NrFaKorygowanej><NrKSeFN>1</NrKSeFN></DaneFaKorygowanej>" +
            "<OkresFaKorygowanej>grudzień 2098</OkresFaKorygowanej>"));
        var relations = correction.Data.Relations!;
        if (relations.Any(x => x.RelatedNumber == "FV 2/2098")) found.Add("druga faktura korygowana");
        if (relations.Length > 0 && relations[0].CorrectionEffect == 2) found.Add("typ korekty");
        if (relations.Length > 0 && relations[0].CorrectedPeriod == "grudzień 2098") found.Add("okres korekty");
        Assert.Equal(["drugi termin", "kurs", "druga faktura korygowana", "typ korekty", "okres korekty"], found);
    }

    // G1 (decyzja właściciela 2026-12-24): ten sam wystawca i numer, ale inna data i kwota — to inna faktura.
    [PreservedVatSqlFact]
    public async Task G1_SameNumberOtherDateAndAmount_IsSeparateDocument()
    {
        await using var f = await Fixture.Open();
        var number = "G1/" + Guid.NewGuid().ToString("N")[..6];
        var older = await FromKsef(f, number, new(2098, 1, 5), xml => xml);
        await f.Db.KsefInvoices.Where(x => x.DocumentId == older.Id).ExecuteUpdateAsync(u => u.SetProperty(x => x.DocumentId, (int?)null));
        await f.Db.Documents.Where(x => x.Id == older.Id).ExecuteUpdateAsync(u => u.SetProperty(x => x.KsefNumber, (string?)null));
        var newer = await FromKsef(f, number, new(2099, 1, 5), xml => xml.Replace("<P_15>123.00</P_15>", "<P_15>124.00</P_15>"), 124m);
        Assert.NotEqual(older.Id, newer.Id);
        Assert.False(string.IsNullOrEmpty((await f.Db.Documents.AsNoTracking().SingleAsync(x => x.Id == newer.Id)).Attention));
        Assert.Equal(123m, (await f.Db.Documents.AsNoTracking().SingleAsync(x => x.Id == older.Id)).TotalAmount);
    }

    // C2: wpis księgi z importu, przy którym użytkownik zapisał pole własne, zostaje po „Wycofaj import”.
    [PreservedVatSqlFact]
    public async Task C2_RecordWithOwnFields_StaysAfterRollback()
    {
        await using var f = await Fixture.Open();
        var batch = new LegacyImportBatch { SourceName = "FIX", ContentSha256 = Guid.NewGuid().ToByteArray().Concat(new byte[16]).ToArray(), FileSha256 = new byte[32], FileSize = 1, FileStoreYear = 2099, ActorId = f.Owner.Id, ActorIssuerId = Guid.NewGuid(), ActorName = "Fikcyjny" };
        var document = new Document { DocumentKindId = f.Sale, AuthorContractorId = Contractor.OwnCompanyId, Number = "FIX-C2/" + Guid.NewGuid().ToString("N")[..8], IssueDate = new(2099, 3, 5) };
        f.Db.LegacyImportBatches.Add(batch); f.Db.Documents.Add(document);
        await f.Db.SaveChangesAsync();
        var entry = new KpirEntry { DocumentId = document.Id, Period = 209903, EventDate = new(2099, 3, 5), SalesRevenue = 1000 };
        f.Db.KpirEntries.Add(entry);
        await f.Db.SaveChangesAsync();
        LegacyRecordLink Link(string table, string type, int id) => new() { SourceTable = table, SourceKey = "FIX-" + id, SourceHash = new byte[32], TargetType = type, TargetId = id, IsCreated = true, ImportBatchId = batch.Id };
        f.Db.LegacyRecordLinks.AddRange(Link("KD", "Document", document.Id), Link("KP", "KpirEntry", entry.Id));
        await f.Db.SaveChangesAsync();
        var service = new LegacyRollbackService(f.Db, TaxRuleBook.BuiltIn, TimeProvider.System);
        var before = await service.View(default);
        f.Db.OwnFieldValues.Add(new OwnFieldValue { Name = "projekt", KpirEntryId = entry.Id, Text = "Wpis użytkownika" });
        f.Db.DocumentChanges.Add(new DocumentChange("OwnFields:Kpir", entry.Id, f.Owner.Id, Guid.NewGuid(), "Fikcyjny", DateTimeOffset.UtcNow, "test", null, "[]"));
        await f.Db.SaveChangesAsync();
        var after = await service.View(default);
        Assert.Equal((before.LedgerEntries - 1, before.Documents - 1), (after.LedgerEntries, after.Documents));
    }

    // D3: pobranie z FakturaXL, którego nikt już nie wykonuje (serwer uruchomiono ponownie), nie jest pokazywane jako trwające.
    [PreservedVatSqlFact]
    public async Task D3_AbandonedFakturaXlFetch_IsShownAsInterrupted()
    {
        await using var f = await Fixture.Open();
        var fetch = new FakturaXlFetch { Id = Guid.NewGuid(), Period = 209903, Status = FakturaXlFetchStatus.Running, ActorId = f.Owner.Id, ActorIssuerId = Guid.NewGuid(), ActorName = "Fikcyjny" };
        f.Db.FakturaXlFetches.Add(fetch);
        await f.Db.SaveChangesAsync();
        var shown = (await Ok<FakturaXlFetchItem[]>(f.Edit.GetAsync(Root + "/fakturaxl/fetches"))).Single(x => x.Id == fetch.Id);
        Assert.NotEqual(FakturaXlFetchStatus.Running, shown.Status);
        Assert.False(string.IsNullOrEmpty(shown.Error));
    }

    // F1: plik JPK_V7 nie powstaje z danych innych niż w ostatnim podglądzie.
    [PreservedVatSqlFact]
    public async Task F1_JpkVatChangedAfterPreview_IsNotGeneratedSilently()
    {
        await using var f = await Fixture.Open();
        await f.Db.Database.ExecuteSqlRawAsync("UPDATE core.CompanyProfile SET VatTaxOfficeCode = '1271', JpkVatForm = 1;" +
            "UPDATE core.Contractors SET TaxId = '1234563218', LegalFormId = NULL WHERE Id = 0; DELETE FROM core.ContractorContacts WHERE ContractorId = 0;" +
            "INSERT INTO core.ContractorContacts (ContractorId, Name, PositionId, Email) VALUES (0, N'Biuro', 2, N'biuro@example.com');");
        var (document, proposal) = await Proposed(f, f.Data(f.Sale, new(2088, 3, 5)));
        await Ok<VatDocumentRegister>(Save(f, document.Id, proposal));
        var request = new JpkVatFileRequest(208803, true, true, null, true, Guid.NewGuid());
        var preview = await Ok<JsonElement>(f.Edit.PostAsJsonAsync(Root + "/jpk-vat/preview", request, Web));
        Assert.Empty(preview.GetProperty("errors").EnumerateArray());
        var (later, more) = await Proposed(f, f.Data(f.Sale, new(2088, 3, 6)));
        await Ok<VatDocumentRegister>(Save(f, later.Id, more));
        var body = JsonSerializer.SerializeToNode(request, Web)!.AsObject();
        if (preview.TryGetProperty("fingerprint", out var mark)) body["fingerprint"] = mark.GetString();
        await Refused(f.Edit.PostAsJsonAsync(Root + "/jpk-vat", body, Web), "jpk_vat_changed");
    }
}
