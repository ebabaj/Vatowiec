using System.Text.Json;
using Microsoft.EntityFrameworkCore;
using Vatowiec.Core.Application.Legacy;
using Vatowiec.Core.Domain;
using Vatowiec.Core.Infrastructure.Persistence;
using Vatowiec.Core.Infrastructure.Persistence.Files;
using Vatowiec.SharedContracts;

namespace Vatowiec.Core.Infrastructure.Imports;

// ADR-080 krok 1: rozpoznanie danych starego VATowca i przyjęcie paczki. Rozpoznanie niczego nie zapisuje. Przyjęcie zapisuje samą paczkę
// w bazie plików i jej opis — żadnych dokumentów ani kontrahentów.
public sealed class LegacyImportService(CompanyDbContext db, CompanyFileStorage files, TimeProvider clock)
{
    internal const string LockResource = "LegacyImport";
    private static readonly JsonSerializerOptions Json = new(JsonSerializerDefaults.Web);

    private static VatEntryException Error(int status, string code, string message) => new(status, code, message);
    private static LegacyBatch Response(LegacyImportBatch x) => new(x.Id, x.SourceName, x.State, x.FileSize, x.CreatedAtUtc, x.ActorName, Convert.ToBase64String(x.RowVersion), x.StartYear);

    private static (string Name, byte[] Zip, LegacyPackage Package) Open(LegacyPackageRequest? request)
    {
        var name = request?.SourceName?.Trim();
        if (string.IsNullOrEmpty(name) || name.Length > 200) throw Error(400, "validation_failed", "Podaj nazwę katalogu firmy ze starego programu (do 200 znaków).");
        byte[] zip;
        try { zip = Convert.FromBase64String(request!.ContentBase64 ?? ""); }
        catch (FormatException) { throw Error(400, "legacy_package_invalid", "Paczka z danymi starego programu jest uszkodzona."); }
        return (name, zip, Read(zip));
    }

    private static LegacyPackage Read(byte[] zip)
    {
        try { return LegacyPackage.Read(zip); }
        catch (DbfException error) { throw Error(400, "legacy_package_invalid", error.Message); }
    }

    public async Task<LegacyScan> Scan(LegacyPackageRequest? request, CancellationToken ct)
    {
        var (name, _, package) = Open(request);
        return await Describe(package, name, ct);
    }

    public async Task<LegacyScan> Scan(int batchId, CancellationToken ct)
    {
        var batch = await Batch(batchId, ct);
        return await Describe(await Package(batch, ct), batch.SourceName, ct);
    }

    internal async Task<LegacyImportBatch> Batch(int batchId, CancellationToken ct) =>
        await db.LegacyImportBatches.AsNoTracking().SingleOrDefaultAsync(x => x.Id == batchId, ct) ?? throw Error(404, "legacy_batch_not_found", "Nie ma tej paczki danych starego programu.");

    // Blokada zapisu kroku importu; zakończony import najpierw trzeba wznowić.
    internal async Task Lock(int batchId, CancellationToken ct)
    {
        await CompanyWriteLock.Acquire(db, LockResource, ct);
        if ((await Batch(batchId, ct)).State == LegacyImportBatch.Completed)
            throw Error(409, "legacy_import_completed", "Import ze starego programu jest zakończony. Żeby coś jeszcze przenieść, kliknij „Wznów import” w zakładce „Zakończenie”.");
    }

    // Dokumenty potrzebne przy imporcie od wybranego roku; null — cała historia.
    internal async Task<IReadOnlySet<string>?> Documents(LegacyPackage package, int? startYear, CancellationToken ct) => startYear is null ? null
        : LegacyScope.Documents(package, startYear, await db.LegacyRecordLinks.AsNoTracking().Where(x => x.SourceTable == LegacyDocumentService.SourceTable).Select(x => x.SourceKey).ToListAsync(ct));

    internal async Task<LegacyPackage> Package(int batchId, CancellationToken ct) => await Package(await Batch(batchId, ct), ct);

    internal async Task<LegacyPackage> Package(LegacyImportBatch batch, CancellationToken ct) =>
        Read((await files.Get(batch.FileStoreYear, batch.FileSha256, ct))?.Content ?? throw Error(410, "legacy_package_missing", "W bazie plików nie ma już tej paczki."));

