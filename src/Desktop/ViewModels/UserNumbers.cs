using System.Globalization;

namespace Vatowiec.Desktop.ViewModels;

// Liczby wpisywane przez użytkownika w klienta (pola formularzy, komórki, zakres filtra) — wspólny rdzeń reguł
// (stabilizacja 3). Wartość zawsze jako decimal. Do API trafia liczba, nie tekst; tekst kanoniczny filtra tworzy
// TableFilters.Canonical (SharedContracts), a XML — parsery formatów (kropka, bez odstępów). Reguły szczegółowe zostają
// przy polu: pełne złote deklaracji (JpkVatFileViewModel), kwota przychodu z kropkami tysięcy
// (DeclarationSubmissionViewModel.ParseAmount), liczba bez odstępów w warunkach handlowych (FinanceEditors).
public static class UserNumbers
{
    // Odstępy grupujące cyfry: spacja, twarda spacja (U+00A0 — separator tysięcy pl-PL, także w tekście skopiowanym
    // z komórki) i wąska twarda spacja (U+202F).
    public static string WithoutDigitSpaces(string text) =>
        text.Replace(" ", "", StringComparison.Ordinal).Replace(" ", "", StringComparison.Ordinal).Replace(" ", "", StringComparison.Ordinal);

    // Liczba dziesiętna z opcjonalnym znakiem; przecinek albo kropka jako separator dziesiętny. Inne separatory tysięcy
    // są niejednoznaczne (1.234 albo 1,234) i nie są przyjmowane.
    public static bool TryDecimal(string text, out decimal value) =>
        decimal.TryParse(text.Trim().Replace(',', '.'), NumberStyles.AllowLeadingSign | NumberStyles.AllowDecimalPoint, CultureInfo.InvariantCulture, out value);
}
