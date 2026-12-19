namespace Vatowiec.SharedContracts;

// ADR-081 §2.1: forma opodatkowania podatkiem dochodowym w danym roku od miesiąca (core.TaxYearSettings).
public static class IncomeTaxForms
{
    public const string Scale = "Scale";
    public const string Linear = "Linear";
    public const string LumpSum = "LumpSum";
    public const string TaxCard = "TaxCard";
    public const string Accounts = "Accounts";
    public const string None = "None";
    public static readonly string[] All = [Scale, Linear, LumpSum, TaxCard, Accounts, None];

    // Rodzaj ewidencji wynika z formy: skala i liniowy — KPiR; ryczałt — ewidencja przychodów.
    public static bool KeepsKpir(string? form) => form is Scale or Linear;

    public static string Label(string? form) => form switch
    {
        Scale => "Zasady ogólne (skala)",
        Linear => "Podatek liniowy",
        LumpSum => "Ryczałt od przychodów ewidencjonowanych",
        TaxCard => "Karta podatkowa",
        Accounts => "Księgi rachunkowe",
        None => "Nie dotyczy",
        _ => "(nie ustalono)"
    };
}

public static class AdvancePaymentModes
{
    public const string Monthly = "Monthly";
    public const string Quarterly = "Quarterly";
    // ADR-084 §4.1: zaliczki uproszczone (art. 44 ust. 6b ustawy o PIT) — co miesiąc 1/12 podatku od dochodu z zeznania.
    public const string Simplified = "Simplified";
    public static readonly string[] All = [Monthly, Quarterly, Simplified];
    public static string Label(string? mode) => mode switch
    {
        Monthly => "Miesięcznie",
        Quarterly => "Kwartalnie",
        Simplified => "Uproszczone (co miesiąc)",
        _ => "(nie ustalono)"
    };
}

public static class VatStatuses
{
    public const string Active = "Active";
    public const string Exempt = "Exempt";
    public static readonly string[] All = [Active, Exempt];
    public static string Label(string? status) => status switch { Active => "Czynny podatnik VAT", Exempt => "Zwolniony z VAT", _ => "(nie ustalono)" };
}

public sealed record TaxYearSettingResponse(int Year, int FromMonth, string IncomeTaxForm, string? AdvancePayments, string? VatStatus,
    string? Notes, string RowVersion, decimal? LumpSumRate = null)
{
    public int Period => Year * 100 + FromMonth;
}

// RowVersion null — nowy wpis (rok i miesiąc z adresu); inaczej wersja wiersza do kontroli konfliktu.
// LumpSumRate — stawka podstawowa ryczałtu (ADR-085): dostają ją pozycje bez stawki, po zatwierdzeniu przez użytkownika.
public sealed record TaxYearSettingRequest(string? IncomeTaxForm, string? AdvancePayments, string? VatStatus, string? Notes, string? RowVersion = null,
    decimal? LumpSumRate = null);

public static class TaxYearSettingRules
{
    // Ustawienie obowiązujące w miesiącu RRRRMM: wpis z największym (rok, miesiąc od) nie późniejszym niż okres; brak — „nie ustalono”.
    public static T? EffectiveFor<T>(IEnumerable<T> rows, Func<T, int> period, int month) where T : class =>
        rows.Where(x => period(x) <= month).OrderByDescending(period).FirstOrDefault();

    public static Dictionary<string, string[]> Validate(int year, int month, TaxYearSettingRequest? value)
    {
        var errors = new Dictionary<string, string[]>();
        if (year is < 2000 or > 9999) errors["Year"] = ["Rok 2000–9999."];
        if (month is < 1 or > 12) errors["FromMonth"] = ["Miesiąc 1–12."];
        if (value is null) { errors["IncomeTaxForm"] = ["Wybierz formę opodatkowania."]; return errors; }
        if (value.IncomeTaxForm is not { } form || !IncomeTaxForms.All.Contains(form)) errors["IncomeTaxForm"] = ["Wybierz formę opodatkowania."];
        if (value.AdvancePayments is { } mode && !AdvancePaymentModes.All.Contains(mode)) errors["AdvancePayments"] = ["Miesięcznie, kwartalnie albo uproszczone."];
        if (value.VatStatus is { } status && !VatStatuses.All.Contains(status)) errors["VatStatus"] = ["Czynny albo zwolniony."];
        if (value.LumpSumRate is { } rate)
        {
            if (value.IncomeTaxForm != IncomeTaxForms.LumpSum) errors["LumpSumRate"] = ["Stawkę podstawową wybiera się tylko przy ryczałcie."];
            else if (!RevenueRecordRules.IsRate(rate)) errors["LumpSumRate"] = [$"Stawka podstawowa: {RevenueRecordRules.RatesText(RevenueRecordRules.Rates)}."];
        }
        if (value.Notes?.Length > 2000) errors["Notes"] = ["Najwyżej 2000 znaków."];
        return errors;
    }
}

