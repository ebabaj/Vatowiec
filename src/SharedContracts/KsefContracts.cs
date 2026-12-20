namespace Vatowiec.SharedContracts;

// ADR-055: skrzynka faktur z KSeF. Token nigdy nie wraca z API (tylko „zapisany / brak”).
public sealed record KsefDownloadItem(int Id, string Trigger, string Status, DateTimeOffset RequestedAtUtc, DateTimeOffset? StartedAtUtc,
    DateTimeOffset? FinishedAtUtc, int? SalesCount, int? CostsCount, string? ErrorCode, string? ErrorText, string? ActorName);

public sealed record KsefSettingsResponse(Guid CompanyId, string Environment, bool TokenConfigured, DateTimeOffset? TokenSavedAtUtc,
    int IntervalMinutes, bool IsEnabled, DateOnly? DownloadFrom, DateTimeOffset? SalesCheckpointUtc, DateTimeOffset? CostsCheckpointUtc,
    DateTimeOffset? NextRunAtUtc, KsefDownloadItem? LastDownload, bool ServiceReady, string? RowVersion);

// Token: null = bez zmiany, tekst = nowy token. Zmiana środowiska albo daty „pobieraj od” zaczyna pobieranie od nowa
// (faktury już będące w skrzynce nie są zapisywane drugi raz).
public sealed record SaveKsefSettingsRequest(string Environment, string? Token, int IntervalMinutes, bool IsEnabled, DateOnly? DownloadFrom,
    string? RowVersion);

public sealed record DeleteKsefTokenRequest(string? RowVersion, bool Confirm);

public sealed record KsefInvoiceItem(int Id, string KsefNumber, string Role, string? InvoiceNumber, string? InvoiceType, DateOnly? IssueDate,
    DateTimeOffset? AcquisitionAtUtc, string? SellerNip, string? SellerName, string? BuyerId, string? BuyerName, decimal? NetAmount,
    decimal? VatAmount, decimal? GrossAmount, string? Currency, int? DocumentId)
{
    public bool InDocuments => DocumentId is not null;
}

// ADR-057 krok 5: skrzynka KSeF na wspólnej tabeli — miesiąc wg wybranej daty, sortowanie, autofiltr, porcje.
public sealed record KsefInvoiceSearchRequest(string Role, TablePeriod Period, int Offset = 0, int Limit = 101,
    TableSort[]? Sort = null, TableFilter[]? Filters = null)
{
    public override string ToString() => $"KsefInvoiceSearchRequest {Role} (filtry chronione)";
}
public sealed record KsefColumnValuesRequest(KsefInvoiceSearchRequest Table, string Column, string? Search = null)
{
    public override string ToString() => $"KsefColumnValuesRequest {Column} (filtry chronione)";
}

public sealed record KsefDocumentsRequest(int[] InvoiceIds);

public sealed record KsefDocumentPreviewRow(int InvoiceId, string KsefNumber, string? Number, string Role, string? Counterparty, string Action,
    int? DocumentId, string? Problem)
{
    // §10: faktura zapisze się (zapisała się) w dokumentach, ale z oznaczeniem „Wymaga uwagi” — opis, co sprawdzić i poprawić.
    public string? Attention { get; init; }
}

public sealed record KsefDocumentsPreview(KsefDocumentPreviewRow[] Rows, int NewContractors, int Addresses, string[] Warnings)
{
    public int Count(string action) => Rows.Count(x => x.Action == action);
}

public sealed record KsefDocumentsResult(int Created, int Replaced, KsefDocumentPreviewRow[] Rows);

public static class KsefText
{
    public static string Environment(string? value) => value switch
    {
        "Production" => "produkcyjne",
        "Demo" => "przedprodukcyjne (DEMO)",
        "Test" => "testowe (TEST)",
        _ => value ?? ""
    };

    public static string Status(string? value) => value switch
    {
        "Requested" => "zlecone",
        "Running" => "trwa",
        "Done" => "zakończone",
        "Failed" => "błąd",
        _ => value ?? ""
    };

    public static string Action(string? value) => value switch
    {
        "New" => "nowy dokument",
        "Replace" => "zastąpi treść dokumentu",
        "Edited" => "dokument poprawiony ręcznie — bez zmian",
        "Skip" => "pominięta",
        _ => value ?? ""
    };
}
