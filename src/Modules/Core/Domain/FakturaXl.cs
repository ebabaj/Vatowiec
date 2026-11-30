namespace Vatowiec.Core.Domain;

// ADR-053: integracja z API programu FakturaXL — pobieranie dokumentów miesiąca i dodawanie
// faktur z KSeF do kosztów. Token API jest per firma, zaszyfrowany jak klucz DataPort.
public sealed class FakturaXlConfiguration
{
    public int SingletonKey { get; private set; } = 1;
    public string? ProtectedApiToken { get; private set; }
    public byte[] RowVersion { get; private set; } = [];
    public void SetToken(string? protectedToken) => ProtectedApiToken = protectedToken;
}

public static class FakturaXlFetchStatus
{
    public const string Running = "Running", Ready = "Ready", Failed = "Failed", Saved = "Saved";
}

// Zadanie pobrania miesiąca: pobieranie trwa w tle (limity API), pobrane dokumenty czekają
// w poczekalni (FakturaXlFetchDocument) na podgląd i zapis.
public sealed class FakturaXlFetch : ITrackedEntity
{
    public Guid Id { get; set; }
    public int Period { get; set; }
    public bool IncludeReceipts { get; set; }
    public string Status { get; set; } = FakturaXlFetchStatus.Running;
    public int Total { get; set; }
    public int Done { get; set; }
    public string? Error { get; set; }
    public Guid ActorId { get; set; }
    public Guid ActorIssuerId { get; set; }
    public string ActorName { get; set; } = "";
    public int? ImportId { get; set; }
    public DateTimeOffset CreatedAtUtc { get; private set; }
    public DateTimeOffset UpdatedAtUtc { get; private set; }
    public byte[] RowVersion { get; private set; } = [];
}

public sealed class FakturaXlFetchDocument
{
    public int Id { get; private set; }
    public Guid FetchId { get; set; }
    public long ExternalId { get; set; }
    public bool IsCost { get; set; }
    public string ContentXml { get; set; } = "";
    public string ContentHash { get; set; } = "";
}

// Dokument Vatowca pobrany z FakturaXL: id dokumentu FakturaXL i skrót pobranej treści
// (ponowne pobranie nadpisuje dokument zmieniony w FakturaXL, jeśli nikt go nie edytował).
public sealed class FakturaXlDocumentLink : ITrackedEntity
{
    public int Id { get; private set; }
    public int DocumentId { get; set; }
    public long ExternalId { get; set; }
    public bool IsCost { get; set; }
    public string ContentHash { get; set; } = "";
    public int? ImportId { get; set; }
    public DateTimeOffset CreatedAtUtc { get; private set; }
    public DateTimeOffset UpdatedAtUtc { get; private set; }
    public byte[] RowVersion { get; private set; } = [];
}
