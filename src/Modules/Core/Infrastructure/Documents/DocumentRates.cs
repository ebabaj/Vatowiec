using System.Globalization;
using System.Text.Json;
using Microsoft.EntityFrameworkCore;
using Vatowiec.Core.Application;
using Vatowiec.Core.Domain;
using Vatowiec.Core.Infrastructure.Persistence;
using Vatowiec.SharedContracts;

namespace Vatowiec.Core.Infrastructure.Documents;

// ADR-095: kursy waluty dokumentu (do VAT i do podatku dochodowego) wpisywane przy zapisie. Dzień i tabelę wskazuje wyłącznie ExchangeRateRules;
// kursy czytamy z bazy systemowej osobnym odczytem i zapisujemy w dokumencie kopię. Kursu z faktury albo wpisanego przez użytkownika nie zastępujemy.
public sealed class DocumentRates(CompanyDbContext db, IExchangeRateReader tables)
{
    private const string VatName = "Kurs VAT", IncomeName = "Kurs PIT";

    private sealed record Setup(Dictionary<string, int> Kinds, Dictionary<int, string> Categories, Dictionary<int, (string Direction, string? InvoiceKind)> Documents, int? Cash, int? Advance);
    private Setup? _setup;
    private (DateOnly? A, DateOnly? B)? _checked;
    private readonly Dictionary<(string, DateOnly), (PublishedRate? Rate, string? Problem)> _chosen = [];

    private async Task<Setup> Load(CancellationToken ct) => _setup ??= new(
        await db.ExchangeRateKinds.AsNoTracking().ToDictionaryAsync(x => x.Code, x => x.Id, StringComparer.Ordinal, ct),
        await db.VatCategories.AsNoTracking().ToDictionaryAsync(x => x.Id, x => x.Code, ct),
        (await db.DocumentKinds.AsNoTracking().Select(x => new { x.Id, x.Direction, x.InvoiceKind }).ToListAsync(ct)).ToDictionary(x => x.Id, x => (x.Direction, x.InvoiceKind)),
        await db.DocumentDescriptionKinds.AsNoTracking().Where(x => x.Code == "CASH").Select(x => (int?)x.Id).FirstOrDefaultAsync(ct),
        await db.DocumentRelationKinds.AsNoTracking().Where(x => x.Code == AdvanceLinks.Kind).Select(x => (int?)x.Id).FirstOrDefaultAsync(ct));

    private static bool Foreign(string? currency) => !string.IsNullOrWhiteSpace(currency) && currency.Trim() != "PLN";
    private static bool Whole(DocumentExchangeRateData x) => x.LineIndex is null && x.PaymentIndex is null;
    private static IEnumerable<DocumentExchangeRateData> Of(DocumentData data, int? kind) => (data.ExchangeRates ?? []).Where(x => Whole(x) && x.ExchangeRateKindId == kind);

    private static RateSource Source(Setup setup, DocumentData data)
    {
        var h = data.Header;
        var (direction, invoiceKind) = setup.Documents.GetValueOrDefault(h.DocumentKindId, (DocumentDirection.Internal, null));
        var line = setup.Kinds.GetValueOrDefault(DocumentRateKinds.Line);
        var advance = setup.Kinds.GetValueOrDefault(DocumentRateKinds.Advance);
        var own = (data.ExchangeRates ?? []).Where(x => x.ExchangeRateKindId == line && x.Rate is not null).Select(x => x.LineIndex).OfType<int>().ToHashSet();
        string? Category(int? id) => id is { } x ? setup.Categories.GetValueOrDefault(x) : null;
        return new(direction, invoiceKind, h.CurrencyCode!.Trim(), h.IssueDate, h.SaleDate,
            (data.Payments ?? []).Where(x => x.PaymentKind is DocumentPaymentKind.Paid or DocumentPaymentKind.Advance).Min(x => x.Date),
            (data.Descriptions ?? []).Any(x => x.LineIndex is null && x.DescriptionKindId == setup.Cash && x.Value?.Trim() is not (null or "" or "0")),
            (data.ExchangeRates ?? []).Any(x => Whole(x) && x.ExchangeRateKindId == advance && x.Rate is not null),
            [.. (data.Lines ?? []).Select((x, i) => (Line: x, Index: i)).Where(x => !x.Line.IsBeforeCorrection)
                .Select(x => new RateLine(Category(x.Line.VatCategoryId), x.Line.LineSaleDate, own.Contains(x.Index)))],
            [.. (data.VatSummaries ?? []).Select(x => new RateTax(Category(x.VatCategoryId), x.VatAmount is not (null or 0), x.VatAmountPLN is not null))],
            // Faktura zaliczkowa nie jest fakturą pierwotną korekty — jej kurs nie przechodzi na dokument.
            [.. (data.Relations ?? []).Where(x => x.RelationKindId != setup.Advance).Select(x => x.RelatedDocumentId).OfType<int>().Distinct().Order()]);
    }

