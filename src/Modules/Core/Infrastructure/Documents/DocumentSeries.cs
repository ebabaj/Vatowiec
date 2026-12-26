using Microsoft.EntityFrameworkCore;
using Vatowiec.Core.Application;
using Vatowiec.Core.Domain;
using Vatowiec.Core.Infrastructure.Persistence;
using Vatowiec.SharedContracts;

namespace Vatowiec.Core.Infrastructure.Documents;

// ADR-092 §11.24 (właściciel 2026-12-26: „Aby kontrola ciągłości była definiowana a nie obligatoryjna”): luki w seriach, które mają włączone
// „Kontroluj ciągłość numerów”. Brakujące numery wynikają z numerów dokumentów — osobnej listy luk program nie prowadzi.
internal sealed class DocumentSeries(CompanyDbContext db, TimeProvider clock)
{
    public static readonly string[] Fields = [DocumentFields.Number, DocumentFields.InternalNumber];

    internal sealed record Numbered(int Id, string Number, string? DocumentNumber, string? KsefNumber, DateOnly Date, NumberPlace Place);
    // Zwolniony numer dokumentu (Released) i późniejsze numery serii (Later) albo numery pominięte przy wpisaniu nowego (Skipped).
    internal sealed record Gap(string Field, NumberingSeries Series, string? Released, Numbered[] Later, string[] Skipped);

    private sealed record Own(NumberingSeries Series, string Number, NumberPlace Place);

    private static string? Text(DocumentHeaderData h, string field) => field == DocumentFields.Number ? h.Number : h.InternalNumber;

    private async Task<NumberingSeries?> Controlled(int? id, CancellationToken ct) => id is null ? null
        : await db.NumberingSeries.AsNoTracking().SingleOrDefaultAsync(x => x.Id == id && x.IsActive && x.CheckContinuity, ct) is { } series && DocumentNumbering.PatternProblem(series.Pattern) is null ? series : null;

    private async Task<Own?> Place(string field, DocumentHeaderData h, CancellationToken ct)
    {
        if (string.IsNullOrWhiteSpace(Text(h, field))) return null;
        var kind = await db.DocumentKinds.AsNoTracking().Where(x => x.Id == h.DocumentKindId).Select(x => new { x.Symbol, x.DocumentNumberSeriesId, x.NumberingSeriesId }).SingleOrDefaultAsync(ct);
        if (kind is null || await Controlled(field == DocumentFields.Number ? kind.DocumentNumberSeriesId : kind.NumberingSeriesId, ct) is not { } series) return null;
        var date = DocumentNumbering.DateOf(series.DateSource, h.IssueDate, h.ReceivedDate, h.SaleDate) ?? h.IssueDate ?? PolishTime.Today(clock);
        return DocumentNumbering.Read(series.Pattern, series.ResetPeriod, new(Text(h, field)!, date, kind.Symbol)) is { } place ? new(series, Text(h, field)!.Trim(), place) : null;
    }

    // Dokumenty wszystkich rodzajów tej serii z numerem według wzoru.
    private async Task<Numbered[]> All(NumberingSeries series, string field, CancellationToken ct)
    {
        var number = field == DocumentFields.Number;
        var rows = await (from d in db.Documents.AsNoTracking()
                          join k in db.DocumentKinds.AsNoTracking() on d.DocumentKindId equals k.Id
                          where number ? k.DocumentNumberSeriesId == series.Id && d.Number != null : k.NumberingSeriesId == series.Id && d.InternalNumber != null
                          select new { d.Id, d.Number, d.InternalNumber, d.KsefNumber, d.IssueDate, d.ReceivedDate, d.SaleDate, d.CreatedAtUtc, k.Symbol }).ToArrayAsync(ct);
        return [.. rows.Select(x =>
        {
            var text = number ? x.Number! : x.InternalNumber!;
            var date = DocumentNumbering.DateOf(series.DateSource, x.IssueDate, x.ReceivedDate, x.SaleDate) ?? x.IssueDate ?? PolishTime.Date(x.CreatedAtUtc);
            return DocumentNumbering.Read(series.Pattern, series.ResetPeriod, new(text, date, x.Symbol)) is { } place ? new Numbered(x.Id, text, x.Number, x.KsefNumber, date, place) : null;
        }).OfType<Numbered>()];
    }

