using Vatowiec.SharedContracts;

namespace Vatowiec.Core.Infrastructure.Persistence;

// ADR-086 §5: próbne przeliczenie — rozliczenie roku każdego właściciela według reguł obowiązujących i według reguł z nowym zestawem.
// Niczego nie zapisuje; liczą te same usługi co ekrany rozliczeń.
public sealed class TaxRuleTrialService(CompanyDbContext db, TimeProvider clock)
{
    private sealed record Result(int Period, decimal Tax, decimal? Due, string[] Blocking);

    public async Task<TaxRuleTrialResponse> Run(TaxRuleSet set, TaxRuleBook now, TaxRuleBook with, int year, CancellationToken ct)
    {
        if (set.Form == AssetRules.Form) return new(year, [], "Zestaw środków trwałych nie zmienia podatku — plan odpisów pokazuje karta środka.");
        var owners = await new TaxItemStore(db, clock).Owners(ct);
        if (owners.Length == 0) return new(year, [], "Firma nie ma podatnika — kontaktu „Właściciel” na karcie własnej firmy.");
        var rows = new List<TaxRuleTrialRow>();
        var problems = new List<string>();
        foreach (var owner in owners)
        {
            var (before, problem) = await Year(set.Form, now, year, owner.ContactId, ct);
            var (after, newProblem) = await Year(set.Form, with, year, owner.ContactId, ct);
            if (newProblem is not null) problems.Add($"{owner.Name}: {newProblem}");
            foreach (var period in after)
            {
                var old = before.SingleOrDefault(x => x.Period == period.Period);
                rows.Add(new(owner.Name, period.Period, old is { Due: not null } ? old.Tax : null, old?.Due, period.Due is null ? null : period.Tax, period.Due,
                    period.Blocking.Length > 0 ? string.Join(" ", period.Blocking) : old is null ? problem ?? "Dotąd bez reguł." : null));
            }
        }
        return new(year, [.. rows], problems.Count == 0 ? null : string.Join(" ", problems));
    }

    private async Task<(Result[] Periods, string? Problem)> Year(string form, TaxRuleBook book, int year, int contactId, CancellationToken ct)
    {
        if (form == IncomeTaxForms.LumpSum)
        {
            var data = await new LumpSumService(db, clock, book).Year(year, contactId, ct);
            return ([.. data.Periods.Select(x => new Result(x.Values.Period, x.Values.Tax, x.Values.Due, x.Values.Blocking))], data.Problem);
        }
        var pit = await new IncomeTaxService(db, clock, book).Year(year, contactId, null, ct);
        return pit.Form is { } current && current != form
            ? ([], $"forma w {year} r. to „{IncomeTaxForms.Label(current)}”, a zestaw dotyczy formy „{IncomeTaxForms.Label(form)}”.")
            : ([.. pit.Periods.Select(x => new Result(x.Values.Period, x.Values.Tax, x.Values.Due, x.Values.Blocking))], pit.Problem);
    }
}
