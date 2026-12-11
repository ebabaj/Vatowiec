namespace Vatowiec.SharedContracts;

// ADR-051: import rejestru VAT z pliku JPK_V7M/V7K. Plik przesyłamy w Base64, żeby skrót
// SHA-256 liczony przez serwer dotyczył dokładnie bajtów pliku.
public sealed record VatImportRequest(string FileName, string ContentBase64, bool EnrichFromGus = false, Guid? OperationId = null);

public sealed record VatImportPreview(int Period, string FormCode, byte? Purpose, string? SystemName, int SaleRows, int PurchaseRows,
    int NewDocuments, int ExistingDocuments, int NewContractors, int GusCandidates, int ReplacedEntries,
    VatImportItem[] PreviousImports, string[] Warnings)
{
    // ADR-052 (JPK_FA): SaleRows — liczba faktur, ExistingDocuments — faktury już kompletne (pomijane).
    public int DocumentsToComplete { get; init; }
    public int Lines { get; init; }
    public int Addresses { get; init; }
    public DateOnly? DateFrom { get; init; }
    public DateOnly? DateTo { get; init; }
    public bool IsInvoiceFile => FormCode.StartsWith("JPK_FA", StringComparison.Ordinal);
}

public sealed record VatImportGusProgress(int Pending, int Done, int NotFound, int Failed, int Skipped, bool Running, string? StopReason, int Choice = 0);

// Kontrahent z importu, którego nie udało się uzupełnić z GUS albo który czeka na wybór podmiotu.
public sealed record VatImportProblem(int ContractorId, string Code, string Name, string? TaxId, string Status, string Message,
    RegistryCandidate[] Candidates);

public sealed record VatImportChoiceRequest(string Regon);

public sealed record VatImportItem(int Id, int Period, string FormCode, byte? Purpose, string? FileName, string? SystemName,
    DateTimeOffset ImportedAtUtc, string ActorName, int SaleRows, int PurchaseRows, int DocumentsCreated, int ContractorsCreated,
    bool EnrichFromGus, int? ReplacedByImportId, VatImportGusProgress Gus, int DocumentsCompleted = 0, DateOnly? DateFrom = null, DateOnly? DateTo = null)
{
    public bool IsInvoiceFile => FormCode.StartsWith("JPK_FA", StringComparison.Ordinal);
}

public sealed record VatRegisterEntryItem(int Id, string Register, int Period, int? ImportId, int? LineNumber,
    DateOnly? PaymentDueDate, DateOnly? PaidDate, VatRegisterAmountItem[] Amounts, string[] Markers)
{
    // ADR-069 §9: rejestr ze słownika, daty i sposób wyliczenia zapisane w wierszu.
    public int VatRegisterId { get; init; }
    public string? VatRegisterName { get; init; }
    public DateOnly? SaleDate { get; init; }
    public DateOnly? IssueDate { get; init; }
    public DateOnly? ReceivedDate { get; init; }
    public string EventKind { get; init; } = "Regular";
    public bool ExportToJpk { get; init; } = true;
    public string? ExclusionReason { get; init; }
    public decimal? DeductionPercent { get; init; }
    public short? ProportionYear { get; init; }
    public decimal? ProportionPercent { get; init; }
    public bool? ReduceNetAmount { get; init; }
    public decimal? ExchangeRate { get; init; }
    public DateTimeOffset? ManualChangedAtUtc { get; init; }
    public string? Notes { get; init; }
    public string RowVersion { get; init; } = "";
    public VatEntryBaseItem[] Bases { get; init; } = [];
    public VatEntryLineItem[] Lines { get; init; } = [];
    // Pozycje przypisane, których nie da się jednoznacznie dopasować do bieżącego dokumentu (§9 pkt 8).
    public int UnmatchedLines { get; init; }
    // §7.11: zwiększenie po zapłacie wskazuje wiersz zmniejszenia; §7.7: wartość nabycia i opis kalkulacji marży.
    public int? RelatedEntryId { get; init; }
    public decimal? MarginPurchaseValue { get; init; }
    public string? MarginNote { get; init; }
}

// Rodzaje zdarzenia wiersza ewidencji (§9 pkt 13) — etykiety dla ekranów.
public static class VatEntryEventKinds
{
    public const string Regular = "Regular", Correction = "Correction", BadDebt = "BadDebt", BadDebtPaid = "BadDebtPaid",
        DebtorCorr = "DebtorCorr", DebtorPaid = "DebtorPaid", Imported = "Imported";

    public static string Label(string? kind) => kind switch
    {
        Correction => "korekta",
        BadDebt => "ulga na złe długi",
        BadDebtPaid => "zapłata po uldze",
        DebtorCorr => "korekta niezapłaconego zakupu",
        DebtorPaid => "zapłata po korekcie",
        Imported => "z importu JPK",
        _ => "zwykły"
    };
}

public sealed record VatRegisterAmountItem(string Field, decimal Amount);

public static class VatRegisterText
{
    public static string Period(int period) => $"{period / 100:0000}-{period % 100:00}";

    public static string Register(string register) => register == "Purchase" ? "Zakup" : "Sprzedaż";

    public static string Purpose(byte? purpose) => purpose switch { 1 => "złożenie", 2 => "korekta", null => "", _ => $"cel {purpose}" };
}
