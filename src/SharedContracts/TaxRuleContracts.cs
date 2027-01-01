using System.Globalization;

namespace Vatowiec.SharedContracts;

// ADR-086 §3: zestaw reguł podatku dochodowego — jedyne źródło stawek, progów, odliczeń i terminów ryczałtu, skali i podatku liniowego.

public static class TaxRuleActions
{
    public const string Deduct = "Deduct";
    public const string Add = "Add";
    // Korekty za niezapłacone faktury (90 dni) według kwot wpisanych na ekranie; formuły nie ma.
    public const string Unpaid = "Unpaid";
    public static readonly string[] All = [Deduct, Add, Unpaid];
    public static string Label(string? x) => x switch { Deduct => "Odejmij", Add => "Dodaj", Unpaid => "Niezapłacone faktury", _ => x ?? "" };
}

// Skąd odjąć: od przychodu (ryczałt) albo dochodu (skala, liniowy) lub od podatku.
public static class TaxRulePlaces
{
    public const string Base = "Base";
    public const string Tax = "Tax";
    public static readonly string[] All = [Base, Tax];
    public static string Label(string? x, string? form) => x switch { Base => form == IncomeTaxForms.LumpSum ? "od przychodu" : "od dochodu", Tax => "od podatku", _ => x ?? "" };
}

public static class TaxRuleScopes
{
    public const string All = "All";
    public const string Business = "Business";
    public const string Rent = "Rent";
    public static readonly string[] Values = [All, Business, Rent];
    public static string Label(string? x) => x switch { All => "ze wszystkich", Business => "z działalności", Rent => "z najmu prywatnego", _ => x ?? "" };
}

// W której rubryce rozliczenia pokazać odliczenie.
public static class TaxRuleColumns
{
    public const string Loss = "Loss";
    public const string Social = "Social";
    public const string Health = "Health";
    public const string Other = "Other";
    public static readonly string[] All = [Loss, Social, Health, Other];
    public static string Label(string? x) => x switch { Loss => "Strata z lat ubiegłych", Social => "Składki społeczne", Health => "Składka zdrowotna", Other => "Inne odliczenia", _ => x ?? "" };
}

// Wartość albo formuła pod nazwą; nazwy wymagane przez program — TaxRuleNames.Required.
public sealed record TaxRuleParameter(string Name, string Formula, string? Description = null, string? Source = null);

// Ryczałt: stawka z opisem; Evidence — czy ma kolumnę w ewidencji przychodów. Skala i liniowy: stawka od kwoty From, Reduction —
// formuła kwoty zmniejszającej podatek, gdy podstawa kończy się w tym progu. Środki trwałe: Symbol — pozycja Wykazu stawek według KŚT.
public sealed record TaxRuleRate(decimal Rate, string? Description = null, decimal From = 0, string? Reduction = null, bool Evidence = true, string? Symbol = null);

// Krok obliczenia; kolejność kroków jest kolejnością liczenia. CarryOver — niewykorzystana reszta przechodzi na kolejne okresy roku.
public sealed record TaxRuleStep(string Name, string Action, string? Formula = null, string Place = TaxRulePlaces.Base, string Scope = TaxRuleScopes.All,
    string? Limit = null, string? Condition = null, bool CarryOver = true, string Column = TaxRuleColumns.Other, string? Notes = null);

// Wielkość, której program sam nie zna; użytkownik wpisuje ją przy rozliczeniu roku — raz albo co miesiąc.
public sealed record TaxRuleOwnData(string Name, string Description, bool Monthly = false);

// Przykład kontrolny: dane „nazwa = kwota; …” w miesiącu Month i podatek od początku roku, który ma wyjść.
public sealed record TaxRuleExample(string Name, int Month, string Data, decimal Tax, string? Source = null);

