using System.Net;
using System.Text.Json.Nodes;
using Vatowiec.Desktop.Services;
using Vatowiec.Desktop.ViewModels;
using Vatowiec.SharedContracts.BugReports;

namespace Vatowiec.Tests;

// ADR-090, krok 4 po stronie programu: wysyłanie, nieustalony wynik i ponowienia. Wyłącznie atrapy — żaden test nie łączy się z usługą ani z GitHubem.
public sealed class BugReportSendingTests
{
    private const string Issue = "https://github.com/proba/Zgloszenia/issues/12";
    private static BugReportSendResult Created => new(BugReportSendStatus.Created, 12, Issue);
    private static BugReportSendResult Unknown => new(BugReportSendStatus.Unknown);
    private static BugReportSendResult NotSent => new(BugReportSendStatus.NotSent);
    private static BugReportSendResult Rejected(string code, int? seconds = null, params BugReportField[] fields) =>
        new(BugReportSendStatus.Rejected, Code: code, RetryAfter: seconds is { } value ? TimeSpan.FromSeconds(value) : null, Fields: fields);

    private sealed class FakeSender(params BugReportSendResult[] answers) : IBugReportSender
    {
        private readonly Queue<BugReportSendResult> queue = new(answers);
        public List<JsonObject> Sent { get; } = [];
        public string Id(int index) => Sent[index]["reportId"]!.GetValue<string>();
        public Task<BugReportSendResult> Send(JsonObject report) { Sent.Add(report); return Task.FromResult(queue.Dequeue()); }
    }

    private static async Task<BugReportViewModel> Form(IBugReportSender? sender, bool confirm = true)
    {
        var form = new BugReportViewModel(new(new("0.1.3", 3, null, new string('b', 40)), "Kpir", null, [], null, () => Task.FromResult(new BugReportServerInfo()), sender))
        { Confirm = _ => Task.FromResult(confirm) };
        await form.Load();
        (form.ReportTitle, form.Description) = ("Pulpit nie działa", "Pulpit jest pusty po otwarciu.");
        form.Approved = true;
        return form;
    }

    private static string[] Labels(BugReportViewModel form) => [.. form.Operations.Select(x => x.Label)];

    [Fact]
    public async Task WithoutServiceAddress_FormOnlyCopies()
    {
        var form = await Form(null);
        Assert.False(form.CanSend);
        Assert.Equal(["Zamień podejrzane fragmenty", "Kopiuj zgłoszenie", "Zamknij"], Labels(form));
        Assert.Contains("nie wysyła", form.Hint);
        // Zwykła kompilacja (także ta, na której działają testy) nie ma adresu usługi.
        Assert.Null(BugReportSender.Of(typeof(BugReportSender).Assembly));
    }

    [Fact]
    public async Task NothingIsSent_BeforeApprovedSend()
    {
        var sender = new FakeSender(Created);
        var form = await Form(sender);
        form.Approved = false;
        await form.Send();
        Assert.Empty(sender.Sent);
        form.Approved = true;
        Assert.Empty(sender.Sent);
        await form.Send();
        var sent = Assert.Single(sender.Sent);
        Assert.Empty(BugReportSchema.Validate(sent));
        Assert.Equal(form.Preview.PreviewSha256, sent["previewSha256"]!.GetValue<string>());
        Assert.Null(sent["previousReportId"]);
    }

    [Fact]
    public async Task Created_ShowsIssue_AndCannotBeSentTwice_UntilTextChanges()
    {
        var sender = new FakeSender(Created, Created);
        var form = await Form(sender);
        await form.Send();
        Assert.Equal((Issue, MessageTone.Info), (form.IssueUrl!.AbsoluteUri, form.StatusTone));
        Assert.Contains("12", form.Status);
        Assert.False(form.HasUnsavedText);
        await form.Send();
        Assert.Single(sender.Sent);

        form.Description += " Także po ponownym uruchomieniu.";
        Assert.False(form.HasIssue); Assert.True(form.HasUnsavedText); Assert.False(form.Approved);
        form.Approved = true;
        await form.Send();
        Assert.NotEqual(sender.Id(0), sender.Id(1));
        Assert.Null(sender.Sent[1]["previousReportId"]);
    }

    [Fact]
    public async Task Unknown_LocksText_AndRetriesExactlyTheSameReport()
    {
        var sender = new FakeSender(Unknown, NotSent, Unknown, Rejected("paused"), Rejected("not_through_proxy"), Created);
        var form = await Form(sender);
        await form.Send();
        Assert.True(form.IsUnsettled); Assert.False(form.CanEdit);
        Assert.Equal(MessageTone.Warning, form.StatusTone);
        Assert.Contains("mogło powstać", form.Status);
        Assert.Equal(["Zamień podejrzane fragmenty", "Sprawdź ponownie", "Wyślij jako nowe…", "Kopiuj zgłoszenie", "Zamknij"], Labels(form));
        Assert.Contains("Nie wiadomo", form.CloseQuestion);
        for (var i = 0; i < 4; i++)
        {
            await form.Send();
            // Ani brak sieci, ani ogólna odmowa nie dowodzą, że poprzednia próba niczego nie utworzyła.
            Assert.True(form.IsUnsettled);
        }
        await form.Send();
        Assert.True(form.HasIssue); Assert.False(form.IsUnsettled);
        Assert.Single(sender.Sent.Select(x => x.ToJsonString()).Distinct());
    }

