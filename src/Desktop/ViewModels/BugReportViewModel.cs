using System.ComponentModel;
using System.Runtime.InteropServices;
using System.Text.Json.Nodes;
using Avalonia.Media;
using Vatowiec.Desktop.Services;
using Vatowiec.SharedContracts;
using Vatowiec.SharedContracts.BugReports;
using Vatowiec.SharedContracts.Diagnostics;

namespace Vatowiec.Desktop.ViewModels;

/// <summary>Dane z serwera API do zgłoszenia; brak odpowiedzi zostawia puste pola.</summary>
public sealed record BugReportServerInfo(ServerAboutResponse? About = null, string? CompanyMigration = null, ServerErrorResponse? Error = null);

/// <summary>Wszystko, co formularz dostaje od programu. Bez firmy, dokumentu ani treści wyjątku.</summary>
public sealed record BugReportSource(ProductVersionInfo Client, string? Screen, CapturedError? Error, string[] KnownValues,
    ProductVersionInfo? LastKnownServer, Func<Task<BugReportServerInfo>> ReadServer, IBugReportSender? Sender = null, string? Place = null, string? OpenedFrom = null,
    string? Trail = null, string? ShownMessage = null);

public sealed record BugReportLine(string Label, string Value);

/// <summary>
/// ADR-090: formularz „Zgłoś błąd”. Pokazuje dokładny tytuł i treść zgłoszenia po anonimizacji; użytkownik zatwierdza podgląd
/// i wysyła go albo kopiuje. Z internetem łączy się wyłącznie <see cref="Send"/>, po wybraniu „Wyślij”; nic nie ponawia się samo.
/// </summary>
public sealed class BugReportViewModel(BugReportSource source) : INotifyPropertyChanged
{
    public const string IssuesUrl = "https://github.com/ebabaj/Vatowiec/issues/new";
    public static readonly Uri SecurityUrl = new("https://github.com/ebabaj/Vatowiec/security");
    public static readonly Uri PrivacyUrl = new("https://services.tenjin.eu/prywatnosc.html");

    private static readonly Dictionary<string, string> Labels = new()
    {
        ["title"] = "Tytuł",
        ["description"] = "Opis problemu",
        ["steps"] = "Kroki prowadzące do błędu",
        ["expected"] = "Oczekiwane działanie",
        ["errorMessage"] = "Treść komunikatu"
    };

    private string reportId = Guid.NewGuid().ToString("D");
    // Wysłany identyfikator jest na stałe związany z tą treścią (§9.2).
    private string? attemptedPreview, previousReportId;
    private bool sending, unsettled;
    private BugReportSendResult? created;
    private BugReportServerInfo server = new();
    private string title = "", description = "", steps = source.Trail ?? "", expected = "";
    private string errorMessage = TextAnonymizer.Anonymize(source.Error?.Message ?? source.ShownMessage, source.KnownValues).Text;
    private bool includeDiagnostics = true, includeErrorMessage, approved, loading, started;
    private string? copiedPreview;

    public event PropertyChangedEventHandler? PropertyChanged;

    public string ReportTitle { get => title; set { title = value ?? ""; Rebuild(); } }
    public string Description { get => description; set { description = value ?? ""; Rebuild(); } }
    public string Steps { get => steps; set { steps = value ?? ""; Rebuild(); } }
    public string Expected { get => expected; set { expected = value ?? ""; Rebuild(); } }
    public string ErrorMessage { get => errorMessage; set { errorMessage = value ?? ""; Rebuild(); } }
    public bool HasErrorMessage => source.Error is not null || source.ShownMessage is not null;
    /// <summary>Kroki wpisane przez program z drogi użytkownika — do poprawienia albo usunięcia.</summary>
    public bool HasTrail => !string.IsNullOrEmpty(source.Trail);
    public bool IncludeDiagnostics { get => includeDiagnostics; set { includeDiagnostics = value; Rebuild(); } }
    // Komunikat może zawierać nazwę kontrahenta albo numer faktury — dołącza go tylko świadoma decyzja użytkownika.
    public bool IncludeErrorMessage { get => includeErrorMessage; set { includeErrorMessage = value; Rebuild(); } }

    public static int TitleLimit => BugReportSchema.MaxLength("title");
    public static int DescriptionLimit => BugReportSchema.MaxLength("description");
    public static int StepsLimit => BugReportSchema.MaxLength("steps");
    public static int ExpectedLimit => BugReportSchema.MaxLength("expected");
    public static int ErrorMessageLimit => BugReportSchema.MaxLength("errorMessage");