// Zestaw obowiązujący w okresach rozliczenia FromPeriod–ToPeriod (RRRRMM). Okres liczy się regułami swojego zestawu od początku roku.
// LastPaymentDate — „dd.MM” następnego roku dla ostatniego okresu; dzień ponad koniec miesiąca oznacza ostatni dzień miesiąca.
public sealed record TaxRuleSet(string Form, int FromPeriod, int ToPeriod, string Name, string Version, string Source, TaxRuleRate[] Rates,
    TaxRuleParameter[] Parameters, TaxRuleStep[] Steps, TaxRuleOwnData[] OwnData, TaxRuleExample[] Examples, int PaymentDay = 20,
    string LastPaymentDate = "20.01", string? Notes = null)
{
    public bool Covers(int period) => FromPeriod <= period && period <= ToPeriod;

    public string Periods => FromPeriod == ToPeriod ? ClosedPeriodAreas.Month(FromPeriod) : $"{ClosedPeriodAreas.Month(FromPeriod)}–{ClosedPeriodAreas.Month(ToPeriod)}";

    // Termin wpłaty za okres, przesunięty z soboty i dnia wolnego na najbliższy dzień roboczy (Ordynacja art. 12 § 5, ADR-100 §2).
    public DateOnly DueDate(int period) => PolishHolidays.NextWorkingDay(StatutoryDate(period));

    public DateOnly StatutoryDate(int period)
    {
        var next = new DateOnly(period / 100, period % 100, 1).AddMonths(1);
        DateOnly Day(DateOnly month, int day) => new(month.Year, month.Month, Math.Min(day, DateTime.DaysInMonth(month.Year, month.Month)));
        return period % 100 == 12 && LastDay(LastPaymentDate) is { } last ? Day(new DateOnly(next.Year, last.Month, 1), last.Day) : Day(next, PaymentDay);
    }

    public static (int Day, int Month)? LastDay(string? text) =>
        text?.Split('.') is [var day, var month] && int.TryParse(day, NumberStyles.None, CultureInfo.InvariantCulture, out var d) && int.TryParse(month, NumberStyles.None, CultureInfo.InvariantCulture, out var m)
            && d is >= 1 and <= 31 && m is >= 1 and <= 12 ? (d, m) : null;

    // Wszystkie nazwy, od których zależą formuły — także przez parametry.
    public HashSet<string> Names(params string?[] formulas)
    {
        var seen = new HashSet<string>(StringComparer.Ordinal);
        var queue = new Queue<string?>(formulas);
        while (queue.TryDequeue(out var text))
            foreach (var used in TaxRuleNames.In(text).Where(seen.Add)) queue.Enqueue(Parameters.FirstOrDefault(x => x.Name == used)?.Formula);
        return seen;
    }

    // Czy wynik zależy od nazwy.
    public bool Uses(string name) => Names([.. Steps.SelectMany(x => new[] { x.Formula, x.Limit, x.Condition }), .. Rates.Select(x => x.Reduction),
        .. TaxRuleNames.Required(Form).Select(x => Parameters.FirstOrDefault(p => p.Name == x.Name)?.Formula)]).Contains(name);

    // Wartość parametru, który nie zależy od danych podatnika (np. próg najmu); null — zależy albo formuła jest błędna.
    public decimal? Constant(string name)
    {
        try { return new TaxRuleValues(this, (_, _, _) => null).Value(name, 1, 12); }
        catch (TaxFormulaException) { return null; }
    }

    // Wielkości roczne nie mają podziału na miesiące.
    public bool IsYearly(params string?[] formulas) => Names(formulas) is var names && (names.Contains(TaxRuleNames.Loss) || OwnData.Any(x => !x.Monthly && names.Contains(x.Name)));
}

// Wielkość wpisana przez użytkownika: Month puste — na cały rok.
public sealed record TaxOwnAmount(string Name, int? Month, decimal Amount);

// Krok w obliczeniu okresu: Amount — kwota z formuły, Limit — granica z reguł, Used — ile rzeczywiście odjęto albo dodano.
public sealed record TaxStepResult(string Name, string Action, string Place, string Scope, string Column, decimal Amount, decimal? Limit, decimal Used)
{
    // Ile kroki odjęły od podatku.
    public static decimal TaxDeduction(TaxStepResult[]? steps) =>
        (steps ?? []).Where(x => x.Place == TaxRulePlaces.Tax).Sum(x => x.Action == TaxRuleActions.Add ? -x.Used : x.Used);
}

// Nazwy, których można użyć w formułach.
public static class TaxRuleNames
{
    public const string Revenue = "przychod";
    public const string BusinessRevenue = "przychod_dzialalnosc";
    public const string RentRevenue = "przychod_najem";
    public const string RateRevenue = "przychod_"; // przychod_8_5 — przychód według stawki 8,5%
    public const string Costs = "koszty";
    public const string Income = "dochod";
    public const string Social = "spoleczne";
    public const string Health = "zdrowotna";
    public const string HealthInCosts = "zdrowotna_w_kosztach";
    public const string Loss = "strata";
    public const string OtherDeduction = "inne_odliczenia";
    public const string Month = "miesiac";
    public const string Year = "rok";
    // Znane dopiero w trakcie liczenia.
    public const string Left = "pozostalo";
    public const string Tax = "podatek";
    public const string TaxBase = "podstawa";
    public const string ReturnIncome = "dochod_z_zeznania";
    public const string ReturnTax = "podatek_z_zeznania";

