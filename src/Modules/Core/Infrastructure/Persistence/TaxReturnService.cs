using System.Security.Cryptography;
using System.Text.Json;
using Microsoft.EntityFrameworkCore;
using Vatowiec.Core.Application;
using Vatowiec.Core.Domain;
using Vatowiec.Core.Infrastructure.Persistence.Files;
using Vatowiec.SharedContracts;

namespace Vatowiec.Core.Infrastructure.Persistence;

// ADR-103: zeznania roczne PIT-28, PIT-36 i PIT-36L — podgląd pozycji, wpisy użytkownika (tax.ReturnEntries) i plik e-Deklaracji. Liczy wyłącznie
// TaxReturnCalculator, plik buduje TaxReturnWriter (Core.Application), zapis pliku — DeclarationService.AddGenerated.
// Pesel — czy użytkownik ma prawo do numerów PESEL; bez niego są zasłonięte i nie da się ich wpisać ani wytworzyć z nimi pliku.
public sealed class TaxReturnService(CompanyDbContext db, CompanyFileStorage files, TimeProvider clock, TaxRuleBook book, bool pesel)
{
    private const string RecordType = "TaxReturnEntry", Hidden = "•••";
    private static readonly JsonSerializerOptions Json = new(JsonSerializerDefaults.Web);

    private static DeclarationException Error(int status, string code, string message) => new(status, code, message);
    private static DeclarationException PeselDenied() => Error(403, "pesel_denied", "Numery PESEL w zeznaniu widzi i zmienia użytkownik z prawem „Odczyt i edycja PESEL”.");

    private sealed record Composed(IncomeTaxOwner[] Owners, int? ContactId, string? Form, TaxReturnResult? Result, TaxReturnBuild? Build, IReadOnlyDictionary<string, string> Versions,
        Declaration[] Filed, Declaration[] Unsent, bool IsCorrection, List<string> Errors, List<string> Warnings)
    {
        public string? Fingerprint => Errors.Count == 0 && Build?.Content is { } content ? Convert.ToHexString(SHA256.HashData(content)) : null;
        public bool HasPesel => Result is { Sheet: var sheet } && sheet.Keys().Any(x => TaxReturnSchema.IsPesel(x.Key) && sheet.Value(x.Key) is not null);
    }

    private static string? Problem(int year) => TaxReturnForms.Covers(year) ? null
        : $"Program ma wzory zeznań za {TaxReturnForms.FirstYear} r. Zeznanie za {year} r. wymaga innego wzoru.";

