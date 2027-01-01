using System.Net.Http.Json;
using System.Text.Json;
using Microsoft.EntityFrameworkCore;
using Vatowiec.Core.Application;
using Vatowiec.Core.Domain;
using Vatowiec.SharedContracts;
using static Vatowiec.Tests.DocumentFieldsApiSqlTests;

namespace Vatowiec.Tests;

// ADR-092 §11.22: „Nowa sprzedaż” — użytkownik podaje kontrahenta, nazwę i kwotę, resztę uzupełnia serwer (dane fikcyjne).
[Collection("LocalSql")]
[Trait("Category", "SqlIntegration")]
public sealed class DocumentSaleSqlTests
{
    private static readonly DateOnly Today = PolishTime.Today(TimeProvider.System);
    private static readonly int Period = Today.Year * 100 + Today.Month;

    // Wspólne z DocumentRemovalSqlTests.
    internal sealed class Sale(Fixture f)
    {
        private readonly string root = "/api/v1/companies/aaaaaaaa-0000-4000-8000-000000000001";
        private static readonly JsonSerializerOptions Web = new(JsonSerializerDefaults.Web);
        public int Buyer, Foreign, Seller, Client;

        public static async Task<Sale> Open(Fixture f, string form = IncomeTaxForms.LumpSum, decimal? rate = 5.5m)
        {
            var sale = new Sale(f);
            await Ok<JsonElement>(f.Edit.PutAsJsonAsync(sale.root + $"/tax-settings/years/{Today.Year}/1", new TaxYearSettingRequest(form, AdvancePaymentModes.Monthly, VatStatuses.Active, null, LumpSumRate: rate), Web));
            var code = Guid.NewGuid().ToString("N")[..8];
            var polish = new Contractor("P" + code, "Fikcyjna Beta sp. z o.o.", "PL"); var german = new Contractor("D" + code, "Fikcyjna Gamma GmbH", "DE");
            f.Db.Contractors.AddRange(polish, german); await f.Db.SaveChangesAsync();
            (sale.Buyer, sale.Foreign) = (polish.Id, german.Id);
            sale.Seller = (await f.Db.DocumentPartyRoles.AsNoTracking().SingleAsync(x => x.Code == "Seller")).Id;
            sale.Client = (await f.Db.DocumentPartyRoles.AsNoTracking().SingleAsync(x => x.Code == "Buyer")).Id;
            return sale;
        }

        // Wcześniejsza faktura firmy: z niej wynikają numer, miejsce, jednostka, stawka i płatność.
        public Task<DocumentResponse> Earlier(int number, int days = 7, string unit = "szt.")
        {
            var data = f.Data(f.Sale, Today, null, f.Line(1, 100, 23) with { Unit = unit });
            return f.Create(data with
            {
                Header = data.Header with { Number = $"{number}/{Today.Year}", IssuePlace = "Miasto", AuthorContractorId = 0 },
                Parties = [new(Seller, 0), new(Client, Buyer)],
                Payments = [new(DocumentPaymentKind.Due, Today.AddDays(days), PaymentMethodCode: "TRANSFER")]
            });
        }

        public Task<DocumentResponse> New() => Ok<DocumentResponse>(f.Edit.PostAsJsonAsync(root + "/documents",
            new DocumentWriteRequest(new(new DocumentHeaderData(f.Sale), Parties: [new(Seller, 0)]), OperationId: Guid.NewGuid()) { Defaults = true }, Web));

        // Seria numeracji przypisana rodzajowi: numeru dokumentu albo ewidencyjnego.
        public async Task<int> Series(int kind, string pattern, bool document, bool continuity = false)
        {
            var series = new NumberingSeries { Code = Guid.NewGuid().ToString("N")[..12], Pattern = pattern, ResetPeriod = "Year", IsActive = true, CheckContinuity = continuity };
            f.Db.NumberingSeries.Add(series); await f.Db.SaveChangesAsync();
            if (document) await f.Db.DocumentKinds.Where(x => x.Id == kind).ExecuteUpdateAsync(u => u.SetProperty(x => x.DocumentNumberSeriesId, series.Id));
            else await f.Db.DocumentKinds.Where(x => x.Id == kind).ExecuteUpdateAsync(u => u.SetProperty(x => x.NumberingSeriesId, series.Id));
            return series.Id;
        }
        public Task SetNumber(int id, string number) => f.Db.Documents.Where(x => x.Id == id).ExecuteUpdateAsync(u => u.SetProperty(x => x.Number, number));

