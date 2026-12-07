namespace Vatowiec.Core.Domain;

// ADR-068: kopia komunikatów Latarni KSeF (MF) w bazie systemowej — dane publiczne, wspólne dla wszystkich firm.
// Zapisuje wyłącznie usługa Operations; komunikat identyfikuje `id` MF, nowsza wersja zastępuje treść.
public sealed class KsefLighthouseMessage
{
    public string MessageId { get; set; } = "";
    public int EventId { get; set; }
    public string Category { get; set; } = "";
    public string Type { get; set; } = "";
    public string Title { get; set; } = "";
    public string Text { get; set; } = "";
    public DateTimeOffset StartUtc { get; set; }
    public DateTimeOffset? EndUtc { get; set; }
    public DateTimeOffset PublishedUtc { get; set; }
    public int Version { get; set; }
    public DateTimeOffset FetchedAtUtc { get; set; }
}

// Jeden wiersz (Id = 1): stan pobierania i ostatni status `/status`.
public sealed class KsefLighthouseSync
{
    public const int SingletonId = 1;
    public int Id { get; set; } = SingletonId;
    public string? Environment { get; set; }
    public string? Status { get; set; }
    public DateTimeOffset? LastAttemptUtc { get; set; }
    public DateTimeOffset? LastSuccessUtc { get; set; }
    public string? ErrorText { get; set; }
}
