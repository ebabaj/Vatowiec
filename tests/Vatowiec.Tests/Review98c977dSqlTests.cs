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

// Drugi przegląd kodu (2026-12-24, zmiana 98c977d): przykłady z raportu na bazie danych. Dane fikcyjne, wszystko w transakcjach
// wycofywanych na końcu.
[Collection("LocalSql")]
[Trait("Category", "SqlIntegration")]
public sealed class Review98c977dSqlTests
{
    private static readonly JsonSerializerOptions Web = new(JsonSerializerDefaults.Web);
    private static readonly string Root = "/api/v1/companies/aaaaaaaa-0000-4000-8000-000000000001";

    private static async Task<string> OwnNip(Fixture f)
    {
        var own = await f.Db.Contractors.SingleAsync(x => x.Id == Contractor.OwnCompanyId);
        var nip = await f.Db.CompanyProfiles.Select(x => x.Nip).SingleOrDefaultAsync() ?? own.TaxId;
        if (nip is null) { nip = "4444444444"; own.SetIdentifiers(nip, own.VatEuId, own.KsefIdWew); await f.Db.SaveChangesAsync(); }
        return new string([.. nip.Where(char.IsAsciiDigit)]);
    }

    private static async Task<Document> Stored(Fixture f, int kind, string number, DateOnly issued, decimal total, int? author, int? seller = null)
    {
        var row = new Document { DocumentKindId = kind, AuthorContractorId = author, Number = number, IssueDate = issued, TotalAmount = total };
        f.Db.Documents.Add(row);
        await f.Db.SaveChangesAsync();
        if (seller is { } id) f.Db.DocumentParties.Add(new() { DocumentId = row.Id, PartyRoleId = 1, ContractorId = id });
        await f.Db.SaveChangesAsync();
        return row;
    }

    // R07, R09: numer z innego roku to inna faktura, a korekta nie wybiera sama jednej z faktur o tym samym numerze.
    [PreservedVatSqlFact]
    public async Task R07_R09_JpkFa_SameNumberOtherYear_IsSeparateAndCorrectionIsNotGuessed()
    {
        await using var f = await Fixture.Open();
        var nip = await OwnNip(f);
        var older = await Stored(f, f.Sale, "FV/1/2099", new(2098, 4, 10), 500m, Contractor.OwnCompanyId);
        var bytes = Encoding.UTF8.GetBytes(JpkFaTests.Sample(nip));
        async Task<JpkFaImporter.Plan> Analyzed()
        {
            var (plan, errors) = await new JpkFaImporter(f.Db).Analyze(JpkFaParser.Parse(new MemoryStream(bytes)).File!, bytes, default);
            Assert.Empty(errors);
            return plan!;
        }
        var plan = await Analyzed();
        Assert.All(plan.Invoices, x => Assert.Null(x.ExistingId));
        Assert.Contains(plan.Warnings, x => x.Contains("FV/1/2099"));
        await new JpkFaImporter(f.Db).Execute(plan, "fikcyjny.xml", false, f.Owner.Id, Guid.NewGuid(), "Fikcyjny", "jpk-test", DateTimeOffset.UtcNow, default);
        f.Db.ChangeTracker.Clear();

        var sameNumber = await f.Db.Documents.AsNoTracking().Where(x => x.Number == "FV/1/2099").OrderBy(x => x.Id).ToListAsync();
        Assert.Equal([(older.Id, 500m), (sameNumber[^1].Id, 1230m)], sameNumber.Select(x => (x.Id, x.TotalAmount!.Value)));
        Assert.False(await f.Db.DocumentLines.AnyAsync(x => x.DocumentId == older.Id));
        Assert.False(string.IsNullOrEmpty(sameNumber[^1].Attention));
        var correction = await f.Db.Documents.AsNoTracking().SingleAsync(x => x.Number == "KOR/1/2099");
        var relation = await f.Db.DocumentRelations.AsNoTracking().SingleAsync(x => x.DocumentId == correction.Id);
        Assert.Equal(("FV/1/2099", (int?)null), (relation.RelatedNumber, relation.RelatedDocumentId));
        Assert.Contains("jest kilka", correction.Attention);

        // Ponowny import rozpoznaje własne dokumenty i niczego nie dokłada.
        Assert.All((await Analyzed()).Invoices, x => Assert.True(x.ExistingId is not null && x.ExistingId != older.Id));
    }

