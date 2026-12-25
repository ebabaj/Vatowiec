using Microsoft.EntityFrameworkCore;
using Vatowiec.Core.Application;
using Vatowiec.Core.Domain;
using Vatowiec.Core.Infrastructure.Persistence;
using Vatowiec.SharedContracts;
using Fixture = Vatowiec.Tests.DocumentFieldsApiSqlTests.Fixture;

namespace Vatowiec.Tests;

// ADR-095: kurs waluty przy zapisie dokumentu — ewidencja VAT liczy kursem VAT, księga kursem PIT. Kursy i dokumenty wymyślone,
// rok 2099, transakcje wycofywane na końcu.
[Collection("LocalSql")]
[Trait("Category", "SqlIntegration")]
public sealed class DocumentRatesSqlTests
{
    private static async Task Publish(Fixture f, DateOnly checkedThrough, params (DateOnly Date, decimal Mid)[] rates)
    {
        await using var system = f.Central();
        foreach (var (date, mid) in rates)
            system.ExchangeRates.Add(new() { CurrencyCode = "EUR", TableType = "A", TableNumber = $"{date:MMdd}/A/NBP/{date.Year}", EffectiveDate = date, Mid = mid, RetrievedAtUtc = DateTimeOffset.UtcNow });
        var sync = await system.ExchangeRateSyncs.SingleOrDefaultAsync();
        if (sync is null) system.ExchangeRateSyncs.Add(sync = new());
        sync.HistoryStartDate ??= new(2025, 1, 1);
        (sync.CheckedThroughA, sync.CheckedThroughB) = (checkedThrough, checkedThrough);
        await system.SaveChangesAsync();
    }

    private static DocumentData Euro(Fixture f, int kind, DateOnly date)
    {
        var data = f.Data(kind, date);
        return data with { Header = data.Header with { CurrencyCode = "EUR", TotalAmount = 123 } };
    }

    private static async Task<(string Kind, decimal? Rate, string? Table, bool Auto)[]> Rates(Fixture f, int id) =>
        [.. (await (from r in f.Db.DocumentExchangeRates.AsNoTracking()
                    join k in f.Db.ExchangeRateKinds.AsNoTracking() on r.ExchangeRateKindId equals k.Id
                    where r.DocumentId == id
                    orderby k.Code
                    select new { k.Code, r.Rate, r.RateTable, r.IsAutomatic }).ToListAsync()).Select(x => (x.Code, x.Rate, x.RateTable, x.IsAutomatic))];

    private static async Task<decimal?> Revenue(Fixture f, int id) => (await f.Db.KpirEntries.AsNoTracking().SingleOrDefaultAsync(x => x.DocumentId == id))?.SalesRevenue;
    private static async Task<int> Register(Fixture f, string code) => (await f.Db.VatRegisters.AsNoTracking().SingleAsync(x => x.Code == code)).Id;

    [PreservedVatSqlFact]
    public async Task Sale_GetsBothRates_VatAndLedgerFollowTheirOwn()
    {
        await using var f = await Fixture.Open();
        await f.Form(2099, IncomeTaxForms.Scale);
        await Publish(f, new(2099, 3, 20), (new(2099, 3, 4), 4.2m), (new(2099, 3, 11), 4.3m));
        var sale = await f.Create(Euro(f, f.Sale, new(2099, 3, 5)));
        Assert.Equal([("DOCUMENT", 4.2m, "0304/A/NBP/2099", true), ("INCOME", 4.2m, "0304/A/NBP/2099", true)], await Rates(f, sale.Id));
        Assert.Contains(sale.Messages!, x => x.Contains("Kurs VAT i Kurs PIT: 4,2000 (tabela 0304/A/NBP/2099 z 04.03.2099)"));

        var register = await Register(f, "SPRZEDAZ");
        var item = (await f.Patch(sale.Id, DocumentFields.VatRegister, register, null)).Item;
        Assert.Equal((4.2m, 4.2m, 516.60m), (item.RateVat!.Value, item.RateIncome!.Value, item.GrossPln!.Value));
        await f.Patch(sale.Id, DocumentFields.AccountingCategory, f.SalesBook, null);
        var amounts = await f.Amounts(sale.Id);
        Assert.Contains("K_19=420.00", amounts); Assert.Contains("K_20=96.60", amounts);
        Assert.Equal(420m, await Revenue(f, sale.Id));

        // Własny kurs PIT zmienia tylko księgę; późniejsza zmiana daty dobiera od nowa tylko kurs wpisany przez program.
        await f.Patch(sale.Id, DocumentFields.RateIncome, "5", "4.2");
        Assert.Equal(500m, await Revenue(f, sale.Id)); Assert.Equal(amounts, await f.Amounts(sale.Id));
        var moved = await f.Patch(sale.Id, DocumentFields.IssueDate, "2099-03-12", "2099-03-05");
        Assert.Equal([("DOCUMENT", 4.3m, "0311/A/NBP/2099", true), ("INCOME", 5m, null, false)], await Rates(f, sale.Id));
        Assert.Contains("K_19=430.00", await f.Amounts(sale.Id)); Assert.Equal(500m, await Revenue(f, sale.Id));
        await f.Undo(sale.Id, moved.Undo!);
        Assert.Equal(4.2m, (await Rates(f, sale.Id))[0].Rate); Assert.Equal(amounts, await f.Amounts(sale.Id));

        // Złe wartości i kurs dokumentu w złotych.
        await f.Refused(sale.Id, "validation_failed", DocumentFields.RateVat, "0", "4.2", status: System.Net.HttpStatusCode.BadRequest);
        var zloty = await f.Create(f.Data(f.Sale, new(2099, 3, 5)));
        Assert.Empty(await Rates(f, zloty.Id));
        await f.Refused(zloty.Id, "document_field_form", DocumentFields.RateVat, "4", null);

        // Korekta bierze kursy faktury pierwotnej, bez pierwotnej — czeka.
        var kind = (await f.Db.DocumentKinds.AsNoTracking().SingleAsync(x => x.Symbol == "FKS")).Id;
        var relation = (await f.Db.DocumentRelationKinds.AsNoTracking().OrderBy(x => x.Id).FirstAsync()).Id;
        var correction = await f.Create(Euro(f, kind, new(2099, 3, 12)) with { Relations = [new(relation, sale.Id)] });
        Assert.Equal([("DOCUMENT", 4.2m, "0304/A/NBP/2099", true), ("INCOME", 5m, null, true)], await Rates(f, correction.Id));
        var alone = await f.Create(Euro(f, kind, new(2099, 3, 12)));
        Assert.Empty(await Rates(f, alone.Id));
        Assert.Contains(alone.Messages!, x => x.Contains("nie wskazuje faktury pierwotnej"));

        // Zmiana na złote usuwa kursy programu.
        var other = await f.Create(Euro(f, f.Sale, new(2099, 3, 5)));
        await f.Patch(other.Id, DocumentFields.Currency, "PLN", "EUR");
        Assert.Empty(await Rates(f, other.Id));
    }

