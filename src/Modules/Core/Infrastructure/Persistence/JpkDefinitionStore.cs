using System.Collections.Concurrent;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using Microsoft.EntityFrameworkCore;
using Vatowiec.Core.Application;
using Vatowiec.Core.Domain;
using Vatowiec.Core.Infrastructure.Persistence.Files;
using Vatowiec.SharedContracts;

namespace Vatowiec.Core.Infrastructure.Persistence;

// ADR-089: definicje plików JPK i pola własne instalacji w bazie systemowej. Szkic może być niepełny; zatwierdzenie wymaga definicji bez uwag i poprawnego
// próbnego pliku według tej samej treści. Zatwierdzonej definicji się nie zmienia — zastępuje ją poprawiona kopia. Historia zmian jest niezmienna.
public sealed class JpkDefinitionStore(SystemDbContext system, TimeProvider clock)
{
    private const int MaxJson = 4_000_000;
    private const string InProgram = "wbudowany w program";
    private static readonly JsonSerializerOptions Json = new(JsonSerializerDefaults.Web);
    private static readonly JsonSerializerOptions Readable = new(Json) { WriteIndented = true, Encoder = System.Text.Encodings.Web.JavaScriptEncoder.UnsafeRelaxedJsonEscaping };
    private static readonly ConcurrentDictionary<string, JpkSchema> Schemas = new(StringComparer.Ordinal);

    private static VatEntryException Error(int status, string code, string message) => new(status, code, message);
    private static string Write<T>(T value) => JsonSerializer.Serialize(value, Json);
    private static T Read<T>(string json) => JsonSerializer.Deserialize<T>(json, Json)!;

    // --- Odczyt ---

    // Definicje obowiązujące: własne zatwierdzone i programu, razem z polami własnymi.
    public static async Task<JpkDefinitionBook> Book(SystemDbContext system, CancellationToken ct)
    {
        var entries = await system.JpkDefinitions.AsNoTracking().Include(x => x.Schemas).ThenInclude(x => x.Schema).Where(x => x.Status == JpkDefinitionEntry.Approved).ToListAsync(ct);
        return new(entries.Select(x => new JpkBookEntry(Ready(x), x.Id)), await ActiveFields(system, ct));
    }

    // Pola własne potrzebne zapytaniu tabeli: z bazy systemowej tylko, gdy żądanie dotyczy ich kolumn (widocznych, sortowania, filtrów) albo szuka w tekście.
    public static async Task<OwnField[]> FieldsFor(SystemDbContext system, bool text, IEnumerable<string>? visible, TableSort[]? sort, TableFilter[]? filters, string? column, CancellationToken ct) =>
        text || (visible ?? []).Concat((sort ?? []).Select(x => x?.Column)).Concat((filters ?? []).Select(x => x?.Column)).Append(column).Any(OwnColumns.Is)
            ? await ActiveFields(system, ct) : [];

    public static async Task<OwnField[]> ActiveFields(SystemDbContext system, CancellationToken ct) =>
        [.. (await system.OwnFields.AsNoTracking().Where(x => x.IsActive).OrderBy(x => x.Id).ToListAsync(ct)).Select(Field)];

    private static OwnField Field(OwnFieldEntry x) => new(x.Place, x.Name, x.Label, x.Kind, x.OptionsJson is null ? null : Read<string[]>(x.OptionsJson));

    private static JpkSchemaFile[] Files(JpkDefinitionEntry x) => [.. x.Schemas.OrderBy(s => s.Position).Select(s => s.Schema!)];

    private static JpkReadyDefinition Ready(JpkDefinitionEntry x) => new(Read<JpkDefinition>(x.ContentJson), Schema(Files(x)));

    // Kompilacja schematu trwa, a pliki w bazie się nie zmieniają, więc gotowy schemat zostaje w pamięci pod skrótami swoich plików.
    private static JpkSchema Schema(JpkSchemaFile[] files)
    {
        var key = string.Join("|", files.Select(x => $"{x.FileName}:{Convert.ToHexString(x.Sha256)}"));
        if (Schemas.TryGetValue(key, out var ready)) return ready;
        if (Schemas.Count > 50) Schemas.Clear();
        return Schemas[key] = JpkSchema.Load(files[0].Content, files.Skip(1).ToDictionary(x => x.FileName, x => x.Content, StringComparer.OrdinalIgnoreCase));
    }

