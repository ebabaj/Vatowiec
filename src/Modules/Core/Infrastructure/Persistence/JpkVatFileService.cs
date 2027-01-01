using System.Reflection;
using System.Xml.Linq;
using Microsoft.EntityFrameworkCore;
using Vatowiec.Core.Application;
using Vatowiec.Core.Domain;
using Vatowiec.Core.Infrastructure.Documents;
using Vatowiec.Core.Infrastructure.Persistence.Files;
using Vatowiec.SharedContracts;

namespace Vatowiec.Core.Infrastructure.Persistence;

// ADR-075: generator pliku JPK_V7M/V7K (wzór według miesiąca pliku) — składa dane z bazy firmy (parametry, Podmiot1, wiersze ewidencji),
// liczy podgląd i wytwarza plik (JpkV7Writer, Core.Application) zapisany w tabeli deklaracji (DeclarationService.AddGenerated).
public sealed class JpkVatFileService(CompanyDbContext db, CompanyFileStorage files, TimeProvider clock, JpkDefinitionBook? definitions = null)
{
    private readonly JpkDefinitionBook _definitions = definitions ?? JpkDefinitionBook.BuiltIn;
    // Próbny plik (ADR-089 §3): szkic definicji zamiast obowiązującej.
    private readonly JpkBookEntry? _trial;
    public JpkVatFileService(CompanyDbContext db, CompanyFileStorage files, TimeProvider clock, JpkDefinitionBook definitions, JpkBookEntry trial) : this(db, files, clock, definitions) => _trial = trial;
    internal static readonly string[] Submitted = [DeclarationStatus.Sent, DeclarationStatus.Processing, DeclarationStatus.Accepted];

    private sealed record Context(string? Form, int Period, int[] FileMonths, int[] DeclarationMonths, bool DeclarationAllowed, string? TaxOfficeCode,
        bool MergeParts, JpkV7Subject Subject, IReadOnlyList<JpkV7Entry> Entries, byte Purpose, Declaration? Corrects, int Unsent,
        List<string> Errors);

    private static DeclarationException Error(int status, string code, string message) => new(status, code, message);

    public static string SystemName()
    {
        var version = typeof(JpkVatFileService).Assembly.GetCustomAttribute<AssemblyInformationalVersionAttribute>()?.InformationalVersion ?? "";
        var plus = version.IndexOf('+', StringComparison.Ordinal);
        return $"{JpkV7Writer.SystemNamePrefix} {(plus >= 0 ? version[..plus] : version)}".Trim();
    }

    private async Task<Context> Load(int period, CancellationToken ct)
    {
        if (!TablePeriods.ValidMonth(period)) throw Error(400, "validation_failed", "Miesiąc w postaci RRRRMM.");
        var profile = await db.CompanyProfiles.AsNoTracking().SingleAsync(ct);
        var form = JpkV7Forms.FromProfile(profile.JpkVatForm is { } value ? (byte)value : null);
        var errors = new List<string>();
        if (form is null) errors.Add("Firma nie ma ustawionej formy JPK_VAT (Ustawienia firmy → Podatki).");
        var month = period % 100;
        var quarterly = form == JpkV7Forms.Quarterly;
        var first = quarterly ? period - (month - 1) % 3 : period;
        var declarationMonths = quarterly ? Enumerable.Range(first, 3).ToArray() : [period];
        var allowed = form is not null && (!quarterly || month % 3 == 0);
        var loadMonths = Enumerable.Range(first, period - first + 1).ToArray();

        var subject = await JpkSubjectReader.Read(db, TablePeriods.Next(period).AddDays(-1), ct);
        var entries = await Entries(db, loadMonths, ct);
        var sameForm = form is null ? [] : await db.Declarations.AsNoTracking().Where(x => x.FormCode == form && x.Period == period).ToListAsync(ct);
        var corrects = sameForm.Where(x => Submitted.Contains(x.Status)).OrderByDescending(x => x.Id).FirstOrDefault();
        var unsent = sameForm.Count(x => x.Status == DeclarationStatus.Created);
        return new(form, period, [period], declarationMonths, allowed, profile.VatTaxOfficeCode, profile.JpkMergeEntryParts, subject, entries,
            corrects is null ? (byte)1 : (byte)2, corrects, unsent, errors);
    }