    public RenderedBugReport Preview { get; private set; } = new("", "");
    public JsonObject Report { get; private set; } = [];
    public BugReportLine[] DiagnosticLines { get; private set; } = [];
    public SuspiciousText[] Suspicious { get; private set; } = [];
    public string Problems { get; private set; } = "";
    public bool HasProblems => Problems.Length > 0;
    public bool IsLoading => loading;
    private int replaced;
    public string ReplacedText => replaced == 0 ? "" : $"Program zastąpił oznaczeniami fragmenty tekstu: {replaced}. Sprawdź podgląd.";
    public bool HasReplaced => replaced > 0;
    public bool HasSuspicious => Suspicious.Length > 0;
    public string SuspiciousHint => !HasSuspicious ? "" :
        "To mogą być dane poufne: " + string.Join(", ", Suspicious.Take(10).Select(x => $"„{x.Value}”")) + (Suspicious.Length > 10 ? "…" : "") + ". Zamień je albo zostaw świadomie.";
    public string Status { get; private set; } = "";
    public MessageTone StatusTone { get; private set; }
    public IBrush StatusBrush => MessageTones.Brush(StatusTone);

    public bool HasSender => source.Sender is not null;
    public bool IsSending => sending;
    /// <summary>Nieustalony wynik blokuje treść: ponowienie musi dotyczyć dokładnie tego samego zgłoszenia.</summary>
    public bool IsUnsettled => unsettled;
    public bool CanEdit => !sending && !unsettled;
    public Uri? IssueUrl => created is { Url: { } url } ? new(url) : null;
    public bool HasIssue => created is not null;
    public string Hint => HasSender ? "Formularz łączy się z internetem dopiero po wybraniu „Wyślij zgłoszenie”."
        : "Ta wersja programu nie wysyła zgłoszeń. Skopiuj zgłoszenie i wklej je na GitHubie albo przekaż autorowi. Formularz nie łączy się z internetem.";

    /// <summary>Zatwierdzenie dotyczy dokładnie pokazanej treści — każda jej zmiana je kasuje.</summary>
    public bool Approved
    {
        get => approved;
        set { approved = value && CanApprove; Changed(); }
    }
    public bool CanApprove => started && !loading && !HasProblems;
    public bool CanCopy => CanApprove && approved;
    public bool CanSend => HasSender && CanCopy && !sending && created is null;
    public string CopyText => Preview.Title + "\n\n" + Preview.Body;
    public bool HasUnsavedText => created is null && copiedPreview != Preview.PreviewSha256 && new[] { title, description, steps == source.Trail ? "" : steps, expected }.Any(x => x.Trim().Length > 0);

    // Działania okna podaje widok (schowek i zamknięcie należą do niego).
    public Func<string, Task<bool>>? CopyToClipboard { get; set; }
    public Action? Close { get; set; }
    public Func<string, Task<bool>>? Confirm { get; set; }
    public string CloseQuestion => unsettled ? "Nie wiadomo, czy zgłoszenie powstało. Po zamknięciu nie będzie można tego sprawdzić z programu. Zamknąć formularz?"
        : "Zamknąć formularz? Wpisana treść zgłoszenia zostanie utracona.";
    public Action<Func<Task>>? RunAction { get; set; }
    public WorkspaceOperation[] Operations =>
    [
        new("Zamień podejrzane fragmenty", new WorkspaceCommand(ReplaceSuspicious, () => HasSuspicious && CanEdit), "BugReportReplace",
            Hint: "Zastępuje kwoty, numery dokumentów i nazwy firm oznaczeniami, np. [kwota]"),
        .. SendOperations(),
        new("Kopiuj zgłoszenie", new WorkspaceCommand(() => RunAction?.Invoke(Copy), () => CanCopy), "BugReportCopy", Gap: !HasSender,
            Hint: CanCopy ? null : "Najpierw uzupełnij wymagane pola i zatwierdź podgląd"),
        new("Zamknij", new WorkspaceCommand(() => Close?.Invoke(), () => true), "BugReportClose", Gap: true, IsClose: true)
    ];

    private WorkspaceOperation[] SendOperations()
    {
        if (!HasSender) return [];
        var hint = CanSend || sending || created is not null ? null : "Najpierw uzupełnij wymagane pola i zatwierdź podgląd";
        var send = new WorkspaceOperation(unsettled ? "Sprawdź ponownie" : "Wyślij zgłoszenie", new WorkspaceCommand(() => RunAction?.Invoke(Send), () => CanSend), "BugReportSend", Gap: true,
            Hint: unsettled ? "Pyta usługę o to samo zgłoszenie. Nie utworzy drugiego" : hint);
        return !unsettled ? [send] : [send, new("Wyślij jako nowe…", new WorkspaceCommand(() => RunAction?.Invoke(StartAsNew), () => !sending), "BugReportSendAsNew",
            Hint: "Przygotowuje nowe zgłoszenie z tą samą treścią. Może powstać duplikat")];
    }

