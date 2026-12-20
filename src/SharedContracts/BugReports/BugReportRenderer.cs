using System.Security.Cryptography;
using System.Text;
using System.Text.Encodings.Web;
using System.Text.Json;
using System.Text.Json.Nodes;

namespace Vatowiec.SharedContracts.BugReports;

/// <summary>Tytuł i treść Issue — dokładnie to, co użytkownik widzi w podglądzie i co opublikuje usługa.</summary>
public sealed record RenderedBugReport(string Title, string Body)
{
    /// <summary>Skrót zatwierdzonego podglądu. Usługa buduje treść sama i odrzuca zgłoszenie z innym skrótem.</summary>
    public string PreviewSha256 => Convert.ToHexStringLower(SHA256.HashData(Encoding.UTF8.GetBytes(Title + "\n" + Body)));
}

/// <summary>
/// ADR-090 §11: budowa Issue. Algorytm opisuje <c>contracts/bug-reports/v1/README.md</c>, a zgodność z usługą w PHP sprawdzają
/// wzorcowe zgłoszenia. Zmiana wyniku wymaga nowej wersji kontraktu.
/// </summary>
public static class BugReportRenderer
{
    private const int LineWidth = 100;
    private const string Missing = "—";
    private static readonly JsonSerializerOptions Plain = new() { Encoder = JavaScriptEncoder.UnsafeRelaxedJsonEscaping };

    public static RenderedBugReport Render(JsonObject report)
    {
        var lines = new List<string>();
        var diagnostics = report["diagnostics"] as JsonObject;
        if (diagnostics is null) lines.Add("Zgłaszający nie dołączył informacji diagnostycznych.");
        else
        {
            var error = diagnostics["error"];
            // Wzór miejsca nie dopuszcza znaków Markdown poza podkreśleniem wewnątrz nazwy (JPK_VAT).
            if (Text(diagnostics["place"]) is { } place) lines.AddRange(["**Miejsce w programie:** " + place, ""]);
            if (OpenedFrom(Text(diagnostics["openedFrom"])) is { } opened) lines.AddRange(["**Formularz otwarto przez:** " + opened, ""]);
            lines.Add("| Program | Serwer | Schemat | Kod błędu |");
            lines.Add("| --- | --- | --- | --- |");
            lines.Add($"| {Program(diagnostics["client"])} | {Program(diagnostics["server"])} | {Text(diagnostics["database"]?["schema"]) ?? Missing} | " +
                $"{Text(error?["code"]) ?? Text(error?["httpStatus"]) ?? Missing} |");
        }
        Section(lines, "Opis problemu", Text(report["description"]));
        Section(lines, "Kroki prowadzące do błędu", Text(report["steps"]));
        Section(lines, "Oczekiwane działanie", Text(report["expected"]));
        Section(lines, "Treść komunikatu", Text(report["errorMessage"]));
        Section(lines, "Stos wywołań programu", Frames(diagnostics?["error"]?["clientFrames"]), wrap: false);
        Section(lines, "Stos wywołań serwera", Frames(diagnostics?["error"]?["serverFrames"]), wrap: false);
        if (diagnostics is not null) lines.AddRange(["", "### Dane dla narzędzi", "", "```json", ToolData(diagnostics), "```"]);
        lines.AddRange(["", $"<!-- {Text(report["contract"])} id={Text(report["reportId"])} -->"]);
        return new(Text(report["title"]) ?? "", string.Join('\n', lines) + "\n");
    }

    private static string? Text(JsonNode? node) => node?.GetValueKind() switch
    {
        JsonValueKind.String => node.GetValue<string>(),
        JsonValueKind.Number => node.ToJsonString(),
        _ => null
    };

    /// <summary>Sposób otwarcia formularza tak, jak widzi go czytelnik zgłoszenia.</summary>
    public static string? OpenedFrom(string? value) => value switch
    {
        BugReportOrigins.Menu => "menu POMOC",
        BugReportOrigins.Login => "ekran logowania",
        BugReportOrigins.Message => "przycisk przy komunikacie o błędzie",
        _ => null
    };

    private static string Program(JsonNode? program)
    {
        if (Text(program?["version"]) is not { } version) return Missing;
        var notes = new List<string>();
        if (Text(program!["commit"]) is { } commit) notes.Add(commit[..7]);
        if (Text(program["build"]) is { } build && build != ProductVersionInfo.Release) notes.Add(build);
        if (Text(program["source"]) == BugReportProgram.LastKnown) notes.Add(BugReportProgram.LastKnown);
        return notes.Count == 0 ? version : $"{version} ({string.Join(", ", notes)})";
    }

