using System.Security.Cryptography;
using System.Text;
using Microsoft.Data.SqlClient;
using Microsoft.EntityFrameworkCore;
using Vatowiec.Core.Application;
using Vatowiec.Core.Domain;
using Vatowiec.Core.Infrastructure.ExchangeRates;
using Vatowiec.Core.Infrastructure.Integrations;
using Vatowiec.Core.Infrastructure.Persistence;
using Vatowiec.SharedContracts;

namespace Vatowiec.Operations;

// ADR-105: wysyłka SMS-ów o podatkach zleconych przez użytkownika i „Sprawdź połączenie”. Bez podwójnej wysyłki: skrót i czas zapytania zapisujemy przed
// pierwszą próbą, po zerwaniu powtarzamy tylko to samo zapytanie i najwyżej przez 3 minuty (serwis rozpoznaje je przez 5), a potem stan jest nieustalony —
// program sam go już nie wyśle. W logu tylko identyfikatory: bez klucza, numerów i treści.
public sealed class SmsNotificationService(SystemDbContext system, OperationsConnections connections, SmsFlyClient client, KsefTokenKeyStore keys, TimeProvider clock,
    IConfiguration configuration, ILogger<SmsNotificationService> logger)
{
    private const string UnknownText = "Nie wiadomo, czy SMS wyszedł, bo SMS-fly nie potwierdził wysyłki. Zanim wyślesz go ponownie, sprawdź go w koncie SMS-fly.";

    public Func<CompanyDatabaseRegistration, CompanyDbContext>? CompanyFactory { get; init; }
    public TimeSpan Interval => TimeSpan.FromSeconds(Math.Clamp(configuration.GetValue("Sms:Seconds", 10), 5, 300));

    public async Task<int> Run(CancellationToken ct)
    {
        var config = await system.SmsConfigurations.AsNoTracking().SingleOrDefaultAsync(ct);
        // Instalacja, w której nigdy nie podano klucza, nie ma czego wysyłać ani kończyć.
        if (config?.KeySavedAtUtc is null) return 0;
        var issuer = await system.InstallationIdentities.AsNoTracking().Select(x => x.Id).SingleOrDefaultAsync(ct);
        if (issuer == Guid.Empty) return 0;
        var key = Key(config, out var problem);
        await CheckGateway(key, problem, config.SenderName, ct);
        var handled = 0;
        foreach (var companyId in await system.Companies.AsNoTracking().Where(x => x.IsActive).OrderBy(x => x.Id).Select(x => x.Id).ToArrayAsync(ct))
        {
            var registration = await system.CompanyDatabases.AsNoTracking().SingleOrDefaultAsync(x => x.CompanyId == companyId, ct);
            if (registration is null) continue;
            try { handled += await RunCompany(registration, key, problem, issuer, ct); }
            catch (OperationCanceledException) when (ct.IsCancellationRequested) { throw; }
            catch (Exception error)
            {
                logger.Log(WorkerGuard.IsExpected(error) || error is InvalidOperationException ? LogLevel.Warning : LogLevel.Error,
                    "SMS notifications for company {CompanyId} unavailable ({ErrorType} at {Location})", companyId, WorkerGuard.Describe(error), WorkerGuard.Location(error));
                system.ChangeTracker.Clear();
            }
        }
        return handled;
    }

    private string? Key(SmsConfiguration config, out string? problem)
    {
        problem = null;
        if (config.ProtectedApiKey is not { } sealedKey) { problem = "W programie nie ma klucza API SMS-fly."; return null; }
        try
        {
            var plain = keys.UnsealLarge(sealedKey);
            try { return Encoding.UTF8.GetString(plain); }
            finally { CryptographicOperations.ZeroMemory(plain); }
        }
        catch (CryptographicException) { problem = "Zapisany klucz API SMS-fly jest nieczytelny. Administrator musi wpisać go ponownie."; return null; }
    }

    // „Sprawdź połączenie” na żądanie i raz na dobę — saldo i cena w podglądzie nie mogą być bardzo stare.
    private async Task CheckGateway(string? key, string? problem, string? sender, CancellationToken ct)
    {
        var now = clock.GetUtcNow();
        var state = await system.SmsGatewayStates.AsNoTracking().SingleOrDefaultAsync(ct);
        if (state is null) return;
        var requested = state.RequestedAtUtc is { } wanted && (state.CheckedAtUtc is not { } done || wanted > done);
        if (!requested && (key is null || state.CheckedAtUtc is { } last && now - last < TimeSpan.FromDays(1))) return;
        var result = key is null ? new SmsAvailability(SmsReadiness.NotPermitted, problem) : await new SmsFlyProvider(client, key, sender ?? "").CheckAsync(ct);
        // Czas z początku zapytania i nie wcześniejszy niż zlecenie: zlecenie złożone w trakcie poczeka na następny obieg.
        var at = state.RequestedAtUtc > now ? state.RequestedAtUtc : now;
        var names = result.Senders is null ? null : string.Join('\n', result.Senders);
        await system.SmsGatewayStates.ExecuteUpdateAsync(u => u.SetProperty(x => x.CheckedAtUtc, at).SetProperty(x => x.Problem, result.Problem).SetProperty(x => x.Balance, result.Balance)
            .SetProperty(x => x.SenderNames, names).SetProperty(x => x.PartPrice, x => result.PartPrice ?? x.PartPrice), ct);
        logger.LogInformation("SMS gateway check: {Readiness}", result.Readiness);
    }

    public async Task<int> RunCompany(CompanyDatabaseRegistration registration, string? key, string? problem, Guid issuer, CancellationToken ct)
    {
        await using var db = CompanyFactory?.Invoke(registration) ?? CompanyDatabaseContextFactory.For(connections.Company(registration), registration.CompanyId);
        var now = clock.GetUtcNow();
        var due = await db.TaxNotifications.AsNoTracking().Where(x => (x.Status == SmsStatuses.Queued || x.Status == SmsStatuses.Sending) && (x.NextAttemptAtUtc == null || x.NextAttemptAtUtc <= now) ||
            (x.Status == SmsStatuses.Accepted || x.Status == SmsStatuses.Sent) && x.NextAttemptAtUtc <= now).OrderBy(x => x.Id).Take(200).ToListAsync(ct);
        if (due.Count == 0) return 0;
        var enabled = await db.SmsSettings.AsNoTracking().AnyAsync(x => x.IsEnabled, ct);
        foreach (var row in due)
        {
            now = clock.GetUtcNow(); // każda wiadomość może czekać na odpowiedź do 30 s, a czas powtarzania jest krótki
            Task<bool> Update(string expected, Action<TaxNotification, DateTimeOffset> change) => TaxNotificationService.Update(db, clock, row.Id, expected, change, issuer, ct);
            Task<bool> Finish(string status, string? text, string? code = null) => Update(row.Status, (x, at) =>
                (x.Status, x.StatusText, x.StatusCode, x.StatusAtUtc, x.NextAttemptAtUtc) = (status, text, code ?? x.StatusCode, at, null));

            if (row.Status == SmsStatuses.Queued)
            {
                if (!enabled) await Finish(SmsStatuses.NotSent, "Przed wysłaniem wyłączono SMS-y w ustawieniach firmy.");
                else if (key is null) await Finish(SmsStatuses.NotSent, problem);
                // Chwili z przeszłości serwis nie odrzuca, tylko wysyła od razu. Spóźnionego SMS-a (brak internetu, wyłączony komputer) program więc nie przekazuje.
                else if (row.ScheduledAtUtc is { } start && start <= now)
                    await Finish(SmsStatuses.NotSent, $"Nie udało się przekazać SMS-a do SMS-fly przed zaplanowaną chwilą ({PolishTime.Local(start):dd.MM.yyyy HH:mm}). Program nie wysyła spóźnionych SMS-ów — sprawdź kwotę i termin, a potem wyślij go ponownie.");
                else if (row.ScheduledAtUtc is null && now - row.CreatedAtUtc > SmsSending.QueueFor) await Finish(SmsStatuses.NotSent, "Przez godzinę nie udało się rozpocząć wysyłki. Sprawdź internet na serwerze i usługę VATowiec Operations, a potem wyślij SMS ponownie.");
                else await Send(row, new SmsFlyProvider(client, key, row.SenderName), Update);
            }
            else if (row.Status == SmsStatuses.Sending)
            {
                // Zapytanie mogło dotrzeć: powtórzyć wolno tylko to samo i tylko, dopóki serwis je rozpozna — a zaplanowane tylko przed jego chwilą.
                var provider = key is null ? null : new SmsFlyProvider(client, key, row.SenderName);
                if (provider is null || row.FirstAttemptAtUtc is not { } first || now - first > SmsSending.RepeatFor || now < first || row.ScheduledAtUtc <= now ||
                    row.RequestHash is not { } hash || !hash.AsSpan().SequenceEqual(provider.RequestHash(new(row.PhoneNumber, row.Text, row.ScheduledAtUtc))))
                    await Finish(SmsStatuses.Unknown, UnknownText);
                else await Send(row, provider, Update);
            }
            else if (key is null) await Update(row.Status, (x, at) => x.NextAttemptAtUtc = at + TimeSpan.FromMinutes(30));
            else await Follow(row, new SmsFlyProvider(client, key, row.SenderName), Update);
        }
        return due.Count;

        async Task Send(TaxNotification row, SmsFlyProvider provider, Func<string, Action<TaxNotification, DateTimeOffset>, Task<bool>> update)
        {
            var message = new SmsMessage(row.PhoneNumber, row.Text, row.ScheduledAtUtc);
            var first = row.Status == SmsStatuses.Queued;
            if (!await update(row.Status, (x, at) =>
                {
                    if (first) (x.Status, x.RequestHash, x.FirstAttemptAtUtc) = (SmsStatuses.Sending, provider.RequestHash(message), at);
                    (x.LastAttemptAtUtc, x.NextAttemptAtUtc) = (at, null);
                })) return;
            var result = await provider.SendAsync(message, ct);
            logger.LogInformation("SMS {NotificationId} of company {CompanyId}: {State} ({Code})", row.Id, registration.CompanyId, result.State, result.ErrorCode ?? "none");
            try { await update(SmsStatuses.Sending, (x, at) => Apply(x, at, result, first)); }
            catch (DbUpdateException error) when (error.InnerException is SqlException { Number: 2601 or 2627 })
            {
                // Numer, który ma już inna wiadomość: to odpowiedź na tamtą, nie potwierdzenie tej.
                logger.LogWarning("SMS {NotificationId} of company {CompanyId}: message identifier already used", row.Id, registration.CompanyId);
                await update(SmsStatuses.Sending, (x, at) => Unknown(x, at, null));
            }
        }

        async Task Follow(TaxNotification row, SmsFlyProvider provider, Func<string, Action<TaxNotification, DateTimeOffset>, Task<bool>> update)
        {
            var result = await provider.GetStatusAsync(row.ProviderMessageId!, ct);
            await update(row.Status, (x, at) =>
            {
                if (result.Code is { } code)
                {
                    var status = result.State is { } state ? Status(state) : x.Status;
                    if (status != x.Status) x.StatusAtUtc = result.At ?? at;
                    (x.Status, x.StatusCode, x.StatusText) = (status, code, SmsFlyCodes.Describe(code));
                }
                else if (result.ErrorCode == SmsFlyCodes.UnknownMessage)
                {
                    (x.StatusText, x.NextAttemptAtUtc) = (SmsFlyCodes.Describe(result.ErrorCode), null);
                    return;
                }
                Schedule(x, at);
            });
        }
    }

    private static void Apply(TaxNotification x, DateTimeOffset at, SmsSendResult result, bool first)
    {
        switch (result.State)
        {
            // Połączenia nie było, więc SMS na pewno nie wyszedł — chyba że wcześniejsza próba mogła dotrzeć.
            case SmsSendState.NotSent when first:
                (x.Status, x.RequestHash, x.FirstAttemptAtUtc, x.LastAttemptAtUtc) = (SmsStatuses.Queued, null, null, null);
                (x.StatusText, x.NextAttemptAtUtc) = ("Serwer nie ma połączenia z SMS-fly. Program spróbuje ponownie.", at + SmsSending.OfflineDelay);
                break;
            case SmsSendState.NotSent or SmsSendState.Unknown:
                if (at + SmsSending.RepeatDelay - x.FirstAttemptAtUtc > SmsSending.RepeatFor) Unknown(x, at, result.ErrorCode);
                else (x.StatusText, x.NextAttemptAtUtc) = ("SMS-fly nie potwierdził wysyłki. Program sprawdza to ponownie.", at + SmsSending.RepeatDelay);
                break;
            case SmsSendState.Rejected:
                (x.Status, x.StatusCode, x.StatusText, x.StatusAtUtc, x.NextAttemptAtUtc) = (SmsStatuses.NotSent, result.ErrorCode, SmsFlyCodes.Describe(result.ErrorCode) + (result.ErrorCode == SmsFlyCodes.InsufficientFunds
                    ? " Doładuj je i wyślij SMS ponownie najwcześniej po 5 minutach." : ""), at, null);
                break;
            default:
                (x.Status, x.StatusCode, x.StatusText, x.StatusAtUtc) = (Status(result.State), result.ErrorCode, SmsFlyCodes.Describe(result.ErrorCode), at);
                (x.ProviderMessageId, x.Cost, x.AcceptedAtUtc) = (result.ProviderMessageId, result.Cost, at);
                Schedule(x, at);
                break;
        }
    }

    private static void Unknown(TaxNotification x, DateTimeOffset at, string? code) =>
        (x.Status, x.StatusCode, x.StatusText, x.StatusAtUtc, x.NextAttemptAtUtc) = (SmsStatuses.Unknown, code, UnknownText, at, null);

    private static string Status(SmsSendState state) => state switch
    {
        SmsSendState.Sent => SmsStatuses.Sent,
        SmsSendState.Delivered => SmsStatuses.Delivered,
        SmsSendState.Failed => SmsStatuses.Undelivered,
        _ => SmsStatuses.Accepted
    };

    private static void Schedule(TaxNotification x, DateTimeOffset at)
    {
        x.NextAttemptAtUtc = x.Status is SmsStatuses.Accepted or SmsStatuses.Sent ? SmsSending.NextCheck(x.AcceptedAtUtc ?? at, at, x.ScheduledAtUtc) : null;
        if (x.NextAttemptAtUtc is null && x.Status is SmsStatuses.Accepted or SmsStatuses.Sent) x.StatusText = "Przez dwie doby SMS-fly nie potwierdził doręczenia.";
    }
}
