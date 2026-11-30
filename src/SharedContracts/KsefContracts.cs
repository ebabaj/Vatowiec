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
    decimal? VatAmount, decimal? GrossAmount, string? Currency, int? DocumentId);

public sealed record KsefDocumentsRequest(int[] InvoiceIds);

public sealed record KsefDocumentPreviewRow(int InvoiceId, string KsefNumber, string? Number, string Role, string? Counterparty, string Action,
    int? DocumentId, string? Problem);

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