    public const string RentThreshold = "prog_najmu";
    public const string JointRentThreshold = "prog_najmu_malzenstwa";
    public const string RentRate = "stawka_najmu";
    public const string RentHighRate = "stawka_najmu_nadwyzka";
    public const string RentRelatedHighRate = "stawka_najmu_nadwyzka_powiazany";
    public const string FreeIncome = "dochod_bez_zaliczki";
    public const string SkipPayment = "zaliczka_bez_wplaty";
    public const string SimplifiedAdvance = "zaliczka_uproszczona";
    public const string SimplifiedDeduction = "odliczenie_zaliczki_uproszczonej";
    // Limity przychodów w euro — tylko informacja na ekranie (ADR-084 §11.9); zestaw bez nich jest poprawny.
    public const string BooksLimit = "limit_ksiag_euro";
    public const string LumpSumLimit = "limit_ryczaltu_euro";

    public static (string Name, string Description)[] Data(string? form) => form == AssetRules.Form ? [] :
    [
        .. form == IncomeTaxForms.LumpSum
            ? new (string, string)[]
            {
                (Revenue, "przychody razem: działalność i najem prywatny"), (BusinessRevenue, "przychody z działalności"), (RentRevenue, "przychody z najmu prywatnego"),
                (RateRevenue + "8_5", "przychody z działalności według stawki, np. przychod_8_5, przychod_12")
            }
            : [(Revenue, "przychody z księgi i spoza firmy"), (Costs, "koszty z księgi i spoza firmy"), (Income, "dochód przed odliczeniami")],
        (Social, "składki społeczne zapłacone, do odliczenia"), (Health, "składka zdrowotna zapłacona (cała)"),
        .. form == IncomeTaxForms.LumpSum ? [] : new (string, string)[] { (HealthInCosts, "składka zdrowotna ujęta w kosztach księgi") },
        (Loss, "strata z lat ubiegłych odliczana w tym roku (kwota roczna)"), (OtherDeduction, "kwoty „Inne odliczenie” wpisane na ekranie"),
        (Month, "numer miesiąca kończącego okres, 1–12"), (Year, "rok podatkowy")
    ];

    // Nazwy dostępne tylko w niektórych polach.
    public static (string Name, string Description)[] Calculated(string? form) => form == AssetRules.Form ? [] :
    [
        (Left, "w kroku: ile przychodu, dochodu albo podatku zostało do odliczenia"), (Tax, "w kroku „od podatku”: podatek po wcześniejszych krokach"),
        .. form == IncomeTaxForms.LumpSum ? [] : new (string, string)[]
        {
            (TaxBase, "w kwocie zmniejszającej: podstawa opodatkowania"), (ReturnIncome, "w zaliczce uproszczonej: dochód z zeznania"),
            (ReturnTax, "w zaliczce uproszczonej: podatek od dochodu z zeznania według stawek zestawu")
        }
    ];

    // Parametry nieobowiązkowe: bez nich program nie pokazuje informacji, a wynik się nie zmienia.
    public static (string Name, string Description)[] Optional(string? form) => form == AssetRules.Form ? [] :
    [
        .. form == IncomeTaxForms.LumpSum ? new (string, string)[] { (LumpSumLimit, "przychody roku w euro, po których przekroczeniu w następnym roku nie ma ryczałtu") } : [],
        (BooksLimit, "przychody roku w euro, od których w następnym roku prowadzi się księgi rachunkowe")
    ];

    // Parametry, po które sięga program.
    public static (string Name, string Description)[] Required(string? form) => form == AssetRules.Form ? AssetRules.Required : form == IncomeTaxForms.LumpSum
        ?
        [
            (RentThreshold, "najem prywatny opodatkowany niższą stawką — do tej kwoty w roku"), (JointRentThreshold, "ta sama granica, gdy najem całego małżeństwa rozlicza jedna osoba"),
            (RentRate, "stawka najmu do granicy"), (RentHighRate, "stawka najmu od nadwyżki"), (RentRelatedHighRate, "stawka od nadwyżki przy najmie podmiotowi powiązanemu")
        ]
        :
        [
            (FreeIncome, "dochód z zeznania, od którego można wpłacać zaliczki uproszczone"), (SkipPayment, "zaliczki do tej kwoty można nie wpłacać"),
            (SimplifiedAdvance, "miesięczna zaliczka uproszczona"), (SimplifiedDeduction, "odliczenie od zaliczki uproszczonej od początku roku; miesiąc dostaje część ze swoich składek")
        ];

    public static string Rate(decimal rate) => RateRevenue + rate.ToString("0.##", CultureInfo.InvariantCulture).Replace('.', '_');