    [Theory]
    [InlineData("busy")]
    [InlineData("github_refused")]
    [InlineData("rate_limited")]
    public async Task Unknown_IsSettled_WhenServiceKnowsNothingWasCreated(string code)
    {
        var sender = new FakeSender(Unknown, Rejected(code, 120), Created);
        var form = await Form(sender);
        await form.Send(); await form.Send();
        Assert.False(form.IsUnsettled); Assert.True(form.CanEdit); Assert.True(form.CanSend);
        Assert.Contains("2 min", form.Status);
        await form.Send();
        Assert.Equal(sender.Id(0), sender.Id(2));
    }

    [Fact]
    public async Task SendAsNew_NeedsConfirmation_NewIdAndNewApproval()
    {
        var refused = await Form(new FakeSender(Unknown), confirm: false);
        await refused.Send(); await refused.StartAsNew();
        Assert.True(refused.IsUnsettled);

        var sender = new FakeSender(Unknown, NotSent, Created);
        var form = await Form(sender);
        await form.Send(); await form.StartAsNew();
        Assert.Single(sender.Sent); // samo przygotowanie niczego nie wysyła
        Assert.False(form.IsUnsettled); Assert.False(form.Approved); Assert.False(form.CanSend);
        form.Approved = true;
        await form.Send();
        Assert.NotEqual(sender.Id(0), sender.Id(1));
        Assert.Equal(sender.Id(0), sender.Sent[1]["previousReportId"]!.GetValue<string>());
        Assert.Empty(BugReportSchema.Validate(sender.Sent[1]));
        Assert.DoesNotContain(sender.Id(0), form.Preview.Body);
        // Zmiana treści po pewnym niepowodzeniu: nowy identyfikator, nadal ze wskazaniem nieustalonego zgłoszenia.
        form.Expected = "Widać kafelki."; form.Approved = true;
        await form.Send();
        Assert.Equal(3, sender.Sent.Select(x => x["reportId"]!.GetValue<string>()).Distinct().Count());
        Assert.Equal(sender.Id(0), sender.Sent[2]["previousReportId"]!.GetValue<string>());
    }

    [Fact]
    public async Task CertainFailure_KeepsTextAndApproval_SameTextKeepsId()
    {
        var sender = new FakeSender(NotSent, Rejected("paused"), Created);
        var form = await Form(sender);
        await form.Send();
        Assert.Contains("Nie wysłano", form.Status);
        Assert.Equal(MessageTone.Error, form.StatusTone);
        Assert.True(form.Approved); Assert.True(form.CanEdit); Assert.True(form.HasUnsavedText);
        await form.Send();
        Assert.Contains("wstrzymał", form.Status);
        await form.Send();
        Assert.Single(sender.Sent.Select(x => x["reportId"]!.GetValue<string>()).Distinct());
    }

    [Fact]
    public async Task SensitiveData_NamesFieldAndKind()
    {
        var form = await Form(new FakeSender(Rejected("sensitive_data", null, new("description", "long-number"), new("title", "nieznana-regula"))));
        await form.Send();
        Assert.Contains("Opis problemu [numer], Tytuł.", form.Status);
    }

    private sealed class Handler(Func<HttpRequestMessage, HttpResponseMessage> answer) : HttpMessageHandler
    {
        public List<(HttpRequestMessage Request, string Body)> Requests { get; } = [];
        protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
        {
            Requests.Add((request, await request.Content!.ReadAsStringAsync(cancellationToken)));
            return answer(request);
        }
    }

    private static Task<BugReportSendResult> Send(Func<HttpRequestMessage, HttpResponseMessage> answer) =>
        new BugReportSender(new("https://uslugi.example/api/v1/reports"), new Handler(answer)).Send(new() { ["title"] = "Żółty tytuł" });
    private static HttpResponseMessage Json(int status, string text) => new((HttpStatusCode)status) { Content = new StringContent(text) };

    [Fact]
    public async Task Sender_PostsJson_WithoutPersonalHeaders()
    {
        var handler = new Handler(_ => Json(201, $$"""{"status":"created","number":12,"url":"{{Issue}}"}"""));
        var result = await new BugReportSender(new("https://uslugi.example/api/v1/reports"), handler).Send(new() { ["title"] = "Żółty tytuł" });
        Assert.Equal((BugReportSendStatus.Created, 12, Issue), (result.Status, result.Number, result.Url));
        var (request, body) = Assert.Single(handler.Requests);
        Assert.Equal("Żółty tytuł", JsonNode.Parse(body)!["title"]!.GetValue<string>());
        Assert.Equal("application/json", request.Content!.Headers.ContentType!.MediaType);
        Assert.Equal(["User-Agent"], request.Headers.Select(x => x.Key));
        Assert.Equal("VATowiec", request.Headers.UserAgent.ToString());
    }

