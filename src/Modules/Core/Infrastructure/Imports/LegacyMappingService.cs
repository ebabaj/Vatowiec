using System.Text.Json;
using Microsoft.EntityFrameworkCore;
using Vatowiec.Core.Application;
using Vatowiec.Core.Application.Legacy;
using Vatowiec.Core.Domain;
using Vatowiec.Core.Infrastructure.Persistence;
using Vatowiec.SharedContracts;

namespace Vatowiec.Core.Infrastructure.Imports;

// ADR-080 §4.3: odpowiedniki słowników starego programu. Program proponuje (LegacyDictionaries), zapisuje się tylko to, co zatwierdził użytkownik.
public sealed class LegacyMappingService(CompanyDbContext db, LegacyImportService imports, OwnField[] ownFields, TimeProvider clock)
{
    private static readonly JsonSerializerOptions Json = new(JsonSerializerDefaults.Web);

    private static VatEntryException Error(int status, string code, string message) => new(status, code, message);
    private static LegacyTarget Target(LegacyMapping x) => new(x.DocumentKindId, null, x.AccountingCategoryId, x.VatCategoryId, x.VatRateId, x.VatRegisterId, x.CountryCode, x.IsReceiptInvoice, x.OwnFieldName);

    public async Task<LegacyMappingView> View(int batchId, CancellationToken ct)
    {
        var batch = await imports.Batch(batchId, ct);
        var package = await imports.Package(batch, ct);
        var items = LegacyDictionaries.Used(package, batch.StartYear, await imports.Documents(package, batch.StartYear, ct));
        var examples = LegacyDictionaries.Examples(package);
        var targets = await Targets(ct);
        var saved = await db.LegacyMappings.AsNoTracking().ToDictionaryAsync(x => (x.Kind, x.SourceKey), ct);
        var proposals = LegacyDictionaries.ProposeAll(items.Where(x => !saved.ContainsKey((x.Kind, x.Key))), targets).ToDictionary(x => (x.Item.Kind, x.Item.Key));
        var rows = items.Select(x =>
        {
            var (_, proposal, remark) = proposals.GetValueOrDefault((x.Kind, x.Key));
            var result = saved.GetValueOrDefault((x.Kind, x.Key)) is { } row
                ? new LegacyMappingRow(x.Kind, x.Key, x.Source, x.Description, x.Uses, x.FirstYear, x.LastYear, Target(row), null, null, Convert.ToBase64String(row.RowVersion))
                : new LegacyMappingRow(x.Kind, x.Key, x.Source, x.Description, x.Uses, x.FirstYear, x.LastYear, null, proposal, remark, null);
            return result with { Records = x.Records, Examples = examples(x) };
        });
        static string Text(string code, string? name) => string.IsNullOrWhiteSpace(name) || name == code ? code : $"{code} — {name}";
        return new([.. rows],
            [.. (await db.DocumentKinds.AsNoTracking().OrderBy(x => x.Symbol).ToListAsync(ct)).Select(x => new LegacyOption(x.Id, Text(x.Symbol, x.Name)))],
            [.. (await db.AccountingCategories.AsNoTracking().OrderBy(x => x.Code).ToListAsync(ct)).Select(x => new LegacyOption(x.Id, Text(x.Code, x.Name)))],
            [.. (await db.VatCategories.AsNoTracking().OrderBy(x => x.Id).ToListAsync(ct)).Select(x => new LegacyOption(x.Id, Text(x.Code, x.Name)))],
            [.. (await db.VatRates.AsNoTracking().OrderBy(x => x.Id).ToListAsync(ct)).Select(x => new LegacyOption(x.Id, x.Name ?? x.Code))],
            [.. (await db.VatRegisters.AsNoTracking().OrderBy(x => x.Id).ToListAsync(ct)).Select(x => new LegacyOption(x.Id, Text(x.Code, x.Name)))])
        {
            OwnFields = [.. LegacyOwnValues.Sources.SelectMany(s => ownFields.Where(f => f.Place == s.Place && f.Kind == OwnFieldKinds.Text).Select(f => new LegacyOwnOption(s.Key, f.Name, f.Label)))]
        };
    }

