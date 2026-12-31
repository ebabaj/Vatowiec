using System.Text.RegularExpressions;
using Microsoft.EntityFrameworkCore;
using Vatowiec.Core.Infrastructure.Persistence;

namespace Vatowiec.Core.Infrastructure.Printing;

// ADR-111 §8: napis „Wydruk z programu VATowiec, data i godzina” na wszystkich wydrukach instalacji. Wyłączenie jest wierszem print.PrintTemplates
// o kodzie Code (ta sama niezmienna historia co szablony); bez wiersza napis się drukuje. Numery stron zostają zawsze.
public static partial class PrintFooter
{
    public const string Code = "wydruk-stopka", Off = "nie";

    public static async Task<bool> IsShown(SystemDbContext system, CancellationToken ct) =>
        !await system.PrintTemplates.AsNoTracking().AnyAsync(x => x.Code == Code && x.Content == Off, ct);

    public static async Task<PrintModel> Apply(SystemDbContext system, PrintModel model, CancellationToken ct)
    {
        if (model.Data["wydruk"] is { } print) print["stopka"] = await IsShown(system, ct);
        return model;
    }

    // Szablon zmieniony w instalacji przed tym ustawieniem ma napis bez warunku — dostaje go przy wydruku, bez zmiany zapisanej treści.
    public static string Conditional(string content) => content.Contains("wydruk.stopka", StringComparison.Ordinal) ? content
        : Sentence().Replace(content, "{% if wydruk.stopka %}$0{% endif %}");

    [GeneratedRegex(@"Wydruk\s+z\s+programu\s+(?:VATowiec|\{\{-?\s*wydruk\.program\s*-?\}\}),?\s*\{\{-?\s*wydruk\.data\s*-?\}\}(?:\s*\{\{-?\s*wydruk\.godzina\s*-?\}\})?\.?", RegexOptions.CultureInvariant)]
    private static partial Regex Sentence();
}