// ADR-081 §2.2: zamknięte okresy prowadzone przez użytkownika (program sam okresu nie zamyka).
public static class ClosedPeriodAreas
{
    public const string Vat = "VAT";
    public const string Pit = "PIT";
    public static readonly string[] All = [Vat, Pit];
    public static string Label(string? area) => area switch
    {
        Vat => "VAT (ewidencja VAT, JPK_V7)",
        Pit => "Podatek dochodowy (KPiR, ewidencja przychodów)",
        _ => area ?? ""
    };

    public static string Month(int period) => $"{period % 100:00}.{period / 100}";

    public static string Message(string area, int period) =>
        $"Okres {Month(period)} jest zamknięty ({Label(area)}). Zapis w nim jest wstrzymany — okres otwiera osoba z prawem " +
        "„Parametry podatkowe firmy” w Ustawieniach firmy → Podatki.";

    public static bool IsPeriod(int period) => period / 100 is >= 2000 and <= 9999 && period % 100 is >= 1 and <= 12;
}

public sealed record ClosedPeriodResponse(string Area, int Period, string? Notes, string ActorName, DateTimeOffset ClosedAtUtc);

public sealed record ClosedPeriodsRequest(string Area, int[] Periods, string? Notes = null);

// ADR-081 §2.3: składki ZUS zapłacone przez właściciela (do odliczeń w etapach 3–4).
public static class SocialContributionKinds
{
    public const string Social = "Social";
    public const string Health = "Health";
    public static readonly string[] All = [Social, Health];
    public static string Label(string? kind) => kind switch { Social => "Społeczne", Health => "Zdrowotna", _ => kind ?? "" };
}

// ADR-084 §5.6: co dzieje się ze składką w zaliczce na podatek dochodowy.
public static class SocialContributionTreatments
{
    public const string Deduct = "Deduct";       // odejmuje się od dochodu właściciela
    public const string InCosts = "InCosts";     // ujęta w kosztach księgi — nie odejmuje się drugi raz, zdrowotna zużywa limit
    public const string Elsewhere = "Elsewhere"; // odliczona gdzie indziej (np. od ryczałtu przed zmianą formy)
    public static readonly string[] All = [Deduct, InCosts, Elsewhere];
    public static string Label(string? value) => value switch
    {
        Deduct => "Do odliczenia",
        InCosts => "W kosztach księgi",
        Elsewhere => "Odliczona gdzie indziej",
        _ => value ?? ""
    };
}

public sealed record SocialContributionResponse(int Id, int Period, DateOnly PaidOn, string Kind, decimal Amount, string? PersonName,
    string? Notes, string RowVersion, int? ContactId = null, string Treatment = SocialContributionTreatments.Deduct);

// Tworzenie — OperationId, bez RowVersion; zmiana — RowVersion.
public sealed record SocialContributionRequest(int Period, DateOnly? PaidOn, string? Kind, decimal? Amount, string? PersonName, string? Notes,
    string? RowVersion = null, Guid? OperationId = null, int? ContactId = null, string? Treatment = SocialContributionTreatments.Deduct)
{
    public Dictionary<string, string[]> Validate()
    {
        var errors = new Dictionary<string, string[]>();
        if (!ClosedPeriodAreas.IsPeriod(Period)) errors["Period"] = ["Okres RRRRMM (miesiąc, za który składka)."];
        if (PaidOn is null) errors["PaidOn"] = ["Podaj datę zapłaty."];
        if (Kind is null || !SocialContributionKinds.All.Contains(Kind)) errors["Kind"] = ["Społeczne albo zdrowotna."];
        if (Amount is not { } amount || amount <= 0 || decimal.Round(amount, 2) != amount || amount >= 10_000_000_000m)
            errors["Amount"] = ["Kwota większa od zera, z dokładnością do grosza."];
        if (Treatment is null || !SocialContributionTreatments.All.Contains(Treatment)) errors["Treatment"] = ["Do odliczenia, w kosztach księgi albo odliczona gdzie indziej."];
        if (PersonName?.Length > 256) errors["PersonName"] = ["Najwyżej 256 znaków."];
        if (Notes?.Length > 2000) errors["Notes"] = ["Najwyżej 2000 znaków."];
        return errors;
    }
}
