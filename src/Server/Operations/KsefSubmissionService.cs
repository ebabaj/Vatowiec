using Microsoft.EntityFrameworkCore;
using Vatowiec.Core.Application;
using Vatowiec.Core.Domain;
using Vatowiec.Core.Infrastructure.Documents;
using Vatowiec.Core.Infrastructure.ExchangeRates;
using Vatowiec.Core.Infrastructure.Integrations;
using Vatowiec.Core.Infrastructure.Persistence;
using Vatowiec.Core.Infrastructure.Persistence.Files;
using Vatowiec.SharedContracts;

namespace Vatowiec.Operations;

// ADR-099 §4: wysyłka faktur do KSeF zleconych przez użytkownika (ksef.Submissions). Bez podwójnej wysyłki: numer sesji zapisujemy przed wysłaniem pliku,
// a gdy odpowiedź zginie, usługa szuka faktury w tej sesji i w KSeF (po skrócie pliku). Sama nigdy nie wysyła faktury drugi raz — dopiero pewność, że plik
// nie dotarł, kończy wysyłkę jako nieudaną i pozwala użytkownikowi zlecić ją ponownie. W logu tylko identyfikatory, bez treści faktur i numerów.
public sealed class KsefSubmissionService(SystemDbContext system, OperationsConnections connections, IKsefClient login, IKsefSendingClient client, KsefTokenKeyStore keys,
    TimeProvider clock, IConfiguration configuration, ILogger<KsefSubmissionService> logger)
{
    public static readonly TimeSpan RetryDelay = TimeSpan.FromMinutes(2), LongDelay = TimeSpan.FromMinutes(15);
    private readonly SystemDbContext system = system;
    private readonly IKsefSendingClient client = client;
    private readonly TimeProvider clock = clock;
    private readonly ILogger<KsefSubmissionService> logger = logger;

    public Func<CompanyDatabaseRegistration, CompanyDbContext>? CompanyFactory { get; init; }
    public Func<CompanyDbContext, CompanyDatabaseRegistration, CompanyFileStorage>? FilesFactory { get; init; }
    // Ile razy usługa pyta o wynik zaraz po wysłaniu, zanim odłoży pytanie do następnego obiegu.
    public int QuickChecks { get; init; } = 6;
    public TimeSpan QuickDelay { get; init; } = TimeSpan.FromSeconds(3);
    public TimeSpan Interval => TimeSpan.FromSeconds(Math.Clamp(configuration.GetValue("Ksef:SubmissionSeconds", 15), 5, 300));

    public async Task<int> Run(CancellationToken ct)
    {
        var issuer = await system.InstallationIdentities.AsNoTracking().Select(x => x.Id).SingleOrDefaultAsync(ct);
        if (issuer == Guid.Empty) return 0;
        var companies = await system.Companies.AsNoTracking().Where(x => x.IsActive).OrderBy(x => x.Id).Select(x => x.Id).ToArrayAsync(ct);
        var handled = 0;
        foreach (var companyId in companies)
        {
            var registration = await system.CompanyDatabases.AsNoTracking().SingleOrDefaultAsync(x => x.CompanyId == companyId, ct);
            if (registration is null) continue;
            try { handled += await RunCompany(registration, issuer, ct); }
            catch (OperationCanceledException) when (ct.IsCancellationRequested) { throw; }
            catch (Exception error)
            {
                logger.Log(WorkerGuard.IsExpected(error) || error is InvalidOperationException ? LogLevel.Warning : LogLevel.Error,
                    "KSeF submissions for company {CompanyId} unavailable ({ErrorType} at {Location})", companyId, WorkerGuard.Describe(error), WorkerGuard.Location(error));
                system.ChangeTracker.Clear();
            }
        }
        return handled;
    }

    private sealed record Row(int Id, string Environment, string Status);

    public async Task<int> RunCompany(CompanyDatabaseRegistration registration, Guid issuer, CancellationToken ct)
    {
        await using var db = CompanyFactory?.Invoke(registration) ?? CompanyDatabaseContextFactory.For(connections.Company(registration), registration.CompanyId);
        var now = clock.GetUtcNow();
        var upoSince = now - KsefSending.UpoFor;
        var due = await db.KsefSubmissions.AsNoTracking()
            .Where(x => (x.NextAttemptAtUtc == null || x.NextAttemptAtUtc <= now) && (x.Status == KsefSubmissionStatus.Ready || x.Status == KsefSubmissionStatus.Sending || x.Status == KsefSubmissionStatus.Sent ||
                x.Status == KsefSubmissionStatus.Accepted && x.UpoSha256 == null && x.FinishedAtUtc > upoSince))
            .OrderBy(x => x.Id).Select(x => new Row(x.Id, x.Environment, x.Status)).Take(500).ToListAsync(ct);
        if (due.Count == 0) return 0;
        var config = await db.KsefConfigurations.AsNoTracking().SingleOrDefaultAsync(ct) ?? new KsefConfiguration();
        var work = new Work(this, db, registration, issuer, new KsefSubmissions(db, clock));

        // Zlecenie sprzed wyłączenia wysyłki albo zmiany środowiska nie może pójść bez wiedzy użytkownika.
        foreach (var row in due.Where(x => x.Status == KsefSubmissionStatus.Ready && (!config.SendingEnabled || x.Environment != config.Environment)).ToList())
        {
            await work.Finish(row.Id, KsefSubmissionStatus.Ready, KsefSubmissionStatus.Failed, config.SendingEnabled ? "Przed wysłaniem zmieniono środowisko KSeF — zleć wysyłkę ponownie."
                : "Przed wysłaniem wyłączono wysyłkę faktur do KSeF w ustawieniach firmy.", ct);
            due.Remove(row);
        }
        foreach (var group in due.GroupBy(x => x.Environment))
        {
            KsefSession session;
            try { session = await KsefLogin.Open(db, config, login, keys, clock, ct, group.Key); }
            catch (OperationCanceledException) when (ct.IsCancellationRequested) { throw; }
            catch (Exception error) when (error is KsefException or HttpRequestException or OperationCanceledException)
            {
                logger.LogWarning("KSeF login for submissions of company {CompanyId} failed ({ErrorType})", registration.CompanyId, error.GetType().Name);
                var (text, final) = (Text(error), error is KsefException { Retryable: false });
                foreach (var row in group)
                    if (row.Status == KsefSubmissionStatus.Ready && final) await work.Finish(row.Id, row.Status, KsefSubmissionStatus.Failed, "Faktury nie wysłano. " + text, ct);
                    else await work.Defer(row.Id, row.Status, row.Status == KsefSubmissionStatus.Accepted ? null : text, final ? LongDelay : RetryDelay, ct);
                continue;
            }
            foreach (var row in group.Where(x => x.Status != KsefSubmissionStatus.Ready))
                await work.Guard(row.Id, row.Status, () => row.Status == KsefSubmissionStatus.Accepted ? work.Complete(session, row.Id, ct) : work.Follow(session, row.Id, ct), ct);
            await work.Send(session, [.. group.Where(x => x.Status == KsefSubmissionStatus.Ready).Select(x => x.Id)], ct);
        }
        return due.Count;
    }

    // Opis dla użytkownika — bez treści wyjątków spoza klienta KSeF.
    private static string Text(Exception error) => (error switch
    {
        KsefException e => e.Message,
        HttpRequestException => "Brak połączenia z KSeF. Program spróbuje ponownie.",
        OperationCanceledException => "KSeF nie odpowiedział w oczekiwanym czasie. Program spróbuje ponownie.",
        _ => $"Nieoczekiwany błąd usługi ({error.GetType().Name}). Program sprawdzi wynik ponownie."
    }).Replace("Spróbujemy przy następnym pobraniu.", "Program spróbuje ponownie.", StringComparison.Ordinal);

    private sealed class Work(KsefSubmissionService owner, CompanyDbContext db, CompanyDatabaseRegistration registration, Guid issuer, KsefSubmissions store)
    {
        private readonly IKsefSendingClient client = owner.client;
        private readonly TimeProvider clock = owner.clock;
        private readonly ILogger logger = owner.logger;

        private Task<KsefSubmission?> Load(int id, CancellationToken ct) => db.KsefSubmissions.AsNoTracking().SingleOrDefaultAsync(x => x.Id == id, ct);

        public Task<bool> Finish(int id, string expected, string status, string text, CancellationToken ct, int? code = null) =>
            store.Update(id, expected, (x, _) => (x.Status, x.StatusText, x.StatusCode, x.NextAttemptAtUtc) = (status, text, code ?? x.StatusCode, null), issuer, ct);

        public Task<bool> Defer(int id, string expected, string? text, TimeSpan delay, CancellationToken ct) =>
            store.Update(id, expected, (x, now) => (x.StatusText, x.NextAttemptAtUtc) = (text ?? x.StatusText, now + delay), issuer, ct);

        // UPO bywa gotowe chwilę po przyjęciu faktury; później wystarczy sprawdzać rzadko.
        private Task<bool> DeferUpo(KsefSubmission row, CancellationToken ct) =>
            Defer(row.Id, KsefSubmissionStatus.Accepted, null, clock.GetUtcNow() - row.FinishedAtUtc < KsefSending.Grace ? RetryDelay : TimeSpan.FromHours(1), ct);

        // Błąd jednej faktury zostaje przy niej, bez zmiany stanu — wynik w KSeF mógł już zapaść.
        public async Task Guard(int id, string status, Func<Task> action, CancellationToken ct)
        {
            try { await action(); }
            catch (OperationCanceledException) when (ct.IsCancellationRequested) { throw; }
            catch (Exception error) when (error is not (Microsoft.Data.SqlClient.SqlException or DbUpdateException))
            {
                logger.LogWarning("KSeF submission {SubmissionId} of company {CompanyId} deferred ({ErrorType} at {Location})", id, registration.CompanyId, WorkerGuard.Describe(error), WorkerGuard.Location(error));
                var row = await Load(id, ct);
                if (row is { Status: KsefSubmissionStatus.Accepted }) await DeferUpo(row, ct);
                else await Defer(id, row?.Status ?? status, Text(error), error is KsefException or HttpRequestException or OperationCanceledException ? RetryDelay : LongDelay, ct);
            }
        }

        // Jedna sesja dla wszystkich czekających faktur firmy.
        public async Task Send(KsefSession session, int[] ids, CancellationToken ct)
        {
            foreach (var part in ids.Chunk(KsefSending.MaxBatch)) if (!await SendPart(session, part, ct)) break;
        }

        private async Task<bool> SendPart(KsefSession session, int[] ids, CancellationToken ct)
        {
            KsefSendingSession sending;
            try { sending = await client.OpenSession(session, ct); }
            catch (OperationCanceledException) when (ct.IsCancellationRequested) { throw; }
            catch (Exception error) when (error is KsefException or HttpRequestException or OperationCanceledException)
            {
                // Sesji nie otwarto — żadna faktura nie wyszła.
                foreach (var id in ids)
                    if (error is KsefException { Retryable: false }) await Finish(id, KsefSubmissionStatus.Ready, KsefSubmissionStatus.Failed, "Faktury nie wysłano. " + Text(error), ct);
                    else await Defer(id, KsefSubmissionStatus.Ready, Text(error), RetryDelay, ct);
                return false;
            }
            var sent = new List<int>();
            var complete = true;
            try
            {
                foreach (var id in ids)
                {
                    if (!await store.Update(id, KsefSubmissionStatus.Ready, (x, now) => (x.Status, x.SessionReference, x.InvoiceReference, x.StartedAtUtc, x.StatusCode, x.StatusText, x.NextAttemptAtUtc) =
                            (KsefSubmissionStatus.Sending, sending.Reference, null, now, null, null, now + RetryDelay), issuer, ct)) continue;
                    var content = (await Load(id, ct))!.Content;
                    string reference;
                    try { reference = await client.SendInvoice(session, sending, content, ct); }
                    catch (OperationCanceledException) when (ct.IsCancellationRequested) { throw; }
                    catch (KsefException error) when (error.Code is "ksef_rate_limited" or "ksef_unauthorized")
                    {
                        // KSeF odmówił przed przyjęciem pliku — faktura wraca do kolejki.
                        await store.Update(id, KsefSubmissionStatus.Sending, (x, now) => (x.Status, x.SessionReference, x.StartedAtUtc, x.StatusText, x.NextAttemptAtUtc) =
                            (KsefSubmissionStatus.Ready, null, null, Text(error), now + LongDelay), issuer, ct);
                        complete = false;
                        break;
                    }
                    catch (KsefException error) when (!error.Retryable)
                    {
                        await Finish(id, KsefSubmissionStatus.Sending, KsefSubmissionStatus.Failed, "KSeF nie przyjął pliku. " + Text(error), ct);
                        continue;
                    }
                    catch (Exception error)
                    {
                        // Nie wiadomo, czy plik dotarł: wynik ustali Follow, a reszta czeka na następny obieg.
                        logger.LogWarning("KSeF submission {SubmissionId} of company {CompanyId}: result unknown ({ErrorType})", id, registration.CompanyId, error.GetType().Name);
                        await Defer(id, KsefSubmissionStatus.Sending, "Nie wiadomo, czy faktura dotarła do KSeF — program to sprawdza. Nie wysyłaj jej inną drogą.", RetryDelay, ct);
                        complete = false;
                        break;
                    }
                    await store.Update(id, KsefSubmissionStatus.Sending, (x, now) => (x.Status, x.InvoiceReference, x.NextAttemptAtUtc) = (KsefSubmissionStatus.Sent, reference, now + RetryDelay), issuer, ct);
                    sent.Add(id);
                }
            }
            finally
            {
                // Niezamknięta sesja wygasa po stronie KSeF sama; przyjętych faktur to nie dotyczy.
                try { await client.CloseSession(session, sending.Reference, ct); }
                catch (Exception error) when (error is KsefException or HttpRequestException or OperationCanceledException)
                {
                    logger.LogWarning("KSeF session of company {CompanyId} not closed ({ErrorType})", registration.CompanyId, error.GetType().Name);
                }
            }
            logger.LogInformation("KSeF: {Count} invoice(s) of company {CompanyId} sent ({Environment})", sent.Count, registration.CompanyId, session.Environment);
            for (var attempt = 0; attempt < owner.QuickChecks && sent.Count > 0; attempt++)
            {
                await Task.Delay(owner.QuickDelay, clock, ct);
                foreach (var id in sent.ToList())
                {
                    await Guard(id, KsefSubmissionStatus.Sent, () => Follow(session, id, ct), ct);
                    if ((await db.KsefSubmissions.AsNoTracking().Where(x => x.Id == id).Select(x => x.Status).SingleAsync(ct)) != KsefSubmissionStatus.Sent) sent.Remove(id);
                }
            }
            return complete;
        }

        public async Task Follow(KsefSession session, int id, CancellationToken ct)
        {
            if (await Load(id, ct) is not { Status: KsefSubmissionStatus.Sending or KsefSubmissionStatus.Sent, SessionReference: { } reference } row) return;
            KsefInvoiceState? state;
            if (row.InvoiceReference is { } known) state = await client.InvoiceState(session, reference, known, ct);
            else
            {
                state = await client.FindInSession(session, reference, row.ContentHash, ct);
                if (state is null) { await Search(session, row, "Faktura nie dotarła do KSeF — możesz wysłać ją ponownie.", null, ct); return; }
                if (!await store.Update(id, row.Status, (x, _) => (x.Status, x.InvoiceReference) = (KsefSubmissionStatus.Sent, state.Reference), issuer, ct)) return;
                row = (await Load(id, ct))!;
            }
            switch (state.Code)
            {
                case 200 when state.KsefNumber is { Length: > 0 and <= 36 } number: await Accept(session, row, number, state.AcquiredAt, ct); break;
                case < 400:
                    // W toku: pierwsze minuty często, potem coraz rzadziej.
                    var waited = clock.GetUtcNow() - (row.StartedAtUtc ?? row.CreatedAtUtc);
                    await store.Update(id, row.Status, (x, now) => (x.StatusCode, x.StatusText, x.NextAttemptAtUtc) =
                        (state.Code, state.Text, now + (waited < TimeSpan.FromMinutes(5) ? TimeSpan.FromSeconds(20) : waited < TimeSpan.FromHours(1) ? RetryDelay : LongDelay)), issuer, ct);
                    break;
                // Ten sam numer jest już w KSeF: jeżeli to dokładnie ten plik, poprzednia wysyłka się udała.
                case 440: await Search(session, row, $"KSeF ma już fakturę o tym numerze{(state.OriginalKsefNumber is { } original ? $" ({original})" : "")}. Sprawdź ją w KSeF; drugi raz nie da się jej wysłać.", state.Code, ct); break;
                case >= 500: await Search(session, row, $"KSeF nie przetworzył faktury ({state.Code}: {state.Text}). Możesz wysłać ją ponownie.", state.Code, ct); break;
                default: await Finish(id, row.Status, KsefSubmissionStatus.Rejected, $"KSeF odrzucił fakturę ({state.Code}: {state.Text}).", ct, state.Code); break;
            }
        }

        // Rozstrzygnięcie po numerze faktury w KSeF: ten sam plik — przyjęta; inny — odrzucona; brak po upływie Grace — na pewno nie dotarła.
        private async Task Search(KsefSession session, KsefSubmission row, string missing, int? code, CancellationToken ct)
        {
            var started = row.StartedAtUtc ?? row.CreatedAtUtc;
            var found = await client.FindSales(session, row.InvoiceNumber ?? "", (code == 440 ? PolishTime.StartOfDay(KsefSending.Read(row.Content)?.IssueDate ?? PolishTime.Date(started)) : started) - TimeSpan.FromDays(1), ct);
            if (found.FirstOrDefault(x => x.Hash == row.ContentHash) is { } same) { await Accept(session, row, same.KsefNumber, same.AcquiredAt, ct); return; }
            if (code == 440) { await Finish(row.Id, row.Status, KsefSubmissionStatus.Rejected, missing, ct, code); return; }
            if (clock.GetUtcNow() - started < KsefSending.Grace)
            {
                await Defer(row.Id, row.Status, "Nie wiadomo jeszcze, czy KSeF przyjął fakturę — program to sprawdza. Nie wysyłaj jej inną drogą.", RetryDelay, ct);
                return;
            }
            await Finish(row.Id, row.Status, KsefSubmissionStatus.Failed, missing, ct, code);
        }

        private async Task Accept(KsefSession session, KsefSubmission row, string number, DateTimeOffset? acquired, CancellationToken ct)
        {
            var production = row.Environment == KsefEnvironments.Production;
            if (!await store.Update(row.Id, row.Status, (x, now) => (x.Status, x.StatusCode, x.StatusText, x.KsefNumber, x.AcquiredAtUtc, x.NextAttemptAtUtc) =
                    (KsefSubmissionStatus.Accepted, 200, null, number, acquired?.ToUniversalTime() ?? now, null), issuer, ct, addToInbox: production)) return;
            logger.LogInformation("KSeF submission {SubmissionId} of company {CompanyId} accepted ({Environment})", row.Id, registration.CompanyId, row.Environment);
            await Guard(row.Id, KsefSubmissionStatus.Accepted, () => Complete(session, row.Id, ct), ct);
        }

        // Po przyjęciu: numer KSeF w dokumencie (tylko produkcja) i UPO w bazie plików firmy.
        public async Task Complete(KsefSession session, int id, CancellationToken ct)
        {
            if (await Load(id, ct) is not { Status: KsefSubmissionStatus.Accepted } row) return;
            if (row.Environment == KsefEnvironments.Production && row.DocumentId is { } documentId) await Assign(row, documentId, ct);
            if (row.UpoSha256 is not null) return;
            if (row.SessionReference is not { } reference || row.InvoiceReference is not { } invoice) { await Defer(id, KsefSubmissionStatus.Accepted, null, KsefSending.UpoFor, ct); return; }
            var upo = await client.Upo(session, reference, invoice, ct);
            var year = (short)PolishTime.Date(row.AcquiredAtUtc ?? clock.GetUtcNow()).Year;
            var files = owner.FilesFactory?.Invoke(db, registration) ?? new CompanyFileStorage(db, owner.system, registration.CompanyId, clock);
            byte[] sha;
            try { sha = await files.Put(year, upo, $"UPO {row.KsefNumber}.xml", "application/xml", new(KsefSubmissions.ServiceActorId, issuer, KsefSubmissions.ServiceActorName), ct); }
            catch (Exception error) when (error is FileStorePendingException or FileStoreUnavailableException) { await DeferUpo(row, ct); return; }
            await store.Update(id, KsefSubmissionStatus.Accepted, (x, _) => (x.UpoYear, x.UpoSha256, x.NextAttemptAtUtc) = (year, sha, null), issuer, ct);
        }

        private async Task Assign(KsefSubmission row, int documentId, CancellationToken ct)
        {
            db.ChangeTracker.Clear();
            var invoice = await db.KsefInvoices.AsNoTracking().Where(x => x.KsefNumber == row.KsefNumber && x.Role == KsefRoles.Seller).Select(x => new { x.Id, x.DocumentId }).SingleOrDefaultAsync(ct);
            if (invoice is null || invoice.DocumentId is not null) return;
            var files = new CompanyFileStorage(db, owner.system, registration.CompanyId, clock);
            var writer = new DocumentWriter(db, registration.CompanyId, clock, await TaxRuleStore.Book(owner.system, ct), new ExchangeRateReader(owner.system),
                async token => new JpkVatFileService(db, files, clock, await JpkDefinitionStore.Book(owner.system, token)));
            string? problem = null;
            try { await writer.AssignKsef(documentId, invoice.Id, null, new(KsefSubmissions.ServiceActorId, issuer, KsefSubmissions.ServiceActorName, $"ksef-send-{row.Id}"), ct); }
            // Skutki wymagają zgody użytkownika (np. miesiąc z wysłanym JPK) — numer dopisze „Powiąż z dokumentami”.
            catch (DocumentConfirmationException) { problem = "Dopisanie numeru KSeF do dokumentu wymaga Twojej zgody"; }
            catch (VatEntryException error) { problem = error.Message.TrimEnd('.'); }
            db.ChangeTracker.Clear();
            await store.Update(row.Id, KsefSubmissionStatus.Accepted, (x, _) => x.StatusText = problem is null ? null
                : $"Faktura jest w KSeF, ale dokument nie ma jeszcze numeru: {problem}. Otwórz „Faktury z KSeF” i wybierz „Powiąż z dokumentami”.", issuer, ct);
        }
    }
}
