namespace Vatowiec.SharedContracts;

// ADR-072: tabela wytworzonych deklaracji (RAPORTY → Deklaracje). Skróty SHA-256 jako tekst szesnastkowy.
public sealed record DeclarationResponse(
    int Id,
    string FormCode,
    string? FormVariant,
    int? Period,
    byte? Purpose,
    string? DocumentNumber,
    string? TaxId,
    string? TaxOfficeCode,
    string? SystemName,
    bool IsExternal,
    string? FileName,
    string? FilePath,
    string? ComputerName,
    string? FileSha256,
    long? FileSize,
    DateTimeOffset? FileCreatedAt,
    string CreatedByName,
    DateTimeOffset CreatedAtUtc,
    string Status,
    DateTimeOffset? StatusChangedAtUtc,
    string? ReferenceNumber,
    DateTimeOffset? SentAtUtc,
    int? GatewayStatusCode,
    string? GatewayStatusText,
    DateTimeOffset? UpoReceivedAtUtc,
    DateTimeOffset? UpoReceiptDate,
    string? UpoReferenceNumber,
    string? UpoDocumentHash,
    string? UpoTaxOfficeCode,
    string? UpoFileName,
    string? UpoPdfFileName,
    decimal? TaxDue,
    decimal? Surplus,
    decimal? CarryForward,
    decimal? PreviousSurplus,
    string? Notes,
    bool FileAvailable,
    string RowVersion,
    DateTimeOffset? GatewayCheckedAtUtc = null,
    string? GatewayEnvironment = null,
    DateOnly? PeriodFrom = null,
    DateOnly? PeriodTo = null,
    bool IsOnDemand = false,
    string? CaseNumber = null,
    string? UpoSha256 = null,
    string? UpoPdfSha256 = null);

// Dopisanie deklaracji z pliku XML (także wytworzonej i wysłanej poza Vatowcem, ADR-072 §2.4).
public sealed record DeclarationAddRequest(
    Guid OperationId,
    string? FileName,
    string? ContentBase64,
    string? FilePath,
    string? ComputerName,
    bool IsExternal,
    string? Status,
    string? ReferenceNumber,
    string? Notes);

// Edycja jednego pola w komórce tabeli (ADR-057): konflikt tylko, gdy bieżąca wartość pola różni się od widzianej.
// Agreement — zgoda na pytanie serwera (409 confirmation_required), np. o odłączenie UPO innego numeru referencyjnego.
public sealed record DeclarationFieldRequest(string Field, string? Value, string? Seen, string? Agreement = null);

// Dołączenie pliku UPO (XML albo PDF) do deklaracji.
public sealed record DeclarationUpoRequest(string Kind, string? FileName, string? ContentBase64, string RowVersion);

public sealed record DeclarationFileResponse(string FileName, string ContentType, string ContentBase64);

public static class DeclarationStatuses
{
    public const string Created = "Created", Sent = "Sent", Processing = "Processing", Accepted = "Accepted", Rejected = "Rejected";
    public static readonly string[] All = [Created, Sent, Processing, Accepted, Rejected];

    public static string Label(string? status) => status switch
    {
        Created => "Wytworzony",
        Sent => "Wysłany",
        Processing => "Przetwarzany",
        Accepted => "Przyjęty (jest UPO)",
        Rejected => "Odrzucony",
        _ => status ?? ""
    };

    public static string? FromLabel(string? text)
    {
        var value = text?.Trim();
        if (string.IsNullOrEmpty(value)) return null;
        return All.FirstOrDefault(x => string.Equals(x, value, StringComparison.OrdinalIgnoreCase) ||
            string.Equals(Label(x), value, StringComparison.OrdinalIgnoreCase) ||
            Label(x).StartsWith(value, StringComparison.OrdinalIgnoreCase));
    }
}

public static class DeclarationFileKinds
{
    public const string Xml = "Xml", UpoXml = "UpoXml", UpoPdf = "UpoPdf";

    // Wizualizacja UPO (HTML) tworzona przez API z zapisanego UPO XML na żądanie — nie jest przechowywana.
    public const string UpoHtml = "UpoHtml";
}

