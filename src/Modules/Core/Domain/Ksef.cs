namespace Vatowiec.Core.Domain;

// ADR-055: skrzynka faktur z KSeF. Faktury pobiera wyłącznie usługa Operations (przyrostowo,
// według daty trwałego zapisu i punktu kontrolnego MF); dodanie do dokumentów jest osobnym krokiem.
public static class KsefEnvironments
{
    public const string Production = "Production", Demo = "Demo", Test = "Test";
    public static readonly string[] All = [Production, Demo, Test];
}

public sealed class KsefConfiguration
{
    public const int DefaultInterval = 60, MinInterval = 15, MaxInterval = 1440;
    public static readonly DateOnly DefaultDownloadFrom = new(2026, 2, 1);

    public int Id { get; private set; } = 1;
    public string Environment { get; set; } = KsefEnvironments.Production;
    // Token zaszyfrowany kluczem publicznym usługi Operations; API go nie odczyta.
    public byte[]? ProtectedToken { get; set; }
    public DateTimeOffset? TokenSavedAtUtc { get; set; }
    // ADR-099: certyfikat KSeF z kluczem prywatnym, zaszyfrowany jak token; gdy jest, program loguje się nim, a nie tokenem.
    public byte[]? ProtectedCertificate { get; set; }
    public string? CertificateName { get; set; }
    public DateTimeOffset? CertificateValidToUtc { get; set; }
    public DateTimeOffset? CertificateSavedAtUtc { get; set; }
    public bool CanLogIn => ProtectedToken is not null || ProtectedCertificate is not null;
    public int IntervalMinutes { get; set; } = DefaultInterval;
    public bool IsEnabled { get; set; }
    public DateOnly? DownloadFrom { get; set; } = DefaultDownloadFrom;
    public DateTimeOffset? SalesCheckpointUtc { get; set; }
    public DateTimeOffset? CostsCheckpointUtc { get; set; }
    public DateTimeOffset? NextRunAtUtc { get; set; }
    public byte[] RowVersion { get; private set; } = [];
}

public static class KsefDownloadTriggers
{
    public const string Schedule = "Schedule", Manual = "Manual";
}

public static class KsefDownloadStatus
{
    public const string Requested = "Requested", Running = "Running", Done = "Done", Failed = "Failed";
}

public sealed class KsefDownload
{
    public int Id { get; private set; }
    public string Trigger { get; set; } = KsefDownloadTriggers.Schedule;
    public string Status { get; set; } = KsefDownloadStatus.Requested;
    public DateTimeOffset RequestedAtUtc { get; set; }
    public DateTimeOffset? StartedAtUtc { get; set; }
    public DateTimeOffset? FinishedAtUtc { get; set; }
    public int? SalesCount { get; set; }
    public int? CostsCount { get; set; }
    public string? ErrorCode { get; set; }
    public string? ErrorText { get; set; }
    public Guid? ActorId { get; set; }
    public Guid? ActorIssuerId { get; set; }
    public string? ActorName { get; set; }
}

public static class KsefRoles
{
    // Seller = firma jest sprzedawcą (Subject1, sprzedaż); Buyer = firma jest nabywcą (Subject2, koszt).
    public const string Seller = "Seller", Buyer = "Buyer";
}

// Baza System: klucz publiczny usługi Operations (API szyfruje nim tokeny, których samo nie odczyta).
public sealed class ServiceKey
{
    public const string KsefToken = "KsefToken";
    public string Purpose { get; set; } = KsefToken;
    public byte[] PublicKey { get; set; } = [];
    public string KeyId { get; set; } = "";
    public DateTimeOffset CreatedAtUtc { get; set; }
}

// Baza System: kiedy usługa Operations ma zajrzeć do firmy (prawdą są ustawienia w bazie firmy).
// API ustawia termin przy zapisie ustawień i „Pobierz teraz”, Operations — po każdym pobraniu.
public sealed class KsefSchedule
{
    public Guid CompanyId { get; set; }
    public DateTimeOffset? NextRunAtUtc { get; set; }
}

public sealed class KsefInvoice
{
    public int Id { get; private set; }
    public string KsefNumber { get; set; } = "";
    public string Role { get; set; } = KsefRoles.Buyer;
    public byte[]? Content { get; set; }
    public string? InvoiceHash { get; set; }
    // Czy plik ma skrót podany przez KSeF (sprawdzane przy pobraniu); null — KSeF skrótu nie podał.
    public bool? HashMatches { get; set; }
    public string? InvoiceNumber { get; set; }
    public string? InvoiceType { get; set; }
    public string? FormCode { get; set; }
    public DateOnly? IssueDate { get; set; }
    public DateTimeOffset? AcquisitionAtUtc { get; set; }
    public DateTimeOffset? PermanentStorageAtUtc { get; set; }
    public string? SellerNip { get; set; }
    public string? SellerName { get; set; }
    public string? BuyerIdType { get; set; }
    public string? BuyerId { get; set; }
    public string? BuyerName { get; set; }
    public decimal? NetAmount { get; set; }
    public decimal? VatAmount { get; set; }
    public decimal? GrossAmount { get; set; }
    public string? Currency { get; set; }
    public bool? IsSelfInvoicing { get; set; }
    public bool? HasAttachment { get; set; }
    public int DownloadId { get; set; }
    public int? DocumentId { get; set; }
}
