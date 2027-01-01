using System.Globalization;
using System.Text.Json.Nodes;
using Vatowiec.SharedContracts;

namespace Vatowiec.Core.Infrastructure.Printing;

// Dane firmy na wydrukach (kontrahent 0 na dzień wydruku).
public sealed record PrintCompany(string? Name, string? Address, string? TaxId);

// Dane wydruku księgi: wpisy miesięcy jednego roku (z Lp.), sumy od 1 stycznia do miesiąca przed pierwszym drukowanym.
public sealed record KpirPrintData(PrintCompany Company, int From, int To, KpirEntryItem[] Entries, KpirTotals Before, string? Notice, DateTimeOffset PrintedAt);

// ADR-083 §3.1: model szablonu „Księga przychodów i rozchodów” (wzór roku z IncomeTaxRules.KpirLayoutFor). Zmienne są
// kontraktem szablonów instalacji — nowe dopisujemy, istniejących nie zmieniamy (docs/wydruki.md).
public static class KpirPrintModel
{
    private static readonly CultureInfo Polish = CultureInfo.GetCultureInfo("pl-PL");

    public static PrintModel Build(KpirPrintData data)
    {
        var year = data.From / 100;
        var layout = IncomeTaxRules.KpirLayoutFor(year)
            ?? throw new PrintTemplateException($"Program nie zna wzoru księgi na rok {year}.");
        var months = Enumerable.Range(data.From % 100, data.To % 100 - data.From % 100 + 1).Select(m => year * 100 + m).ToArray();
        var byMonth = months.ToDictionary(m => m, m => data.Entries.Where(x => x.Entry.Period == m).ToArray());
        var running = data.Before;
        var monthRows = new List<(int Period, KpirEntryItem[] Entries, KpirTotals Sum, KpirTotals PreviousToDate, KpirTotals ToDate)>();
        foreach (var month in months)
        {
            var sum = KpirTotals.Of(byMonth[month].Select(x => x.Entry));
            var previous = running;
            running = Add(running, sum);
            monthRows.Add((month, byMonth[month], sum, previous, running));
        }
        var all = monthRows.SelectMany(x => x.Entries).ToArray();

        var columns = new JsonObject
        {
            ["lp"] = 1,
            ["data"] = 2,
            ["ksef"] = layout.KsefNumberColumn,
            ["nr_dowodu"] = layout.ProofNumberColumn,
            ["kontrahent_nip"] = layout.CounterpartyIdColumn,
            ["kontrahent_nazwa"] = layout.CounterpartyNameColumn,
            ["kontrahent_adres"] = layout.CounterpartyAddressColumn,
            ["opis"] = layout.DescriptionColumn,
            ["sprzedaz"] = layout.Columns[IncomeTaxRules.SalesRevenue],
            ["pozostale_przychody"] = layout.Columns[IncomeTaxRules.OtherRevenue],
            ["razem_przychod"] = layout.TotalRevenueColumn,
            ["zakup_towarow"] = layout.Columns[IncomeTaxRules.PurchaseGoods],
            ["koszty_uboczne"] = layout.Columns[IncomeTaxRules.IncidentalCosts],
            ["wynagrodzenia"] = layout.Columns[IncomeTaxRules.Salaries],
            ["pozostale_wydatki"] = layout.Columns[IncomeTaxRules.OtherExpenses],
            ["razem_wydatki"] = layout.TotalExpensesColumn,
            ["kolumna_wolna"] = layout.Columns[IncomeTaxRules.FreeColumn],
            ["br"] = layout.Columns[IncomeTaxRules.Research],
            ["uwagi"] = layout.NotesColumn
        };
        var book = new JsonObject
        {
            ["rok"] = year,
            ["od"] = ClosedPeriodAreas.Month(data.From),
            ["do"] = ClosedPeriodAreas.Month(data.To),
            ["okres"] = data.From == data.To ? MonthName(data.From) : $"{MonthName(data.From)} – {MonthName(data.To)}",
            ["wzor"] = new JsonObject
            {
                ["zrodlo"] = layout.Source,
                ["od_roku"] = layout.ValidFrom.Year,
                ["liczba_kolumn"] = layout.ColumnCount,
                ["ksef"] = layout.KsefNumberColumn is not null
            },
            ["kolumny"] = columns,
            ["przeniesienie"] = Sums(data.Before),
            ["razem"] = Sums(KpirTotals.Of(all.Select(x => x.Entry))),
            ["od_poczatku_roku"] = Sums(running),
            ["liczba_wpisow"] = all.Length,
            ["uwaga"] = data.Notice,
            ["wpisy"] = new JsonArray([.. all.Select(Entry)]),
            ["miesiace"] = new JsonArray([.. monthRows.Select(x => (JsonNode)Month(x.Period, x.Entries, x.Sum, x.PreviousToDate, x.ToDate, withEntries: true))])
        };
        var model = new JsonObject
        {
            ["firma"] = Company(data.Company),
            ["ksiega"] = book,
            ["wydruk"] = Printed(data.PrintedAt)
        };
        return new(model, layout => Pages(monthRows, data.Before, layout));
    }

