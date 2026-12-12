using System.Collections.Concurrent;
using System.Text.Json;
using System.Threading.Channels;
using Microsoft.EntityFrameworkCore;
using Vatowiec.Api.Endpoints;
using Vatowiec.Core.Domain;
using Vatowiec.Core.Infrastructure.Contractors;
using Vatowiec.Core.Infrastructure.Imports;
using Vatowiec.Core.Infrastructure.Persistence;
using Vatowiec.Core.Infrastructure.Registries;
using Vatowiec.SharedContracts;

namespace Vatowiec.Api.Hosting;

// ADR-051 pkt 3.6: uzupełnianie adresu rejestrowego z GUS dla kontrahentów założonych przez
// import. Jedno zapytanie na raz; tempo wyznacza wspólna bramka RegistryThrottle (co najmniej
// 2 s między zapytaniami, dzienny limit). Stan pracy jest w bazie (GusStatus), a ta kolejka
// zna tylko bieżące zadania — po restarcie API użytkownik wznawia uzupełnianie z ekranu importu.
public sealed record VatRegisterGusJob(Guid CompanyId, int ImportId, Guid ActorId, Guid IssuerId, string ActorName);

public sealed class VatRegisterGusQueue : IVatRegisterGusState
{
    private readonly Channel<VatRegisterGusJob> channel = Channel.CreateUnbounded<VatRegisterGusJob>();
    private readonly ConcurrentDictionary<(Guid, int), byte> running = new();
    private readonly ConcurrentDictionary<(Guid, int), string> stopped = new();

    public bool Enqueue(VatRegisterGusJob job)
    {
        if (!running.TryAdd((job.CompanyId, job.ImportId), 0)) return false;
        stopped.TryRemove((job.CompanyId, job.ImportId), out _);
        return channel.Writer.TryWrite(job);
    }

    public bool IsRunning(Guid companyId, int importId) => running.ContainsKey((companyId, importId));
    public string? StopReason(Guid companyId, int importId) => stopped.TryGetValue((companyId, importId), out var reason) ? reason : null;
    internal ChannelReader<VatRegisterGusJob> Reader => channel.Reader;

    internal void Finish(VatRegisterGusJob job, string? reason)
    {
        if (reason is not null) stopped[(job.CompanyId, job.ImportId)] = reason;
        running.TryRemove((job.CompanyId, job.ImportId), out _);
    }
}

public sealed class VatRegisterGusWorker(VatRegisterGusQueue queue, IServiceScopeFactory scopes, IWebHostEnvironment env,
    TimeProvider clock, ILogger<VatRegisterGusWorker> logger) : BackgroundService
{
    public static readonly TimeSpan RetryDelay = TimeSpan.FromMilliseconds(2500);
    private const int MaxThrottleRetries = 40;
    private static readonly JsonSerializerOptions Json = new(JsonSerializerDefaults.Web);
    private const CompanyPermission Required = CompanyPermission.ViewContractors | CompanyPermission.EditContractors |
        CompanyPermission.VerifyRegistries | CompanyPermission.ViewDocuments | CompanyPermission.EditDocuments;

    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        try
        {
            await foreach (var job in queue.Reader.ReadAllAsync(stoppingToken))
            {
                string? reason;
                try { reason = await Run(job, stoppingToken); }
                catch (OperationCanceledException) when (stoppingToken.IsCancellationRequested) { queue.Finish(job, null); throw; }
                catch (Exception error) when (error is not OperationCanceledException)
                {
                    logger.LogWarning("GUS enrichment stopped ({ErrorType})", error.GetType().Name);
                    reason = "Uzupełnianie z GUS przerwane z powodu błędu. Można je wznowić.";
                }
                queue.Finish(job, reason);
            }
        }
        catch (OperationCanceledException) when (stoppingToken.IsCancellationRequested) { }
    }

    private async Task<string?> Run(VatRegisterGusJob job, CancellationToken ct)
    {
        var throttled = 0;
        while (!ct.IsCancellationRequested)
        {
            await using var scope = scopes.CreateAsyncScope();
            var resolver = scope.ServiceProvider.GetRequiredService<CompanyDatabaseResolver>();
            var adapters = scope.ServiceProvider.GetRequiredService<IRegistryAdapters>();
            if (adapters.EnvironmentFor("Gus") != "Production")
                return "GUS nie jest ustawiony na środowisko produkcyjne; dane testowe nie trafiają do kartoteki.";
            AuthorizedCompanyDatabase access;
            try { access = await resolver.Resolve(job.ActorId, job.CompanyId, Required, env.IsDevelopment(), ct); }
            catch (CompanyResolutionException)
            { return "Osoba, która zleciła import, nie ma już dostępu do firmy albo praw do uzupełniania danych."; }
            await using (access)
            {
                var db = access.Context;
                var next = await db.VatRegisterImportContractors.Where(x => x.ImportId == job.ImportId && x.GusStatus == VatRegisterGusStatus.Pending)
                    .OrderBy(x => x.Id).FirstOrDefaultAsync(ct);
                if (next is null) return null;
                var contractor = await db.Contractors.AsNoTracking().SingleAsync(x => x.Id == next.ContractorId, ct);
                if (contractor.CountryCode != "PL" || contractor.TaxId is not { Length: 10 } nip || !nip.All(char.IsAsciiDigit))
                {
                    next.GusStatus = VatRegisterGusStatus.Skipped; next.CheckedAtUtc = clock.GetUtcNow();
                    await db.SaveChangesAsync(ct);
                    continue;
                }
                var started = clock.GetUtcNow();
                var reply = await adapters.Execute("Gus", nip, null, null, DateOnly.FromDateTime(started.UtcDateTime), ct);
                if (!reply.Executed && reply.ErrorCode == "local_limit")
                {
                    // Bramka odmawia także przy dziennym limicie; po wielu próbach przerywamy.
                    if (++throttled > MaxThrottleRetries) return "Osiągnięto limit zapytań do GUS. Wznów uzupełnianie później.";
                    await Task.Delay(RetryDelay, clock, ct);
                    continue;
                }
                throttled = 0;
                if (!reply.Executed && reply.ServiceStatus == "NotConfigured") return reply.Message;
                var threshold = await VatRegisterGusApply.Threshold(scope.ServiceProvider.GetRequiredService<SystemDbContext>(), ct);
                await Apply(db, job, next, contractor.Id, reply, started, threshold, ct);
            }
        }
        return null;
    }

    private async Task Apply(CompanyDbContext db, VatRegisterGusJob job, VatRegisterImportContractor next, int contractorId,
        RegistryReply reply, DateTimeOffset started, int threshold, CancellationToken ct)
    {
        var now = clock.GetUtcNow();
        await using var transaction = await db.Database.BeginTransactionAsync(ct);
        var row = await db.Contractors.SingleAsync(x => x.Id == contractorId, ct);
        // Kilka podmiotów: porównanie nazwy z kartoteki z nazwami z GUS (ADR-051).
        if (reply.Data.Candidates is { Length: > 0 }) reply = reply with { Data = NameSimilarity.Rank(reply.Data, row.Name, threshold) };
        db.ExternalVerifications.Add(new ExternalVerification(Guid.NewGuid(), row.Id, null, "GUS", "Gus", reply.Environment, row.TaxId, null, null,
            null, started, now, reply.Outcome, reply.ServiceStatus, reply.ErrorCode, reply.Message, reply.Reference,
            JsonSerializer.Serialize(reply.Data, Json), reply.AdapterVersion, "registry-input-v1/pl-nip-nrb/vat-import", reply.Executed,
            job.ActorId, job.IssuerId, job.ActorName, IdentifierChecks.Hash($"{job.CompanyId}|{job.ImportId}|{row.Id}|{Guid.NewGuid()}")));
        var data = reply is { Outcome: "Information", ServiceStatus: "Completed" } ? reply.Data : NameSimilarity.Suggested(reply.Data)?.Data();
        if (data is not null)
        {
            await VatRegisterGusApply.Apply(db, row, data, job.ActorId, job.IssuerId, job.ActorName, $"vat-import-{job.ImportId}-gus", now, ct);
            next.GusStatus = VatRegisterGusStatus.Done;
        }
        else next.GusStatus = reply.Data.Candidates is { Length: > 0 } ? VatRegisterGusStatus.Choice
            : reply.Outcome == "Negative" ? VatRegisterGusStatus.NotFound : VatRegisterGusStatus.Failed;
        next.CheckedAtUtc = now;
        await db.SaveChangesAsync(ct);
        await transaction.CommitAsync(ct);
    }
}

