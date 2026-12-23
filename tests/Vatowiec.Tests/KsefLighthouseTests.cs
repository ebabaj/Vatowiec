using System.Net;
using Vatowiec.Api.Security;
using Vatowiec.Core.Infrastructure.Integrations;
using Vatowiec.Desktop.Services;
using Vatowiec.SharedContracts;

namespace Vatowiec.Tests;

// ADR-068: Latarnia KSeF — klient (atrapa HTTP, bez sieci), reguły napisów na pasku stanu, lokalny zapis
// „pierwszego dnia” i żądanie bierne (bez przedłużania sesji).
public sealed class KsefLighthouseTests
{
    // Przykłady z open-api.json MF (CIRFMF/ksef-latarnia, commit b3d8196) i jeden nieznany kod.
    private const string MessagesJson = """
        [
          { "id": "K/2026/NI/01", "category": "MAINTENANCE", "type": "MAINTENANCE_ANNOUNCEMENT", "title": "Niedostępność w dniach...",
            "text": "W dniu 2025-07-31 od godz. 12:00 do 00:00 nastąpi niedostępność KSeF związana z planowanymi pracami serwisowymi",
            "start": "2025-07-31T10:00:00+00:00", "end": "2025-07-31T22:00:00+00:00", "published": "2025-07-25T08:00:00+00:00", "eventId": 1000, "version": 1 },
          { "id": "K/2027/AWR/01", "category": "FAILURE", "type": "FAILURE_START", "title": "Wystąpiła awaria", "text": "Od godziny 12:00 31 sierpnia trwa awaria ...",
            "start": "2025-07-31T10:00:00+00:00", "published": "2025-07-31T10:00:00+00:00", "eventId": 1001, "version": 1 },
          { "id": "K/2027/AWR/02", "category": "FAILURE", "type": "FAILURE_END", "title": "Zakończenie awarii", "text": "Awaria trwająca od godziny 12:00 31 sierpnia została zakończona...",
            "start": "2025-07-31T10:00:00+00:00", "end": "2025-07-31T12:30:00+00:00", "published": "2025-07-31T12:35:00+00:00", "eventId": 1001, "version": 1 },
          { "id": "X/1", "category": "NOWA_KATEGORIA", "type": "FAILURE_START", "title": "?", "text": "?", "start": "2025-07-31T10:00:00+00:00",
            "published": "2025-07-31T10:00:00+00:00", "eventId": 5, "version": 1 }
        ]
        """;

    private static readonly TimeZoneInfo Warsaw = TimeZoneInfo.CreateCustomTimeZone("test-pl", TimeSpan.FromHours(1), "PL", "PL");

    [Fact]
    public async Task Client_ReadsStatusAndMessagesFromOfficialAddressOnly()
    {
        var urls = new List<string>();
        using var handler = new DataPortTests.Stub(request =>
        {
            urls.Add(request.RequestUri!.AbsoluteUri);
            Assert.Contains(request.Headers.Accept, x => x.MediaType == "application/json");
            return new(HttpStatusCode.OK)
            {
                Content = new StringContent(request.RequestUri.AbsolutePath == "/status" ? """{ "status": "FAILURE", "messages": [] }""" : MessagesJson)
            };
        });
        var feed = await new KsefLighthouseClient(new DataPortTests.FreshFactory(handler)).Fetch(KsefLighthouseEnvironments.Production, default);
        Assert.Equal(["https://api-latarnia.ksef.mf.gov.pl/status", "https://api-latarnia.ksef.mf.gov.pl/messages"], urls);
        Assert.Equal(KsefLighthouseCodes.Failure, feed.Status);
        Assert.Equal(3, feed.Messages.Length); // nieznana kategoria pominięta
        var start = Assert.Single(feed.Messages, x => x.Id == "K/2027/AWR/01");
        Assert.Null(start.End); Assert.Equal(1001, start.EventId);
        Assert.Equal(new DateTimeOffset(2025, 7, 31, 22, 0, 0, TimeSpan.Zero), feed.Messages.Single(x => x.Id == "K/2026/NI/01").End);
        Assert.Equal(new Uri("https://api-latarnia-test.ksef.mf.gov.pl/"), KsefLighthouseEnvironments.BaseAddress(KsefLighthouseEnvironments.Test));
        Assert.Throws<ArgumentException>(() => KsefLighthouseEnvironments.BaseAddress("https://example.com/"));
    }

