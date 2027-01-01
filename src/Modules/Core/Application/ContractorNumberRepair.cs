using Vatowiec.SharedContracts;

namespace Vatowiec.Core.Application;

public readonly record struct ContractorNumbers(string? TaxId, string? VatEuId)
{
    public string? Text => string.Join(", ", new[] { TaxId is null ? null : $"nr podatkowy {TaxId}", VatEuId is null ? null : $"VAT UE {VatEuId}" }.OfType<string>()) is { Length: > 0 } x ? x : null;
}

// Now — numer obowiązujący na dokumencie: zachowany przy wcześniejszej naprawie albo z karty. Blocked — dlaczego dokumentu nie wolno zmienić.
public sealed record NumberRepairSource(int Id, DateOnly? IssueDate, ContractorNumbers Now, string? Blocked);
public sealed record NumberRepairStep(NumberRepairSource Source, bool Changes, string? Why);

// ADR-112: rozróżnienie naprawy danych tego samego podmiotu od zmiany tożsamości i wybór dokumentów, które dostają nowy numer. Bez EF.
public static class ContractorNumberRepair
{
    // Te same znaki numeru po odjęciu prefiksu kraju i znaków rozdzielających — zmienia się tylko miejsce zapisu.
    public static string Kind(string country, ContractorNumbers was, ContractorNumbers now)
    {
        var old = Bare(country, was);
        return old.Count > 0 && Bare(country, now).IsSubsetOf(old) ? NumberRepairKinds.Classification : NumberRepairKinds.Identifier;
    }

    private static HashSet<string> Bare(string country, ContractorNumbers x)
    {
        var prefix = TaxSchemeSeed.VatEuPrefix(country) ?? country;
        return [.. new[] { x.TaxId, x.VatEuId }.Select(Clean).Where(n => n.Length > 0).Select(n => n.Length > prefix.Length && n.StartsWith(prefix, StringComparison.Ordinal) ? n[prefix.Length..] : n)];
        static string Clean(string? value) => new([.. (value ?? "").Where(char.IsLetterOrDigit).Select(char.ToUpperInvariant)]);
    }

    // Numer z pola „NIP / nr podatkowy” zapisany z prefiksem kraju UE. Polskiego numeru VAT UE program nie wylicza (ADR-063).
    public static string? WithVatEuPrefix(string? country, string? number)
    {
        if (country == "PL" || TaxSchemeSeed.VatEuPrefix(country) is not { } prefix) return null;
        var clean = new string([.. (number ?? "").Where(char.IsLetterOrDigit).Select(char.ToUpperInvariant)]);
        return clean.Length == 0 ? null : clean.StartsWith(prefix, StringComparison.Ordinal) ? clean : prefix + clean;
    }

    public static NumberRepairStep[] Plan(IEnumerable<NumberRepairSource> documents, ContractorNumbers next, string scope, DateOnly? from) => [.. documents.Select(x =>
    {
        if (x.Now == next) return new NumberRepairStep(x, false, null);
        var why = scope switch
        {
            NumberRepairScopes.Card => "zakres: tylko kartoteka",
            NumberRepairScopes.FromDate when x.IssueDate is null => "brak daty wystawienia",
            NumberRepairScopes.FromDate when x.IssueDate < from => "wystawiony przed wskazaną datą",
            _ => x.Blocked
        };
        return new NumberRepairStep(x, why is null, why);
    })];
}