    /// <summary>Dokument z kursami dobranymi do jego dat i kategorii. <paramref name="before"/> — zapisana treść (null — nowy dokument): bez zmiany
    /// danych, od których zależy kurs, zapisane kursy zostają. <paramref name="ask"/> — polecenie „Uzupełnij kurs”.</summary>
    public async Task<DocumentData> Assign(DocumentData? before, DocumentData data, List<string> notes, bool ask, CancellationToken ct)
    {
        // Oznaczenie „wpisany przez program” należy tylko do kursu, który program rzeczywiście zapisał.
        if (data.ExchangeRates is { Length: > 0 } given && given.Any(x => x.IsAutomatic && before?.ExchangeRates?.Contains(x) != true))
            data = data with { ExchangeRates = [.. given.Select(x => x.IsAutomatic && before?.ExchangeRates?.Contains(x) != true ? x with { IsAutomatic = false } : x)] };
        if (!Foreign(data.Header.CurrencyCode))
            return data.ExchangeRates?.Any(x => x.IsAutomatic) == true ? data with { ExchangeRates = [.. data.ExchangeRates.Where(x => !x.IsAutomatic)] } : data;
        var setup = await Load(ct);
        var source = Source(setup, data);
        if (!ask && before is not null && Foreign(before.Header.CurrencyCode) && JsonSerializer.Serialize(Source(setup, before)) == JsonSerializer.Serialize(source)) return data;
        List<(string Name, string Text)> told = [];
        foreach (var (code, name, days) in new[] { (DocumentRateKinds.Document, VatName, ExchangeRateRules.Vat(source)), (DocumentRateKinds.Income, IncomeName, ExchangeRateRules.Income(source)) })
        {
            if (!setup.Kinds.TryGetValue(code, out var kind)) continue;
            var current = Of(data, kind).ToList();
            if (current.Any(x => !x.IsAutomatic && x.Rate is not null))
            {
                if (ask) told.Add((name, "zostaje wpisany wcześniej"));
                continue;
            }
            var (rate, problem) = days.Skipped ? (null, null) : days.FromOriginal ? await Original(source, code, setup, ct) : await Find(source.Currency, days, ct);
            var found = rate is null ? null : rate with { ExchangeRateKindId = kind, IsAutomatic = true };
            if (found is not null && current is [var same] && same == found) continue;
            if (found is not null || current.Count > 0) data = data with { ExchangeRates = [.. (data.ExchangeRates ?? []).Where(x => !current.Contains(x)), .. found is null ? [] : new[] { found }] };
            if (found is not null) told.Add((name, $"{ExchangeRateRules.Text(found.Rate!.Value)}{(found.RateTable is { } table ? $" (tabela {table} z {ExchangeRateRules.Text(found.RateDate!.Value)})" : "")}" +
                (days.FromOriginal ? " z faktury pierwotnej" : $", ostatni przed {ExchangeRateRules.Text(days.Days[0])}")));
            else if (problem is not null) told.Add((name, $"program go nie wpisał: {problem}"));
        }
        notes.AddRange(told.GroupBy(x => x.Text).Select(x => $"{string.Join(" i ", x.Select(n => n.Name))}: {x.Key}."));
        return data;
    }