    private async Task<Composed> Compose(TaxReturnRequest request, CancellationToken ct)
    {
        if (request.Form is not null && !TaxReturnForms.IsKnown(request.Form)) throw Error(400, "validation_failed", "Wybierz zeznanie: PIT-28, PIT-36 albo PIT-36L.");
        var reader = new TaxReturnReader(db, clock, book);
        var (owners, contact, form) = await reader.Taxpayer(request.Year, request.ContactId, request.Form, ct);
        var errors = new List<string>();
        if (Problem(request.Year) is { } year) errors.Add(year);
        else if (contact is null) errors.Add("Nie ma podatnika. Na karcie własnej firmy (Kontakty) dodaj kontakt ze stanowiskiem „Właściciel”.");
        else if (form is null) errors.Add($"Nie ustalono formy opodatkowania na {request.Year} r. (Ustawienia firmy → Podatki). Możesz też samodzielnie wybrać zeznanie.");
        if (errors.Count > 0) return new(owners, contact, form, null, null, new Dictionary<string, string>(), [], [], request.IsCorrection, errors, []);

        var ledger = await reader.Read(request.Year, form!, contact!.Value, owners, ct);
        var entries = await db.TaxReturnEntries.AsNoTracking().Where(x => x.ContactId == contact && x.Year == request.Year && x.Form == form).ToListAsync(ct);
        var entered = entries.ToDictionary(x => x.Field, x => x.Value, StringComparer.Ordinal);
        var period = TaxReturnForms.Period(request.Year);
        // Zeznanie innego właściciela ma w pliku inny NIP; dawny plik bez NIP nie wskazuje, czyje jest.
        var taxId = entered.GetValueOrDefault("Podmiot1.OsobaFizyczna.NIP") ?? ledger.Person.TaxId;
        var stored = taxId is null ? [] : await db.Declarations.AsNoTracking().Where(x => x.Period == period && x.FormCode == form && x.TaxId == taxId).ToListAsync(ct);
        var filed = stored.Where(x => JpkVatFileService.Submitted.Contains(x.Status)).OrderBy(x => x.SentAtUtc ?? x.CreatedAtUtc).ThenBy(x => x.Id).ToArray();
        var correction = request.IsCorrection || filed.Length > 0;
        var result = TaxReturnCalculator.Calculate(form!, ledger, entered, correction);
        if (PolishTime.Today(clock) <= new DateOnly(request.Year, 12, 31))
            errors.Add($"Rok {request.Year} jeszcze trwa. Kwoty są od początku roku, a plik zeznania powstanie dopiero po jego zakończeniu.");
        errors.AddRange(result.Sheet.Errors);
        var build = TaxReturnWriter.Build(result.Sheet, request.Year);
        errors.AddRange(build.Errors);
        return new(owners, contact, form, result, build, entries.ToDictionary(x => x.Field, x => Convert.ToBase64String(x.RowVersion), StringComparer.Ordinal), filed,
            [.. stored.Where(x => x.Status == DeclarationStatus.Created)], correction, errors, [.. result.Sheet.Warnings]);
    }

    public async Task<TaxReturnResponse> Preview(TaxReturnRequest? request, CancellationToken ct)
    {
        if (request is null) throw Error(400, "validation_failed", "Brak danych zeznania.");
        var x = await Compose(request, ct);
        var hides = !pesel && x.HasPesel;
        return new(request.Year, x.Form, x.Owners, x.ContactId, x.Result is { } result ? [.. result.Sheet.Keys().Select(k => Row(result.Sheet, k.Key, k.Field, x))] : [],
            [.. x.Errors.Distinct()], [.. x.Warnings.Distinct()], x.Result?.Tax, x.Result?.ToPay, x.Result?.Overpaid,
            [.. x.Filed.Select(f => f.DocumentNumber ?? $"{f.FormCode} (pozycja {f.Id})")], x.Filed.LastOrDefault()?.Id, x.IsCorrection, x.Unsent.Length, hides, x.Fingerprint);
    }

    private TaxReturnRow Row(TaxReturnSheet sheet, string key, TaxReturnField field, Composed x)
    {
        var node = field.Node.Field;
        var (value, own, entered) = (sheet.Value(key), sheet.ProgramValue(key), sheet.IsEntered(key));
        var hidden = !pesel && TaxReturnSchema.IsPesel(key);
        return new(key, field.Position, field.Part, field.Name, hidden && value is not null ? Hidden : value, sheet.Source(key), entered && !hidden && own != value ? own : null,
            sheet.IsEditable(key) && !hidden, x.Build!.Missing.Contains(key), field.Unsupported ?? sheet.Note(key), node.Type, node.Decimals, node.MaxLength, node.Values,
            string.Join(" ", new[] { node.Description, node.Rule }.Where(t => !string.IsNullOrWhiteSpace(t))) is { Length: > 0 } hint ? hint : null, x.Versions.GetValueOrDefault(key));
    }

