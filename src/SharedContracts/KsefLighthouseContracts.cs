using System.Globalization;

namespace Vatowiec.SharedContracts;

// ADR-068: komunikaty Latarni KSeF (MF) — kopia w bazie systemowej, pobierana przez usługę Operations.
public static class KsefLighthouseCodes
{
    public const string Available = "AVAILABLE", Maintenance = "MAINTENANCE", Failure = "FAILURE", TotalFailure = "TOTAL_FAILURE";
    public const string MaintenanceAnnouncement = "MAINTENANCE_ANNOUNCEMENT", FailureStart = "FAILURE_START", FailureEnd = "FAILURE_END";
    public static readonly string[] Statuses = [Available, Maintenance, Failure, TotalFailure];
    public static readonly string[] Categories = [Maintenance, Failure, TotalFailure];
    public static readonly string[] Types = [MaintenanceAnnouncement, FailureStart, FailureEnd];
}

public sealed record KsefLighthouseMessageResponse(string Id, int EventId, string Category, string Type, string Title, string Text,
    DateTimeOffset Start, DateTimeOffset? End, DateTimeOffset Published, int Version);

// Status — ostatni odczyt `/status` (null, gdy jeszcze nie pobrano); CheckedAtUtc — ostatnie udane pobranie.
public sealed record KsefLighthouseResponse(string? Status, DateTimeOffset? CheckedAtUtc, KsefLighthouseMessageResponse[] Messages);

public enum KsefNoticeLevel { Ended = 0, Planned = 1, Maintenance = 2, Failure = 3 }

public sealed record KsefNotice(string Key, KsefNoticeLevel Level, string Text, string Details, bool IsEnded);

public static class KsefLighthouseNotices
{
    // Zdarzenie = eventId + kategoria; zakończone pokazujemy tylko w dniu pierwszego pokazania (firstShown — data
    // zapisana lokalnie; brak = dziś). Kolejność: najważniejsze najpierw.
    public static KsefNotice[] Build(KsefLighthouseResponse? response, DateTimeOffset now, TimeZoneInfo zone, Func<string, DateOnly?> firstShown)
    {
        if (response is null) return [];
        var today = DateOnly.FromDateTime(TimeZoneInfo.ConvertTime(now, zone).DateTime);
        var notices = new List<KsefNotice>();
        foreach (var group in response.Messages.Where(x => KsefLighthouseCodes.Categories.Contains(x.Category) && KsefLighthouseCodes.Types.Contains(x.Type))
                     .GroupBy(x => (x.EventId, x.Category)))
        {
            var key = $"{group.Key.Category}/{group.Key.EventId.ToString(CultureInfo.InvariantCulture)}";
            var latest = group.OrderByDescending(x => x.Published).ThenByDescending(x => x.Version).ToArray();
            var details = string.Join(Environment.NewLine, latest.Select(x => $"{x.Title}: {x.Text}").Distinct());
            var start = latest.Min(x => x.Start);
            var (level, text, ended) = NoticeFor(group.Key.Category, latest, start);
            if (ended)
            {
                var shown = firstShown(key) ?? today;
                if (shown != today) continue;
            }
            notices.Add(new(key, level, text, details, ended));
        }
        if (response.Status is { } status && status != KsefLighthouseCodes.Available && !notices.Any(x => !x.IsEnded && x.Level >= KsefNoticeLevel.Maintenance))
            notices.Add(new("STATUS/" + status, status == KsefLighthouseCodes.Maintenance ? KsefNoticeLevel.Maintenance : KsefNoticeLevel.Failure,
                status switch
                {
                    KsefLighthouseCodes.Maintenance => "KSeF: trwa przerwa serwisowa",
                    KsefLighthouseCodes.TotalFailure => "KSeF: trwa całkowita awaria",
                    _ => "KSeF: trwa awaria"
                }, "Status z Latarni KSeF (MF).", false));
        return [.. notices.OrderByDescending(x => x.Level).ThenBy(x => x.Key, StringComparer.Ordinal)];

        (KsefNoticeLevel, string, bool) NoticeFor(string category, KsefLighthouseMessageResponse[] messages, DateTimeOffset from)
        {
            if (category == KsefLighthouseCodes.Maintenance)
            {
                var announcement = messages[0];
                var end = announcement.End;
                if (end is null || end > now)
                    return announcement.Start > now
                        ? (KsefNoticeLevel.Planned, $"KSeF: planowana przerwa {Range(announcement.Start, end)}", false)
                        : (KsefNoticeLevel.Maintenance, "KSeF: trwa przerwa serwisowa" + (end is { } e ? $" do {When(e)}" : ""), false);
                return (KsefNoticeLevel.Ended, $"KSeF: była przerwa serwisowa {Range(announcement.Start, end)}", true);
            }
            var name = category == KsefLighthouseCodes.TotalFailure ? "całkowita awaria" : "awaria";
            var finished = messages.Max(x => x.End);
            if (messages.Any(x => x.Type == KsefLighthouseCodes.FailureEnd) || finished is { } f && f <= now)
                return (KsefNoticeLevel.Ended, $"KSeF: była {name} {Range(from, finished)}", true);
            return (KsefNoticeLevel.Failure, $"KSeF: trwa {name} od {When(from)}", false);
        }

        string When(DateTimeOffset value)
        {
            var local = TimeZoneInfo.ConvertTime(value, zone);
            var day = DateOnly.FromDateTime(local.DateTime);
            var prefix = day == today ? "dziś" : day == today.AddDays(1) ? "jutro" : day == today.AddDays(-1) ? "wczoraj"
                : local.ToString("dd.MM.yyyy", CultureInfo.InvariantCulture);
            return prefix + " " + local.ToString("HH:mm", CultureInfo.InvariantCulture);
        }

        string Range(DateTimeOffset from, DateTimeOffset? to)
        {
            if (to is not { } end) return "od " + When(from);
            var sameDay = TimeZoneInfo.ConvertTime(from, zone).Date == TimeZoneInfo.ConvertTime(end, zone).Date;
            return When(from) + "–" + (sameDay ? TimeZoneInfo.ConvertTime(end, zone).ToString("HH:mm", CultureInfo.InvariantCulture) : When(end));
        }
    }
}