    // Numery, które dokumenty miały, zanim je usunięto albo przenumerowano. Potrzebne tylko do luki na początku serii.
    private async Task<int[]> ReleasedNumbers(NumberingSeries series, string field, int period, CancellationToken ct)
    {
        var number = field == DocumentFields.Number;
        var kinds = await db.DocumentKinds.AsNoTracking().Where(x => (number ? x.DocumentNumberSeriesId : x.NumberingSeriesId) == series.Id).ToDictionaryAsync(x => x.Id, x => x.Symbol, ct);
        if (kinds.Count == 0) return [];
        var path = number ? "$.header.number" : "$.header.internalNumber";
        var rows = await db.Database.SqlQuery<ReleasedRow>($"""
            SELECT DISTINCT JSON_VALUE([BeforeJson], {path}) AS [Number], JSON_VALUE([BeforeJson], '$.header.issueDate') AS [IssueDate], JSON_VALUE([BeforeJson], '$.header.receivedDate') AS [ReceivedDate],
                JSON_VALUE([BeforeJson], '$.header.saleDate') AS [SaleDate], TRY_CAST(JSON_VALUE([BeforeJson], '$.header.documentKindId') AS int) AS [KindId]
            FROM [audit].[DocumentChanges]
            WHERE [RecordType] = 'Document' AND JSON_VALUE([BeforeJson], {path}) IS NOT NULL
                AND ([AfterJson] IS NULL OR ISNULL(JSON_VALUE([AfterJson], {path}), N'') <> JSON_VALUE([BeforeJson], {path}))
            """).ToArrayAsync(ct);
        static DateOnly? Date(string? value) => DateOnly.TryParse(value, System.Globalization.CultureInfo.InvariantCulture, out var date) ? date : null;
        return [.. rows.Where(x => x.Number is not null && x.KindId is { } id && kinds.ContainsKey(id)).Select(x => DocumentNumbering.Read(series.Pattern, series.ResetPeriod,
            new(x.Number!, DocumentNumbering.DateOf(series.DateSource, Date(x.IssueDate), Date(x.ReceivedDate), Date(x.SaleDate)) ?? Date(x.IssueDate) ?? PolishTime.Today(clock), kinds[x.KindId!.Value])))
            .Where(x => x?.Period == period).Select(x => x!.Counter).Distinct()];
    }
    private sealed record ReleasedRow(string? Number, string? IssueDate, string? ReceivedDate, string? SaleDate, int? KindId);

    /// <summary>Luki, które powstaną przez zmianę dokumentu: <paramref name="after"/> puste — usunięcie, <paramref name="before"/> puste — nowy dokument.</summary>
    public async Task<List<Gap>> Opened(int documentId, DocumentHeaderData? before, DocumentHeaderData? after, CancellationToken ct)
    {
        var gaps = new List<Gap>();
        foreach (var field in Fields)
        {
            if (before is not null && after is not null && Text(before, field)?.Trim() == Text(after, field)?.Trim() && before.DocumentKindId == after.DocumentKindId &&
                (before.IssueDate, before.ReceivedDate, before.SaleDate) == (after.IssueDate, after.ReceivedDate, after.SaleDate)) continue;
            var (old, now) = (before is null ? null : await Place(field, before, ct), after is null ? null : await Place(field, after, ct));
            var same = old is not null && now is not null && old.Series.Id == now.Series.Id && old.Place.Period == now.Place.Period;
            if (same && old!.Place.Counter == now!.Place.Counter) continue;
            if (old is not null)
            {
                var others = (await All(old.Series, field, ct)).Where(x => x.Id != documentId && x.Place.Period == old.Place.Period).ToArray();
                var later = others.Where(x => x.Place.Counter > old.Place.Counter).OrderBy(x => x.Place.Counter).ThenBy(x => x.Id).ToArray();
                if (others.All(x => x.Place.Counter != old.Place.Counter) && (later.Length > 0 || same && now!.Place.Counter > old.Place.Counter && others.Length > 0))
                    gaps.Add(new(field, old.Series, old.Number, later, []));
            }
            if (now is not null)
            {
                var others = (await All(now.Series, field, ct)).Where(x => x.Id != documentId && x.Place.Period == now.Place.Period).Select(x => x.Place.Counter).ToList();
                if (same) others.Add(old!.Place.Counter);
                var skipped = DocumentNumbering.Missing([.. others, now.Place.Counter], []).Except(DocumentNumbering.Missing(others, [])).ToArray();
                if (others.Count > 0 && skipped.Length > 0) gaps.Add(new(field, now.Series, null, [], [.. skipped.Select(x => DocumentNumbering.With(now.Series.Pattern, now.Number, now.Place, x))]));
            }
        }
        return gaps;
    }

