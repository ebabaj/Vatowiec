using System.Security.Cryptography;
using System.Text.Json;
using Microsoft.EntityFrameworkCore;
using Vatowiec.Core.Application;
using Vatowiec.Core.Domain;
using Vatowiec.Core.Infrastructure.Persistence.Files;
using Vatowiec.SharedContracts;

namespace Vatowiec.Core.Infrastructure.Persistence;

// ADR-096: informacja podsumowująca VAT-UE i korekta VAT-UEK — dane z ewidencji VAT miesiąca, „było” z plików złożonych wcześniej,
// decyzje użytkownika przy dokumentach. Liczy EuSummaryCalculator, plik buduje EuSummaryFile (Core.Application), zapis — DeclarationService.AddGenerated.
public sealed class EuSummaryService(CompanyDbContext db, SystemDbContext system, CompanyFileStorage files, TaxIdentifierValidator validator, TimeProvider clock)
{
    private const string RecordType = "EuSummaryDecision";
    private static readonly JsonSerializerOptions Json = new(JsonSerializerDefaults.Web);

    private static DeclarationException Error(int status, string code, string message) => new(status, code, message);

    private sealed record Composed(EuSummaryResult Result, string? Form, Declaration? Corrects, string[] FiledNumbers, IReadOnlyList<EuSummaryChange> Changes,
        EuSummaryBuild? Build, List<string> Errors, List<string> Warnings, Declaration[] Unsent)
    {
        public string? Fingerprint => Build?.Content is { } content ? Convert.ToHexString(SHA256.HashData(content)) : null;
    }

    private async Task<Composed> Compose(int period, CancellationToken ct)
    {
        if (!TablePeriods.ValidMonth(period)) throw Error(400, "validation_failed", "Miesiąc w postaci RRRRMM.");
        var (errors, warnings) = (new List<string>(), new List<string>());
        // Podatek należny od nabyć jest w ewidencji po stronie sprzedaży, więc wszystkie części biorą się z tej strony.
        var source = (await JpkVatFileService.Entries(db, [period], ct)).Where(x => x.Register == VatRegisterKind.Sale).ToList();
        var documentIds = source.Select(x => x.DocumentId).Distinct().ToArray();
        var triangular = (await (from d in db.DocumentDescriptions.AsNoTracking()
                                 join k in db.DocumentDescriptionKinds.AsNoTracking() on d.DescriptionKindId equals k.Id
                                 where k.Code == "TRIANGULAR" && documentIds.Contains(d.DocumentId)
                                 select d.DocumentId).Distinct().ToListAsync(ct)).ToHashSet();
        var choices = await db.EuSummaryDecisions.AsNoTracking().Where(x => documentIds.Contains(x.DocumentId)).ToListAsync(ct);
        var rules = await system.TaxIdentifierSchemes.AsNoTracking().ToListAsync(ct);
        var today = PolishTime.Today(clock);
        var problems = source.Select(x => (x.VatEuId, x.CountryCode)).Distinct().ToDictionary(x => x, x =>
            validator.Assess("VatEuId", x.VatEuId, (x.CountryCode ?? "").Trim().ToUpperInvariant(), rules, today) is { Status: "Invalid" } bad ? bad.Message : null);
        var entries = source.Select(x => new EuSummaryEntry(x.DocumentId, x.DocumentNumber, x.IssueDate, x.ContractorId, x.Name, x.VatEuId, problems[(x.VatEuId, x.CountryCode)],
            triangular.Contains(x.DocumentId), x.Markers, x.Amounts));

        var stored = await db.Declarations.AsNoTracking().Where(x => x.Period == period && EuSummaryForms.All.Contains(x.FormCode)).ToListAsync(ct);
        var filed = stored.Where(x => JpkVatFileService.Submitted.Contains(x.Status)).OrderBy(x => x.FormCode == EuSummaryForms.Summary ? 0 : 1)
            .ThenBy(x => x.SentAtUtc ?? x.CreatedAtUtc).ThenBy(x => x.Id).ToList();
        var positions = await Filed(filed, errors, warnings, ct);

        var result = EuSummaryCalculator.Calculate(entries, choices.Select(x => new EuSummaryChoice(x.DocumentId, x.Part, x.IsIncluded, x.Reason, Convert.ToBase64String(x.RowVersion))), positions);
        errors.AddRange(result.Errors);
        warnings.AddRange(result.Warnings);
        IReadOnlyList<EuSummaryChange> changes = filed.Count == 0 ? [.. result.Positions.Select(x => new EuSummaryChange(x.Key, null, x.Value))]
            : EuSummaryCalculator.Changes(positions, result.Positions);
        var form = changes.Count == 0 ? null : filed.Count == 0 ? EuSummaryForms.Summary : EuSummaryForms.Correction;
        EuSummaryBuild? build = null;
        if (form is not null && errors.Count == 0)
        {
            var office = await db.CompanyProfiles.AsNoTracking().Select(x => x.VatTaxOfficeCode).SingleAsync(ct);
            build = EuSummaryFile.Build(form, period, office, await JpkSubjectReader.Read(db, TablePeriods.Next(period).AddDays(-1), ct), changes);
            errors.AddRange(build.Errors);
        }
        await Notes(period, result, warnings, ct);
        return new(result, form, filed.LastOrDefault(), [.. filed.Select(x => x.DocumentNumber ?? $"{x.FormCode} (pozycja {x.Id})")], changes, build, errors, warnings,
            [.. stored.Where(x => x.Status == DeclarationStatus.Created)]);
    }

