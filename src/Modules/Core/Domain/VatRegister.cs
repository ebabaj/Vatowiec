namespace Vatowiec.Core.Domain;

// ADR-051: rejestr VAT jako oddzielna tabela powiązana z dokumentem. Jeden dokument może
// mieć kilka wierszy rejestru (sprzedaż i zakup, różne okresy). Kwoty i oznaczenia są
// zapisane kodami pól JPK (K_19, GTU_13, TP…), bo nowe wersje schematu dodają pola.

public static class VatRegisterKind
{
    public const string Sale = "Sale", Purchase = "Purchase";
}

public static class VatRegisterGusStatus
{
    // Choice: GUS zwrócił kilka podmiotów i porównanie nazw nie rozstrzygnęło — wybiera użytkownik.
    public const string Pending = "Pending", Done = "Done", NotFound = "NotFound", Failed = "Failed", Skipped = "Skipped", Choice = "Choice";
}

// Historia importów pliku JPK. Ponowny import okresu oznacza poprzedni jako zastąpiony
// i usuwa jego wiersze rejestru; sam zapis importu zostaje.
public sealed class VatRegisterImport : ITrackedEntity
{
    public int Id { get; private set; }
    public int Period { get; set; }
    public string FormCode { get; set; } = "";
    public string? FormVariant { get; set; }
    public byte? Purpose { get; set; }
    public string? FileName { get; set; }
    public string FileHash { get; set; } = "";
    public string? SystemName { get; set; }
    public DateTimeOffset? FileCreatedAt { get; set; }
    public Guid ActorId { get; set; }
    public Guid ActorIssuerId { get; set; }
    public string ActorName { get; set; } = "";
    public int SaleRows { get; set; }
    public int PurchaseRows { get; set; }
    public int DocumentsCreated { get; set; }
    public int ContractorsCreated { get; set; }
    // ADR-052: import JPK_FA — okres pliku (DataOd–DataDo) i dokumenty uzupełnione pozycjami.
    public DateOnly? DateFrom { get; set; }
    public DateOnly? DateTo { get; set; }
    public int DocumentsCompleted { get; set; }
    public bool EnrichFromGus { get; set; }
    public int? ReplacedByImportId { get; set; }
    public DateTimeOffset CreatedAtUtc { get; private set; }
    public DateTimeOffset UpdatedAtUtc { get; private set; }
    public byte[] RowVersion { get; private set; } = [];
}

public sealed class VatRegisterEntry : ITrackedEntity
{
    public int Id { get; private set; }
    public int DocumentId { get; set; }
    public string Register { get; set; } = VatRegisterKind.Sale;
    public int Period { get; set; }
    public int? ImportId { get; set; }
    public int? LineNumber { get; set; }
    public DateOnly? PaymentDueDate { get; set; }
    public DateOnly? PaidDate { get; set; }
    public DateTimeOffset CreatedAtUtc { get; private set; }
    public DateTimeOffset UpdatedAtUtc { get; private set; }
    public byte[] RowVersion { get; private set; } = [];
}

public sealed class VatRegisterAmount
{
    public int Id { get; private set; }
    public int EntryId { get; set; }
    public string Field { get; set; } = "";
    public decimal Amount { get; set; }
}

public sealed class VatRegisterMarker
{
    public int Id { get; private set; }
    public int EntryId { get; set; }
    public string Code { get; set; } = "";
}

// Kontrahenci założeni przez import; kolejka uzupełniania adresu z GUS (ADR-051 pkt 3.6).
public sealed class VatRegisterImportContractor
{
    public int Id { get; private set; }
    public int ImportId { get; set; }
    public int ContractorId { get; set; }
    public string GusStatus { get; set; } = VatRegisterGusStatus.Skipped;
    public DateTimeOffset? CheckedAtUtc { get; set; }
    public byte[] RowVersion { get; private set; } = [];
}
