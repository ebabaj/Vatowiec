using System.Reflection;
using System.Xml.Linq;
using Microsoft.EntityFrameworkCore;
using Vatowiec.Core.Application;
using Vatowiec.Core.Domain;
using Vatowiec.Core.Infrastructure.Persistence.Files;
using Vatowiec.SharedContracts;

namespace Vatowiec.Core.Infrastructure.Persistence;

// ADR-075: generator pliku JPK_V7M(3)/V7K(3) — składa dane z bazy firmy (parametry, Podmiot1, wiersze ewidencji),
// liczy podgląd i wytwarza plik (JpkV7Writer, Core.Application) zapisany w tabeli deklaracji (DeclarationService.AddGenerated).
public sealed class JpkVatFileService(CompanyDbContext db, CompanyFileStorage files, TimeProvider clock)
{
    private static readonly string[] Submitted = [DeclarationStatus.Sent, DeclarationStatus.Processing, DeclarationStatus.Accepted];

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

        var subject = await Subject(period, ct);
        var entries = await Entries(loadMonths, ct);
        var sameForm = form is null ? [] : await db.Declarations.AsNoTracking().Where(x => x.FormCode == form && x.Period == period).ToListAsync(ct);
        var corrects = sameForm.Where(x => Submitted.Contains(x.Status)).OrderByDescending(x => x.Id).FirstOrDefault();
        var unsent = sameForm.Count(x => x.Status == DeclarationStatus.Created);
        return new(form, period, [period], declarationMonths, allowed, profile.VatTaxOfficeCode, profile.JpkMergeEntryParts, subject, entries,
            corrects is null ? (byte)1 : (byte)2, corrects, unsent, errors);
    }

    // Podmiot1 (ADR-067 §3.4, ADR-075 §4): kontrahent 0 — NIP, nazwa na ostatni dzień okresu, forma działalności;
    // osoba fizyczna — imię, nazwisko, data urodzenia z kontaktu „Właściciel”; e-mail i telefon z kontaktu „Dla JPK”.
    private async Task<JpkV7Subject> Subject(int period, CancellationToken ct)
    {
        var lastDay = TablePeriods.Next(period).AddDays(-1);
        var company = await db.Contractors.AsNoTracking().Where(x => x.Id == 0)
            .Select(x => new { x.TaxId, x.LegalFormId, Name = CompanyDbContext.ContractorNameOn(x.Id, lastDay) }).SingleOrDefaultAsync(ct);
        var contacts = await db.ContractorContacts.AsNoTracking()
            .Where(x => x.ContractorId == 0 && (x.PositionId == ContactPosition.OwnerId || x.PositionId == ContactPosition.JpkContactId))
            .OrderBy(x => x.Id).ToListAsync(ct);
        var owner = contacts.FirstOrDefault(x => x.PositionId == ContactPosition.OwnerId);
        var jpk = contacts.FirstOrDefault(x => x.PositionId == ContactPosition.JpkContactId);
        var taxId = company?.TaxId is { } tax ? new string([.. tax.Where(char.IsAsciiDigit)]) : null;
        return new JpkV7Subject(taxId, company?.LegalFormId == LegalForm.NaturalPersonId, company?.Name, owner?.FirstName, owner?.Name,
            owner?.BirthDate, jpk?.Email, jpk?.Phone);
    }

    // Wiersze ewidencji miesięcy (ExportToJpk = 1) z numerem dokumentu i kontrahentem na dzień wystawienia (ADR-075 §5).
    private async Task<IReadOnlyList<JpkV7Entry>> Entries(int[] months, CancellationToken ct)
    {
        var selected = db.VatRegisterEntries.AsNoTracking().Where(e => months.Contains(e.Period) && e.ExportToJpk);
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
        var amounts = (await (from a in db.VatRegisterAmounts.AsNoTracking()
                              join e in selected on a.EntryId equals e.Id
                              select new { a.EntryId, a.Field, a.Amount }).ToListAsync(ct)).ToLookup(x => x.EntryId);
        var markers = (await (from m in db.VatRegisterMarkers.AsNoTracking()
                              join e in selected on m.EntryId equals e.Id
                              select new { m.EntryId, m.Code }).ToListAsync(ct)).ToLookup(x => x.EntryId, x => x.Code);
        return [.. rows.Select(x =>
        {
            var party = x.Party is { } id ? parties.GetValueOrDefault(id) : null;
            var sums = amounts[x.Id].GroupBy(a => a.Field, StringComparer.Ordinal).ToDictionary(g => g.Key, g => g.Sum(a => a.Amount), StringComparer.Ordinal);
            return new JpkV7Entry(x.Id, x.DocumentId, x.Register, x.Period, x.EventKind, x.IssueDate, x.SaleDate, x.ReceivedDate, party?.CountryCode,
                party?.TaxId, party?.VatEuId, x.Name, x.Number, x.KsefMarker, x.KsefNumber, x.JpkNoKsefMarker, [.. markers[x.Id]], sums,
                x.PaymentDueDate, x.PaidDate);
        })];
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
        var carried = previous?.CarryForward is { } amount && amount > 0 ? JpkV7DeclarationCalculator.Round(amount) : (long?)null;
        return (new JpkV7DeclarationInput(PreviousSurplus: carried, Flags: flags),
            previous is null ? null : $"nadwyżka z deklaracji {previous.DocumentNumber} ({previousPeriod / 100}-{previousPeriod % 100:00})");
    }

    private sealed record Built(JpkV7File File, JpkV7Build Build, JpkV7DeclarationResult? Declaration, IReadOnlyList<JpkV7Row> Sales,
        IReadOnlyList<JpkV7Row> Purchases, List<string> Errors);

    private Built Compose(Context context, bool records, bool declaration, JpkV7DeclarationInput input, DateTimeOffset now)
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
        var build = errors.Count == 0 && context.Form is not null ? JpkV7Writer.Build(file) : new JpkV7Build(null, []);
        errors.AddRange(build.Errors);
        return new(file, build, calculated, sales.Rows, purchases.Rows, errors);
    }

    private static string? Canonical(Func<XDocument, string?> part, JpkV7File file)
    {
        try { return part(JpkV7Writer.Write(file)); }
        catch (Exception error) when (error is ArgumentException or InvalidOperationException or NullReferenceException) { return null; }
    }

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
        var full = Compose(context, true, context.DeclarationAllowed, input, clock.GetUtcNow());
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
            var newRecords = Canonical(JpkV7Compare.Records, full.File with { Declaration = null });
            suggestRecords = lastRecords is null || newRecords != lastRecords;
            if (context.DeclarationAllowed && full.Declaration is not null)
                suggestDeclaration = lastDeclaration is null || Canonical(JpkV7Compare.Declaration, full.File) != lastDeclaration;
            if (!suggestRecords && !suggestDeclaration)
                warnings.Add("Ewidencja i deklaracja nie różnią się od ostatniego złożonego pliku za ten okres — korekta nie jest potrzebna.");
        }
        var built = Compose(context, request.Input is null ? suggestRecords || !suggestDeclaration : request.IncludeRecords,
            context.DeclarationAllowed && (request.Input is null ? suggestDeclaration : request.IncludeDeclaration), input, clock.GetUtcNow());
        warnings.AddRange(await Warnings(context, built, ct));
        var declaration = built.Declaration?.Declaration;
        return new JpkVatPreviewResponse(context.Form, context.Period, context.Purpose, context.DeclarationAllowed, suggestRecords,
            context.DeclarationAllowed && suggestDeclaration, context.Corrects?.Id, context.Corrects?.DocumentNumber, FromInput(suggested), source,
            declaration is null ? [] : [.. JpkV7DeclarationCalculator.Order.Where(declaration.Amounts.ContainsKey).Select(f => new JpkVatAmount(f, declaration.Amounts[f]))],
            declaration is null ? [] : [.. JpkV7DeclarationCalculator.Order.Where(declaration.Flags.Contains)],
            built.Sales.Count, built.Purchases.Count, JpkV7Writer.OutputTax(built.Sales), JpkV7Writer.InputTax(built.Purchases), context.Unsent,
            [.. built.Errors.Distinct()], [.. warnings]);
    }

    // Uwagi bez blokady (ADR-075 §8): dokumenty okresu jeszcze nieujęte w ewidencji, kontrahenci BRAK, miesiące kwartału
    // zmienione po wysłaniu ich pliku.
    private async Task<List<string>> Warnings(Context context, Built built, CancellationToken ct)
    {
        var warnings = new List<string>();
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
        if (context.Form == JpkV7Forms.Quarterly && context.DeclarationAllowed)
        {
            foreach (var month in context.DeclarationMonths.Where(m => m != context.Period))
            {
                var filed = await db.Declarations.AsNoTracking()
                    .Where(x => x.FormCode == context.Form && x.Period == month && Submitted.Contains(x.Status) && x.FileSha256 != null)
                    .OrderByDescending(x => x.Id).FirstOrDefaultAsync(ct);
                var label = $"{month / 100}-{month % 100:00}";
                if (filed is null) { warnings.Add($"Brak złożonego pliku JPK_V7K za {label} (tabela deklaracji)."); continue; }
                if (await StoredFile(filed, ct) is not { } document) continue;
                var (sales, purchases) = MonthRows(context, month);
                var file = built.File with { Month = month % 100, Declaration = null, Sales = sales.Rows, Purchases = purchases.Rows };
                if (Canonical(JpkV7Compare.Records, file) != JpkV7Compare.Records(document))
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
            new { Operation = "GenerateJpkV7", Request = request with { OperationId = null, Input = input } })));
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
        var built = Compose(context, request.IncludeRecords, request.IncludeDeclaration, ToInput(request.Input), now);
        if (built.Errors.Count > 0 || built.Build.Content is not { } content)
            throw Error(400, "jpk_vat_invalid", string.Join(Environment.NewLine, built.Errors.Distinct()));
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
                KsefMarker = row.KsefMarker
            })).ToList()
            : [];
        var local = TimeZoneInfo.ConvertTime(now, TimeZoneInfo.FindSystemTimeZoneById("Europe/Warsaw"));
        var fileName = $"{context.Form}_{context.Period}_{(context.Purpose == 1 ? "zlozenie" : "korekta")}_{local:yyyyMMdd-HHmmss}.xml";
        var (result, replayed) = await declarations.AddGenerated(operationId, hash, content, fileName, request.ComputerName,
            context.Purpose == 2 ? context.Corrects?.Id : null, entries, request.ReplaceUnsent ? unsent : [], actor, ct);
        if (replayed) return (await FromStored(declarations, result, ct), true);
        return (new JpkVatGenerateResponse(result, fileName, Convert.ToBase64String(content), [.. await Warnings(context, built, ct)]), false);
    }

    private static async Task<JpkVatGenerateResponse> FromStored(DeclarationService declarations, DeclarationResponse stored, CancellationToken ct)
    {
        var file = await declarations.File(stored.Id, DeclarationFileKinds.Xml, ct);
        return new JpkVatGenerateResponse(await declarations.Get(stored.Id, ct), file.FileName, file.ContentBase64, []);
    }
}
