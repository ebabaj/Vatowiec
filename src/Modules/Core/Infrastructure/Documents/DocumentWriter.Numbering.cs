using System.Text.Json;
using Microsoft.EntityFrameworkCore;
using Vatowiec.Core.Application;
using Vatowiec.Core.Infrastructure.Persistence;
using Vatowiec.SharedContracts;

using static Vatowiec.Core.Infrastructure.Documents.DocumentStore;

namespace Vatowiec.Core.Infrastructure.Documents;

// ADR-092 §11.24: pytanie o lukę w numeracji i przenumerowanie następnych dokumentów — razem z usunięciem albo zmianą, w tej samej transakcji.
public sealed partial class DocumentWriter
{
    private const int ShownNumbers = 6;

    public static Task<DocumentSeriesGaps[]> SeriesGaps(CompanyDbContext db, TimeProvider clock, int seriesId, CancellationToken ct) => new DocumentSeries(db, clock).Gaps(seriesId, ct);
    public static Task<int?> DefaultPurchaseRate(CompanyDbContext db, CancellationToken ct) => DocumentDefaults.DefaultPurchaseRate(db, ct);

    private static string NumberList(string[] numbers) => string.Join(", ", numbers.Take(ShownNumbers)) + (numbers.Length > ShownNumbers ? $" i kolejnych ({numbers.Length - ShownNumbers})" : "");

    private async Task<List<DocumentQuestion>> NumberQuestions(int documentId, DocumentHeaderData? before, DocumentHeaderData? after, CancellationToken ct)
    {
        var questions = new List<DocumentQuestion>();
        foreach (var gap in await _series.Opened(documentId, before, after, ct))
        {
            var name = gap.Field == DocumentFields.Number ? "numer dokumentu" : "numer ewidencyjny";
            var series = $"serii „{gap.Series.Name ?? gap.Series.Code}”";
            if (gap.Released is null)
            {
                questions.Add(new(DocumentQuestion.NumberGap, $"Ten {name} zostawi lukę w {series}. Brakować będzie: {NumberList(gap.Skipped)}.") { Field = gap.Field });
                continue;
            }
            var text = $"Zwolni się {name} {gap.Released} i w {series} zostanie luka.";
            if (gap.Later.Length == 0) { questions.Add(new(DocumentQuestion.NumberGap, text) { Field = gap.Field }); continue; }
            questions.Add(await RenumberProblem(gap, ct) is { } problem ? new(DocumentQuestion.NumberGap, $"{text} Następnych dokumentów nie da się przenumerować: {problem}") { Field = gap.Field }
                : new(DocumentQuestion.NumberGap, text)
                {
                    Field = gap.Field,
                    Renumber = [.. gap.Later.Select(x => new DocumentNumberChange(x.Id, x.Number, DocumentNumbering.With(gap.Series.Pattern, x.Number, x.Place, x.Place.Counter - 1)))]
                });
        }
        return questions;
    }

