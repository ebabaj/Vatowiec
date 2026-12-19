using System.Text.Json;
using Microsoft.EntityFrameworkCore;
using Vatowiec.Core.Application;
using Vatowiec.Core.Domain;
using Vatowiec.SharedContracts;

namespace Vatowiec.Core.Infrastructure.Persistence;

// ADR-086 §4–§5: reguły podatkowe instalacji w bazie systemowej. Odczyt (Book) osobno od danych firmy — bez łączenia baz. Zapis: szkic
// dowolnie niepełny, zatwierdzenie po sprawdzeniu treści, przykładów i okresów; zatwierdzonego zestawu się nie zmienia, tylko zastępuje
// jego poprawioną kopią albo usuwa (wracają reguły programu). Zmiany obowiązujących reguł mają niezmienną historię.
public sealed class TaxRuleStore(SystemDbContext system, TimeProvider clock)
{
    private static readonly JsonSerializerOptions Json = new(JsonSerializerDefaults.Web);
    public const string OwnVersion = "WLASNE-";

    public static string Write(TaxRuleSet set) => JsonSerializer.Serialize(set, Json);

    public static TaxRuleSet? Read(string? json) => json is null ? null : JsonSerializer.Deserialize<TaxRuleSet>(json, Json);

    private static TaxRuleSet Set(TaxRuleSetEntry x) => Read(x.ContentJson)! with { Version = OwnVersion + x.Id };

    private static VatEntryException Error(int status, string code, string message) => new(status, code, message);

    // Reguły obowiązujące: własne zatwierdzone i reguły programu.
    public static async Task<TaxRuleBook> Book(SystemDbContext system, CancellationToken ct) =>
        new((await system.TaxRuleSets.AsNoTracking().Where(x => x.Status == TaxRuleSetEntry.Approved).ToListAsync(ct)).Select(Set));

    // Reguły po zatwierdzeniu zestawu — do próbnego przeliczenia.
    public async Task<(TaxRuleSet Set, TaxRuleBook Now, TaxRuleBook With)> Trial(int id, CancellationToken ct)
    {
        var entry = await Find(id, ct);
        var approved = await system.TaxRuleSets.AsNoTracking().Where(x => x.Status == TaxRuleSetEntry.Approved).ToListAsync(ct);
        var set = Set(entry);
        if (TaxRuleValidator.Validate(set) is { Length: > 0 } problems) throw Error(409, "tax_rules_invalid", "Najpierw popraw zestaw: " + problems[0]);
        return (set, new(approved.Select(Set)), new([set, .. approved.Where(x => x.Id != id && x.Id != entry.ReplacesId).Select(Set)]));
    }

    private async Task<TaxRuleSetEntry> Find(int id, CancellationToken ct) =>
        await system.TaxRuleSets.SingleOrDefaultAsync(x => x.Id == id, ct) ?? throw Error(404, "tax_rules_not_found", "Nie ma już tego zestawu reguł. Odśwież listę.");

    private static TaxRuleSetSummary Summary(TaxRuleSetEntry x, TaxRuleSet set) => new(x.Id, set.Form, set.FromPeriod, set.ToPeriod, set.Name, set.Version, set.Source,
        x.Status, false, x.UpdatedAtUtc, x.UpdatedBy, x.ReplacesId);

    private static TaxRuleSetDetails Details(TaxRuleSetEntry x)
    {
        var set = Set(x);
        return new(Summary(x, set), set, TaxRuleValidator.Validate(set), Examples(set), Convert.ToBase64String(x.RowVersion));
    }

    // Przykłady liczy się tylko dla poprawnej treści — inaczej powtarzałyby te same błędy.
    private static TaxRuleExampleResult[] Examples(TaxRuleSet set) =>
        TaxRuleValidator.Validate(set).Length == 0 ? TaxRuleExamples.Run(set) : [.. set.Examples.Select(_ => new TaxRuleExampleResult(null, "Najpierw popraw uwagi do zestawu."))];

    private static TaxRuleSet BuiltIn(string? form, string? version) =>
        TaxRuleDefaults.All.SingleOrDefault(x => x.Form == form && x.Version == version) ?? throw Error(404, "tax_rules_not_found", "Nie ma takiego zestawu reguł programu.");

    public async Task<TaxRuleSetSummary[]> List(CancellationToken ct)
    {
        var own = (await system.TaxRuleSets.AsNoTracking().ToListAsync(ct)).Select(x => Summary(x, Set(x))).ToArray();
        return [.. own.Concat(TaxRuleDefaults.All.Select(x => new TaxRuleSetSummary(null, x.Form, x.FromPeriod, x.ToPeriod, x.Name, x.Version, x.Source, TaxRuleStatuses.BuiltIn,
                own.Any(o => o.Status == TaxRuleStatuses.Approved && o.Form == x.Form && o.FromPeriod <= x.ToPeriod && x.FromPeriod <= o.ToPeriod))))
            .OrderByDescending(x => x.FromPeriod).ThenBy(x => Array.IndexOf(TaxRuleValidator.Forms, x.Form)).ThenBy(x => x.Status == TaxRuleStatuses.BuiltIn).ThenBy(x => x.Id)];
    }

