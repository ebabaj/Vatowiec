using System.Runtime.CompilerServices;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;
using System.Text.RegularExpressions;
using Vatowiec.SharedContracts;
using Vatowiec.SharedContracts.BugReports;
using Vatowiec.SharedContracts.Diagnostics;

namespace Vatowiec.Tests;

// ADR-090, krok 2: kontrakt zgłoszeń wspólny z usługą w PHP. Te same pliki (contracts/bug-reports/v1) sprawdza repozytorium
// Vatowiec.Services, dlatego przypadków nie wolno dopasowywać do wyniku jednej strony. Wyłącznie dane fikcyjne.
public sealed class BugReportContractTests
{
    private static readonly string Contract = Path.GetFullPath(Path.Combine(SourceDirectory(), "..", "..", "contracts", "bug-reports", "v1"));
    private static string SourceDirectory([CallerFilePath] string path = "") => Path.GetDirectoryName(path)!;
    private static JsonObject Read(string name) => JsonNode.Parse(File.ReadAllText(Path.Combine(Contract, name)))!.AsObject();

    [Fact]
    public void AnonymizationCases_GiveAgreedText_AndSecondPassChangesNothing()
    {
        foreach (var item in Read("anonymization.cases.json")["cases"]!.AsArray())
        {
            var name = item!["name"]!.GetValue<string>();
            var result = TextAnonymizer.Anonymize(item["input"]!.GetValue<string>(), item["known"]?.AsArray().Select(x => x!.GetValue<string>()));
            Assert.True(item["output"]!.GetValue<string>() == result.Text, $"{name}: {result.Text}");
            Assert.True(item["replaced"]!.GetValue<int>() == result.Replaced, $"{name}: {result.Replaced}");
            Assert.Empty(TextAnonymizer.Remaining(result.Text));
            Assert.Equal(result.Text, TextAnonymizer.Anonymize(result.Text).Text);
            // Usługa nie ma intl ani nazw znanych programowi, ale tekst musi przejść jej sprawdzenie czystości.
            Assert.Equal(result.Text, TextAnonymizer.Clean(result.Text));
        }
    }

    [Fact]
    public void EveryMaskingRule_HasCase()
    {
        var inputs = Read("anonymization.cases.json")["cases"]!.AsArray().Select(x => TextAnonymizer.Clean(x!["input"]!.GetValue<string>())).ToArray();
        foreach (var rule in Read("rules.json")["masked"]!.AsArray())
            Assert.True(inputs.Any(x => Regex.IsMatch(x, rule!["pattern"]!.GetValue<string>(), RegexOptions.CultureInvariant)), rule!["id"]!.GetValue<string>());
    }

    [Fact]
    public void SuspiciousText_IsOnlyPointedOut_AndReplacedOnRequest()
    {
        foreach (var item in Read("anonymization.cases.json")["suspicious"]!.AsArray())
        {
            var input = item!["input"]!.GetValue<string>();
            Assert.Equal(input, TextAnonymizer.Anonymize(input).Text);
            Assert.Equal(item["rules"]!.AsArray().Select(x => x!.GetValue<string>()), TextAnonymizer.Suspicious(input).Select(x => x.RuleId));
            Assert.Equal(item["output"]!.GetValue<string>(), TextAnonymizer.ReplaceSuspicious(input));
        }
    }

    [Fact]
    public void KnownValues_AreReplacedRegardlessOfCaseAndLineBreak()
    {
        var result = TextAnonymizer.Anonymize("Firma PRZYKŁAD\nTestowy i Przykładowa", ["Przykład Testowy"]);
        Assert.Equal("Firma [nazwa] i Przykładowa", result.Text);
    }

    // Wzorce muszą działać w .NET i PCRE: bez skrótów, których znaczenie zależy od silnika i trybu Unicode.
    [Fact]
    public void Patterns_UseOnlySyntaxCommonToDotNetAndPcre()
    {
        var rules = Read("rules.json");
        var patterns = rules["masked"]!.AsArray().Concat(rules["suspicious"]!.AsArray()).Select(x => x!["pattern"]!.GetValue<string>())
            .Concat(Properties(Read("report.schema.json")).Select(x => x.Value["pattern"]?.GetValue<string>()).OfType<string>()).ToArray();
        Assert.All(patterns, x => Assert.DoesNotMatch(@"\\[dDsSwWbBhHvVRXZzAGK]|\(\?<[A-Za-z]|\(\?>|[*+?}]\+", x));
    }

