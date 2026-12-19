using System.Globalization;
using System.Text.Json.Nodes;
using Vatowiec.Core.Infrastructure.Persistence;
using Vatowiec.SharedContracts;

namespace Vatowiec.Core.Infrastructure.Printing;

// Dane wydruku ewidencji przychodów: wpisy miesięcy jednego roku (z Lp.) i sumy od 1 stycznia do miesiąca przed pierwszym drukowanym.
public sealed record RevenuePrintData(PrintCompany Company, int From, int To, RevenueEntryItem[] Entries, LumpSumAmount[] Before, string? Notice, DateTimeOffset PrintedAt);

// ADR-085 §6, ADR-083: model szablonu „Ewidencja przychodów” według wzoru od 2026 r. Zmienne są kontraktem szablonów instalacji.
public static class RevenuePrintModel
{
    // Kolumny stawek wzoru z numerem; klucz kwoty w szablonie, np. stawka_8_5.
    private static readonly (string Key, decimal Rate, int Number)[] Columns = [.. IncomeTaxRules.LumpSumRates.Where(x => x.EvidenceColumn2026 is not null)
        .Select(x => (Key(x.Rate), x.Rate, x.EvidenceColumn2026!.Value))];

    public static string Key(decimal rate) => "stawka_" + rate.ToString("0.##", CultureInfo.InvariantCulture).Replace('.', '_');