    // Wiersze ewidencji miesięcy (ExportToJpk = 1) z numerem dokumentu i kontrahentem na dzień wystawienia (ADR-075 §5). Wspólne z VAT-UE (ADR-096).
    internal static async Task<IReadOnlyList<JpkV7Entry>> Entries(CompanyDbContext db, int[] months, CancellationToken ct, int[]? documents = null)
    {
        var selected = db.VatRegisterEntries.AsNoTracking().Where(e => months.Contains(e.Period) && e.ExportToJpk);
        if (documents is not null) selected = selected.Where(e => documents.Contains(e.DocumentId));
        var rows = await (
            from e in selected
            join d in db.Documents.AsNoTracking() on e.DocumentId equals d.Id
            join k in db.DocumentKinds.AsNoTracking() on d.DocumentKindId equals k.Id
            let party = (from p in db.DocumentParties
                         join role in db.DocumentPartyRoles on p.PartyRoleId equals role.Id
                         where p.DocumentId == d.Id && role.Code == (k.Direction == "Purchase" ? "Seller" : "Buyer")
                         orderby p.Id
                         select (int?)p.ContractorId).FirstOrDefault()
            select new
            {
                e.Id,
                e.DocumentId,
                e.Register,
                e.Period,
                e.EventKind,
                IssueDate = e.IssueDate ?? d.IssueDate,
                e.SaleDate,
                e.ReceivedDate,
                e.KsefMarker,
                e.PaymentDueDate,
                e.PaidDate,
                Number = d.Number ?? d.InternalNumber,
                d.KsefNumber,
                k.JpkNoKsefMarker,
                Party = party,
                Name = party == null ? null : CompanyDbContext.ContractorNameOn(party.Value, d.IssueDate)
            }).ToListAsync(ct);
        var partyIds = rows.Where(x => x.Party != null).Select(x => x.Party!.Value).Distinct().ToList();
        var parties = await db.Contractors.AsNoTracking().Where(x => partyIds.Contains(x.Id))
            .Select(x => new { x.Id, x.CountryCode, x.TaxId, x.VatEuId }).ToDictionaryAsync(x => x.Id, ct);
        var kept = await KeptPartyNumbers.Read(db, rows.Select(x => x.DocumentId), ct);
        var amounts = (await (from a in db.VatRegisterAmounts.AsNoTracking()
                              join e in selected on a.EntryId equals e.Id
                              select new { a.EntryId, a.Field, a.Amount }).ToListAsync(ct)).ToLookup(x => x.EntryId);
        var markers = (await (from m in db.VatRegisterMarkers.AsNoTracking()
                              join e in selected on m.EntryId equals e.Id
                              select new { m.EntryId, m.Code }).ToListAsync(ct)).ToLookup(x => x.EntryId, x => x.Code);
        return [.. rows.Select(x =>
        {
            var party = x.Party is { } id ? parties.GetValueOrDefault(id) : null;
            var old = party is null ? null : kept.Of(x.DocumentId, party.Id);
            var sums = amounts[x.Id].GroupBy(a => a.Field, StringComparer.Ordinal).ToDictionary(g => g.Key, g => g.Sum(a => a.Amount), StringComparer.Ordinal);
            return new JpkV7Entry(x.Id, x.DocumentId, x.Register, x.Period, x.EventKind, x.IssueDate, x.SaleDate, x.ReceivedDate, party?.CountryCode,
                old is null ? party?.TaxId : old.TaxId, old is null ? party?.VatEuId : old.VatEuId, x.Name, x.Number, x.KsefMarker, x.KsefNumber, x.JpkNoKsefMarker, [.. markers[x.Id]], sums,
                x.PaymentDueDate, x.PaidDate, x.Party);
        })];
    }

    // ADR-089: wiersze ewidencji kolejnych miesięcy dla pliku JPK innego niż JPK_V7 — z tą samą kolejnością i oznaczeniami.
    internal async Task<(JpkV7RowsResult Sales, JpkV7RowsResult Purchases)> Rows(int first, int last, CancellationToken ct)
    {
        var entries = await Entries(db, [.. Enumerable.Range(first, last - first + 1)], ct);
        var merge = await db.CompanyProfiles.AsNoTracking().Select(x => x.JpkMergeEntryParts).SingleAsync(ct);
        return (JpkV7Rows.Build(entries.Where(x => x.Register == VatRegisterKind.Sale), merge), JpkV7Rows.Build(entries.Where(x => x.Register == VatRegisterKind.Purchase), merge));
    }

    private static (JpkV7RowsResult Sales, JpkV7RowsResult Purchases) MonthRows(Context context, int month)
    {
        var entries = context.Entries.Where(x => x.Period == month).ToList();
        return (JpkV7Rows.Build(entries.Where(x => x.Register == VatRegisterKind.Sale), context.MergeParts),
            JpkV7Rows.Build(entries.Where(x => x.Register == VatRegisterKind.Purchase), context.MergeParts));
    }

    private static JpkV7DeclarationInput ToInput(JpkVatDeclarationInput? x) => x is null ? new() :
        new(x.PreviousSurplus, x.CashRegisterRelief, x.Abandoned, x.Refund, x.RefundTerm, x.RefundOffset, x.RefundOffsetTaxKind, x.Flags, x.Justification);