        // Komórka „Pozycji” pod listą.
        public async Task<DocumentFieldsResponse> Line(int id, int place, string column, object? value, object? seen = null) => await Ok<DocumentFieldsResponse>(f.Send(id,
            new DocumentFieldsRequest(Guid.NewGuid(), [new(DocumentRowFields.LinePrefix + column, value?.ToString(), seen?.ToString(), place)], RowVersion: await f.Version(id)) { Defaults = true }));
        public async Task<DocumentData> Data(int id) => (await Ok<DocumentResponse>(f.Read.GetAsync(root + $"/documents/{id}"))).Data;
        public async Task<DocumentResponse> SaveForm(int id, DocumentData data) => await Ok<DocumentResponse>(f.Edit.PutAsJsonAsync(root + $"/documents/{id}", new DocumentWriteRequest(data, await f.Version(id)) { Defaults = true }, Web));

        public Task<DocumentFieldsResponse> Type(int id, string field, object? value, object? seen = null) =>
            Ok<DocumentFieldsResponse>(f.Send(id, new DocumentFieldsRequest(Guid.NewGuid(), [new(field, value?.ToString(), seen?.ToString())]) { Defaults = true }));
    }

    [PreservedVatSqlFact]
    public async Task ThreeValuesGiveCompleteInvoice_InVatRegisterAndLumpSumRecords()
    {
        await using var f = await Fixture.Open();
        var sale = await Sale.Open(f);
        await sale.Earlier(1); await sale.Earlier(2);
        var created = await sale.New();
        var header = created.Data.Header;
        Assert.Equal(($"3/{Today.Year}", Today, Today, "Miasto", 0), (header.Number, header.IssueDate!.Value, header.SaleDate!.Value, header.IssuePlace, header.AuthorContractorId!.Value));
        var buyer = await sale.Type(created.Id, DocumentFields.Counterparty, sale.Buyer);
        Assert.Equal((Today.AddDays(7), "TRANSFER"), (buyer.Item.PaymentDueDate!.Value, buyer.Item.PaymentMethodCode));
        var named = await sale.Type(created.Id, DocumentFields.ItemName, "odlew");
        Assert.False(named.Item.InVatRegister); Assert.Empty(named.Messages);
        var done = await sale.Type(created.Id, DocumentFields.NetTotal, "1000");
        var x = done.Item;
        Assert.Equal((1000m, 230m, 1230m, "23", 1), (x.NetTotal!.Value, x.VatTotal!.Value, x.TotalAmount!.Value, x.VatRate, x.LineCount!.Value));
        Assert.Equal((1m, 1000m, "szt.", "odlew"), (x.FirstLineQuantity!.Value, x.FirstLineUnitPriceNet!.Value, x.FirstLineUnit, x.ItemName));
        Assert.True(x.InVatRegister, string.Join(" ", done.Messages)); Assert.True(x.InLedger, string.Join(" ", done.Messages));
        Assert.Empty(x.Gaps ?? []);
        Assert.Equal(Period, Assert.Single(await f.Entries(created.Id)).Period);
        Assert.Equal("K_19=1000.00 K_20=230.00", await f.Amounts(created.Id));
        var revenue = await f.Db.RevenueEntries.AsNoTracking().SingleAsync(e => e.DocumentId == created.Id);
        Assert.Equal(Period, revenue.Period);
        // Poprawka kwoty idzie za dokumentem; rejestru wycofanego przez użytkownika program nie wpisuje ponownie.
        Assert.Equal((1500m, 1500m), ((await sale.Type(created.Id, DocumentFields.NetTotal, "1500", "1000")).Item.FirstLineUnitPriceNet!.Value, 1500m));
        await sale.Type(created.Id, DocumentFields.VatRegister, null, x.VatRegisterIds);
        Assert.False((await sale.Type(created.Id, DocumentFields.ItemName, "odlew 2", "odlew")).Item.InVatRegister);
    }