    [Fact]
    public void LongText_IsAnonymizedQuickly()
    {
        string[] samples = [new('a', 4000), new('1', 4000), string.Concat(Enumerable.Repeat("1 ", 2000)), string.Concat(Enumerable.Repeat("a/", 2000)),
            string.Concat(Enumerable.Repeat(@"C:\a", 1000)), string.Concat(Enumerable.Repeat("a:", 2000)), string.Concat(Enumerable.Repeat("-----BEGIN A-----", 235)), string.Concat(Enumerable.Repeat("a@a.", 1000))];
        TextAnonymizer.Anonymize("rozgrzewka");
        foreach (var sample in samples)
        {
            var watch = System.Diagnostics.Stopwatch.StartNew();
            TextAnonymizer.Anonymize(sample);
            TextAnonymizer.Suspicious(sample);
            Assert.True(watch.Elapsed < TimeSpan.FromSeconds(1), $"{sample[..8]}: {watch.Elapsed}");
        }
    }

    [Fact]
    public void RejectedReports_GiveAgreedViolations_WithoutValues()
    {
        foreach (var item in Read("rejected.cases.json")["cases"]!.AsArray())
        {
            var expected = item!["violations"]!.AsArray().Select(x => (x!["path"]!.GetValue<string>(), x["kind"]!.GetValue<string>()));
            Assert.True(expected.SequenceEqual(BugReportSchema.Validate(item["report"]).Select(x => (x.Path, x.Kind))), item["name"]!.GetValue<string>());
        }
    }

    // Zamknięta lista pól: każde pole diagnostyczne musi mieć wzór, listę wartości albo zakres, a tekst — także limit.
    [Fact]
    public void EveryDiagnosticField_IsBounded()
    {
        var properties = Properties(Read("report.schema.json")).ToArray();
        Assert.NotEmpty(properties);
        foreach (var (path, field) in properties)
        {
            if (field["$ref"] is not null) continue;
            var bounded = field["type"]!.GetValue<string>() switch
            {
                "string" => field["const"] is not null || field["enum"] is not null || (field["maxLength"] is not null && (field["pattern"] is not null || field["x-freeText"] is not null)),
                "integer" => field["minimum"] is not null && field["maximum"] is not null,
                "array" => field["maxItems"] is not null,
                _ => field["additionalProperties"]?.GetValue<bool>() == false
            };
            Assert.True(bounded, path);
            // Tekst dowolny wolno wpisać tylko w polach formularza, nigdy w diagnostyce.
            if (field["x-freeText"] is not null) Assert.DoesNotContain('/', path);
            if (field["pattern"]?.GetValue<string>() is { } pattern) Assert.True(pattern.StartsWith('^') && pattern.EndsWith('$'), path);
        }
    }

    private static IEnumerable<(string Path, JsonObject Value)> Properties(JsonObject schema, string path = "")
    {
        IEnumerable<(string, JsonNode?)> children = [.. (schema["properties"] as JsonObject ?? []).Select(x => (path.Length == 0 ? x.Key : path + "/" + x.Key, x.Value)),
            .. (schema["$defs"] as JsonObject ?? []).Select(x => ("$defs/" + x.Key, x.Value)), (path + "/[]", schema["items"])];
        foreach (var (name, child) in children)
        {
            if (child is not JsonObject value) continue;
            yield return (name, value);
            foreach (var nested in Properties(value, name)) yield return nested;
        }
    }

