using System.Globalization;
using Avalonia.Media;
using Vatowiec.Desktop.Services;
using Vatowiec.SharedContracts;

namespace Vatowiec.Desktop.ViewModels;

// ADR-068: pływająca informacja z Latarni KSeF na pasku stanu. Okno wywołuje KsefLighthouseTick co kilkanaście
// sekund: komunikaty są przeliczane od razu (zapowiedź sama zmienia się w „trwa”), API odpytywane co 5 minut.
// Żądanie jest bierne (nie przedłuża sesji); błąd odczytu nie pokazuje komunikatu, zostaje poprzedni stan.
public sealed partial class MainViewModel
{
    public static readonly TimeSpan KsefLighthouseRefresh = TimeSpan.FromMinutes(5);
    private KsefLighthouseResponse? lighthouse;
    private DateTimeOffset? lighthouseFetchedAt;
    private bool lighthouseFetching;
    private KsefNotice[] ksefNotices = [];

    public IKsefNoticeStore KsefNoticeStore { get; set; } = new MemoryKsefNoticeStore();
    public KsefNotice[] KsefNotices => ksefNotices;
    public bool HasKsefNotice => IsAuthenticated && ksefNotices.Length > 0;
    public string KsefNoticeText => string.Join("      •      ", ksefNotices.Select(x => x.Text));
    public KsefNoticeLevel KsefNoticeLevel => ksefNotices.Length == 0 ? KsefNoticeLevel.Ended : ksefNotices.Max(x => x.Level);
    public IBrush KsefNoticeBackground => Brush.Parse(KsefNoticeLevel switch
    {
        KsefNoticeLevel.Failure => "#C62828",
        KsefNoticeLevel.Maintenance => "#E65100",
        KsefNoticeLevel.Planned => "#FFD54F",
        _ => "#78909C"
    });
    public IBrush KsefNoticeForeground => Brush.Parse(KsefNoticeLevel == KsefNoticeLevel.Planned ? "#1A1A1A" : "#FFFFFF");
    public string KsefNoticeDetails => string.Join(Environment.NewLine + Environment.NewLine, ksefNotices.Select(x => x.Details))
        + (lighthouse?.CheckedAtUtc is { } checkedAt
            ? $"{Environment.NewLine}{Environment.NewLine}Latarnia KSeF (MF), stan z {checkedAt.ToLocalTime().ToString("dd.MM.yyyy HH:mm", CultureInfo.InvariantCulture)}."
            : "");

    public async Task KsefLighthouseTick()
    {
        if (api is null || session is null) { if (ksefNotices.Length > 0) ResetKsefLighthouse(); return; }
        var now = clock.GetUtcNow();
        if (!lighthouseFetching && (lighthouseFetchedAt is null || now - lighthouseFetchedAt >= KsefLighthouseRefresh))
        {
            lighthouseFetching = true;
            var client = api;
            try
            {
                var value = await client.KsefLighthouse();
                if (ReferenceEquals(client, api)) { lighthouse = value; lighthouseFetchedAt = now; }
            }
            catch (ApiException ex) when (ex.StatusCode is 401 or 403) { lighthouse = null; lighthouseFetchedAt = now; }
            catch (Exception ex) when (IsExpected(ex) || ex is NotSupportedException) { lighthouseFetchedAt = now; }
            finally { lighthouseFetching = false; }
        }
        EvaluateKsefNotices();
    }

    private void EvaluateKsefNotices()
    {
        var now = clock.GetUtcNow();
        var next = KsefLighthouseNotices.Build(lighthouse, now, TimeZoneInfo.Local, KsefNoticeStore.FirstShown);
        KsefNoticeStore.MarkShown(next.Where(x => x.IsEnded).Select(x => x.Key), DateOnly.FromDateTime(now.ToLocalTime().DateTime));
        if (next.SequenceEqual(ksefNotices)) return;
        ksefNotices = next;
        NotifyKsefNotice();
    }

    private void ResetKsefLighthouse()
    {
        lighthouse = null; lighthouseFetchedAt = null; ksefNotices = [];
        NotifyKsefNotice();
    }

    private void NotifyKsefNotice()
    {
        Changed(nameof(KsefNotices)); Changed(nameof(HasKsefNotice)); Changed(nameof(KsefNoticeText)); Changed(nameof(KsefNoticeLevel));
        Changed(nameof(KsefNoticeBackground)); Changed(nameof(KsefNoticeForeground)); Changed(nameof(KsefNoticeDetails));
    }
}
