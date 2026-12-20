using System.Globalization;
using System.Text;
using System.Text.Json.Nodes;
using System.Text.RegularExpressions;

namespace Vatowiec.SharedContracts.BugReports;

/// <summary>Tekst po anonimizacji i liczba zastąpionych fragmentów.</summary>
public sealed record AnonymizedText(string Text, int Replaced);

/// <summary>Fragment, który może być danymi poufnymi — decyzja należy do użytkownika.</summary>
public sealed record SuspiciousText(string RuleId, string Value, string Mask);

/// <summary>
/// ADR-090 §7.3: anonimizacja tekstu wpisanego przez użytkownika według <c>rules.json</c>. Nie gwarantuje usunięcia
/// wszystkich danych (np. nazwisk) — dlatego użytkownik zatwierdza podgląd.
/// </summary>
public static class TextAnonymizer
{
    public const string KnownValueMask = "[nazwa]";
    private const int ShortestKnownValue = 3;

    private sealed record Rule(string Id, string Mask, Regex Pattern);
    private static readonly JsonObject Source = JsonNode.Parse(BugReportContract.Resource("rules.json"))!.AsObject();
    private static readonly Rule[] Masked = Read("masked");
    private static readonly Rule[] Doubtful = Read("suspicious");

    private static Rule[] Read(string list) => [.. Source[list]!.AsArray().Select(x => new Rule(x!["id"]!.GetValue<string>(), x["mask"]!.GetValue<string>(),
        new Regex(x["pattern"]!.GetValue<string>(), RegexOptions.CultureInvariant | RegexOptions.Compiled)))];

    /// <summary>Jeden rodzaj końca wiersza i odstępu, bez znaków sterujących i niewidocznych (także zmieniających kierunek tekstu).</summary>
    public static string Clean(string? text)
    {
        if (string.IsNullOrEmpty(text)) return "";
        var result = new StringBuilder(text.Length);
        foreach (var rune in text.Replace("\r\n", "\n", StringComparison.Ordinal).EnumerateRunes())
        {
            if (rune.Value is '\n' or '\r') { result.Append('\n'); continue; }
            if (rune.Value == '\t') { result.Append("    "); continue; }
            switch (Rune.GetUnicodeCategory(rune))
            {
                case UnicodeCategory.Control or UnicodeCategory.Format or UnicodeCategory.PrivateUse: break;
                case UnicodeCategory.SpaceSeparator: result.Append(' '); break;
                case UnicodeCategory.LineSeparator or UnicodeCategory.ParagraphSeparator: result.Append('\n'); break;
                default: result.Append(rune.ToString()); break;
            }
        }
        return string.Join('\n', result.ToString().Normalize(NormalizationForm.FormC).Split('\n').Select(x => x.TrimEnd(' '))).Trim('\n');
    }

    public static string CleanLine(string? text) => string.Join(' ', Clean(text).Split([' ', '\n'], StringSplitOptions.RemoveEmptyEntries));

    /// <param name="text">Tekst użytkownika.</param>
    /// <param name="known">Wartości znane programowi (nazwy firm, login, komputer, adres API). Porównywane tylko lokalnie.</param>
    public static AnonymizedText Anonymize(string? text, IEnumerable<string>? known = null)
    {
        var result = Clean(text);
        var replaced = 0;
        foreach (var value in (known ?? []).Select(CleanLine).Where(x => x.Length >= ShortestKnownValue)
            .Distinct(StringComparer.OrdinalIgnoreCase).OrderByDescending(x => x.Length))
        {
            var pattern = @"(?<![\p{L}\p{Nd}])" + string.Join(@"[ \n]+", value.Split(' ').Select(Regex.Escape)) + @"(?![\p{L}\p{Nd}])";
            result = Regex.Replace(result, pattern, _ => { replaced++; return KnownValueMask; }, RegexOptions.IgnoreCase | RegexOptions.CultureInvariant);
        }
        // Zastąpienie może odsłonić kolejny fragment, dlatego reguły działają, aż tekst przestanie się zmieniać.
        for (var pass = 0; pass < 5; pass++)
        {
            var before = result;
            foreach (var rule in Masked) result = rule.Pattern.Replace(result, _ => { replaced++; return rule.Mask; });
            if (result == before) break;
        }
        return new(result, replaced);
    }

    /// <summary>Reguły, które nadal pasują. Zgłoszenie z niepustym wynikiem usługa odrzuca.</summary>
    public static string[] Remaining(string text) => [.. Masked.Where(x => x.Pattern.IsMatch(text)).Select(x => x.Id)];

    /// <summary>Oznaczenie rodzaju danych, np. „[numer]”, dla identyfikatora reguły zwróconego przez usługę.</summary>
    public static string? MaskOf(string ruleId) => Masked.FirstOrDefault(x => x.Id == ruleId)?.Mask;

    public static SuspiciousText[] Suspicious(string text) =>
        [.. Doubtful.SelectMany(rule => rule.Pattern.Matches(text).Select(x => new SuspiciousText(rule.Id, x.Value.Trim(), rule.Mask))).Distinct()];

    public static string ReplaceSuspicious(string? text)
    {
        var result = text ?? "";
        foreach (var rule in Doubtful) result = rule.Pattern.Replace(result, rule.Mask);
        return result;
    }
}