    // Zapis, który tworzy tabele zależne sam (import JPK_FA): dokument już zapisany w transakcji.
    public async Task AssignStored(int documentId, CancellationToken ct)
    {
        var data = (await DocumentStore.Load(db, Guid.Empty, documentId, ct))!.Data;
        if (!Foreign(data.Header.CurrencyCode)) return;
        var assigned = await Assign(null, data, [], false, ct);
        db.DocumentExchangeRates.AddRange((assigned.ExchangeRates ?? []).Where(x => x.IsAutomatic).Select(x => new DocumentExchangeRate
        { DocumentId = documentId, ExchangeRateKindId = x.ExchangeRateKindId, Rate = x.Rate, RateDate = x.RateDate, RateTable = x.RateTable, IsAutomatic = true }));
        await db.SaveChangesAsync(ct);
    }

    private async Task<(DocumentExchangeRateData? Rate, string? Problem)> Find(string currency, RateDays days, CancellationToken ct)
    {
        if (days.Problem is { } reason) return (null, reason);
        List<PublishedRate> found = [];
        foreach (var day in days.Days)
        {
            var (rate, problem) = await Choose(currency, day, ct);
            if (rate is null) return (null, problem);
            found.Add(rate);
        }
        if (found.DistinctBy(x => x.TableNumber).Count() > 1)
            return (null, $"pozycje mają różne daty ({string.Join(", ", days.Days.Take(3).Select(ExchangeRateRules.Text))}) i różne kursy, wpisz właściwy");
        return (new(0, found[0].Mid, RateDate: found[0].EffectiveDate, RateTable: found[0].TableNumber), null);
    }

    private async Task<(PublishedRate? Rate, string? Problem)> Choose(string currency, DateOnly day, CancellationToken ct)
    {
        if (_chosen.TryGetValue((currency, day), out var known)) return known;
        _checked ??= await tables.CheckedThrough(ct);
        return _chosen[(currency, day)] = ExchangeRateRules.Choose(currency, day, await tables.Before(currency, "A", day, ct), await tables.Before(currency, "B", day, ct), _checked.Value.A, _checked.Value.B);
    }

    // Art. 31b ust. 1 ustawy o VAT: korekta ma kurs faktury pierwotnej (w podatku dochodowym tak samo — ADR-095 §2).
    private async Task<(DocumentExchangeRateData? Rate, string? Problem)> Original(RateSource source, string code, Setup setup, CancellationToken ct)
    {
        if (source.Originals.Length == 0) return (null, "korekta nie wskazuje faktury pierwotnej w programie");
        var documents = await db.Documents.AsNoTracking().Where(x => source.Originals.Contains(x.Id)).Select(x => new { x.Id, x.CurrencyCode }).ToListAsync(ct);
        if (documents.Any(x => x.CurrencyCode != source.Currency)) return (null, "faktura pierwotna jest w innej walucie, wpisz kurs ręcznie");
        var rows = await db.DocumentExchangeRates.AsNoTracking().Where(x => source.Originals.Contains(x.DocumentId) && x.DocumentPaymentId == null && x.Rate != null).ToListAsync(ct);
        List<DocumentExchangeRate> found = [];
        foreach (var document in documents)
        {
            var own = rows.Where(x => x.DocumentId == document.Id).ToList();
            var kind = setup.Kinds.GetValueOrDefault(code);
            var whole = own.Where(x => x.DocumentLineId is null && x.ExchangeRateKindId == kind).ToList();
            if (whole.Count == 0 && code == DocumentRateKinds.Document)
                whole = [.. own.Where(x => x.DocumentLineId is null ? x.ExchangeRateKindId == setup.Kinds.GetValueOrDefault(DocumentRateKinds.Advance)
                    : x.ExchangeRateKindId == setup.Kinds.GetValueOrDefault(DocumentRateKinds.Line))];
            if (whole.Count == 0) return (null, "faktura pierwotna nie ma kursu, uzupełnij go najpierw na niej");
            found.AddRange(whole);
        }
        if (found.DistinctBy(x => x.Rate).Count() > 1) return (null, "faktury pierwotne mają różne kursy, wpisz właściwy");
        return (new(0, found[0].Rate, RateDate: found[0].RateDate, RateTable: found[0].RateDate is null ? null : found[0].RateTable), null);
    }