    // R21: dokument wpisany bez wystawcy nie dostaje drugiego dokumentu z importu; import mówi, co uzupełnić.
    [PreservedVatSqlFact]
    public async Task R21_DocumentWithoutAuthor_IsNotDuplicatedByImports()
    {
        await using var f = await Fixture.Open();
        var nip = await OwnNip(f);
        var typed = await Stored(f, f.Sale, "FV/1/2099", new(2099, 4, 10), 1230m, null);
        var bytes = Encoding.UTF8.GetBytes(JpkFaTests.Sample(nip));
        var (invoices, errors) = await new JpkFaImporter(f.Db).Analyze(JpkFaParser.Parse(new MemoryStream(bytes)).File!, bytes, default);
        Assert.Empty(errors);
        var found = invoices!.Invoices.Single(x => x.Invoice.Number == "FV/1/2099");
        Assert.Equal((typed.Id, true), (found.ExistingId!.Value, found.Complete));
        Assert.Contains(invoices.Warnings, x => x.Contains("FV/1/2099") && x.Contains("bez wystawcy"));

        // JPK_V7: sprzedaż firmy po rodzaju dokumentu, zakup po sprzedawcy; inna data to inna faktura.
        var supplier = new Contractor("FIX-R21-" + Guid.NewGuid().ToString("N")[..8], "Fikcyjny Dostawca", "PL", JpkVatTests.PlSupplierNip);
        f.Db.Contractors.Add(supplier);
        await f.Db.SaveChangesAsync();
        var sale = await Stored(f, f.Sale, "FS 1/10/2099", new(2099, 10, 5), 1230m, null, Contractor.OwnCompanyId);
        var cost = await Stored(f, f.Purchase, "FV/9/2099", new(2099, 9, 30), 123m, null, supplier.Id);
        await Stored(f, f.Sale, "FS 2/10/2099", new(2098, 10, 7), 500m, null, Contractor.OwnCompanyId);
        bytes = Encoding.UTF8.GetBytes(JpkVatTests.Sample(nip));
        var (register, problems) = await new VatRegisterImporter(f.Db).Analyze(JpkVatParser.Parse(new MemoryStream(bytes)).File!, bytes, default);
        Assert.Empty(problems);
        int? Existing(string number) => register!.Rows.First(x => x.Row.DocumentNumber == number).Document!.ExistingId;
        Assert.Equal([sale.Id, cost.Id, null], new[] { Existing("FS 1/10/2099"), Existing("FV/9/2099"), Existing("FS 2/10/2099") });
        Assert.Contains(register!.Warnings, x => x.Contains("bez wystawcy") && x.Contains(": 2 ("));

        // FakturaXL: ten sam dokument czeka na wystawcę, inny (inna kwota) zapisze się osobno, z opisem.
        var pending = await Stored(f, f.Sale, "FV 7/10/2099", new(2099, 10, 5), 123m, null);
        await Stored(f, f.Sale, "FV 8/10/2099", new(2099, 10, 5), 999m, null);
        FakturaXlImporter.Staged Staged(long id, string number)
        {
            var xml = FakturaXlTests.Document(0, false, number, "Fikcyjny Nabywca", FakturaXlTests.BuyerNip, 100m);
            return new(id, false, xml, FakturaXlImporter.Hash(xml));
        }
        var (fetched, error) = await new FakturaXlImporter(f.Db, new IbanNetBankAccountValidator()).Analyze([Staged(107, "FV 7/10/2099"), Staged(108, "FV 8/10/2099")], default);
        Assert.Null(error);
        Assert.Contains("bez wystawcy", fetched!.Items[0].Problem);
        Assert.Equal(("New", true), (fetched.Items[1].Action, fetched.Items[1].Saves));
        Assert.Contains("999,00", fetched.Items[1].Attention);
        Assert.Null((await f.Db.Documents.AsNoTracking().SingleAsync(x => x.Id == pending.Id)).AuthorContractorId);
    }

