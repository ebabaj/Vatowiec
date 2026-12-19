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

// ADR-069 §9 pkt 13: rodzaj zdarzenia wiersza ewidencji.
public static class VatEntryEventKind
{
    public const string Regular = "Regular", Correction = "Correction", BadDebt = "BadDebt", BadDebtPaid = "BadDebtPaid",
        DebtorCorr = "DebtorCorr", DebtorPaid = "DebtorPaid", Imported = "Imported";
    public static readonly string[] All = [Regular, Correction, BadDebt, BadDebtPaid, DebtorCorr, DebtorPaid, Imported];
}

// ADR-069 §9 pkt 13: przyczyna wyłączenia wiersza z pliku JPK.
public static class VatEntryExclusion
{
    // Archive — wiersz historii z okresu sprzed JPK_V7 (ADR-080 §9 pkt 4): tylko do wglądu, kwoty według stawek bez pól JPK.
    public const string NoDeduction = "NoDeduction", OutsideJpk = "OutsideJpk", Manual = "Manual", Archive = "Archive";
    public static readonly string[] All = [NoDeduction, OutsideJpk, Manual, Archive];
}

// ADR-069 §4: rejestr VAT — otwarty słownik firmy. Zachowanie programu (procent odliczenia, środki trwałe,
// proporcja, netto przy odliczeniu częściowym, zakupy do marży) ustawia rejestr; wiersz ewidencji zapisuje
// wyliczone kwoty i sposób wyliczenia, więc zmiana rejestru nie zmienia zapisanych wierszy.
public sealed class VatRegister : ITrackedEntity
{
    public const int SaleId = 1, PurchaseId = 2, CarId = 3, NoDeductionId = 4;

    public int Id { get; private set; }
    public string Code { get; set; } = "";
    public string? Name { get; set; }
    public string Kind { get; set; } = VatRegisterKind.Sale;
    public decimal? DeductionPercent { get; set; }
    public bool FixedAssets { get; set; }
    public bool ApplyProportion { get; set; }
    public bool ReduceNetAmount { get; set; } = true;
    public bool MarginPurchases { get; set; }
    public bool IsActive { get; set; } = true;
    public DateTimeOffset CreatedAtUtc { get; private set; }
    public DateTimeOffset UpdatedAtUtc { get; private set; }
    public byte[] RowVersion { get; private set; } = [];
}

// ADR-069 §6.2: współczynnik z art. 90 na rok — wpisywany ręcznie (wstępny i ostateczny).
public sealed class VatDeductionProportion : ITrackedEntity
{
    public int Id { get; private set; }
    public short Year { get; set; }
    public decimal? PreliminaryPercent { get; set; }
    public decimal? FinalPercent { get; set; }
    public string? Notes { get; set; }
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
    // ADR-069 §9: rejestr VAT wiersza i sposób wyliczenia zapisany przy wpisie (pkt 2, 3, 13, 14).
    public int VatRegisterId { get; set; }
    public DateOnly? SaleDate { get; set; }
    public DateOnly? IssueDate { get; set; }
    public DateOnly? ReceivedDate { get; set; }
    public string EventKind { get; set; } = VatEntryEventKind.Regular;
    public int? RelatedEntryId { get; set; }
    public bool ExportToJpk { get; set; } = true;
    public string? ExclusionReason { get; set; }
    public decimal? DeductionPercent { get; set; }
    public short? ProportionYear { get; set; }
    public decimal? ProportionPercent { get; set; }
    public bool? ReduceNetAmount { get; set; }
    public decimal? ExchangeRate { get; set; }
    public string? KsefMarker { get; set; }
    public DateTimeOffset? ManualChangedAtUtc { get; set; }
    public decimal? MarginPurchaseValue { get; set; }
    public string? MarginNote { get; set; }
    public string? Notes { get; set; }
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

// ADR-069 §9 pkt 8: pozycje dokumentu tworzące wiersz ewidencji — kopia pozycji z chwili wpisu, bez FK do
// doc.DocumentLines (zapis dokumentu tworzy pozycje od nowa). Dopasowanie po LineUid, LineNumber, Ordinal.
public sealed class VatRegisterEntryLine
{
    public int Id { get; private set; }
    public int EntryId { get; set; }
    public int? LineNumber { get; set; }
    public int Ordinal { get; set; }
    public string? LineUid { get; set; }
    public string? Name { get; set; }
    public decimal? NetAmount { get; set; }
    public decimal? VatAmount { get; set; }
    public int? VatCategoryId { get; set; }
    public int? VatRateId { get; set; }
    public bool IsBeforeCorrection { get; set; }
    public decimal? ExchangeRate { get; set; }
    public string? ExchangeRateSource { get; set; }
    public decimal? NetAmountPln { get; set; }
    public decimal? VatAmountPln { get; set; }
}

public static class VatEntryRateSource
{
    public const string Line = "Line", Document = "Document", Manual = "Manual";
}

// ADR-069 §7.1, §9 pkt 13: objęta część stopki (grupa kategoria + stawka) w walucie dokumentu, przed
// ograniczeniem odliczenia. Brak wpisów = „nie ustalono” (np. wiersz z importu).
public sealed class VatRegisterEntryBase
{
    public int Id { get; private set; }
    public int EntryId { get; set; }
    public int VatCategoryId { get; set; }
    public int? VatRateId { get; set; }
    public decimal NetAmount { get; set; }
    public decimal VatAmount { get; set; }
}

// ADR-069 §7.7, §9 pkt 14: dokumenty zakupu, z których pochodzi wartość nabycia marży (opcjonalnie).
public sealed class VatRegisterEntryMarginSource
{
    public int Id { get; private set; }
    public int EntryId { get; set; }
    public int DocumentId { get; set; }
    public decimal? Amount { get; set; }
}

// ADR-069 §7.1, §9 pkt 16: decyzja „rozpatrzono w całości” dla dokumentu i strony.
public sealed class VatRegisterCoverage : ITrackedEntity
{
    public int Id { get; private set; }
    public int DocumentId { get; set; }
    public string Register { get; set; } = VatRegisterKind.Sale;
    public string? Note { get; set; }
    public DateTimeOffset CreatedAtUtc { get; private set; }
    public DateTimeOffset UpdatedAtUtc { get; private set; }
    public byte[] RowVersion { get; private set; } = [];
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