    private static JpkDefinitionSummary Summary(JpkDefinitionEntry x, JpkDefinition d, bool replaced = false) =>
        new(x.Id, d.SystemCode, d.SchemaVersion, d.Name, d.FromPeriod, d.ToPeriod, d.Modes, x.Status, replaced, x.UpdatedAtUtc, x.UpdatedBy, x.ReplacesId);

    private static JpkDefinitionSummary Summary(JpkDefinition d, bool replaced) =>
        new(null, d.SystemCode, d.SchemaVersion, d.Name, d.FromPeriod, d.ToPeriod, d.Modes, JpkDefinitionStatuses.BuiltIn, replaced);

    // Skrót treści razem ze schematami — próbny plik dotyczy dokładnie tej treści.
    private static string Hash(JpkDefinitionEntry x) =>
        Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(x.ContentJson + "|" + string.Join("|", Files(x).Select(f => Convert.ToHexString(f.Sha256))))));

    private async Task<JpkDefinitionDetails> Details(JpkDefinitionEntry x, CancellationToken ct)
    {
        var ready = Ready(x);
        return new(Summary(x, ready.Definition), ready.Definition, ready.Schema.Info, x.BasedOn, x.ChangesJson is null ? [] : Read<JpkSchemaChange[]>(x.ChangesJson),
            JpkDefinitionValidator.Validate(ready.Definition, ready.Schema.Info.Fields, await ActiveFields(system, ct)),
            [.. Files(x).Select((f, i) => new JpkSchemaFileInfo(f.FileName, Convert.ToHexString(f.Sha256), f.Source, f.AddedAtUtc, f.AddedBy, i == 0))],
            x.Status == JpkDefinitionEntry.Approved || x.TestedHash == Hash(x), Convert.ToBase64String(x.RowVersion));
    }

    public async Task<JpkDefinitionsResponse> List(CancellationToken ct)
    {
        var own = (await system.JpkDefinitions.AsNoTracking().ToListAsync(ct)).Select(x => (Entry: x, Definition: Read<JpkDefinition>(x.ContentJson))).ToArray();
        // Zastąpiona: inna obowiązująca definicja tego pliku ma pierwszeństwo w części jej miesięcy.
        bool Replaced(JpkDefinition d, int? id) => own.Any(o => o.Entry.Status == JpkDefinitionEntry.Approved && o.Entry.Id != id && o.Definition.Kind == d.Kind
            && o.Definition.FromPeriod <= d.ToPeriod && o.Definition.ToPeriod >= d.FromPeriod && (id is null || o.Definition.FromPeriod >= d.FromPeriod));
        var fields = await system.OwnFields.AsNoTracking().ToListAsync(ct);
        return new(
            [.. own.Select(x => Summary(x.Entry, x.Definition, x.Entry.Status == JpkDefinitionEntry.Approved && Replaced(x.Definition, x.Entry.Id)))
                .Concat(JpkDefinitionDefaults.All.Select(x => Summary(x.Definition, Replaced(x.Definition, null))))
                .OrderBy(x => x.SystemCode, StringComparer.Ordinal).ThenByDescending(x => x.FromPeriod).ThenBy(x => x.Id ?? int.MaxValue)],
            [.. fields.OrderBy(x => Array.IndexOf(OwnFieldPlaces.All, x.Place)).ThenBy(x => x.Label, StringComparer.CurrentCulture).Select(Item)]);
    }

    private async Task<JpkDefinitionEntry> Find(int id, CancellationToken ct) =>
        await system.JpkDefinitions.Include(x => x.Schemas).ThenInclude(x => x.Schema).SingleOrDefaultAsync(x => x.Id == id, ct)
            ?? throw Error(404, "jpk_definition_not_found", "Nie ma już tej definicji. Odśwież listę.");

    public async Task<JpkDefinitionDetails> Details(int id, CancellationToken ct) => await Details(await Find(id, ct), ct);

    private static JpkReadyDefinition BuiltIn(string? code) =>
        JpkDefinitionDefaults.All.FirstOrDefault(x => x.Definition.SystemCode == code) ?? throw Error(404, "jpk_definition_not_found", "Program nie ma takiej definicji.");

    private static (string Name, byte[] Content) BuiltInFile(JpkReadyDefinition x)
    {
        var name = JpkDefinitionDefaults.SchemaFile(x.Definition.SystemCode);
        return MfSchemas.TryRead(name, out var content) ? (name, content) : throw new InvalidOperationException("Brak wbudowanego schematu " + name);
    }

    public async Task<JpkDefinitionDetails> BuiltInDetails(string? code, CancellationToken ct)
    {
        var x = BuiltIn(code);
        var (name, content) = BuiltInFile(x);
        return new(Summary(x.Definition, false), x.Definition, x.Schema.Info, null, [], JpkDefinitionValidator.Validate(x.Definition, x.Schema.Info.Fields, await ActiveFields(system, ct)),
            [new(name, Convert.ToHexString(SHA256.HashData(content)), InProgram, null, null, true)], true, null);
    }

    // --- Zapis ---

    private async Task<T> Locked<T>(Func<Task<T>> action, CancellationToken ct)
    {
        await using var transaction = await system.Database.BeginTransactionAsync(ct);
        await SqlAppLock.AcquireOperation(system.Database, "JpkDefinitions", "JPK definitions lock unavailable", 10000, ct);
        var result = await action();
        await system.SaveChangesAsync(ct);
        await transaction.CommitAsync(ct);
        return result;
    }

    private async Task<JpkDefinitionEntry> Current(int id, string? rowVersion, CancellationToken ct)
    {
        var entry = await Find(id, ct);
        if (Convert.ToBase64String(entry.RowVersion) != rowVersion) throw Error(409, "jpk_definition_stale", "Ktoś zmienił tę definicję. Odśwież ją i ponów zmianę.");
        return entry;
    }

    private void Audit(string type, int id, string operation, VatEntryActor actor, string? before, string? after) =>
        system.JpkDefinitionChanges.Add(new(type, id, operation, actor.Id, actor.Issuer, actor.Name, clock.GetUtcNow(), before, after));

    private static string? Text(string? x) => string.IsNullOrWhiteSpace(x) ? null : x.Trim();

    private static (string Name, byte[] Content) Decode(JpkSchemaUpload? file)
    {
        if (file is null || string.IsNullOrWhiteSpace(file.FileName) || string.IsNullOrEmpty(file.ContentBase64) || file.FileName.Length > 260) throw Error(400, "validation_failed", "Wybierz plik schematu.");
        if (file.ContentBase64.Length > JpkSchema.MaxBytes * 4L / 3 + 8) throw Error(400, "jpk_schema_invalid", "Plik schematu jest za duży (razem najwyżej 5 MB).");
        try { return (file.FileName[(file.FileName.LastIndexOfAny(['/', '\\']) + 1)..], Convert.FromBase64String(file.ContentBase64)); }
        catch (FormatException) { throw Error(400, "validation_failed", "Nie można odczytać wczytanego pliku."); }
    }

    private static (JpkSchema Schema, (string Name, byte[] Content)[] Files) Load(JpkSchemaUpload? main, JpkSchemaUpload[]? others)
    {
        if (others is { Length: > 30 }) throw Error(400, "validation_failed", "Za dużo plików schematu.");
        var files = (others ?? []).Select(Decode).Prepend(Decode(main)).ToArray();
        if (files.DistinctBy(x => x.Name, StringComparer.OrdinalIgnoreCase).Count() < files.Length) throw Error(400, "validation_failed", "Dwa wczytane pliki mają tę samą nazwę.");
        try { return (JpkSchema.Load(files[0].Content, files.Skip(1).ToDictionary(x => x.Name, x => x.Content, StringComparer.OrdinalIgnoreCase)), files); }
        catch (JpkSchemaException error) { throw Error(400, "jpk_schema_invalid", error.Message); }
    }

    private async Task<JpkDefinitionEntry> Add(JpkDefinition definition, (string Name, byte[] Content)[] files, string? source, string? basedOn, JpkSchemaChange[]? changes, int? replacesId,
        VatEntryActor actor, CancellationToken ct)
    {
        var now = clock.GetUtcNow();
        var entry = new JpkDefinitionEntry(definition.Kind, definition.FromPeriod, definition.ToPeriod, definition.Name, Write(definition), basedOn, changes is null ? null : Write(changes), replacesId, now, actor.Name);
        for (var i = 0; i < files.Length; i++)
        {
            var (name, content) = files[i];
            var sha = SHA256.HashData(content);
            var file = await system.JpkSchemas.SingleOrDefaultAsync(x => x.Sha256 == sha && x.FileName == name, ct)
                ?? system.JpkSchemas.Add(new(name, sha, content, source, now, actor.Name)).Entity;
            entry.Schemas.Add(new() { Schema = file, Position = i });
        }
        system.JpkDefinitions.Add(entry);
        await system.SaveChangesAsync(ct);
        Audit(JpkDefinitionChange.Definition, entry.Id, "Create", actor, null, entry.ContentJson);
        return entry;
    }

    // Szkic: z wczytanego wzoru (ustawienia przeniesione z podobnej definicji albo od zera) albo kopia istniejącej definicji.
    public async Task<JpkDefinitionDetails> Create(JpkDefinitionCreateRequest? request, VatEntryActor actor, CancellationToken ct)
    {
        if (request is null || (request.Schema is null && request.SourceId is null && request.SourceCode is null)) throw Error(400, "validation_failed", "Wczytaj wzór albo wybierz definicję do skopiowania.");
        if (request.Source is { Length: > 1000 }) throw Error(400, "validation_failed", "Źródło schematu: najwyżej 1000 znaków.");
        var entry = request.SourceId is { } id ? await Find(id, ct) : null;
        var from = entry is not null ? Ready(entry) : request.SourceCode is { } code ? BuiltIn(code) : null;
        var based = from is null ? null : $"{from.Definition.SystemCode}, {(entry is null ? "wzór programu" : $"definicja „{from.Definition.Name}”")}";
        if (request.Schema is null)
        {
            var copied = entry is null ? [BuiltInFile(from!)] : Files(entry).Select(x => (x.FileName, x.Content)).ToArray();
            var replaces = entry is { Status: JpkDefinitionEntry.Approved } ? entry.Id : (int?)null;
            return await Details(await Locked(() => Add(from!.Definition, copied, entry is null ? InProgram : null, based, null, replaces, actor, ct), ct), ct);
        }
        var (schema, loaded) = Load(request.Schema, request.Others);
        var definition = Carry(schema.Info, from?.Definition);
        var changes = from?.Definition.Kind == definition.Kind ? JpkSchema.Compare(from.Schema.Info.Fields, schema.Info.Fields) : null;
        return await Details(await Locked(() => Add(definition, loaded, Text(request.Source), based, changes, null, actor, ct), ct), ct);
    }

    // Ustawienia przeniesione do nowego wzoru. Ten sam rodzaj pliku — wszystkie; inny — tylko pola o tych samych drogach (nagłówek, dane firmy).
    private static JpkDefinition Carry(JpkSchemaInfo info, JpkDefinition? from)
    {
        var known = info.Fields.Where(x => !x.IsAutomatic).Select(x => x.Path).ToHashSet(StringComparer.Ordinal);
        if (!known.Contains("Naglowek/DataOd") && !known.Contains("Naglowek/Rok"))
            throw Error(400, "jpk_schema_invalid", "Nagłówek wzoru nie podaje okresu (DataOd i DataDo albo rok i miesiąc), więc programu nie da się ustawić na ten plik.");
        var empty = new JpkDefinition(info.FormCode, info.SystemCode, info.SchemaVersion, info.Variant, info.Namespace, info.SystemCode, 0, JpkDefinition.NoEnd, [JpkModes.OnDemand], true, false, [], [], []);
        if (from is null) return empty;
        JpkField[] fields = [.. from.Fields.Where(x => known.Contains(x.Path))];
        return from.Kind != empty.Kind ? empty with { Fields = fields } : empty with
        {
            Name = from.Name,
            Modes = from.Modes,
            Corrections = from.Corrections,
            AuthData = from.AuthData,
            Fields = fields,
            Checks = from.Checks,
            Dictionaries = from.Dictionaries,
            YearlyFrom = from.YearlyFrom
        };
    }

    public async Task<JpkDefinitionDetails> Save(int id, JpkDefinitionWriteRequest? request, VatEntryActor actor, CancellationToken ct)
    {
        if (request?.Definition is not { } value) throw Error(400, "validation_failed", "Brak treści definicji.");
        return await Details(await Locked(async () =>
        {
            var entry = await Current(id, request.RowVersion, ct);
            if (entry.Status != JpkDefinitionEntry.Draft) throw Error(409, "jpk_definition_approved", "Definicja jest zatwierdzona — nie zmienia się jej. Użyj „Popraw”, żeby przygotować zmienioną kopię.");
            var definition = Complete(value, Read<JpkDefinition>(entry.ContentJson));
            var json = Write(definition);
            if (json.Length > MaxJson || definition.Name.Length > 200) throw Error(400, "validation_failed", "Definicja jest za duża albo ma za długą nazwę (najwyżej 200 znaków).");
            if (json != entry.ContentJson) entry.Change(definition.Kind, definition.FromPeriod, definition.ToPeriod, definition.Name, json, clock.GetUtcNow(), actor.Name);
            return entry;
        }, ct), ct);
    }

    // Dane formularza zawsze ze schematu; brakujące części treści z żądania (null) stają się puste, a pola bez ustawień odpadają.
    private static JpkDefinition Complete(JpkDefinition x, JpkDefinition schema) => x with
    {
        FormCode = schema.FormCode,
        SystemCode = schema.SystemCode,
        SchemaVersion = schema.SchemaVersion,
        Variant = schema.Variant,
        Namespace = schema.Namespace,
        Name = (x.Name ?? "").Trim(),
        Modes = [.. JpkModes.All.Where(m => x.Modes?.Contains(m) == true)],
        Fields = [.. (x.Fields ?? []).OfType<JpkField>().Where(f => !string.IsNullOrWhiteSpace(f.Path))
            .Select(f => f with { Missing = f.Missing ?? JpkMissing.Skip, Value = Text(f.Value), Text = Text(f.Text), Condition = Text(f.Condition), Source = Text(f.Source) })
            .Where(f => JpkDefinitionValidator.IsUsed(f) || f.Missing != JpkMissing.Skip)],
        Checks = [.. (x.Checks ?? []).OfType<JpkCheck>().Select(c => c with { Condition = (c.Condition ?? "").Trim(), Text = (c.Text ?? "").Trim(), Source = Text(c.Source) })],
        Dictionaries = [.. (x.Dictionaries ?? []).OfType<JpkDictionary>().Select(d => new JpkDictionary((d.Name ?? "").Trim(),
            [.. (d.Items ?? []).OfType<JpkDictionaryItem>().Select(i => new JpkDictionaryItem((i.From ?? "").Trim(), (i.To ?? "").Trim()))]))],
        Notes = Text(x.Notes)
    };

    private static string Problem(JpkDefinitionProblem x) => x.Path is null ? x.Text : $"{x.Path}: {x.Text}";

    // Zatwierdzenie: bez uwag i po poprawnym próbnym pliku według tej samej treści. Z kilku własnych definicji pliku obowiązuje ta od późniejszego miesiąca,
    // więc dwie nie mogą zaczynać się w tym samym miesiącu, a okres z podanym końcem nie może wchodzić na następną.
    public async Task<JpkDefinitionDetails> Approve(int id, JpkDefinitionVersionRequest? request, VatEntryActor actor, CancellationToken ct) => await Details(await Locked(async () =>
    {
        var entry = await Current(id, request?.RowVersion, ct);
        if (entry.Status != JpkDefinitionEntry.Draft) return entry;
        var ready = Ready(entry);
        if (JpkDefinitionValidator.Validate(ready.Definition, ready.Schema.Info.Fields, await ActiveFields(system, ct)) is { Length: > 0 } problems)
            throw Error(409, "jpk_definition_invalid", "Definicji nie można jeszcze zatwierdzić. " + string.Join(" ", problems.Take(3).Select(Problem)));
        if (entry.TestedHash != Hash(entry)) throw Error(409, "jpk_definition_untested", "Najpierw zrób próbny plik na danych firmy. Próba musi dotyczyć obecnej treści definicji.");
        var approved = await system.JpkDefinitions.Where(x => x.Status == JpkDefinitionEntry.Approved && x.Kind == entry.Kind).ToListAsync(ct);
        var replaced = approved.Find(x => x.Id == entry.ReplacesId);
        bool Overlaps(JpkDefinitionEntry x) => x.FromPeriod == entry.FromPeriod || (entry.FromPeriod < x.FromPeriod && entry.ToPeriod != JpkDefinition.NoEnd && entry.ToPeriod >= x.FromPeriod);
        if (approved.Find(x => x.Id != replaced?.Id && Overlaps(x)) is { } other)
            throw Error(409, "jpk_definition_overlap", $"Miesiące zachodzą na obowiązującą definicję „{other.Name}” (od {ClosedPeriodAreas.Month(other.FromPeriod)}). Zmień okres albo najpierw wycofaj tamtą definicję.");
        if (replaced is not null)
        {
            Audit(JpkDefinitionChange.Definition, replaced.Id, "Replace", actor, replaced.ContentJson, null);
            system.JpkDefinitions.Remove(replaced);
        }
        Audit(JpkDefinitionChange.Definition, entry.Id, "Approve", actor, replaced?.ContentJson, entry.ContentJson);
        entry.Approve(clock.GetUtcNow(), actor.Name);
        return entry;
    }, ct), ct);

    // Usunięcie szkicu albo wycofanie własnej definicji. Wytworzone pliki mają kopię definicji, a schematy zostają w bazie.
    public Task Delete(int id, string? rowVersion, VatEntryActor actor, CancellationToken ct) => Locked(async () =>
    {
        var entry = await Current(id, rowVersion, ct);
        Audit(JpkDefinitionChange.Definition, entry.Id, entry.Status == JpkDefinitionEntry.Approved ? "Withdraw" : "DeleteDraft", actor, entry.ContentJson, null);
        system.JpkDefinitions.Remove(entry);
        return true;
    }, ct);

    // --- Próbny plik ---

    // Plik na danych firmy, do której administrator ma dostęp. W firmie nic nie zapisuje; w szkicu zapisuje tylko to, że próba tej treści się udała.
    public async Task<JpkDefinitionTrial> Trial(int id, JpkDefinitionTrialRequest request, CompanyDbContext company, CompanyFileStorage files, CancellationToken ct)
    {
        var entry = await Current(id, request.RowVersion, ct);
        var ready = Ready(entry);
        var definition = ready.Definition;
        if (JpkDefinitionValidator.Validate(definition, ready.Schema.Info.Fields, await ActiveFields(system, ct)) is { Length: > 0 } problems)
            return new(false, [.. problems.Take(200).Select(Problem)], [], 0, null, null, null, [], 0, request.RowVersion);
        var book = await Book(system, ct);
        var rules = await TaxRuleStore.Book(system, ct);
        var isVat = JpkV7Forms.IsKnown(definition.Kind);
        var period = isVat ? request.Vat?.Period : (request.Ledger?.To ?? request.Ledger?.From) is { } day ? TablePeriods.Of(day) : null;
        if (period is null) throw Error(400, "validation_failed", "Podaj okres próbnego pliku.");
        async Task<(System.Xml.Linq.XDocument? Document, byte[]? Content, JpkLedgerRemark[] Remarks, int Rows)> Build(JpkBookEntry by)
        {
            if (!isVat) return await new JpkLedgerFileService(company, files, rules, clock, book, by).Trial(request.Ledger! with { Kind = definition.Kind }, ct);
            var (document, content, errors, warnings, rows) = await new JpkVatFileService(company, files, clock, book, by).Trial(request.Vat, ct);
            return (document, content, [.. errors.Select(x => new JpkLedgerRemark(JpkLedgerRemarkKinds.Blocking, x)), .. warnings.Select(x => new JpkLedgerRemark(JpkLedgerRemarkKinds.Reminder, x))], rows);
        }
        var built = await Build(new(ready, entry.Id));
        // Tabela deklaracji musi umieć odczytać nagłówek pliku — bez tego nie dałoby się go zapisać ani wysłać.
        if (built.Content is { } bytes && JpkDeclarationReader.Read(bytes, anyForm: true) is { Info: null } unread)
            built = (built.Document, null, [.. unread.Errors.Select(x => new JpkLedgerRemark(JpkLedgerRemarkKinds.Blocking, x)), .. built.Remarks], built.Rows);
        var current = book.For(definition.Kind, period.Value);
        var before = current is null || built.Document is null ? null : (await Build(current)).Document;
        var changes = before is null ? [] : JpkFileCompare.Changes(definition, before, built.Document!);
        var version = request.RowVersion;
        if (built.Content is not null && entry.Status == JpkDefinitionEntry.Draft && entry.TestedHash != Hash(entry))
        {
            entry.Tested(Hash(entry));
            await system.SaveChangesAsync(ct);
            version = Convert.ToBase64String(entry.RowVersion);
        }
        return new(built.Content is not null, [], built.Remarks, built.Rows, built.Content is null ? null : $"PROBA_{definition.Kind}_{period}.xml",
            built.Content is null ? null : Convert.ToBase64String(built.Content), before is null ? null : $"{current!.Definition.SystemCode}, {current.Origin}",
            [.. changes.Take(JpkLedgerFileService.MaxChanges)], changes.Length, version);
    }

    // --- Przenoszenie między instalacjami ---

    public async Task<JpkDefinitionFile> Export(int id, CancellationToken ct)
    {
        var entry = await Find(id, ct);
        var definition = Read<JpkDefinition>(entry.ContentJson);
        var all = (await system.OwnFields.AsNoTracking().ToListAsync(ct)).Select(Field).ToArray();
        var files = Files(entry);
        static JpkSchemaUpload Upload(JpkSchemaFile x) => new(x.FileName, Convert.ToBase64String(x.Content));
        var export = new JpkDefinitionExport(JpkDefinitionExport.Version, definition, Upload(files[0]), [.. files.Skip(1).Select(Upload)], files[0].Source,
            [.. OwnFieldPlaces.All.SelectMany(p => OwnFieldValues.Used(definition, all, p))]);
        return new($"definicja_{definition.Kind}_{definition.Variant}.json", Convert.ToBase64String(JsonSerializer.SerializeToUtf8Bytes(export, Readable)));
    }

    // Definicja z pliku staje się szkicem; brakujące pola własne powstają razem z nią. Próbny plik i zatwierdzenie — jak zawsze.
    public async Task<JpkDefinitionDetails> Import(JpkDefinitionImportRequest? request, VatEntryActor actor, CancellationToken ct)
    {
        if (request?.ContentBase64 is not { Length: > 0 and < 20_000_000 } text) throw Error(400, "validation_failed", "Wybierz plik definicji (najwyżej 14 MB).");
        JpkDefinitionExport? file = null;
        try { file = JsonSerializer.Deserialize<JpkDefinitionExport>(Convert.FromBase64String(text), Json); }
        catch (Exception error) when (error is JsonException or FormatException or NotSupportedException) { }
        if (file is not { Definition: not null, Schema: not null } || file.Format != JpkDefinitionExport.Version) throw Error(400, "jpk_definition_file", "To nie jest plik definicji JPK zapisany w VATowcu.");
        var (schema, files) = Load(file.Schema, file.Others);
        var definition = Complete(file.Definition, Carry(schema.Info, null));
        if (Write(definition).Length > MaxJson || definition.Name.Length > 200) throw Error(400, "validation_failed", "Definicja jest za duża.");
        return await Details(await Locked(async () =>
        {
            foreach (var field in (file.OwnFields ?? []).OfType<OwnField>().Take(500))
            {
                if (field.Problem() is { } problem) throw Error(400, "jpk_definition_file", $"Pole własne „{field.Label}”: {problem}");
                var existing = await system.OwnFields.SingleOrDefaultAsync(x => x.Place == field.Place && x.Name == field.Name, ct);
                if (existing is null) await AddField(field, actor, ct);
                else if (existing.Kind != field.Kind)
                    throw Error(409, "own_field_kind", $"Pole własne „{existing.Label}” ({existing.Name}) jest tu innego rodzaju: {OwnFieldKinds.Label(existing.Kind)}, a w pliku: {OwnFieldKinds.Label(field.Kind)}.");
            }
            return await Add(definition, files, Text(file.Source) is { Length: <= 1000 } source ? source : null, "plik definicji", null, null, actor, ct);
        }, ct), ct);
    }

    // --- Pola własne ---

    private static OwnFieldItem Item(OwnFieldEntry x) => new(x.Id, Field(x), x.IsActive, Convert.ToBase64String(x.RowVersion));

    private static string? Options(OwnField x) => x.Options is { Length: > 0 } list ? Write(list.Select(v => v.Trim())) : null;

    private async Task<OwnFieldEntry> AddField(OwnField field, VatEntryActor actor, CancellationToken ct)
    {
        var entry = new OwnFieldEntry(field.Place, field.Name, field.Kind, clock.GetUtcNow()) { Label = field.Label.Trim(), OptionsJson = Options(field) };
        system.OwnFields.Add(entry);
        await system.SaveChangesAsync(ct);
        Audit(JpkDefinitionChange.OwnField, entry.Id, "Create", actor, null, Write(Field(entry)));
        return entry;
    }

    // ADR-089 §12: wszystkie pola własne w kolejności miejsc (dokumenty, kartoteki, ewidencje, plik JPK), razem z ukrytymi.
    public async Task<OwnFieldItem[]> Fields(CancellationToken ct) =>
        [.. (await system.OwnFields.AsNoTracking().ToListAsync(ct)).OrderBy(x => Array.IndexOf(OwnFieldPlaces.All, x.Place)).ThenBy(x => x.Label, StringComparer.CurrentCulture).Select(Item)];

    public async Task<OwnFieldItem> CreateField(OwnFieldWriteRequest? request, VatEntryActor actor, CancellationToken ct)
    {
        if (request?.Field is not { Name: not null, Label: not null } field) throw Error(400, "validation_failed", "Brak danych pola.");
        if (field.Problem() is { } problem) throw Error(400, "validation_failed", problem);
        return Item(await Locked(async () =>
        {
            if (await system.OwnFields.AnyAsync(x => x.Place == field.Place && x.Name == field.Name, ct)) throw Error(409, "own_field_exists", $"Pole „{field.Name}” już jest w tym miejscu.");
            return await AddField(field, actor, ct);
        }, ct));
    }

    // Zmienia się nazwa na ekranach, lista wartości i widoczność. Pola używanego w obowiązującej definicji nie da się ukryć.
    public async Task<OwnFieldItem> SaveField(int id, OwnFieldWriteRequest? request, VatEntryActor actor, CancellationToken ct)
    {
        if (request?.Field is not { Label: not null } field) throw Error(400, "validation_failed", "Brak danych pola.");
        return Item(await Locked(async () =>
        {
            var entry = await system.OwnFields.SingleOrDefaultAsync(x => x.Id == id, ct) ?? throw Error(404, "own_field_not_found", "Nie ma już tego pola. Odśwież listę.");
            if (Convert.ToBase64String(entry.RowVersion) != request.RowVersion) throw Error(409, "own_field_stale", "Ktoś zmienił to pole. Odśwież listę i ponów zmianę.");
            var value = field with { Place = entry.Place, Name = entry.Name, Kind = entry.Kind };
            if (value.Problem() is { } problem) throw Error(400, "validation_failed", problem);
            if (!request.IsActive && entry.IsActive)
                foreach (var json in await system.JpkDefinitions.AsNoTracking().Where(x => x.Status == JpkDefinitionEntry.Approved).Select(x => x.ContentJson).ToListAsync(ct))
                    if (Read<JpkDefinition>(json) is var used && JpkDefinitionAreas.Words(used).Contains(JpkDataCatalog.OwnName(value)))
                        throw Error(409, "own_field_used", $"Z tego pola korzysta obowiązująca definicja „{used.Name}” ({used.SystemCode}).");
            string Snapshot() => Write(new { Field = Field(entry), entry.IsActive });
            var before = Snapshot();
            (entry.Label, entry.OptionsJson, entry.IsActive, entry.UpdatedAtUtc) = (value.Label.Trim(), Options(value), request.IsActive, clock.GetUtcNow());
            if (Snapshot() is var after && after != before) Audit(JpkDefinitionChange.OwnField, entry.Id, "Update", actor, before, after);
            return entry;
        }, ct));
    }
}
