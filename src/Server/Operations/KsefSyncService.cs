using Microsoft.EntityFrameworkCore;
using Vatowiec.Core.Application;
using Vatowiec.Core.Domain;
using Vatowiec.Core.Infrastructure.Documents;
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
        await AddMissingSchedules(now, ct);
        var due = await system.KsefSchedules.Where(x => x.NextRunAtUtc != null && x.NextRunAtUtc <= now)
            .OrderBy(x => x.NextRunAtUtc).Take(10).ToListAsync(ct);
        if (due.Count == 0) return 0;
        await keys.Publish(system, clock, ct);
        var ran = 0;
        foreach (var schedule in due)
        {
            var company = await system.Companies.AsNoTracking().SingleOrDefaultAsync(x => x.Id == schedule.CompanyId, ct);
            var registration = await system.CompanyDatabases.AsNoTracking().SingleOrDefaultAsync(x => x.CompanyId == schedule.CompanyId, ct);
            if (company is { IsActive: false } && registration is not null)
            {
                // Firma nieaktywna tylko chwilowo (np. odtwarzanie kopii, usuwanie do anulowania) nie traci automatycznego pobierania.
                schedule.NextRunAtUtc = now + RetryAfterInfrastructureError;
                await system.SaveChangesAsync(ct);
                continue;
            }
            if (company is null || registration is null)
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
            catch (OperationCanceledException) when (ct.IsCancellationRequested) { throw; }
            catch (Exception error)
            {
                // Awaria bazy firmy, konfiguracji połączenia albo błąd nieprzewidziany: bez treści błędu (może zawierać szczegóły
                // serwera). Stabilizacja 2: każdy wyjątek odkłada tylko tę firmę — pozostałe firmy są pobierane dalej.
                logger.Log(WorkerGuard.IsExpected(error) || error is InvalidOperationException or OperationFailure ? LogLevel.Warning : LogLevel.Error,
                    "KSeF download for company {CompanyId} unavailable ({ErrorType} at {Location})", schedule.CompanyId,
                    WorkerGuard.Describe(error), WorkerGuard.Location(error));
                schedule.NextRunAtUtc = clock.GetUtcNow() + RetryAfterInfrastructureError;
            }
            await system.SaveChangesAsync(ct);
        }
        return ran;
    }

    // Aktywna firma bez wiersza harmonogramu (nowa, odtworzona albo z harmonogramem utraconym w starszej wersji): jedno zajrzenie
    // ustala termin według ustawień zapisanych w bazie firmy, a bez nich wiersz zostaje z pustym terminem.
    private async Task AddMissingSchedules(DateTimeOffset now, CancellationToken ct)
    {
        var missing = await system.Companies.AsNoTracking()
            .Where(x => x.IsActive && system.CompanyDatabases.Any(d => d.CompanyId == x.Id) && !system.KsefSchedules.Any(s => s.CompanyId == x.Id))
            .Select(x => x.Id).ToListAsync(ct);
        if (missing.Count == 0) return;
        system.KsefSchedules.AddRange(missing.Select(x => new KsefSchedule { CompanyId = x, NextRunAtUtc = now }));
        await system.SaveChangesAsync(ct);
    }

    // Zwraca termin następnego zajrzenia do firmy (null = pobieranie wyłączone i nic nie czeka).
    // Stabilizacja 2: pobranie zawsze kończy się stanem Done albo Failed z kodem i opisem — także przy uszkodzonej paczce,
    // błędzie deszyfrowania, nieczytelnej odpowiedzi KSeF i awarii bazy. Faktury i punkt kontrolny każdego okna są zapisane
    // razem, więc pobranie przerwane w połowie jest „częściowe”: liczniki pokazują zapisane faktury, a następne pobranie
    // zaczyna od ostatniego punktu kontrolnego (bez dziur i duplikatów). Niezapisane zmiany błędnego okna są porzucane.
    public async Task<DateTimeOffset?> RunCompany(CompanyDatabaseRegistration registration, CancellationToken ct)
    {
        await using var db = CompanyFactory?.Invoke(registration, registration.CompanyId) ?? CompanyDatabaseContextFactory.For(connections.Company(registration), registration.CompanyId);
        var now = clock.GetUtcNow();
        await CloseInterrupted(db, now, registration.CompanyId, ct);
        var config = await db.KsefConfigurations.SingleOrDefaultAsync(ct);
        var manual = await db.KsefDownloads.Where(x => x.Status == KsefDownloadStatus.Requested).OrderBy(x => x.Id).FirstOrDefaultAsync(ct);
        // Pobranie sprzed niedawnego restartu usługi jest jeszcze „w toku”: zajrzyj, gdy będzie można je zamknąć — inaczej blokowałoby „Pobierz teraz”.
        var interrupted = await db.KsefDownloads.Where(x => x.Status == KsefDownloadStatus.Running).MinAsync(x => x.StartedAtUtc, ct) is { } started
            ? started + InterruptedAfter + TimeSpan.FromSeconds(1) : (DateTimeOffset?)null;
        if (config is null || (!config.IsEnabled && manual is null)) return interrupted;
        if (manual is null && config.NextRunAtUtc is { } planned && planned > now) return interrupted < planned ? interrupted : planned;

        var download = manual ?? new KsefDownload { Trigger = KsefDownloadTriggers.Schedule, RequestedAtUtc = now };
        if (manual is null) db.KsefDownloads.Add(download);
        download.Status = KsefDownloadStatus.Running; download.StartedAtUtc = now;
        await db.SaveChangesAsync(ct);
        (string Code, string Text)? failure = null;
        try
        {
            if (config.ProtectedToken is null)
                throw new KsefException("ksef_token_missing", "Brak tokenu KSeF. Wpisz token w ustawieniach firmy.");
            var nip = KsefSync.Nip(await db.CompanyProfiles.AsNoTracking().Select(x => x.Nip).SingleOrDefaultAsync(ct))
                ?? KsefSync.Nip(await db.Contractors.AsNoTracking().Where(x => x.Id == Contractor.OwnCompanyId).Select(x => x.TaxId).SingleOrDefaultAsync(ct))
                ?? throw new KsefException("ksef_nip_missing", "Firma nie ma wpisanego NIP — KSeF wymaga NIP jako kontekstu logowania.");
            string token;
            try { token = keys.Unseal(config.ProtectedToken); }
            catch (Exception error) when (error is System.Security.Cryptography.CryptographicException or FormatException or ArgumentException)
            {
                throw new KsefException("ksef_token_unreadable", "Nie można odczytać zapisanego tokenu KSeF (zmienił się klucz usługi Operations albo zapis jest uszkodzony). Wpisz token ponownie w ustawieniach firmy.");
            }
            var session = await client.Authenticate(config.Environment, nip, token, ct);
            await Pull(db, config, download, session, KsefRoles.Seller, ct);
            await Pull(db, config, download, session, KsefRoles.Buyer, ct);
            download.Status = KsefDownloadStatus.Done;
            logger.LogInformation("KSeF download for company {CompanyId}: {Sales} sales, {Costs} costs",
                registration.CompanyId, download.SalesCount, download.CostsCount);
        }
        catch (OperationCanceledException) when (ct.IsCancellationRequested)
        {
            await MarkStopped(db, download.Id);
            throw;
        }
        catch (Exception error)
        {
            failure = Failure(error);
            logger.Log(error is KsefException or HttpRequestException or OperationCanceledException ? LogLevel.Warning : LogLevel.Error,
                "KSeF download for company {CompanyId} failed: {ErrorCode} ({ErrorType} at {Location})", registration.CompanyId,
                failure.Value.Code, WorkerGuard.Describe(error), WorkerGuard.Location(error));
            // Porzucamy niezapisane zmiany okna, w którym wystąpił błąd; zapisane okna (faktury + punkt kontrolny) zostają.
            db.ChangeTracker.Clear();
            download = await db.KsefDownloads.SingleAsync(x => x.Id == download.Id, ct);
            config = await db.KsefConfigurations.SingleAsync(ct);
            download.Status = KsefDownloadStatus.Failed;
            download.ErrorCode = Limit(failure.Value.Code, 50);
            download.ErrorText = Limit(failure.Value.Text, 500);
        }
        var finished = clock.GetUtcNow();
        download.FinishedAtUtc = finished;
        config.NextRunAtUtc = config.IsEnabled ? finished + TimeSpan.FromMinutes(config.IntervalMinutes) : null;
        await db.SaveChangesAsync(ct);
        await LinkDocuments(db, registration.CompanyId, ct);
        var pending = await db.KsefDownloads.AnyAsync(x => x.Status == KsefDownloadStatus.Requested, ct);
        if (pending) return finished;
        return interrupted is { } close && (config.NextRunAtUtc is not { } following || close < following) ? close : config.NextRunAtUtc;
    }

    // ADR-055 §11: faktury, których numer KSeF jest już w dokumentach (np. z FakturaXL), wiążą się same. Błąd nie zmienia wyniku pobrania — ponowi go następne.
    private async Task LinkDocuments(CompanyDbContext db, Guid companyId, CancellationToken ct)
    {
        try
        {
            await using var transaction = await db.Database.BeginTransactionAsync(ct);
            await CompanyWriteLock.Acquire(db, "DocumentCreate", ct);
            var linked = await KsefDocumentLinks.LinkByNumber(db, ct);
            await transaction.CommitAsync(ct);
            if (linked > 0) logger.LogInformation("KSeF: {Count} invoice(s) linked to existing documents of company {CompanyId}", linked, companyId);
        }
        catch (Exception error) when (error is Microsoft.Data.SqlClient.SqlException or DbUpdateException or InvalidOperationException)
        {
            logger.LogWarning("KSeF: documents of company {CompanyId} not linked ({ErrorType})", companyId, error.GetType().Name);
        }
    }

    // Pobranie bez wyniku dłużej niż InterruptedAfter — przerwane (restart lub awaria usługi przed zapisem wyniku).
    // Usługa Operations działa w jednym procesie i pobiera firmy po kolei, więc takie pobranie już nie trwa. Zamknięcie
    // stanem Failed odblokowuje „Pobierz teraz” (API zwraca trwające pobranie zamiast tworzyć nowe). Pobieranie jest tylko
    // odczytem z KSeF, a faktury i punkt kontrolny zapisuje się razem — kolejne pobranie wznowi od punktu kontrolnego.
    public static readonly TimeSpan InterruptedAfter = TimeSpan.FromMinutes(30);

    private async Task CloseInterrupted(CompanyDbContext db, DateTimeOffset now, Guid companyId, CancellationToken ct)
    {
        var limit = now - InterruptedAfter;
        var stale = await db.KsefDownloads.Where(x => x.Status == KsefDownloadStatus.Running && (x.StartedAtUtc == null || x.StartedAtUtc < limit)).ToListAsync(ct);
        if (stale.Count == 0) return;
        foreach (var row in stale)
        {
            row.Status = KsefDownloadStatus.Failed;
            row.ErrorCode = "ksef_interrupted";
            row.ErrorText = InterruptedText;
            row.FinishedAtUtc = now;
        }
        await db.SaveChangesAsync(ct);
        logger.LogWarning("KSeF: {Count} interrupted download(s) closed for company {CompanyId}", stale.Count, companyId);
    }

    private const string InterruptedText = "Pobieranie przerwane (zatrzymanie lub awaria usługi VATowiec Operations). Faktury zapisane przed przerwą pozostają; " +
        "następne pobranie zacznie od ostatniego punktu kontrolnego.";

    // Zatrzymanie usługi w trakcie pobierania: próba zapisania stanu (krótko, bez tokenu usługi). Gdy się nie uda,
    // pobranie zamknie CloseInterrupted przy następnym obiegu.
    private async Task MarkStopped(CompanyDbContext db, int downloadId)
    {
        try
        {
            using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(5));
            db.ChangeTracker.Clear();
            var row = await db.KsefDownloads.SingleOrDefaultAsync(x => x.Id == downloadId, timeout.Token);
            if (row is not { Status: KsefDownloadStatus.Running }) return;
            (row.Status, row.ErrorCode, row.ErrorText, row.FinishedAtUtc) = (KsefDownloadStatus.Failed, "ksef_interrupted", InterruptedText, clock.GetUtcNow());
            await db.SaveChangesAsync(timeout.Token);
        }
        catch (Exception error) when (error is OperationCanceledException or Microsoft.Data.SqlClient.SqlException or DbUpdateException or InvalidOperationException)
        {
            logger.LogWarning("KSeF download {DownloadId}: state not saved on shutdown ({ErrorType})", downloadId, error.GetType().Name);
        }
    }

    // Kod i opis błędu dla użytkownika — bez treści wyjątków spoza klienta KSeF (mogą zawierać szczegóły serwera).
    public static (string Code, string Text) Failure(Exception error) => error switch
    {
        KsefException e => (e.Code, e.Message),
        HttpRequestException => ("ksef_network", "Brak połączenia z KSeF. Spróbujemy przy następnym pobraniu."),
        OperationCanceledException => ("ksef_timeout", "KSeF nie odpowiedział w oczekiwanym czasie. Spróbujemy przy następnym pobraniu."),
        InvalidDataException => ("ksef_package_invalid", "Paczka faktur z KSeF jest uszkodzona (nieprawidłowe archiwum ZIP). Spróbujemy przy następnym pobraniu."),
        System.Security.Cryptography.CryptographicException => ("ksef_package_decrypt", "Nie odszyfrowano paczki faktur z KSeF. Spróbujemy przy następnym pobraniu."),
        System.Text.Json.JsonException or FormatException or InvalidCastException or ArgumentException or KeyNotFoundException or NullReferenceException =>
            ("ksef_response_invalid", "KSeF zwrócił odpowiedź w nieoczekiwanej postaci. Spróbujemy przy następnym pobraniu."),
        Microsoft.Data.SqlClient.SqlException or DbUpdateException => ("ksef_database",
            "Nie zapisano pobranych faktur — baza firmy była chwilowo niedostępna. Faktury zapisane wcześniej pozostają; spróbujemy przy następnym pobraniu."),
        _ => ("ksef_unexpected", $"Nieoczekiwany błąd podczas pobierania z KSeF ({error.GetType().Name}). Faktury zapisane przed błędem pozostają; " +
            "spróbujemy przy następnym pobraniu. Jeśli błąd się powtarza, zgłoś go administratorowi.")
    };

    private static string Limit(string text, int max) => text.Length <= max ? text : text[..max];

    // Kolejne okna od punktu kontrolnego; faktury i nowy punkt kontrolny zapisujemy razem (jedna transakcja),
    // więc przerwane pobranie zacznie od ostatniego zapisanego miejsca, bez dziur i bez duplikatów.
    // Liczniki pobrania rosną razem z oknem (pobranie częściowe pokazuje, ile faktur zapisano przed błędem).
    private async Task Pull(CompanyDbContext db, KsefConfiguration config, KsefDownload download, KsefSession session, string role, CancellationToken ct)
    {
        var sales = role == KsefRoles.Seller;
        var from = KsefSync.Start(sales ? config.SalesCheckpointUtc : config.CostsCheckpointUtc, config.DownloadFrom);
        if (sales) download.SalesCount ??= 0; else download.CostsCount ??= 0;
        for (var window = 0; window < MaxWindowsPerRole; window++)
        {
            var to = KsefSync.WindowEnd(from, clock.GetUtcNow());
            var package = await client.Export(session, role, from, to, ct);
            if (package is null) break;
            var numbers = package.Invoices.Select(x => x.Metadata.KsefNumber.Trim()).Distinct().ToArray();
            var existing = (await db.KsefInvoices.Where(x => x.Role == role && numbers.Contains(x.KsefNumber)).Select(x => x.KsefNumber).ToListAsync(ct))
                .ToHashSet(StringComparer.Ordinal);
            var added = 0;
            foreach (var (metadata, content) in package.Invoices)
            {
                if (!existing.Add(metadata.KsefNumber.Trim())) continue;
                db.KsefInvoices.Add(KsefSync.ToInvoice(metadata, role, content, download.Id));
                added++;
            }
            var (checkpoint, more) = KsefSync.Next(from, to, package);
            if (sales) { config.SalesCheckpointUtc = checkpoint; download.SalesCount += added; }
            else { config.CostsCheckpointUtc = checkpoint; download.CostsCount += added; }
            await db.SaveChangesAsync(ct);
            if (!more || checkpoint <= from) break;
            from = checkpoint;
        }
    }
}