    private async Task<LegacyTargets> Targets(CancellationToken ct) => new(
        await db.DocumentKinds.AsNoTracking().OrderBy(x => x.Id).Select(x => new LegacyKindOption(x.Id, x.Symbol, x.Direction, x.IsActive)).ToArrayAsync(ct),
        await db.AccountingCategories.AsNoTracking().OrderBy(x => x.Id).Select(x => new LegacyCategoryOption(x.Id, x.Code, x.KpirField, x.ResearchCost, x.LumpSumRate, x.IsActive)).ToArrayAsync(ct),
        await db.VatCategories.AsNoTracking().OrderBy(x => x.Id).Select(x => new LegacyVatOption(x.Id, x.Code, x.IsActive)).ToArrayAsync(ct),
        await db.VatRates.AsNoTracking().OrderBy(x => x.Id).Select(x => new LegacyVatOption(x.Id, x.Code, x.IsActive)).ToArrayAsync(ct),
        await db.VatRegisters.AsNoTracking().OrderBy(x => x.Id)
            .Select(x => new LegacyRegisterOption(x.Id, x.Kind, x.DeductionPercent, x.FixedAssets, !x.FixedAssets && !x.ApplyProportion && !x.MarginPurchases, x.IsActive)).ToArrayAsync(ct))
    { OwnFields = ownFields };

    // Wszystkie pozycje jednym zapisem. Powtórzone żądanie z tą samą treścią nic nie zmienia, więc osobny klucz operacji nie jest potrzebny.
    public async Task<LegacyMappingView> Save(int batchId, LegacyMappingWrite[]? values, VatEntryActor actor, CancellationToken ct)
    {
        if (values is not { Length: > 0 and <= 2000 } || values.Any(x => x?.Target is null) || values.Select(x => (x.Kind, x.Key)).Distinct().Count() != values.Length)
            throw Error(400, "validation_failed", "Wskaż pozycje słowników do zatwierdzenia, każdą raz.");
        var package = await imports.Package(batchId, ct);
        var items = LegacyDictionaries.Used(package).ToDictionary(x => (x.Kind, x.Key));
        await using var transaction = await db.Database.BeginTransactionAsync(ct);
        await imports.Lock(batchId, ct);
        if (values.Any(x => x.Kind == LegacyMappingKinds.OwnField)) foreach (var name in new[] { "DocumentCreate", "OwnFields" }) await CompanyWriteLock.Acquire(db, name, ct);
        var targets = await Targets(ct);
        var rows = await db.LegacyMappings.ToDictionaryAsync(x => (x.Kind, x.SourceKey), ct);
        var changed = new List<(LegacyMapping Row, string? Before)>();
        var created = new List<DocumentKind>();
        foreach (var value in values)
        {
            if (!items.TryGetValue((value.Kind, value.Key), out var item)) throw Error(409, "legacy_mapping_unknown", "Tej pozycji nie ma już w danych starego programu. Odśwież listę.");
            var target = await Validated(item, value.Target, targets, created, ct);
            var row = rows.GetValueOrDefault((value.Kind, value.Key));
            if (row is not null && Target(row) == target) continue;
            if ((row is null ? null : Convert.ToBase64String(row.RowVersion)) != value.RowVersion) throw Error(409, "legacy_mapping_changed", $"Odpowiednik „{item.Source}” zmieniła w tym czasie inna osoba. Odśwież listę.");
            var before = row is null ? null : JsonSerializer.Serialize(Target(row), Json);
            if (row is null) db.LegacyMappings.Add(row = new LegacyMapping { Kind = value.Kind, SourceKey = value.Key });
            (row.DocumentKindId, row.AccountingCategoryId, row.VatCategoryId, row.VatRateId, row.VatRegisterId, row.CountryCode) =
                (target.DocumentKindId, target.AccountingCategoryId, target.VatCategoryId, target.VatRateId, target.VatRegisterId, target.CountryCode);
            (row.IsReceiptInvoice, row.OwnFieldName) = (target.IsReceiptInvoice, target.OwnField);
            changed.Add((row, before));
        }
        await db.SaveChangesAsync(ct);
        var audit = new TaxItemStore(db, clock);
        foreach (var (row, before) in changed) audit.Audit("LegacyMapping", row.Id, actor, before, JsonSerializer.Serialize(new { row.Kind, row.SourceKey, Target = Target(row) }, Json));
        foreach (var kind in created) audit.Audit("DocumentKind", kind.Id, actor, null, JsonSerializer.Serialize(new { kind.Symbol, kind.Name, kind.Direction, kind.IsActive }, Json));
        // Dokumenty i kontrahenci przeniesieni, zanim wskazano pole własne, dostają swoje wartości od razu.
        var filled = 0;
        var chosen = changed.Where(x => x.Row is { Kind: LegacyMappingKinds.OwnField, OwnFieldName: not null }).ToDictionary(x => x.Row.SourceKey, x => x.Row.OwnFieldName, StringComparer.Ordinal);
        if (chosen.Count > 0)
            foreach (var table in new[] { LegacyDocumentService.SourceTable, LegacyContractorService.SourceTable })
                filled += await LegacyOwnFields.Fill(db, package, chosen, table, await LegacyOwnFields.Created(db, table, ct), new HashSet<int>(), LegacyDocumentService.Marked(actor), clock.GetUtcNow(), ct);
        await db.SaveChangesAsync(ct);
        await transaction.CommitAsync(ct);
        return await View(batchId, ct) with { Filled = filled };
    }

