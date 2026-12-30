using System.Net;
using System.Text;
using System.Text.Json;
using Vatowiec.Core.Application;
using Vatowiec.Core.Infrastructure.Integrations;
using Vatowiec.SharedContracts;

namespace Vatowiec.Tests;

// ADR-105: klient SMS-fly, stany i treść wiadomości. Wyłącznie atrapa serwisu; klucz, numery i osoby są wymyślone.
public sealed class SmsTests
{
    internal const string Key = "abcdefghijklmnopqrstuvwxyz012345", Phone = "+48600000001";

    // Serwis pamięta odpowiedź na takie samo zapytanie, jak prawdziwy (REST API 2.5.1).
    internal sealed class FakeSmsFly : HttpMessageHandler, IHttpClientFactory
    {
        private readonly Dictionary<string, string> remembered = [];
        public List<JsonElement> Requests { get; } = [];
        public List<string> Sent { get; } = []; // treści, które naprawdę wyszły
        // Kod błędu zamiast wysyłki; status następnych wiadomości i odpowiedź na pytanie o stan.
        public string? Refusal { get; set; }
        public string Status { get; set; } = "ACCEPTD";
        public string Delivery { get; set; } = "SENT";
        public string? FixedId { get; set; }
        // Wykonuje się przed odpowiedzią (wyjątek = brak połączenia) i po przyjęciu wiadomości (wyjątek = zerwanie po wysłaniu).
        public Action? Before { get; set; }
        public Action? After { get; set; }
        public Func<HttpResponseMessage>? Raw { get; set; }

        public HttpClient CreateClient(string name) { Assert.Equal(SmsFlyClient.HttpClientName, name); return new(this, disposeHandler: false); }

        protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
        {
            Assert.Equal((HttpMethod.Post, "https://sms-fly.pl/api/v2/api.php", "application/json"), (request.Method, request.RequestUri!.ToString(), request.Content!.Headers.ContentType!.ToString()));
            Before?.Invoke();
            var body = await request.Content.ReadAsStringAsync(cancellationToken);
            using var document = JsonDocument.Parse(body);
            var root = document.RootElement.Clone();
            Requests.Add(root);
            if (Raw is { } raw) return raw();
            var answer = root.GetProperty("auth").GetProperty("key").GetString() != Key ? Error("FORBIDDEN") : root.GetProperty("action").GetString() switch
            {
                "SENDMESSAGE" => Send(body, root.GetProperty("data")),
                "GETMESSAGESTATUS" => $$"""{"success":1,"date":"2026-12-10 10:36:07 +0100","data":{"messageID":"{{root.GetProperty("data").GetProperty("messageID").GetString()}}","sms":{"status":"{{Delivery}}","date":"2026-12-10 11:00:00"} } }""",
                "GETBALANCE" => """{"success":1,"data":{"balance":12.345}}""",
                "GETSOURCES" => """{"success":1,"data":{"sms":["FIRMA","Biuro X"]}}""",
                "GETPRICELIST" => """{"success":1,"data":{"pricelist":{"sms":{"260":{"00":"0.090","01":"0.085"}}}}}""",
                _ => Error("INVACTION")
            };
            After?.Invoke();
            return new(HttpStatusCode.OK) { Content = new StringContent(answer) };
        }

        private string Send(string body, JsonElement data)
        {
            if (remembered.TryGetValue(body, out var known)) return known;
            if (Refusal is { } code) return remembered[body] = Error(code);
            Sent.Add(data.GetProperty("sms").GetProperty("text").GetString()!);
            return remembered[body] = $$"""{"success":1,"date":"2026-12-10 10:36:07 +0100","data":{"messageID":"{{FixedId ?? $"FIKCYJNY{Sent.Count}"}}","sms":{"status":"{{Status}}","date":"2026-12-10 10:36:07 +0100","cost":"0.089"} } }""";
        }

        private static string Error(string code) => $$"""{"success":0,"error":{"code":"{{code}}","date":"2026-12-10","description":"opis serwisu"} }""";
    }

    private static SmsFlyProvider Provider(FakeSmsFly fake, string key = Key) => new(new SmsFlyClient(fake), key, "FIRMA");
    private static readonly SmsMessage Message = new(Phone, "Zażółć");

