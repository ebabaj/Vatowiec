using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using Microsoft.EntityFrameworkCore;
using Vatowiec.Core.Application;
using Vatowiec.Core.Application.Legacy;
using Vatowiec.Core.Domain;
using Vatowiec.Core.Infrastructure.Persistence;
using Vatowiec.SharedContracts;

namespace Vatowiec.Core.Infrastructure.Imports;

// ADR-080 §9 pkt 6–7: zamknięcie uzgodnionych miesięcy i zakończenie importu. Miesiące wybiera użytkownik, zapis jest ten sam co w Ustawieniach firmy → Podatki.
public sealed class LegacyClosingService(CompanyDbContext db, LegacyImportService imports, LegacyContractorService contractors, LegacyDocumentService documents,
    LegacyLedgerService ledger, LegacyAssetService assets, TimeProvider clock)
{
    private static readonly JsonSerializerOptions Json = new(JsonSerializerDefaults.Web);
    private static VatEntryException Error(int status, string code, string message) => new(status, code, message);
    private static VatEntryException Stale() => Error(409, "legacy_plan_stale", "Uzgodnienie zmieniło się w tym czasie. Odśwież je i sprawdź jeszcze raz.");

    public async Task<LegacyClosingView> View(int batchId, CancellationToken ct)
    {
        var closed = await db.ClosedPeriods.AsNoTracking().Select(x => new LegacyClosedMonth(x.Area, x.Period, x.Notes, x.ActorName)).ToArrayAsync(ct);
        var today = PolishTime.Today(clock);
        var rows = LegacyClosing.Plan((await documents.VatCheck(batchId, ct)).Rows, (await ledger.TaxCheck(batchId, ct)).Rows, closed, today.Year * 100 + today.Month);
        LegacyOpenWork[] open =
        [
            new("Kontrahenci", (await contractors.View(batchId, ct)).Rows.Count(x => x.State is LegacyContractorStates.Ready or LegacyContractorStates.Decision or LegacyContractorStates.Waiting or LegacyContractorStates.Changed)),
            new("Dokumenty", (await documents.View(batchId, ct)).Rows.Count(x => x.State is LegacyDocumentStates.Ready or LegacyDocumentStates.Decision or LegacyDocumentStates.Waiting or LegacyDocumentStates.Changed)),
            new("Księga", (await ledger.View(batchId, ct)).Rows.Count(x => x.State is LegacyLedgerStates.Ready or LegacyLedgerStates.Waiting or LegacyLedgerStates.Changed)),
            new("Środki trwałe", (await assets.View(batchId, ct)).Rows.Count(x => x.State is LegacyLedgerStates.Ready or LegacyLedgerStates.Waiting or LegacyLedgerStates.Changed))
        ];
        open = [.. open.Where(x => x.Count > 0)];
        var isCompleted = (await imports.Batch(batchId, ct)).State == LegacyImportBatch.Completed;
        return new(rows, open, isCompleted, Convert.ToHexString(SHA256.HashData(JsonSerializer.SerializeToUtf8Bytes(new { rows, open, isCompleted }, Json))));
    }

    public async Task<LegacyClosingView> Close(int batchId, LegacyClosingRequest? value, VatEntryActor actor, CancellationToken ct)
    {
        var notes = value?.Notes?.Trim();
        if (notes?.Length > LegacyClosingRequest.MaxNotes) throw Error(400, "validation_failed", $"Wyjaśnienie może mieć najwyżej {LegacyClosingRequest.MaxNotes} znaków.");
        if (value?.Months is not { Length: > 0 } wanted) throw Error(400, "validation_failed", "Wybierz miesiące do zamknięcia.");
        await using var transaction = await db.Database.BeginTransactionAsync(ct);
        await imports.Lock(batchId, ct);
        // Te same blokady co zapisy ewidencji: między uzgodnieniem a zamknięciem nikt nie zmieni kwot miesiąca.
        await CompanyWriteLock.Acquire(db, VatEntryService.LockResource, ct);
        await CompanyWriteLock.Acquire(db, KpirEntryService.LockResource, ct);
        var view = await View(batchId, ct);
        if (view.PlanToken != value.PlanToken) throw Stale();
        var rows = wanted.Distinct().Select(m => view.Rows.FirstOrDefault(x => x.Area == m.Area && x.Period == m.Period && x.CanClose) ?? throw Stale()).ToArray();
        if (string.IsNullOrEmpty(notes) && rows.Any(x => x.State == LegacyClosingStates.Differs))
            throw new VatEntryException(400, "validation_failed", "Wpisz wyjaśnienie różnicy — zostanie zapisane przy zamkniętym miesiącu.", new() { ["Notes"] = ["Wpisz wyjaśnienie."] });
        foreach (var area in rows.GroupBy(x => x.Area))
            await ClosedPeriodGuard.Close(db, area.Key, [.. area.Select(x => x.Period)], "Import ze starego VATowca" + (string.IsNullOrEmpty(notes) ? "" : $": {notes}"),
                LegacyDocumentService.Marked(actor), clock.GetUtcNow(), ct);
        var result = await View(batchId, ct);
        await transaction.CommitAsync(ct);
        return result;
    }

    // Zakończenie obejmuje wszystkie paczki firmy. Niczego nie usuwa; kroki importu są wstrzymane, dopóki użytkownik go nie wznowi.
    public async Task<LegacyClosingView> Complete(int batchId, LegacyCompletion? value, VatEntryActor actor, CancellationToken ct)
    {
        if (value is null) throw Error(400, "validation_failed", "Nie podano, co zrobić z importem.");
        await using var transaction = await db.Database.BeginTransactionAsync(ct);
        await CompanyWriteLock.Acquire(db, LegacyImportService.LockResource, ct);
        if ((await View(batchId, ct)).PlanToken != value.PlanToken) throw Stale();
        var state = value.Completed ? LegacyImportBatch.Completed : LegacyImportBatch.Open;
        foreach (var batch in await db.LegacyImportBatches.Where(x => x.State != state).OrderBy(x => x.Id).ToListAsync(ct))
        {
            new TaxItemStore(db, clock).Audit("LegacyImportBatch", batch.Id, actor, JsonSerializer.Serialize(new { batch.State }, Json), JsonSerializer.Serialize(new { State = state }, Json));
            batch.State = state;
        }
        await db.SaveChangesAsync(ct);
        var result = await View(batchId, ct);
        await transaction.CommitAsync(ct);
        return result;
    }
}