    public async Task<TaxRuleSetDetails> Details(int id, CancellationToken ct) => Details(await Find(id, ct));

    public static TaxRuleSetDetails BuiltInDetails(string? form, string? version)
    {
        var x = BuiltIn(form, version);
        return new(new(null, x.Form, x.FromPeriod, x.ToPeriod, x.Name, x.Version, x.Source, TaxRuleStatuses.BuiltIn), x, [], Examples(x));
    }

    // --- Zapis ---

    private async Task<T> Locked<T>(Func<Task<T>> action, CancellationToken ct)
    {
        await using var transaction = await system.Database.BeginTransactionAsync(ct);
        await SqlAppLock.AcquireOperation(system.Database, "TaxRules", "Tax rules lock unavailable", 10000, ct);
        var result = await action();
        await system.SaveChangesAsync(ct);
        await transaction.CommitAsync(ct);
        return result;
    }

    private async Task<TaxRuleSetEntry> Current(int id, string? rowVersion, CancellationToken ct)
    {
        var entry = await Find(id, ct);
        if (Convert.ToBase64String(entry.RowVersion) != rowVersion) throw Error(409, "tax_rules_stale", "Ktoś zmienił ten zestaw reguł. Odśwież go i ponów zmianę.");
        return entry;
    }

    private void Audit(int id, string operation, VatEntryActor actor, string? before, string? after) =>
        system.TaxRuleSetChanges.Add(new(id, operation, actor.Id, actor.Issuer, actor.Name, clock.GetUtcNow(), before, after));

    // Szkic z istniejącego zestawu. Kopia na następny rok obejmuje cały rok po końcu zestawu i niczego nie zastępuje.
    public async Task<TaxRuleSetDetails> Copy(TaxRuleCopyRequest? request, VatEntryActor actor, CancellationToken ct)
    {
        var source = request?.SourceId is { } id ? await Find(id, ct) : null;
        var set = source is null ? BuiltIn(request?.Form, request?.Version) : Set(source);
        if (request!.NextYear)
        {
            var year = set.ToPeriod / 100 + 1;
            var old = (set.ToPeriod / 100).ToString(System.Globalization.CultureInfo.InvariantCulture);
            var text = year.ToString(System.Globalization.CultureInfo.InvariantCulture);
            set = set with
            {
                FromPeriod = year * 100 + 1,
                ToPeriod = year * 100 + 12,
                Name = set.FromPeriod % 100 == 1 && set.FromPeriod / 100 == set.ToPeriod / 100 && set.Name.Contains(old, StringComparison.Ordinal) ? set.Name.Replace(old, text, StringComparison.Ordinal) : $"{TaxRuleValidator.FormLabel(set.Form)} {text}",
                Notes = $"Skopiowano z „{set.Name}” — sprawdź stawki, progi i limity na {text} r. oraz źródło prawne."
            };
        }
        return Details(await Locked(async () =>
        {
            var entry = new TaxRuleSetEntry(set.Form, set.FromPeriod, set.ToPeriod, set.Name, Write(set with { Version = "" }),
                !request.NextYear && source is { Status: TaxRuleSetEntry.Approved } ? source.Id : null, clock.GetUtcNow(), actor.Name);
            system.TaxRuleSets.Add(entry);
            await system.SaveChangesAsync(ct);
            Audit(entry.Id, "Create", actor, null, entry.ContentJson);
            return entry;
        }, ct));
    }

    // Zapis szkicu: treść może być jeszcze niepełna — uwagi wracają w odpowiedzi, a wstrzymują dopiero zatwierdzenie.
    public async Task<TaxRuleSetDetails> Save(int id, TaxRuleWriteRequest? request, VatEntryActor actor, CancellationToken ct)
    {
        if (request?.Set is not { } value) throw new VatEntryException(400, "validation_failed", "Brak treści zestawu.", new() { ["Set"] = ["Brak treści zestawu."] });
        var set = Complete(value) with { Version = "" };
        var json = Write(set);
        if (json.Length > 500_000 || set.Form.Length > 16 || set.Name.Length > 200)
            throw new VatEntryException(400, "validation_failed", "Zestaw jest za duży albo ma za długą nazwę (najwyżej 200 znaków).", new() { ["Set"] = ["Za duży zestaw."] });
        return Details(await Locked(async () =>
        {
            var entry = await Current(id, request.RowVersion, ct);
            if (entry.Status != TaxRuleSetEntry.Draft) throw Error(409, "tax_rules_approved", "Zestaw jest zatwierdzony — nie zmienia się go. Użyj „Popraw”, żeby przygotować zmienioną kopię.");
            entry.Change(set.Form, set.FromPeriod, set.ToPeriod, set.Name, json, clock.GetUtcNow(), actor.Name);
            return entry;
        }, ct));
    }