    // R06: suma ulg na złe długi tej samej faktury nie przekracza jej kwot — ani przy kolejnym zapisie, ani przy poprawce wiersza.
    [PreservedVatSqlFact]
    public async Task R06_BadDebtReductions_NeverExceedInvoice()
    {
        await using var f = await Fixture.Open();
        var document = await f.Create(f.Data(f.Sale, new(2026, 5, 4), null, f.Line(1, 1000, 230)) with { Payments = [new(DocumentPaymentKind.Due, new(2026, 6, 3))] });
        var register = Root + $"/documents/{document.Id}/vat-register";
        async Task<VatEntryProposal> Propose(decimal? amount) =>
            await Ok<VatEntryProposal>(f.Edit.PostAsJsonAsync(register + "/bad-debt/proposal", new VatBadDebtRequest("BadDebt", null, null, null, amount, null), Web));
        Task<HttpResponseMessage> Save(VatEntryProposal proposal) =>
            f.Edit.PostAsJsonAsync(register, new VatEntrySaveRequest(Guid.NewGuid(), proposal.DocumentRowVersion, proposal.Entries, proposal.RegisterState), Web);
        await Ok<VatDocumentRegister>(Save(await Ok<VatEntryProposal>(f.Edit.PostAsJsonAsync(register + "/proposal", new VatEntryProposalRequest(), Web))));
        var first = await Propose(984);
        await Ok<VatDocumentRegister>(Save(first));

        // Kwoty wpisane ręcznie sprawdza serwer; reszta (246 zł brutto) się zapisuje.
        var rest = await Propose(null);
        await Refused(Save(rest with { Entries = [rest.Entries[0] with { Amounts = first.Entries[0].Amounts }] }), "vat_bad_debt_exceeded");
        var saved = await Ok<VatDocumentRegister>(Save(rest));
        var last = saved.Entries.Where(x => x.EventKind == VatEntryEventKinds.BadDebt).MaxBy(x => x.Id)!;
        Assert.Equal([("K_19", -200m), ("K_20", -46m)], last.Amounts.Select(x => (x.Field, x.Amount)));
        Assert.NotEmpty((await Propose(1)).Blocking!);
        await Refused(f.Edit.PutAsJsonAsync(Root + $"/vat-register/entries/{last.Id}", new VatEntryUpdateRequest(last.RowVersion, last.Period, last.VatRegisterId, last.SaleDate,
            [new("K_19", -201m), new("K_20", -46.23m)], last.Markers), Web), "vat_bad_debt_exceeded");
    }

    // R03: pozycja kosztowa z samym brutto, bez stawki i VAT, nie trafia do księgi po cichu.
    [PreservedVatSqlFact]
    public async Task R03_CostWithoutKnownNet_IsNotBookedSilently()
    {
        await using var f = await Fixture.Open();
        await f.Form(2099, IncomeTaxForms.Scale);
        var data = f.Data(f.Purchase, new(2099, 3, 5));
        var document = await f.Create(data with { Lines = [new(LineNumber: 1, Name: "Papier", GrossAmount: 123m)], VatSummaries = [] });
        var saved = await f.Patch(document.Id, DocumentFields.AccountingCategory, f.CostBook, null);
        Assert.False(await f.Db.KpirEntries.AnyAsync(x => x.DocumentId == document.Id), string.Join(" ", saved.Messages));
        Assert.Contains(saved.Messages, x => x.Contains("Pozycje bez kwoty netto"));
    }

