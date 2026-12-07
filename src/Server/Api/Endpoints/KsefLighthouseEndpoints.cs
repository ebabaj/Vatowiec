using Vatowiec.Core.Infrastructure.Integrations;
using Vatowiec.Core.Infrastructure.Persistence;

namespace Vatowiec.Api.Endpoints;

// ADR-068: komunikaty Latarni KSeF z bazy systemowej (pobiera je usługa Operations; API nie łączy się z MF).
// Żądanie bierne — program odpytuje je w tle, więc nie przedłuża sesji (ApiSecurity.IsPassive, ADR-054).
public static class KsefLighthouseEndpoints
{
    public const string Path = "/api/v1/ksef-lighthouse";

    public static void MapKsefLighthouse(this WebApplication app) =>
        app.MapGet(Path, async (SystemDbContext system, CancellationToken ct) => Results.Ok(await KsefLighthouseSyncService.Read(system, ct)))
            .RequireAuthorization();
}