    public static TheoryData<int, string> AnswersWithoutDecision => new()
    {
        { 202, """{"status":"unknown"}""" },
        { 500, """{"status":"error","code":"internal_error"}""" },
        { 502, "<html>Bad gateway</html>" },
        { 403, "<html>Just a moment...</html>" },
        { 307, "" },
        { 200, "[]" },
        { 201, """{"status":"created","number":12,"url":"https://obcy.example/issues/12"}""" },
        { 201, """{"status":"created","number":"12","url":"https://github.com/proba/Zgloszenia/issues/12"}""" },
        { 400, """{"status":"rejected"}""" }
    };

    [Theory]
    [MemberData(nameof(AnswersWithoutDecision))]
    public async Task AnswerOutsideContract_IsUnknown(int status, string text) =>
        Assert.Equal(BugReportSendStatus.Unknown, (await Send(_ => Json(status, text))).Status);

    [Fact]
    public async Task Rejection_HasCodeFieldsAndDelay()
    {
        var result = await Send(_ =>
        {
            var answer = Json(429, """{"status":"rejected","code":"rate_limited","fields":[{"path":"title","kind":"email"}]}""");
            answer.Headers.RetryAfter = new(TimeSpan.FromSeconds(90));
            return answer;
        });
        Assert.Equal((BugReportSendStatus.Rejected, "rate_limited", TimeSpan.FromSeconds(90)), (result.Status, result.Code, result.RetryAfter));
        Assert.Equal([new BugReportField("title", "email")], result.Fields!);
    }

    [Theory]
    [InlineData(HttpRequestError.NameResolutionError, BugReportSendStatus.NotSent)]
    [InlineData(HttpRequestError.ConnectionError, BugReportSendStatus.NotSent)]
    [InlineData(HttpRequestError.SecureConnectionError, BugReportSendStatus.NotSent)]
    [InlineData(HttpRequestError.ResponseEnded, BugReportSendStatus.Unknown)]
    [InlineData(HttpRequestError.Unknown, BugReportSendStatus.Unknown)]
    public async Task ConnectionProblem_IsNotSent_OnlyWhenCertain(HttpRequestError error, BugReportSendStatus expected)
    {
        Assert.Equal(expected, (await Send(_ => throw new HttpRequestException(error))).Status);
        Assert.Equal(BugReportSendStatus.Unknown, (await Send(_ => throw new TaskCanceledException())).Status);
    }

    [Theory]
    [InlineData("https://uslugi.example/api/v1/reports", true)]
    [InlineData("http://uslugi.example/api/v1/reports", false)]
    [InlineData("https://login@uslugi.example/", false)]
    [InlineData("", false)]
    [InlineData(null, false)]
    public void ServiceAddress_MustBeHttps(string? value, bool expected) => Assert.Equal(expected, BugReportSender.Address(value) is not null);

    /// <summary>Wymaga usługi uruchomionej lokalnie z atrapą GitHuba: php tests/serve-local.php w repozytorium Vatowiec.Services.</summary>
    private sealed class LocalServiceFactAttribute : FactAttribute
    {
        public static string? Address => Environment.GetEnvironmentVariable("VATOWIEC_REPORTS_URL");
        public LocalServiceFactAttribute() { if (string.IsNullOrEmpty(Address)) Skip = "Ustaw VATOWIEC_REPORTS_URL (tylko adres lokalny)."; }
    }

    private sealed class LocalEdge : DelegatingHandler
    {
        public bool LoseAnswer;
        public LocalEdge() : base(new SocketsHttpHandler()) { }
        protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
        {
            request.Headers.Add("X-Vatowiec-Edge", Environment.GetEnvironmentVariable("VATOWIEC_REPORTS_EDGE"));
            request.Headers.Add("CF-Connecting-IP", "192.0.2.1");
            var answer = await base.SendAsync(request, cancellationToken);
            return LoseAnswer ? throw new HttpRequestException(HttpRequestError.ResponseEnded) : answer;
        }
    }

    [LocalServiceFact]
    public async Task RealLocalService_AcceptsApprovedPreview_AndCreatesOneIssue()
    {
        var address = new Uri(LocalServiceFactAttribute.Address!);
        Assert.True(address.IsLoopback, "Test wolno uruchomić tylko z usługą na tym komputerze.");
        var edge = new LocalEdge { LoseAnswer = true };
        var form = await Form(new BugReportSender(address, edge));
        (form.ReportTitle, form.Description) = ("Żółć: NIP 000-000-00-19 @ktos", "Długi wiersz " + string.Join(' ', Enumerable.Repeat("słowo 😀", 40)) + "\n```\nkod\n```");
        form.Steps = "1. Otwórz C:\\Users\\jan\\plik.xml"; form.Approved = true;
        await form.Send();
        Assert.True(form.IsUnsettled);
        edge.LoseAnswer = false;
        await form.Send();
        Assert.True(form.HasIssue, form.Status);
        Assert.StartsWith("https://github.com/proba/Zgloszenia/issues/", form.IssueUrl!.AbsoluteUri);
    }
}