    /// <summary>Wysyła zatwierdzone zgłoszenie albo sprawdza nieustalone. Zawsze z tym samym identyfikatorem i treścią.</summary>
    public async Task Send()
    {
        if (!CanSend || source.Sender is not { } sender) return;
        var (report, sha) = (Report.DeepClone().AsObject(), Preview.PreviewSha256);
        (sending, attemptedPreview) = (true, sha);
        Say(unsettled ? "Sprawdzanie zgłoszenia…" : "Wysyłanie zgłoszenia…", MessageTone.Info);
        // Nieoczekiwany wyjątek też zostawia wynik nieustalony.
        var result = new BugReportSendResult(BugReportSendStatus.Unknown);
        try { result = await sender.Send(report); }
        finally { sending = false; Settle(result); }
    }

    private void Settle(BugReportSendResult result)
    {
        switch (result.Status)
        {
            case BugReportSendStatus.Created:
                (created, unsettled, previousReportId) = (result, false, null);
                Say($"Dziękujemy. Zgłoszenie ma numer {result.Number}.", MessageTone.Info);
                return;
            case BugReportSendStatus.Unknown:
                unsettled = true;
                Say("Wynik nieustalony: zgłoszenie mogło powstać. Wybierz „Sprawdź ponownie” — to nie utworzy drugiego zgłoszenia.", MessageTone.Warning);
                return;
            case BugReportSendStatus.NotSent when unsettled:
                Say("Nie można połączyć się z usługą zgłoszeń. Nadal nie wiadomo, czy zgłoszenie powstało. Spróbuj później.", MessageTone.Warning);
                return;
            case BugReportSendStatus.NotSent:
                Say("Nie wysłano: brak połączenia z usługą zgłoszeń. Treść zostaje w formularzu. Wyślij ponownie albo skopiuj zgłoszenie.", MessageTone.Error);
                return;
        }
        // Te odmowy usługa podaje dopiero po sprawdzeniu identyfikatora, więc wcześniejsza próba na pewno niczego nie utworzyła.
        if (unsettled && result.Code is not ("busy" or "github_refused" or "rate_limited"))
        {
            Say("Usługa nie mogła sprawdzić zgłoszenia. Nadal nie wiadomo, czy powstało. Spróbuj później.", MessageTone.Warning);
            return;
        }
        unsettled = false;
        Say("Nie wysłano. " + Refusal(result), MessageTone.Error);
    }

    private static string Refusal(BugReportSendResult result)
    {
        var later = result.RetryAfter is { } wait && wait > TimeSpan.Zero ? $" Spróbuj ponownie za {Duration(wait)}." : " Spróbuj później.";
        return result.Code switch
        {
            "sensitive_data" => "Usługa wykryła dane poufne: " + string.Join(", ", (result.Fields ?? []).Select(x =>
                $"{Labels.GetValueOrDefault(x.Path, "Zgłoszenie")} {TextAnonymizer.MaskOf(x.Kind)}".TrimEnd()).Distinct()) + ". Usuń je i zatwierdź podgląd ponownie.",
            "rate_limited" => "Przekroczono limit zgłoszeń." + later,
            "paused" => "Autor wstrzymał przyjmowanie zgłoszeń. Skopiuj zgłoszenie albo spróbuj później.",
            "busy" => "Usługa przyjmuje teraz inne zgłoszenie." + later,
            "github_refused" => "GitHub nie przyjął zgłoszenia." + later,
            "unsupported_contract" => "Ta wersja programu jest za stara dla usługi zgłoszeń. Zaktualizuj program albo skopiuj zgłoszenie.",
            _ => "Usługa odrzuciła zgłoszenie. Skopiuj je i przekaż autorowi."
        };
    }

    private static string Duration(TimeSpan wait) => wait.TotalMinutes < 1 ? $"{Math.Ceiling(wait.TotalSeconds)} s"
        : wait.TotalMinutes <= 90 ? $"{Math.Ceiling(wait.TotalMinutes)} min" : $"{Math.Ceiling(wait.TotalHours)} godz.";