    // Przychód według stawki: „przychod_8_5” → 8,5.
    public static decimal? RateOf(string name)
    {
        if (!name.StartsWith(RateRevenue, StringComparison.Ordinal)) return null;
        var text = name[RateRevenue.Length..].Replace('_', '.');
        return decimal.TryParse(text, NumberStyles.AllowDecimalPoint, CultureInfo.InvariantCulture, out var rate) && Rate(rate) == name ? rate : null;
    }

    public static string[] In(string? formula)
    {
        if (string.IsNullOrWhiteSpace(formula)) return [];
        try { return TaxFormula.Parse(formula).Names; }
        catch (TaxFormulaException)
        {
            try { return TaxFormula.Parse(formula, condition: true).Names; }
            catch (TaxFormulaException) { return []; }
        }
    }
}

// Błąd zestawu: część ekranu (Set, Parameters, Rates, Steps, OwnData, Examples), wiersz od 1 (0 — cały zestaw), pole i treść.
public sealed record TaxRuleProblem(string Section, int Row, string Field, string Text)
{
    public override string ToString() => Row == 0 ? $"{TaxRuleSections.Label(Section)}: {Text}" : $"{TaxRuleSections.Label(Section)}, wiersz {Row}: {Text}";
}

public static class TaxRuleSections
{
    public const string Set = "Set";
    public const string Parameters = "Parameters";
    public const string Rates = "Rates";
    public const string Steps = "Steps";
    public const string OwnData = "OwnData";
    public const string Examples = "Examples";
    public static string Label(string? x) => x switch
    {
        Set => "Zestaw",
        Parameters => "Parametry",
        Rates => "Stawki",
        Steps => "Kroki obliczenia",
        OwnData => "Własne dane",
        Examples => "Przykłady kontrolne",
        _ => x ?? ""
    };
}

public static class TaxRuleValidator
{
    public static readonly string[] Forms = [IncomeTaxForms.LumpSum, IncomeTaxForms.Scale, IncomeTaxForms.Linear, AssetRules.Form];
    private const int MaxRows = 100;
    private const int MaxAssetRates = 400; // Wykaz stawek ma ponad sto pozycji

    // Rodzaj zestawu: forma opodatkowania albo „Środki trwałe” (ADR-087).
    public static string FormLabel(string? form) => form == AssetRules.Form ? "Środki trwałe" : IncomeTaxForms.Label(form);

