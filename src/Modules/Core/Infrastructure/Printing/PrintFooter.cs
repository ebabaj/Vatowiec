using System.Text.Json.Nodes;
using System.Text.RegularExpressions;
using Microsoft.EntityFrameworkCore;
using Vatowiec.Core.Infrastructure.Persistence;

namespace Vatowiec.Core.Infrastructure.Printing;

/// <summary>Co jest w stopce wydruków: nazwa programu oraz data i godzina, niezależnie od siebie.</summary>
public sealed record PrintFooterParts(bool Program, bool Date)
{
    public static readonly PrintFooterParts All = new(true, true);
}

// ADR-111 §8–§9: stopka „Wydruk z programu VATowiec, data i godzina” na wszystkich wydrukach instalacji. Ustawienie jest wierszem print.PrintTemplates
// o kodzie Code (ta sama niezmienna historia co szablony); bez wiersza drukuje się cała stopka. Numery stron zostają zawsze.
public static partial class PrintFooter
{
    // Off zapisywała też wersja 0.2.7, w której stopka była jednym polem.
    public const string Code = "wydruk-stopka", Off = "nie", WithoutProgram = "bez-programu", WithoutDate = "bez-daty";

    public static PrintFooterParts Parse(string? content) => content switch
    {
        Off => new(false, false),
        WithoutProgram => new(false, true),
        WithoutDate => new(true, false),
        _ => PrintFooterParts.All
    };
    public static string? Text(PrintFooterParts parts) => parts switch
    {
        { Program: true, Date: true } => null,
        { Program: true } => WithoutDate,
        { Date: true } => WithoutProgram,
        _ => Off
    };

    public static async Task<PrintFooterParts> Shown(SystemDbContext system, CancellationToken ct) =>
        Parse(await system.PrintTemplates.AsNoTracking().Where(x => x.Code == Code).Select(x => x.Content).SingleOrDefaultAsync(ct));

    // Zmienne szablonu: stopka — czy cokolwiek drukować, napis — gotowy tekst.
    public static void Set(JsonNode print, PrintFooterParts parts)
    {
        var at = $"{print["data"]} {print["godzina"]}";
        print["stopka_program"] = parts.Program;
        print["stopka_data"] = parts.Date;
        print["stopka"] = parts.Program || parts.Date;
        print["napis"] = parts switch
        {
            { Program: true, Date: true } => $"Wydruk z programu {print["program"]}, {at}",
            { Program: true } => $"Wydruk z programu {print["program"]}",
            { Date: true } => $"Data wydruku: {at}",
            _ => ""
        };
    }

    public static async Task<PrintModel> Apply(SystemDbContext system, PrintModel model, CancellationToken ct)
    {
        if (model.Data["wydruk"] is { } print) Set(print, await Shown(system, ct));
        return model;
    }

    // Szablon zmieniony w instalacji ma to zdanie wpisane wprost (z warunkiem wydruk.stopka albo bez niego). Przy pełnej stopce zostaje co do znaku,
    // a przy częściowej zastępuje je napis według ustawień — tylko na wydruku, bez zmiany zapisanej treści.
    public static string Conditional(string content) => Sentence().Replace(content, x =>
        $"{{% if wydruk.stopka_program and wydruk.stopka_data %}}{x.Value}{{% elsif wydruk.stopka %}}{{{{ wydruk.napis }}}}{(x.Value.EndsWith('.') ? "." : "")}{{% endif %}}");

    [GeneratedRegex(@"Wydruk\s+z\s+programu\s+(?:VATowiec|\{\{-?\s*wydruk\.program\s*-?\}\}),?\s*\{\{-?\s*wydruk\.data\s*-?\}\}(?:\s*\{\{-?\s*wydruk\.godzina\s*-?\}\})?\.?", RegexOptions.CultureInvariant)]
    private static partial Regex Sentence();
}
