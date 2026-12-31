using Vatowiec.SharedContracts;

namespace Vatowiec.Desktop.ViewModels;

// ADR-092 §11.30: jedno pytanie przy zapisie importu o dokumenty, które już są. Zostawienie ich nie zatrzymuje reszty importu.
public static class ImportQuestions
{
    public const string Replace = "Zastąp ich treść", Keep = "Zostaw bez zmian";
    private const int Shown = 10;

    /// <summary>Zgody do wysłania; null — użytkownik zrezygnował z całego zapisu.</summary>
    public static async Task<string[]?> Ask(IReadOnlyCollection<ImportReplacement> found, string source, Func<string, string[], Task<int?>>? choose)
    {
        if (found.Count == 0 || choose is null) return [];
        return await choose(Text(found, source), [Replace, Keep]) switch { 0 => [.. found.Select(x => x.Question.Agreement)], 1 => [], _ => null };
    }

    private static string Text(IReadOnlyCollection<ImportReplacement> found, string source) => string.Join(Environment.NewLine, new[]
        {
            $"Te faktury są już w dokumentach ({found.Count}). Zastąpić ich treść treścią {source}?", ""
        }
        .Concat(found.Take(Shown).Select(x => $"• {x.Number ?? "bez numeru"}{(x.Counterparty is { Length: > 0 } name ? $" — {name}" : "")}: {x.Question.Text}"))
        .Concat(found.Count > Shown ? [$"• i {found.Count - Shown} innych"] : [])
        .Concat(["", "Po zastąpieniu zmiany wpisane w tych dokumentach w VATowcu znikną (zostaną w historii zmian). Wpisy w rejestrze VAT, księdze i ewidencji przychodów się nie zmienią — " +
            "jeżeli kwoty będą inne, program oznaczy taki dokument na liście (⚠ przy rejestrze VAT)."]));

    public static string Note(int count) => count == 0 ? "" : $"Są już w dokumentach i mają własną treść: {count}. Przy zapisie program zapyta, czy ją zastąpić.";
}
