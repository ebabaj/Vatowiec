namespace Vatowiec.Core.Domain;

// ADR-072: status wytworzonej deklaracji. Do czasu wysyłki z Vatowca zmienia go użytkownik (decyzja właściciela 2026-12-11).
public static class DeclarationStatus
{
    public const string Created = "Created", Sent = "Sent", Processing = "Processing", Accepted = "Accepted", Rejected = "Rejected";
    public static readonly string[] All = [Created, Sent, Processing, Accepted, Rejected];
    // Wysłanej deklaracji nie usuwa się ani nie podmienia jej pliku.
    public static bool IsSent(string status) => status != Created;
}

// ADR-072: plik deklaracji w magazynie plików (ADR-073).
public static class DeclarationFileKind
{
    public const string Xml = "Xml", UpoXml = "UpoXml", UpoPdf = "UpoPdf";
    public static readonly string[] All = [Xml, UpoXml, UpoPdf];
}

// ADR-072: tax.Declarations — jeden wiersz = jeden wytworzony plik deklaracji (złożenie albo korekta).
// Treść plików jest w rocznej bazie plików (ADR-073); tu tylko skróty SHA-256 i rok bazy plików.
public sealed class Declaration : ITrackedEntity
{
    public int Id { get; private set; }
    public string FormCode { get; set; } = "";
    public string? FormVariant { get; set; }
    public int? Period { get; set; }
    // ADR-088 §8: okres plików księgi, ewidencji przychodów i środków trwałych (Period — miesiąc końca okresu), plik na żądanie urzędu i znak sprawy.
    public DateOnly? PeriodFrom { get; set; }
    public DateOnly? PeriodTo { get; set; }
    public bool IsOnDemand { get; set; }
    public string? CaseNumber { get; set; }
    public byte? Purpose { get; set; }
    public string? DocumentNumber { get; set; }
    public string? TaxId { get; set; }
    public string? TaxOfficeCode { get; set; }
    public string? SystemName { get; set; }
    // Plik wytworzony poza Vatowcem i dopisany do tabeli (ADR-072 §2.4).
    public bool IsExternal { get; set; }
    public string? FileName { get; set; }
    public string? FilePath { get; set; }
    public string? ComputerName { get; set; }
    public byte[]? FileSha256 { get; set; }
    public long? FileSize { get; set; }
    public short? FileStoreYear { get; set; }
    public DateTimeOffset? FileCreatedAt { get; set; }
    public Guid ActorId { get; set; }
    public Guid ActorIssuerId { get; set; }
    public string ActorName { get; set; } = "";
    public string Status { get; set; } = DeclarationStatus.Created;
    public DateTimeOffset? StatusChangedAtUtc { get; set; }
    public string? ReferenceNumber { get; set; }
    public DateTimeOffset? SentAtUtc { get; set; }
    public int? GatewayStatusCode { get; set; }
    public string? GatewayStatusText { get; set; }
    public DateTimeOffset? GatewayCheckedAtUtc { get; set; } // ADR-074: ostatnie zapytanie o status w bramce JPK
    // ADR-076: środowisko bramki numeru referencyjnego (wysyłka z Vatowca). Null — jak w ADR-074: JpkGateway:Environment usługi.
    public string? GatewayEnvironment { get; set; }
    public DateTimeOffset? UpoReceivedAtUtc { get; set; }
    public DateTimeOffset? UpoReceiptDate { get; set; }
    public string? UpoReferenceNumber { get; set; }
    public string? UpoDocumentHash { get; set; }
    public string? UpoTaxOfficeCode { get; set; }
    public string? UpoFileName { get; set; }
    public byte[]? UpoSha256 { get; set; }
    // UPO XML pobrane z bramki MF (ADR-074), a nie dołączone ręcznie — dowód, którego nie zmienia się ani nie odłącza.
    public bool UpoFromGateway { get; set; }
    public string? UpoPdfFileName { get; set; }
    public byte[]? UpoPdfSha256 { get; set; }
    public decimal? TaxDue { get; set; }
    public decimal? Surplus { get; set; }
    public decimal? CarryForward { get; set; }
    public decimal? PreviousSurplus { get; set; }
    // ADR-075 §7: korekta wskazuje deklarację (plik), którą koryguje — rewizje z odsyłaczem do poprzedniej.
    public int? CorrectsDeclarationId { get; set; }
    public string? Notes { get; set; }
    public DateTimeOffset CreatedAtUtc { get; private set; }
    public DateTimeOffset UpdatedAtUtc { get; private set; }
    public byte[] RowVersion { get; private set; } = [];
}

// ADR-075 §8 (ADR-069 §8): wiersze ewidencji, które weszły do wytworzonego pliku JPK — z Lp. pliku i użytym oznaczeniem KSeF
// (utrwalanym w wierszu ewidencji, gdy deklaracja dostanie UPO). Bez FK do wiersza ewidencji: plik jest zamrożony, wiersz może się zmienić.
public sealed class DeclarationEntry
{
    public int Id { get; private set; }
    public int DeclarationId { get; set; }
    public int EntryId { get; set; }
    public string Register { get; set; } = VatRegisterKind.Sale;
    public int LineNumber { get; set; }
    public string? KsefMarker { get; set; }
}

// ADR-073: core.FileStores — katalog rocznych baz plików firmy. Wiersz dopisuje usługa Operations po założeniu bazy.
public sealed class FileStore : ITrackedEntity
{
    public const string Active = "Active", Deleted = "Deleted";

    private FileStore() { }

    public FileStore(short year, string databaseName, Guid operationId)
    {
        Year = year;
        DatabaseName = EntityText.Required(databaseName, 128, nameof(databaseName));
        OperationId = EntityText.Id(operationId, nameof(operationId));
        State = Active;
    }