    // Stan złożony (§3 pkt 5): VAT-UE i kolejne VAT-UEK ze statusem wysłany, przetwarzany albo przyjęty. Czego nie da się odczytać, wstrzymuje plik.
    private async Task<IReadOnlyDictionary<EuSummaryKey, long>> Filed(List<Declaration> filed, List<string> errors, List<string> warnings, CancellationToken ct)
    {
        if (filed.Count == 0) return new Dictionary<EuSummaryKey, long>();
        if (filed.Where(x => x.FormCode == EuSummaryForms.Summary).ToList() is not [_] and var summaries)
            errors.Add(summaries.Count == 0
                ? "W Deklaracjach jest złożona korekta VAT-UEK, a nie ma złożonej informacji VAT-UE za ten miesiąc. Dopisz jej plik (RAPORTY → Deklaracje) albo popraw status."
                : $"W Deklaracjach są {summaries.Count} złożone informacje VAT-UE za ten miesiąc ({string.Join(", ", summaries.Select(x => x.DocumentNumber))}). Złożona może być jedna, następne to korekty VAT-UEK — popraw statusy.");
        var contents = new List<(string?, EuSummaryContent)>();
        foreach (var x in filed)
        {
            EuSummaryContent? content = null;
            if (x is { FileSha256: { } sha, FileStoreYear: { } year })
                try { content = await files.Get(year, sha, ct) is { } file && JpkV7Compare.Load(file.Content) is { } document ? EuSummaryFile.Read(document) : null; }
                catch (Exception error) when (error is FileStorePendingException or FileStoreUnavailableException or StoredFileCorruptException) { }
            if (content is null) errors.Add($"Pliku {x.DocumentNumber} nie da się odczytać z bazy plików, więc nie wiadomo, co już złożono.");
            else contents.Add((x.DocumentNumber, content));
        }
        if (contents.Any(x => x.Item2.HasCallOff))
            warnings.Add("Złożona informacja ma część F (magazyn call-off stock). Program jej nie obsługuje, więc korektę części F złóż poza programem.");
        if (errors.Count > 0) return new Dictionary<EuSummaryKey, long>();
        var (positions, problem) = EuSummaryCalculator.Filed(contents);
        if (problem is not null) errors.Add(problem);
        return positions;
    }

    private async Task Notes(int period, EuSummaryResult result, List<string> warnings, CancellationToken ct)
    {
        if (period >= TablePeriods.Of(PolishTime.Today(clock))) warnings.Add("Miesiąc jeszcze się nie skończył — do ewidencji mogą dojść kolejne dokumenty.");
        if (result.Rows.Count > 0 && await db.Contractors.AsNoTracking().Where(x => x.Id == 0).Select(x => x.VatEuId).SingleOrDefaultAsync(ct) is null or "")
            warnings.Add("Na karcie własnej firmy nie ma numeru VAT UE. Informację składają podatnicy zarejestrowani do VAT UE — sprawdź rejestrację i wpisz numer.");
        var pending = new VatEntryService(db, clock);
        foreach (var (side, label) in new[] { (VatRegisterKind.Sale, "sprzedaży"), (VatRegisterKind.Purchase, "zakupu") })
            try
            {
                var count = (await pending.Pending(new VatPendingRequest(side, period, period), ct)).Count(x => x.State is VatCoverageStates.None or VatCoverageStates.Partial);
                if (count > 0) warnings.Add($"Dokumenty {label} z tego miesiąca jeszcze nieujęte (albo ujęte częściowo) w ewidencji VAT: {count}. Nie ma ich w VAT-UE. Zobacz DOKUMENTY → Rejestry VAT → „Dokumenty do ujęcia”.");
            }
            catch (VatEntryException error) { warnings.Add(error.Message); }
    }

