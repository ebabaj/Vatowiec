using System.Globalization;
using Vatowiec.Core.Domain;

namespace Vatowiec.Core.Application;

// ADR-095 §3.6: dane waluty dokumentu dla księgi i ewidencji przychodów. Rate — kurs do podatku dochodowego; VatPln — cały VAT dokumentu
// w złotych według ewidencji VAT zakupu (null — nie ustalono albo dokumentu w niej nie ma).
public sealed record LedgerRate(decimal? Rate, string? Table = null, DateOnly? Date = null, decimal? VatPln = null);

/// <summary>Kwoty dokumentu w walucie przeliczone na złote, zanim policzy je księga albo ewidencja przychodów. Jedyne miejsce tego przeliczenia.</summary>
public static class LedgerCurrency
{
    private static decimal Round(decimal value) => decimal.Round(value, 2, MidpointRounding.AwayFromZero);

    public static KpirSource InZloty(KpirSource source, List<string> blocking, List<string> info)
    {
        if (source.CurrencyCode is not { Length: > 0 } currency || currency == "PLN") return source;
        if (source.Currency?.Rate is not { } rate)
        {
            blocking.Add($"Dokument w walucie {currency} nie ma kursu do podatku dochodowego — wpisz go w kolumnie „Kurs PIT” listy dokumentów albo wybierz tam „Uzupełnij kurs”.");
            return source;
        }
        var deducts = source.DeductedVat is not (null or 0);
        var signedVat = source.Lines.Sum(x => Sign(x) * (x.Vat ?? 0));
        if (deducts && (source.SummaryVat ?? signedVat) != 0 && source.Currency.VatPln is null)
        {
            blocking.Add("Nie ustalono kwoty VAT dokumentu w złotych — uzupełnij „Kurs VAT” dokumentu albo wpisz koszt ręcznie.");
            return source;
        }
        // Netto pozycji „od brutto” liczymy jeszcze w walucie, żeby kurs objął jedną kwotę.
        var raw = source.Lines.Select(x => x.Net is null && x is { Gross: { } gross, Vat: { } vat } ? x with { Net = gross - vat } : x).ToList();
        var net = Share([.. raw.Select(x => x.Net)], raw, sum => Round(sum * rate));
        // VAT nieodliczony jest kosztem w złotych z ewidencji VAT; bez niej (firma zwolniona) — tym samym kursem co netto. VatPln dotyczy stopki
        // (bez VAT w stopce — sumy pozycji), więc przy pozycjach o innej sumie VAT zachowujemy ich proporcję do stopki.
        var vatRate = source.Currency.VatPln is { } pln && (source.SummaryVat ?? signedVat) is var whole && whole != 0 ? pln / whole : rate;
        var tax = signedVat == 0 && raw.All(x => x.Vat is null or 0) ? [.. raw.Select(x => x.Vat)] : Share([.. raw.Select(x => x.Vat)], raw, sum => Round(sum * vatRate));
        info.Add(string.Create(CultureInfo.GetCultureInfo("pl-PL"), $"Kwoty w złotych według kursu {ExchangeRateRules.Text(rate)} {currency}{(source.Currency is { Table: { } table, Date: { } date } ? $" (tabela {table} z {ExchangeRateRules.Text(date)})" : "")}."));
        return source with
        {
            Lines = [.. raw.Select((x, i) => x with
            {
                Net = net[i],
                Vat = tax[i],
                // Równe netto i brutto znaczą „bez VAT” — po przeliczeniu mają to znaczyć nadal.
                Gross = x.Gross is not { } g ? null : x.Gross == x.Net ? net[i] : net[i] is { } n && tax[i] is { } v ? n + v : Round(g * rate)
            })],
            SummaryVat = source.SummaryVat is null ? null : source.Currency.VatPln ?? Round(source.SummaryVat.Value * vatRate)
        };
    }

    private static int Sign(KpirSourceLine line) => line.IsBeforeCorrection ? -1 : 1;

    // Każda kwota osobno, z zaokrągleniem do grosza; różnicę do przeliczonej sumy dostaje największa pozycja.
    private static decimal?[] Share(decimal?[] amounts, List<KpirSourceLine> lines, Func<decimal, decimal> convert)
    {
        decimal?[] result = [.. amounts.Select(x => x is { } value ? convert(value) : (decimal?)null)];
        var largest = -1;
        for (var i = 0; i < amounts.Length; i++)
            if (amounts[i] is { } value && (largest < 0 || Math.Abs(value) > Math.Abs(amounts[largest]!.Value))) largest = i;
        if (largest < 0) return result;
        var difference = convert(amounts.Select((x, i) => Sign(lines[i]) * (x ?? 0)).Sum()) - result.Select((x, i) => Sign(lines[i]) * (x ?? 0)).Sum();
        result[largest] += Sign(lines[largest]) * difference;
        return result;
    }
}