    // R25: pozycja, która dopiero po zmianie dokumentu wchodzi według stawki podstawowej, wymaga zgody użytkownika.
    [PreservedVatSqlFact]
    public async Task R25_LineFallingBackToDefaultRate_AsksForConsent()
    {
        await using var f = await Fixture.Open();
        await Ok<JsonElement>(f.Edit.PutAsJsonAsync(Root + "/tax-settings/years/2027/1",
            new TaxYearSettingRequest(IncomeTaxForms.LumpSum, AdvancePaymentModes.Monthly, VatStatuses.Active, null, LumpSumRate: 8.5m), Web));
        var rated = await f.Db.AccountingCategories.AsNoTracking().Where(x => x.LumpSumRate == 12m).OrderBy(x => x.Id).FirstAsync();
        var sale = await f.Create(f.Data(f.Sale, new(2027, 6, 5)));
        await f.Patch(sale.Id, DocumentFields.AccountingCategory, rated.Id, null);
        Assert.Single(await f.Db.RevenueEntries.AsNoTracking().Where(x => x.DocumentId == sale.Id).ToListAsync());
        await f.Agreed(sale.Id, DocumentFields.AccountingCategory, f.SalesBook, rated.Id, "ledger_rate");
        var entry = await f.Db.RevenueEntries.AsNoTracking().Include(x => x.Amounts).SingleAsync(x => x.DocumentId == sale.Id);
        Assert.Equal([(8.5m, 100m)], entry.Amounts.Select(x => (x.Rate, x.Amount)));
        // Zatwierdzona stawka nie jest pytaniem przy kolejnych zmianach tej samej pozycji.
        await f.Patch(sale.Id, DocumentFields.IssuePlace, "Miasto", null);
    }

    // R12: odliczenie VAT zmienione po przygotowaniu propozycji nie trafia do księgi starą kwotą; R27: wpis zbiorczy pomija dokument
    // zmieniony po wczytaniu listy.
    [PreservedVatSqlFact]
    public async Task R12_R27_Kpir_ChangedVatOrDocument_IsNotBookedFromOldData()
    {
        await using var f = await Fixture.Open();
        await f.Form(2099, IncomeTaxForms.Scale);
        var document = await f.Create(f.Data(f.Purchase, new(2099, 4, 5), null, f.Line(1, 100, 23) with { AccountingCategoryId = f.CostBook }));
        var (vat, kpir) = (Root + $"/documents/{document.Id}/vat-register", Root + $"/documents/{document.Id}/kpir");
        var entry = await Ok<VatEntryProposal>(f.Edit.PostAsJsonAsync(vat + "/proposal", new VatEntryProposalRequest(), Web));
        var register = await Ok<VatDocumentRegister>(f.Edit.PostAsJsonAsync(vat, new VatEntrySaveRequest(Guid.NewGuid(), entry.DocumentRowVersion, entry.Entries, entry.RegisterState), Web));
        Task<KpirProposal> Propose() => Ok<KpirProposal>(f.Edit.PostAsJsonAsync(kpir + "/proposal", new { }, Web));
        Task<HttpResponseMessage> Save(KpirProposal x) => f.Edit.PostAsJsonAsync(kpir, new KpirSaveRequest(Guid.NewGuid(), x.DocumentRowVersion, x.Entries, x.VatState), Web);
        var before = await Propose();
        Assert.Equal(("23.00", 100m), (before.VatState, before.Entries[0].OtherExpenses));

        // Odliczenie poprawione do połowy — koszt rośnie o nieodliczony VAT.
        var saved = register.Entries.Single();
        await Ok<JsonElement>(f.Edit.PutAsJsonAsync(Root + $"/vat-register/entries/{saved.Id}", new VatEntryUpdateRequest(saved.RowVersion, saved.Period, saved.VatRegisterId, saved.SaleDate,
            [new("K_42", 100m), new("K_43", 11.5m)], saved.Markers), Web));
        await Refused(Save(before), "kpir_vat_changed");
        Assert.False(await f.Db.KpirEntries.AnyAsync(x => x.DocumentId == document.Id));
        var pending = (await Ok<KpirPendingDocument[]>(f.Read.GetAsync(Root + "/kpir/209904/pending"))).Single(x => x.DocumentId == document.Id);
        await f.Patch(document.Id, DocumentFields.IssuePlace, "Miasto", null);
        Task<KpirBatchResponse> Batch(string version) =>
            Ok<KpirBatchResponse>(f.Edit.PostAsJsonAsync(Root + "/kpir/batch", new KpirBatchRequest([document.Id], [new(document.Id, version)]), Web));
        Assert.Equal(PendingDocumentSeen.ChangedText, Assert.Single((await Batch(pending.RowVersion!)).Skipped).Reason);
        Assert.Equal(1, (await Batch(await f.Version(document.Id))).Saved);
        Assert.Equal(111.5m, (await f.Db.KpirEntries.AsNoTracking().SingleAsync(x => x.DocumentId == document.Id)).OtherExpenses);
    }