    // Treść zestawu bez przeliczania przykładów (to robi serwer przy zatwierdzaniu).
    public static TaxRuleProblem[] Validate(TaxRuleSet set)
    {
        var problems = new List<TaxRuleProblem>();
        void Add(string section, int row, string field, string text) => problems.Add(new(section, row, field, text));
        void Length(string section, int row, string field, string? text, int max)
        {
            if (text?.Length > max) Add(section, row, field, $"najwyżej {max} znaków.");
        }

        if (!Forms.Contains(set.Form)) Add(TaxRuleSections.Set, 0, "Form", "wybierz rodzaj zestawu.");
        if (!ClosedPeriodAreas.IsPeriod(set.FromPeriod)) Add(TaxRuleSections.Set, 0, "FromPeriod", "podaj pierwszy okres, np. 01.2028.");
        if (!ClosedPeriodAreas.IsPeriod(set.ToPeriod)) Add(TaxRuleSections.Set, 0, "ToPeriod", "podaj ostatni okres, np. 12.2028.");
        else if (set.ToPeriod < set.FromPeriod) Add(TaxRuleSections.Set, 0, "ToPeriod", "ostatni okres jest przed pierwszym.");
        if (string.IsNullOrWhiteSpace(set.Name)) Add(TaxRuleSections.Set, 0, "Name", "podaj nazwę.");
        if (string.IsNullOrWhiteSpace(set.Source)) Add(TaxRuleSections.Set, 0, "Source", "podaj źródło prawne — ustawę i pozycję Dziennika Ustaw.");
        if (set.PaymentDay is < 1 or > 31) Add(TaxRuleSections.Set, 0, "PaymentDay", "dzień wpłaty od 1 do 31.");
        if (TaxRuleSet.LastDay(set.LastPaymentDate) is null) Add(TaxRuleSections.Set, 0, "LastPaymentDate", "termin za ostatni okres roku w postaci dzień.miesiąc, np. 20.01.");
        Length(TaxRuleSections.Set, 0, "Name", set.Name, 200);
        Length(TaxRuleSections.Set, 0, "Source", set.Source, 1000);
        Length(TaxRuleSections.Set, 0, "Notes", set.Notes, 4000);
        foreach (var (section, count) in new[]
        {
            (TaxRuleSections.Parameters, set.Parameters.Length), (TaxRuleSections.Rates, set.Rates.Length), (TaxRuleSections.Steps, set.Steps.Length),
            (TaxRuleSections.OwnData, set.OwnData.Length), (TaxRuleSections.Examples, set.Examples.Length)
        })
        {
            var max = set.Form == AssetRules.Form && section == TaxRuleSections.Rates ? MaxAssetRates : MaxRows;
            if (count > max) Add(section, 0, "", $"najwyżej {max} wierszy.");
        }
        if (set.Form == AssetRules.Form)
            foreach (var (section, count) in new[] { (TaxRuleSections.Steps, set.Steps.Length), (TaxRuleSections.OwnData, set.OwnData.Length), (TaxRuleSections.Examples, set.Examples.Length) })
                if (count > 0) Add(section, 0, "", "zestaw środków trwałych ma tylko parametry i stawki.");
        if (problems.Any(x => x.Row == 0 && x.Section != TaxRuleSections.Set)) return [.. problems];

        // Nazwy: każda raz, nieużywana przez program.
        var data = TaxRuleNames.Data(set.Form).Select(x => x.Name).Where(x => x != TaxRuleNames.Rate(8.5m)).ToHashSet(StringComparer.Ordinal);
        var dynamic = TaxRuleNames.Calculated(set.Form).Select(x => x.Name).ToHashSet(StringComparer.Ordinal);
        var own = new HashSet<string>(StringComparer.Ordinal);
        void Name(string section, int row, string? name)
        {
            if (!TaxFormula.IsName(name)) Add(section, row, "Name", "nazwa z małych liter, cyfr i podkreśleń, bez odstępów, np. ulga_na_dzieci.");
            else if (data.Contains(name!) || dynamic.Contains(name!) || name!.StartsWith(TaxRuleNames.RateRevenue, StringComparison.Ordinal)) Add(section, row, "Name", $"nazwy „{name}” używa program.");
            else if (!own.Add(name!)) Add(section, row, "Name", $"nazwa „{name}” jest użyta drugi raz.");
        }
        for (var i = 0; i < set.Parameters.Length; i++) Name(TaxRuleSections.Parameters, i + 1, set.Parameters[i].Name);
        for (var i = 0; i < set.OwnData.Length; i++)
        {
            Name(TaxRuleSections.OwnData, i + 1, set.OwnData[i].Name);
            if (string.IsNullOrWhiteSpace(set.OwnData[i].Description)) Add(TaxRuleSections.OwnData, i + 1, "Description", "opisz, co należy wpisać.");
            Length(TaxRuleSections.OwnData, i + 1, "Description", set.OwnData[i].Description, 500);
        }
        foreach (var (name, description) in TaxRuleNames.Required(set.Form))
            if (set.Parameters.All(x => x.Name != name)) Add(TaxRuleSections.Parameters, 0, name, $"brakuje parametru „{name}” ({description}).");

        bool Known(string name) => data.Contains(name) || own.Contains(name) || (set.Form == IncomeTaxForms.LumpSum && TaxRuleNames.RateOf(name) is not null);
        void Formula(string section, int row, string field, string? text, bool required, string[] calculated, bool condition = false)
        {
            if (string.IsNullOrWhiteSpace(text))
            {
                if (required) Add(section, row, field, "podaj kwotę albo formułę.");
                return;
            }
            try
            {
                if (TaxFormula.Parse(text, condition).Names.FirstOrDefault(x => !Known(x) && !calculated.Contains(x)) is { } unknown)
                    Add(section, row, field, dynamic.Contains(unknown) ? $"nazwy „{unknown}” nie można użyć w tym polu." : $"nieznana nazwa „{unknown}”.");
            }
            catch (TaxFormulaException e) { Add(section, row, field, e.Text); }
        }

        for (var i = 0; i < set.Parameters.Length; i++)
        {
            var x = set.Parameters[i];
            Formula(TaxRuleSections.Parameters, i + 1, "Formula", x.Formula, true,
                x.Name is TaxRuleNames.SimplifiedAdvance or TaxRuleNames.SimplifiedDeduction ? [TaxRuleNames.ReturnIncome, TaxRuleNames.ReturnTax] : []);
            Length(TaxRuleSections.Parameters, i + 1, "Description", x.Description, 500);
            Length(TaxRuleSections.Parameters, i + 1, "Source", x.Source, 500);
        }
        Cycles(set, Add);
        if (set.Form == AssetRules.Form && problems.Count == 0)
            for (var i = 0; i < set.Parameters.Length; i++)
                if (set.Constant(set.Parameters[i].Name) is not >= 0) Add(TaxRuleSections.Parameters, i + 1, "Formula", "wpisz liczbę nieujemną albo formułę, która ją daje.");

        if (set.Rates.Length == 0 && set.Form != AssetRules.Form) Add(TaxRuleSections.Rates, 0, "", "wpisz co najmniej jedną stawkę.");
        for (var i = 0; i < set.Rates.Length; i++)
        {
            var x = set.Rates[i];
            if (x.Rate is < 0 or >= 100 || decimal.Round(x.Rate, 2) != x.Rate) Add(TaxRuleSections.Rates, i + 1, "Rate", "stawka w procentach od 0 do 99,99, najwyżej dwa miejsca po przecinku.");
            Length(TaxRuleSections.Rates, i + 1, "Description", x.Description, 500);
            if (set.Form == AssetRules.Form)
            {
                if (FixedAssetClasses.Find(x.Symbol) is null) Add(TaxRuleSections.Rates, i + 1, "Symbol", "podaj symbol KŚT — grupę, podgrupę albo rodzaj.");
                if (x.Rate == 0) Add(TaxRuleSections.Rates, i + 1, "Rate", "stawka większa od zera.");
                if (set.Rates.Take(i).Any(r => r.Symbol == x.Symbol && r.Description == x.Description)) Add(TaxRuleSections.Rates, i + 1, "Symbol", "ta pozycja jest wpisana drugi raz.");
            }
            else if (set.Form == IncomeTaxForms.LumpSum)
            {
                if (x.Rate == 0) Add(TaxRuleSections.Rates, i + 1, "Rate", "stawka ryczałtu większa od zera.");
                if (set.Rates.Take(i).Any(r => r.Rate == x.Rate)) Add(TaxRuleSections.Rates, i + 1, "Rate", "ta stawka jest wpisana drugi raz.");
                if (x.From != 0 || x.Reduction is not null) Add(TaxRuleSections.Rates, i + 1, "From", "progi i kwota zmniejszająca dotyczą skali i podatku liniowego.");
            }
            else
            {
                if (i == 0 ? x.From != 0 : x.From <= set.Rates[i - 1].From) Add(TaxRuleSections.Rates, i + 1, "From", i == 0 ? "pierwszy próg zaczyna się od 0." : "progi wpisz rosnąco.");
                Formula(TaxRuleSections.Rates, i + 1, "Reduction", x.Reduction, false, [TaxRuleNames.TaxBase]);
            }
        }

        for (var i = 0; i < set.Steps.Length; i++)
        {
            var x = set.Steps[i];
            if (string.IsNullOrWhiteSpace(x.Name)) Add(TaxRuleSections.Steps, i + 1, "Name", "podaj nazwę kroku.");
            else if (set.Steps.Take(i).Any(s => s.Name == x.Name)) Add(TaxRuleSections.Steps, i + 1, "Name", $"krok „{x.Name}” jest wpisany drugi raz.");
            Length(TaxRuleSections.Steps, i + 1, "Name", x.Name, 100);
            Length(TaxRuleSections.Steps, i + 1, "Notes", x.Notes, 1000);
            if (!TaxRuleActions.All.Contains(x.Action)) Add(TaxRuleSections.Steps, i + 1, "Action", "wybierz, co zrobić z kwotą.");
            if (!TaxRulePlaces.All.Contains(x.Place)) Add(TaxRuleSections.Steps, i + 1, "Place", "wybierz, skąd odjąć.");
            if (!TaxRuleScopes.Values.Contains(x.Scope)) Add(TaxRuleSections.Steps, i + 1, "Scope", "wybierz, z czego odjąć.");
            if (!TaxRuleColumns.All.Contains(x.Column)) Add(TaxRuleSections.Steps, i + 1, "Column", "wybierz rubrykę rozliczenia.");
            if (x.Action == TaxRuleActions.Unpaid)
            {
                if (set.Steps.Take(i).Any(s => s.Action == TaxRuleActions.Unpaid)) Add(TaxRuleSections.Steps, i + 1, "Action", "krok „Niezapłacone faktury” może być jeden.");
                if (x.Place != TaxRulePlaces.Base) Add(TaxRuleSections.Steps, i + 1, "Place", "niezapłacone faktury zmieniają przychód albo dochód, nie podatek.");
                if (!string.IsNullOrWhiteSpace(x.Formula) || !string.IsNullOrWhiteSpace(x.Limit) || !string.IsNullOrWhiteSpace(x.Condition))
                    Add(TaxRuleSections.Steps, i + 1, "Formula", "krok „Niezapłacone faktury” nie ma formuł — kwoty wpisuje się na ekranie rozliczenia.");
                continue;
            }
            if (x.Scope != TaxRuleScopes.All && (set.Form != IncomeTaxForms.LumpSum || x.Place == TaxRulePlaces.Tax))
                Add(TaxRuleSections.Steps, i + 1, "Scope", "podział na działalność i najem dotyczy tylko odliczeń od przychodu w ryczałcie.");
            string[] calculated = x.Place == TaxRulePlaces.Tax ? [TaxRuleNames.Left, TaxRuleNames.Tax] : [TaxRuleNames.Left];
            Formula(TaxRuleSections.Steps, i + 1, "Formula", x.Formula, true, calculated);
            Formula(TaxRuleSections.Steps, i + 1, "Limit", x.Limit, false, calculated);
            Formula(TaxRuleSections.Steps, i + 1, "Condition", x.Condition, false, calculated, condition: true);
        }

        for (var i = 0; i < set.Examples.Length; i++)
        {
            var x = set.Examples[i];
            if (string.IsNullOrWhiteSpace(x.Name)) Add(TaxRuleSections.Examples, i + 1, "Name", "podaj nazwę przykładu.");
            if (x.Month is < 1 or > 12) Add(TaxRuleSections.Examples, i + 1, "Month", "miesiąc od 1 do 12.");
            if (x.Tax < 0) Add(TaxRuleSections.Examples, i + 1, "Tax", "oczekiwany podatek nie może być ujemny.");
            Length(TaxRuleSections.Examples, i + 1, "Name", x.Name, 200);
            Length(TaxRuleSections.Examples, i + 1, "Source", x.Source, 500);
            try { _ = ExampleData(set, x.Data); }
            catch (TaxFormulaException e) { Add(TaxRuleSections.Examples, i + 1, "Data", e.Text); }
        }
        return [.. problems];
    }

