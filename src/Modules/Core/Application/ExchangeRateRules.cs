using System.Globalization;
using Vatowiec.Core.Domain;

namespace Vatowiec.Core.Application;

// ADR-095: rodzaje kursu dokumentu. Document — kurs do VAT, Income — do podatku dochodowego (oba dla całego dokumentu).
public static class DocumentRateKinds
{
    public const string Document = "DOCUMENT", Income = "INCOME", Line = "LINE", Advance = "ADVANCE";
}

// Dane dokumentu, od których zależą kursy. HasOwnRate — pozycja ma kurs podany w fakturze.
public sealed record RateLine(string? Category, DateOnly? SaleDate, bool HasOwnRate);
public sealed record RateTax(string? Category, bool HasVat, bool HasVatPln);
public sealed record RateSource(string Direction, string? InvoiceKind, string Currency, DateOnly? IssueDate, DateOnly? SaleDate, DateOnly? PaidDate,
    bool CashMethod, bool HasAdvanceRate, RateLine[] Lines, RateTax[] Summaries, int[] Originals)
{
    public bool IsCorrection => InvoiceKind?.StartsWith("KOR", StringComparison.Ordinal) == true;
}

// Dni, sprzed których bierze się kurs. Problem — program kursu nie wpisuje i mówi dlaczego; FromOriginal — kurs faktury pierwotnej;
// Skipped — kursu nie potrzeba (podają go pozycje albo dokument nie jest przychodem).
public sealed record RateDays(DateOnly[] Days, string? Problem = null, bool FromOriginal = false, bool Skipped = false);

/// <summary>ADR-095 §2–§3: jedyne miejsce reguł kursu waluty dokumentu — bez bazy i bez zgadywania brakujących dat.</summary>
public static class ExchangeRateRules
{
    // Najdłuższa przerwa między tabelami A to święta (6 dni); tabela B wychodzi w środy. Starszy kurs oznacza walutę, której NBP już nie ogłasza.
    private const int MaxAgeA = 10, MaxAgeB = 14;
    private static readonly CultureInfo Polish = CultureInfo.GetCultureInfo("pl-PL");

    public static string Text(DateOnly date) => date.ToString("dd.MM.yyyy", CultureInfo.InvariantCulture);
    public static string Text(decimal rate) => rate.ToString("0.0000####", Polish);

    private static RateDays No(string problem) => new([], problem);
    private static DateOnly? Earlier(DateOnly? a, DateOnly? b) => a is { } x && b is { } y ? (x < y ? x : y) : a ?? b;

    // Art. 20 ust. 1 i 5 ustawy o VAT: wystawienie faktury, nie później niż 15. dzień miesiąca po dostawie.
    private static DateOnly IntraCommunity(DateOnly issued, DateOnly delivered)
    {
        var limit = new DateOnly(delivered.Year, delivered.Month, 15).AddMonths(1);
        return issued < limit ? issued : limit;
    }

    // Kurs do VAT (art. 31a i 31b ustawy o VAT).
    public static RateDays Vat(RateSource x)
    {
        if (x.Direction == DocumentDirection.Internal) return No("dokument wewnętrzny, wpisz kurs ręcznie");
        if (x.HasAdvanceRate || x.Lines.Length > 0 && x.Lines.All(l => l.HasOwnRate)) return new([], Skipped: true);
        if (x.IsCorrection) return new([], FromOriginal: true);
        var items = x.Lines.Any(l => l.Category is not null)
            ? x.Lines.Where(l => l.Category is not null && !l.HasOwnRate).Select(l => (Category: l.Category!, Date: l.SaleDate ?? x.SaleDate)).Distinct().ToList()
            : x.Summaries.Where(s => s.Category is not null).Select(s => (Category: s.Category!, Date: x.SaleDate)).Distinct().ToList();
        if (items.Count == 0) return x.Lines.Any(l => l.Category is not null) ? new([], Skipped: true) : No("wybierz kategorię VAT");
        var days = new SortedSet<DateOnly>();
        foreach (var (category, date) in items)
        {
            var (day, problem) = x.Direction == DocumentDirection.Sale ? Sale(x, category, date) : Purchase(x, category, date);
            if (day is not { } found) return No(problem!);
            days.Add(found);
        }
        return new([.. days]);
    }