    private static JpkVatDeclarationInput FromInput(JpkV7DeclarationInput x) =>
        new(x.PreviousSurplus, x.CashRegisterRelief, x.Abandoned, x.Refund, x.RefundTerm, x.RefundOffset, x.RefundOffsetTaxKind, x.Flags?.ToArray(), x.Justification);

    private async Task<XDocument?> StoredFile(Declaration? row, CancellationToken ct)
    {
        if (row?.FileSha256 is null || row.FileStoreYear is not { } year) return null;
        try { return (await files.Get(year, row.FileSha256, ct)) is { } stored ? JpkV7Compare.Load(stored.Content) : null; }
        catch (FileStoreUnavailableException) { return null; }
        catch (FileStorePendingException) { return null; }
    }

    // Podpowiedź pól użytkownika (ADR-075 §6 pkt 4, 6): z ostatniego pliku okresu z deklaracją; bez niego — P_39 z „nadwyżki
    // do przeniesienia” ostatniej złożonej deklaracji za poprzedni okres rozliczeniowy i zaznaczenia z oznaczeń wierszy.
    private async Task<(JpkV7DeclarationInput Input, string? Source)> Suggested(Context context, IReadOnlyList<JpkV7Row> declarationRows, CancellationToken ct)
    {
        if (context.Form is null) return (new(), null);
        var latest = await db.Declarations.AsNoTracking()
            .Where(x => x.FormCode == context.Form && x.Period == context.Period && x.TaxDue != null && x.FileSha256 != null)
            .OrderByDescending(x => Submitted.Contains(x.Status)).ThenByDescending(x => x.Id).FirstOrDefaultAsync(ct);
        if (await StoredFile(latest, ct) is { } document && JpkV7Compare.Input(document) is { } fromFile)
            return (fromFile, $"z pliku {latest!.DocumentNumber}");
        var previousPeriod = TablePeriods.Of(TablePeriods.First(context.Period).AddMonths(context.Form == JpkV7Forms.Quarterly ? -3 : -1));
        var previous = await db.Declarations.AsNoTracking()
            .Where(x => x.Period == previousPeriod && x.TaxDue != null && Submitted.Contains(x.Status) && x.FormCode.StartsWith("JPK_V7"))
            .OrderByDescending(x => x.Id).FirstOrDefaultAsync(ct);
        var flags = JpkV7DeclarationCalculator.SuggestedFlags(declarationRows.Where(x => x.Register == VatRegisterKind.Sale)).ToArray();
        // ADR-080 §4.8: pierwsza deklaracja po przejściu ze starego VATowca — nadwyżka z jego ostatniego rozliczenia.
        var isQuarterly = context.Form == JpkV7Forms.Quarterly;
        if (previous is null && await db.LegacyVatSettlements.AsNoTracking().SingleOrDefaultAsync(x => x.Period == previousPeriod && x.IsQuarterly == isQuarterly && x.CarryForward > 0, ct) is { } old)
            return (new JpkV7DeclarationInput(PreviousSurplus: JpkV7DeclarationCalculator.Round(old.CarryForward), Flags: flags), $"nadwyżka ze starego VATowca ({previousPeriod / 100}-{previousPeriod % 100:00})");
        var carried = previous?.CarryForward is { } amount && amount > 0 ? JpkV7DeclarationCalculator.Round(amount) : (long?)null;
        return (new JpkV7DeclarationInput(PreviousSurplus: carried, Flags: flags),
            previous is null ? null : $"nadwyżka z deklaracji {previous.DocumentNumber} ({previousPeriod / 100}-{previousPeriod % 100:00})");
    }

    private sealed record Built(JpkV7File File, JpkV7Build Build, JpkV7DeclarationResult? Declaration, IReadOnlyList<JpkV7Row> Sales,
        IReadOnlyList<JpkV7Row> Purchases, List<string> Errors);

    // Definicja pliku okresu: własna zatwierdzona albo programu (ADR-089).
    private JpkBookEntry? Entry(Context context) => _trial ?? (context.Form is { } form ? _definitions.For(form, context.Period) : null);

    private static string Month(int period) => $"{period / 100}-{period % 100:00}";

    // Plik według definicji — razem z wartościami pól własnych, jeżeli definicja z nich korzysta.
    private async Task<JpkV7Build> Build(JpkBookEntry entry, JpkV7File file, OwnValue[]? own, CancellationToken ct)
    {
        var values = new OwnFieldValues(db, _definitions.OwnFields, entry.Definition);
        var contractors = await values.Contractors([.. (file.Sales ?? []).Concat(file.Purchases ?? []).Select(x => x.ContractorId).OfType<int>()], ct);
        return JpkV7Writer.Build(file, entry.File, _definitions.OwnFields, JpkVatData.Create(file, contractors).With(values.File(own)));
    }

