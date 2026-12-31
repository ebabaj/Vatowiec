namespace Vatowiec.SharedContracts;

// ADR-055: skrzynka faktur z KSeF. Token nigdy nie wraca z API (tylko „zapisany / brak”).
public sealed record KsefDownloadItem(int Id, string Trigger, string Status, DateTimeOffset RequestedAtUtc, DateTimeOffset? StartedAtUtc,
    DateTimeOffset? FinishedAtUtc, int? SalesCount, int? CostsCount, string? ErrorCode, string? ErrorText, string? ActorName);

public sealed record KsefSettingsResponse(Guid CompanyId, string Environment, bool TokenConfigured, DateTimeOffset? TokenSavedAtUtc,
    int IntervalMinutes, bool IsEnabled, DateOnly? DownloadFrom, DateTimeOffset? SalesCheckpointUtc, DateTimeOffset? CostsCheckpointUtc,
    DateTimeOffset? NextRunAtUtc, KsefDownloadItem? LastDownload, bool ServiceReady, string? RowVersion)
{
    // ADR-099: certyfikat KSeF; gdy jest zapisany, program loguje się nim, a nie tokenem.
    public bool CertificateConfigured { get; init; }
    public string? CertificateName { get; init; }
    public DateTimeOffset? CertificateValidToUtc { get; init; }
    public DateTimeOffset? CertificateSavedAtUtc { get; init; }
    // Ostatni dzień ważności tokenu; puste — nieznany.
    public DateOnly? TokenValidTo { get; init; }
    public bool CanLogIn => TokenConfigured || CertificateConfigured;
    // ADR-099 §4: wysyłka faktur; w każdej firmie wyłączona, dopóki użytkownik jej nie włączy.
    public bool SendingEnabled { get; init; }
}

// Certificate: plik .p12/.pfx (bez Key) albo .crt/.pem z osobnym plikiem .key; hasła program nie zapisuje.
public sealed record SaveKsefCertificateRequest(byte[] Certificate, byte[]? Key, string? Password, string? RowVersion)
{
    public override string ToString() => "SaveKsefCertificateRequest (dane chronione)";
}

// Token: null = bez zmiany, tekst = nowy token. Zmiana środowiska albo daty „pobieraj od” zaczyna pobieranie od nowa
// (faktury już będące w skrzynce nie są zapisywane drugi raz).
public sealed record SaveKsefSettingsRequest(string Environment, string? Token, int IntervalMinutes, bool IsEnabled, DateOnly? DownloadFrom,
    string? RowVersion)
{
    // null — bez zmiany.
    public bool? SendingEnabled { get; init; }
}

public sealed record DeleteKsefTokenRequest(string? RowVersion, bool Confirm);

