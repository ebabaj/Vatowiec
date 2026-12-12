using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using Microsoft.AspNetCore.DataProtection;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Identity;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using Microsoft.Extensions.Logging;
using Vatowiec.Core.Infrastructure.Identity;
using Vatowiec.Core.Infrastructure.Integrations;
using Vatowiec.Core.Infrastructure.Persistence;
using Vatowiec.SharedContracts;

namespace Vatowiec.Tests;

// ADR-068: kopia Latarni KSeF w Vatowiec_System (atrapa klienta MF, bez sieci), odpowiedź API i żądanie bierne
// (odpytywanie nie przedłuża sesji). Wszystko w transakcji wycofywanej na końcu.
[Collection("LocalSql")]
[Trait("Category", "SqlIntegration")]
public sealed class KsefLighthouseSqlTests
{
    private static readonly JsonSerializerOptions Web = new(JsonSerializerDefaults.Web);

    private sealed class FakeClient : IKsefLighthouseClient
    {
        public Queue<Func<KsefLighthouseFeed>> Replies { get; } = new();
        public List<string> Environments { get; } = [];
        public Task<KsefLighthouseFeed> Fetch(string environment, CancellationToken ct)
        {
            Environments.Add(environment);
            return Task.FromResult(Replies.Dequeue()());
        }
    }

    private sealed class Clock(DateTimeOffset now) : TimeProvider
    {
        public DateTimeOffset Now { get; set; } = now;
        public override DateTimeOffset GetUtcNow() => Now;
    }

    private static KsefLighthouseMessageResponse Message(string id, int eventId, string type, DateTimeOffset start, DateTimeOffset? end, int version = 1) =>
        new(id, eventId, type == KsefLighthouseCodes.MaintenanceAnnouncement ? KsefLighthouseCodes.Maintenance : KsefLighthouseCodes.Failure, type,
            "Tytuł " + id, "Treść " + id, start, end, start.AddHours(-1), version);