    private async Task<LegacyTarget> Validated(LegacyDictionaryItem item, LegacyTarget x, LegacyTargets targets, List<DocumentKind> created, CancellationToken ct)
    {
        VatEntryException Invalid(string message) => Error(400, "validation_failed", $"„{item.Source}”: {message}");
        var isReceipt = x.IsReceiptInvoice && item.Kind == LegacyMappingKinds.DocumentKind;
        if (isReceipt && item.Side != "S") throw Invalid("fakturą do paragonu może być tylko dokument sprzedaży.");
        if (isReceipt && !await db.DocumentDescriptionKinds.AnyAsync(k => k.Code == JpkV7Fields.InvoiceToReceipt, ct))
            throw Invalid($"w słowniku rodzajów opisów dokumentu nie ma kodu {JpkV7Fields.InvoiceToReceipt} — dodaj go, żeby oznaczać faktury do paragonów.");
        switch (item.Kind)
        {
            case LegacyMappingKinds.DocumentKind when x.NewSymbol is { } wanted:
                var symbol = wanted.Trim().ToUpperInvariant();
                if (symbol.Length is 0 or > 16) throw Invalid("symbol nowego rodzaju ma od 1 do 16 znaków.");
                var direction = LegacyDictionaries.Direction(item.Side);
                if (created.Find(k => k.Symbol == symbol) is { } twin) return twin.Direction == direction ? new(twin.Id, IsReceiptInvoice: isReceipt) : throw Invalid($"rodzaj {symbol} powstaje już dla innej strony — podaj inny symbol.");
                if (targets.Kinds.Any(k => k.Symbol.Equals(symbol, StringComparison.OrdinalIgnoreCase))) throw Invalid($"rodzaj {symbol} już istnieje — wybierz go z listy albo podaj inny symbol.");
                var kind = new DocumentKind { Symbol = symbol, Name = item.Description.Length is > 0 and <= 100 ? item.Description : $"{symbol} — rodzaj ze starego programu", Direction = direction };
                db.DocumentKinds.Add(kind);
                await db.SaveChangesAsync(ct);
                created.Add(kind);
                return new(kind.Id, IsReceiptInvoice: isReceipt);
            case LegacyMappingKinds.DocumentKind:
                return targets.Kinds.Any(k => k.Id == x.DocumentKindId) ? new(x.DocumentKindId, IsReceiptInvoice: isReceipt) : throw Invalid("wybierz rodzaj dokumentu.");
            case LegacyMappingKinds.Category:
                return x.AccountingCategoryId is null || targets.Categories.Any(c => c.Id == x.AccountingCategoryId) ? new(AccountingCategoryId: x.AccountingCategoryId) : throw Invalid("nie ma takiej kategorii księgowej.");
            case LegacyMappingKinds.Vat:
                if (targets.VatCategories.All(c => c.Id != x.VatCategoryId)) throw Invalid("wybierz kategorię VAT.");
                if (x.VatRateId is not null && targets.VatRates.All(r => r.Id != x.VatRateId)) throw Invalid("nie ma takiej stawki VAT.");
                if (x.VatRegisterId is not null && targets.Registers.FirstOrDefault(r => r.Id == x.VatRegisterId)?.Kind != (item.Side == "S" ? VatRegisterKind.Sale : VatRegisterKind.Purchase))
                    throw Invalid(item.Side == "S" ? "wybierz rejestr sprzedaży." : "wybierz rejestr zakupu.");
                return new(VatCategoryId: x.VatCategoryId, VatRateId: x.VatRateId, VatRegisterId: x.VatRegisterId);
            case LegacyMappingKinds.OwnField:
                if (string.IsNullOrEmpty(x.OwnField)) return new();
                var place = LegacyOwnValues.Source(item.Key)!.Place;
                return targets.OwnFields.Any(f => f.Place == place && f.Name == x.OwnField && f.Kind == OwnFieldKinds.Text) ? new(OwnField: x.OwnField)
                    : throw Invalid($"wybierz pole własne typu „tekst” z miejsca „{OwnFieldPlaces.Label(place)}”.");
            default:
                var country = x.CountryCode?.Trim().ToUpperInvariant();
                return LegacyDictionaries.IsCountry(country) ? new(CountryCode: country) : throw Invalid("podaj dwuliterowy kod kraju, np. PL.");
        }
    }
}