    // §5: wpis użytkownika w pozycji; pusta wartość usuwa wpis i wraca kwota programu. Pozycji wyliczonych i nieobsługiwanych nie da się wpisać.
    public async Task Save(TaxReturnFieldRequest? request, DeclarationActor actor, CancellationToken ct)
    {
        if (request is null || !TaxReturnForms.IsKnown(request.Form) || request.Key is not { Length: > 0 and <= 80 } || TaxReturnSchema.For(request.Form).Find(request.Key) is not { } field)
            throw Error(400, "validation_failed", "Nie ma takiej pozycji zeznania.");
        if (Problem(request.Year) is { } year) throw Error(400, "validation_failed", year);
        if (TaxReturnSchema.IsPesel(request.Key) && !pesel) throw PeselDenied();
        if (field.Unsupported is { } reason) throw Error(400, "tax_return_unsupported", reason);
        var value = string.IsNullOrWhiteSpace(request.Value) ? null : request.Value.Trim();
        if (value?.Length > TaxReturnFieldRequest.MaxLength) throw Error(400, "validation_failed", $"Najwyżej {TaxReturnFieldRequest.MaxLength} znaków.");
        if (value is not null && TaxReturnSchema.Problem(field, value) is { } problem) throw Error(400, "validation_failed", problem);

        await using var transaction = await db.Database.BeginTransactionAsync(ct);
        await CompanyWriteLock.Acquire(db, KpirEntryService.LockResource, ct);
        if (!await db.ContractorContacts.AnyAsync(x => x.Id == request.ContactId && x.ContractorId == 0 && x.PositionId == ContactPosition.OwnerId, ct))
            throw Error(404, "taxpayer_not_found", "Nie ma takiego podatnika. Odśwież ekran — kontakt „Właściciel” mógł się zmienić.");
        if (value is not null)
        {
            var composed = await Compose(new(request.Year, request.Form, request.ContactId), ct);
            if (composed.Result is { } known && !known.Sheet.IsEditable(request.Key) && !IsCorrectionField(request.Key))
                throw Error(400, "tax_return_computed", "Tę pozycję wylicza program. Zmień pozycje, z których wynika.");
        }
        var row = await db.TaxReturnEntries.SingleOrDefaultAsync(x => x.ContactId == request.ContactId && x.Year == request.Year && x.Form == request.Form && x.Field == request.Key, ct);
        if ((row is null ? null : Convert.ToBase64String(row.RowVersion)) != request.Seen)
            throw Error(409, "tax_return_changed", "Ktoś zmienił tę pozycję. Sprawdź nową wartość i w razie potrzeby wpisz ją jeszcze raz.");
        if (row?.Value == value) return;
        var before = row is null ? null : Snapshot(row);
        if (value is null) db.TaxReturnEntries.Remove(row!);
        else if (row is null) db.TaxReturnEntries.Add(row = new() { ContactId = request.ContactId, Year = (short)request.Year, Form = request.Form, Field = request.Key, Value = value });
        else row.Value = value;
        await db.SaveChangesAsync(ct);
        db.DocumentChanges.Add(new DocumentChange(RecordType, row!.Id, actor.Id, actor.Issuer, actor.Name, clock.GetUtcNow(), actor.CorrelationId, before, value is null ? null : Snapshot(row)));
        await db.SaveChangesAsync(ct);
        await transaction.CommitAsync(ct);
    }

    // Rodzaj korekty i uzasadnienie: przed złożeniem korekty program je pomija, ale można je przygotować.
    private static bool IsCorrectionField(string key) => key is "P_7" or "P_11" || key.StartsWith(TaxReturnSchema.Reasons, StringComparison.Ordinal);

    // Historia zmian nie powtarza numeru PESEL.
    private static string Snapshot(TaxReturnEntry x) =>
        JsonSerializer.Serialize(new { x.ContactId, x.Year, x.Form, x.Field, Value = TaxReturnSchema.IsPesel(x.Field) ? Hidden : x.Value }, Json);