    private static (DateOnly? Day, string? Problem) Sale(RateSource x, string category, DateOnly? sale)
    {
        if (category == "OSS") return (null, "procedura OSS ma kurs Europejskiego Banku Centralnego, wpisz go ręcznie");
        if (x.CashMethod) return (null, "metoda kasowa, dzień kursu zależy od zapłaty, wpisz kurs ręcznie");
        if (category == "WDT") return x.IssueDate is { } issued ? (IntraCommunity(issued, sale ?? issued), null) : (null, "uzupełnij datę wystawienia");
        // Faktura podaje datę sprzedaży tylko wtedy, gdy różni się od daty wystawienia.
        return Earlier(sale, x.IssueDate) is { } day ? (day, null) : (null, "uzupełnij datę wystawienia");
    }

    private static (DateOnly? Day, string? Problem) Purchase(RateSource x, string category, DateOnly? sale)
    {
        switch (category)
        {
            case "IM" or "IM_33A":
                return (null, "import towarów ma kurs z dokumentu celnego, wpisz go ręcznie");
            case "WNT":
                if (x.IssueDate is not { } issued) return (null, "uzupełnij datę wystawienia");
                return sale is { } delivered ? (IntraCommunity(issued, delivered), null) : (null, "uzupełnij datę operacji (dostawy)");
            case "IM_SERV" or "IM_SERV_EU":
                if (sale is not { } done) return (null, "uzupełnij datę operacji (wykonania usługi)");
                return x.PaidDate < done ? (null, "zapłata była przed wykonaniem usługi, wpisz kurs ręcznie") : (done, null);
        }
        var taxes = x.Summaries.Where(s => s.Category == category).ToList();
        if (taxes.Count == 0) return (null, "uzupełnij kwoty w podsumowaniu VAT");
        // Art. 106e ust. 11: VAT w złotych podaje sprzedawca, program go nie przelicza.
        if (taxes.Any(s => s is { HasVat: true, HasVatPln: false })) return (null, "VAT w złotych podaje sprzedawca, wpisz kurs z jego faktury");
        return Earlier(sale, x.IssueDate) is { } day ? (day, null) : (null, "uzupełnij datę wystawienia");
    }

    // Kurs do podatku dochodowego (art. 11a, art. 14 ust. 1c i art. 22 ust. 6b ustawy o PIT).
    public static RateDays Income(RateSource x)
    {
        if (x.Direction == DocumentDirection.Internal) return No("dokument wewnętrzny, wpisz kurs ręcznie");
        // Zaliczka na poczet dostawy nie jest przychodem (art. 14 ust. 3 pkt 1).
        if (x.Direction == DocumentDirection.Sale && x.InvoiceKind is "ZAL" or "KOR_ZAL") return new([], Skipped: true);
        if (x.IsCorrection) return new([], FromOriginal: true);
        if (x.Direction == DocumentDirection.Purchase) return x.IssueDate is { } issued ? new([issued]) : No("uzupełnij datę wystawienia");
        var days = (x.Lines.Length == 0 ? [Earlier(x.SaleDate, x.IssueDate)] : x.Lines.Select(l => Earlier(l.SaleDate ?? x.SaleDate, x.IssueDate))).ToList();
        return days.Any(d => d is null) ? No("uzupełnij datę wystawienia") : new([.. days.OfType<DateOnly>().Distinct().Order()]);
    }

    /// <summary>Średni kurs NBP z ostatniego dnia roboczego przed <paramref name="day"/>. Brak tabeli z dnia roboczego uznajemy za dzień wolny
    /// dopiero wtedy, gdy usługa sprawdziła już ten dzień (checkedA, checkedB) — inaczej kurs czeka.</summary>
    public static (PublishedRate? Rate, string? Problem) Choose(string currency, DateOnly day, PublishedRate? a, PublishedRate? b, DateOnly? checkedA, DateOnly? checkedB)
    {
        var workday = day.AddDays(-1);
        while (workday.DayOfWeek is DayOfWeek.Saturday or DayOfWeek.Sunday) workday = workday.AddDays(-1);
        var best = b is not null && (a is null || b.EffectiveDate > a.EffectiveDate) ? b : a;
        if (best?.EffectiveDate < workday || best is null)
            if (checkedA is not { } doneA || checkedB is not { } doneB || doneA < workday || doneB < workday)
                return (null, $"kursy NBP z {Text(workday)} nie są jeszcze pobrane");
        if (best?.Mid is not > 0) return (null, $"w pobranych tabelach NBP nie ma kursu {currency} sprzed {Text(day)}, wpisz go ręcznie");
        if (day.DayNumber - best.EffectiveDate.DayNumber > (best.TableType == "B" ? MaxAgeB : MaxAgeA))
            return (null, $"ostatni kurs {currency} w pobranych tabelach NBP jest z {Text(best.EffectiveDate)}, wpisz kurs ręcznie");
        return (best, null);
    }
}