    [Fact]
    public async Task Client_FailureAndUnknownStatusAreErrors()
    {
        using var down = new DataPortTests.Stub(_ => new(HttpStatusCode.ServiceUnavailable));
        await Assert.ThrowsAsync<KsefLighthouseException>(() => new KsefLighthouseClient(new DataPortTests.FreshFactory(down)).Fetch(KsefLighthouseEnvironments.Production, default));
        using var odd = new DataPortTests.Stub(_ => new(HttpStatusCode.OK) { Content = new StringContent("""{ "status": "MAYBE" }""") });
        await Assert.ThrowsAsync<KsefLighthouseException>(() => new KsefLighthouseClient(new DataPortTests.FreshFactory(odd)).Fetch(KsefLighthouseEnvironments.Production, default));
        using var html = new DataPortTests.Stub(_ => new(HttpStatusCode.OK) { Content = new StringContent("<html>") });
        await Assert.ThrowsAsync<KsefLighthouseException>(() => new KsefLighthouseClient(new DataPortTests.FreshFactory(html)).Fetch(KsefLighthouseEnvironments.Production, default));
    }

    private static KsefLighthouseMessageResponse Message(string id, int eventId, string category, string type, DateTimeOffset start, DateTimeOffset? end,
        DateTimeOffset published, int version = 1) => new(id, eventId, category, type, "Tytuł " + id, "Treść " + id, start, end, published, version);

    private static DateTimeOffset Local(int day, int hour, int minute = 0) => new(2026, 12, day, hour, minute, 0, TimeSpan.FromHours(1));

    [Fact]
    public void Notices_PlannedMaintenanceBecomesOngoingAndEndedOnlyOnFirstDay()
    {
        var plan = Message("NI/1", 10, KsefLighthouseCodes.Maintenance, KsefLighthouseCodes.MaintenanceAnnouncement, Local(8, 14), Local(8, 18), Local(7, 9));
        var response = new KsefLighthouseResponse(KsefLighthouseCodes.Available, Local(7, 20), [plan]);
        var planned = Assert.Single(KsefLighthouseNotices.Build(response, Local(7, 20), Warsaw, _ => null));
        Assert.Equal(KsefNoticeLevel.Planned, planned.Level);
        Assert.Equal("KSeF: planowana przerwa jutro 14:00–18:00", planned.Text);
        Assert.Contains("Treść NI/1", planned.Details);
        var ongoing = Assert.Single(KsefLighthouseNotices.Build(response with { Status = KsefLighthouseCodes.Maintenance }, Local(8, 15), Warsaw, _ => null));
        Assert.Equal(KsefNoticeLevel.Maintenance, ongoing.Level);
        Assert.Equal("KSeF: trwa przerwa serwisowa do dziś 18:00", ongoing.Text);
        // Po końcu: pokazane w dniu pierwszego pokazania (np. we wtorek po piątkowej przerwie), następnego dnia już nie.
        var ended = Assert.Single(KsefLighthouseNotices.Build(response, Local(11, 9), Warsaw, _ => null));
        Assert.True(ended.IsEnded); Assert.Equal(KsefNoticeLevel.Ended, ended.Level);
        Assert.Equal("KSeF: była przerwa serwisowa 08.12.2026 14:00–18:00", ended.Text);
        Assert.Single(KsefLighthouseNotices.Build(response, Local(11, 23), Warsaw, _ => new DateOnly(2026, 12, 11)));
        Assert.Empty(KsefLighthouseNotices.Build(response, Local(12, 8), Warsaw, _ => new DateOnly(2026, 12, 11)));
        // Nowsza wersja komunikatu (przesunięty koniec) wygrywa.
        var moved = plan with { Id = "NI/1b", End = Local(8, 20), Published = Local(8, 17), Version = 2 };
        Assert.Equal("KSeF: trwa przerwa serwisowa do dziś 20:00",
            Assert.Single(KsefLighthouseNotices.Build(response with { Messages = [plan, moved] }, Local(8, 19), Warsaw, _ => null)).Text);
    }