    private async Task<Built> Compose(Context context, bool records, bool declaration, JpkV7DeclarationInput input, OwnValue[]? own, DateTimeOffset now, CancellationToken ct)
    {
        var errors = new List<string>(context.Errors);
        var (sales, purchases) = MonthRows(context, context.Period);
        if (records) errors.AddRange(sales.Errors.Concat(purchases.Errors));
        JpkV7DeclarationResult? calculated = null;
        if (declaration)
        {
            var entries = context.Entries.Where(x => context.DeclarationMonths.Contains(x.Period)).ToList();
            errors.AddRange(JpkV7Rows.ReliefErrors(entries));
            var rows = JpkV7Rows.ForDeclaration(entries);
            calculated = JpkV7DeclarationCalculator.Calculate(rows.Where(x => x.Register == VatRegisterKind.Sale),
                rows.Where(x => x.Register == VatRegisterKind.Purchase), input);
            errors.AddRange(calculated.Errors);
        }
        var file = new JpkV7File(context.Form ?? "", context.Purpose, context.TaxOfficeCode, context.Period / 100, context.Period % 100, now, SystemName(),
            context.Subject, calculated?.Declaration, records ? sales.Rows : null, records ? purchases.Rows : null);
        var entry = Entry(context);
        if (entry is null && context.Form is not null)
            errors.Add(context.Period < JpkV7Fields.FirstFilePeriod
                ? "Program wytwarza JPK_VAT za okresy od stycznia 2022 (wzory JPK_V7(2) i JPK_V7(3)). Plik za wcześniejszy okres złóż w innym programie."
                : $"Program nie ma definicji pliku {context.Form} za {ClosedPeriodAreas.Month(context.Period)}. Dodaje ją administrator: Ustawienia instalacji → Pliki JPK.");
        var build = errors.Count == 0 && entry is not null ? await Build(entry, file, own, ct) : new JpkV7Build(null, [], null, []);
        errors.AddRange(build.Errors);
        return new(file, build, calculated, sales.Rows, purchases.Rows, errors);
    }

    // Część pliku do porównania ze złożonym, według definicji miesiąca tego pliku (w I kwartale 2026 styczeń ma inny wzór niż luty i marzec).
    // null — pliku nie da się teraz zbudować, więc nie wiadomo, czy się różni.
    private async Task<string?> Canonical(Func<XDocument, string?> part, JpkBookEntry? definition, JpkV7File file, OwnValue[]? own, CancellationToken ct) =>
        definition is { } entry && (await Build(entry, file, own, ct)).Document is { } document ? part(document) : null;

    public async Task<JpkVatPreviewResponse> Preview(JpkVatFileRequest? request, CancellationToken ct)
    {
        if (request is null) throw Error(400, "validation_failed", "Brak danych pliku.");
        var context = await Load(request.Period, ct);
        var declarationRows = JpkV7Rows.ForDeclaration(context.Entries.Where(x => context.DeclarationMonths.Contains(x.Period)));
        var (suggested, source) = await Suggested(context, declarationRows, ct);
        var input = request.Input is null ? suggested : ToInput(request.Input);
        var warnings = new List<string>();

        // Zakres (ADR-075 §7): złożenie — cały plik; korekta — części różne od ostatniego złożonego pliku okresu.
        var (suggestRecords, suggestDeclaration) = (true, context.DeclarationAllowed);
        if (request.Own is { Length: > 200 }) throw Error(400, "validation_failed", "Za dużo pól własnych.");
        var full = await Compose(context, true, context.DeclarationAllowed, input, request.Own, clock.GetUtcNow(), ct);
        if (context.Purpose == 2)
        {
            var filed = await db.Declarations.AsNoTracking()
                .Where(x => x.FormCode == context.Form && x.Period == context.Period && Submitted.Contains(x.Status) && x.FileSha256 != null)
                .OrderByDescending(x => x.Id).ToListAsync(ct);
            string? lastRecords = null, lastDeclaration = null;
            foreach (var row in filed)
            {
                if (lastRecords is not null && lastDeclaration is not null) break;
                if (await StoredFile(row, ct) is not { } document) continue;
                lastRecords ??= JpkV7Compare.Records(document);
                lastDeclaration ??= JpkV7Compare.Declaration(document);
            }
            var newRecords = await Canonical(JpkV7Compare.Records, Entry(context), full.File with { Declaration = null }, request.Own, ct);
            suggestRecords = lastRecords is null || newRecords != lastRecords;
            if (context.DeclarationAllowed && full.Declaration is not null)
                suggestDeclaration = lastDeclaration is null || await Canonical(JpkV7Compare.Declaration, Entry(context), full.File, request.Own, ct) != lastDeclaration;
            if (!suggestRecords && !suggestDeclaration)
                warnings.Add("Ewidencja i deklaracja nie różnią się od ostatniego złożonego pliku za ten okres — korekta nie jest potrzebna.");
        }
        var built = await Compose(context, request.Input is null ? suggestRecords || !suggestDeclaration : request.IncludeRecords,
            context.DeclarationAllowed && (request.Input is null ? suggestDeclaration : request.IncludeDeclaration), input, request.Own, clock.GetUtcNow(), ct);
        warnings.AddRange(await Warnings(context, built, ct));
        var declaration = built.Declaration?.Declaration;
        return new JpkVatPreviewResponse(context.Form, context.Period, context.Purpose, context.DeclarationAllowed, suggestRecords,
            context.DeclarationAllowed && suggestDeclaration, context.Corrects?.Id, context.Corrects?.DocumentNumber, FromInput(suggested), source,
            declaration is null ? [] : [.. JpkV7DeclarationCalculator.Order.Where(declaration.Amounts.ContainsKey).Select(f => new JpkVatAmount(f, declaration.Amounts[f]))],
            declaration is null ? [] : [.. JpkV7DeclarationCalculator.Order.Where(declaration.Flags.Contains)],
            built.Sales.Count, built.Purchases.Count, JpkV7Writer.OutputTax(built.Sales), JpkV7Writer.InputTax(built.Purchases), context.Unsent,
            [.. built.Errors.Distinct()], [.. warnings], Entry(context)?.Origin,
            Entry(context) is { } used ? OwnFieldValues.Used(used.Definition, _definitions.OwnFields, OwnFieldPlaces.File) : [],
            built.Errors.Count == 0 && built.Build.Document is { } ready ? JpkFileCompare.Fingerprint(ready) : null);
    }