    public static PrintModel Build(RevenuePrintData data)
    {
        if (data.From < RevenueRecordRules.FirstPeriod)
            throw new PrintTemplateException($"Program zna wzór ewidencji przychodów od {ClosedPeriodAreas.Month(RevenueRecordRules.FirstPeriod)}.");
        var months = new List<(int Period, RevenueEntryItem[] Entries, LumpSumAmount[] ToDate)>();
        var running = data.Before;
        for (var period = data.From; period <= data.To; period++)
        {
            var entries = data.Entries.Where(x => x.Entry.Period == period).OrderBy(x => x.Lp).ToArray();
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
                ["wzor"] = RevenueRecordRules.Source,
                ["kolumny"] = new JsonArray([.. Columns.Select(x => (JsonNode)new JsonObject
                {
                    ["klucz"] = x.Key,
                    ["stawka"] = RevenueRecordRules.RateText(x.Rate),
                    ["numer"] = x.Number
                })]),
                ["kolumna_ogolem"] = RevenueRecordRules.RevenueTotalColumn,
                ["liczba_wpisow"] = data.Entries.Length,
                ["uwaga"] = data.Notice,
                ["suma"] = Sums(data.Entries.SelectMany(Amounts)),
                ["od_poczatku_roku"] = Sums(running),
                ["wpisy"] = new JsonArray([.. months.SelectMany(x => x.Entries).Select(x => (JsonNode)Entry(x))]),
                ["miesiace"] = new JsonArray([.. months.Select(x => (JsonNode)Month(x.Period, x.Entries, x.ToDate))])
            },
            ["wydruk"] = KpirPrintModel.Printed(data.PrintedAt)
        };
        return new(model, (rows, _) => Pages(months, rows));
    }

    private static IEnumerable<LumpSumAmount> Amounts(RevenueEntryItem item) => item.Entry.Amounts ?? [];

    // Wzór sumuje na stronie przychody „od początku miesiąca”, dlatego każdy miesiąc zaczyna się od nowej strony, a przeniesienie
    // na jego pierwszej stronie jest zerowe. „Ostatnia strona miesiąca” ma dodatkowo sumy od początku roku.
    private static JsonArray Pages(List<(int Period, RevenueEntryItem[] Entries, LumpSumAmount[] ToDate)> months, int rows)
    {
        rows = rows is < 1 or > 100_000 ? 100_000 : rows;
        var pages = new JsonArray();
        foreach (var (period, entries, toDate) in months)
        {
            LumpSumAmount[] carry = [];
            var chunks = entries.Length == 0 ? [[]] : entries.Chunk(rows).ToArray();
            for (var i = 0; i < chunks.Length; i++)
            {
                var sum = LumpSumAmount.Sum(chunks[i].SelectMany(Amounts));
                var total = LumpSumAmount.Sum(carry.Concat(sum));
                pages.Add(new JsonObject
                {
                    ["numer"] = pages.Count + 1,
                    ["miesiac"] = KpirPrintModel.MonthName(period),
                    ["okres"] = ClosedPeriodAreas.Month(period),
                    ["wpisy"] = new JsonArray([.. chunks[i].Select(x => (JsonNode)Entry(x))]),
                    ["liczba_wpisow"] = chunks[i].Length,
                    ["suma_strony"] = Sums(sum),
                    ["przeniesienie"] = Sums(carry),
                    ["od_poczatku_miesiaca"] = Sums(total),
                    ["od_poczatku_roku"] = Sums(toDate),
                    ["koniec_miesiaca"] = i == chunks.Length - 1,
                    ["ostatnia"] = false
                });
                carry = total;
            }
        }
        pages[^1]!["ostatnia"] = true;
        foreach (var page in pages) page!["liczba_stron"] = pages.Count;
        return pages;
    }

    private static JsonObject Month(int period, RevenueEntryItem[] entries, LumpSumAmount[] toDate) => new()
    {
        ["okres"] = ClosedPeriodAreas.Month(period),
        ["nazwa"] = KpirPrintModel.MonthName(period),
        ["liczba_wpisow"] = entries.Length,
        ["suma"] = Sums(entries.SelectMany(Amounts)),
        ["od_poczatku_roku"] = Sums(toDate),
        ["wpisy"] = new JsonArray([.. entries.Select(x => (JsonNode)Entry(x))])
    };

    private static JsonObject Entry(RevenueEntryItem item)
    {
        var amounts = new JsonObject();
        foreach (var (key, rate, _) in Columns) amounts[key] = item.Entry.Amount(rate);
        return new JsonObject
        {
            ["lp"] = item.Lp,
            ["miesiac"] = ClosedPeriodAreas.Month(item.Entry.Period),
            ["data_wpisu"] = KpirPrintModel.Date(item.Entry.EntryDate),
            ["data_przychodu"] = KpirPrintModel.Date(item.Entry.RevenueDate),
            ["ksef"] = item.Entry.KsefNumber,
            ["nr_dowodu"] = item.Entry.ProofNumber,
            ["kontrahent_nip"] = item.Entry.CounterpartyTaxId,
            ["kwoty"] = amounts,
            ["ogolem"] = item.Entry.Total,
            ["uwagi"] = item.Entry.Notes,
            ["rodzaj"] = item.Entry.EntryKind,
            ["dokument"] = item.DocumentKind
        };
    }

    // Kwoty każdej stawki wzoru (także zerowe) i ogółem.
    private static JsonObject Sums(IEnumerable<LumpSumAmount> amounts)
    {
        var list = amounts.ToArray();
        var kwoty = new JsonObject();
        foreach (var (key, rate, _) in Columns) kwoty[key] = list.Where(x => x.Rate == rate).Sum(x => x.Amount);
        return new JsonObject { ["kwoty"] = kwoty, ["ogolem"] = list.Sum(x => x.Amount) };
    }
}

// Miesiące jednego roku — wpisy, Lp. i sumy jak na ekranie (RevenueEntryService); dane firmy na ostatni dzień okresu.
public sealed class RevenuePrintService(CompanyDbContext db, TimeProvider clock)
{
    public async Task<PrintModel> Records(int from, int to, CancellationToken ct)
    {
        if (!ClosedPeriodAreas.IsPeriod(from) || !ClosedPeriodAreas.IsPeriod(to) || to < from || from / 100 != to / 100 || from < RevenueRecordRules.FirstPeriod)
            throw new VatEntryException(400, "validation_failed",
                $"Wydruk ewidencji przychodów obejmuje miesiące jednego roku, od {ClosedPeriodAreas.Month(RevenueRecordRules.FirstPeriod)} (wzór {RevenueRecordRules.Source}).",
                new() { ["Period"] = ["Miesiące jednego roku."] });
        var month = await new RevenueEntryService(db, clock).Month(from, to, ct);
        var company = await KpirPrintService.Company(db, new DateOnly(to / 100, to % 100, 1).AddMonths(1).AddDays(-1), ct);
        return RevenuePrintModel.Build(new(company, from, to, month.Entries, LumpSumAmount.Subtract(month.YearToDate, month.Month), month.Notice, clock.GetUtcNow()));
    }
}