    [PreservedVatSqlFact]
    public async Task SyncStoresUpdatesAndRemovesMessages_ApiReadsThemWithoutExtendingSession()
    {
        await using var central = await PreservedSystemTransaction.Open();
        var configuration = new ConfigurationBuilder().AddInMemoryCollection(new Dictionary<string, string?>
        { ["KsefLighthouse:Environment"] = KsefLighthouseEnvironments.Test, ["KsefLighthouse:Minutes"] = "5" }).Build();
        var clock = new Clock(new DateTimeOffset(2026, 12, 7, 12, 0, 0, TimeSpan.Zero));
        var client = new FakeClient();
        var plan = Message("FIX/NI/1", 900_001, KsefLighthouseCodes.MaintenanceAnnouncement, clock.Now.AddDays(1), clock.Now.AddDays(1).AddHours(4));
        var failure = Message("FIX/AWR/1", 900_002, KsefLighthouseCodes.FailureStart, clock.Now.AddHours(-1), null);
        client.Replies.Enqueue(() => new(KsefLighthouseCodes.Failure, [plan, failure]));
        await using (var db = central.Context())
            Assert.True(await new KsefLighthouseSyncService(db, client, clock, configuration).RunIfDue(default));
        await using (var db = central.Context())
        {
            var read = await KsefLighthouseSyncService.Read(db, default);
            Assert.Equal(KsefLighthouseCodes.Failure, read.Status);
            Assert.Equal(clock.Now, read.CheckedAtUtc);
            Assert.Equal(["FIX/AWR/1", "FIX/NI/1"], read.Messages.Select(x => x.Id).Order(StringComparer.Ordinal));
            // Przed upływem odstępu — bez odpytywania MF.
            Assert.False(await new KsefLighthouseSyncService(db, client, clock, configuration).RunIfDue(default));
        }

        // Nowa wersja zapowiedzi, koniec awarii, awaria wycofana z Latarni.
        clock.Now = clock.Now.AddMinutes(6);
        var moved = plan with { End = plan.End!.Value.AddHours(2), Version = 2 };
        var ended = Message("FIX/AWR/2", 900_002, KsefLighthouseCodes.FailureEnd, failure.Start, clock.Now);
        client.Replies.Enqueue(() => new(KsefLighthouseCodes.Available, [moved, ended]));
        await using (var db = central.Context())
            Assert.True(await new KsefLighthouseSyncService(db, client, clock, configuration).RunIfDue(default));
        await using (var db = central.Context())
        {
            var rows = await db.KsefLighthouseMessages.AsNoTracking().OrderBy(x => x.MessageId).ToArrayAsync();
            Assert.Equal(["FIX/AWR/2", "FIX/NI/1"], rows.Select(x => x.MessageId));
            Assert.Equal(2, rows[1].Version); Assert.Equal(moved.End, rows[1].EndUtc);
        }

        // Awaria MF: poprzednia kopia zostaje, błąd zapisany bez treści odpowiedzi.
        clock.Now = clock.Now.AddMinutes(6);
        client.Replies.Enqueue(() => throw new KsefLighthouseException("Latarnia KSeF: HTTP 503."));
        await using (var db = central.Context())
            Assert.True(await new KsefLighthouseSyncService(db, client, clock, configuration).RunIfDue(default));
        await using (var db = central.Context())
        {
            var state = await db.KsefLighthouseSyncs.AsNoTracking().SingleAsync();
            Assert.Equal("Latarnia KSeF: HTTP 503.", state.ErrorText);
            Assert.Equal(clock.Now.AddMinutes(-6), state.LastSuccessUtc);
            Assert.Equal(2, await db.KsefLighthouseMessages.CountAsync());
        }
        Assert.All(client.Environments, x => Assert.Equal(KsefLighthouseEnvironments.Test, x));

        // API: każdy zalogowany; żądanie bierne nie przesuwa terminu sesji, zwykłe — przesuwa.
        using var app = new WebApplicationFactory<Program>().WithWebHostBuilder(builder =>
        {
            builder.UseEnvironment("Development"); builder.ConfigureLogging(log => log.ClearProviders());
            builder.ConfigureServices(services =>
            {
                services.RemoveAll<SystemDbContext>(); services.AddScoped(_ => central.Context());
                services.AddDataProtection().UseEphemeralDataProtectionProvider();
                services.AddScoped(_ => ProductionRegistryTests.Settings("Mock"));
            });
        });
        using var scope = app.Services.CreateScope();
        var users = scope.ServiceProvider.GetRequiredService<UserManager<ApplicationUser>>();
        var password = "Fixture!a1-" + Guid.NewGuid().ToString("N");
        var user = new ApplicationUser { Id = Guid.NewGuid(), UserName = "fixture-lighthouse-" + Guid.NewGuid().ToString("N") };
        Assert.True((await users.CreateAsync(user, password)).Succeeded);
        using var http = app.CreateClient(new() { BaseAddress = new("https://localhost"), AllowAutoRedirect = false });
        Assert.Equal(HttpStatusCode.Unauthorized, (await http.GetAsync("/api/v1/ksef-lighthouse")).StatusCode);
        await GusConfigurationSqlTests.Login(http, user.UserName!, password);
        var soon = DateTimeOffset.UtcNow.AddMinutes(3);
        await using (var db = central.Context())
            Assert.Equal(1, await db.UserSessions.Where(x => x.UserId == user.Id).ExecuteUpdateAsync(u => u.SetProperty(x => x.ExpiresAtUtc, soon)));
        var response = (await http.GetFromJsonAsync<KsefLighthouseResponse>("/api/v1/ksef-lighthouse", Web))!;
        Assert.Equal(["FIX/AWR/2", "FIX/NI/1"], response.Messages.Select(x => x.Id).Order(StringComparer.Ordinal));
        await using (var db = central.Context())
            Assert.Equal(soon, await db.UserSessions.Where(x => x.UserId == user.Id).Select(x => x.ExpiresAtUtc).SingleAsync(), TimeSpan.FromMilliseconds(5));
        Assert.Equal(HttpStatusCode.OK, (await http.GetAsync("/api/v1/tax-offices")).StatusCode);
        await using (var db = central.Context())
            Assert.True(await db.UserSessions.Where(x => x.UserId == user.Id).Select(x => x.ExpiresAtUtc).SingleAsync() > soon.AddMinutes(10));
    }

