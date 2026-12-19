namespace Vatowiec.SharedContracts;

// ADR-086 §5: Ustawienia instalacji → Reguły podatkowe.

public static class TaxRuleStatuses
{
    public const string BuiltIn = "BuiltIn";
    public const string Draft = "Draft";
    public const string Approved = "Approved";
    public static string Label(string? x) => x switch { BuiltIn => "program", Draft => "szkic", Approved => "własny, obowiązuje", _ => x ?? "" };
}

// Zestaw na liście. Id puste — reguły programu (wskazuje je forma i wersja). Replaced — reguły programu zastąpione w całości albo części
// własnym zestawem.
public sealed record TaxRuleSetSummary(int? Id, string Form, int FromPeriod, int ToPeriod, string Name, string Version, string Source, string Status,
    bool Replaced = false, DateTimeOffset? UpdatedAtUtc = null, string? UpdatedBy = null, int? ReplacesId = null);

// Wynik przykładu kontrolnego: podatek z kalkulatora albo przyczyna, dla której go nie ma.
public sealed record TaxRuleExampleResult(decimal? Tax, string? Problem);

public sealed record TaxRuleSetDetails(TaxRuleSetSummary Summary, TaxRuleSet Set, TaxRuleProblem[] Problems, TaxRuleExampleResult[] Examples, string? RowVersion = null);

// Nowy szkic z zestawu własnego (SourceId) albo programu (Form, Version); NextYear — kopia na następny rok.
public sealed record TaxRuleCopyRequest(int? SourceId, string? Form = null, string? Version = null, bool NextYear = false);

public sealed record TaxRuleWriteRequest(TaxRuleSet? Set, string? RowVersion);

public sealed record TaxRuleVersionRequest(string? RowVersion);

// Próbne przeliczenie roku firmy: reguły obowiązujące i z tym zestawem. Nic nie zapisuje.
public sealed record TaxRuleTrialRequest(Guid CompanyId, int Year);

public sealed record TaxRuleTrialRow(string Owner, int Period, decimal? TaxNow, decimal? DueNow, decimal? TaxNew, decimal? DueNew, string? Problem)
{
    public decimal? Difference => TaxNow is { } a && TaxNew is { } b ? b - a : null;
}

public sealed record TaxRuleTrialResponse(int Year, TaxRuleTrialRow[] Rows, string? Problem);