    [Theory]
    [InlineData("minimal")]
    [InlineData("full")]
    [InlineData("hostile-text")]
    [InlineData("server-unavailable")]
    public void ReferenceReport_IsValid_AndRendersExactlyAsAgreed(string name)
    {
        var request = Read($"reports/{name}.request.json");
        Assert.Empty(BugReportSchema.Validate(request));
        Assert.All(BugReportSchema.FreeTextFields, x => Assert.Empty(TextAnonymizer.Remaining(request[x]?.GetValue<string>() ?? "")));
        var rendered = BugReportRenderer.Render(request);
        var body = Path.Combine(Contract, "reports", name + ".body.md");
        // Nowe zgłoszenie wzorcowe: pierwszy przebieg zapisuje treść do przejrzenia i nie zalicza testu.
        if (!File.Exists(body)) { File.WriteAllText(body, rendered.Body, new UTF8Encoding(false)); Assert.Fail($"Zapisano {body}; previewSha256 = {rendered.PreviewSha256}"); }
        Assert.Equal(File.ReadAllText(body), rendered.Body);
        Assert.Equal(request["title"]!.GetValue<string>(), rendered.Title);
        Assert.Equal(request["previewSha256"]!.GetValue<string>(), rendered.PreviewSha256);
        Assert.DoesNotContain('\r', rendered.Body);
    }

    [Fact]
    public void UserText_CannotLeaveCodeBlock_OrForgeMarker()
    {
        var body = BugReportRenderer.Render(Read("reports/hostile-text.request.json")).Body;
        var outside = new StringBuilder();
        string? fence = null;
        foreach (var line in body.Split('\n'))
        {
            if (fence is null && Regex.Match(line, "^(`{3,})(text|json)$") is { Success: true } open) fence = open.Groups[1].Value;
            else if (fence is not null && Regex.IsMatch(line, $"^`{{{fence.Length},}} *$")) fence = null;
            else if (fence is null) outside.Append(line).Append('\n');
            Assert.True(BugReportSchema.Length(line) <= 100);
        }
        Assert.Null(fence);
        Assert.DoesNotContain("ktos", outside.ToString());
        Assert.DoesNotContain("<script", outside.ToString());
        Assert.Equal(1, Regex.Count(outside.ToString(), "<!-- vatowiec-report/1 id="));
        Assert.EndsWith("<!-- vatowiec-report/1 id=00000000-0000-4000-8000-000000000003 -->\n", body);
    }

    [Fact]
    public void Fingerprint_IgnoresLinesAndVersion_ButNotPlaceOfError()
    {
        var diagnostics = Read("reports/full.request.json")["diagnostics"]!.AsObject();
        var original = BugReportRenderer.Fingerprint(diagnostics);
        Assert.Matches("^[0-9a-f]{16}$", original);
        var later = diagnostics.DeepClone().AsObject();
        later["client"]!["version"] = "9.9.9"; later["error"]!["serverFrames"]![1]!["line"] = 999; later["error"]!["correlationId"] = "0HNZZZZZZZZ99:00000001";
        Assert.Equal(original, BugReportRenderer.Fingerprint(later));
        later["error"]!["serverFrames"]![1]!["method"] = "Vatowiec.Inne.Miejsce";
        Assert.NotEqual(original, BugReportRenderer.Fingerprint(later));
        Assert.Null(BugReportRenderer.Fingerprint([]));
    }

    [Fact]
    public void Diagnostics_OutsideAllowedPatterns_AreDropped_AndRestStays()
    {
        var json = BugReportContract.ToJson(new(new("0.1.3", "niepoprawny", "inny"), new(null, null, null), new(3, "nazwa firmy", null),
            new("Komputer JANA", "X64", ".NET 10.0.1"), "Firma Przykład", "Firma Przykład 12", "timer", new(null, "Nie znaleziono faktury 12", 503, null, "GET /api/v1/companies/7/kpir", null,
                ["System.Exception", "tekst z 0000000019"], null, [new("Vatowiec.A.B", "C:/Users/jan/Plik.cs", 5), new("zła nazwa metody")])));
        Assert.Equal("""{"client":{"version":"0.1.3"},"database":{"schema":3},"system":{"architecture":"X64","runtime":".NET 10.0.1"},"error":{"httpStatus":503,"exceptionTypes":["System.Exception"],"serverFrames":[{"method":"Vatowiec.A.B","line":5}]}}""",
            json.ToJsonString());
    }