    // Brakujące części treści z żądania (null) stają się puste — dalej pilnuje ich walidator.
    private static TaxRuleSet Complete(TaxRuleSet x) => x with
    {
        Form = x.Form ?? "",
        Name = (x.Name ?? "").Trim(),
        Source = (x.Source ?? "").Trim(),
        LastPaymentDate = x.LastPaymentDate ?? "",
        Rates = [.. (x.Rates ?? []).OfType<TaxRuleRate>()],
        Parameters = [.. (x.Parameters ?? []).OfType<TaxRuleParameter>().Select(p => p with { Name = p.Name ?? "", Formula = p.Formula ?? "" })],
        Steps = [.. (x.Steps ?? []).OfType<TaxRuleStep>().Select(s => s with { Name = s.Name ?? "", Action = s.Action ?? "", Place = s.Place ?? "", Scope = s.Scope ?? "", Column = s.Column ?? "" })],
        OwnData = [.. (x.OwnData ?? []).OfType<TaxRuleOwnData>().Select(o => o with { Name = o.Name ?? "", Description = o.Description ?? "" })],
        Examples = [.. (x.Examples ?? []).OfType<TaxRuleExample>().Select(e => e with { Name = e.Name ?? "", Data = e.Data ?? "" })]
    };

    // Zatwierdzenie: bez uwag, przykłady wychodzą co do złotego, okresy nie zachodzą na inny własny zestaw. Szkic poprawiający zestaw
    // obowiązujący zastępuje go w tej samej transakcji.
    public async Task<TaxRuleSetDetails> Approve(int id, TaxRuleVersionRequest? request, VatEntryActor actor, CancellationToken ct) => Details(await Locked(async () =>
    {
        var entry = await Current(id, request?.RowVersion, ct);
        if (entry.Status != TaxRuleSetEntry.Draft) return entry;
        var set = Set(entry);
        if (TaxRuleValidator.Validate(set) is { Length: > 0 } problems) throw Error(409, "tax_rules_invalid", "Zestawu nie można jeszcze zatwierdzić. " + string.Join(" ", problems.Take(3)));
        var wrong = TaxRuleExamples.Run(set).Zip(set.Examples).FirstOrDefault(x => x.First.Tax != x.Second.Tax);
        if (wrong is ({ } result, { } example))
            throw Error(409, "tax_rules_example", $"Przykład „{example.Name}” nie wychodzi: " + (result.Problem ?? $"oczekiwano {TaxStepRunner.Money(example.Tax)}, a wychodzi {TaxStepRunner.Money(result.Tax ?? 0)}."));
        TaxRuleSetEntry? replaced = null;
        if (entry.ReplacesId is { } old)
            replaced = await system.TaxRuleSets.SingleOrDefaultAsync(x => x.Id == old && x.Status == TaxRuleSetEntry.Approved, ct);
        var other = await system.TaxRuleSets.AsNoTracking().Where(x => x.Status == TaxRuleSetEntry.Approved && x.Form == set.Form && x.FromPeriod <= set.ToPeriod && x.ToPeriod >= set.FromPeriod).ToListAsync(ct);
        if (other.FirstOrDefault(x => x.Id != replaced?.Id) is { } overlap)
            throw Error(409, "tax_rules_overlap", $"Okresy zachodzą na obowiązujący własny zestaw „{overlap.Name}” ({Set(overlap).Periods}). Zmień okresy albo najpierw usuń tamten zestaw.");
        if (replaced is not null)
        {
            Audit(replaced.Id, "Replace", actor, replaced.ContentJson, null);
            system.TaxRuleSets.Remove(replaced);
        }
        Audit(entry.Id, "Approve", actor, replaced?.ContentJson, entry.ContentJson);
        entry.Approve(clock.GetUtcNow(), actor.Name);
        return entry;
    }, ct));

    // Usunięcie szkicu albo własnego zestawu — dla jego okresów wracają reguły programu. Zapisane rozliczenia mają kopię reguł.
    public Task Delete(int id, string? rowVersion, VatEntryActor actor, CancellationToken ct) => Locked(async () =>
    {
        var entry = await Current(id, rowVersion, ct);
        Audit(entry.Id, entry.Status == TaxRuleSetEntry.Approved ? "Withdraw" : "DeleteDraft", actor, entry.ContentJson, null);
        system.TaxRuleSets.Remove(entry);
        return true;
    }, ct);
}
