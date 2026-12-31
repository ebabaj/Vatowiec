using System.Text.Json.Nodes;
using Vatowiec.Core.Infrastructure.Persistence;
using Vatowiec.SharedContracts;

namespace Vatowiec.Core.Infrastructure.Printing;

// Dane wydruku ewidencji VAT: wiersze jednej strony ewidencji (sprzedaż albo zakup) w kolejności i z filtrami ekranu
// „Rejestry VAT”. RegisterName — wybrany rejestr (null — wszystkie rejestry strony).
public sealed record VatRegisterPrintData(PrintCompany Company, string Side, string? RegisterName, int From, int To, bool OnlyJpk, bool Filtered,
    VatEntryTableItem[] Entries, DateTimeOffset PrintedAt);

// ADR-083 §3.3: model szablonu „Rejestr VAT”. Kwoty wiersza to pola K ewidencji (ADR-069) — w szablonie pod kodem pola
// (w.kwoty.K_19) i w liście kolumn (ewidencja.kolumny: tylko pola użyte w drukowanych wierszach). Sumy liczy program,
// bez wierszy FP (ADR-069 §7.10: FP w liczbie wierszy, poza sumami) — tak jak sumy na ekranie. Zmienne są kontraktem
// szablonów instalacji — nowe dopisujemy, istniejących nie zmieniamy (docs/wydruki.md).
public static class VatRegisterPrintModel
{
    // Netto wiersza: pola podstawy bez pól „w tym” (K_12, K_14) i bez brutto marży; po stronie sprzedaży także
    // podstawa nabyć z VAT należnym (WNT, import usług, nabywca podatnikiem).
    public static readonly IReadOnlyList<string> SaleNet = ["K_10", "K_11", "K_13", "K_15", "K_17", "K_19", "K_21", "K_22", "K_23", "K_25", "K_27", "K_29", "K_31"];
    public static readonly IReadOnlyList<string> PurchaseNet = ["K_40", "K_42"];

    private sealed record Row(VatEntryTableItem Item, bool Counted);

    public static PrintModel Build(VatRegisterPrintData data)
    {
        var (register, pages) = Part(data);
        var model = new JsonObject
        {
            ["firma"] = KpirPrintModel.Company(data.Company),
            ["ewidencja"] = register,
            ["wydruk"] = KpirPrintModel.Printed(data.PrintedAt)
        };
        return new(model, pages);
    }

    // Jedna strona ewidencji (obiekt „ewidencja” szablonu) i jej podział na strony — także jako część wydruku całej
    // ewidencji VAT (VatRecordsPrintModel).
    public static (JsonObject Register, Func<PageLayout, JsonArray> Pages) Part(VatRegisterPrintData data)
    {
        var sale = data.Side != VatRegisterSides.Purchase;
        var fields = VatEntryTable.Fields(sale);
        var rows = data.Entries.Select(x => new Row(x, !x.Markers.Contains(JpkV7Fields.InvoiceToReceipt))).ToArray();
        var used = fields.Where(f => data.Entries.Any(x => x.Amounts.Any(a => a.Field == f))).ToArray();
        // Miesiące w kolejności wydruku są ciągłe (każdy miesiąc jednym blokiem) — wtedy po miesiącu wiersz podsumowania.
        var periods = rows.Select(x => x.Item.Period).ToArray();
        var grouped = periods.Distinct().Count() == periods.Select((p, i) => i == 0 || p != periods[i - 1]).Count(x => x);
        var months = rows.GroupBy(x => x.Item.Period).OrderBy(g => g.Key).Select(g => Month(g.Key, [.. g], sale, withEntries: true)).ToArray();
        var register = new JsonObject
        {
            ["strona"] = sale ? "sprzedaz" : "zakup",
            ["sprzedaz"] = sale,
            ["nazwa"] = sale ? "Ewidencja sprzedaży VAT" : "Ewidencja zakupu VAT",
            ["rejestr"] = data.RegisterName,
            ["wszystkie_rejestry"] = data.RegisterName is null,
            ["od"] = ClosedPeriodAreas.Month(data.From),
            ["do"] = ClosedPeriodAreas.Month(data.To),
            ["okres"] = data.From == data.To ? KpirPrintModel.MonthName(data.From) : $"{KpirPrintModel.MonthName(data.From)} – {KpirPrintModel.MonthName(data.To)}",
            ["tylko_jpk"] = data.OnlyJpk,
            ["filtry"] = data.Filtered,
            ["miesiace_w_blokach"] = grouped,
            ["kolumny"] = new JsonArray([.. used.Select(Column)]),
            ["wszystkie_kolumny"] = new JsonArray([.. fields.Select(Column)]),
            // Wiersze bez pól JPK (miesiące sprzed października 2020 r.) mają tylko kwoty według stawek.
            ["wedlug_stawek"] = data.Entries.Any(x => x.Amounts.Length == 0 && x.RateNet is not null),
            ["liczba_wierszy"] = rows.Length,
            ["liczba_wierszy_jpk"] = rows.Where(x => x.Item.JpkLp is not null).Select(x => (x.Item.Period, x.Item.JpkLp)).Distinct().Count(),
            ["suma"] = Sums(rows, sale),
            ["wpisy"] = new JsonArray([.. rows.Select((x, i) => (JsonNode)Entry(x, i + 1, sale))]),
            ["miesiace"] = new JsonArray([.. months])
        };
        return (register, layout => Pages(rows, sale, grouped, layout));
    }