    /// <summary>Nowe zgłoszenie po nieustalonym wyniku: nowy identyfikator ze wskazaniem poprzedniego i ponowne zatwierdzenie treści.</summary>
    public async Task StartAsNew()
    {
        if (!unsettled || sending || Confirm is not { } confirm) return;
        if (!await confirm("Poprzednie zgłoszenie mogło już powstać, więc w internecie mogą być dwa takie same. Przygotować nowe zgłoszenie?")) return;
        if (!unsettled || sending) return;
        (previousReportId, unsettled) = (reportId, false);
        NewReportId();
        Rebuild();
        Say("Nowe zgłoszenie jest gotowe. Sprawdź podgląd, zatwierdź go i wyślij.", MessageTone.Info);
    }

    private void NewReportId() => (reportId, attemptedPreview, created) = (Guid.NewGuid().ToString("D"), null, null);

    private void Say(string text, MessageTone tone)
    {
        (Status, StatusTone) = (text, tone);
        Changed();
    }

    /// <summary>Uzupełnia dane serwera. Formularz działa od razu, także gdy serwer nie odpowiada.</summary>
    public async Task Load()
    {
        started = loading = true;
        Rebuild();
        try { server = await source.ReadServer(); }
        finally { loading = false; Rebuild(); }
    }

    public async Task Copy()
    {
        if (!CanCopy || CopyToClipboard is not { } copy) return;
        var preview = Preview;
        if (await copy(CopyText))
        {
            copiedPreview = preview.PreviewSha256;
            Say("Skopiowano zgłoszenie. Wklej je na stronie " + IssuesUrl + " albo przekaż autorowi programu.", MessageTone.Info);
        }
        else Say("Nie udało się skopiować do schowka. Zaznacz tekst podglądu i skopiuj go ręcznie (Ctrl+C).", MessageTone.Error);
    }

    public void ReportFailure()
    {
        Say(unsettled ? "Wynik nieustalony: zgłoszenie mogło powstać. Wybierz „Sprawdź ponownie”." : "Nie wykonano operacji. Treść zgłoszenia pozostała w formularzu.",
            unsettled ? MessageTone.Warning : MessageTone.Error);
    }

    public void ReplaceSuspicious()
    {
        string Replace(string text) => TextAnonymizer.ReplaceSuspicious(TextAnonymizer.Anonymize(text, source.KnownValues).Text);
        (title, description, steps, expected, errorMessage) = (Replace(title), Replace(description), Replace(steps), Replace(expected), Replace(errorMessage));
        Rebuild();
    }

    private void Rebuild()
    {
        if (sending || unsettled) return; // treść jest zablokowana do ustalenia wyniku
        replaced = 0;
        var report = new JsonObject { ["contract"] = BugReportContract.Version, ["reportId"] = reportId };
        if (previousReportId is not null) report["previousReportId"] = previousReportId;
        report["title"] = Anonymize(TextAnonymizer.CleanLine(title));
        report["description"] = Anonymize(description);
        Optional("steps", steps);
        Optional("expected", expected);
        if (includeErrorMessage && HasErrorMessage) Optional("errorMessage", errorMessage);
        var diagnostics = BugReportContract.ToJson(Diagnostics());
        DiagnosticLines = Describe(diagnostics);
        if (includeDiagnostics) report["diagnostics"] = diagnostics;
        var preview = BugReportRenderer.Render(report);
        if (attemptedPreview is not null && attemptedPreview != preview.PreviewSha256)
        {
            // Zmieniona treść to inne zgłoszenie — także po wysłaniu poprzedniego.
            NewReportId();
            report["reportId"] = reportId;
            preview = BugReportRenderer.Render(report);
        }
        report["previewSha256"] = preview.PreviewSha256;

        var texts = BugReportSchema.FreeTextFields.Select(x => (Name: x, Text: report[x]?.GetValue<string>() ?? "")).ToArray();
        Problems = string.Join(Environment.NewLine, BugReportSchema.Validate(report).Select(Describe)
            .Concat(texts.Where(x => TextAnonymizer.Remaining(x.Text).Length > 0).Select(x => Labels[x.Name] + ": usuń numery, adresy i hasła — program nie zdołał ich zastąpić.")));
        Suspicious = [.. texts.SelectMany(x => TextAnonymizer.Suspicious(x.Text)).Distinct()];
        if (preview.PreviewSha256 != Preview.PreviewSha256) { approved = false; Status = ""; }
        approved &= CanApprove;
        (Report, Preview) = (report, preview);
        Changed();

        string Anonymize(string text)
        {
            var result = TextAnonymizer.Anonymize(text, source.KnownValues);
            replaced += result.Replaced;
            return result.Text;
        }
        void Optional(string name, string text) { if (Anonymize(text) is { Length: > 0 } clean) report[name] = clean; }
    }

