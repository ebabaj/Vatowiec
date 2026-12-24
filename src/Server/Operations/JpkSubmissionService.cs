using Microsoft.EntityFrameworkCore;
using Vatowiec.Core.Application;
using Vatowiec.Core.Domain;
using Vatowiec.Core.Infrastructure.Integrations;
using Vatowiec.Core.Infrastructure.Persistence;
using Vatowiec.Core.Infrastructure.Persistence.Files;

namespace Vatowiec.Operations;

// ADR-076: wysyłka deklaracji do bramki JPK MF. Co JpkGateway:SubmissionSeconds (5–300, domyślnie 15) usługa przechodzi przez
// czynne firmy i wysyła wysyłki gotowe (tax.DeclarationSubmissions „Ready”): InitUploadSigned → Put Blob każdej części →
// FinishUpload. Bez podwójnej wysyłki (§7): numer sesji zapisujemy zaraz po InitUploadSigned; wysyłkę przerwaną po nim
// najpierw sprawdzamy metodą Status — od kodu 120 plik dotarł do MF (koniec), przy 100/101 sesja nie została zamknięta:
// do wygaśnięcia adresów próbujemy FinishUpload, potem zaczynamy nową sesję. Na TEST status zapisujemy w samej wysyłce
// (deklaracja się nie zmienia); wysyłka na PRODUKCJĘ przekazuje numer do deklaracji, a status i UPO pobiera ADR-074.
// W logu tylko identyfikatory — bez treści plików, danych autoryzujących i adresów SAS.
public sealed class JpkSubmissionService(SystemDbContext system, OperationsConnections connections, IJpkGatewayClient client,
    TimeProvider clock, IConfiguration configuration, ILogger<JpkSubmissionService> logger)
{
    public Func<CompanyDatabaseRegistration, CompanyDbContext>? CompanyFactory { get; init; }
    public TimeSpan Interval => TimeSpan.FromSeconds(Math.Clamp(configuration.GetValue("JpkGateway:SubmissionSeconds", 15), 5, 300));
    public TimeSpan StatusInterval => TimeSpan.FromMinutes(Math.Clamp(configuration.GetValue("JpkGateway:Minutes", 2), 1, 60));

    // Stabilizacja 2: awaria bramki jednego środowiska pomija to środowisko do końca obiegu (we wszystkich firmach), odmowa
    // albo błąd jednej wysyłki jest zapisywany przy tej wysyłce, a pozostałe wysyłki są obsługiwane dalej. Nieoczekiwany błąd
    // nigdy nie oznacza wysyłki jako nieudanej ani nie otwiera nowej sesji: wysyłka zostaje w stanie, w którym była, z opisem
    // i odroczonym terminem; po numerze sesji następna próba zaczyna od metody Status (bez ryzyka podwójnej wysyłki).
    public async Task<int> Run(CancellationToken ct)
    {
        var issuer = await system.InstallationIdentities.AsNoTracking().Select(x => x.Id).SingleOrDefaultAsync(ct);
        if (issuer == Guid.Empty) return 0;
        var companies = await system.Companies.AsNoTracking().Where(x => x.IsActive).OrderBy(x => x.Id).Select(x => x.Id).ToArrayAsync(ct);
        var unavailable = new HashSet<string>(StringComparer.Ordinal);
        var handled = 0;
        foreach (var companyId in companies)
        {
            var registration = await system.CompanyDatabases.AsNoTracking().SingleOrDefaultAsync(x => x.CompanyId == companyId, ct);
            if (registration is null) continue;
            try { handled += await RunCompany(registration, issuer, ct, unavailable); }
            catch (OperationCanceledException) when (ct.IsCancellationRequested) { throw; }
            catch (Exception error)
            {
                // Np. baza firmy sprzed migracji ADR-076 albo chwilowo niedostępna — pozostałe firmy dalej.
                logger.Log(WorkerGuard.IsExpected(error) || error is InvalidOperationException ? LogLevel.Warning : LogLevel.Error,
                    "JPK submissions for company {CompanyId} unavailable ({ErrorType} at {Location})", companyId,
                    WorkerGuard.Describe(error), WorkerGuard.Location(error));
                system.ChangeTracker.Clear();
            }
        }
        return handled;
    }

    public static readonly TimeSpan UnavailableDelay = TimeSpan.FromMinutes(2), UnexpectedDelay = TimeSpan.FromMinutes(15),
        RecoverRejectedDelay = TimeSpan.FromHours(1);

    public async Task<int> RunCompany(CompanyDatabaseRegistration registration, Guid issuer, CancellationToken ct, ISet<string>? unavailable = null)
    {
        unavailable ??= new HashSet<string>(StringComparer.Ordinal);
        await using var db = CompanyFactory?.Invoke(registration) ?? CompanyDatabaseContextFactory.For(connections.Company(registration), registration.CompanyId);
        var due = await DeclarationSubmissionService.GatewayDue(db, clock.GetUtcNow(), StatusInterval, ct);
        if (due.Length == 0) return 0;
        var service = new DeclarationSubmissionService(db, new CompanyFileStorage(db, system, registration.CompanyId, clock), clock);
        var actor = new DeclarationActor(JpkGatewaySyncService.ActorId, issuer, JpkGatewaySyncService.ActorName, "jpk-submit-" + Guid.NewGuid().ToString("N")[..12]);
        var handled = 0;
        foreach (var submission in due)
        {
            if (unavailable.Contains(submission.Environment)) continue;
            try
            {
                await Process(db, service, submission, actor, ct);
                handled++;
            }
            catch (JpkGatewayException error)
            {
                // Bramka niedostępna — stan wysyłki zapisany przed wywołaniem; to środowisko pomijamy do końca obiegu,
                // a ta wysyłka czeka co najmniej UnavailableDelay (bez odpytywania bramki co kilka sekund).
                unavailable.Add(submission.Environment);
                logger.LogWarning("JPK gateway ({Environment}) unavailable for company {CompanyId}, submission {SubmissionId}",
                    submission.Environment, registration.CompanyId, submission.Id);
                db.ChangeTracker.Clear();
                await service.GatewayDefer(submission.Id, error.Message, UnavailableDelay, actor, ct);
            }
            catch (OperationCanceledException) when (ct.IsCancellationRequested) { throw; }
            catch (Exception error) when (error is not (Microsoft.Data.SqlClient.SqlException or DbUpdateException))
            {
                // Błąd programu albo nieoczekiwana odpowiedź — bez zmiany stanu wysyłki (wynik mógł już nastąpić w MF).
                logger.LogError("JPK submission {SubmissionId} for company {CompanyId} deferred ({ErrorType} at {Location})",
                    submission.Id, registration.CompanyId, WorkerGuard.Describe(error), WorkerGuard.Location(error));
                db.ChangeTracker.Clear();
                await service.GatewayDefer(submission.Id, $"Nieoczekiwany błąd usługi przy wysyłce ({error.GetType().Name}). " +
                    "Stan wysyłki zostanie sprawdzony przy następnej próbie; nie wysyłaj tej deklaracji inną drogą przed wyjaśnieniem.", UnexpectedDelay, actor, ct);
            }
            db.ChangeTracker.Clear();
        }
        return handled;
    }

    private async Task Process(CompanyDbContext db, DeclarationSubmissionService service, DeclarationSubmission s, DeclarationActor actor, CancellationToken ct)
    {
        if (s.Status == DeclarationSubmissionStatus.Sent)
        {
            // TEST: status w samej wysyłce (deklaracja się nie zmienia).
            JpkGatewayStatus status;
            try { status = await client.Status(s.Environment, s.ReferenceNumber!, ct); }
            catch (JpkGatewayRejectedException error)
            {
                // Odmowa dla tego numeru — czas i opis próby, kolejna według zwykłego odstępu (bez zmiany kodu MF).
                await service.GatewayUpdate(s.Id, DeclarationSubmissionStatus.Sent, (row, now) =>
                    (row.GatewayStatusText, row.GatewayCheckedAtUtc) = (Limit(error.Message, 1000), now), actor, ct);
                return;
            }
            await service.GatewayUpdate(s.Id, DeclarationSubmissionStatus.Sent, (row, now) =>
                (row.GatewayStatusCode, row.GatewayStatusText, row.GatewayCheckedAtUtc) = (status.Code, Limit(status.Description, 1000), now), actor, ct);
            logger.LogInformation("JPK submission {SubmissionId} (TEST) status {Code}", s.Id, status.Code);
            return;
        }
        if (s.Status == DeclarationSubmissionStatus.Sending && s.ReferenceNumber is not null)
        {
            if (await Recover(db, service, s, actor, ct)) return;
            s = await db.DeclarationSubmissions.AsNoTracking().SingleAsync(x => x.Id == s.Id, ct);
        }
        await Send(db, service, s, actor, ct);
    }

    // Wysyłka przerwana po InitUploadSigned. true — sprawa załatwiona w tym obiegu (wysłano, czekamy albo błąd końcowy).
    private async Task<bool> Recover(CompanyDbContext db, DeclarationSubmissionService service, DeclarationSubmission s, DeclarationActor actor, CancellationToken ct)
    {
        JpkGatewayStatus status;
        try { status = await client.Status(s.Environment, s.ReferenceNumber!, ct); }
        catch (JpkGatewayRejectedException error)
        {
            // Stabilizacja 2: bramka odrzuciła pytanie o tę sesję — nie wiadomo, czy plik dotarł do MF. Bez nowej sesji
            // (ryzyko podwójnej wysyłki): wynik nieustalony, ponowne sprawdzenie za RecoverRejectedDelay.
            await Retry(service, s.Id, "Wynik poprzedniej próby wysyłki nie jest ustalony — " + error.Message +
                " Sprawdzimy ponownie później; nie wysyłaj tej deklaracji inną drogą przed wyjaśnieniem.", actor, ct, RecoverRejectedDelay);
            logger.LogWarning("JPK submission {SubmissionId}: session status query rejected; result unknown", s.Id);
            return true;
        }
        if (JpkUploadRules.IsDelivered(status.Code))
        {
            if (await Sent(service, s.Id, status, actor, ct) is null)
                // Wysyłka zmieniła się w tym czasie (np. zakończona ręcznie) — MF potwierdza jednak doręczenie: ślad dla administratora.
                logger.LogWarning("JPK submission {SubmissionId}: MF reports delivery (status {Code}) but the submission changed meanwhile", s.Id, status.Code);
            else logger.LogInformation("JPK submission {SubmissionId} delivered earlier (status {Code})", s.Id, status.Code);
            return true;
        }
        if (status.Code == JpkGatewayRules.WrongReference)
        {
            await Fail(service, s.Id, DeclarationSubmissionStatus.Sending, "Bramka MF nie zna numeru sesji tej wysyłki (kod 300). Zleć wysyłkę ponownie.", actor, ct);
            return true;
        }
        var now = clock.GetUtcNow();
        if (s.SessionExpiresAtUtc is { } expires && now < expires && s.BlobNames is { Length: > 0 } names)
        {
            try
            {
                await client.FinishUpload(s.Environment, s.ReferenceNumber!, names.Split(';', StringSplitOptions.RemoveEmptyEntries), ct);
                await Sent(service, s.Id, null, actor, ct);
                return true;
            }
            catch (JpkGatewayRejectedException)
            {
                // Nie wszystkie części dotarły — sesja wygaśnie, wtedy zaczniemy nową.
                await service.GatewayUpdate(s.Id, DeclarationSubmissionStatus.Sending, (row, at) => row.NextAttemptAtUtc = expires.AddMinutes(1), actor, ct);
                return true;
            }
        }
        // Sesja niezamknięta i wygasła — nowa sesja (pliku w MF nie ma, kod 100/101).
        await service.GatewayUpdate(s.Id, DeclarationSubmissionStatus.Sending, (row, at) =>
            (row.ReferenceNumber, row.BlobNames, row.SessionExpiresAtUtc) = (null, null, null), actor, ct);
        return false;
    }

    private async Task Send(CompanyDbContext db, DeclarationSubmissionService service, DeclarationSubmission s, DeclarationActor actor, CancellationToken ct)
    {
        if (s.Attempts >= DeclarationSubmissionService.MaxAttempts)
        {
            await Fail(service, s.Id, s.Status, $"Nie udało się wysłać po {s.Attempts} próbach. {s.Error}".Trim(), actor, ct);
            return;
        }
        if (s.Method == DeclarationSubmissionMethod.AuthData && s.AuthorizationYear != DeclarationSubmissionService.AuthorizationYear(clock.GetUtcNow()))
        {
            await Fail(service, s.Id, s.Status, "Zmienił się rok — dane autoryzujące wymagają kwoty przychodu z innego roku. Zleć wysyłkę ponownie.", actor, ct);
            return;
        }
        var metadata = s.Method == DeclarationSubmissionMethod.Signature ? s.SignedInitUpload : s.InitUpload;
        if (metadata is not { Length: > 0 })
        {
            await Fail(service, s.Id, s.Status, "Brak podpisanego pliku metadanych.", actor, ct);
            return;
        }
        var started = await service.GatewayUpdate(s.Id, s.Status, (row, now) =>
        {
            row.Status = DeclarationSubmissionStatus.Sending;
            row.Attempts++;
            row.NextAttemptAtUtc = now + DeclarationSubmissionService.RetryDelay;
        }, actor, ct);
        if (started is null) return; // anulowana albo zmieniona w tym czasie

        JpkUploadSession session;
        try { session = await client.InitUploadSigned(s.Environment, metadata, s.Method == DeclarationSubmissionMethod.Signature, ct); }
        catch (JpkGatewayRejectedException error)
        {
            await Fail(service, s.Id, DeclarationSubmissionStatus.Sending, error.Message, actor, ct);
            logger.LogWarning("JPK submission {SubmissionId} rejected by InitUploadSigned (code {Code})", s.Id, error.Code);
            return;
        }
        catch (JpkGatewayException error)
        {
            await Retry(service, s.Id, error.Message, actor, ct);
            throw;
        }
        if (!JpkGatewayRules.IsReference(session.ReferenceNumber))
        {
            await Fail(service, s.Id, DeclarationSubmissionStatus.Sending, "Bramka MF zwróciła nieprawidłowy numer referencyjny.", actor, ct);
            return;
        }
        var expires = clock.GetUtcNow().AddSeconds(Math.Clamp(session.TimeoutInSec, 60, 86_400));
        await service.GatewayUpdate(s.Id, DeclarationSubmissionStatus.Sending, (row, now) =>
            (row.ReferenceNumber, row.BlobNames, row.SessionExpiresAtUtc) = (session.ReferenceNumber, string.Join(';', session.Files.Select(f => f.BlobName)), expires), actor, ct);
        logger.LogInformation("JPK submission {SubmissionId}: session started", s.Id);

        var parts = await DeclarationSubmissionService.Parts(db, s.Id, ct);
        if (parts.Length != session.Files.Count || parts.Any(p => session.Files.Count(f => f.FileName == p.FileName) != 1))
        {
            await Fail(service, s.Id, DeclarationSubmissionStatus.Sending, "Lista plików w odpowiedzi bramki MF różni się od przygotowanej paczki.", actor, ct);
            return;
        }
        var finishing = false;
        try
        {
            foreach (var part in parts)
                await client.PutBlob(s.Environment, session.Files.Single(f => f.FileName == part.FileName), part.Content, part.Md5Base64, ct);
            finishing = true;
            await client.FinishUpload(s.Environment, session.ReferenceNumber, [.. session.Files.Select(f => f.BlobName)], ct);
        }
        catch (JpkGatewayRejectedException error) when (error.Code is null && !finishing)
        {
            // Adres magazynu spoza listy albo inny skrót części — nie wysyłamy, sesja wygaśnie bez pliku.
            // Po rozpoczęciu FinishUpload plik mógł już dotrzeć, więc każda odmowa prowadzi do sprawdzenia Status.
            await Fail(service, s.Id, DeclarationSubmissionStatus.Sending, error.Message, actor, ct);
            return;
        }
        catch (Exception error) when (error is JpkGatewayException or JpkGatewayRejectedException)
        {
            // Dalej jak po przerwie: Status, FinishUpload do wygaśnięcia sesji, potem nowa sesja.
            await Retry(service, s.Id, error.Message, actor, ct, TimeSpan.FromMinutes(1));
            logger.LogWarning("JPK submission {SubmissionId}: upload interrupted, will check session status", s.Id);
            return;
        }
        await Sent(service, s.Id, null, actor, ct);
        logger.LogInformation("JPK submission {SubmissionId} sent ({Environment})", s.Id, s.Environment);
    }

    private Task<DeclarationSubmission?> Sent(DeclarationSubmissionService service, int id, JpkGatewayStatus? status, DeclarationActor actor, CancellationToken ct) =>
        service.GatewayUpdate(id, DeclarationSubmissionStatus.Sending, (row, now) =>
        {
            row.Status = DeclarationSubmissionStatus.Sent;
            row.SentAtUtc = now;
            (row.NextAttemptAtUtc, row.Error, row.SessionExpiresAtUtc) = (null, null, null);
            if (status is not null) (row.GatewayStatusCode, row.GatewayStatusText, row.GatewayCheckedAtUtc) = (status.Code, Limit(status.Description, 1000), now);
        }, actor, ct);

    private static Task Fail(DeclarationSubmissionService service, int id, string expected, string message, DeclarationActor actor, CancellationToken ct) =>
        service.GatewayUpdate(id, expected, (row, now) =>
        {
            row.Status = DeclarationSubmissionStatus.Failed;
            (row.Error, row.NextAttemptAtUtc) = (Limit(message, 2000), null);
        }, actor, ct);

    private static Task Retry(DeclarationSubmissionService service, int id, string message, DeclarationActor actor, CancellationToken ct, TimeSpan? delay = null) =>
        service.GatewayUpdate(id, DeclarationSubmissionStatus.Sending, (row, now) =>
            (row.Error, row.NextAttemptAtUtc) = (Limit(message, 2000), now + (delay ?? DeclarationSubmissionService.RetryDelay)), actor, ct);

    private static string? Limit(string? text, int max) => text is null ? null : text.Length <= max ? text : text[..max];
}