    // Strony: wiersze po kolei (najwyżej „Rows” na stronie i tyle, ile mieści kartka — PageSpace); gdy miesiące idą blokami i jest ich kilka — po ostatnim
    // wierszu miesiąca wiersz podsumowania miesiąca (nie liczy się do „Rows”). Na każdej stronie: suma strony,
    // przeniesienie z poprzedniej strony i razem (od początku wydruku).
    private static JsonArray Pages(Row[] rows, bool sale, bool grouped, PageLayout layout)
    {
        var space = new PageSpace(layout);
        var summaries = grouped && rows.Select(x => x.Item.Period).Distinct().Count() > 1;
        var pages = new JsonArray();
        var carried = new List<Row>();
        var current = new List<JsonNode>();
        var onPage = new List<Row>();
        void Close()
        {
            var total = carried.Concat(onPage).ToArray();
            pages.Add(new JsonObject
            {
                ["numer"] = pages.Count + 1,
                ["wiersze"] = new JsonArray([.. current]),
                ["liczba_wierszy"] = onPage.Count,
                ["suma_strony"] = Sums(onPage, sale),
                ["przeniesienie"] = Sums(carried, sale),
                ["razem"] = Sums(total, sale),
                ["wolne_miejsce"] = space.Left,
                ["ostatnia"] = false
            });
            carried = [.. total]; current = []; onPage = []; space.NewPage();
        }
        for (var i = 0; i < rows.Length; i++)
        {
            var entry = Entry(rows[i], i + 1, sale);
            entry["rodzaj_wiersza"] = "wpis";
            var lastOfMonth = i == rows.Length - 1 || rows[i + 1].Item.Period != rows[i].Item.Period;
            if (!space.Fits(entry, summaries && lastOfMonth ? 1 : 0)) Close();
            current.Add(entry);
            onPage.Add(rows[i]);
            space.Add(entry);
            if (summaries && lastOfMonth)
            {
                var period = rows[i].Item.Period;
                var summary = Month(period, [.. rows.Where(x => x.Item.Period == period)], sale, withEntries: false);
                summary["rodzaj_wiersza"] = "miesiac";
                current.Add(summary);
                space.AddSummary(1);
                if (layout.Monthly && i < rows.Length - 1) Close();
            }
        }
        Close();
        pages[^1]!["ostatnia"] = true;
        foreach (var page in pages) page!["liczba_stron"] = pages.Count;
        return pages;
    }

    private static JsonObject Month(int period, Row[] rows, bool sale, bool withEntries)
    {
        var month = new JsonObject
        {
            ["okres"] = ClosedPeriodAreas.Month(period),
            ["nazwa"] = KpirPrintModel.MonthName(period),
            ["liczba_wierszy"] = rows.Length,
            ["suma"] = Sums(rows, sale)
        };
        if (withEntries) month["wpisy"] = new JsonArray([.. rows.Select((x, i) => (JsonNode)Entry(x, i + 1, sale))]);
        return month;
    }

    private static JsonObject Column(string field) => new()
    {
        ["pole"] = field,
        ["nazwa"] = VatEntryTable.Label(field),
        ["opis"] = VatEntryTable.Hint(field),
        ["podatek"] = JpkV7Fields.SaleTaxPlus.Contains(field) || JpkV7Fields.SaleTaxMinus.Contains(field) || JpkV7Fields.PurchaseTax.Contains(field)
    };