    // Numeru faktury z KSeF i z wysłanego JPK nie zmienia się; numer ewidencyjny trafia do JPK i ksiąg tylko wtedy, gdy dokument nie ma własnego numeru.
    private async Task<string?> RenumberProblem(DocumentSeries.Gap gap, CancellationToken ct)
    {
        var shown = gap.Field == DocumentFields.Number ? gap.Later : [.. gap.Later.Where(x => string.IsNullOrWhiteSpace(x.DocumentNumber))];
        if (gap.Field == DocumentFields.Number && shown.FirstOrDefault(x => !string.IsNullOrWhiteSpace(x.KsefNumber)) is { } ksef) return $"{ksef.Number} ma numer KSeF.";
        int[] ids = [.. shown.Select(x => x.Id)];
        if (gap.Field == DocumentFields.Number && await KsefSubmissions.Locked(db, ids, ct) is { Count: > 0 } sending) return $"{shown.First(x => sending.Contains(x.Id)).Number} jest właśnie wysyłana do KSeF.";
        var sent = await _sent.Find(ids, ct);
        if (shown.FirstOrDefault(x => sent.ContainsKey(x.Id)) is { } reported) return $"{reported.Number} jest w wysłanym pliku {sent[reported.Id]}.";
        var statements = await db.AssetStatements.AsNoTracking().Where(x => x.DocumentId != null && ids.Contains(x.DocumentId.Value)).Select(x => x.DocumentId).FirstOrDefaultAsync(ct);
        if (statements is { } statement) return $"{shown.First(x => x.Id == statement).Number} to zestawienie odpisów amortyzacyjnych.";
        var periods = await db.KpirEntries.AsNoTracking().Where(x => ids.Contains(x.DocumentId)).Select(x => x.Period)
            .Union(db.RevenueEntries.AsNoTracking().Where(x => x.DocumentId != null && ids.Contains(x.DocumentId.Value)).Select(x => x.Period)).ToArrayAsync(ct);
        return await ClosedPeriodGuard.Problem(db, ClosedPeriodAreas.Pit, periods, ct);
    }

    private async Task<int[]> Renumber(List<DocumentQuestion> questions, string[]? fields, List<string> messages, VatEntryActor actor, CancellationToken ct)
    {
        var changed = new HashSet<int>();
        foreach (var question in questions.Where(x => x.Renumber is not null && fields?.Contains(x.Field) == true))
        {
            foreach (var change in question.Renumber!)
            {
                var before = (await Load(db, companyId, change.DocumentId, ct))!.Data;
                var document = await db.Documents.AsTracking().SingleAsync(x => x.Id == change.DocumentId, ct);
                var (from, internalOnly) = (document.Number ?? document.InternalNumber, question.Field == DocumentFields.InternalNumber);
                if (internalOnly) document.InternalNumber = change.To; else document.Number = change.To;
                db.Entry(document).Property(x => x.UpdatedAtUtc).IsModified = true;
                await db.SaveChangesAsync(ct);
                db.DocumentChanges.Add(Change("Document", change.DocumentId, actor, JsonSerializer.Serialize(before, Json), JsonSerializer.Serialize((await Load(db, companyId, change.DocumentId, ct))!.Data, Json)));
                if ((document.Number ?? document.InternalNumber) is { } to && to != from) await ChangeProof(change.DocumentId, from, to, actor, ct);
                await db.SaveChangesAsync(ct);
                changed.Add(change.DocumentId);
            }
            messages.Add($"Przenumerowano ({question.Renumber.Length}): {NumberList([.. question.Renumber.Select(x => $"{x.From} → {x.To}")])}.");
        }
        return [.. changed];
    }

    // Numer dowodu w księdze i w ewidencji przychodów jest kopią numeru dokumentu. Numer wpisany w księdze ręcznie zostaje; kwot nic nie przelicza.
    private async Task ChangeProof(int documentId, string? from, string to, VatEntryActor actor, CancellationToken ct)
    {
        foreach (var entry in await db.KpirEntries.AsTracking().Where(x => x.DocumentId == documentId && x.ProofNumber == from).ToListAsync(ct))
        {
            var before = KpirEntryService.Snapshot(entry);
            entry.ProofNumber = to;
            db.Entry(entry).Property(x => x.UpdatedAtUtc).IsModified = true;
            db.DocumentChanges.Add(Change("KpirEntry", entry.Id, actor, before, KpirEntryService.Snapshot(entry)));
        }
        foreach (var entry in await db.RevenueEntries.AsTracking().Where(x => x.DocumentId == documentId && x.ProofNumber == from).ToListAsync(ct))
        {
            var before = RevenueEntryService.Snapshot(entry);
            entry.ProofNumber = to;
            db.Entry(entry).Property(x => x.UpdatedAtUtc).IsModified = true;
            db.DocumentChanges.Add(Change("RevenueEntry", entry.Id, actor, before, RevenueEntryService.Snapshot(entry)));
        }
    }
}
