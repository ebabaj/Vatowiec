using Vatowiec.Core.Domain;
using Vatowiec.SharedContracts;

namespace Vatowiec.Core.Application;

// Pozycja słownika „Sposoby płatności”; FaForm — kod formy płatności FA(3), pusty przy innej formie.
public sealed record PaymentMethodEntry(string Code, string Name, byte? FaForm, bool IsActive = true);

/// <summary>Forma płatności z importu: kod słownika oraz tekst źródła, którego słownik nie oddaje.</summary>
public sealed record ImportedPaymentMethod(string? Code, string? Text = null)
{
    public static readonly ImportedPaymentMethod None = new(null, null);
}

// ADR-049 §3.9 i §7.3: forma płatności w importach. Program jej nie zgaduje: bez jednego odpowiednika w słowniku zostaje tekst ze źródła.
public sealed class PaymentMethodBook(IReadOnlyList<PaymentMethodEntry> entries)
{
    public const string Other = "OTHER";
    public static readonly PaymentMethodBook Empty = new([]);

    /// <summary>Forma z FA(3): kod 1–7 albo inna forma z opisem wystawcy.</summary>
    public ImportedPaymentMethod Fa(KsefFaPaymentForm? form)
    {
        if (form is null) return ImportedPaymentMethod.None;
        if (form.Code is { } code)
            return One(entries.Where(x => x.FaForm?.ToString(System.Globalization.CultureInfo.InvariantCulture) == code)) is { } known ? new(known.Code) : new(null, code);
        // Opis innej formy to nazwa ze słownika tylko przy pozycji bez kodu FA(3) — „przelew” wpisany jako inna forma nie staje się formą 6.
        var others = entries.Where(x => x.FaForm is null).ToArray();
        if (One(others.Where(x => Same(x.Name, form.Description))) is { } named) return new(named.Code);
        return new(One(others.Where(x => x.Code == Other))?.Code, form.Description ?? "inna forma");
    }

    /// <summary>Forma podana nazwą (FakturaXL, stary VATowiec).</summary>
    public ImportedPaymentMethod Named(string? name) => string.IsNullOrWhiteSpace(name) ? ImportedPaymentMethod.None
        : One(entries.Where(x => Same(x.Name, name))) is { } found ? new(found.Code) : new(null, name.Trim());

    private static bool Same(string name, string? text) => string.Equals(name.Trim(), text?.Trim(), StringComparison.OrdinalIgnoreCase);

    // Kilka pozycji słownika: jedyna aktywna. Kilku aktywnych program nie rozstrzyga.
    private static PaymentMethodEntry? One(IEnumerable<PaymentMethodEntry> found)
    {
        var all = found.ToArray();
        return all.Length == 1 ? all[0] : all.Where(x => x.IsActive).ToArray() is [var active] ? active : null;
    }
}

public static class ImportedPayments
{
    /// <summary>Forma płatności całego dokumentu: przy terminach płatności, a bez terminu — we własnym wierszu METHOD. Zapłata ma tylko formę, którą źródło podaje przy niej.</summary>
    public static DocumentPaymentData[] With(IReadOnlyList<DocumentPaymentData> payments, string? method) =>
        method is null ? [.. payments]
        : payments.Any(x => x.PaymentKind == DocumentPaymentKind.Due) ? [.. payments.Select(x => x.PaymentKind == DocumentPaymentKind.Due ? x with { PaymentMethodCode = method } : x)]
        : [.. payments, new(DocumentPaymentKind.Method, PaymentMethodCode: method)];

    /// <summary>Wiersz, z którego formę płatności pokazują lista i formularz: termin, potem METHOD, na końcu zapłata.</summary>
    public static DocumentPaymentData? Shown(IEnumerable<DocumentPaymentData>? payments) =>
        (payments ?? []).Where(x => x.PaymentMethodCode is not null).OrderBy(x => x.PaymentKind switch { DocumentPaymentKind.Due => 0, DocumentPaymentKind.Method => 1, _ => 2 }).FirstOrDefault();
}