    public short Year { get; private set; }
    public string DatabaseName { get; private set; } = "";
    public Guid OperationId { get; private set; }
    public string State { get; private set; } = Active;
    public DateTimeOffset? DeletedAtUtc { get; private set; }
    public string? DeletedByName { get; private set; }
    public DateTimeOffset CreatedAtUtc { get; private set; }
    public DateTimeOffset UpdatedAtUtc { get; private set; }
    public byte[] RowVersion { get; private set; } = [];
}

// ADR-076: wysyłka deklaracji przez bramkę JPK MF. Środowisko bramki zapamiętane przy wysyłce — numer referencyjny
// z TEST nie jest sprawdzany w PRODUKCJI i odwrotnie.
public static class JpkGatewayEnvironment
{
    public const string Production = "Production", Test = "Test";
    public static readonly string[] All = [Production, Test];
}

public static class JpkDocumentTypes
{
    public const string Standard = "JPK", OnDemand = "JPKAH";
    public static readonly string[] All = [Standard, OnDemand];
}

public static class DeclarationSubmissionMethod
{
    // Dane autoryzujące (osoba fizyczna: NIP/PESEL, imię, nazwisko, data urodzenia, kwota przychodu sprzed 2 lat).
    public const string AuthData = "AuthData";
    // Plik metadanych podpisany poza programem (profil zaufany albo podpis kwalifikowany).
    public const string Signature = "Signature";
    public static readonly string[] All = [AuthData, Signature];
}

public static class DeclarationSubmissionStatus
{
    public const string ToSign = "ToSign", Ready = "Ready", Sending = "Sending", Sent = "Sent", Failed = "Failed", Cancelled = "Cancelled";
    public static readonly string[] All = [ToSign, Ready, Sending, Sent, Failed, Cancelled];
    // Wysyłka w toku — druga wysyłka tej samej deklaracji jest wtedy zablokowana.
    public static bool IsActive(string status) => status is ToSign or Ready or Sending;
}

// ADR-076: tax.DeclarationSubmissions — jedna próba wysyłki deklaracji. Paczkę (zaszyfrowane części i plik metadanych
// InitUpload) przygotowuje API; wysyła wyłącznie usługa Operations. Klucz AES nie jest nigdzie zapisany.
public sealed class DeclarationSubmission : ITrackedEntity
{
    public int Id { get; private set; }
    public int DeclarationId { get; set; }
    public string Environment { get; set; } = JpkGatewayEnvironment.Test;
    public string Method { get; set; } = DeclarationSubmissionMethod.Signature;
    public string Status { get; set; } = DeclarationSubmissionStatus.ToSign;
    // Typ dokumentu w bramce: JPK albo JPKAH (plik na żądanie urzędu — ADR-088 §3).
    public string DocumentType { get; set; } = JpkDocumentTypes.Standard;
    public byte[] InitUpload { get; set; } = [];
    public byte[]? SignedInitUpload { get; set; }
    public string? SignerName { get; set; }
    public string? SignatureForm { get; set; }
    public bool? SignatureVerified { get; set; }
    public DateTimeOffset? SignedAtUtc { get; set; }
    public short? AuthorizationYear { get; set; }
    public string DocumentFileName { get; set; } = "";
    public int PartCount { get; set; }
    public string? ReferenceNumber { get; set; }
    public string? BlobNames { get; set; }
    public DateTimeOffset? SessionExpiresAtUtc { get; set; }
    public int? GatewayStatusCode { get; set; }
    public string? GatewayStatusText { get; set; }
    public DateTimeOffset? GatewayCheckedAtUtc { get; set; }
    public string? Error { get; set; }
    public int Attempts { get; set; }
    public DateTimeOffset? NextAttemptAtUtc { get; set; }
    public DateTimeOffset? SentAtUtc { get; set; }
    public Guid ActorId { get; set; }
    public Guid ActorIssuerId { get; set; }
    public string ActorName { get; set; } = "";
    public DateTimeOffset CreatedAtUtc { get; private set; }
    public DateTimeOffset UpdatedAtUtc { get; private set; }
    public byte[] RowVersion { get; private set; } = [];
}

// ADR-076: zaszyfrowana część paczki (AES-256-CBC) — do wysłania metodą Put Blob; usuwana po wysłaniu albo anulowaniu.
public sealed class DeclarationSubmissionPart
{
    public int Id { get; private set; }
    public int SubmissionId { get; set; }
    public int OrdinalNumber { get; set; }
    public string FileName { get; set; } = "";
    public string Md5Base64 { get; set; } = "";
    public byte[] Content { get; set; } = [];
}

// ADR-076 §4.1: kwota przychodu do danych autoryzujących — dla firmy i roku zeznania, bez szyfrowania (decyzja właściciela).
public sealed class AuthorizationIncome : ITrackedEntity
{
    public int Id { get; private set; }
    public short Year { get; set; }
    public decimal Amount { get; set; }
    public DateTimeOffset CreatedAtUtc { get; private set; }
    public DateTimeOffset UpdatedAtUtc { get; private set; }
    public byte[] RowVersion { get; private set; } = [];
}

// ADR-096 §3 pkt 2: decyzja użytkownika przy dokumencie — czy wykazać go w danej części informacji VAT-UE (Part: Supply, Acquisition, Service).
public sealed class EuSummaryDecisionRow : ITrackedEntity
{
    public int Id { get; private set; }
    public int DocumentId { get; set; }
    public string Part { get; set; } = "";
    public bool IsIncluded { get; set; }
    public string? Reason { get; set; }
    public DateTimeOffset CreatedAtUtc { get; private set; }
    public DateTimeOffset UpdatedAtUtc { get; private set; }
    public byte[] RowVersion { get; private set; } = [];
}