    /// <summary>Najniższy wolny numer zamiast właśnie nadanego — tylko gdy dokument ma ostatni numer serii, więc jego zmiana nie zostawi nowej luki.</summary>
    public async Task<DocumentFreeNumber[]> Free(int documentId, DocumentHeaderData header, CancellationToken ct)
    {
        var result = new List<DocumentFreeNumber>();
        foreach (var field in Fields)
        {
            if (field == DocumentFields.Number && !string.IsNullOrWhiteSpace(header.KsefNumber) || await Place(field, header, ct) is not { } own) continue;
            var others = (await All(own.Series, field, ct)).Where(x => x.Id != documentId && x.Place.Period == own.Place.Period).ToArray();
            if (others.Length == 0 || others.Any(x => x.Place.Counter >= own.Place.Counter)) continue;
            if (await Missing(own.Series, field, own.Place.Period, [.. others.Select(x => x.Place.Counter), own.Place.Counter], ct) is not [var first, ..]) continue;
            var next = others.Where(x => x.Place.Counter > first).MinBy(x => x.Place.Counter);
            var date = DocumentNumbering.DateOf(own.Series.DateSource, header.IssueDate, header.ReceivedDate, header.SaleDate) ?? header.IssueDate;
            result.Add(new(field, own.Number, DocumentNumbering.With(own.Series.Pattern, own.Number, own.Place, first), next is not null && date > next.Date
                ? $"Uwaga: następny numer {next.Number} ma datę {next.Date:dd.MM.yyyy}, a ten dokument {date:dd.MM.yyyy} — numery nie będą szły po kolei według dat." : null));
        }
        return [.. result];
    }

    private async Task<int[]> Missing(NumberingSeries series, string field, int period, int[] used, CancellationToken ct) =>
        DocumentNumbering.Missing(used, used.Min() > 1 ? await ReleasedNumbers(series, field, period, ct) : []);

    /// <summary>Brakujące numery serii we wszystkich okresach, najnowsze okresy najpierw — do pokazania w słowniku serii.</summary>
    public async Task<DocumentSeriesGaps[]> Gaps(int seriesId, CancellationToken ct)
    {
        if (await Controlled(seriesId, ct) is not { } series) return [];
        var result = new List<DocumentSeriesGaps>();
        foreach (var field in Fields)
        {
            var missing = new List<string>();
            foreach (var period in (await All(series, field, ct)).GroupBy(x => x.Place.Period).OrderByDescending(x => x.Key))
            {
                var any = period.MinBy(x => x.Place.Counter)!;
                missing.AddRange((await Missing(series, field, period.Key, [.. period.Select(x => x.Place.Counter)], ct)).Select(x => DocumentNumbering.With(series.Pattern, any.Number, any.Place, x)));
            }
            if (missing.Count > 0) result.Add(new(field, [.. missing]));
        }
        return [.. result];
    }

    // Najwyższy użyty numer ewidencyjny okresu; null — seria bez kontroli ciągłości, liczy ją licznik.
    public async Task<int?> Last(NumberingSeries series, int period, int? except, CancellationToken ct) => !series.CheckContinuity || DocumentNumbering.PatternProblem(series.Pattern) is not null ? null
        : (await All(series, DocumentFields.InternalNumber, ct)).Where(x => x.Id != except && x.Place.Period == period).Select(x => x.Place.Counter).DefaultIfEmpty().Max();
}
