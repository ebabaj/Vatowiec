namespace Vatowiec.SharedContracts;

// ADR-080 §4.3: słownik starego programu i jego odpowiednik w Vatowcu. Program proponuje, użytkownik zatwierdza.
public static class LegacyMappingKinds
{
    public const string DocumentKind = "DocumentKind";
    public const string Category = "AccountingCategory";
    public const string Vat = "Vat";
    public const string Country = "Country";
    // Pole starego programu (np. cel, miejsce) przenoszone do pola własnego — ADR-089 §12.
    public const string OwnField = "OwnField";
    public static readonly string[] All = [DocumentKind, Category, Vat, Country, OwnField];
    // Rekordy tej pozycji to kontrahenci; w pozostałych — dokumenty.
    public static bool IsOfContractor(string kind, string key) => kind == Country || (kind == OwnField && key.StartsWith("DK.", StringComparison.Ordinal));
    public static string Label(string? x) => x switch { DocumentKind => "Rodzaj dokumentu", Category => "Kategoria księgi", Vat => "Kwoty VAT", Country => "Kraj kontrahenta", OwnField => "Pole własne", _ => x ?? "" };
}

// Odpowiednik. Pola zależą od rodzaju: rodzaj dokumentu (DocumentKindId albo NewSymbol — nowy rodzaj), kategoria (AccountingCategoryId; brak — kwoty nie
// wchodzą do księgi ani ewidencji przychodów), VAT (kategoria, stawka, rejestr; brak rejestru — poza ewidencją VAT), kraj.
// OwnField — nazwa pola własnego, do którego trafia pole starego programu; brak — „nie przenoś”.
// IsReceiptInvoice — tylko przy rodzaju dokumentu sprzedaży: to faktury do paragonów, dokumenty dostają oznaczenie FP (ADR-080 §10.13).
public sealed record LegacyTarget(int? DocumentKindId = null, string? NewSymbol = null, int? AccountingCategoryId = null,
    int? VatCategoryId = null, int? VatRateId = null, int? VatRegisterId = null, string? CountryCode = null, bool IsReceiptInvoice = false, string? OwnField = null);

// Uses — ile rekordów starego programu używa tej pozycji. Target — zatwierdzony odpowiednik, Proposal — propozycja programu.
public sealed record LegacyMappingRow(string Kind, string Key, string Source, string Description, int Uses, int? FirstYear, int? LastYear,
    LegacyTarget? Target, LegacyTarget? Proposal, string? Remark, string? RowVersion)
{
    public bool IsApproved => Target is not null;
    // Fakturę do paragonu wystawia się tylko przy sprzedaży.
    public bool CanBeReceiptInvoice => Kind == LegacyMappingKinds.DocumentKind && Key.EndsWith("|S", StringComparison.Ordinal);
    public bool IsOfContractor => LegacyMappingKinds.IsOfContractor(Kind, Key);
    // Rekordy starego programu z tą pozycją (numery wewnętrzne dokumentów, dla kraju — numery kontrahentów) i kilka pierwszych z opisem.
    public string[] Records { get; init; } = [];
    public LegacyRecordRef[] Examples { get; init; } = [];
}

// Text — numer dokumentu albo nazwa kontrahenta.
public sealed record LegacyRecordRef(string Key, DateOnly? Date, string Text);

public sealed record LegacyOption(int Id, string Text);

public sealed record LegacyMappingView(LegacyMappingRow[] Rows, LegacyOption[] DocumentKinds, LegacyOption[] Categories, LegacyOption[] VatCategories,
    LegacyOption[] VatRates, LegacyOption[] VatRegisters)
{
    public LegacyOwnOption[] OwnFields { get; init; } = [];
    // Ile wartości pól własnych dopisał ten zapis w dokumentach i kontrahentach przeniesionych wcześniej.
    public int Filled { get; init; }
}

// Pole własne do wyboru przy polu starego programu (Key — klucz pozycji słownika).
public sealed record LegacyOwnOption(string Key, string Name, string Text);

public sealed record LegacyMappingWrite(string Kind, string Key, LegacyTarget Target, string? RowVersion);

public static class LegacyContractorStates
{
    public const string Moved = "Moved";
    public const string Changed = "Changed";
    public const string Ready = "Ready";
    public const string Decision = "Decision";
    public const string Waiting = "Waiting";
    public const string Skipped = "Skipped"; // decyzja użytkownika „nie przenoś”
    public static readonly string[] All = [Moved, Ready, Decision, Waiting, Changed, Skipped];
    public static string Label(string? x) => x switch
    {
        Moved => "przeniesiony",
        Skipped => "pominięty",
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
    public const string Skip = "Skip";
}

// Decyzja o kontrahencie: nowy, połączenie z istniejącym (ContractorId) ten sam co inny kontrahent starego programu (SameAsKey) albo „nie przenoś”.
// Code — kod w kartotece; null — bez kodu. Documents w wierszu — liczba jego dokumentów w starym programie.
public sealed record LegacyContractorChoice(string Action, int? ContractorId = null, string? SameAsKey = null, string? Code = null, bool? IsVatEu = null);

public sealed record LegacyContractorOption(LegacyContractorChoice Choice, string Text);

// CountryKey i CountryText — kraj starego programu bez zatwierdzonego odpowiednika (kontrahent „czeka”); kraj zatwierdza się też z listy kontrahentów.
public sealed record LegacyContractorRow(string Key, string Name, string ShortName, string? Number, string? CountryCode, string State,
    LegacyContractorChoice? Choice, LegacyContractorChoice? Proposal, LegacyContractorOption[] Options, string TargetText, string? Remark, bool IsDecided, int Documents = 0,
    string? CountryKey = null, string? CountryText = null);

public sealed record LegacyContractorView(LegacyContractorRow[] Rows, string PlanToken);

public sealed record LegacyContractorDecisionWrite(string Key, LegacyContractorChoice? Choice);

// AllYears — lista bez zawężenia do roku początkowego (import samej kartoteki, §10.12); skrót planu dotyczy tej samej listy.
public sealed record LegacyContractorDecisions(string? PlanToken, LegacyContractorDecisionWrite[] Items, bool AllYears = false);

// Keys — tylko ci kontrahenci (zaznaczeni); null — wszyscy gotowi.
public sealed record LegacyContractorMove(string? PlanToken, string[]? Keys = null, bool AllYears = false);

public sealed record LegacyContractorMoved(int Created, int Linked, LegacyContractorView View);