    [Fact]
    public void Notices_FailureLastsUntilEndMessageAndStatusFillsGaps()
    {
        var start = Message("AWR/1", 20, KsefLighthouseCodes.Failure, KsefLighthouseCodes.FailureStart, Local(7, 10), null, Local(7, 10, 5));
        var response = new KsefLighthouseResponse(KsefLighthouseCodes.Failure, Local(7, 11), [start]);
        var failure = Assert.Single(KsefLighthouseNotices.Build(response, Local(7, 11), Warsaw, _ => null));
        Assert.Equal(KsefNoticeLevel.Failure, failure.Level);
        Assert.Equal("KSeF: trwa awaria od dziś 10:00", failure.Text);
        var end = Message("AWR/2", 20, KsefLighthouseCodes.Failure, KsefLighthouseCodes.FailureEnd, Local(7, 10), Local(7, 16, 30), Local(7, 16, 35));
        var done = Assert.Single(KsefLighthouseNotices.Build(response with { Status = KsefLighthouseCodes.Available, Messages = [start, end] }, Local(7, 17), Warsaw, _ => null));
        Assert.True(done.IsEnded);
        Assert.Equal("KSeF: była awaria dziś 10:00–16:30", done.Text);
        var total = Message("AWZ/1", 21, KsefLighthouseCodes.TotalFailure, KsefLighthouseCodes.FailureStart, Local(6, 13, 27), null, Local(6, 13, 35));
        Assert.Equal("KSeF: trwa całkowita awaria od wczoraj 13:27",
            Assert.Single(KsefLighthouseNotices.Build(response with { Messages = [total] }, Local(7, 9), Warsaw, _ => null)).Text);
        // Status bez komunikatu — sam status; najważniejsze napisy pierwsze; brak danych — nic.
        Assert.Equal("KSeF: trwa awaria", Assert.Single(KsefLighthouseNotices.Build(response with { Messages = [] }, Local(7, 11), Warsaw, _ => null)).Text);
        Assert.Empty(KsefLighthouseNotices.Build(new(KsefLighthouseCodes.Available, Local(7, 11), []), Local(7, 11), Warsaw, _ => null));
        Assert.Empty(KsefLighthouseNotices.Build(null, Local(7, 11), Warsaw, _ => null));
        var plan = Message("NI/2", 30, KsefLighthouseCodes.Maintenance, KsefLighthouseCodes.MaintenanceAnnouncement, Local(20, 14), Local(20, 18), Local(7, 9));
        var both = KsefLighthouseNotices.Build(response with { Messages = [plan, start] }, Local(7, 11), Warsaw, _ => null);
        Assert.Equal([KsefNoticeLevel.Failure, KsefNoticeLevel.Planned], both.Select(x => x.Level));
        Assert.Equal("KSeF: planowana przerwa 20.12.2026 14:00–18:00", both[1].Text);
    }

    [Fact]
    public void NoticeStore_KeepsFirstDayAndPrunesOldEntries()
    {
        var directory = Path.Combine(Path.GetTempPath(), "vatowiec-ksef-notices-" + Guid.NewGuid().ToString("N"));
        var path = Path.Combine(directory, "ksef-notices.json");
        try
        {
            var store = new FileKsefNoticeStore(path);
            Assert.Null(store.FirstShown("FAILURE/1"));
            store.MarkShown(["FAILURE/1"], new DateOnly(2026, 12, 8));
            store.MarkShown(["FAILURE/1"], new DateOnly(2026, 12, 9)); // pierwszy dzień zostaje
            Assert.Equal(new DateOnly(2026, 12, 8), new FileKsefNoticeStore(path).FirstShown("FAILURE/1"));
            store.MarkShown(["MAINTENANCE/2"], new DateOnly(2027, 3, 1));
            var reread = new FileKsefNoticeStore(path);
            Assert.Null(reread.FirstShown("FAILURE/1"));
            Assert.Equal(new DateOnly(2027, 3, 1), reread.FirstShown("MAINTENANCE/2"));
            File.WriteAllText(path, "{ zepsuty");
            Assert.Null(new FileKsefNoticeStore(path).FirstShown("MAINTENANCE/2"));
        }
        finally { if (Directory.Exists(directory)) Directory.Delete(directory, true); }
    }

    [Fact]
    public void LighthouseRequest_IsPassiveForSession()
    {
        Assert.True(ApiSecurity.IsPassive("/api/v1/ksef-lighthouse"));
        Assert.False(ApiSecurity.IsPassive("/api/v1/tax-offices"));
        Assert.False(ApiSecurity.IsPassive("/api/v1/companies"));
        // ADR-092 §11.10: liczba faktur z KSeF w menu; pozostałe adresy firmy przedłużają sesję.
        var company = $"/api/v1/companies/{Guid.NewGuid()}/ksef";
        Assert.True(ApiSecurity.IsPassive(company + "/pending"));
        Assert.False(ApiSecurity.IsPassive(company + "/invoices")); Assert.False(ApiSecurity.IsPassive(company + "/pending/x"));
        Assert.False(ApiSecurity.IsPassive("/api/v1/companies/abc/ksef/pending"));
    }
}