    private readonly Dictionary<int, (string Form, ILookup<string, string> Rows, bool External)?> _sent = [];

    // Ewidencja z ostatniego wysłanego pliku miesiąca (korekta samej deklaracji jej nie ma); null — któregoś z plików nie da się odczytać.
    private async Task<(string Form, ILookup<string, string> Rows, bool External)?> SentRows(int period, CancellationToken ct)
    {
        if (_sent.TryGetValue(period, out var known)) return known;
        (string, ILookup<string, string>, bool)? found = null;
        foreach (var row in await db.Declarations.AsNoTracking().Where(x => x.Period == period && x.FormCode.StartsWith("JPK_V7") && Submitted.Contains(x.Status))
            .OrderByDescending(x => x.CreatedAtUtc).ThenByDescending(x => x.Id).ToListAsync(ct))
        {
            XDocument? document;
            try { document = await StoredFile(row, ct); }
            catch (StoredFileCorruptException) { break; }
            if (document is null) break;
            if (JpkV7Compare.Rows(document, row.IsExternal) is not { } rows) continue;
            found = (row.FormCode, rows, row.IsExternal);
            break;
        }
        return _sent[period] = found;
    }

    /// <summary>
    /// ADR-092 §11.25: czy wiersze ewidencji dowodów o tych numerach są takie same jak w ostatnim wysłanym pliku miesiąca — zmiana, po której tak jest,
    /// nie wymaga korekty. False także wtedy, gdy nie da się tego ustalić (brak pliku, okres bez wzoru, braki w danych firmy).
    /// </summary>
    internal async Task<bool> MatchesSent(int period, IEnumerable<string?> numbers, CancellationToken ct)
    {
        var keys = numbers.Select(JpkV7Compare.DocumentKey).ToHashSet(StringComparer.Ordinal);
        if (keys.Contains("") || await SentRows(period, ct) is not { } sent) return false;
        return await Matches(period, sent, keys, ct) == true;
    }