    // Kurs wpisywany na liście dokumentów. Pokazywany jest także kurs podany w fakturze (tak samo liczy DocumentTableQuery).
    public async Task<string?> Current(DocumentData data, string field, CancellationToken ct) => Shown(await Load(ct), data, field)?.ToString("0.########", CultureInfo.InvariantCulture);

    private static decimal? Shown(Setup setup, DocumentData data, string field)
    {
        int? Kind(string code) => setup.Kinds.TryGetValue(code, out var id) ? id : null;
        decimal? Rate(string code) => Of(data, Kind(code)).Select(x => x.Rate).FirstOrDefault(x => x is not null);
        if (field == DocumentFields.RateIncome) return Rate(DocumentRateKinds.Income);
        if ((Rate(DocumentRateKinds.Document) ?? Rate(DocumentRateKinds.Advance)) is { } whole) return whole;
        return FromLines(setup, data).Distinct().ToList() is [var one] ? one : null;
    }

    private static IEnumerable<decimal> FromLines(Setup setup, DocumentData data) => (data.ExchangeRates ?? [])
        .Where(x => x.LineIndex is not null && x.ExchangeRateKindId == setup.Kinds.GetValueOrDefault(DocumentRateKinds.Line)).Select(x => x.Rate).OfType<decimal>();

    public async Task<DocumentData> Set(DocumentData data, string field, string? value, CancellationToken ct)
    {
        var setup = await Load(ct);
        if (!Foreign(data.Header.CurrencyCode)) throw new DocumentFieldException("document_field_form", "Dokument jest w złotych, więc nie ma kursu. Najpierw wpisz walutę.");
        if (field == DocumentFields.RateVat && FromLines(setup, data).Any())
            throw new DocumentFieldException("document_field_form", "Kurs VAT podają pozycje faktury — zmień go w formularzu dokumentu, w kursach.");
        if (!setup.Kinds.TryGetValue(field == DocumentFields.RateVat ? DocumentRateKinds.Document : DocumentRateKinds.Income, out var kind))
            throw new DocumentFieldException("document_field_form", "W słowniku rodzajów kursów brakuje pozycji potrzebnej do zapisu kursu.");
        decimal? rate = value is null ? null : decimal.TryParse(value, NumberStyles.AllowDecimalPoint, CultureInfo.InvariantCulture, out var number) && number > 0 && decimal.Round(number, 8) == number ? number
            : throw new DocumentFieldException("validation_failed", "Wpisz kurs większy od zera, najwyżej z 8 miejscami po przecinku.");
        return data with
        {
            ExchangeRates = [.. (data.ExchangeRates ?? []).Where(x => !(Whole(x) && x.ExchangeRateKindId == kind)), .. rate is null ? [] : new[] { new DocumentExchangeRateData(kind, rate) }]
        };
    }

    // Kursy całego dokumentu należą do VATowca, nie do treści faktury z KSeF.
    public async Task<DocumentData> WithoutOwn(DocumentData data, CancellationToken ct)
    {
        var setup = await Load(ct);
        int[] own = [setup.Kinds.GetValueOrDefault(DocumentRateKinds.Document), setup.Kinds.GetValueOrDefault(DocumentRateKinds.Income)];
        return data with { ExchangeRates = [.. (data.ExchangeRates ?? []).Where(x => !(Whole(x) && own.Contains(x.ExchangeRateKindId)))] };
    }

    // Waluta obca bez kursu do podatku dochodowego — wpis do księgi nie mógł jeszcze powstać.
    public async Task<bool> LacksIncome(DocumentData data, CancellationToken ct) =>
        Foreign(data.Header.CurrencyCode) && Shown(await Load(ct), data, DocumentFields.RateIncome) is null;
}