    [Fact]
    public async Task Send_BuildsDocumentedRequest_AndRepeatsTheSameBytes()
    {
        var fake = new FakeSmsFly();
        var provider = Provider(fake);
        Assert.Equal(new SmsSendResult(SmsSendState.Accepted, "FIKCYJNY1", "ACCEPTD", 0.089m), await provider.SendAsync(Message, default));
        var data = fake.Requests[0].GetProperty("data");
        Assert.Equal(("SENDMESSAGE", "48600000001", """["sms"]"""), (fake.Requests[0].GetProperty("action").GetString(), data.GetProperty("recipient").GetString(), data.GetProperty("channels").GetRawText()));
        var sms = data.GetProperty("sms");
        Assert.Equal(("FIRMA", 1440, 0, "Zażółć"), (sms.GetProperty("source").GetString(), sms.GetProperty("ttl").GetInt32(), sms.GetProperty("flash").GetInt32(), sms.GetProperty("text").GetString()));
        // Powtórzone zapytanie serwis rozpoznaje po treści: jeden SMS, ten sam numer.
        Assert.Equal("FIKCYJNY1", (await provider.SendAsync(Message, default)).ProviderMessageId);
        Assert.Single(fake.Sent);
        Assert.Equal(provider.RequestHash(Message), Provider(fake).RequestHash(Message));
        Assert.NotEqual(provider.RequestHash(Message), provider.RequestHash(Message with { Text = "Inna" }));
        Assert.DoesNotContain("600", Message.ToString());
    }

    [Theory]
    [InlineData("ACCEPTD", SmsSendState.Accepted)]
    [InlineData("MODERATION", SmsSendState.Accepted)]
    [InlineData("SENT", SmsSendState.Sent)]
    [InlineData("DELIVRD", SmsSendState.Delivered)]
    [InlineData("UNDELIV", SmsSendState.Failed)]
    [InlineData("ALFANAMELIMITED", SmsSendState.Failed)]
    [InlineData("delivrd", null)] // kody mają dokładną pisownię
    [InlineData("DELIVERED", null)]
    public async Task Statuses_AreReadExactly(string code, SmsSendState? expected)
    {
        Assert.Equal(expected, SmsFlyCodes.Status(code));
        var result = await Provider(new() { Delivery = code }).GetStatusAsync("X", default);
        Assert.Equal((expected, code, new DateTimeOffset(2026, 12, 10, 10, 0, 0, TimeSpan.Zero)), (result.State, result.Code, result.At!.Value)); // 11:00 w Warszawie
        if (expected is null) Assert.Contains(code, SmsFlyCodes.Describe(code));
    }

    [Theory]
    [InlineData("INSUFFICIENTFUNDS", SmsSendState.Rejected)]
    [InlineData("INVSOURCE", SmsSendState.Rejected)]
    [InlineData("INVRECIPIENT", SmsSendState.Rejected)]
    [InlineData("SYSTEM", SmsSendState.Unknown)]
    [InlineData("NOWYKOD", SmsSendState.Unknown)]
    public async Task SendErrors_AreRefusalOnlyWhenKnown(string code, SmsSendState expected) =>
        Assert.Equal(new SmsSendResult(expected, null, code), await Provider(new() { Refusal = code }).SendAsync(Message, default));