    public async Task<EuSummaryPreviewResponse> Preview(EuSummaryRequest? request, CancellationToken ct)
    {
        if (request is null) throw Error(400, "validation_failed", "Brak danych informacji VAT-UE.");
        var x = await Compose(request.Period, ct);
        return new(request.Period, x.Form, x.FiledNumbers.Length > 0 ? x.Corrects?.Id : null, x.FiledNumbers, [.. x.Result.Rows], [.. x.Result.Comparison], x.Changes.Count, x.Unsent.Length,
            [.. x.Errors.Distinct()], [.. x.Warnings.Distinct()], x.Fingerprint);
    }

    public async Task<(EuSummaryGenerateResponse Result, bool Replay)> Generate(EuSummaryRequest? request, DeclarationActor actor, CancellationToken ct)
    {
        if (request?.OperationId is not { } operationId || operationId == Guid.Empty) throw Error(400, "operation_key_missing", "Brak klucza operacji.");
        var declarations = new DeclarationService(db, files, clock);
        var hash = Convert.ToHexString(SHA256.HashData(JsonSerializer.SerializeToUtf8Bytes(new { Operation = "GenerateEuSummary", Request = request with { OperationId = null, Fingerprint = null } })));
        if (await declarations.Previous(operationId, actor, ct) is { } previous)
            return (await FromStored(declarations, DeclarationService.Replay(previous, hash).Item1, ct), true);
        if (!request.InstructionsAccepted) throw Error(400, "eu_summary_instructions", "Zaznacz, że znasz pouczenie — bez tego plik nie powstanie.");
        var x = await Compose(request.Period, ct);
        if (x.Errors.Count > 0) throw Error(400, "eu_summary_invalid", string.Join(Environment.NewLine, x.Errors.Distinct()));
        if (x.Form is null || x.Build?.Content is not { } content)
            throw Error(409, "eu_summary_nothing", x.FiledNumbers.Length > 0 ? "Ewidencja zgadza się ze złożoną informacją — korekta nie jest potrzebna." : "W tym miesiącu nie ma transakcji do wykazania, więc informacji się nie składa.");
        if (request.Fingerprint is { } shown && shown != x.Fingerprint)
            throw Error(409, "eu_summary_changed", "Dane zmieniły się od ostatniego podglądu. Przelicz informację i sprawdź ją jeszcze raz.");
        if (x.Unsent.Length > 0 && !request.ReplaceUnsent)
        {
            if (await declarations.Previous(operationId, actor, ct) is { } concurrent)
                return (await FromStored(declarations, DeclarationService.Replay(concurrent, hash).Item1, ct), true);
            throw Error(409, "eu_summary_unsent_exists", $"W tabeli deklaracji jest niewysłany plik za ten miesiąc ({string.Join(", ", x.Unsent.Select(u => u.DocumentNumber))}). Zastąpić go nowym?");
        }
        // Plik nie ma daty wytworzenia, więc te same dane dają ten sam plik — np. po odrzuceniu przez bramkę.
        var sha = CompanyFileStorage.Sha256(content);
        if (await db.Declarations.AsNoTracking().Where(d => d.FileSha256 == sha && d.Status != DeclarationStatus.Created).Select(d => new { d.DocumentNumber, d.Status }).FirstOrDefaultAsync(ct) is { } same)
            throw Error(409, "eu_summary_same_file", $"Taki sam plik jest już w Deklaracjach ({same.DocumentNumber}, status „{DeclarationStatuses.Label(same.Status)}”). Wyślij go ponownie i popraw jego status.");
        var fileName = $"{x.Form}_{request.Period}_{PolishTime.Local(clock.GetUtcNow()):yyyyMMdd-HHmmss}.xml";
        var (result, replayed) = await declarations.AddGenerated(operationId, hash, content, fileName, request.ComputerName, x.Form == EuSummaryForms.Correction ? x.Corrects?.Id : null, [],
            request.ReplaceUnsent ? [.. x.Unsent.Select(u => u.Id)] : [], actor, ct);
        if (replayed) return (await FromStored(declarations, result, ct), true);
        return (new(result, fileName, Convert.ToBase64String(content), [.. x.Warnings.Distinct()]), false);
    }

