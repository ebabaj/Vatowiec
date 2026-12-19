namespace Vatowiec.SharedContracts;

// ADR-089 §3: Ustawienia instalacji → Pliki JPK. Treść definicji — JpkDefinition, uwagi — JpkDefinitionValidator.
public static class JpkDefinitionStatuses
{
    public const string BuiltIn = "BuiltIn";
    public const string Draft = "Draft";
    public const string Approved = "Approved";
    public static string Label(string? x) => x switch { BuiltIn => "wzór programu", Draft => "szkic", Approved => "obowiązuje", _ => x ?? "" };
}

// Id — definicja instalacji, null — programu. IsReplaced — w swoich miesiącach ma pierwszeństwo inna definicja.
public sealed record JpkDefinitionSummary(int? Id, string SystemCode, string SchemaVersion, string Name, int FromPeriod, int ToPeriod, string[] Modes, string Status, bool IsReplaced,
    DateTimeOffset? UpdatedAtUtc = null, string? UpdatedBy = null, int? ReplacesId = null)
{
    public string Periods => $"od {Month(FromPeriod)}" + (ToPeriod == JpkDefinition.NoEnd ? "" : $" do {Month(ToPeriod)}");
    private static string Month(int x) => TablePeriods.ValidMonth(x) ? ClosedPeriodAreas.Month(x) : "…";
}

public sealed record JpkSchemaFileInfo(string FileName, string Sha256, string? Source, DateTimeOffset? AddedAtUtc, string? AddedBy, bool IsMain);

// Changes — różnice wzoru od wzoru, z którego przeniesiono ustawienia (BasedOn). IsTested — próbny plik według tej treści był poprawny.
public sealed record JpkDefinitionDetails(JpkDefinitionSummary Summary, JpkDefinition Definition, JpkSchemaInfo Schema, string? BasedOn, JpkSchemaChange[] Changes, JpkDefinitionProblem[] Problems,
    JpkSchemaFileInfo[] Files, bool IsTested, string? RowVersion);

public sealed record JpkDefinitionsResponse(JpkDefinitionSummary[] Definitions, OwnFieldItem[] OwnFields);

public sealed record JpkSchemaUpload(string FileName, string ContentBase64);

// Nowy szkic. Schema — wczytany wzór (null — wzór z definicji źródłowej), Others — schematy, do których się odwołuje, Source — skąd pobrano.
// SourceId albo SourceCode — definicja instalacji albo programu, z której przenieść ustawienia; bez nich — od zera.
public sealed record JpkDefinitionCreateRequest(JpkSchemaUpload? Schema, JpkSchemaUpload[]? Others, string? Source, int? SourceId, string? SourceCode);
public sealed record JpkDefinitionWriteRequest(JpkDefinition Definition, string RowVersion);
public sealed record JpkDefinitionVersionRequest(string RowVersion);
public sealed record JpkDefinitionImportRequest(string ContentBase64);
public sealed record JpkDefinitionFile(string FileName, string ContentBase64);

// Próbny plik na danych firmy. Differences — różnice od pliku według definicji obowiązującej dziś w tym okresie (Compared — jej nazwa).
public sealed record JpkDefinitionTrialRequest(Guid CompanyId, JpkLedgerRequest? Ledger, JpkVatFileRequest? Vat, string RowVersion);
public sealed record JpkDefinitionTrial(bool IsValid, string[] Problems, JpkLedgerRemark[] Remarks, int Rows, string? FileName, string? ContentBase64, string? Compared, JpkLedgerChange[] Differences,
    int DifferenceCount, string RowVersion);

// Pole własne w ustawieniach instalacji.
public sealed record OwnFieldItem(int Id, OwnField Field, bool IsActive, string RowVersion);
public sealed record OwnFieldWriteRequest(OwnField Field, bool IsActive, string? RowVersion);

// Definicja zapisana do pliku — do przeniesienia na inną instalację.
public sealed record JpkDefinitionExport(string Format, JpkDefinition Definition, JpkSchemaUpload Schema, JpkSchemaUpload[] Others, string? Source, OwnField[] OwnFields)
{
    public const string Version = "VATowiec definicja JPK 1";
}
