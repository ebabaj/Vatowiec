using System.Collections.Concurrent;
using System.Security.Cryptography;
using System.Threading.Channels;
using System.Xml.Linq;
using Microsoft.EntityFrameworkCore;
using Vatowiec.Core.Infrastructure;
using Vatowiec.Api.Endpoints;
using Vatowiec.Core.Application;
using Vatowiec.Core.Domain;
using Vatowiec.Core.Infrastructure.Integrations;
using Vatowiec.Core.Infrastructure.Imports;
using Vatowiec.Core.Infrastructure.Persistence;

namespace Vatowiec.Api.Hosting;

// ADR-053: pobieranie miesiąca z FakturaXL w tle — listy przychodów (według daty wystawienia)
// i kosztów (według daty wpływu), potem odczyt każdego dokumentu z zachowaniem limitów producenta
// (około sekundy na dokument). Wynik trafia do poczekalni zadania; zapis robi użytkownik po podglądzie.
public sealed record FakturaXlFetchJob(Guid CompanyId, Guid FetchId, Guid ActorId);

public sealed class FakturaXlFetchQueue
{
    private readonly Channel<FakturaXlFetchJob> channel = Channel.CreateUnbounded<FakturaXlFetchJob>();
    private readonly ConcurrentDictionary<Guid, byte> running = new();
    public bool Enqueue(FakturaXlFetchJob job) => running.TryAdd(job.FetchId, 0) && channel.Writer.TryWrite(job);
    public bool IsRunning(Guid fetchId) => running.ContainsKey(fetchId);
    public IReadOnlyCollection<Guid> Running => [.. running.Keys];
    internal ChannelReader<FakturaXlFetchJob> Reader => channel.Reader;
    internal void Finish(Guid fetchId) => running.TryRemove(fetchId, out _);
}

public sealed class FakturaXlFetchWorker(FakturaXlFetchQueue queue, IServiceScopeFactory scopes, IWebHostEnvironment env,
    ILogger<FakturaXlFetchWorker> logger) : BackgroundService
{
    public const CompanyPermission Required = CompanyPermission.ViewDocuments | CompanyPermission.EditDocuments |
        CompanyPermission.ViewContractors | CompanyPermission.EditContractors;

    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        try
        {
            await foreach (var job in queue.Reader.ReadAllAsync(stoppingToken))
            {
                try { await Run(job, stoppingToken); }
                catch (OperationCanceledException) when (stoppingToken.IsCancellationRequested) { throw; }
                catch (Exception error)
                {
                    logger.LogWarning("FakturaXL fetch failed ({ErrorType})", error.GetType().Name);
                    await Fail(job, error is FakturaXlException fx ? fx.Message : "Pobieranie z FakturaXL przerwane z powodu błędu. Spróbuj ponownie.", stoppingToken);
                }
                finally { queue.Finish(job.FetchId); }
            }
        }
        catch (OperationCanceledException) when (stoppingToken.IsCancellationRequested) { }
    }

    private async Task Run(FakturaXlFetchJob job, CancellationToken ct)
    {
        await using var scope = scopes.CreateAsyncScope();
        var resolver = scope.ServiceProvider.GetRequiredService<CompanyDatabaseResolver>();
        await using var access = await resolver.Resolve(job.ActorId, job.CompanyId, Required, env.IsDevelopment(), ct);
        var db = access.Context;
        var fetch = await db.FakturaXlFetches.SingleAsync(x => x.Id == job.FetchId, ct);
        var token = await Token(scope.ServiceProvider, db, job.CompanyId, ct);
        var client = scope.ServiceProvider.GetRequiredService<IFakturaXlClient>();
        var from = new DateOnly(fetch.Period / 100, fetch.Period % 100, 1);
        var to = from.AddMonths(1).AddDays(-1);
        var wanted = new List<FxlListItem>();
        foreach (var costs in new[] { false, true })
            for (var page = 1; ; page++)
            {
                var list = await client.ListDocuments(token, from, to, costs, page, ct);
                wanted.AddRange(list.Items.Where(x => FakturaXlMapping.IsWanted(x.Type, fetch.IncludeReceipts)).Select(x => x with { IsCost = costs }));
                if (page >= list.Pages || list.Items.Count == 0) break;
            }
        fetch.Total = wanted.Count; fetch.Done = 0;
        await db.SaveChangesAsync(ct);
        foreach (var item in wanted)
        {
            var xml = await client.ReadDocument(token, item.Id, ct);
            // Data wpływu jest na liście, a w odczycie dokumentu może jej nie być — dopisujemy ją do treści.
            if (item.ReceivedDate is { } received)
            {
                var doc = FakturaXlXml.Load(xml);
                if (doc.Root!.Element("data_wplywu") is null) doc.Root.Add(new XElement("data_wplywu", received.ToString("yyyy-MM-dd")));
                xml = doc.ToString(SaveOptions.DisableFormatting);
            }
            db.FakturaXlFetchDocuments.Add(new FakturaXlFetchDocument
            {
                FetchId = fetch.Id,
                ExternalId = item.Id,
                IsCost = item.IsCost,
                ContentXml = xml,
                ContentHash = FakturaXlImporter.Hash(xml)
            });
            fetch.Done++;
            await db.SaveChangesAsync(ct);
        }
        fetch.Status = FakturaXlFetchStatus.Ready;
        await db.SaveChangesAsync(ct);
    }

    public static async Task<string> Token(IServiceProvider services, CompanyDbContext db, Guid companyId, CancellationToken ct)
    {
        var protectedToken = await db.FakturaXlConfigurations.AsNoTracking().Select(x => x.ProtectedApiToken).SingleOrDefaultAsync(ct)
            ?? throw new FakturaXlException("token_missing", "Firma nie ma tokenu API FakturaXL. Wpisz go w Ustawieniach firmy → Integracje zewnętrzne → FakturaXL.");
        try { return services.GetRequiredService<IFakturaXlTokenProtector>().Unprotect(companyId, protectedToken); }
        catch (Exception error) when (SecretErrors.IsUnreadable(error))
        { throw new FakturaXlException("token_unavailable", "Nie można odczytać zabezpieczonego tokenu FakturaXL. Wpisz go ponownie w ustawieniach firmy."); }
    }

    private async Task Fail(FakturaXlFetchJob job, string message, CancellationToken ct)
    {
        try
        {
            await using var scope = scopes.CreateAsyncScope();
            await using var access = await scope.ServiceProvider.GetRequiredService<CompanyDatabaseResolver>()
                .Resolve(job.ActorId, job.CompanyId, Required, env.IsDevelopment(), ct);
            var fetch = await access.Context.FakturaXlFetches.SingleOrDefaultAsync(x => x.Id == job.FetchId, ct);
            if (fetch is null) return;
            fetch.Status = FakturaXlFetchStatus.Failed; fetch.Error = message[..Math.Min(message.Length, 1000)];
            await access.Context.SaveChangesAsync(ct);
        }
        catch (Exception error) when (error is not OperationCanceledException)
        { logger.LogWarning("FakturaXL fetch status not saved ({ErrorType})", error.GetType().Name); }
    }
}