    // ADR-100: miesiące, których ewidencja różni się od ostatniego wysłanego pliku. Pełne porównanie tylko tam, gdzie po wytworzeniu pliku coś się
    // zmieniło; gdy pliku nie da się odczytać albo porównać, program niczego nie twierdzi.
    internal async Task<int[]> ChangedSinceSent(int from, int to, CancellationToken ct)
    {
        var sent = (await db.Declarations.AsNoTracking().Where(x => x.Period >= from && x.Period <= to && x.FormCode.StartsWith("JPK_V7") && Submitted.Contains(x.Status))
            .Select(x => new { x.Id, Period = x.Period!.Value, x.CreatedAtUtc }).ToListAsync(ct)).GroupBy(x => x.Period).Select(g => g.OrderBy(x => x.CreatedAtUtc).ThenBy(x => x.Id).Last());
        List<int> result = [];
        foreach (var file in sent)
        {
            if (!await db.VatRegisterEntries.AnyAsync(x => x.Period == file.Period && x.UpdatedAtUtc > file.CreatedAtUtc, ct)
                && !await db.VatRegisterEntries.AnyAsync(x => x.Period == file.Period && db.Documents.Any(d => d.Id == x.DocumentId && d.UpdatedAtUtc > file.CreatedAtUtc), ct)
                && !await db.DeclarationEntries.AnyAsync(x => x.DeclarationId == file.Id && !db.VatRegisterEntries.Any(e => e.Id == x.EntryId && e.Period == file.Period), ct)) continue;
            if (await SentRows(file.Period, ct) is not { } rows) continue;
            var numbers = await (from e in db.VatRegisterEntries.AsNoTracking()
                                 join d in db.Documents.AsNoTracking() on e.DocumentId equals d.Id
                                 where e.Period == file.Period && e.ExportToJpk
                                 select d.Number ?? d.InternalNumber).Distinct().ToListAsync(ct);
            var keys = numbers.Select(JpkV7Compare.DocumentKey).Concat(rows.Rows.Select(x => x.Key)).Where(x => x.Length > 0).ToHashSet(StringComparer.Ordinal);
            if (await Matches(file.Period, rows, keys, ct) == false) result.Add(file.Period);
        }
        return [.. result];
    }

    // ADR-108: pola P_ deklaracji zapisanych w tych plikach. Pliku uszkodzonego albo niedostępnego nie ma w wyniku.
    internal async Task<IReadOnlyDictionary<int, IReadOnlyDictionary<string, decimal>>> DeclaredAmounts(int[] ids, CancellationToken ct)
    {
        var result = new Dictionary<int, IReadOnlyDictionary<string, decimal>>();
        foreach (var row in await db.Declarations.AsNoTracking().Where(x => ids.Contains(x.Id)).ToListAsync(ct))
        {
            try { if (await StoredFile(row, ct) is { } document && JpkDeclarationReader.DeclarationAmounts(document) is { } amounts) result[row.Id] = amounts; }
            catch (StoredFileCorruptException) { }
        }
        return result;
    }

    // null — nie da się porównać, bo program nie ma definicji pliku tego miesiąca.
    private async Task<bool?> Matches(int period, (string Form, ILookup<string, string> Rows, bool External) sent, HashSet<string> keys, CancellationToken ct)
    {
        var documents = await (from e in db.VatRegisterEntries.AsNoTracking()
                               join d in db.Documents.AsNoTracking() on e.DocumentId equals d.Id
                               where e.Period == period && e.ExportToJpk
                               select new { d.Id, Number = d.Number ?? d.InternalNumber }).Distinct().ToListAsync(ct);
        int[] same = [.. documents.Where(x => keys.Contains(JpkV7Compare.DocumentKey(x.Number))).Select(x => x.Id)];
        List<string> now = [];
        if (same.Length > 0)
        {
            var entries = await Entries(db, [period], ct, same);
            var profile = await db.CompanyProfiles.AsNoTracking().Select(x => new { x.VatTaxOfficeCode, x.JpkMergeEntryParts }).SingleAsync(ct);
            var sales = JpkV7Rows.Build(entries.Where(x => x.Register == VatRegisterKind.Sale), profile.JpkMergeEntryParts);
            var purchases = JpkV7Rows.Build(entries.Where(x => x.Register == VatRegisterKind.Purchase), profile.JpkMergeEntryParts);
            if (_definitions.For(sent.Form, period) is not { } definition) return null;
            if (sales.Errors.Count + purchases.Errors.Count > 0) return false;
            var file = new JpkV7File(sent.Form, 1, profile.VatTaxOfficeCode, period / 100, period % 100, clock.GetUtcNow(), SystemName(),
                await JpkSubjectReader.Read(db, TablePeriods.Next(period).AddDays(-1), ct), null, sales.Rows, purchases.Rows);
            if ((await Build(definition, file, null, ct)).Document is not { } document || JpkV7Compare.Rows(document, sent.External) is not { } rows) return false;
            now = [.. rows.SelectMany(x => x)];
        }
        return now.Order(StringComparer.Ordinal).SequenceEqual(keys.SelectMany(x => sent.Rows[x]).Order(StringComparer.Ordinal));
    }

