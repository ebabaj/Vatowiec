namespace Vatowiec.SharedContracts;

// ADR-080 §4.3: słownik starego programu i jego odpowiednik w Vatowcu. Program proponuje, użytkownik zatwierdza.
public static class LegacyMappingKinds
{
    public const string DocumentKind = "DocumentKind";
    public const string Category = "AccountingCategory";
    public const string Vat = "Vat";
    public const string Country = "Country";
    public static readonly string[] All = [DocumentKind, Category, Vat, Country];
    public static string Label(string? x) => x switch { DocumentKind => "Rodzaj dokumentu", Category => "Kategoria księgi", Vat => "Kwoty VAT", Country => "Kraj kontrahenta", _ => x ?? "" };
}

// Odpowiednik. Pola zależą od rodzaju: rodzaj dokumentu (DocumentKindId albo NewSymbol — nowy rodzaj), kategoria (AccountingCategoryId; brak — kwoty nie
// wchodzą do księgi ani ewidencji przychodów), VAT (kategoria, stawka, rejestr; brak rejestru — poza ewidencją VAT), kraj.
public sealed record LegacyTarget(int? DocumentKindId = null, string? NewSymbol = null, int? AccountingCategoryId = null,
    int? VatCategoryId = null, int? VatRateId = null, int? VatRegisterId = null, string? CountryCode = null);

// Uses — ile rekordów starego programu używa tej pozycji. Target — zatwierdzony odpowiednik, Proposal — propozycja programu.
public sealed record LegacyMappingRow(string Kind, string Key, string Source, string Description, int Uses, int? FirstYear, int? LastYear,
    LegacyTarget? Target, LegacyTarget? Proposal, string? Remark, string? RowVersion)
{
    public bool IsApproved => Target is not null;
}

public sealed record LegacyOption(int Id, string Text);

public sealed record LegacyMappingView(LegacyMappingRow[] Rows, LegacyOption[] DocumentKinds, LegacyOption[] Categories, LegacyOption[] VatCategories,
    LegacyOption[] VatRates, LegacyOption[] VatRegisters);

public sealed record LegacyMappingWrite(string Kind, string Key, LegacyTarget Target, string? RowVersion);

public static class LegacyContractorStates
{
    public const string Moved = "Moved";
    public const string Changed = "Changed";
    public const string Ready = "Ready";
    public const string Decision = "Decision";
    public const string Waiting = "Waiting";
    public static string Label(string? x) => x switch
    {
        Moved => "przeniesiony",
        Changed => "zmieniony w starym programie",
        Ready => "gotowy",
        Decision => "do decyzji",
        Waiting => "czeka",
        _ => x ?? ""
    };
}

public static class LegacyContractorActions
{
    public const string Create = "Create";
    public const string Link = "Link";
    public const string SameAs = "SameAs";
    public const string Own = "Own";
}

// Decyzja o kontrahencie: nowy, połączenie z istniejącym (ContractorId) albo ten sam co inny kontrahent starego programu (SameAsKey).
// Code — kod w kartotece; null — bez kodu.
public sealed record LegacyContractorChoice(string Action, int? ContractorId = null, string? SameAsKey = null, string? Code = null);

public sealed record LegacyContractorOption(LegacyContractorChoice Choice, string Text);

public sealed record LegacyContractorRow(string Key, string Name, string ShortName, string? Number, string? CountryCode, string State,
    LegacyContractorChoice? Choice, LegacyContractorChoice? Proposal, LegacyContractorOption[] Options, string TargetText, string? Remark, bool IsDecided);

public sealed record LegacyContractorView(LegacyContractorRow[] Rows, string PlanToken);

public sealed record LegacyContractorDecisionWrite(string Key, LegacyContractorChoice? Choice);

public sealed record LegacyContractorDecisions(string? PlanToken, LegacyContractorDecisionWrite[] Items);

public sealed record LegacyContractorMove(string? PlanToken);

public sealed record LegacyContractorMoved(int Created, int Linked, LegacyContractorView View);
