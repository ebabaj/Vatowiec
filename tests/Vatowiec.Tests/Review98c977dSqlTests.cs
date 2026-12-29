using System.Net;
using System.Net.Http.Json;
using System.Text;
using System.Text.Json;
using Microsoft.EntityFrameworkCore;
using Vatowiec.Core.Application;
using Vatowiec.Core.Domain;
using Vatowiec.Core.Infrastructure;
using Vatowiec.Core.Infrastructure.Documents;
using Vatowiec.Core.Infrastructure.Imports;
using Vatowiec.Core.Infrastructure.Persistence;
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
        await new JpkFaImporter(f.Db).Execute(plan, new FakeRates(), "fikcyjny.xml", false, f.Owner.Id, Guid.NewGuid(), "Fikcyjny", "jpk-test", DateTimeOffset.UtcNow, default);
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

        // Wiersz, od którego policzono ulgę, nie może spaść poniżej niej ani zniknąć; sama uwaga się zapisuje, a po wycofaniu ulg — także kwoty.
        var basis = saved.Entries.Single(x => x.EventKind == VatEntryEventKinds.Regular);
        Task<HttpResponseMessage> Update(VatRegisterEntryItem x, decimal net, decimal vat, string? notes = null) => f.Edit.PutAsJsonAsync(Root + $"/vat-register/entries/{x.Id}",
            new VatEntryUpdateRequest(x.RowVersion, x.Period, x.VatRegisterId, x.SaleDate, [new("K_19", net), new("K_20", vat)], x.Markers, Notes: notes), Web);
        Task<HttpResponseMessage> Withdraw(VatRegisterEntryItem x) => f.Edit.DeleteAsync(Root + $"/vat-register/entries/{x.Id}?rowVersion={Uri.EscapeDataString(x.RowVersion)}");
        await Refused(Update(basis, 500m, 115m), "vat_bad_debt_basis");
        await Refused(Withdraw(basis), "vat_bad_debt_basis");
        var state = await Ok<VatDocumentRegister>(Update(basis, 1000m, 230m, "Uwaga"));
        Assert.Equal([("K_19", 1000m), ("K_20", 230m)], state.Entries.Single(x => x.Id == basis.Id).Amounts.Select(x => (x.Field, x.Amount)));
        foreach (var debt in state.Entries.Where(x => x.EventKind == VatEntryEventKinds.BadDebt)) state = await Ok<VatDocumentRegister>(Withdraw(debt));
        await Ok<VatDocumentRegister>(Update(state.Entries.Single(), 500m, 115m));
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

        // Usunięcie zatwierdzonej pozycji i utrata stawki przez następną to nowe pytanie, choć zajęła jej miejsce; odmowa niczego nie zapisuje.
        var data = f.Data(f.Sale, new(2027, 6, 7), null, f.Line(1, 100, 23) with { Name = "A", AccountingCategoryId = f.SalesBook },
            f.Line(2, 200, 46) with { Name = "B", AccountingCategoryId = rated.Id });
        var two = await f.Create(data);
        await Ok<RevenueBatchResponse>(f.Edit.PostAsJsonAsync(Root + "/revenue-entries/batch", new RevenueBatchRequest([two.Id], [new(two.Id, two.RowVersion, [12m, 8.5m])]), Web));
        async Task<(decimal, decimal)[]> Amounts() => [.. (await f.Db.RevenueEntries.AsNoTracking().Include(x => x.Amounts).SingleAsync(x => x.DocumentId == two.Id))
            .Amounts.OrderBy(x => x.Rate).Select(x => (x.Rate, x.Amount))];
        Assert.Equal([(8.5m, 100m), (12m, 200m)], await Amounts());
        var request = new DocumentWriteRequest(data with { Lines = [data.Lines![1] with { AccountingCategoryId = f.SalesBook }] }, RowVersion: await f.Version(two.Id));
        var asked = await Refused(f.Edit.PutAsJsonAsync(Root + $"/documents/{two.Id}", request, Web), DocumentConfirmation.Code);
        Assert.Contains(asked.Confirmation!.Questions, x => x.Code == "ledger_rate" && x.Message.Contains("B"));
        Assert.Equal([(8.5m, 100m), (12m, 200m)], await Amounts());
        await Ok<JsonElement>(f.Edit.PutAsJsonAsync(Root + $"/documents/{two.Id}", request with { Agreement = asked.Confirmation.Token }, Web));
        Assert.Equal([(8.5m, 200m)], await Amounts());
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
        await Refused(Save(before with { VatState = null }), "validation_failed", HttpStatusCode.BadRequest);
        Assert.False(await f.Db.KpirEntries.AnyAsync(x => x.DocumentId == document.Id));
        var pending = (await Ok<KpirPendingDocument[]>(f.Read.GetAsync(Root + "/kpir/209904/pending"))).Single(x => x.DocumentId == document.Id);
        await f.Patch(document.Id, DocumentFields.IssuePlace, "Miasto", null);
        Task<KpirBatchResponse> Batch(string version) =>
            Ok<KpirBatchResponse>(f.Edit.PostAsJsonAsync(Root + "/kpir/batch", new KpirBatchRequest([document.Id], [new(document.Id, version)]), Web));
        Assert.Equal(PendingDocumentSeen.ChangedText, Assert.Single((await Batch(pending.RowVersion!)).Skipped).Reason);
        // Brak wersji, wersja innego dokumentu i dwie wersje tego samego — dokument pominięty.
        var version = await f.Version(document.Id);
        foreach (var seen in new PendingDocumentSeen[]?[] { null, [], [new(document.Id + 1, version)], [new(document.Id, version), new(document.Id, pending.RowVersion!)] })
            Assert.Equal(PendingDocumentSeen.MissingText, Assert.Single((await Ok<KpirBatchResponse>(f.Edit.PostAsJsonAsync(Root + "/kpir/batch", new KpirBatchRequest([document.Id], seen), Web))).Skipped).Reason);
        Assert.Equal(1, (await Batch(version)).Saved);
        Assert.Equal(111.5m, (await f.Db.KpirEntries.AsNoTracking().SingleAsync(x => x.DocumentId == document.Id)).OtherExpenses);

        // Wpis ręczny nie ma propozycji, więc nie ma też stanu VAT; ponowienie z innym stanem VAT to inna treść żądania.
        var other = await f.Create(f.Data(f.Purchase, new(2099, 4, 6), null, f.Line(1, 10, 2.3m)));
        var manual = new KpirSaveRequest(Guid.NewGuid(), other.RowVersion, [new(209904, new(2099, 4, 6), KpirEntryKinds.Manual, OtherExpenses: 5)]);
        var route = Root + $"/documents/{other.Id}/kpir";
        await Ok<KpirDocumentEntries>(f.Edit.PostAsJsonAsync(route, manual, Web));
        await Ok<KpirDocumentEntries>(f.Edit.PostAsJsonAsync(route, manual, Web));
        await Refused(f.Edit.PostAsJsonAsync(route, manual with { VatState = "-" }, Web), "operation_payload_mismatch");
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
        foreach (var seen in new PendingDocumentSeen[]?[] { null, [new(document.Id, document.RowVersion)] })
            Assert.Equal(PendingDocumentSeen.MissingText, Assert.Single((await Ok<RevenueBatchResponse>(f.Edit.PostAsJsonAsync(Root + "/revenue-entries/batch", new RevenueBatchRequest([document.Id], seen), Web))).Skipped).Reason);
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

        // Połączenie obu dat w jeden wpis usuwa uwagę drugiego — dopiero po zgodzie.
        var merged = new DocumentWriteRequest(data with { Lines = [data.Lines![0], data.Lines[1] with { LineSaleDate = new(2027, 6, 3) }] }, RowVersion: await f.Version(document.Id));
        var question = await Refused(f.Edit.PutAsJsonAsync(Root + $"/documents/{document.Id}", merged, Web), DocumentConfirmation.Code);
        Assert.Contains(question.Confirmation!.Questions, x => x.Code == "ledger_merged" && x.Message.Contains("12.06.2027") && x.Message.Contains("Uwaga użytkownika"));
        Assert.Equal(2, await f.Db.RevenueEntries.AsNoTracking().CountAsync(x => x.DocumentId == document.Id));
        await Ok<JsonElement>(f.Edit.PutAsJsonAsync(Root + $"/documents/{document.Id}", merged with { Agreement = question.Confirmation.Token }, Web));
        Assert.Equal(new DateOnly(2027, 6, 3), (await f.Db.RevenueEntries.AsNoTracking().SingleAsync(x => x.DocumentId == document.Id)).RevenueDate);
    }

    // R08: dokument z kwotą 246 zł i stopką 123 zł nie jest fakturą na 123 zł — powstaje osobny dokument z opisem różnicy.
    [PreservedVatSqlFact]
    public async Task R08_ImportsCompareHeaderTotalBeforeFooter()
    {
        await using var f = await Fixture.Open();
        var nip = await OwnNip(f);
        async Task Footer(Document document, decimal net, decimal vat)
        {
            f.Db.DocumentVatSummaries.Add(new() { DocumentId = document.Id, VatCategoryId = f.Kr, VatRateId = f.Rate, NetAmount = net, VatAmount = vat });
            await f.Db.SaveChangesAsync();
        }
        await Footer(await Stored(f, f.Sale, "FV/1/2099", new(2099, 4, 10), 2460m, Contractor.OwnCompanyId), 1000m, 230m);
        var bytes = Encoding.UTF8.GetBytes(JpkFaTests.Sample(nip));
        var (invoices, errors) = await new JpkFaImporter(f.Db).Analyze(JpkFaParser.Parse(new MemoryStream(bytes)).File!, bytes, default);
        Assert.Empty(errors);
        Assert.Null(invoices!.Invoices.Single(x => x.Invoice.Number == "FV/1/2099").ExistingId);

        await Footer(await Stored(f, f.Sale, "FV 9/10/2099", new(2099, 10, 5), 246m, Contractor.OwnCompanyId), 100m, 23m);
        var xml = FakturaXlTests.Document(0, false, "FV 9/10/2099", "Fikcyjny Nabywca", FakturaXlTests.BuyerNip, 100m);
        var (fetched, error) = await new FakturaXlImporter(f.Db, new IbanNetBankAccountValidator()).Analyze([new(109, false, xml, FakturaXlImporter.Hash(xml))], default);
        Assert.Null(error);
        Assert.Equal("New", fetched!.Items[0].Action);
        Assert.Contains("246,00", fetched.Items[0].Attention);

        // KSeF: zwykła faktura jest osobnym dokumentem, a korekta pasuje także do dokumentu, którego nagłówek ma kwotę po zmianie.
        foreach (var correction in new[] { false, true })
        {
            var number = "R08/" + Guid.NewGuid().ToString("N")[..6];
            string Kind(string x) => correction ? x.Replace("<RodzajFaktury>VAT</RodzajFaktury>", "<RodzajFaktury>KOR</RodzajFaktury><PrzyczynaKorekty>Rabat</PrzyczynaKorekty>" +
                "<DaneFaKorygowanej><DataWystFaKorygowanej>2098-12-02</DataWystFaKorygowanej><NrFaKorygowanej>FV 1/2098</NrFaKorygowanej><NrKSeFN>1</NrKSeFN></DaneFaKorygowanej>") : x;
            var older = await Review20261224SqlTests.FromKsef(f, number, new(2099, 1, 5), Kind);
            await f.Db.KsefInvoices.Where(x => x.DocumentId == older.Id).ExecuteUpdateAsync(u => u.SetProperty(x => x.DocumentId, (int?)null));
            await f.Db.Documents.Where(x => x.Id == older.Id).ExecuteUpdateAsync(u => u.SetProperty(x => x.KsefNumber, (string?)null).SetProperty(x => x.TotalAmount, 246m));
            var newer = await Review20261224SqlTests.FromKsef(f, number, new(2099, 1, 5), Kind);
            Assert.Equal(correction, newer.Id == older.Id);
        }
    }

    // R29: numer nadany tuż po północy w Polsce, gdy w UTC trwa jeszcze poprzedni rok, należy do nowego roku.
    [PreservedVatSqlFact]
    public async Task R29_InternalNumberUsesPolishDay()
    {
        await using var f = await Fixture.Open();
        var series = new NumberingSeries { Code = "FIXR29", Name = "Seria fikcyjna", Pattern = "R29/{RRRR}/{NR:3}", ResetPeriod = "Year", DateSource = "SaleDate", IsActive = true };
        f.Db.NumberingSeries.Add(series);
        await f.Db.SaveChangesAsync();
        await f.Db.DocumentKinds.Where(x => x.Id == f.Sale).ExecuteUpdateAsync(u => u.SetProperty(x => x.NumberingSeriesId, series.Id));
        f.Db.ChangeTracker.Clear();
        var clock = new CompanyProvisioningSqlTests.MutableClock(new(2098, 12, 31, 23, 30, 0, TimeSpan.Zero), TimeZoneInfo.Utc);
        var actor = new VatEntryActor(f.Owner.Id, Guid.NewGuid(), "Fikcyjny", "test");
        var (saved, _) = await new DocumentWriter(f.Db, Guid.Parse("aaaaaaaa-0000-4000-8000-000000000001"), clock, TaxRuleBook.BuiltIn, new FakeRates()).Save(null, new(f.Data(f.Sale, new(2098, 12, 31)), OperationId: Guid.NewGuid()), actor, default);
        Assert.Equal("R29/2099/001", saved.Data.Header.InternalNumber);
    }

    // R30: ponowienie po utracie odpowiedzi zwraca te same komunikaty, także podpowiedź o fakturze w skrzynce KSeF.
    [PreservedVatSqlFact]
    public async Task R30_RetryReturnsKsefHint()
    {
        await using var f = await Fixture.Open();
        var number = "R30/" + Guid.NewGuid().ToString("N")[..6];
        var imported = await Review20261224SqlTests.FromKsef(f, number, new(2099, 1, 5), x => x);
        using (var deleted = await f.Edit.DeleteAsync(Root + $"/documents/{imported.Id}?rowVersion={Uri.EscapeDataString(imported.RowVersion)}")) deleted.EnsureSuccessStatusCode();
        // Faktura zostaje w skrzynce, traci tylko powiązanie.
        Assert.Contains(await f.Db.KsefInvoices.AsNoTracking().Where(x => x.InvoiceNumber == number).ToListAsync(), x => x.DocumentId == null);
        var data = f.Data(f.Purchase, new(2099, 1, 5));
        var request = new DocumentWriteRequest(data with { Header = data.Header with { Number = number, AuthorContractorId = imported.Data.Header.AuthorContractorId, TotalAmount = 123m } }, OperationId: Guid.NewGuid());
        var first = await Ok<DocumentResponse>(f.Edit.PostAsJsonAsync(Root + "/documents", request, Web));
        Assert.Contains(first.Messages!, x => x.Contains("skrzynce KSeF"));
        var retried = await Ok<DocumentResponse>(f.Edit.PostAsJsonAsync(Root + "/documents", request, Web));
        Assert.Equal(JsonSerializer.Serialize(first, Web), JsonSerializer.Serialize(retried, Web));
    }

    // R33: „ewidencja różni się od dokumentu” ma jedną regułę zapisaną dwa razy (lista w SQL i serwis) — oba zapisy muszą odpowiadać tak samo.
    [PreservedVatSqlFact]
    public async Task R33_ListAndServiceAgreeOnDifference()
    {
        await using var f = await Fixture.Open();
        var other = (await f.Db.VatRates.AsNoTracking().SingleAsync(x => x.Code == "8")).Id;
        var failures = new List<string>();
        async Task Check(string name, int id, bool expected)
        {
            f.Db.ChangeTracker.Clear();
            var list = await DocumentTableQuery.Gaps(f.Db, await DocumentTableQuery.GapSetup(f.Db, default)).Where(x => x.Id == id).Select(x => x.Differs).SingleAsync();
            var service = await new VatEntryService(f.Db, TimeProvider.System).Differs(id, default);
            if ((list, service) != (expected, expected)) failures.Add($"{name}: lista {list}, serwis {service}, oczekiwano {expected}");
        }
        // Dokument z dwiema stawkami, w ewidencji; każda zmiana poza programem jest potem cofana.
        async Task Changes(string side, int id)
        {
            var summary = f.Db.DocumentVatSummaries.Where(x => x.DocumentId == id && x.VatRateId == f.Rate);
            var document = f.Db.Documents.Where(x => x.Id == id);
            await Check(side + ", bez zmian", id, false);
            await summary.ExecuteUpdateAsync(u => u.SetProperty(x => x.VatAmount, x => x.VatAmount + 0.01m));
            await Check(side + ", VAT o grosz", id, true);
            await summary.ExecuteUpdateAsync(u => u.SetProperty(x => x.VatAmount, x => x.VatAmount - 0.01m).SetProperty(x => x.NetAmount, x => x.NetAmount - 1m));
            await Check(side + ", netto", id, true);
            await summary.ExecuteUpdateAsync(u => u.SetProperty(x => x.NetAmount, x => x.NetAmount + 1m));
            await document.ExecuteUpdateAsync(u => u.SetProperty(x => x.IssueDate, new DateOnly(2099, 3, 6)));
            await Check(side + ", data wystawienia", id, true);
            await document.ExecuteUpdateAsync(u => u.SetProperty(x => x.IssueDate, new DateOnly(2099, 3, 5)).SetProperty(x => x.Description, "Opis fikcyjny"));
            await Check(side + ", sam opis", id, false);
            f.Db.DocumentVatSummaries.Add(new() { DocumentId = id, VatCategoryId = f.Kr, VatRateId = null, NetAmount = 5m, VatAmount = 0m });
            await f.Db.SaveChangesAsync();
            await Check(side + ", część nieujęta", id, false);
            await f.Db.DocumentVatSummaries.Where(x => x.DocumentId == id && x.VatRateId == null).ExecuteDeleteAsync();
            // ADR-109: stopka bez kwoty netto nie jest różnicą netto, a pusta stawka po obu stronach to ta sama grupa.
            var net = await summary.Select(x => x.NetAmount).SingleAsync();
            await summary.ExecuteUpdateAsync(u => u.SetProperty(x => x.NetAmount, (decimal?)null));
            await Check(side + ", stopka bez netto", id, false);
            await summary.ExecuteUpdateAsync(u => u.SetProperty(x => x.NetAmount, net));
            var bases = f.Db.VatRegisterEntryBases.Where(x => f.Db.VatRegisterEntries.Any(e => e.Id == x.EntryId && e.DocumentId == id));
            var unrated = f.Db.DocumentVatSummaries.Where(x => x.DocumentId == id && x.VatRateId == null);
            await bases.Where(x => x.VatRateId == f.Rate).ExecuteUpdateAsync(u => u.SetProperty(x => x.VatRateId, (int?)null));
            await Check(side + ", stawka tylko w stopce", id, true);
            await summary.ExecuteUpdateAsync(u => u.SetProperty(x => x.VatRateId, (int?)null));
            await Check(side + ", pusta stawka", id, false);
            await unrated.ExecuteUpdateAsync(u => u.SetProperty(x => x.NetAmount, x => x.NetAmount + 1m));
            await Check(side + ", pusta stawka, netto", id, true);
            await unrated.ExecuteUpdateAsync(u => u.SetProperty(x => x.NetAmount, net).SetProperty(x => x.VatRateId, f.Rate));
            await bases.Where(x => x.VatRateId == null).ExecuteUpdateAsync(u => u.SetProperty(x => x.VatRateId, f.Rate));
            await Check(side + ", po przywróceniu", id, false);
        }
        DocumentData Two(int kind) => f.Data(kind, new(2099, 3, 5), null, f.Line(1, 100, 23), f.Line(2, 50, 4) with { VatRateId = other });
        var sale = await f.Create(Two(f.Sale));
        await f.Patch(sale.Id, DocumentFields.VatRegister, VatRegister.SaleId, null);
        await Changes("sprzedaż", sale.Id);
        // Odliczenie 50% i netto pomniejszone w wierszu to nie różnica: porównuje się kwoty dokumentu objęte wierszem.
        var car = await f.Create(Two(f.Purchase));
        await f.Patch(car.Id, DocumentFields.VatRegister, VatRegister.CarId, null);
        await Changes("zakup 50%", car.Id);

        // Sprzedaż w dwóch datach — dwa wiersze jednej stopki.
        var parts = Two(f.Sale);
        var split = await f.Create(parts with { Lines = [parts.Lines![0] with { LineSaleDate = new(2099, 2, 10) }, parts.Lines[1] with { LineSaleDate = new(2099, 3, 4) }] });
        await f.Patch(split.Id, DocumentFields.VatRegister, VatRegister.SaleId, null);
        await Changes("dwie daty", split.Id);

        // Dokument bez stopki VAT: wiersz powstał z pozycji. Różnicą jest dopiero stawka, której pozycje już nie mają — nie sama kwota pozycji.
        var plain = await f.Create(Two(f.Sale) with { VatSummaries = null });
        await f.Patch(plain.Id, DocumentFields.VatRegister, VatRegister.SaleId, null);
        var line = f.Db.DocumentLines.Where(x => x.DocumentId == plain.Id && x.VatRateId == other);
        await Check("bez stopki, bez zmian", plain.Id, false);
        await line.ExecuteUpdateAsync(u => u.SetProperty(x => x.NetAmount, x => x.NetAmount + 10m).SetProperty(x => x.VatAmount, x => x.VatAmount + 0.8m));
        await Check("bez stopki, kwota pozycji", plain.Id, false);
        await line.ExecuteUpdateAsync(u => u.SetProperty(x => x.NetAmount, (decimal?)null).SetProperty(x => x.VatAmount, (decimal?)null));
        await Check("bez stopki, pozycja bez kwot", plain.Id, false);
        await line.ExecuteUpdateAsync(u => u.SetProperty(x => x.VatRateId, f.Rate));
        await Check("bez stopki, inna stawka pozycji", plain.Id, true);

        // Korekty sprzedaży i zakupu: stopka to różnica (kwoty ujemne), pozycje mają stan przed zmianą i po niej.
        foreach (var (name, symbol, register) in new[] { ("korekta sprzedaży", "FKS", VatRegister.SaleId), ("korekta zakupu", "FKZ", VatRegister.PurchaseId) })
        {
            var kind = await f.Db.DocumentKinds.AsNoTracking().SingleAsync(x => x.Symbol == symbol);
            var data = f.Data(kind.Id, new(2099, 3, 5), null, f.Line(1, 100, 23) with { IsBeforeCorrection = true }, f.Line(2, 80, 18.4m));
            var correction = await f.Create(data with
            {
                Header = data.Header with { ReceivedDate = symbol == "FKZ" ? new(2099, 3, 5) : null },
                VatSummaries = [new(f.Kr, f.Rate, -20, -4.6m)]
            });
            var route = Root + $"/documents/{correction.Id}/vat-register";
            var proposal = await Ok<VatEntryProposal>(f.Edit.PostAsJsonAsync(route + "/proposal", new VatEntryProposalRequest(), Web));
            Assert.Equal(VatEntryEventKind.Correction, Assert.Single(proposal.Entries).EventKind);
            await Ok<VatDocumentRegister>(f.Edit.PostAsJsonAsync(route, new VatEntrySaveRequest(Guid.NewGuid(), proposal.DocumentRowVersion, proposal.Entries, proposal.RegisterState), Web));
            await Changes(name, correction.Id);
        }

        // Stawka objęta wierszem zniknęła z dokumentu; dokument bez wiersza; wiersz przeniesiony ze starego programu.
        await f.Db.DocumentLines.Where(x => x.DocumentId == sale.Id && x.VatRateId == other).ExecuteDeleteAsync();
        await f.Db.DocumentVatSummaries.Where(x => x.DocumentId == sale.Id && x.VatRateId == other).ExecuteDeleteAsync();
        await Check("brak stawki", sale.Id, true);
        await Check("poza ewidencją", (await f.Create(Two(f.Sale))).Id, false);
        await f.Db.VatRegisterEntries.Where(x => x.DocumentId == sale.Id).ExecuteUpdateAsync(u => u.SetProperty(x => x.ExportToJpk, false).SetProperty(x => x.ExclusionReason, VatEntryExclusion.Archive));
        await Check("archiwum", sale.Id, false);
        Assert.True(failures.Count == 0, string.Join(Environment.NewLine, failures));
    }
}