    // Uwagi bez blokady (ADR-075 §8): dokumenty okresu jeszcze nieujęte w ewidencji, kontrahenci BRAK, miesiące kwartału
    // zmienione po wysłaniu ich pliku.
    private async Task<List<string>> Warnings(Context context, Built built, CancellationToken ct)
    {
        var warnings = new List<string>(built.Build.Warnings ?? []);
        var pending = new VatEntryService(db, clock);
        foreach (var (side, label) in new[] { (VatRegisterKind.Sale, "sprzedaży"), (VatRegisterKind.Purchase, "zakupu") })
        {
            try
            {
                var months = context.FileMonths;
                // Tylko dokumenty bez wiersza albo ujęte częściowo — wiersze z importu JPK mają stan „nie ustalono” (ADR-069 §13.2) i nie są brakiem.
                var count = (await pending.Pending(new VatPendingRequest(side, months.Min(), months.Max()), ct))
                    .Count(x => x.State is VatCoverageStates.None or VatCoverageStates.Partial);
                if (count > 0) warnings.Add($"Dokumenty {label} z tego miesiąca jeszcze nieujęte (albo ujęte częściowo) w ewidencji: {count}. Zobacz DOKUMENTY → Rejestry VAT → „Dokumenty do ujęcia”.");
            }
            catch (VatEntryException error) { warnings.Add(error.Message); }
        }
        var missing = built.Sales.Count(x => x.Number == "BRAK") + built.Purchases.Count(x => x.Number == "BRAK");
        if (missing > 0) warnings.Add($"Wiersze bez numeru kontrahenta (w pliku „BRAK”): {missing}.");
        // Plik według wzoru (2) powstaje dziś zwykle jako korekta. Cel wynika tylko z tabeli deklaracji, więc przy pliku wysłanym z innego programu użytkownik
        // musi go najpierw dodać — program nie zakłada, że był złożony.
        if (context.Purpose == 1 && context.Form is not null && context.Period is >= JpkV7Fields.FirstFilePeriod and < JpkV7Fields.FirstPeriod)
            warnings.Add($"W tabeli deklaracji nie ma złożonego pliku za {Month(context.Period)}, więc powstanie złożenie (cel 1), a nie korekta. Jeżeli plik za ten miesiąc wysłano "
                + "z innego programu, najpierw dodaj go: RAPORTY → Deklaracje.");
        if (context.Form == JpkV7Forms.Quarterly && context.DeclarationAllowed)
        {
            foreach (var month in context.DeclarationMonths.Where(m => m != context.Period))
            {
                var filed = await db.Declarations.AsNoTracking()
                    .Where(x => x.FormCode == context.Form && x.Period == month && Submitted.Contains(x.Status) && x.FileSha256 != null)
                    .OrderByDescending(x => x.Id).FirstOrDefaultAsync(ct);
                var label = Month(month);
                if (filed is null) { warnings.Add($"Brak złożonego pliku JPK_V7K za {label} (tabela deklaracji)."); continue; }
                if (await StoredFile(filed, ct) is not { } document) continue;
                var (sales, purchases) = MonthRows(context, month);
                var file = built.File with { Month = month % 100, Declaration = null, Sales = sales.Rows, Purchases = purchases.Rows };
                if (await Canonical(JpkV7Compare.Records, _definitions.For(built.File.Form, month), file, null, ct) is { } current && current != JpkV7Compare.Records(document))
                    warnings.Add($"Ewidencja za {label} zmieniła się po złożeniu pliku {filed.DocumentNumber} — rozważ korektę ewidencji tego miesiąca.");
            }
        }
        return warnings;
    }