    [PreservedVatSqlFact]
    public async Task MissingTable_Waits_AndFillRatesCompletesTheLedger()
    {
        await using var f = await Fixture.Open();
        await f.Form(2099, IncomeTaxForms.Scale);
        await Publish(f, new(2099, 3, 3));
        var sale = await f.Create(Euro(f, f.Sale, new(2099, 3, 5)));
        Assert.Empty(await Rates(f, sale.Id));
        Assert.Contains(sale.Messages!, x => x.Contains("kursy NBP z 04.03.2099 nie są jeszcze pobrane"));
        await f.Patch(sale.Id, DocumentFields.AccountingCategory, f.SalesBook, null);
        Assert.Null(await Revenue(f, sale.Id));

        await Publish(f, new(2099, 3, 4), (new(2099, 3, 4), 4.21345678m));
        var filled = await f.Patch(sale.Id, DocumentFields.FillRates, null, null);
        Assert.Equal((4.21345678m, 4.21345678m), (filled.Item.RateVat!.Value, filled.Item.RateIncome!.Value));
        Assert.Equal(421.35m, await Revenue(f, sale.Id));
        // Drugi raz nie ma czego zmieniać; wpisany ręcznie zostaje z wyjaśnieniem.
        Assert.Null((await f.Patch(sale.Id, DocumentFields.FillRates, null, null)).Undo);
        await f.Patch(sale.Id, DocumentFields.RateVat, "4.5", "4.21345678");
        var kept = await f.Patch(sale.Id, DocumentFields.FillRates, null, null);
        Assert.Null(kept.Undo); Assert.Contains(kept.Messages, x => x == "Kurs VAT: zostaje wpisany wcześniej.");
        Assert.Equal(4.5m, kept.Item.RateVat);

        // Lista sortuje i filtruje po nowych kolumnach.
        await using var db = f.Db;
        foreach (var column in new[] { DocumentFields.RateVat, DocumentFields.RateIncome, "GrossPln" })
        {
            var search = DocumentTableQuery.Search(db, new(Sort: [new(column, true)], Limit: 5), null);
            Assert.NotNull(search);
            var rows = await TableSorting.Apply(search.Value.Rows, [new(column, true)], DocumentTableQuery.SortKey, DocumentTableQuery.UniqueKey, search.Value.Leading).Take(5).ToListAsync();
            Assert.Contains(rows, x => x.Document.Id == sale.Id);
        }
    }

    [PreservedVatSqlFact]
    public async Task Purchase_LedgerCostUsesIncomeRate_VatUsesVatRate()
    {
        await using var f = await Fixture.Open();
        await f.Form(2099, IncomeTaxForms.Scale);
        await Publish(f, new(2099, 3, 20), (new(2099, 3, 4), 4.2m), (new(2099, 3, 11), 4.3m));
        // Import usług: faktura 5 marca, usługa wykonana 12 marca — dwa różne kursy.
        var service = await f.Category("IM_SERV_EU");
        var data = Euro(f, f.Purchase, new(2099, 3, 5));
        var line = f.Line(1, 100, 0) with { VatCategoryId = service, VatAmount = null, GrossAmount = 100 };
        var cost = await f.Create(data with { Header = data.Header with { SaleDate = new(2099, 3, 12), TotalAmount = 100 }, Lines = [line], VatSummaries = [new(service, f.Rate, 100, null)] });
        Assert.Equal([("DOCUMENT", 4.3m, "0311/A/NBP/2099", true), ("INCOME", 4.2m, "0304/A/NBP/2099", true)], await Rates(f, cost.Id));
        await f.Patch(cost.Id, DocumentFields.VatRegister, await Register(f, "ZAKUP"), null);
        Assert.Contains("430.00", await f.Amounts(cost.Id));
        await f.Patch(cost.Id, DocumentFields.AccountingCategory, f.CostBook, null);
        Assert.Equal(420m, (await f.Db.KpirEntries.AsNoTracking().SingleAsync(x => x.DocumentId == cost.Id)).OtherExpenses);
    }
}
