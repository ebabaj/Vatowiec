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
    DateTimeOffset? GatewayCheckedAtUtc = null);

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
public sealed record DeclarationFieldRequest(string Field, string? Value, string? Seen);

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
}

// Pola edytowalne w komórkach tabeli deklaracji.
public static class DeclarationFields
{
    public const string Status = "Status", ReferenceNumber = "ReferenceNumber", SentAt = "SentAtUtc", UpoReceiptDate = "UpoReceiptDate",
        UpoReferenceNumber = "UpoReferenceNumber", UpoDocumentHash = "UpoDocumentHash", UpoTaxOfficeCode = "UpoTaxOfficeCode",
        DocumentNumber = "DocumentNumber", Notes = "Notes", FilePath = "FilePath", ComputerName = "ComputerName";
    public static readonly string[] All = [Status, ReferenceNumber, SentAt, UpoReceiptDate, UpoReferenceNumber, UpoDocumentHash,
        UpoTaxOfficeCode, DocumentNumber, Notes, FilePath, ComputerName];
}
