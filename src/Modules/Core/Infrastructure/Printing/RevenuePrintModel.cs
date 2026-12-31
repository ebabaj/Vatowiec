using System.Globalization;
using System.Text.Json.Nodes;
using Vatowiec.Core.Infrastructure.Persistence;
using Vatowiec.SharedContracts;

namespace Vatowiec.Core.Infrastructure.Printing;

// Dane wydruku ewidencji przychodów: wpisy miesięcy jednego roku (z Lp.) i sumy od 1 stycznia do miesiąca przed pierwszym drukowanym.
public sealed record RevenuePrintData(PrintCompany Company, int From, int To, RevenueEntryItem[] Entries, LumpSumAmount[] Before, string? Notice, DateTimeOffset PrintedAt);

// ADR-085 §6, ADR-083: model szablonu „Ewidencja przychodów” według wzoru roku (RevenueRecordRules.Layouts). Zmienne są kontraktem szablonów instalacji.
public static class RevenuePrintModel
{
    // Kolumna stawki: numer ze wzoru albo brak — stawka, której wzór nie przewiduje (np. wprowadzona później w regułach podatkowych),
    // ma dodatkową kolumnę na końcu. AfterTotal — kolumna poza „Ogółem” (10% do 2020 r.).
    private sealed record Column(string Key, decimal Rate, int? Number, bool AfterTotal);

    private static Column[] Columns(RevenueLayout layout, IEnumerable<LumpSumAmount> amounts) =>
    [
        .. layout.Rates.OrderBy(x => x.Value).Select(x => new Column(Key(x.Key), x.Key, x.Value, layout.OutsideTotal.Contains(x.Key))),
        .. amounts.Where(x => x.Amount != 0).Select(x => x.Rate).Distinct().Where(x => !layout.Rates.ContainsKey(x)).OrderDescending().Select(x => new Column(Key(x), x, null, false))
    ];

    public static string Key(decimal rate) => "stawka_" + rate.ToString("0.##", CultureInfo.InvariantCulture).Replace('.', '_');

    public static PrintModel Build(RevenuePrintData data)
    {
        if (data.From < RevenueRecordRules.FirstPeriod)
            throw new PrintTemplateException($"Program zna wzór ewidencji przychodów od {ClosedPeriodAreas.Month(RevenueRecordRules.FirstPeriod)}.");
        var layout = RevenueRecordRules.LayoutFor(data.From / 100);
        var columns = Columns(layout, data.Entries.SelectMany(Amounts).Concat(data.Before));
        var months = new List<(int Period, RevenueEntryItem[] Entries, LumpSumAmount[] ToDate)>();
        var running = data.Before;
        for (var period = data.From; period <= data.To; period++)
        {
            var entries = data.Entries.Where(x => x.Entry.Period == period).ToArray();
            running = LumpSumAmount.Sum(running.Concat(entries.SelectMany(Amounts)));
            months.Add((period, entries, running));
        }
        var model = new JsonObject
        {
            ["firma"] = KpirPrintModel.Company(data.Company),
            ["ewidencja"] = new JsonObject
            {
                ["rok"] = data.From / 100,
                ["od"] = ClosedPeriodAreas.Month(data.From),
                ["do"] = ClosedPeriodAreas.Month(data.To),
                ["okres"] = data.From == data.To ? KpirPrintModel.MonthName(data.From) : $"{KpirPrintModel.MonthName(data.From)} – {KpirPrintModel.MonthName(data.To)}",
                ["wzor"] = layout.Source,
                ["kolumny"] = ColumnList(columns.Where(x => !x.AfterTotal)),
                ["kolumny_po_ogolem"] = ColumnList(columns.Where(x => x.AfterTotal)),
                ["kolumna_ksef"] = layout.KsefNumberColumn,
                ["kolumna_dowodu"] = layout.ProofNumberColumn,
                ["kolumna_nip"] = layout.CounterpartyIdColumn,
                ["kolumna_ogolem"] = layout.TotalColumn,
                ["kolumna_uwag"] = layout.NotesColumn,
                ["liczba_wpisow"] = data.Entries.Length,
                ["uwaga"] = data.Notice,
                ["suma"] = Sums(columns, data.Entries.SelectMany(Amounts)),
                ["od_poczatku_roku"] = Sums(columns, running),
                ["wpisy"] = new JsonArray([.. months.SelectMany(x => x.Entries).Select(x => (JsonNode)Entry(columns, x))]),
                ["miesiace"] = new JsonArray([.. months.Select(x => (JsonNode)Month(columns, x.Period, x.Entries, x.ToDate))])
            },
            ["wydruk"] = KpirPrintModel.Printed(data.PrintedAt)
        };
        return new(model, layout => Pages(columns, months, layout));
    }

    private static JsonArray ColumnList(IEnumerable<Column> columns) => new([.. columns.Select(x => (JsonNode)new JsonObject
    {
        ["klucz"] = x.Key,
        ["stawka"] = RevenueRecordRules.RateText(x.Rate),
        ["numer"] = x.Number
    })]);

    private static IEnumerable<LumpSumAmount> Amounts(RevenueEntryItem item) => item.Entry.Amounts ?? [];