    private static string Describe(BugReportViolation violation)
    {
        var label = Labels.GetValueOrDefault(violation.Path, "Zgłoszenie");
        return violation.Kind switch
        {
            "minLength" or "required" => $"{label}: wpisz co najmniej {BugReportSchema.MinLength(violation.Path)} znaków.",
            "maxLength" => $"{label}: najwyżej {BugReportSchema.MaxLength(violation.Path)} znaków po anonimizacji.",
            _ => label + ": niedozwolona wartość."
        };
    }

    private BugReportDiagnostics Diagnostics()
    {
        var client = source.Client;
        var about = server.About;
        var serverProgram = about is not null ? new BugReportProgram(about.ServerVersion, about.SourceCommit, about.Build, BugReportProgram.Current)
            : source.LastKnownServer is { } last ? new(last.Version, last.SourceCommit, last.Build, BugReportProgram.LastKnown) : null;
        var error = source.Error?.Details;
        if (error is not null && server.Error is { } remote)
            error = error with
            {
                OccurredAtUtc = BugReportContract.FormatUtc(remote.OccurredAtUtc),
                Operation = remote.Operation ?? error.Operation,
                ExceptionTypes = remote.ExceptionTypes,
                SqlNumber = remote.SqlNumber,
                ServerFrames = remote.Frames
            };
        return new(new(client.Version, client.SourceCommit, client.Build), serverProgram,
            new(about?.SchemaVersion ?? source.LastKnownServer?.SchemaVersion, about?.SystemMigration, server.CompanyMigration),
            new(RuntimeInformation.OSDescription, RuntimeInformation.OSArchitecture.ToString(), RuntimeInformation.FrameworkDescription), source.Screen, source.Place, source.OpenedFrom, error);
    }

    private static BugReportLine[] Describe(JsonObject diagnostics)
    {
        string? Text(params string[] path)
        {
            JsonNode? at = diagnostics;
            foreach (var name in path) at = at?[name];
            return at switch { null => null, JsonArray list => string.Join(" ← ", list.Select(x => x!.ToString())), _ => at.ToString() };
        }
        string? Program(string name) => Text(name, "version") is not { } version ? null :
            string.Join(", ", new[] { version, Text(name, "commit") is { } commit ? "commit " + commit[..7] : null, Kind(Text(name, "build")),
                Text(name, "source") == BugReportProgram.LastKnown ? "ostatnia znana" : null }.OfType<string>());
        string? Frames(string name) => diagnostics["error"]?[name] is JsonArray frames ? $"{frames.Count} — nazwy metod, pliki i wiersze kodu" : null;
        (string Label, string? Value)[] lines =
        [
            ("Miejsce w programie", Text("place")), ("Formularz otwarto przez", BugReportRenderer.OpenedFrom(Text("openedFrom"))),
            ("Wersja programu", Program("client")), ("Wersja serwera", Program("server")), ("Wersja bazy", Text("database", "schema")),
            ("Ostatnia migracja bazy systemowej", Text("database", "systemMigration")), ("Ostatnia migracja bazy firmy", Text("database", "companyMigration")),
            ("System", string.Join(", ", new[] { Text("system", "os"), Text("system", "architecture"), Text("system", "runtime") }.OfType<string>())),
            ("Nazwa techniczna ekranu", Text("screen")), ("Czas błędu (UTC)", Text("error", "occurredAtUtc")), ("Kod błędu", Text("error", "code")), ("Kod HTTP", Text("error", "httpStatus")),
            ("Numer błędu SQL", Text("error", "sqlNumber")), ("Operacja", Text("error", "operation")), ("Identyfikator żądania", Text("error", "correlationId")),
            ("Rodzaj błędu", Text("error", "exceptionTypes")), ("Stos wywołań programu", Frames("clientFrames")), ("Stos wywołań serwera", Frames("serverFrames"))
        ];
        return [.. lines.Where(x => !string.IsNullOrEmpty(x.Value)).Select(x => new BugReportLine(x.Label, x.Value!))];
    }

    private static string? Kind(string? build) => build switch
    {
        ProductVersionInfo.Development => "kompilacja programisty",
        ProductVersionInfo.ReleaseModified => "wydanie ze zmianami poza repozytorium",
        _ => null
    };

    private void Changed() => PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(string.Empty));
}