    // Stabilizacja 2 (przegląd §5.1 A12, scenariusz 16): awaria zapisu po usunięciu komunikatów (zmiana środowiska
    // i błędny komunikat odrzucony przez CHECK) — poprzedni komplet komunikatów zostaje, następny obieg go zastępuje.
    [PreservedVatSqlFact]
    public async Task FailureDuringReplacementKeepsLastGoodMessages()
    {
        await using var central = await PreservedSystemTransaction.Open();
        var settings = new Dictionary<string, string?> { ["KsefLighthouse:Environment"] = KsefLighthouseEnvironments.Test, ["KsefLighthouse:Minutes"] = "5" };
        var configuration = new ConfigurationBuilder().AddInMemoryCollection(settings).Build();
        var clock = new Clock(new DateTimeOffset(2026, 12, 12, 12, 0, 0, TimeSpan.Zero));
        var client = new FakeClient();
        var plan = Message("FIX/NI/9", 900_009, KsefLighthouseCodes.MaintenanceAnnouncement, clock.Now.AddDays(1), clock.Now.AddDays(1).AddHours(4));
        client.Replies.Enqueue(() => new(KsefLighthouseCodes.Available, [plan]));
        await using (var db = central.Context())
        {
            // Stan zastany w bazie developerskiej usuwamy w transakcji testu (wycofywanej na końcu).
            await db.KsefLighthouseMessages.ExecuteDeleteAsync();
            await db.KsefLighthouseSyncs.ExecuteDeleteAsync();
            Assert.True(await new KsefLighthouseSyncService(db, client, clock, configuration).RunIfDue(default));
        }

        clock.Now = clock.Now.AddMinutes(6);
        var production = new ConfigurationBuilder().AddInMemoryCollection(new Dictionary<string, string?>(settings) { ["KsefLighthouse:Environment"] = KsefLighthouseEnvironments.Production }).Build();
        var broken = Message("FIX/AWR/9", 900_010, KsefLighthouseCodes.FailureStart, clock.Now, null) with { Category = "BLEDNA" };
        client.Replies.Enqueue(() => new(KsefLighthouseCodes.Failure, [broken]));
        await using (var db = central.Context())
            await Assert.ThrowsAnyAsync<DbUpdateException>(() => new KsefLighthouseSyncService(db, client, clock, production).RunIfDue(default));
        await using (var db = central.Context())
        {
            var read = await KsefLighthouseSyncService.Read(db, default);
            Assert.Equal(["FIX/NI/9"], read.Messages.Select(x => x.Id));
            Assert.Equal(KsefLighthouseCodes.Available, read.Status);
            var state = await db.KsefLighthouseSyncs.AsNoTracking().SingleAsync();
            Assert.Equal((KsefLighthouseEnvironments.Test, clock.Now), (state.Environment, state.LastAttemptUtc)); // próba zapisana — bez ciasnej pętli
        }

        // Następny obieg (już poprawny komunikat) zastępuje kopię komunikatami nowego środowiska.
        clock.Now = clock.Now.AddMinutes(6);
        client.Replies.Enqueue(() => new(KsefLighthouseCodes.Failure, [broken with { Category = KsefLighthouseCodes.Failure }]));
        await using (var db = central.Context())
            Assert.True(await new KsefLighthouseSyncService(db, client, clock, production).RunIfDue(default));
        await using (var db = central.Context())
            Assert.Equal(["FIX/AWR/9"], (await KsefLighthouseSyncService.Read(db, default)).Messages.Select(x => x.Id));
    }
}