    // Wytworzenie pliku (ADR-075 §7–§8): plik zgodny z XSD trafia do tabeli deklaracji i bazy plików roku z Lp. wierszy.
    public async Task<(JpkVatGenerateResponse Result, bool Replay)> Generate(JpkVatFileRequest? request, DeclarationActor actor, CancellationToken ct)
    {
        if (request?.OperationId is not { } operationId || operationId == Guid.Empty) throw Error(400, "operation_key_missing", "Brak klucza operacji.");
        var declarations = new DeclarationService(db, files, clock);
        // Hash żądania, bez zmiennych danych pliku (czas, bieżąca ewidencja). Flagi są zbiorem.
        var input = request.Input;
        if (input?.Flags is { } flags) input = input with { Flags = [.. flags.Distinct().Order(StringComparer.Ordinal)] };
        var hash = Convert.ToHexString(System.Security.Cryptography.SHA256.HashData(System.Text.Json.JsonSerializer.SerializeToUtf8Bytes(
            new { Operation = "GenerateJpkV7", Request = request with { OperationId = null, Input = input, Fingerprint = null } })));
        if (await declarations.Previous(operationId, actor, ct) is { } previous)
            return (await FromStored(declarations, DeclarationService.Replay(previous, hash).Item1, ct), true);
        var context = await Load(request.Period, ct);
        if (!request.IncludeRecords && !request.IncludeDeclaration) throw Error(400, "validation_failed", "Wybierz część pliku: ewidencję, deklarację albo obie.");
        if (request.IncludeDeclaration && !context.DeclarationAllowed)
            throw Error(400, "validation_failed", "JPK_V7K zawiera deklarację tylko w pliku za ostatni miesiąc kwartału.");
        if (context.Purpose == 1 && (!request.IncludeRecords || request.IncludeDeclaration != context.DeclarationAllowed))
            throw Error(400, "validation_failed", context.DeclarationAllowed
                ? "Pierwszy plik za ten okres (złożenie) zawiera ewidencję i deklarację."
                : "Pierwszy plik za ten miesiąc (złożenie) zawiera ewidencję.");
        if (request.IncludeDeclaration && !request.InstructionsAccepted)
            throw Error(400, "jpk_vat_instructions", "Zaznacz „Zapoznałem się z pouczeniami” — bez tego plik z deklaracją nie powstanie.");
        var now = clock.GetUtcNow();
        var built = await Compose(context, request.IncludeRecords, request.IncludeDeclaration, ToInput(request.Input), request.Own, now, ct);
        if (built.Errors.Count > 0 || built.Build.Content is not { } content)
            throw Error(400, "jpk_vat_invalid", string.Join(Environment.NewLine, built.Errors.Distinct()));
        // Plik ma mieć treść pokazaną w podglądzie (ADR-075 §12) — ewidencja mogła się w tym czasie zmienić na innym stanowisku.
        if (request.Fingerprint is { } shown && (built.Build.Document is not { } document || JpkFileCompare.Fingerprint(document) != shown))
            throw Error(409, "jpk_vat_changed", "Dane pliku zmieniły się od ostatniego podglądu. Przelicz plik i sprawdź go jeszcze raz.");
        var unsent = await db.Declarations.AsNoTracking()
            .Where(x => x.FormCode == context.Form && x.Period == context.Period && x.Status == DeclarationStatus.Created).Select(x => x.Id).ToListAsync(ct);
        if (unsent.Count > 0 && !request.ReplaceUnsent)
        {
            // Równoległe żądanie mogło zakończyć zapis w czasie budowy XML.
            if (await declarations.Previous(operationId, actor, ct) is { } concurrent)
                return (await FromStored(declarations, DeclarationService.Replay(concurrent, hash).Item1, ct), true);
            throw Error(409, "jpk_vat_unsent_exists", $"W tabeli deklaracji jest niewysłany plik {context.Form} za ten okres ({unsent.Count}). Zastąpić go nowym?");
        }
        var entries = request.IncludeRecords
            ? built.Sales.Concat(built.Purchases).SelectMany(row => row.EntryIds.Select(id => new DeclarationEntry
            {
                EntryId = id,
                Register = row.Register,
                LineNumber = row.Lp,
                // Oznaczenie zapisane tylko wtedy, gdy jest w pliku: po statusie „Przyjęty” zostaje utrwalone w wierszu ewidencji.
                KsefMarker = JpkV7Fields.HasKsefMarkers(context.Period) ? row.KsefMarker : null
            })).ToList()
            : [];
        var local = PolishTime.Local(now);
        var fileName = $"{context.Form}_{context.Period}_{(context.Purpose == 1 ? "zlozenie" : "korekta")}_{local:yyyyMMdd-HHmmss}.xml";
        var (result, replayed) = await declarations.AddGenerated(operationId, hash, content, fileName, request.ComputerName,
            context.Purpose == 2 ? context.Corrects?.Id : null, entries, request.ReplaceUnsent ? unsent : [], actor, ct, entry: Entry(context));
        if (replayed) return (await FromStored(declarations, result, ct), true);
        return (new JpkVatGenerateResponse(result, fileName, Convert.ToBase64String(content), [.. await Warnings(context, built, ct)]), false);
    }

    // Plik według szkicu — bez zapisu: cały plik miesiąca z polami deklaracji podanymi w próbie.
    public async Task<(XDocument? Document, byte[]? Content, string[] Errors, string[] Warnings, int Rows)> Trial(JpkVatFileRequest? request, CancellationToken ct)
    {
        if (request is null) throw Error(400, "validation_failed", "Brak danych pliku.");
        var context = await Load(request.Period, ct);
        if (_trial is { } trial && context.Form != trial.Definition.Kind)
            throw Error(400, "validation_failed", $"Ta firma składa {context.Form ?? "JPK_VAT bez ustawionej formy"}. Próbny plik {trial.Definition.SystemCode} zrób na firmie z tą formą.");
        var built = await Compose(context, true, context.DeclarationAllowed, ToInput(request.Input), request.Own, clock.GetUtcNow(), ct);
        return (built.Build.Document, built.Build.Content, [.. built.Errors.Distinct()], [.. built.Build.Warnings ?? []], built.Sales.Count + built.Purchases.Count);
    }

    private static async Task<JpkVatGenerateResponse> FromStored(DeclarationService declarations, DeclarationResponse stored, CancellationToken ct)
    {
        var file = await declarations.File(stored.Id, DeclarationFileKinds.Xml, ct);
        return new JpkVatGenerateResponse(await declarations.Get(stored.Id, ct), file.FileName, file.ContentBase64, []);
    }
}