    [Fact]
    public void StackTrace_HasTypesMethodsAndRepositoryFiles_ButNeverExceptionText()
    {
        const string secret = "Faktura dla Przykład NIP 0000000019";
        Exception caught;
        try { Outer(secret); throw new InvalidOperationException("nieosiągalne"); }
        catch (ApplicationException error) { caught = error; }

        Assert.Equal(["System.ApplicationException", "System.FormatException"], SafeStackTrace.Types(caught));
        var frames = SafeStackTrace.Frames(caught);
        // Kod testów nie leży w src/, więc ma metody bez plików; nazwy kompilatora są rozwinięte.
        Assert.Contains(frames, x => x.Method == "Vatowiec.Tests.BugReportContractTests.Outer.Local");
        Assert.Contains(frames, x => x.Method == "Vatowiec.Tests.BugReportContractTests.Outer (lambda)");
        var json = JsonSerializer.Serialize(new { types = SafeStackTrace.Types(caught), frames });
        Assert.DoesNotContain("0000000019", json);
        Assert.DoesNotContain("Przykład", json);
        Assert.DoesNotContain(":\\\\", json);
    }

    private static void Outer(string text)
    {
        string[] values = [text];
        void Local(string x) => throw new FormatException(x);
        try { _ = values.Select(x => { Local(x); return 0; }).ToArray(); }
        catch (FormatException inner) { throw new ApplicationException(text, inner); }
    }

    [Fact]
    public async Task StackTrace_OfAsyncMethod_HasSourceNameFileAndLine()
    {
        using var api = new Desktop.Services.VatowiecApiClient(new HttpClient(new FailingHandler()) { BaseAddress = new("https://api.invalid/") });
        var error = await Assert.ThrowsAsync<HttpRequestException>(() => api.Companies());
        var frames = SafeStackTrace.Frames(error);
        Assert.Contains(frames, x => x is { Method: "Vatowiec.Desktop.Services.VatowiecApiClient.Send", File: "src/Desktop/Services/VatowiecApiClient.cs", Line: > 0 });
        Assert.All(frames, x => Assert.DoesNotContain("MoveNext", x.Method));
        // Każda ramka programu przechodzi wzór kontraktu.
        var kept = BugReportContract.ToJson(new(Error: new(null, null, null, null, null, null, null, frames, null)))["error"]!["clientFrames"]!.AsArray();
        Assert.Equal(frames.Length, kept.Count);
    }

    private sealed class FailingHandler : HttpMessageHandler
    {
        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken ct) => throw new HttpRequestException("tekst z 0000000019");
    }

    [Theory]
    [InlineData(@"D:\Praca\Vatowiec\src\Desktop\App.cs", "src/Desktop/App.cs")]
    [InlineData("/_/src/Server/Api/Program.cs", "src/Server/Api/Program.cs")]
    [InlineData(@"C:\Users\jan.testowy\Plik.cs", null)]
    [InlineData(@"D:\src\Jan Testowy\Plik.cs", null)]
    [InlineData(null, null)]
    public void StackTrace_File_IsRelativeToRepository(string? path, string? expected) => Assert.Equal(expected, SafeStackTrace.RepositoryFile(path));

    [Fact]
    public void ProductVersion_HasCommitAndBuildKind_AndTravelsInHeader()
    {
        var version = ProductVersionInfo.Of(typeof(ProductVersionInfo).Assembly);
        Assert.Equal(ProductVersionInfo.Development, version.Build);
        if (version.SourceCommit is { } commit) Assert.Matches("^[0-9a-f]{40}$", commit);
        Assert.Equal(version with { BuiltAtUtc = null }, ProductVersionInfo.FromHeader(version.ToHeader()));
        Assert.Null(ProductVersionInfo.FromHeader("0.1.3 (44626b6)")); Assert.Null(ProductVersionInfo.FromHeader(null));
        Assert.Equal(new("0.1.3", 3, null), ProductVersionInfo.FromHeader("0.1.3 - nieznany"));
    }
}