    // Uwagi właściciela 2026-12-26: nabywca i nazwa na liście, ilość i cena w „Pozycjach” — kwoty, waluta, rejestr i ryczałt wpisują się same.
    [PreservedVatSqlFact]
    public async Task QuantityAndPriceTypedInLines_CompleteTheInvoice()
    {
        await using var f = await Fixture.Open();
        var sale = await Sale.Open(f);
        await sale.Earlier(1); await sale.Earlier(2);
        var created = await sale.New();
        Assert.Equal("PLN", created.Data.Header.CurrencyCode);
        var id = created.Id;
        await sale.Type(id, DocumentFields.Counterparty, sale.Buyer);
        await sale.Type(id, DocumentFields.ItemName, "odlew");
        var pieces = await sale.Line(id, 1, "Quantity", "25", "1");
        Assert.Empty(pieces.Messages); Assert.Null(pieces.Item.TotalAmount);
        var done = await sale.Line(id, 1, "UnitPriceNet", "150");
        var x = done.Item;
        Assert.Equal((3750m, 862.5m, 4612.5m), (x.NetTotal!.Value, x.VatTotal!.Value, x.TotalAmount!.Value));
        Assert.True(x.InVatRegister, string.Join(" ", done.Messages)); Assert.True(x.InLedger, string.Join(" ", done.Messages));
        Assert.Empty(x.Gaps ?? []); Assert.NotNull(x.AccountingCategoryIds);
        Assert.Equal("K_19=3750.00 K_20=862.50", await f.Amounts(id));
        // Nowa pozycja dostaje stawkę, kategorie i jednostkę; po cenie ewidencja idzie za sumą obu.
        await sale.Line(id, 2, "Name", "transport");
        var second = (await sale.Data(id)).Lines![1];
        Assert.Equal((f.Rate, f.Kr, 1m, "szt."), (second.VatRateId!.Value, second.VatCategoryId!.Value, second.Quantity!.Value, second.Unit));
        var both = await sale.Line(id, 2, "UnitPriceNet", "100");
        Assert.Equal((3850m, 885.5m, 4735.5m), (both.Item.NetTotal!.Value, both.Item.VatTotal!.Value, both.Item.TotalAmount!.Value));
        Assert.Equal("K_19=3850.00 K_20=885.50", await f.Amounts(id));
        Assert.True(both.Item.InLedger); Assert.Empty(both.Item.Gaps ?? []);
        // Kwoty dokumentu z jedną pozycją zmienia się też na liście, mimo ceny i ilości.
        var other = (await sale.New()).Id;
        await sale.Type(other, DocumentFields.Counterparty, sale.Buyer);
        await sale.Line(other, 1, "Name", "odlew"); await sale.Line(other, 1, "Quantity", "2", "1"); await sale.Line(other, 1, "UnitPriceNet", "50");
        var typed = await sale.Type(other, DocumentFields.NetTotal, "90", "100");
        Assert.Equal((90m, 20.7m, 110.7m), (typed.Item.NetTotal!.Value, typed.Item.VatTotal!.Value, typed.Item.TotalAmount!.Value));
        // Cena idzie za wpisaną wartością (§11.31), więc uwagi o różnicy między ceną a wartością nie ma.
        Assert.Equal(45m, typed.Item.FirstLineUnitPriceNet); Assert.DoesNotContain(typed.Messages, m => m.Contains("100,00 netto"));
    }