    private static async Task<EuSummaryGenerateResponse> FromStored(DeclarationService declarations, DeclarationResponse stored, CancellationToken ct)
    {
        var file = await declarations.File(stored.Id, DeclarationFileKinds.Xml, ct);
        return new(await declarations.Get(stored.Id, ct), file.FileName, file.ContentBase64, []);
    }

    // §3 pkt 2: decyzje przy dokumentach — wszystkie albo żadna; konflikt, gdy ktoś zmienił decyzję w tym czasie.
    public async Task Decide(EuSummaryDecisionRequest? request, DeclarationActor actor, CancellationToken ct)
    {
        if (request?.Items is not { Length: > 0 and <= EuSummaryDecisionRequest.Max } items || items.Any(x => x is null || !EuSummaryParts.All.Contains(x.Part)))
            throw Error(400, "validation_failed", "Wskaż dokumenty i część informacji.");
        if (items.DistinctBy(x => (x.DocumentId, x.Part)).Count() != items.Length) throw Error(400, "validation_failed", "Dokument powtarza się na liście.");
        if (items.Any(x => x.IsIncluded == false && string.IsNullOrWhiteSpace(x.Reason))) throw Error(400, "eu_summary_reason", "Podaj powód niewykazania dokumentu.");
        if (items.Any(x => x.Reason?.Trim().Length > EuSummaryDecisionRequest.ReasonLength)) throw Error(400, "validation_failed", $"Powód może mieć najwyżej {EuSummaryDecisionRequest.ReasonLength} znaków.");
        var ids = items.Select(x => x.DocumentId).Distinct().ToArray();
        await using var transaction = await db.Database.BeginTransactionAsync(ct);
        await CompanyWriteLock.Acquire(db, "Declarations", ct);
        if (await db.Documents.CountAsync(x => ids.Contains(x.Id), ct) != ids.Length) throw Error(404, "document_not_found", "Nie znaleziono dokumentu. Odśwież ekran.");
        var known = await db.EuSummaryDecisions.Where(x => ids.Contains(x.DocumentId)).ToListAsync(ct);
        var audit = new List<(EuSummaryDecisionRow Row, string? Before, bool Removed)>();
        foreach (var item in items)
        {
            var row = known.SingleOrDefault(x => x.DocumentId == item.DocumentId && x.Part == item.Part);
            if ((row is null ? null : Convert.ToBase64String(row.RowVersion)) != item.Seen)
                throw Error(409, "eu_summary_decision_changed", "Ktoś zmienił decyzję przy tym dokumencie. Przelicz informację i sprawdź ją jeszcze raz.");
            var before = row is null ? null : Snapshot(row);
            if (item.IsIncluded is not { } included)
            {
                if (row is null) continue;
                db.EuSummaryDecisions.Remove(row);
                audit.Add((row, before, true));
                continue;
            }
            if (row is null) db.EuSummaryDecisions.Add(row = new() { DocumentId = item.DocumentId, Part = item.Part });
            (row.IsIncluded, row.Reason) = (included, string.IsNullOrWhiteSpace(item.Reason) ? null : item.Reason.Trim());
            if (before != Snapshot(row)) audit.Add((row, before, false));
        }
        await db.SaveChangesAsync(ct);
        foreach (var (row, before, removed) in audit)
            db.DocumentChanges.Add(new DocumentChange(RecordType, row.Id, actor.Id, actor.Issuer, actor.Name, clock.GetUtcNow(), actor.CorrelationId, before, removed ? null : Snapshot(row)));
        await db.SaveChangesAsync(ct);
        await transaction.CommitAsync(ct);
    }

    private static string Snapshot(EuSummaryDecisionRow x) => JsonSerializer.Serialize(new { x.DocumentId, x.Part, x.IsIncluded, x.Reason }, Json);
}