    // „przychod_8_5 = 120 000; zdrowotna = 3 000” → kwoty według nazw.
    public static Dictionary<string, decimal> ExampleData(TaxRuleSet set, string? text)
    {
        var result = new Dictionary<string, decimal>(StringComparer.Ordinal);
        string[] allowed = set.Form == IncomeTaxForms.LumpSum
            ? [TaxRuleNames.RentRevenue, TaxRuleNames.Social, TaxRuleNames.Health, TaxRuleNames.Loss, TaxRuleNames.OtherDeduction]
            : [TaxRuleNames.Revenue, TaxRuleNames.Costs, TaxRuleNames.Social, TaxRuleNames.Health, TaxRuleNames.HealthInCosts, TaxRuleNames.Loss, TaxRuleNames.OtherDeduction];
        foreach (var part in (text ?? "").Split(';', StringSplitOptions.TrimEntries | StringSplitOptions.RemoveEmptyEntries))
        {
            if (part.Split('=', StringSplitOptions.TrimEntries) is not [var name, var value]) throw new TaxFormulaException($"„{part}” — wpisz nazwa = kwota, dane rozdziel średnikiem.");
            name = TaxFormula.Normalize(name);
            if (!allowed.Contains(name) && set.OwnData.All(x => x.Name != name) && (set.Form != IncomeTaxForms.LumpSum || TaxRuleNames.RateOf(name) is null))
                throw new TaxFormulaException($"nieznana dana „{name}”. Dostępne: {string.Join(", ", (set.Form == IncomeTaxForms.LumpSum ? ["przychod_<stawka>"] : Array.Empty<string>()).Concat(allowed).Concat(set.OwnData.Select(x => x.Name)))}.");
            var amount = TaxFormula.Parse(value);
            if (amount.Names.Length > 0) throw new TaxFormulaException($"„{value}” — wpisz liczbę.");
            if (!result.TryAdd(name, amount.Evaluate(NoValues.Instance, 1, 1))) throw new TaxFormulaException($"dana „{name}” jest wpisana drugi raz.");
        }
        return result.Count > 0 ? result : throw new TaxFormulaException("wpisz dane, np. przychod_8_5 = 120 000; zdrowotna = 3 000.");
    }

