using System.Globalization;
using Vatowiec.SharedContracts;

namespace Vatowiec.Core.Application;

// Ile wykorzystano w kroku do końca poprzedniego okresu roku. Through — ostatni miesiąc objęty krokiem; krok, który pojawia się w regułach
// w środku roku, obejmuje od razu kwoty od stycznia (tak działała zmiana z czerwca 2022 r.).
public sealed class TaxStepState
{
    public sealed record Step(decimal Amount, decimal Used, int Through, decimal Left);
    public Dictionary<string, Step> Steps { get; } = new(StringComparer.Ordinal);
}

// ADR-086 §3.4: kroki zestawu reguł wspólne dla ryczałtu, skali i podatku liniowego. Liczy kwotę kroku z formuły, limitu i warunku; błąd
// formuły wstrzymuje okres, a nie daje zera.
public sealed class TaxStepRunner(TaxRuleValues values, TaxStepState state, int from, int month, string? method, List<string> blocking)
{
    private readonly List<TaxStepResult> _results = [];

    public TaxStepResult[] Results => [.. _results];

    private TaxRuleSet Rules => values.Set;

    public static decimal Cents(decimal value) => decimal.Round(value, 2, MidpointRounding.AwayFromZero);

    private T? Try<T>(string where, Func<T> count)
    {
        try { return count(); }
        catch (TaxFormulaException e)
        {
            var text = $"Reguły „{Rules.Name}”, {where}: {e.Text}";
            if (!blocking.Contains(text)) blocking.Add(text);
            return default;
        }
    }

    // Wartość parametru od początku roku.
    public decimal Parameter(string name) => Try($"parametr „{name}”", () => values.Value(name, 1, month));

    public decimal Amount(string? formula, string where) => string.IsNullOrWhiteSpace(formula) ? 0 : Cents(Try(where, () => values.Amount(formula, 1, month)));

    // Odliczenie albo doliczenie: left — ile zostało do odliczenia; wynik jest ujemny przy doliczeniu.
    public decimal Run(TaxRuleStep step, decimal left)
    {
        values.Let(TaxRuleNames.Left, left);
        var previous = state.Steps.GetValueOrDefault(step.Name) ?? new TaxStepState.Step(0, 0, 0, 0);
        var separate = method is LumpSumMethods.Separate or LumpSumMethods.SeparateCarry;
        var yearly = !separate || Rules.IsYearly(step.Formula);
        var start = yearly ? 1 : Math.Min(from, previous.Through + 1);
        var active = Try($"krok „{step.Name}”, warunek", () => values.IsTrue(step.Condition, start, month));
        var amount = active ? Cents(Math.Max(0, Try($"krok „{step.Name}”, kwota", () => values.Amount(step.Formula, start, month)))) : 0;
        decimal? limit = active && !string.IsNullOrWhiteSpace(step.Limit) ? Cents(Math.Max(0, Try($"krok „{step.Name}”, limit", () => values.Amount(step.Limit, 1, month)))) : null;
        decimal requested;
        if (!separate)
        {
            requested = amount;
            // Reszta niewykorzystana w swoim okresie przepada: dochodzi tylko kwota nowa od poprzedniego okresu.
            if (!step.CarryOver) requested = Math.Min(requested, previous.Used + Math.Max(0, amount - previous.Amount));
            if (limit is { } top) requested = Math.Min(requested, top);
        }
        else
        {
            // Odliczenie od podatku przysługuje za cały rok, więc jego reszta przechodzi dalej w obu sposobach liczenia osobno.
            var carry = step.CarryOver && (method == LumpSumMethods.SeparateCarry || step.Place == TaxRulePlaces.Tax);
            requested = yearly ? Math.Max(0, amount - previous.Used) : amount + (carry ? previous.Left : 0);
            if (limit is { } top) requested = Math.Min(requested, Math.Max(0, top - previous.Used));
        }
        var used = step.Action == TaxRuleActions.Add ? requested : Math.Min(requested, Math.Max(0, left));
        state.Steps[step.Name] = separate
            ? new(previous.Amount + amount, previous.Used + used, month, requested - used)
            : new(amount, used, month, 0);
        _results.Add(new(step.Name, step.Action, step.Place, step.Scope, step.Column, amount, limit, used));
        values.Let(TaxRuleNames.Left, null);
        return step.Action == TaxRuleActions.Add ? -used : used;
    }

    public void Add(TaxStepResult result) => _results.Add(result);

    // Odliczenia od podatku w kolejności kroków; wynik — podatek po odliczeniach.
    public decimal Tax(decimal gross)
    {
        var left = gross;
        foreach (var step in Rules.Steps.Where(x => x.Place == TaxRulePlaces.Tax))
        {
            values.Let(TaxRuleNames.Tax, left);
            left -= Run(step, left);
        }
        values.Let(TaxRuleNames.Tax, null);
        return left;
    }

    // Informacja o kwocie ponad limit — tylko gdy rzeczywiście coś odpadło.
    public IEnumerable<string> OverLimit() => _results.Where(x => x.Limit is { } limit && x.Amount > limit)
        .Select(x => $"{x.Name}: ponad limit {Money(x.Limit!.Value)} nie jest {(x.Action == TaxRuleActions.Add ? "doliczana" : "odliczana")} kwota {Money(x.Amount - x.Limit.Value)}.");

    public static string Money(decimal value) => value.ToString("#,##0.00", CultureInfo.GetCultureInfo("pl-PL")) + " zł";

    // Własne dane roku. Brak wpisu wstrzymuje wynik; wielkości miesięczne sumują się od pierwszego miesiąca rozliczenia.
    public static decimal? Own(TaxRuleSet rules, TaxOwnAmount[]? own, int first, string name, int from, int to)
    {
        if (rules.OwnData.FirstOrDefault(x => x.Name == name) is not { } definition) return null;
        TaxFormulaException Missing(string period) => new($"brakuje danych „{definition.Description}”{period} — wpisz je w widoku „Własne dane”");
        if (!definition.Monthly) return (own?.FirstOrDefault(x => x.Name == name && x.Month is null) ?? throw Missing("")).Amount;
        decimal sum = 0;
        for (var month = Math.Max(from, first); month <= to; month++)
            sum += (own?.FirstOrDefault(x => x.Name == name && x.Month == month) ?? throw Missing($" za miesiąc {month:00}")).Amount;
        return sum;
    }
}