    // Faktura zapisana z kwotami w pozycji, ale bez podsumowania VAT, wartości brutto i rejestru: kończy ją wybór rejestru albo zapis formularza.
    [PreservedVatSqlFact]
    public async Task UnfinishedInvoice_IsCompletedByRegisterOrForm()
    {
        await using var f = await Fixture.Open();
        var sale = await Sale.Open(f);
        await sale.Earlier(1);
        var category = (await sale.Type((await Finished()).Id, DocumentFields.Description, "wzór")).Item;
        async Task<DocumentListItem> Finished()
        {
            var id = (await sale.New()).Id;
            await sale.Type(id, DocumentFields.Counterparty, sale.Buyer);
            return (await sale.Type(id, DocumentFields.NetTotal, "100")).Item;
        }
        async Task<int> Unfinished(string number) => (await f.Create(new(new DocumentHeaderData(f.Sale, CurrencyCode: "PLN", IssueDate: Today, SaleDate: Today, Number: number),
            [f.Line(1, 3750, 862.5m) with { Quantity = 25, UnitPriceNet = 150, GrossAmount = 4612.5m, AccountingCategoryId = int.Parse(category.AccountingCategoryIds!) }],
            Parties: [new(sale.Seller, 0), new(sale.Client, sale.Buyer)]))).Id;
        var first = await Unfinished("FIX/A");
        var chosen = await sale.Type(first, DocumentFields.VatRegister, category.VatRegisterIds);
        Assert.Equal((4612.5m, 862.5m, true), (chosen.Item.TotalAmount!.Value, chosen.Item.VatTotal!.Value, chosen.Item.InVatRegister));
        Assert.True(chosen.Item.InLedger, string.Join(" ", chosen.Messages)); Assert.Empty(chosen.Item.Gaps ?? []);
        Assert.Equal("K_19=3750.00 K_20=862.50", await f.Amounts(first));

        var form = await Unfinished("FIX/B");
        var data = await sale.Data(form);
        var saved = await sale.SaveForm(form, data with { Header = data.Header with { TotalAmount = 4612.5m }, VatSummaries = [new(f.Kr, f.Rate, 3750, 862.5m)] });
        Assert.Equal("K_19=3750.00 K_20=862.50", await f.Amounts(form));
        Assert.True(await f.Db.RevenueEntries.AsNoTracking().AnyAsync(e => e.DocumentId == form), string.Join(" ", saved.Messages ?? []));
    }

    [PreservedVatSqlFact]
    public async Task WithoutOneAnswer_FieldStaysEmpty_AndTypedValuesAreKept()
    {
        await using var f = await Fixture.Open();
        var sale = await Sale.Open(f, rate: null);
        await sale.Earlier(1, 7); await sale.Earlier(2, 14, "kg");
        var id = (await sale.New()).Id;
        // Własny numer i data zostają; terminu, jednostki i stawki ryczałtu nie da się ustalić.
        await sale.Type(id, DocumentFields.Number, "FIX/99", $"3/{Today.Year}");
        await sale.Type(id, DocumentFields.Counterparty, sale.Buyer);
        await sale.Type(id, DocumentFields.ItemName, "odlew");
        var x = (await sale.Type(id, DocumentFields.TotalAmount, "123")).Item;
        Assert.Equal(("FIX/99", (DateOnly?)null, "TRANSFER", (string?)null, (string?)null), (x.Number, x.PaymentDueDate, x.PaymentMethodCode, x.FirstLineUnit, x.AccountingCategoryIds));
        Assert.Equal((100m, 23m, 123m), (x.NetTotal!.Value, x.VatTotal!.Value, x.TotalAmount!.Value));
        Assert.False(x.InLedger);
        // Zagraniczny nabywca: o rodzaju transakcji decyduje użytkownik.
        var abroad = (await sale.New()).Id;
        await sale.Type(abroad, DocumentFields.Counterparty, sale.Foreign);
        var sold = (await sale.Type(abroad, DocumentFields.NetTotal, "100")).Item;
        Assert.Null(sold.VatCategoryIds); Assert.False(sold.InVatRegister);
    }