    private sealed class NoValues : ITaxFormulaValues
    {
        public static readonly NoValues Instance = new();
        public decimal Value(string name, int from, int to) => throw new TaxFormulaException($"nieznana nazwa „{name}”.");
    }

    // Parametry nie mogą odwoływać się do siebie w kółko.
    private static void Cycles(TaxRuleSet set, Action<string, int, string, string> add)
    {
        var uses = set.Parameters.Where(x => x.Name is not null).GroupBy(x => x.Name).ToDictionary(g => g.Key, g => TaxRuleNames.In(g.First().Formula), StringComparer.Ordinal);
        for (var i = 0; i < set.Parameters.Length; i++)
        {
            var name = set.Parameters[i].Name;
            if (name is null) continue;
            var seen = new HashSet<string>(StringComparer.Ordinal);
            var queue = new Queue<string>(uses[name]);
            while (queue.TryDequeue(out var next))
            {
                if (next == name)
                {
                    add(TaxRuleSections.Parameters, i + 1, "Formula", $"parametr „{name}” odwołuje się sam do siebie.");
                    break;
                }
                if (seen.Add(next) && uses.TryGetValue(next, out var deeper)) foreach (var x in deeper) queue.Enqueue(x);
            }
        }
    }
}

// Wartości nazw w trakcie obliczenia: dane programu, parametry (formuły liczone w tym samym zakresie miesięcy) i własne dane.
// Brak własnej danej wstrzymuje wynik. Budżet odwołań chroni przed formułą liczoną bez końca.
public sealed class TaxRuleValues(TaxRuleSet set, Func<string, int, int, decimal?> data) : ITaxFormulaValues
{
    private readonly Dictionary<string, decimal> _calculated = new(StringComparer.Ordinal);
    private readonly Dictionary<string, TaxFormula> _formulas = new(StringComparer.Ordinal);
    private readonly HashSet<string> _active = new(StringComparer.Ordinal);
    private int _budget = 200_000;

