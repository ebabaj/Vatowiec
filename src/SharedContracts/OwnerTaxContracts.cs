using System.Globalization;
using System.Numerics;

namespace Vatowiec.SharedContracts;

// ADR-084 §5.1: udział i opodatkowanie właściciela (kontakt „Właściciel”) od miesiąca RRRRMM. Udział to ułamek, żeby 1/3
// była dokładna; 0/1 — od tego miesiąca nie jest wspólnikiem. Forma i zaliczki puste — jak w ustawieniach firmy (ADR-081).
public sealed record OwnerTaxTerms(int FromPeriod, int ShareNumerator, int ShareDenominator, string? IncomeTaxForm = null, string? AdvancePayments = null);

public static class OwnerTaxRules
{
    public const string OwnerPositionCode = "OWNER";
    public const int MaxDenominator = 1_000_000;
    public const int MaxTerms = 120;
    // Wspólnicy jednej spółki mogą wybrać różnie tylko skalę albo podatek liniowy (art. 9a ust. 2 i 5 ustawy o PIT).
    public static readonly string[] Forms = [IncomeTaxForms.Scale, IncomeTaxForms.Linear];

    // „1/3”, „50%”, „33,33 %” albo „0”; inny zapis (też samo „50”) — null, bo nie wiadomo, co oznacza.
    public static (int Numerator, int Denominator)? ParseShare(string? text)
    {
        var value = string.Concat((text ?? "").Where(c => !char.IsWhiteSpace(c)));
        if (value is "0" or "1") return (value == "1" ? 1 : 0, 1);
        var parts = value.Split('/');
        if (parts.Length == 2)
            return int.TryParse(parts[0], NumberStyles.None, CultureInfo.InvariantCulture, out var n)
                && int.TryParse(parts[1], NumberStyles.None, CultureInfo.InvariantCulture, out var d) ? Reduce(n, d) : null;
        if (!value.EndsWith('%') || !decimal.TryParse(value[..^1].Replace(',', '.'), NumberStyles.AllowDecimalPoint, CultureInfo.InvariantCulture, out var percent)
            || percent > 100 || decimal.Round(percent, 4) != percent) return null;
        return Reduce((int)(percent * 10_000), 1_000_000);
    }

    private static (int, int)? Reduce(int numerator, int denominator)
    {
        if (!IsShare(numerator, denominator)) return null;
        var divisor = (int)BigInteger.GreatestCommonDivisor(numerator, denominator);
        return (numerator / divisor, denominator / divisor);
    }

    public static bool IsShare(int numerator, int denominator) => denominator is >= 1 and <= MaxDenominator && numerator >= 0 && numerator <= denominator;

    // Udział równy dokładnemu procentowi — procent; inaczej ułamek (np. 1/3).
    public static string ShareText(int numerator, int denominator) => !IsShare(numerator, denominator) ? ""
        : numerator * 1_000_000L % denominator == 0
            ? (numerator * 100m / denominator).ToString("0.####", CultureInfo.GetCultureInfo("pl-PL")) + "%"
            : $"{numerator}/{denominator}";

    public static OwnerTaxTerms? EffectiveFor(IEnumerable<OwnerTaxTerms>? terms, int period) =>
        TaxYearSettingRules.EffectiveFor(terms ?? [], x => x.FromPeriod, period);

    // Komunikat pierwszego błędu albo null.
    public static string? Validate(OwnerTaxTerms[]? terms)
    {
        if (terms is null) return null;
        if (terms.Length > MaxTerms) return $"Udział i opodatkowanie: najwyżej {MaxTerms} wpisów.";
        if (terms.Any(x => x is null || !ClosedPeriodAreas.IsPeriod(x.FromPeriod))) return "Udział od miesiąca: wpisz miesiąc, np. 01.2026.";
        if (terms.Any(x => !IsShare(x.ShareNumerator, x.ShareDenominator))) return "Udział: wpisz ułamek, np. 1/3, albo procent, np. 50%.";
        if (terms.GroupBy(x => x.FromPeriod).FirstOrDefault(g => g.Count() > 1) is { } repeated)
            return $"Udział od {ClosedPeriodAreas.Month(repeated.Key)} jest wpisany dwa razy.";
        if (terms.Any(x => x.IncomeTaxForm is { } form && !Forms.Contains(form))) return "Opodatkowanie właściciela: jak firma, skala albo podatek liniowy.";
        if (terms.Any(x => x.AdvancePayments is { } mode && !AdvancePaymentModes.All.Contains(mode))) return "Zaliczki właściciela: jak firma, miesięcznie, kwartalnie albo uproszczone.";
        return null;
    }

    // Miesiące zmian, od których udziały właścicieli nie dają całości (do pokazania, bez blokady). Jeden właściciel bez
    // wpisu ma całość; przy kilku właścicielach brak wpisu to brak udziału — program nie zgaduje równych części.
    public static string? ShareWarning(IReadOnlyCollection<OwnerTaxTerms[]?> owners)
    {
        if (owners.Count == 0 || owners.All(x => x is not { Length: > 0 }))
            return owners.Count > 1 ? $"Właścicieli: {owners.Count}, udziały nie są wpisane." : null;
        var wrong = new List<string>();
        foreach (var period in owners.SelectMany(x => x ?? []).Select(x => x.FromPeriod).Distinct().Order())
        {
            var (numerator, denominator) = ShareSum(owners, period);
            if (numerator == denominator) continue;
            var percent = (decimal)(numerator * 1_000_000 / denominator) / 10_000;
            wrong.Add($"od {ClosedPeriodAreas.Month(period)} — {percent.ToString("0.####", CultureInfo.GetCultureInfo("pl-PL"))}%");
        }
        return wrong.Count == 0 ? null : "Udziały właścicieli nie dają razem 100%: " + string.Join(", ", wrong) + ".";
    }

    // Suma udziałów w miesiącu jako ułamek dokładny; właściciel bez wpisu nie ma udziału.
    private static (BigInteger Numerator, BigInteger Denominator) ShareSum(IEnumerable<OwnerTaxTerms[]?> owners, int period)
    {
        BigInteger numerator = 0, denominator = 1;
        foreach (var terms in owners)
        {
            if (EffectiveFor(terms, period) is not { } share || !IsShare(share.ShareNumerator, share.ShareDenominator)) continue;
            numerator = numerator * share.ShareDenominator + share.ShareNumerator * denominator;
            denominator *= share.ShareDenominator;
        }
        return (numerator, denominator);
    }

    // Czy udziały w miesiącu dają całość: jeden właściciel bez wpisu — tak (ma całość), inaczej suma musi być równa 1.
    public static bool IsWhole(IReadOnlyCollection<OwnerTaxTerms[]?> owners, int period)
    {
        if (owners.Count == 1 && owners.First() is not { Length: > 0 }) return true;
        var (numerator, denominator) = ShareSum(owners, period);
        return numerator == denominator;
    }

    // Udział właściciela w miesiącu: wpis obowiązujący; jedyny właściciel bez żadnego wpisu — całość; brak wpisu — zero.
    public static (int Numerator, int Denominator) ShareFor(OwnerTaxTerms[]? terms, int ownerCount, int period) =>
        EffectiveFor(terms, period) is { } x ? (x.ShareNumerator, x.ShareDenominator)
            : ownerCount == 1 && terms is not { Length: > 0 } ? (1, 1) : (0, 1);
}