    // Tekst zawsze w bloku kodu: nie działają w nim wzmianki, odsyłacze, obrazki ani HTML.
    // Ramki stosu mają ograniczoną długość i zostają w jednym wierszu: metoda razem z plikiem.
    private static void Section(List<string> lines, string heading, string? text, bool wrap = true)
    {
        if (string.IsNullOrEmpty(text)) return;
        var fence = new string('`', Math.Max(3, LongestBacktickRun(text) + 1));
        lines.AddRange(["", "### " + heading, "", fence + "text"]);
        foreach (var line in text.Split('\n')) lines.AddRange(wrap ? Wrap(line) : [line]);
        lines.Add(fence);
    }

    private static int LongestBacktickRun(string text)
    {
        int longest = 0, run = 0;
        foreach (var c in text) { run = c == '`' ? run + 1 : 0; longest = Math.Max(longest, run); }
        return longest;
    }

    private static IEnumerable<string> Wrap(string line)
    {
        var runes = line.EnumerateRunes().ToArray();
        var at = 0;
        while (runes.Length - at > LineWidth)
        {
            // Podział w ostatnim odstępie (odstęp znika); bez odstępu — dokładnie po 100 znakach.
            var space = LineWidth;
            while (space > 0 && runes[at + space].Value != ' ') space--;
            var take = space > 0 ? space : LineWidth;
            yield return string.Concat(runes[at..(at + take)]);
            at += space > 0 ? take + 1 : take;
        }
        yield return string.Concat(runes[at..]);
    }

    private static string? Frames(JsonNode? node) => node is not JsonArray { Count: > 0 } frames ? null :
        string.Join('\n', frames.Select(x => Text(x!["method"]) + (Text(x["file"]) is { } file ? $" ({file}{(Text(x["line"]) is { } line ? ":" + line : "")})" : "")));

    private static string ToolData(JsonObject diagnostics)
    {
        var result = new JsonObject { ["schema"] = BugReportContract.Version };
        if (Fingerprint(diagnostics) is { } fingerprint) result["fingerprint"] = fingerprint;
        foreach (var (name, value) in Ordered(diagnostics, BugReportSchema.DiagnosticsSchema)) result[name] = value!.DeepClone();
        // Wartości kontraktu to wyłącznie znaki ASCII bez cudzysłowów, więc zapis jest taki sam w PHP i .NET.
        return result.ToJsonString(Plain);
    }

    // Kolejność pól ze schematu, niezależna od kolejności w żądaniu; miejsce i stosy są w osobnych częściach.
    private static JsonObject Ordered(JsonObject node, JsonObject schema)
    {
        var result = new JsonObject();
        foreach (var (name, definition) in BugReportSchema.Resolve(schema)["properties"]!.AsObject())
        {
            if (node[name] is not { } value || name is "place" or "clientFrames" or "serverFrames") continue;
            var copy = value is JsonObject child ? Ordered(child, definition!.AsObject()) : value.DeepClone();
            if (copy is not (JsonObject { Count: 0 } or JsonArray { Count: 0 })) result[name] = copy;
        }
        return result;
    }

    /// <summary>
    /// Wspólny znak tego samego błędu w różnych wersjach: przyczyna, kod, operacja i pięć pierwszych metod VATowca, bez
    /// numerów wierszy. Bez opisu błędu — brak.
    /// </summary>
    public static string? Fingerprint(JsonObject diagnostics)
    {
        if (diagnostics["error"] is not JsonObject error) return null;
        var frames = error["serverFrames"] is JsonArray { Count: > 0 } server ? server : error["clientFrames"] as JsonArray;
        string[] parts =
        [
            error["exceptionTypes"] is JsonArray { Count: > 0 } types ? Text(types[^1]) ?? "" : "",
            Text(error["code"]) ?? Text(error["httpStatus"]) ?? "",
            Text(error["operation"]) ?? "",
            .. (frames ?? []).Select(x => Text(x!["method"]) ?? "").Where(x => x.StartsWith("Vatowiec.", StringComparison.Ordinal)).Take(5)
        ];
        return parts.All(x => x.Length == 0) ? null
            : Convert.ToHexStringLower(SHA256.HashData(Encoding.UTF8.GetBytes(string.Join('\n', parts))))[..16];
    }
}
