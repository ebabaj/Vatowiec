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
    public DateTimeOffset? UpoReceivedAtUtc { get; set; }
    public DateTimeOffset? UpoReceiptDate { get; set; }
    public string? UpoReferenceNumber { get; set; }
    public string? UpoDocumentHash { get; set; }
    public string? UpoTaxOfficeCode { get; set; }
    public string? UpoFileName { get; set; }
    public byte[]? UpoSha256 { get; set; }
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