    // ADR-092 §11.23: numer faktury według serii użytkownika — ciągnie dotychczasową numerację, także gdy numery nie mają jednego układu.
    [PreservedVatSqlFact]
    public async Task NumberComesFromSeriesOfKind_InternalNumberFromOther()
    {
        await using var f = await Fixture.Open();
        var sale = await Sale.Open(f);
        await sale.Earlier(14); await sale.SetNumber((await sale.Earlier(3)).Id, "inny układ");
        await sale.Series(f.Sale, "{NR}/{RRRR}", document: true); await sale.Series(f.Sale, "RS/{NR:3}", document: false); await sale.Series(f.Purchase, "RZ/{NR:3}", document: false);
        var first = (await sale.New()).Data.Header; var second = (await sale.New()).Data.Header;
        Assert.Equal(($"15/{Today.Year}", $"16/{Today.Year}", "RS/001", "RS/002"), (first.Number, second.Number, first.InternalNumber, second.InternalNumber));
        // Dokument z formularza bez numeru dostaje następny, z numerem — zostaje przy swoim.
        Assert.Equal($"17/{Today.Year}", (await f.Create(f.Data(f.Sale, Today) with { Header = new(f.Sale, IssueDate: Today) })).Data.Header.Number);
        Assert.Equal("W/1", (await f.Create(f.Data(f.Sale, Today) with { Header = new(f.Sale, IssueDate: Today, Number: "W/1") })).Data.Header.Number);
        // Nowy wiersz zamieniony na zakup: numer ewidencyjny z serii zakupu, a numer sprzedaży wraca do serii.
        var turned = (await sale.New()).Id;
        await sale.Type(turned, DocumentFields.Kind, f.Purchase, f.Sale);
        var header = (await sale.Data(turned)).Header;
        Assert.Equal((null, "RZ/001"), (header.Number, header.InternalNumber));
        Assert.Equal($"18/{Today.Year}", (await sale.New()).Data.Header.Number);
        Assert.Equal(5, (await f.Db.NumberingCounters.AsNoTracking().Where(x => f.Db.DocumentKinds.Any(k => k.Id == f.Sale && k.NumberingSeriesId == x.NumberingSeriesId)).SumAsync(x => x.LastNumber)));
        // Wzór bez licznika dałby wszystkim ten sam numer.
        using var refused = await f.Edit.PostAsJsonAsync("/api/v1/companies/aaaaaaaa-0000-4000-8000-000000000001/document-dictionaries/NumberingSeries",
            new DocumentDictionaryWriteRequest(new() { ["Code"] = "BEZNR", ["Pattern"] = "FV/{RRRR}", ["IsActive"] = "true" }, OperationId: Guid.NewGuid()));
        Assert.Equal(System.Net.HttpStatusCode.BadRequest, refused.StatusCode);
        Assert.Contains("NR", await refused.Content.ReadAsStringAsync());
    }

    // ADR-092 §11.23: FS zmieniona na FZ — numer i datę podaje użytkownik, stawka domyślna, termin tylko z warunków dostawcy (§11.24), rejestru i kategorii program nie wybiera.
    [PreservedVatSqlFact]
    public async Task KindChangedToPurchase_LeavesTaxDecisionsToUser()
    {
        await using var f = await Fixture.Open();
        var sale = await Sale.Open(f, IncomeTaxForms.Linear, null);
        await sale.Earlier(1);
        var before = f.Data(f.Purchase, Today, null, f.Line(1, 50, 11.5m));
        await f.Create(before with { Parties = [new(sale.Seller, sale.Buyer), new(sale.Client, 0)], Payments = [new(DocumentPaymentKind.Due, Today.AddDays(21), PaymentMethodCode: "TRANSFER")] });
        var created = await sale.New(); var id = created.Id;
        // Kolejna sprzedaż dodana w międzyczasie nie przeszkadza rozpoznać numeru nadanego przez program.
        await sale.New();
        await sale.Type(id, DocumentFields.Kind, f.Purchase, f.Sale);
        var data = await sale.Data(id);
        Assert.Equal((null, null, null, null, null, "PLN"), (data.Header.Number, data.Header.IssueDate, data.Header.SaleDate, data.Header.IssuePlace, data.Header.AuthorContractorId, data.Header.CurrencyCode));
        Assert.Equal(sale.Client, Assert.Single(data.Parties!, x => x.ContractorId == 0).PartyRoleId);
        await sale.Type(id, DocumentFields.Counterparty, sale.Buyer);
        await sale.Type(id, DocumentFields.Number, "D/77");
        // Wcześniejszy zakup miał termin 21 dni — bez warunków na karcie dostawcy pole zostaje puste.
        var dated = (await sale.Type(id, DocumentFields.IssueDate, Today.AddDays(-5).ToString("yyyy-MM-dd"))).Item;
        Assert.Null(dated.PaymentDueDate); Assert.Null(dated.PaymentMethodCode);
        await sale.Type(id, DocumentFields.ItemName, "stal");
        var done = await sale.Type(id, DocumentFields.NetTotal, "100");
        var x = done.Item;
        Assert.Equal((100m, 23m, 123m, f.Kr.ToString()), (x.NetTotal!.Value, x.VatTotal!.Value, x.TotalAmount!.Value, x.VatCategoryIds));
        Assert.Equal((null, null), (x.FirstLineQuantity, x.FirstLineUnit));
        Assert.False(x.InVatRegister); Assert.False(x.InLedger); Assert.Null(x.AccountingCategoryIds);
        Assert.Contains(DocumentGaps.AccountingCategory, x.Gaps); Assert.Contains(DocumentGaps.VatRegister, x.Gaps);
        // Z powrotem na sprzedaż: numer i daty nadaje program, a wpisane przez użytkownika zostają.
        await sale.Type(id, DocumentFields.Kind, f.Sale, f.Purchase);
        Assert.Equal(("D/77", Today.AddDays(-5)), ((await sale.Data(id)).Header.Number, (await sale.Data(id)).Header.IssueDate!.Value));
    }