    // Strony: wpisy po kolei (najwyżej „Rows” na stronie i tyle, ile mieści kartka — PageSpace), po ostatnim wpisie miesiąca — wiersz podsumowania miesiąca
    // (nie liczy się do „Rows”). Na każdej stronie: suma strony, przeniesienie z poprzedniej strony (pierwsza — sumy od
    // początku roku do miesiąca przed pierwszym drukowanym) i razem od początku roku (wzór księgi).
    private static JsonArray Pages(List<(int Period, KpirEntryItem[] Entries, KpirTotals Sum, KpirTotals PreviousToDate, KpirTotals ToDate)> months,
        KpirTotals before, PageLayout layout)
    {
        var space = new PageSpace(layout);
        var pages = new JsonArray();
        var carry = before;
        var current = new List<JsonNode>();
        var pageEntries = new List<KpirEntryDraft>();
        void Close(bool last)
        {
            var sum = KpirTotals.Of(pageEntries);
            var total = Add(carry, sum);
            pages.Add(new JsonObject
            {
                ["numer"] = pages.Count + 1,
                ["wiersze"] = new JsonArray([.. current]),
                ["liczba_wpisow"] = pageEntries.Count,
                ["suma_strony"] = Sums(sum),
                ["przeniesienie"] = Sums(carry),
                ["razem_od_poczatku_roku"] = Sums(total),
                ["wolne_miejsce"] = space.Left,
                ["ostatnia"] = last
            });
            carry = total; current = []; pageEntries = []; space.NewPage();
        }
        for (var m = 0; m < months.Count; m++)
        {
            var month = months[m];
            for (var i = 0; i < month.Entries.Length; i++)
            {
                var entry = Entry(month.Entries[i]);
                entry["rodzaj_wiersza"] = "wpis";
                if (!space.Fits(entry, i == month.Entries.Length - 1 ? 2 : 0)) Close(false);
                current.Add(entry);
                space.Add(entry);
                pageEntries.Add(month.Entries[i].Entry);
            }
            var summary = Month(month.Period, month.Entries, month.Sum, month.PreviousToDate, month.ToDate, withEntries: false);
            summary["rodzaj_wiersza"] = "miesiac";
            if (!space.FitsSummary(2)) Close(false); // tylko miesiąc bez wpisów
            current.Add(summary);
            space.AddSummary(2);
            if (layout.Monthly && m < months.Count - 1) Close(false);
        }
        Close(true);
        pages[^1]!["ostatnia"] = true;
        foreach (var page in pages) page!["liczba_stron"] = pages.Count;
        return pages;
    }

    private static JsonObject Month(int period, KpirEntryItem[] entries, KpirTotals sum, KpirTotals previousToDate, KpirTotals toDate, bool withEntries)
    {
        var month = new JsonObject
        {
            ["okres"] = ClosedPeriodAreas.Month(period),
            ["nazwa"] = MonthName(period),
            ["liczba_wpisow"] = entries.Length,
            ["suma"] = Sums(sum),
            ["od_poczatku_roku_poprzednio"] = Sums(previousToDate),
            ["od_poczatku_roku"] = Sums(toDate)
        };
        if (withEntries) month["wpisy"] = new JsonArray([.. entries.Select(Entry)]);
        return month;
    }