// ADR-051: przeniesienie danych z GUS do kontrahenta założonego przez import — nazwa, REGON
// (gdy pusty) i adres rejestrowy (gdy go nie ma), z historią zmian. Wspólne dla usługi w tle
// i wyboru podmiotu przez użytkownika.
public static class VatRegisterGusApply
{
    public static async Task<int> Threshold(SystemDbContext system, CancellationToken ct) =>
        await system.GusConfigurations.AsNoTracking().Select(x => (int?)x.NameMatchThreshold).SingleOrDefaultAsync(ct) ?? GusConfiguration.DefaultNameMatchThreshold;

    public static async Task Apply(CompanyDbContext db, Contractor row, RegistryData data, Guid actor, Guid issuer, string actorName,
        string correlation, DateTimeOffset now, CancellationToken ct)
    {
        var before = VatRegisterImporter.ContractorSnapshot(row);
        if (!string.IsNullOrWhiteSpace(data.Name)) row.Rename(Clip(data.Name, ContractorName.MaxLength)!);
        if (row.Regon is null && !string.IsNullOrWhiteSpace(data.Regon)) row.SetStandardIdentifiers(data.Regon.Trim(), row.Krs, row.Bdo, row.Pesel);
        var after = VatRegisterImporter.ContractorSnapshot(row);
        if (before != after)
            db.ContractorChanges.Add(new ContractorChange(row.Id, actor, issuer, actorName, now, correlation, before, after, snapshotVersion: Vatowiec.Core.Infrastructure.Contractors.ContractorSnapshots.Version));
        if (!await db.ContractorAddresses.AnyAsync(x => x.ContractorId == row.Id && x.AddressTypeId == VatRegisterImporter.RegisteredAddressType, ct)
            && (data.City ?? data.Street ?? data.PostalCode) is not null)
        {
            var address = new ContractorAddress(row.Id, VatRegisterImporter.RegisteredAddressType)
            {
                Street = Clip(data.Street, 200),
                BuildingNo = Clip(data.BuildingNo, 20),
                ApartmentNo = Clip(data.ApartmentNo, 20),
                PostalCode = Clip(data.PostalCode, 20),
                City = Clip(data.City, 150),
                CountryCode = "PL",
                IsDefault = true
            };
            db.ContractorAddresses.Add(address);
            await db.SaveChangesAsync(ct);
            db.ContractorChanges.Add(new ContractorChange(row.Id, actor, issuer, actorName, now, correlation, null,
                ContractorDetailMapping.Snapshot(address), "ContractorAddress", address.Id));
        }
    }

    private static string? Clip(string? value, int length) => string.IsNullOrWhiteSpace(value) ? null : value.Trim()[..Math.Min(value.Trim().Length, length)];
}
