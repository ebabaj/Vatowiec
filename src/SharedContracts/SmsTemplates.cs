using System.Globalization;
using System.Text;

namespace Vatowiec.SharedContracts;

public static class SmsItemTypes
{
    public const string Amount = "Amount", Text = "Text", Date = "Date";
    public static readonly string[] All = [Amount, Text, Date];
}

// ADR-105 §10: należność albo własna zmienna szablonu — nazwa w SMS-ie i zapis liczby. Code to nazwa zmiennej w szablonie: nadany raz i nie zmienia się z nazwą.
public sealed record SmsItem(string Code, string Name, string Type = SmsItemTypes.Amount, string Thousands = " ", int Decimals = 2, string DecimalSeparator = ",");

// Id 0 — szablon programu: nie zapisuje się go w bazie i nie da się go zmienić.
public sealed record SmsTemplate(int Id, string Name, string Content, bool IsDefault = false);

public static class SmsItems
{
    public const string IncomeTax = "pit", LumpSum = "ryczalt", Vat = "vat";
    public const int MaxOwn = 40, MaxName = 60, MaxCode = 40;
    // Znaki rozdzielające tysiące i grosze, które wolno wybrać.
    public static readonly string[] ThousandsSeparators = [" ", "", ".", ",", "'"], DecimalSeparators = [",", "."];

    public static readonly SmsItem[] BuiltIn = [new(IncomeTax, "PIT"), new(LumpSum, "Ryczałt"), new(Vat, "VAT")];
    private static readonly HashSet<string> Reserved = [.. BuiltIn.Select(x => x.Code), "firma", "wlasciciel", "okres", "termin", "naleznosci", "forloop", "true", "false", "nil", "null", "empty", "blank",
        "and", "or", "not", "contains", "in", "if", "unless", "else", "elsif", "endif", "for", "endfor", "assign", "case", "when"];

    public static bool IsBuiltIn(string? code) => BuiltIn.Any(x => x.Code == code);
    public static string CodeOf(string kind) => kind switch { TaxDeadlineKinds.LumpSum => LumpSum, TaxDeadlineKinds.VatPayment => Vat, _ => IncomeTax };

    // „ZUS pracowników” → „zus_pracownikow”. Zajęta albo zastrzeżona nazwa dostaje kolejny numer.
    public static string NewCode(string name, IEnumerable<string> taken)
    {
        var text = new StringBuilder();
        foreach (var c in SmsText.WithoutPolishLetters(name).ToLowerInvariant())
            if (char.IsAsciiLetterOrDigit(c)) text.Append(c); else if (text.Length > 0 && text[^1] != '_') text.Append('_');
        var code = text.ToString().Trim('_');
        if (code.Length == 0 || char.IsAsciiDigit(code[0])) code = ("zmienna_" + code).TrimEnd('_');
        if (code.Length > MaxCode - 4) code = code[..(MaxCode - 4)].TrimEnd('_');
        var used = taken.ToHashSet(StringComparer.Ordinal);
        for (var (result, number) = (code, 2); ; result = $"{code}_{number++}") if (!used.Contains(result) && !Reserved.Contains(result)) return result;
    }

    // Czego brakuje ustawieniu; null — poprawne.
    public static string? Problem(SmsItem x)
    {
        var name = x.Name?.Trim() ?? "";
        if (name.Length is 0 or > MaxName) return $"Nazwa należności albo zmiennej ma od 1 do {MaxName} znaków.";
        if (x.Code is not { Length: > 0 and <= MaxCode } code || !char.IsAsciiLetterLower(code[0]) || !code.All(c => char.IsAsciiLetterLower(c) || char.IsAsciiDigit(c) || c == '_') || !IsBuiltIn(code) && Reserved.Contains(code))
            return $"„{name}” — niepoprawna nazwa zmiennej w szablonie.";
        if (!SmsItemTypes.All.Contains(x.Type) || IsBuiltIn(code) && x.Type != SmsItemTypes.Amount) return $"„{name}” — nieznany rodzaj wartości.";
        if (!ThousandsSeparators.Contains(x.Thousands) || !DecimalSeparators.Contains(x.DecimalSeparator) || x.Decimals is < 0 or > 2) return $"„{name}” — niepoprawny zapis liczby.";
        return x.Thousands == x.DecimalSeparator ? $"„{name}” — ten sam znak nie może oddzielać tysięcy i groszy." : null;
    }

    // Tylko zapis: kwota nigdy nie jest zaokrąglana. Przy „bez groszy” kwota z groszami i tak je pokaże.
    public static string Amount(SmsItem x, decimal value)
    {
        var decimals = Math.Clamp(x.Decimals, 0, 2);
        if (decimal.Round(value, decimals) != value) decimals = 2;
        while (decimals < 8 && decimal.Round(value, decimals) != value) decimals++;
        return value.ToString("N" + decimals.ToString(CultureInfo.InvariantCulture), new NumberFormatInfo { NumberGroupSeparator = x.Thousands, NumberDecimalSeparator = x.DecimalSeparator, NegativeSign = "-" });
    }
}

// Zapis dat w SMS-ie: lista do wyboru, żeby data zawsze była czytelna.
public static class SmsDates
{
    public const string Default = "dd.MM.yyyy";
    public static readonly string[] All = [Default, "d.MM.yyyy", "dd.MM", "dd-MM-yyyy", "yyyy-MM-dd", "dd/MM/yyyy", "d MMMM yyyy", "d MMMM"];
    private static readonly CultureInfo Polish = CultureInfo.GetCultureInfo("pl-PL");

    public static string Format(DateOnly date, string? format)
    {
        var known = All.Contains(format) ? format! : Default;
        return date.ToString(known, known.Contains("MMMM", StringComparison.Ordinal) ? Polish : CultureInfo.InvariantCulture);
    }
}

public static class SmsTemplates
{
    public const int MaxContent = 4000, MaxName = 100, MaxCount = 50;
    public const string ProgramName = "Szablon programu";

    // Treść używana, dopóki firma nie wybierze własnego szablonu domyślnego.
    public const string Program = "{{ firma }}: {% if naleznosci.size == 1 %}podatek{% else %}podatki{% endif %}{% if okres %} za {{ okres }}{% endif %}. " +
        "{% for n in naleznosci %}{{ n.nazwa }}{% unless okres %} za {{ n.okres }}{% endunless %} {{ n.kwota }} zł do {{ n.termin }}{% unless forloop.last %}, {% endunless %}{% endfor %}.";

    // W miejscu wartości, której nie podano, treść ma taki znacznik — SMS-a z nim program nie wyśle.
    public static string Gap(string name) => $"[{name}: brak]";
    public static bool HasGap(string? text) => text is not null && System.Text.RegularExpressions.Regex.IsMatch(text, @"\[[^\[\]\n]+: brak\]");
}

// Szablon wypełniony przykładowymi danymi (ustawienia firmy). Problem — błąd szablonu.
public sealed record SmsTemplateTestRequest(string? Content, SmsItem[]? Items, string? DateFormat);
public sealed record SmsTemplateTest(string? Text, string? Problem);
