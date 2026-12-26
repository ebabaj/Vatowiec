namespace Vatowiec.SharedContracts;

// ADR-079 §13 (decyzja właściciela 2026-12-13): ustawienia dokumentów firmy (Ustawienia firmy → Dokumenty) — jedno
// ustawienie dla wszystkich użytkowników firmy. Liczba miejsc po przecinku ilości i ceny dotyczy tylko wyświetlania:
// wartość z większą liczbą cyfr pokazuje się w całości (program niczego nie zaokrągla). Pola nagłówka formularza
// ukryte w nagłówku są na zakładce „Szczegóły” — dane nie znikają.
public sealed record DocumentHeaderField(string Id, string Label);

public static class DocumentHeaderFields
{
    public const int MaxQuantityDecimals = 6, MaxPriceDecimals = 8;
    public const int DefaultDecimals = 2;

    // Rodzaju dokumentu nie ukrywa się — określa, czym jest dokument.
    public static readonly DocumentHeaderField[] All =
    [
        new("InternalNumber", "Nr ewidencyjny"),
        new("Number", "Numer faktury"),
        new("IssueDate", "Data wystawienia"),
        new("SaleDate", "Data operacji"),
        new("ReceivedDate", "Data otrzymania (zakup)"),
        new("Currency", "Waluta"),
        new("PaymentMethod", "Forma płatności"),
        new("DueDate", "Termin płatności")
    ];

    public static bool IsKnown(string id) => All.Any(x => x.Id == id);

    // Format liczby: co najmniej „decimals” miejsc po przecinku, a dłuższa wartość w całości (do „max”).
    public static string NumberFormat(int decimals, int max)
    {
        decimals = Math.Clamp(decimals, 0, max);
        return "#,##0" + (max == 0 ? "" : "." + new string('0', decimals) + new string('#', max - decimals));
    }
}

public sealed record CompanyDocumentSettingsResponse(int QuantityDecimals, int PriceDecimals, string[] HiddenFields, string RowVersion, bool CanEdit)
{
    // ADR-092 §11.24: stawka podpowiadana przy zakupie, gdy nie wynika z kartoteki towarów i usług.
    public int? DefaultPurchaseVatRateId { get; init; }
    public DocumentVatRateItem[] VatRates { get; init; } = [];
}

public sealed record CompanyDocumentSettingsRequest(int QuantityDecimals, int PriceDecimals, string[]? HiddenFields, string RowVersion, int? DefaultPurchaseVatRateId = null);