    public async Task<(TaxReturnGenerateResponse Result, bool Replay)> Generate(TaxReturnRequest? request, DeclarationActor actor, CancellationToken ct)
    {
        if (request?.OperationId is not { } operationId || operationId == Guid.Empty) throw Error(400, "operation_key_missing", "Brak klucza operacji.");
        var declarations = new DeclarationService(db, files, clock);
        var hash = Convert.ToHexString(SHA256.HashData(JsonSerializer.SerializeToUtf8Bytes(new { Operation = "GenerateTaxReturn", Request = request with { OperationId = null, Fingerprint = null } })));
        if (await declarations.Previous(operationId, actor, ct) is { } previous)
            return (await FromStored(declarations, DeclarationService.Replay(previous, hash).Item1, ct), true);
        if (!request.InstructionsAccepted) throw Error(400, "tax_return_instructions", "Zaznacz, że znasz pouczenie — bez tego plik nie powstanie.");
        var x = await Compose(request, ct);
        if (x.HasPesel && !pesel) throw PeselDenied();
        if (x.Errors.Count > 0 || x.Build?.Content is not { } content) throw Error(400, "tax_return_invalid", string.Join(Environment.NewLine, x.Errors.Distinct()));
        if (request.Fingerprint is { } shown && shown != x.Fingerprint)
            throw Error(409, "tax_return_stale", "Dane zmieniły się od ostatniego podglądu. Przelicz zeznanie i sprawdź je jeszcze raz.");
        if (x.Unsent.Length > 0 && !request.ReplaceUnsent)
        {
            if (await declarations.Previous(operationId, actor, ct) is { } concurrent)
                return (await FromStored(declarations, DeclarationService.Replay(concurrent, hash).Item1, ct), true);
            throw Error(409, "tax_return_unsent_exists", $"W tabeli deklaracji jest niewysłane zeznanie za ten rok ({string.Join(", ", x.Unsent.Select(u => u.DocumentNumber))}). Zastąpić je nowym?");
        }
        // Zeznanie nie ma daty wytworzenia, więc te same dane dają ten sam plik.
        var sha = CompanyFileStorage.Sha256(content);
        if (await db.Declarations.AsNoTracking().Where(d => d.FileSha256 == sha && d.Status != DeclarationStatus.Created).Select(d => new { d.DocumentNumber, d.Status }).FirstOrDefaultAsync(ct) is { } same)
            throw Error(409, "tax_return_same_file", $"Taki sam plik jest już w Deklaracjach ({same.DocumentNumber}, status „{DeclarationStatuses.Label(same.Status)}”). Korekta musi się czymś różnić od złożonego zeznania.");
        var fileName = $"{x.Form}_{request.Year}_{PolishTime.Local(clock.GetUtcNow()):yyyyMMdd-HHmmss}.xml";
        var (result, replayed) = await declarations.AddGenerated(operationId, hash, content, fileName, request.ComputerName, x.IsCorrection ? x.Filed.LastOrDefault()?.Id : null, [],
            request.ReplaceUnsent ? [.. x.Unsent.Select(u => u.Id)] : [], actor, ct);
        if (replayed) return (await FromStored(declarations, result, ct), true);
        return (new(result, fileName, Convert.ToBase64String(content), [.. x.Warnings.Distinct()]), false);
    }

    private async Task<TaxReturnGenerateResponse> FromStored(DeclarationService declarations, DeclarationResponse stored, CancellationToken ct)
    {
        var file = await declarations.File(stored.Id, DeclarationFileKinds.Xml, ct);
        EnsurePesel(file, pesel);
        return new(await declarations.Get(stored.Id, ct), file.FileName, file.ContentBase64, []);
    }

    // Plik zeznania z numerem PESEL pobiera z Deklaracji tylko użytkownik z prawem do PESEL.
    public static void EnsurePesel(DeclarationFileResponse file, bool pesel)
    {
        if (!pesel && JpkV7Compare.Load(Convert.FromBase64String(file.ContentBase64)) is { Root: not null } document
            && TaxReturnWriter.HasPesel(document)) throw PeselDenied();
    }
}