    // R27: stawka zatwierdzona na liście jest inna niż przy zapisie; R26: wpis pozycji, której zmieniono datę, zachowuje uwagi.
    [PreservedVatSqlFact]
    public async Task R26_R27_Revenue_ChangedRateIsSkipped_AndNotesFollowMovedLine()
    {
        await using var f = await Fixture.Open();
        Task Default(decimal rate, string? version) => Ok<JsonElement>(f.Edit.PutAsJsonAsync(Root + "/tax-settings/years/2027/1",
            new TaxYearSettingRequest(IncomeTaxForms.LumpSum, AdvancePaymentModes.Monthly, VatStatuses.Active, version, LumpSumRate: rate), Web));
        await Default(8.5m, null);
        var rated = await f.Db.AccountingCategories.AsNoTracking().Where(x => x.LumpSumRate == 12m).OrderBy(x => x.Id).FirstAsync();
        var data = f.Data(f.Sale, new(2027, 6, 30), null,
            f.Line(1, 100, 23) with { LineSaleDate = new(2027, 6, 3), AccountingCategoryId = rated.Id }, f.Line(2, 200, 46) with { LineSaleDate = new(2027, 6, 10), AccountingCategoryId = rated.Id });
        var document = await f.Create(data);
        Task<RevenueBatchResponse> Batch(decimal rate) => Ok<RevenueBatchResponse>(f.Edit.PostAsJsonAsync(Root + "/revenue-entries/batch",
            new RevenueBatchRequest([document.Id], [new(document.Id, document.RowVersion, [rate])]), Web));
        Assert.Contains("Stawka ryczałtu zmieniła się", Assert.Single((await Batch(8.5m)).Skipped).Reason);
        Assert.Equal(1, (await Batch(12m)).Saved);
        var second = await f.Db.RevenueEntries.SingleAsync(x => x.DocumentId == document.Id && x.RevenueDate == new DateOnly(2027, 6, 10));
        second.Notes = "Uwaga użytkownika";
        await f.Db.SaveChangesAsync();

        var changed = data with { Lines = [data.Lines![0], data.Lines[1] with { LineSaleDate = new(2027, 6, 12) }] };
        var request = new DocumentWriteRequest(changed, RowVersion: await f.Version(document.Id));
        using var asked = await f.Edit.PutAsJsonAsync(Root + $"/documents/{document.Id}", request, Web);
        if (!asked.IsSuccessStatusCode)
        {
            var refusal = await Refused(f.Edit.PutAsJsonAsync(Root + $"/documents/{document.Id}", request, Web), DocumentConfirmation.Code);
            await Ok<JsonElement>(f.Edit.PutAsJsonAsync(Root + $"/documents/{document.Id}", request with { Agreement = refusal.Confirmation!.Token }, Web));
        }
        var entries = await f.Db.RevenueEntries.AsNoTracking().Where(x => x.DocumentId == document.Id).OrderBy(x => x.RevenueDate).ToListAsync();
        Assert.Equal([(new DateOnly(2027, 6, 3), null), (new DateOnly(2027, 6, 12), "Uwaga użytkownika")], entries.Select(x => (x.RevenueDate, x.Notes)));
        Assert.Equal(second.Id, entries[1].Id);
    }
}