// Pola edytowalne w komórkach tabeli deklaracji.
public static class DeclarationFields
{
    public const string Status = "Status", ReferenceNumber = "ReferenceNumber", SentAt = "SentAtUtc", UpoReceiptDate = "UpoReceiptDate",
        UpoReferenceNumber = "UpoReferenceNumber", UpoDocumentHash = "UpoDocumentHash", UpoTaxOfficeCode = "UpoTaxOfficeCode",
        DocumentNumber = "DocumentNumber", Notes = "Notes", FilePath = "FilePath", ComputerName = "ComputerName", CaseNumber = "CaseNumber";
    public static readonly string[] All = [Status, ReferenceNumber, SentAt, UpoReceiptDate, UpoReferenceNumber, UpoDocumentHash,
        UpoTaxOfficeCode, DocumentNumber, Notes, FilePath, ComputerName, CaseNumber];
}

// ADR-076: wysyłka deklaracji przez bramkę JPK MF.
public static class DeclarationGatewayEnvironments
{
    public const string Production = "Production", Test = "Test";
    public static string Label(string? environment) => environment == Production ? "PRODUKCJA" : environment == Test ? "TEST" : environment ?? "";
}

public static class DeclarationSubmissionMethods
{
    public const string AuthData = "AuthData", Signature = "Signature";
    public static string Label(string? method) => method switch
    {
        AuthData => "Dane autoryzujące (kwota przychodu)",
        Signature => "Podpis (profil zaufany albo kwalifikowany)",
        _ => method ?? ""
    };
}

public static class DeclarationSubmissionStatuses
{
    public const string ToSign = "ToSign", Ready = "Ready", Sending = "Sending", Sent = "Sent", Failed = "Failed", Cancelled = "Cancelled";
    public static bool IsActive(string? status) => status is ToSign or Ready or Sending;
    public static string Label(string? status) => status switch
    {
        ToSign => "Czeka na podpis",
        Ready => "Czeka na wysłanie",
        Sending => "Wysyłanie",
        Sent => "Wysłano",
        Failed => "Nie wysłano (błąd)",
        Cancelled => "Anulowano",
        _ => status ?? ""
    };
}

public sealed record DeclarationSubmissionResponse(
    int Id,
    int DeclarationId,
    string Environment,
    string Method,
    string Status,
    string? SignerName,
    bool? SignatureVerified,
    DateTimeOffset? SignedAtUtc,
    short? AuthorizationYear,
    string DocumentFileName,
    int PartCount,
    string? ReferenceNumber,
    int? GatewayStatusCode,
    string? GatewayStatusText,
    DateTimeOffset? GatewayCheckedAtUtc,
    string? Error,
    int Attempts,
    DateTimeOffset? SentAtUtc,
    string CreatedByName,
    DateTimeOffset CreatedAtUtc,
    string RowVersion,
    // Stabilizacja 2: wygaśnięcie sesji bramki — przed nim przerwanej wysyłki nie kończy się ręcznie (usługa może ją domknąć).
    DateTimeOffset? SessionExpiresAtUtc = null);

// Okno „Wyślij do MF”: środowisko bramki z Ustawień instalacji, dane do danych autoryzujących (tylko osoba fizyczna),
// zapamiętana kwota przychodu (tylko z prawem wysyłki albo parametrów podatkowych), blokady i dotychczasowe próby.
public sealed record DeclarationSubmissionOptionsResponse(
    int DeclarationId,
    string Environment,
    bool CanSubmit,
    string? Blocking,
    bool IsNaturalPerson,
    string? TaxId,
    string? FirstName,
    string? LastName,
    DateOnly? BirthDate,
    short AuthorizationYear,
    bool CanSeeAmount,
    decimal? RememberedAmount,
    string[] AuthDataProblems,
    DeclarationSubmissionResponse[] Submissions);

// Amount — tylko dla danych autoryzujących; zapamiętywana dla firmy i roku zeznania (ADR-076 §4.1).
// ConfirmProduction — świadome potwierdzenie wysyłki do bramki PRODUKCJA.
public sealed record DeclarationSubmissionRequest(Guid OperationId, string Method, decimal? Amount, bool ConfirmProduction);

public sealed record DeclarationSignedRequest(string? FileName, string? ContentBase64, string RowVersion);

public sealed record DeclarationSubmissionCancelRequest(string RowVersion);

// Stabilizacja 2: zakończenie przerwanej wysyłki z wynikiem nieustalonym jako niewysłanej — Note: jak ustalono, że plik nie dotarł do MF.
public sealed record DeclarationSubmissionAbandonRequest(string RowVersion, string? Note);

// Plik metadanych InitUpload do podpisania poza programem (bez zmian bajt w bajt).
public sealed record DeclarationSubmissionFileResponse(string FileName, string ContentBase64);

public sealed record AuthorizationIncomeResponse(int Year, decimal Amount, string RowVersion);