    private static JsonObject Entry(KpirEntryItem item)
    {
        var e = item.Entry;
        return new JsonObject
        {
            ["lp"] = item.Lp == 0 ? null : item.Lp,
            ["miesiac"] = ClosedPeriodAreas.Month(e.Period),
            ["data"] = Date(e.EventDate),
            ["ksef"] = e.KsefNumber,
            ["nr_dowodu"] = e.ProofNumber,
            ["kontrahent_nip"] = e.CounterpartyTaxId,
            ["kontrahent_nazwa"] = e.CounterpartyName,
            ["kontrahent_adres"] = e.CounterpartyAddress,
            ["opis"] = e.Description,
            ["sprzedaz"] = e.SalesRevenue,
            ["pozostale_przychody"] = e.OtherRevenue,
            ["razem_przychod"] = e.SalesRevenue is null && e.OtherRevenue is null ? null : e.TotalRevenue,
            ["zakup_towarow"] = e.PurchaseGoods,
            ["koszty_uboczne"] = e.IncidentalCosts,
            ["wynagrodzenia"] = e.Salaries,
            ["pozostale_wydatki"] = e.OtherExpenses,
            ["razem_wydatki"] = e.Salaries is null && e.OtherExpenses is null ? null : e.TotalExpenses,
            ["kolumna_wolna"] = e.FreeAmount,
            ["opis_kolumny_wolnej"] = e.FreeText,
            ["br"] = e.ResearchAmount,
            ["opis_br"] = e.ResearchDescription,
            ["uwagi"] = e.Notes,
            ["rodzaj"] = e.EntryKind,
            ["dokument"] = item.DocumentKind
        };
    }

    public static JsonObject Sums(KpirTotals t) => new()
    {
        ["sprzedaz"] = t.SalesRevenue,
        ["pozostale_przychody"] = t.OtherRevenue,
        ["razem_przychod"] = t.TotalRevenue,
        ["zakup_towarow"] = t.PurchaseGoods,
        ["koszty_uboczne"] = t.IncidentalCosts,
        ["wynagrodzenia"] = t.Salaries,
        ["pozostale_wydatki"] = t.OtherExpenses,
        ["razem_wydatki"] = t.TotalExpenses,
        ["kolumna_wolna"] = t.FreeAmount,
        ["br"] = t.ResearchAmount
    };

    public static KpirTotals Add(KpirTotals a, KpirTotals b) => new(a.SalesRevenue + b.SalesRevenue, a.OtherRevenue + b.OtherRevenue,
        a.TotalRevenue + b.TotalRevenue, a.PurchaseGoods + b.PurchaseGoods, a.IncidentalCosts + b.IncidentalCosts, a.Salaries + b.Salaries,
        a.OtherExpenses + b.OtherExpenses, a.TotalExpenses + b.TotalExpenses, a.FreeAmount + b.FreeAmount, a.ResearchAmount + b.ResearchAmount);

    public static KpirTotals Subtract(KpirTotals a, KpirTotals b) => new(a.SalesRevenue - b.SalesRevenue, a.OtherRevenue - b.OtherRevenue,
        a.TotalRevenue - b.TotalRevenue, a.PurchaseGoods - b.PurchaseGoods, a.IncidentalCosts - b.IncidentalCosts, a.Salaries - b.Salaries,
        a.OtherExpenses - b.OtherExpenses, a.TotalExpenses - b.TotalExpenses, a.FreeAmount - b.FreeAmount, a.ResearchAmount - b.ResearchAmount);

    public static JsonObject Company(PrintCompany company) => new()
    {
        ["nazwa"] = company.Name,
        ["adres"] = company.Address,
        ["nip"] = company.TaxId
    };

    public static JsonObject Printed(DateTimeOffset at)
    {
        var local = PolishTime.Local(at);
        var print = new JsonObject
        {
            ["data"] = local.ToString("dd.MM.yyyy", Polish),
            ["godzina"] = local.ToString("HH:mm", Polish),
            ["program"] = "VATowiec"
        };
        PrintFooter.Set(print, PrintFooterParts.All); // zmienia ją administrator instalacji (PrintFooter.Apply)
        return print;
    }

    public static string? Date(DateOnly? date) => date?.ToString("dd.MM.yyyy", Polish);

    public static string MonthName(int period) => Polish.DateTimeFormat.MonthNames[period % 100 - 1] + " " + period / 100;
}
