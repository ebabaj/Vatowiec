namespace Vatowiec.Core.Domain;

// ADR-089 §6: schemat MF wczytany przez administratora — oryginalny plik, skrót i źródło. Plik się nie zmienia; ten sam schemat jest w bazie raz.
public sealed class JpkSchemaFile
{
    private JpkSchemaFile() { }

    public JpkSchemaFile(string fileName, byte[] sha256, byte[] content, string? source, DateTimeOffset addedAtUtc, string addedBy) =>
        (FileName, Sha256, Content, Source, AddedAtUtc, AddedBy) = (fileName, sha256, content, source, addedAtUtc, addedBy);

    public int Id { get; private set; }
    public string FileName { get; private set; } = "";
    public byte[] Sha256 { get; private set; } = [];
    public byte[] Content { get; private set; } = [];
    public string? Source { get; private set; }
    public DateTimeOffset AddedAtUtc { get; private set; }
    public string AddedBy { get; private set; } = "";
}

// Własna definicja pliku JPK instalacji — szkic albo zatwierdzona. Treść (SharedContracts.JpkDefinition) w ContentJson; rodzaj pliku i okresy są
// powtórzone do wyszukiwania. ChangesJson — różnice wzoru od wzoru, z którego przeniesiono ustawienia.
public sealed class JpkDefinitionEntry
{
    public const string Draft = "Draft";
    public const string Approved = "Approved";

    private JpkDefinitionEntry() { }

    public JpkDefinitionEntry(string kind, int fromPeriod, int toPeriod, string name, string contentJson, string? basedOn, string? changesJson, int? replacesId, DateTimeOffset updatedAtUtc, string updatedBy)
    {
        (BasedOn, ChangesJson, ReplacesId) = (basedOn, changesJson, replacesId);
        Change(kind, fromPeriod, toPeriod, name, contentJson, updatedAtUtc, updatedBy);
    }

    public int Id { get; private set; }
    public string Status { get; private set; } = Draft;
    public string Kind { get; private set; } = "";
    public int FromPeriod { get; private set; }
    public int ToPeriod { get; private set; }
    public string Name { get; private set; } = "";
    public string ContentJson { get; private set; } = "";
    public string? BasedOn { get; private set; }
    public string? ChangesJson { get; private set; }
    // Zatwierdzona definicja, z której powstał szkic — zatwierdzenie szkicu ją zastępuje.
    public int? ReplacesId { get; private set; }
    // Skrót treści, według której próbny plik był poprawny. Zmiana treści wymaga nowej próby.
    public string? TestedHash { get; private set; }
    public DateTimeOffset UpdatedAtUtc { get; private set; }
    public string UpdatedBy { get; private set; } = "";
    public byte[] RowVersion { get; private set; } = [];
    public List<JpkDefinitionSchema> Schemas { get; private set; } = [];

    private void CheckDraft()
    {
        if (Status != Draft) throw new InvalidOperationException("Zatwierdzonej definicji pliku JPK nie zmienia się — poprawia się jej kopię.");
    }

    public void Change(string kind, int fromPeriod, int toPeriod, string name, string contentJson, DateTimeOffset updatedAtUtc, string updatedBy)
    {
        CheckDraft();
        (Kind, FromPeriod, ToPeriod, Name, ContentJson, UpdatedAtUtc, UpdatedBy) = (kind, fromPeriod, toPeriod, name, contentJson, updatedAtUtc, updatedBy);
    }

    public void Tested(string? hash) { CheckDraft(); TestedHash = hash; }

    public void Approve(DateTimeOffset updatedAtUtc, string updatedBy) => (Status, ReplacesId, UpdatedAtUtc, UpdatedBy) = (Approved, null, updatedAtUtc, updatedBy);
}

// Schematy definicji: Position 0 — wzór pliku, dalej schematy, do których się odwołuje.
public sealed class JpkDefinitionSchema
{
    public int DefinitionId { get; private set; }
    public int SchemaId { get; set; }
    public int Position { get; set; }
    public JpkSchemaFile? Schema { get; set; }
}

// Pole własne instalacji (ADR-089 §5). Miejsce, nazwa i rodzaj się nie zmieniają, bo używają ich definicje i zapisane wartości; zbędne pole się ukrywa.
public sealed class OwnFieldEntry
{
    private OwnFieldEntry() { }

    public OwnFieldEntry(string place, string name, string kind, DateTimeOffset updatedAtUtc) => (Place, Name, Kind, UpdatedAtUtc) = (place, name, kind, updatedAtUtc);

    public int Id { get; private set; }
    public string Place { get; private set; } = "";
    public string Name { get; private set; } = "";
    public string Kind { get; private set; } = "";
    public string Label { get; set; } = "";
    public string? OptionsJson { get; set; }
    public bool IsActive { get; set; } = true;
    public DateTimeOffset UpdatedAtUtc { get; set; }
    public byte[] RowVersion { get; private set; } = [];
}

// Niezmienna historia definicji i pól własnych: treść przed i po (null — nie było jej albo została usunięta).
public sealed class JpkDefinitionChange
{
    public const string Definition = "Definition";
    public const string OwnField = "OwnField";

    private JpkDefinitionChange() { }

    public JpkDefinitionChange(string recordType, int recordId, string operation, Guid actorId, Guid actorIssuerId, string actorName, DateTimeOffset occurredAtUtc, string? beforeJson, string? afterJson)
    {
        RecordType = recordType; RecordId = recordId; Operation = operation; ActorId = actorId; ActorIssuerId = actorIssuerId; ActorName = actorName; OccurredAtUtc = occurredAtUtc;
        BeforeJson = beforeJson; AfterJson = afterJson;
    }

    public long Id { get; private set; }
    public string RecordType { get; private set; } = "";
    public int RecordId { get; private set; }
    public string Operation { get; private set; } = "";
    public Guid ActorId { get; private set; }
    public Guid ActorIssuerId { get; private set; }
    public string ActorName { get; private set; } = "";
    public DateTimeOffset OccurredAtUtc { get; private set; }
    public string? BeforeJson { get; private set; }
    public string? AfterJson { get; private set; }
}