    private async Task<LegacyScan> Describe(LegacyPackage package, string name, CancellationToken ct)
    {
        var scan = LegacyScanner.Scan(package, name);
        var batch = await db.LegacyImportBatches.AsNoTracking().Where(x => x.ContentSha256 == package.ContentSha256).Select(x => (int?)x.Id).SingleOrDefaultAsync(ct);
        return scan with { BatchId = batch, Findings = [.. await Owner(package, ct), .. scan.Findings] };
    }

    // Dane innej firmy nie mogą trafić do tej bazy: NIP własnej firmy w starym programie musi być taki sam jak w Vatowcu.
    private async Task<LegacyFinding[]> Owner(LegacyPackage package, CancellationToken ct)
    {
        if (package["DK"].Active.FirstOrDefault(x => x["DST_KLI"] == LegacyRows.OwnCompany) is not { } own) return [];
        static string Digits(string? text) => new([.. (text ?? "").Where(char.IsAsciiDigit)]);
        var (theirs, ours) = (Digits(LegacyContractors.Number(own)), Digits(await db.Contractors.AsNoTracking().Where(x => x.Id == 0).Select(x => x.TaxId).SingleOrDefaultAsync(ct)));
        if (theirs.Length == 0) return [new(LegacyFindingKinds.Reminder, "Firma", "Stary program nie ma NIP własnej firmy. Sprawdź, czy wskazano katalog właściwej firmy.")];
        if (ours.Length == 0) return [new(LegacyFindingKinds.Blocking, "Firma", "Ta firma nie ma NIP w Vatowcu. Wpisz go na karcie własnej firmy — bez niego nie wiadomo, czy to dane tej firmy.")];
        return theirs == ours ? [] : [new(LegacyFindingKinds.Blocking, "Firma", "To dane innej firmy: NIP w starym programie jest inny niż w Vatowcu.")];
    }

    public async Task<LegacyBatch[]> Batches(CancellationToken ct) =>
        [.. (await db.LegacyImportBatches.AsNoTracking().OrderByDescending(x => x.Id).ToArrayAsync(ct)).Select(Response)];

    // Ta sama treść przyjęta drugi raz daje tę samą paczkę (także przy ponowieniu żądania), więc osobny klucz operacji nie jest potrzebny.
    public async Task<(LegacyBatch Batch, bool Created)> Accept(LegacyPackageRequest? request, VatEntryActor actor, CancellationToken ct)
    {
        var (name, zip, package) = Open(request);
        if (await Find(package, ct) is { } known) return (Response(known), false);
        if ((await Describe(package, name, ct)).Findings.FirstOrDefault(x => x.Kind == LegacyFindingKinds.Blocking) is { } blocking)
            throw Error(409, "legacy_package_blocked", blocking.Text);
        var year = (short)PolishTime.Today(clock).Year;
        var sha = await files.Put(year, zip, $"{name}.zip", "application/zip", new(actor.Id, actor.Issuer, actor.Name), ct);

        await using var transaction = await db.Database.BeginTransactionAsync(ct);
        await CompanyWriteLock.Acquire(db, LockResource, ct);
        if (await Find(package, ct) is { } parallel) return (Response(parallel), false);
        // Kolejna paczka tej samej firmy przenosi dane od tego samego roku, dopóki użytkownik go nie zmieni.
        var startYear = await db.LegacyImportBatches.AsNoTracking().OrderByDescending(x => x.Id).Select(x => x.StartYear).FirstOrDefaultAsync(ct);
        var batch = new LegacyImportBatch
        {
            StartYear = startYear,
            SourceName = name,
            ContentSha256 = package.ContentSha256,
            FileSha256 = sha,
            FileSize = zip.LongLength,
            FileStoreYear = year,
            ActorId = actor.Id,
            ActorIssuerId = actor.Issuer,
            ActorName = actor.Name
        };
        db.LegacyImportBatches.Add(batch);
        await db.SaveChangesAsync(ct);
        new TaxItemStore(db, clock).Audit("LegacyImportBatch", batch.Id, actor, null, JsonSerializer.Serialize(Response(batch), Json));
        await db.SaveChangesAsync(ct);
        await transaction.CommitAsync(ct);
        return (Response(batch), true);
    }

    private Task<LegacyImportBatch?> Find(LegacyPackage package, CancellationToken ct) =>
        db.LegacyImportBatches.AsNoTracking().SingleOrDefaultAsync(x => x.ContentSha256 == package.ContentSha256, ct);
}
