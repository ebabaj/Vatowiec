using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using Microsoft.EntityFrameworkCore;
using Vatowiec.Core.Application;
using Vatowiec.Core.Application.Legacy;
using Vatowiec.Core.Domain;
using Vatowiec.Core.Infrastructure.Contractors;
using Vatowiec.Core.Infrastructure.Persistence;
using Vatowiec.SharedContracts;

namespace Vatowiec.Core.Infrastructure.Imports;

// Reguły numerów wspólne z kartoteką: numery podatkowe według reguł z bazy systemowej, REGON/KRS/PESEL, rachunki — IBankAccountValidator.
public sealed class LegacyNumberRules(SystemDbContext system, TaxIdentifierValidator taxIds, IBankAccountValidator accounts, TimeProvider clock)
{
    public bool IsAccountValid(string number) => accounts.Validate(number).Status == BankAccountStatus.ValidIban;

    // Także kody wycofane ze słownika MF — w starych danych mogą być dawne urzędy.
    public async Task<Dictionary<string, string>> TaxOffices(CancellationToken ct) => await system.TaxOffices.AsNoTracking().ToDictionaryAsync(x => x.Code, x => x.Name, StringComparer.Ordinal, ct);

    public async Task<LegacyNumberCheck> Load(CancellationToken ct)
    {
        var schemes = await system.TaxIdentifierSchemes.AsNoTracking().ToListAsync(ct);
        var date = PolishTime.Today(clock);
        return (field, value, country) =>
        {
            var x = field is "TaxId" or "VatEuId" ? taxIds.Assess(field, value, country, schemes, date) : StandardIdentifiers.Assess(field, value);
            var label = field switch { "TaxId" => "Numer podatkowy", "VatEuId" => "Numer VAT UE", "Regon" => "REGON", "Krs" => "KRS", _ => "PESEL" };
            return (x.Normalized, x.Status == "Invalid" ? $"{label}: {x.Message}" : null);
        };
    }
}

// ADR-080 §4.4: kontrahenci starego programu — plan, decyzje i przeniesienie. Istniejących kontrahentów import nie zmienia; jedyny wyjątek to nadanie kodu
// kontrahentowi, który go nie ma (§9 pkt 3).
public sealed class LegacyContractorService(CompanyDbContext db, LegacyImportService imports, LegacyNumberRules rules, TimeProvider clock, bool canPesel)
{
    internal const string SourceTable = "DK", TargetType = "Contractor", AuditPrefix = "legacy-";
    private const int RegisteredAddress = 1, MailingAddress = 2;
    private static readonly JsonSerializerOptions Json = new(JsonSerializerDefaults.Web);

    private static VatEntryException Error(int status, string code, string message) => new(status, code, message);
    private static VatEntryException Stale() => Error(409, "legacy_plan_stale", "Lista kontrahentów zmieniła się w tym czasie. Odśwież ją i sprawdź jeszcze raz.");

    private sealed record State(LegacyContractorPlan[] Plans, Dictionary<int, LegacyKnownContractor> Known, IReadOnlyDictionary<string, int> Documents, string Token);