    // ADR-092 §11.24: stawka zakupu z kartoteki towarów i usług, bez niej domyślna z ustawień firmy; termin i forma z karty dostawcy.
    [PreservedVatSqlFact]
    public async Task PurchaseRateAndTerm_ComeFromCatalogueAndSupplierTerms()
    {
        await using var f = await Fixture.Open();
        var sale = await Sale.Open(f, IncomeTaxForms.Linear, null);
        var eight = (await f.Db.VatRates.AsNoTracking().SingleAsync(x => x.Code == "8")).Id; var five = (await f.Db.VatRates.AsNoTracking().SingleAsync(x => x.Code == "5")).Id;
        var name = "Towar fikcyjny " + Guid.NewGuid().ToString("N")[..8];
        f.Db.Products.Add(new Product { Name = name, VatRateId = eight });
        var terms = new ContractorTradeTerms(sale.Buyer, "Purchase"); terms.Update(14, "TRANSFER", null, null, null);
        f.Db.ContractorTradeTerms.Add(terms); await f.Db.SaveChangesAsync();
        async Task<DocumentListItem> Purchase(string item, int supplier)
        {
            var id = (await sale.New()).Id;
            await sale.Type(id, DocumentFields.Kind, f.Purchase, f.Sale);
            await sale.Type(id, DocumentFields.Counterparty, supplier);
            await sale.Type(id, DocumentFields.IssueDate, Today.ToString("yyyy-MM-dd"));
            await sale.Type(id, DocumentFields.ItemName, item);
            return (await sale.Type(id, DocumentFields.NetTotal, "100")).Item;
        }
        var known = await Purchase(name, sale.Buyer);
        Assert.Equal(("8", 108m, Today.AddDays(14), "TRANSFER"), (known.VatRate, known.TotalAmount!.Value, known.PaymentDueDate!.Value, known.PaymentMethodCode));
        Assert.Equal("23", (await Purchase("inna rzecz", sale.Buyer)).VatRate);
        await f.Db.CompanyProfiles.ExecuteUpdateAsync(u => u.SetProperty(x => x.DefaultPurchaseVatRateId, five));
        Assert.Equal("5", (await Purchase("inna rzecz", sale.Buyer)).VatRate);
        Assert.Null((await Purchase("inna rzecz", sale.Foreign)).VatRate);
    }

    [PreservedVatSqlFact]
    public async Task ClosedVatMonth_KeepsDocumentAndExplains()
    {
        await using var f = await Fixture.Open();
        var sale = await Sale.Open(f, IncomeTaxForms.Linear, null);
        await sale.Earlier(1);
        f.Db.ClosedPeriods.Add(new ClosedPeriod { Area = ClosedPeriodAreas.Vat, Period = Period, ActorName = "test", ClosedAtUtc = DateTimeOffset.UtcNow }); await f.Db.SaveChangesAsync();
        var id = (await sale.New()).Id;
        await sale.Type(id, DocumentFields.Counterparty, sale.Buyer);
        var done = await sale.Type(id, DocumentFields.NetTotal, "100");
        Assert.False(done.Item.InVatRegister);
        Assert.Contains(done.Messages, m => m.StartsWith("Dokumentu nie wpisano do ewidencji VAT."));
        // Księga: kategoria sprzedaży towarów i usług.
        Assert.Equal(f.SalesBook.ToString(), done.Item.AccountingCategoryIds);
        Assert.True(done.Item.InLedger, string.Join(" ", done.Messages));
    }
}