    [Fact]
    public async Task LostAnswer_IsUnknown_AndMissingConnectionIsNotSent()
    {
        async Task<SmsSendState> State(FakeSmsFly fake) => (await Provider(fake).SendAsync(Message, default)).State;
        Assert.Equal(SmsSendState.NotSent, await State(new() { Before = () => throw new HttpRequestException(HttpRequestError.NameResolutionError) }));
        Assert.Equal(SmsSendState.Unknown, await State(new() { After = () => throw new HttpRequestException(HttpRequestError.ResponseEnded) }));
        Assert.Equal(SmsSendState.Unknown, await State(new() { After = () => throw new TaskCanceledException() }));
        foreach (var answer in new HttpResponseMessage[] { new(HttpStatusCode.BadGateway) { Content = new StringContent("<html>") }, new(HttpStatusCode.Found), new(HttpStatusCode.OK) { Content = new StringContent("[]") },
            new(HttpStatusCode.OK) { Content = new StringContent("""{"success":1,"data":{"sms":{"status":"ACCEPTD"}}}""") }, new(HttpStatusCode.InternalServerError) { Content = new StringContent("""{"success":1,"data":{"messageID":"A"}}""") } })
            Assert.Equal(SmsSendState.Unknown, await State(new() { Raw = () => answer }));
        // Nowy stan z numerem wiadomości: przyjęta, a stan zostaje dosłownie.
        Assert.Equal(new SmsSendResult(SmsSendState.Accepted, "FIKCYJNY1", "NOWYSTAN", 0.089m), await Provider(new() { Status = "NOWYSTAN" }).SendAsync(Message, default));
        using var stop = new CancellationTokenSource();
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => Provider(new() { Before = () => { stop.Cancel(); throw new OperationCanceledException(); } }).SendAsync(Message, stop.Token));
    }

    [Fact]
    public async Task Check_ReadsBalanceSendersAndPrice_WithoutSending()
    {
        var fake = new FakeSmsFly();
        var ready = await Provider(fake).CheckAsync(default);
        Assert.Equal((SmsReadiness.Ready, (string?)null, 12.345m, 0.09m), (ready.Readiness, ready.Problem, ready.Balance!.Value, ready.PartPrice!.Value));
        Assert.Equal(["FIRMA", "Biuro X"], ready.Senders!);
        Assert.Empty(fake.Sent);
        var refused = await Provider(fake, "zly").CheckAsync(default);
        Assert.Equal(SmsReadiness.NotPermitted, refused.Readiness);
        Assert.Contains("klucz API", refused.Problem);
        Assert.Equal(SmsReadiness.Unreachable, (await Provider(new() { Before = () => throw new HttpRequestException() }).CheckAsync(default)).Readiness);
    }

    [Fact]
    public void Checks_AreFrequentAtFirst_AndEndAfterTwoDays()
    {
        var at = new DateTimeOffset(2026, 12, 10, 9, 0, 0, TimeSpan.Zero);
        TimeSpan? Next(double minutes) => SmsSending.NextCheck(at, at.AddMinutes(minutes)) - at;
        Assert.Equal([TimeSpan.FromSeconds(30), TimeSpan.FromMinutes(2), TimeSpan.FromMinutes(10), TimeSpan.FromMinutes(40)], new[] { Next(0), Next(0.5), Next(2), Next(10) }.Select(x => x!.Value));
        Assert.Null(Next(48 * 60));
        // Powtórzenie z najdłuższym oczekiwaniem na odpowiedź mieści się w czasie, przez który serwis rozpoznaje zapytanie.
        Assert.True(SmsSending.RepeatFor + TimeSpan.FromSeconds(30) < SmsSending.RemoteMemory);
    }

    [Fact]
    public void Text_CountsPartsLikeAPhone()
    {
        Assert.Equal(new SmsLength(160, 1, false), SmsText.Measure(new('a', 160)));
        Assert.Equal(2, SmsText.Measure(new('a', 161)).Parts);
        Assert.Equal((306, 2), (SmsText.Measure(new('a', 306)).Characters, SmsText.Measure(new('a', 306)).Parts));
        Assert.Equal(3, SmsText.Measure(new('a', 307)).Parts);
        Assert.Equal(new SmsLength(70, 1, true), SmsText.Measure(new string('a', 69) + "ł"));
        Assert.Equal(2, SmsText.Measure(new string('a', 70) + "ł").Parts);
        Assert.Equal(2, SmsText.Measure("€").Characters);
        Assert.Equal("Zazolc gesla jazn ZAZOLC", SmsText.WithoutPolishLetters("Zażółć gęślą jaźń ZAŻÓŁĆ"));
        Assert.Equal("1 234,00 zł", SmsText.Clean(" 1\u00a0234,00\tzł "));
        Assert.Equal("a 1", SmsText.Clean("a\u202f1\u0007"));
    }

    private static TaxDeadline Deadline(string kind, decimal? amount, string state = TaxDeadlineStates.Open, int period = 202611, int? contact = null, string name = "listopad 2026", int day = 21) =>
        new(kind, period, contact, new(2026, 12, day), new(2026, 12, day), kind == TaxDeadlineKinds.VatPayment ? "Wpłata VAT" : "Ryczałt", name, null, amount, state, null, "");

    [Fact]
    public void Composer_NamesTaxPeriodAmountAndDay()
    {
        var (tax, vat) = (Deadline(TaxDeadlineKinds.LumpSum, 1234m, contact: 5), Deadline(TaxDeadlineKinds.VatPayment, 2500m, day: 28));
        var text = TaxSmsComposer.Text("Firma ABC", [vat, tax])!;
        Assert.Equal("Firma ABC: podatki za 11.2026. Ryczałt 1 234,00 zł do 21.12.2026, VAT 2 500,00 zł do 28.12.2026.", text);
        Assert.False(SmsText.Measure(SmsText.WithoutPolishLetters(text)).IsUnicode);
        Assert.Equal("Firma ABC: podatek za 11.2026. PIT 10,50 zł do 21.12.2026.", TaxSmsComposer.Text("Firma ABC", [Deadline(TaxDeadlineKinds.IncomeTax, 10.5m)]));
        Assert.Equal("Firma ABC: podatki. VAT za 4 kw. 2026 5,00 zł do 20.12.2026, Ryczałt za 11.2026 1 234,00 zł do 21.12.2026.",
            TaxSmsComposer.Text("Firma ABC", [tax, Deadline(TaxDeadlineKinds.VatPayment, 5m, period: 202612, name: "4. kwartał 2026", day: 20)]));
        Assert.Null(TaxSmsComposer.Text("Firma ABC", []));
    }

    [Theory]
    [InlineData(TaxDeadlineKinds.LumpSum, "10", TaxDeadlineStates.Open, null)]
    [InlineData(TaxDeadlineKinds.VatPayment, "10", TaxDeadlineStates.Overdue, null)]
    [InlineData(TaxDeadlineKinds.LumpSum, null, TaxDeadlineStates.Open, "Kwoty jeszcze nie wiadomo")]
    [InlineData(TaxDeadlineKinds.LumpSum, "0", TaxDeadlineStates.Open, "nic do zapłaty")]
    [InlineData(TaxDeadlineKinds.LumpSum, "10", TaxDeadlineStates.Done, "już zrobiony")]
    [InlineData(TaxDeadlineKinds.LumpSum, "10", TaxDeadlineStates.Marked, "już zrobiony")]
    [InlineData(TaxDeadlineKinds.Social, "10", TaxDeadlineStates.Open, "SMS dotyczy tylko")]
    public void Composer_RefusesDeadlinesWithoutAmount(string kind, string? amount, string state, string? problem)
    {
        var result = TaxSmsComposer.Problem(Deadline(kind, amount is null ? null : decimal.Parse(amount), state));
        if (problem is null) Assert.Null(result); else Assert.Contains(problem, result);
    }

    [Theory]
    [InlineData("/api/v1/installation/integrations/sms/state", true)]
    [InlineData("/api/v1/installation/integrations/sms", false)]
    [InlineData("/api/v1/companies/aaaaaaaa-0000-4000-8000-000000000001/tax-calendar/sms/state", true)]
    [InlineData("/api/v1/companies/aaaaaaaa-0000-4000-8000-000000000001/tax-calendar/sms", false)]
    [InlineData("/api/v1/companies/aaaaaaaa-0000-4000-8000-000000000001/tax-calendar", false)]
    public void StateRequests_DoNotExtendSession(string path, bool passive) => Assert.Equal(passive, Vatowiec.Api.Security.ApiSecurity.IsPassive(path));

    [Theory]
    [InlineData("FIRMA", true)]
    [InlineData("Biuro X", true)]
    [InlineData("AB", false)]
    [InlineData("ZaDlugaNazwa", false)]
    [InlineData("Żółw", false)]
    [InlineData("12345", false)]
    [InlineData(" FIRMA", false)]
    public void SenderName_FollowsRule(string name, bool valid) => Assert.Equal(valid, SmsSender.IsValid(name));
}
