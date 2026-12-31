using System.Text.Json.Nodes;
using Vatowiec.Core.Application;
using Vatowiec.SharedContracts;

namespace Vatowiec.Core.Infrastructure.Printing;

// Dane wydruku całej ewidencji VAT za miesiące: wiersze sprzedaży i zakupu wszystkich rejestrów w kolejności pliku JPK.
public sealed record VatRecordsPrintData(PrintCompany Company, int From, int To, VatEntryTableItem[] Sales, VatEntryTableItem[] Purchases,
    DateTimeOffset PrintedAt);

// ADR-083 §3.4: model szablonu „Ewidencja VAT” — obie strony ewidencji (części jak w wydruku „Rejestr VAT”) i podsumowanie
// pól części deklaracyjnej JPK_V7 liczone kalkulatorem generatora JPK (JpkV7DeclarationCalculator: sumy pól K bez FP,
// każde zaokrąglone do pełnych złotych) z wierszy do JPK. Pól wpisywanych w oknie „Plik JPK_VAT” (P_39 — nadwyżka
// z poprzedniej deklaracji, ulga na kasy, zwrot) wydruk nie zna, więc nie podaje kwoty do wpłaty ani do przeniesienia.
public static class VatRecordsPrintModel
{
    // Pola podsumowania: P_10–P_48 bez P_39 oraz P_68/P_69 (korekta art. 89a ust. 1).
    public static readonly IReadOnlyList<string> SummaryFields =
        [.. JpkV7DeclarationCalculator.Order.TakeWhile(x => x != "P_49").Where(x => x != "P_39"), "P_68", "P_69"];

    public static PrintModel Build(VatRecordsPrintData data)
    {
        var (sales, salePages) = VatRegisterPrintModel.Part(new(data.Company, VatRegisterSides.Sale, null, data.From, data.To, false, false, data.Sales, data.PrintedAt));
        var (purchases, purchasePages) = VatRegisterPrintModel.Part(new(data.Company, VatRegisterSides.Purchase, null, data.From, data.To, false, false, data.Purchases, data.PrintedAt));
        var declaration = Declaration(data.Sales, data.Purchases);
        long Field(string field) => declaration.TryGetValue(field, out var value) ? value : 0;
        var summary = new JsonObject
        {
            ["pola"] = new JsonArray([.. SummaryFields.Where(declaration.ContainsKey).Select(f => (JsonNode)new JsonObject
            {
                ["pole"] = f,
                ["nazwa"] = JpkVatDeclarationFields.Label(f).Trim(),
                ["kwota"] = declaration[f]
            })]),
            ["kwoty"] = new JsonObject([.. SummaryFields.Where(declaration.ContainsKey).Select(f => KeyValuePair.Create(f, (JsonNode?)declaration[f]))]),
            ["podstawa"] = declaration.TryGetValue("P_37", out var basis) ? basis : null,
            ["nalezny"] = Field("P_38"),
            ["naliczony"] = Field("P_48"),
            ["roznica"] = Field("P_38") - Field("P_48"),
            ["wiersze_sprzedazy"] = data.Sales.Count(x => x.ExportToJpk),
            ["wiersze_zakupu"] = data.Purchases.Count(x => x.ExportToJpk),
            ["wiersze_poza_jpk"] = data.Sales.Concat(data.Purchases).Count(x => !x.ExportToJpk)
        };
        var model = new JsonObject
        {
            ["firma"] = KpirPrintModel.Company(data.Company),
            ["od"] = ClosedPeriodAreas.Month(data.From),
            ["do"] = ClosedPeriodAreas.Month(data.To),
            ["okres"] = data.From == data.To ? KpirPrintModel.MonthName(data.From) : $"{KpirPrintModel.MonthName(data.From)} – {KpirPrintModel.MonthName(data.To)}",
            ["sprzedaz"] = sales,
            ["zakup"] = purchases,
            ["ewidencje"] = new JsonArray(sales.DeepClone(), purchases.DeepClone()),
            ["deklaracja"] = summary,
            ["wydruk"] = KpirPrintModel.Printed(data.PrintedAt)
        };
        return new(model, NamedPages: new Dictionary<string, Func<PageLayout, JsonArray>>
        {
            ["sprzedaz"] = salePages,
            ["zakup"] = purchasePages
        });
    }

    // Pola deklaracji z wierszy do JPK (bez danych z okna generatora — P_39, ulga na kasy, zwrot).
    public static IReadOnlyDictionary<string, long> Declaration(IEnumerable<VatEntryTableItem> sales, IEnumerable<VatEntryTableItem> purchases)
    {
        static JpkV7Row Row(VatEntryTableItem x) => new(x.Register, 0, null, "", "", "", x.IssueDate ?? default, null, "",
            x.Markers.ToHashSet(StringComparer.Ordinal), x.Amounts.GroupBy(a => a.Field).ToDictionary(g => g.Key, g => g.Sum(a => a.Amount), StringComparer.Ordinal),
            x.PaymentDueDate, x.PaidDate, [x.Id]);
        var result = JpkV7DeclarationCalculator.Calculate(sales.Where(x => x.ExportToJpk).Select(Row), purchases.Where(x => x.ExportToJpk).Select(Row),
            new JpkV7DeclarationInput());
        return result.Declaration.Amounts;
    }
}