public sealed record KsefInvoiceItem(int Id, string KsefNumber, string Role, string? InvoiceNumber, string? InvoiceType, DateOnly? IssueDate,
    DateTimeOffset? AcquisitionAtUtc, string? SellerNip, string? SellerName, string? BuyerId, string? BuyerName, decimal? NetAmount,
    decimal? VatAmount, decimal? GrossAmount, string? Currency, int? DocumentId)
{
    public bool InDocuments => DocumentId is not null;
    // §13: czy pobrany plik ma skrót podany przez KSeF; null — KSeF skrótu nie podał.
    public bool? HashMatches { get; init; }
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

// Agreements — zgody (ImportQuestion.Agreement) na zastąpienie treści dokumentów, które już są.
public sealed record KsefDocumentsRequest(int[] InvoiceIds, string[]? Agreements = null);

// Żółta liczba w menu (ADR-055 §11). Missing — faktury ze skrzynki bez dokumentu; Known — te z nich, które dokument już mają, ale bez powiązania.
public sealed record KsefPending(int Missing, int Known);

// Powiązanie faktury ze skrzynki z istniejącym dokumentem. AddsNumber — dokument dostanie numer KSeF; Problem — wiersz do sprawdzenia przez
// użytkownika, bez zapisu; Questions — skutki do zatwierdzenia, a Agreement to zgoda na dokładnie te skutki.
public sealed record KsefLinkRow(int InvoiceId, int DocumentId, string KsefNumber, string? Number, string Role, string? Counterparty, bool AddsNumber, string? Problem)
{
    public string[] Questions { get; init; } = [];
    public string? Agreement { get; init; }
    // Dokument nie ma wystawcy (zgadza się sprzedawca); AddsAuthor — powiązanie wpisze też wystawcę według faktury.
    public bool MissingAuthor { get; init; }
    public bool AddsAuthor { get; init; }
}
public sealed record KsefLinkItem(int InvoiceId, int DocumentId, string? Agreement = null);
public sealed record KsefLinkRequest(KsefLinkItem[] Items)
{
    public const int MaxNumbers = 200;
}
// Podgląd: Linked = 0 i wszystkie wiersze; zapis: liczba powiązanych i wiersze pominięte.
public sealed record KsefLinkResult(int Linked, KsefLinkRow[] Rows);

public sealed record KsefDocumentPreviewRow(int InvoiceId, string KsefNumber, string? Number, string Role, string? Counterparty, string Action,
    int? DocumentId, string? Problem)
{
    // §10: faktura zapisze się (zapisała się) w dokumentach, ale z oznaczeniem „Wymaga uwagi” — opis, co sprawdzić i poprawić.
    public string? Attention { get; init; }
    // ADR-092 §11.30: treść dokumentu zastąpi się tylko po zgodzie, a bez niej dokument zostaje bez zmian.
    public ImportQuestion? Question { get; init; }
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

    // ADR-099 §4: stan wysyłki faktury.
    public static string Submission(string? status) => status switch
    {
        "Ready" => "czeka na wysłanie",
        "Sending" => "wysyłanie — czekamy na potwierdzenie",
        "Sent" => "wysłana — KSeF sprawdza",
        "Accepted" => "przyjęta",
        "Rejected" => "odrzucona",
        "Failed" => "nie wysłano",
        "Cancelled" => "zakończona przez użytkownika",
        _ => status ?? ""
    };

    public static string Submission(string? status, string? environment) => string.IsNullOrEmpty(status) ? ""
        : Submission(status) + (environment is null or "Production" ? "" : $" — środowisko {Environment(environment)}");

    public static string Action(string? value) => value switch
    {
        "New" => "nowy dokument",
        "Replace" => "zastąpi treść dokumentu",
        "Edited" => "dokument poprawiony w VATowcu — program zapyta, czy zastąpić",
        "Present" => "jest już w dokumentach — program zapyta, czy zastąpić",
        "Skip" => "pominięta",
        _ => value ?? ""
    };
}

// ADR-099 §4: wysyłka faktur do KSeF. Item — dokument w wersji, którą użytkownik widział przy sprawdzeniu.
public sealed record KsefSendItem(int DocumentId, string RowVersion);
public sealed record KsefSendRequest(KsefSendItem[] Items, string Environment)
{
    public const int MaxItems = 50;
}

// Problem — dokumentu nie da się teraz wysłać; Warnings — można, ale użytkownik ma o tym wiedzieć. Submission — czynna albo ostatnia wysyłka.
public sealed record KsefSendRow(int DocumentId, string? Number, string? Counterparty, string RowVersion, string? Problem, string[] Warnings, KsefSubmissionItem? Submission);

// Problem — wysyłka w tej firmie jest niemożliwa (wyłączona, brak certyfikatu).
public sealed record KsefSendPreview(string Environment, string? Problem, string[] Notes, KsefSendRow[] Rows);

public sealed record KsefSubmissionItem(int Id, int? DocumentId, string Environment, string Status, string? InvoiceNumber, int? StatusCode, string? StatusText, string? KsefNumber,
    DateTimeOffset CreatedAtUtc, DateTimeOffset? FinishedAtUtc, bool HasUpo, bool CanClose)
{
    public bool IsActive => Status is "Ready" or "Sending" or "Sent";
}

// Ready — anulowanie; Sending/Sent po godzinie bez odpowiedzi — zakończenie przez użytkownika z opisem ustalenia.
public sealed record KsefCloseSubmissionRequest(string? Reason);