    private async Task<State> Plan(LegacyPackage package, int? startYear, CancellationToken ct)
    {
        var documents = await imports.Documents(package, startYear, ct);
        var scope = LegacyScope.Contractors(package, documents);
        var countries = await db.LegacyMappings.AsNoTracking().Where(x => x.Kind == LegacyMappingKinds.Country).ToDictionaryAsync(x => x.SourceKey, x => x.CountryCode!, StringComparer.Ordinal, ct);
        var sources = LegacyContractors.Read(package, countries, await rules.Load(ct), rules.IsAccountValid, canPesel, await rules.TaxOffices(ct));
        var known = await db.Contractors.AsNoTracking().OrderBy(x => x.Id).Select(x => new LegacyKnownContractor(x.Id, x.Code, x.Name, x.TaxId, x.VatEuId, canPesel ? x.Pesel : null)).ToArrayAsync(ct);
        var links = (await db.LegacyRecordLinks.AsNoTracking().Where(x => x.SourceTable == SourceTable).ToListAsync(ct)).Select(x => new LegacyKnownLink(x.SourceKey, x.TargetId, Convert.ToHexString(x.SourceHash))).ToArray();
        // Kontrahentów spoza zakresu lat nie ma na liście i nikt nie czeka na decyzję o nich; przeniesieni wcześniej zostają.
        var moved = links.Select(x => x.Key).ToHashSet(StringComparer.Ordinal);
        if (scope is not null) sources = [.. sources.Where(x => scope.Contains(x.Key) || moved.Contains(x.Key))];
        var decisions = await db.LegacyContractorDecisions.AsNoTracking().ToDictionaryAsync(x => x.SourceKey, x => new LegacyContractorChoice(x.Action, x.ContractorId, x.SameAsKey, x.Code, x.IsVatEu), StringComparer.Ordinal, ct);
        var plans = LegacyContractorPlanner.Plan(sources, known, links, decisions);
        // Skrót planu: to, co użytkownik widzi i zatwierdza. Zmiana kartoteki, decyzji albo danych źródłowych daje inny skrót.
        var token = Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(JsonSerializer.Serialize(plans.Select(x => new { x.Source.Key, Hash = Convert.ToHexString(x.Source.Hash), x.Source.CountryCode, x.State, x.Choice, x.Proposal, x.MovedTo }), Json))));
        return new(plans, known.ToDictionary(x => x.Id), LegacyDocuments.CountByContractor(package, documents), token);
    }

    private static LegacyContractorView Response(State state)
    {
        var names = state.Plans.ToDictionary(x => x.Source.Key, x => x.Source.Name, StringComparer.Ordinal);
        string Existing(int id) => state.Known.GetValueOrDefault(id) is { } x ? x.Code is null ? x.Name : $"{x.Code} — {x.Name}" : $"kontrahent {id}";
        string Text(LegacyContractorChoice x, LegacyContractor source) => x.Action switch
        {
            LegacyContractorActions.Create when x.IsVatEu == true => $"Nowy kontrahent — numer VAT UE {source.SuggestedVatEuId}",
            LegacyContractorActions.Create when x.IsVatEu == false => $"Nowy kontrahent — krajowy numer podatkowy {source.TaxId}",
            LegacyContractorActions.Create => "Nowy kontrahent",
            LegacyContractorActions.Link => $"Istniejący: {Existing(x.ContractorId ?? 0)}",
            LegacyContractorActions.SameAs => $"Ten sam co {x.SameAsKey} — {names.GetValueOrDefault(x.SameAsKey ?? "")}",
            LegacyContractorActions.Skip => "Nie przenoś",
            _ => "Własna firma"
        };
        // Dokumenty pominiętego kontrahenta nie mogą po cichu zostać bez niego — czekają na decyzję.
        string? Remark(LegacyContractorPlan x) => x.State == LegacyContractorStates.Skipped && state.Documents.GetValueOrDefault(x.Source.Key) is > 0 and var count
            ? $"{x.Remark} Jego dokumenty w starym programie ({count}) będą czekać: przywróć kontrahenta albo ich też nie przenoś." : x.Remark;
        return new([.. state.Plans.Select(x => new LegacyContractorRow(x.Source.Key, x.Source.Name, x.Source.ShortName, x.Source.Number, x.Source.CountryCode, x.State, x.Choice, x.Proposal,
            [.. x.Options.Select(o => new LegacyContractorOption(o, Text(o, x.Source)))], x.MovedTo is { } id ? Existing(id) : x.Choice is { } choice ? Text(choice, x.Source) : "", Remark(x), x.IsDecided,
            state.Documents.GetValueOrDefault(x.Source.Key), x.Source.CountryKey, x.Source.CountryKey is { } key ? CountryText(key) : null))], state.Token);
    }

    // Kraj starego programu z klucza odpowiednika: kod i nazwa kraju z kartoteki (LegacyDictionaries.Country).
    private static string CountryText(string key) => string.Join(" ", key.Split('|').Where(x => x.Length > 0)) is { Length: > 0 } text ? text : "(brak)";

    // Import samej kartoteki (§10.12) pokazuje wszystkich kontrahentów starego programu, bez zawężenia do roku początkowego.
    private static int? Scope(LegacyImportBatch batch, bool allYears) => allYears ? null : batch.StartYear;

    public async Task<LegacyContractorView> View(int batchId, CancellationToken ct, bool allYears = false)
    {
        var batch = await imports.Batch(batchId, ct);
        return Response(await Plan(await imports.Package(batch, ct), Scope(batch, allYears), ct));
    }

    // Decyzje wielu kontrahentów jednym zapisem. Choice = null przy kontrahencie nieprzeniesionym cofa decyzję, przy zmienionym w starym programie potwierdza zmianę.
    public async Task<LegacyContractorView> Decide(int batchId, LegacyContractorDecisions? value, VatEntryActor actor, CancellationToken ct)
    {
        if (value?.Items is not { Length: > 0 and <= 20000 } items || items.Any(x => string.IsNullOrEmpty(x?.Key)) || items.Select(x => x.Key).Distinct(StringComparer.Ordinal).Count() != items.Length)
            throw Error(400, "validation_failed", "Wskaż kontrahentów, każdego raz.");
        var batch = await imports.Batch(batchId, ct);
        var package = await imports.Package(batch, ct);
        await using var transaction = await db.Database.BeginTransactionAsync(ct);
        await imports.Lock(batchId, ct);
        var state = await Plan(package, Scope(batch, value.AllYears), ct);
        if (state.Token != value.PlanToken) throw Stale();
        var plans = state.Plans.ToDictionary(x => x.Source.Key, StringComparer.Ordinal);
        var rows = await db.LegacyContractorDecisions.ToDictionaryAsync(x => x.SourceKey, StringComparer.Ordinal, ct);
        var links = await db.LegacyRecordLinks.Where(x => x.SourceTable == SourceTable).ToDictionaryAsync(x => x.SourceKey, StringComparer.Ordinal, ct);
        var changed = new List<(LegacyContractorDecision Row, string? Before)>();
        var audit = new TaxItemStore(db, clock);
        foreach (var (key, choice) in items)
        {
            if (plans.GetValueOrDefault(key) is not { } plan || key == LegacyRows.OwnCompany) throw Error(400, "validation_failed", $"Kontrahenta {key} nie można zmienić.");
            if (plan.MovedTo is not null)
            {
                if (plan.State != LegacyContractorStates.Changed || choice is not null) throw Error(409, "legacy_contractor_moved", $"Kontrahent {key} jest już przeniesiony.");
                var link = links[key];
                var old = JsonSerializer.Serialize(new { SourceHash = Convert.ToHexString(link.SourceHash) }, Json);
                (link.SourceHash, link.ImportBatchId) = (plan.Source.Hash, batch.Id);
                audit.Audit("LegacyRecordLink", link.Id, actor, old, JsonSerializer.Serialize(new { SourceHash = Convert.ToHexString(link.SourceHash) }, Json));
                continue;
            }
            var row = rows.GetValueOrDefault(key);
            var before = row is null ? null : Snapshot(row);
            if (choice is null)
            {
                if (row is null) continue;
                audit.Audit("LegacyContractorDecision", row.Id, actor, before, null);
                db.LegacyContractorDecisions.Remove(row);
                continue;
            }
            var code = string.IsNullOrWhiteSpace(choice.Code) || choice.Action is LegacyContractorActions.SameAs or LegacyContractorActions.Skip ? null : choice.Code.Trim().ToUpperInvariant();
            if (code?.Length > 64) throw Error(400, "validation_failed", $"Kontrahent {key}: kod ma najwyżej 64 znaki.");
            // Tylko możliwości pokazane na liście: nowy, istniejący o tym numerze albo nazwie, ten sam co inny kontrahent starego programu, „nie przenoś”.
            if (!plan.Options.Contains(choice with { Code = null })) throw Error(400, "validation_failed", $"Kontrahent {key}: wybierz jedną z możliwości z listy.");
            if (row is null) db.LegacyContractorDecisions.Add(row = new LegacyContractorDecision { SourceKey = key });
            (row.Action, row.ContractorId, row.SameAsKey, row.Code, row.IsVatEu) = (choice.Action, choice.ContractorId, choice.SameAsKey, code, choice.IsVatEu);
            changed.Add((row, before));
        }
        await db.SaveChangesAsync(ct);
        foreach (var (row, before) in changed) audit.Audit("LegacyContractorDecision", row.Id, actor, before, Snapshot(row));
        await db.SaveChangesAsync(ct);
        var result = Response(await Plan(package, Scope(batch, value.AllYears), ct));
        await transaction.CommitAsync(ct);
        return result;
    }

    private static string Snapshot(LegacyContractorDecision x) => JsonSerializer.Serialize(new { x.SourceKey, x.Action, x.ContractorId, x.SameAsKey, x.Code, x.IsVatEu }, Json);

    // Przenosi gotowych (z Keys — tylko wskazanych); czekający na decyzję albo kraj zostają. Powtórzone żądanie nie utworzy drugiego kontrahenta — po przeniesieniu
    // zmienia się skrót planu. „Ten sam co” wskazanego idzie z nim: bez tamtego nie wiadomo, do kogo go dołączyć.
    public async Task<LegacyContractorMoved> Move(int batchId, LegacyContractorMove? value, VatEntryActor actor, CancellationToken ct)
    {
        var batch = await imports.Batch(batchId, ct);
        var package = await imports.Package(batch, ct);
        await using var transaction = await db.Database.BeginTransactionAsync(ct);
        await imports.Lock(batchId, ct);
        await CompanyWriteLock.Acquire(db, "DocumentCreate", ct); // pozostałe importy też zakładają kontrahentów
        var allYears = value?.AllYears == true;
        var state = await Plan(package, Scope(batch, allYears), ct);
        if (state.Token != value?.PlanToken) throw Stale();
        var ready = state.Plans.Where(x => x.State == LegacyContractorStates.Ready).ToArray();
        if (value!.Keys is { } keys)
        {
            if (keys.Length is 0 or > 20000) throw Error(400, "validation_failed", "Zaznacz kontrahentów do przeniesienia.");
            var wanted = keys.ToHashSet(StringComparer.Ordinal);
            var moved = state.Plans.Where(x => x.MovedTo is not null).Select(x => x.Source.Key).ToHashSet(StringComparer.Ordinal);
            ready = [.. ready.Where(x => wanted.Contains(x.Source.Key))];
            // „Ten sam co” kontrahent, który nie jest przeniesiony ani nie przenosi się teraz, czeka.
            var going = ready.Select(x => x.Source.Key).ToHashSet(StringComparer.Ordinal);
            ready = [.. ready.Where(x => x.Choice!.Action != LegacyContractorActions.SameAs || moved.Contains(x.Choice.SameAsKey!) || going.Contains(x.Choice.SameAsKey!))];
        }
        if (ready.Length == 0) throw Error(409, "legacy_nothing_ready", value.Keys is null ? "Nie ma kontrahentów gotowych do przeniesienia."
            : "Wśród zaznaczonych nie ma kontrahentów gotowych do przeniesienia. Kontrahenci „do decyzji” i „czeka” potrzebują najpierw decyzji albo kraju.");

        var now = clock.GetUtcNow();
        var correlation = AuditPrefix + actor.CorrelationId;
        if (correlation.Length > 128) correlation = correlation[..128];
        ContractorChange Change(int contractorId, string? before, string after, string type = "Contractor", int? id = null, string? warning = null) =>
            new(contractorId, actor.Id, actor.Issuer, actor.Name, now, correlation, before, after, type, id, warning, ContractorSnapshots.Version);

        var targets = state.Plans.Where(x => x.MovedTo is not null).ToDictionary(x => x.Source.Key, x => x.MovedTo!.Value, StringComparer.Ordinal);
        var created = new List<(LegacyContractor Source, Contractor Row)>();
        foreach (var (source, choice) in ready.Where(x => x.Choice!.Action == LegacyContractorActions.Create).Select(x => (x.Source, x.Choice!)))
        {
            var (taxId, vatEuId) = choice.IsVatEu == true ? (null, source.SuggestedVatEuId) : (source.TaxId, source.VatEuId);
            var row = new Contractor(choice.Code, source.Names[0].Name, source.CountryCode!, taxId, vatEuId);
            row.SetStandardIdentifiers(source.Regon, source.Krs, null, source.Pesel);
            if (!source.IsActive) row.Update(row.Code, row.Name, row.CountryCode, false);
            db.Contractors.Add(row);
            created.Add((source, row));
        }
        var coded = ready.Where(x => x.Choice is { Action: LegacyContractorActions.Link, Code: not null }).ToDictionary(x => x.Choice!.ContractorId!.Value, x => x.Choice!.Code!);
        var existing = await db.Contractors.Where(x => coded.Keys.Contains(x.Id)).ToListAsync(ct);
        foreach (var row in existing)
        {
            var before = ContractorSnapshots.Json(row);
            row.Update(coded[row.Id], row.Name, row.CountryCode, row.IsActive);
            db.ContractorChanges.Add(Change(row.Id, before, ContractorSnapshots.Json(row)));
        }
        await db.SaveChangesAsync(ct);

        var currencies = (await db.Currencies.AsNoTracking().Select(x => x.Code).ToListAsync(ct)).ToHashSet(StringComparer.Ordinal);
        var details = created.SelectMany(x => Details(x.Source, x.Row, currencies).Select(d => (x.Row.Id, Entity: d))).ToArray();
        db.AddRange(details.Select(x => x.Entity));
        await db.SaveChangesAsync(ct);

        foreach (var (source, row) in created)
        {
            targets.Add(source.Key, row.Id);
            db.ContractorChanges.Add(Change(row.Id, null, ContractorSnapshots.Json(row), warning: source.Warnings.Length == 0 ? null : JsonSerializer.Serialize(new { source.Warnings }, Json)));
        }
        foreach (var (contractorId, entity) in details)
            db.ContractorChanges.Add(entity is ContractorName name
                ? Change(contractorId, null, JsonSerializer.Serialize(new { name.Id, name.ContractorId, name.ValidFrom, name.Name }), "ContractorName", name.Id)
                : Change(contractorId, null, ContractorDetailMapping.Snapshot(entity), entity.GetType().Name, ContractorDetailMapping.Id(entity)));
        foreach (var plan in ready.Where(x => x.Choice!.ContractorId is not null)) targets.Add(plan.Source.Key, plan.Choice!.ContractorId!.Value);
        foreach (var plan in ready.Where(x => x.Choice!.Action == LegacyContractorActions.SameAs)) targets.Add(plan.Source.Key, targets[plan.Choice!.SameAsKey!]);
        db.LegacyRecordLinks.AddRange(ready.Select(x => new LegacyRecordLink
        {
            SourceTable = SourceTable,
            SourceKey = x.Source.Key,
            SourceHash = x.Source.Hash,
            TargetType = TargetType,
            TargetId = targets[x.Source.Key],
            IsCreated = x.Choice!.Action == LegacyContractorActions.Create,
            ImportBatchId = batch.Id
        }));
        await LegacyOwnFields.Fill(db, package, await LegacyOwnFields.Decisions(db, ct), SourceTable, created.ToDictionary(x => x.Source.Key, x => x.Row.Id, StringComparer.Ordinal), new HashSet<int>(),
            actor with { CorrelationId = correlation }, now, ct);
        await db.SaveChangesAsync(ct);
        var result = Response(await Plan(package, Scope(batch, allYears), ct));
        await transaction.CommitAsync(ct);
        return new(created.Count, ready.Length - created.Count, result);
    }

    // Pozycje karty nowego kontrahenta: dalsze wersje nazwy, adresy (preferowany jest najnowszy rejestrowy), rachunki (bez domyślnego — ADR-066) i kontakt.
    private static IEnumerable<object> Details(LegacyContractor source, Contractor row, HashSet<string> currencies)
    {
        foreach (var name in source.Names.Skip(1)) yield return new ContractorName(row.Id, name.ValidFrom!.Value, name.Name);
        var latest = source.Addresses.LastOrDefault(x => !x.IsMailing);
        foreach (var x in source.Addresses)
            yield return new ContractorAddress(row.Id, x.IsMailing ? MailingAddress : RegisteredAddress)
            {
                Street = x.Street,
                BuildingNo = x.BuildingNo,
                ApartmentNo = x.ApartmentNo,
                PostalCode = x.PostalCode,
                City = x.City,
                Region = x.Region,
                CountryCode = row.CountryCode,
                ValidFrom = x.ValidFrom,
                IsDefault = x.IsMailing || x == latest
            };
        foreach (var x in source.Accounts) yield return new ContractorBankAccount(row.Id, x.Number, x.CurrencyCode is { } code && currencies.Contains(code) ? code : null);
        if (source.Contact is { } contact)
            yield return new ContractorContact(row.Id, contact.Name) { FirstName = contact.FirstName, Email = contact.Email, Phone = contact.Phone, Notes = contact.Notes };
    }
}