    public TaxRuleSet Set { get; } = set;

    // Wartość znana dopiero w trakcie liczenia (np. pozostalo, podatek); null — nazwa znów niedostępna.
    public void Let(string name, decimal? value)
    {
        if (value is { } x) _calculated[name] = x;
        else _calculated.Remove(name);
    }

    public decimal Value(string name, int from, int to)
    {
        if (--_budget < 0) throw new TaxFormulaException("Formuły odwołują się do siebie zbyt wiele razy.");
        if (_calculated.TryGetValue(name, out var known)) return known;
        if (Set.Parameters.FirstOrDefault(x => x.Name == name) is { } parameter)
        {
            if (!_active.Add(name)) throw new TaxFormulaException($"Parametr „{name}” odwołuje się sam do siebie.");
            try { return Formula(parameter.Formula).Evaluate(this, from, to); }
            catch (TaxFormulaException e) { throw new TaxFormulaException($"Parametr „{name}”: {e.Text}"); }
            finally { _active.Remove(name); }
        }
        return data(name, from, to) ?? throw new TaxFormulaException($"Nieznana nazwa „{name}”.");
    }

    public decimal Amount(string? formula, int from, int to) => Formula(formula).Evaluate(this, from, to);

    public bool IsTrue(string? condition, int from, int to)
    {
        if (string.IsNullOrWhiteSpace(condition)) return true;
        if (!_formulas.TryGetValue("?" + condition, out var parsed)) _formulas["?" + condition] = parsed = TaxFormula.Parse(condition, condition: true);
        return parsed.IsTrue(this, from, to);
    }

    private TaxFormula Formula(string? text)
    {
        text ??= "";
        if (!_formulas.TryGetValue(text, out var parsed)) _formulas[text] = parsed = TaxFormula.Parse(text);
        return parsed;
    }
}

// Reguły obowiązujące w instalacji: własne zatwierdzone zestawy mają pierwszeństwo przed regułami programu. Okres bez zestawu nie ma
// reguł — program nie sięga po inny rok.
public sealed class TaxRuleBook(IEnumerable<TaxRuleSet> own)
{
    public static readonly TaxRuleBook BuiltIn = new([]);

    private readonly TaxRuleSet[] _own = [.. own];

    public TaxRuleSet? For(string? form, int period) =>
        _own.FirstOrDefault(x => x.Form == form && x.Covers(period)) ?? TaxRuleDefaults.All.FirstOrDefault(x => x.Form == form && x.Covers(period));

    // Lata, w których choć jeden okres ma reguły formy.
    public int[] Years(string form) => [.. _own.Concat(TaxRuleDefaults.All).Where(x => x.Form == form)
        .SelectMany(x => Enumerable.Range(x.FromPeriod / 100, Math.Max(0, Math.Min(100, x.ToPeriod / 100 - x.FromPeriod / 100 + 1)))).Distinct().Order()];

    // Stawki ryczałtu okresu albo — bez okresu — wszystkich zestawów, od najwyższej.
    public TaxRuleRate[] LumpSumRates(int? period = null) =>
        [.. (period is { } x ? For(IncomeTaxForms.LumpSum, x) is { } set ? new[] { set } : []
            : _own.Where(x => x.Form == IncomeTaxForms.LumpSum).Concat(TaxRuleDefaults.All.Where(x => x.Form == IncomeTaxForms.LumpSum).OrderByDescending(x => x.FromPeriod)))
            .SelectMany(x => x.Rates).DistinctBy(x => x.Rate).OrderByDescending(x => x.Rate)];
}