    // Sumy: kwota każdego pola (null — pole nieużyte w wierszach), netto i podatek (należny albo naliczony) bez wierszy FP.
    private static JsonObject Sums(IEnumerable<Row> rows, bool sale)
    {
        var own = rows.Where(x => x.Counted).Select(x => x.Item).ToArray();
        var counted = own.SelectMany(x => x.Amounts).ToArray();
        var amounts = new JsonObject();
        foreach (var field in VatEntryTable.Fields(sale))
        {
            var used = counted.Where(a => a.Field == field).ToArray();
            amounts[field] = used.Length == 0 ? null : used.Sum(a => a.Amount);
        }
        return new JsonObject
        {
            ["kwoty"] = amounts,
            ["netto"] = Net(counted, sale),
            ["podatek"] = VatEntryTableQuery.TaxOf(sale ? VatRegisterSides.Sale : VatRegisterSides.Purchase, counted),
            ["netto_wedlug_stawek"] = own.Sum(x => x.RateNet ?? 0),
            ["vat_wedlug_stawek"] = own.Sum(x => x.RateVat ?? 0)
        };
    }

    private static decimal Net(IEnumerable<VatRegisterAmountItem> amounts, bool sale)
    {
        var net = sale ? SaleNet : PurchaseNet;
        return amounts.Where(a => net.Contains(a.Field)).Sum(a => a.Amount);
    }

    private static string? Reservations(Row row)
    {
        var text = (row.Counted ? "" : "(poza sumami) ") + (row.Item.ExportToJpk ? "" : $"(poza JPK — rejestr {row.Item.VatRegisterName})");
        return text.Length == 0 ? null : text.TrimEnd();
    }

    private static JsonObject Entry(Row row, int number, bool sale)
    {
        var x = row.Item;
        var amounts = new JsonObject();
        foreach (var a in x.Amounts) amounts[a.Field] = a.Amount;
        return new JsonObject
        {
            ["nr"] = number,
            ["lp"] = x.JpkLp,
            ["miesiac"] = ClosedPeriodAreas.Month(x.Period),
            ["okres"] = x.Period,
            ["rejestr"] = x.VatRegisterName,
            ["dokument"] = x.KindSymbol,
            ["nr_dowodu"] = x.DocumentNumber,
            ["nr_ksef"] = x.KsefNumber,
            ["oznaczenie_ksef"] = x.KsefMarker,
            ["data_wystawienia"] = KpirPrintModel.Date(x.IssueDate),
            ["data_sprzedazy"] = KpirPrintModel.Date(x.SaleDate),
            ["data_wplywu"] = KpirPrintModel.Date(x.ReceivedDate),
            // Data wiersza w JPK: sprzedaż — data sprzedaży, zakup — data wpływu (bez nich — data wystawienia).
            ["data"] = KpirPrintModel.Date(sale ? x.SaleDate ?? x.IssueDate : x.ReceivedDate ?? x.IssueDate),
            ["kontrahent_nazwa"] = x.CounterpartyName,
            ["kontrahent_nip"] = x.CounterpartyTaxId,
            ["kontrahent_kraj"] = x.CounterpartyCountry,
            ["kontrahent_kod"] = x.CounterpartyCode,
            ["rodzaj"] = VatEntryEventKinds.Label(x.EventKind),
            ["rodzaj_szczegolny"] = x.EventKind == VatEntryEventKinds.Regular ? null : VatEntryEventKinds.Label(x.EventKind),
            ["do_jpk"] = x.ExportToJpk,
            ["w_sumach"] = row.Counted,
            ["oznaczenia"] = string.Join(" ", x.Markers),
            ["zastrzezenia"] = Reservations(row),
            ["kwoty"] = amounts,
            ["netto"] = Net(x.Amounts, sale),
            ["podatek"] = x.TaxTotal,
            ["netto_wedlug_stawek"] = x.RateNet,
            ["vat_wedlug_stawek"] = x.RateVat,
            ["waluta"] = x.CurrencyCode,
            ["kurs"] = x.ExchangeRate,
            ["odliczenie_procent"] = x.DeductionPercent,
            ["opis"] = x.DocumentDescription,
            ["uwagi"] = x.Notes
        };
    }
}
