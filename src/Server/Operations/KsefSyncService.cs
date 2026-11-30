using Microsoft.EntityFrameworkCore;
using Vatowiec.Core.Application;
using Vatowiec.Core.Domain;
using Vatowiec.Core.Infrastructure.Integrations;
using Vatowiec.Core.Infrastructure.Persistence;

namespace Vatowiec.Operations;

// ADR-055: automatyczne pobieranie faktur z KSeF do skrzynki firmy. Harmonogram w System
// (ops.KsefSchedules) mówi, kiedy zajrzeć do firmy; ustawienia i punkty kontrolne są w bazie firmy.
// Pobieramy tylko faktury nowe od poprzedniego pobrania (punkt kontrolny MF), bez ponownego pobierania.
public sealed class KsefSyncService(SystemDbContext system, OperationsConnections connections, IKsefClient client,
    KsefTokenKeyStore keys, TimeProvider clock, ILogger<KsefSyncService> logger)
{
    public static readonly TimeSpan RetryAfterInfrastructureError = TimeSpan.FromMinutes(15);
    public const int MaxWindowsPerRole = 50;

    // Delegat budujący kontekst bazy firmy (w testach — połączenie z transakcją testu).
    public Func<CompanyDatabaseRegistration, Guid, CompanyDbContext>? CompanyFactory { get; init; }

    public async Task<int> RunDue(CancellationToken ct)
    {
        var now = clock.GetUtcNow();
        var due = await system.KsefSchedules.Where(x => x.NextRunAtUtc != null && x.NextRunAtUtc <= now)
            .OrderBy(x => x.NextRunAtUtc).Take(10).ToListAsync(ct);
        if (due.Count == 0) return 0;
        await keys.Publish(system, clock, ct);
        var ran = 0;
        foreach (var schedule in due)
        {
            var company = await system.Companies.AsNoTracking().SingleOrDefaultAsync(x => x.Id == schedule.CompanyId, ct);
            var registration = await system.CompanyDatabases.AsNoTracking().SingleOrDefaultAsync(x => x.CompanyId == schedule.CompanyId, ct);
            if (company is not { IsActive: true } || registration is null)
            {
                system.KsefSchedules.Remove(schedule);
                await system.SaveChangesAsync(ct);
                continue;
            }
            try
            {
                schedule.NextRunAtUtc = await RunCompany(registration, ct);
                ran++;
            }
            catch (Exception error) when (error is Microsoft.Data.SqlClient.SqlException or InvalidOperationException
                or DbUpdateException or OperationFailure)
            {
                // Awaria bazy firmy lub konfiguracji połączenia: bez treści błędu (może zawierać szczegóły serwera).
                logger.LogWarning("KSeF download for company {CompanyId} unavailable ({ErrorType})", schedule.CompanyId, error.GetType().Name);
                schedule.NextRunAtUtc = clock.GetUtcNow() + RetryAfterInfrastructureError;
            }
            await system.SaveChangesAsync(ct);
        }
        return ran;
    }

    // Zwraca termin następnego zajrzenia do firmy (null = pobieranie wyłączone i nic nie czeka).
    public async Task<DateTimeOffset?> RunCompany(CompanyDatabaseRegistration registration, CancellationToken ct)
    {
        await using var db = CompanyFactory?.Invoke(registration, registration.CompanyId) ?? new CompanyDbContext(
            new DbContextOptionsBuilder<CompanyDbContext>().UseSqlServer(connections.Company(registration)).Options,
            new CompanyContext(registration.CompanyId));
        var now = clock.GetUtcNow();
        var config = await db.KsefConfigurations.SingleOrDefaultAsync(ct);
        var manual = await db.KsefDownloads.Where(x => x.Status == KsefDownloadStatus.Requested).OrderBy(x => x.Id).FirstOrDefaultAsync(ct);
        if (config is null || (!config.IsEnabled && manual is null)) return null;
        if (manual is null && config.NextRunAtUtc is { } planned && planned > now) return planned;

        var download = manual ?? new KsefDownload { Trigger = KsefDownloadTriggers.Schedule, RequestedAtUtc = now };
        if (manual is null) db.KsefDownloads.Add(download);
        download.Status = KsefDownloadStatus.Running; download.StartedAtUtc = now;
        await db.SaveChangesAsync(ct);
        try
        {
            if (config.ProtectedToken is null)
                throw new KsefException("ksef_token_missing", "Brak tokenu KSeF. Wpisz token w ustawieniach firmy.");
            var nip = KsefSync.Nip(await db.CompanyProfiles.AsNoTracking().Select(x => x.Nip).SingleOrDefaultAsync(ct))
                ?? KsefSync.Nip(await db.Contractors.AsNoTracking().Where(x => x.Id == Contractor.OwnCompanyId).Select(x => x.TaxId).SingleOrDefaultAsync(ct))
                ?? throw new KsefException("ksef_nip_missing", "Firma nie ma wpisanego NIP — KSeF wymaga NIP jako kontekstu logowania.");
            var token = keys.Unseal(config.ProtectedToken);
            var session = await client.Authenticate(config.Environment, nip, token, ct);
            download.SalesCount = await Pull(db, config, download, session, KsefRoles.Seller, ct);
            download.CostsCount = await Pull(db, config, download, session, KsefRoles.Buyer, ct);
            download.Status = KsefDownloadStatus.Done;
            logger.LogInformation("KSeF download for company {CompanyId}: {Sales} sales, {Costs} costs",
                registration.CompanyId, download.SalesCount, download.CostsCount);
        }
        catch (KsefException error)
        {
            download.Status = KsefDownloadStatus.Failed;
            download.ErrorCode = error.Code.Length <= 50 ? error.Code : error.Code[..50];
            download.ErrorText = error.Message.Length <= 500 ? error.Message : error.Message[..500];
            logger.LogWarning("KSeF download for company {CompanyId} failed: {ErrorCode}", registration.CompanyId, error.Code);
        }
        catch (HttpRequestException error)
        {
            download.Status = KsefDownloadStatus.Failed;
            download.ErrorCode = "ksef_network";
            download.ErrorText = "Brak połączenia z KSeF. Spróbujemy przy następnym pobraniu.";
            logger.LogWarning("KSeF download for company {CompanyId} failed: network ({ErrorType})", registration.CompanyId, error.GetType().Name);
        }
        catch (TaskCanceledException) when (!ct.IsCancellationRequested)
        {
            download.Status = KsefDownloadStatus.Failed;
            download.ErrorCode = "ksef_timeout";
            download.ErrorText = "KSeF nie odpowiedział w oczekiwanym czasie. Spróbujemy przy następnym pobraniu.";
        }
        var finished = clock.GetUtcNow();
        download.FinishedAtUtc = finished;
        config.NextRunAtUtc = config.IsEnabled ? finished + TimeSpan.FromMinutes(config.IntervalMinutes) : null;
        await db.SaveChangesAsync(ct);
        var pending = await db.KsefDownloads.AnyAsync(x => x.Status == KsefDownloadStatus.Requested, ct);
        return pending ? finished : config.NextRunAtUtc;
    }

    // Kolejne okna od punktu kontrolnego; faktury i nowy punkt kontrolny zapisujemy razem (jedna transakcja),
    // więc przerwane pobranie zacznie od ostatniego zapisanego miejsca, bez dziur i bez duplikatów.
    private async Task<int> Pull(CompanyDbContext db, KsefConfiguration config, KsefDownload download, KsefSession session, string role, CancellationToken ct)
    {
        var sales = role == KsefRoles.Seller;
        var from = KsefSync.Start(sales ? config.SalesCheckpointUtc : config.CostsCheckpointUtc, config.DownloadFrom);
        var added = 0;
        for (var window = 0; window < MaxWindowsPerRole; window++)
        {
            var to = KsefSync.WindowEnd(from, clock.GetUtcNow());
            var package = await client.Export(session, role, from, to, ct);
            if (package is null) break;
            var numbers = package.Invoices.Select(x => x.Metadata.KsefNumber.Trim()).Distinct().ToArray();
            var existing = (await db.KsefInvoices.Where(x => x.Role == role && numbers.Contains(x.KsefNumber)).Select(x => x.KsefNumber).ToListAsync(ct))
                .ToHashSet(StringComparer.Ordinal);
            foreach (var (metadata, content) in package.Invoices)
            {
                if (!existing.Add(metadata.KsefNumber.Trim())) continue;
                db.KsefInvoices.Add(KsefSync.ToInvoice(metadata, role, content, download.Id));
                added++;
            }
            var (checkpoint, more) = KsefSync.Next(from, to, package);
            if (sales) config.SalesCheckpointUtc = checkpoint; else config.CostsCheckpointUtc = checkpoint;
            await db.SaveChangesAsync(ct);
            if (!more || checkpoint <= from) break;
            from = checkpoint;
        }
        return added;
    }
}