    // Wzór sumuje na stronie przychody „od początku miesiąca”, dlatego każdy miesiąc zaczyna się od nowej strony, a przeniesienie
    // na jego pierwszej stronie jest zerowe. „Ostatnia strona miesiąca” ma dodatkowo sumy od początku roku.
    private static JsonArray Pages(Column[] columns, List<(int Period, RevenueEntryItem[] Entries, LumpSumAmount[] ToDate)> months, PageLayout layout)
    {
        var pages = new JsonArray();
        foreach (var (period, entries, toDate) in months)
        {
            LumpSumAmount[] carry = [];
            var chunks = Split(columns, entries, layout);
            for (var i = 0; i < chunks.Count; i++)
            {
                var sum = LumpSumAmount.Sum(chunks[i].SelectMany(Amounts));
                var total = LumpSumAmount.Sum(carry.Concat(sum));
                pages.Add(new JsonObject
                {
                    ["numer"] = pages.Count + 1,
                    ["miesiac"] = KpirPrintModel.MonthName(period),
                    ["okres"] = ClosedPeriodAreas.Month(period),
                    ["wpisy"] = new JsonArray([.. chunks[i].Select(x => (JsonNode)Entry(columns, x))]),
                    ["liczba_wpisow"] = chunks[i].Length,
                    ["suma_strony"] = Sums(columns, sum),
                    ["przeniesienie"] = Sums(columns, carry),
                    ["od_poczatku_miesiaca"] = Sums(columns, total),
                    ["od_poczatku_roku"] = Sums(columns, toDate),
                    ["koniec_miesiaca"] = i == chunks.Count - 1,
                    ["ostatnia"] = false
                });
                carry = total;
            }
        }
        pages[^1]!["ostatnia"] = true;
        foreach (var page in pages) page!["liczba_stron"] = pages.Count;
        return pages;
    }

    private static List<RevenueEntryItem[]> Split(Column[] columns, RevenueEntryItem[] entries, PageLayout layout)
    {
        var pages = new List<RevenueEntryItem[]>();
        var page = new List<RevenueEntryItem>();
        var space = new PageSpace(layout);
        foreach (var item in entries)
        {
            var entry = Entry(columns, item);
            if (!space.Fits(entry)) { pages.Add([.. page]); page = []; space.NewPage(); }
            page.Add(item);
            space.Add(entry);
        }
        pages.Add([.. page]);
        return pages;
    }

    private static JsonObject Month(Column[] columns, int period, RevenueEntryItem[] entries, LumpSumAmount[] toDate) => new()
    {
        ["okres"] = ClosedPeriodAreas.Month(period),
        ["nazwa"] = KpirPrintModel.MonthName(period),
        ["liczba_wpisow"] = entries.Length,
        ["suma"] = Sums(columns, entries.SelectMany(Amounts)),
        ["od_poczatku_roku"] = Sums(columns, toDate),
        ["wpisy"] = new JsonArray([.. entries.Select(x => (JsonNode)Entry(columns, x))])
    };

    private static JsonObject Entry(Column[] columns, RevenueEntryItem item)
    {
        var amounts = new JsonObject();
        foreach (var x in columns) amounts[x.Key] = item.Entry.Amount(x.Rate);
        return new JsonObject
        {
            ["lp"] = item.Lp == 0 ? null : item.Lp,
            ["miesiac"] = ClosedPeriodAreas.Month(item.Entry.Period),
            ["data_wpisu"] = KpirPrintModel.Date(item.Entry.EntryDate),
            ["data_przychodu"] = KpirPrintModel.Date(item.Entry.RevenueDate),
            ["ksef"] = item.Entry.KsefNumber,
            ["nr_dowodu"] = item.Entry.ProofNumber,
            ["kontrahent_nip"] = item.Entry.CounterpartyTaxId,
            ["kwoty"] = amounts,
            ["ogolem"] = Total(columns, Amounts(item)),
            ["uwagi"] = item.Entry.Notes,
            ["rodzaj"] = item.Entry.EntryKind,
            ["dokument"] = item.DocumentKind
        };
    }

    // „Ogółem” bez stawek, których wzór do niego nie wlicza.
    private static decimal Total(Column[] columns, IEnumerable<LumpSumAmount> amounts) =>
        amounts.Where(x => !columns.Any(c => c.AfterTotal && c.Rate == x.Rate)).Sum(x => x.Amount);

    // Kwoty każdej stawki wzoru (także zerowe) i ogółem.
    private static JsonObject Sums(Column[] columns, IEnumerable<LumpSumAmount> amounts)
    {
        var list = amounts.ToArray();
        var kwoty = new JsonObject();
        foreach (var column in columns) kwoty[column.Key] = list.Where(x => x.Rate == column.Rate).Sum(x => x.Amount);
        return new JsonObject { ["kwoty"] = kwoty, ["ogolem"] = Total(columns, list) };
    }
}

// Miesiące jednego roku — wpisy, Lp. i sumy jak na ekranie (RevenueEntryService); dane firmy na ostatni dzień okresu.
public sealed class RevenuePrintService(CompanyDbContext db, TimeProvider clock, TaxRuleBook rules)
{
    public async Task<PrintModel> Records(int from, int to, CancellationToken ct)
    {
        if (!ClosedPeriodAreas.IsPeriod(from) || !ClosedPeriodAreas.IsPeriod(to) || to < from || from / 100 != to / 100 || from < RevenueRecordRules.FirstPeriod)
            throw new VatEntryException(400, "validation_failed",
                $"Wydruk ewidencji przychodów obejmuje miesiące jednego roku, od {ClosedPeriodAreas.Month(RevenueRecordRules.FirstPeriod)}.",
                new() { ["Period"] = ["Miesiące jednego roku."] });
        var month = await new RevenueEntryService(db, clock, rules).Month(from, to, ct);
        var company = await KpirPrintService.Company(db, new DateOnly(to / 100, to % 100, 1).AddMonths(1).AddDays(-1), ct);
        return RevenuePrintModel.Build(new(company, from, to, month.Entries, LumpSumAmount.Subtract(month.YearToDate, month.Month), month.Notice, clock.GetUtcNow()));
    }
}
