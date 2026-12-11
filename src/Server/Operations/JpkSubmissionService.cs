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

    private static DateTimeOffset nextRun = DateTimeOffset.MinValue;

    public async Task<int> RunIfDue(CancellationToken ct)
    {
        var now = clock.GetUtcNow();
        if (now < nextRun) return 0;
        nextRun = now + Interval;
        return await Run(ct);
    }

    public async Task<int> Run(CancellationToken ct)
    {
        var issuer = await system.InstallationIdentities.AsNoTracking().Select(x => x.Id).SingleOrDefaultAsync(ct);
        if (issuer == Guid.Empty) return 0;
        var companies = await system.Companies.AsNoTracking().Where(x => x.IsActive).Select(x => x.Id).ToArrayAsync(ct);
        var handled = 0;
        foreach (var companyId in companies)
        {
            var registration = await system.CompanyDatabases.AsNoTracking().SingleOrDefaultAsync(x => x.CompanyId == companyId, ct);
            if (registration is null) continue;
            try { handled += await RunCompany(registration, issuer, ct); }
            catch (Exception error) when (error is Microsoft.Data.SqlClient.SqlException or InvalidOperationException or DbUpdateException)
            {
                // Np. baza firmy sprzed migracji ADR-076 albo chwilowo niedostępna.
                logger.LogWarning("JPK submissions for company {CompanyId} unavailable ({ErrorType})", companyId, error.GetType().Name);
                system.ChangeTracker.Clear();
            }
        }
        return handled;
    }

    public async Task<int> RunCompany(CompanyDatabaseRegistration registration, Guid issuer, CancellationToken ct)
    {
        await using var db = CompanyFactory?.Invoke(registration) ?? new CompanyDbContext(
            new DbContextOptionsBuilder<CompanyDbContext>().UseSqlServer(connections.Company(registration)).Options,
            new CompanyContext(registration.CompanyId));
        var due = await DeclarationSubmissionService.GatewayDue(db, clock.GetUtcNow(), StatusInterval, ct);
        if (due.Length == 0) return 0;
        var service = new DeclarationSubmissionService(db, new CompanyFileStorage(db, system, registration.CompanyId, clock), clock);
        var actor = new DeclarationActor(JpkGatewaySyncService.ActorId, issuer, JpkGatewaySyncService.ActorName, "jpk-submit-" + Guid.NewGuid().ToString("N")[..12]);
        var handled = 0;
        foreach (var submission in due)
        {
            try
            {
                await Process(db, service, submission, actor, ct);
                handled++;
            }
            catch (JpkGatewayException)
            {
                // Bramka niedostępna — kolejna próba w następnym obiegu (stan wysyłki zapisany przed wywołaniem).
                logger.LogWarning("JPK gateway unavailable for company {CompanyId}, submission {SubmissionId}", registration.CompanyId, submission.Id);
                return handled;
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
            var status = await client.Status(s.Environment, s.ReferenceNumber!, ct);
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
        var status = await client.Status(s.Environment, s.ReferenceNumber!, ct);
        if (JpkUploadRules.IsDelivered(status.Code))
        {
            await Sent(service, s.Id, status, actor, ct);
            logger.LogInformation("JPK submission {SubmissionId} delivered earlier (status {Code})", s.Id, status.Code);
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
        try
        {
            foreach (var part in parts)
                await client.PutBlob(s.Environment, session.Files.Single(f => f.FileName == part.FileName), part.Content, part.Md5Base64, ct);
            await client.FinishUpload(s.Environment, session.ReferenceNumber, [.. session.Files.Select(f => f.BlobName)], ct);
        }
        catch (JpkGatewayRejectedException error) when (error.Code is null)
        {
            // Adres magazynu spoza listy albo inny skrót części — nie wysyłamy, sesja wygaśnie bez pliku.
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

    private Task Sent(DeclarationSubmissionService service, int id, JpkGatewayStatus? status, DeclarationActor actor, CancellationToken ct) =>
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
