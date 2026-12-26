using System.ComponentModel;
using System.Runtime.CompilerServices;
using Vatowiec.Desktop.Services;
using Vatowiec.SharedContracts;

namespace Vatowiec.Desktop.ViewModels;

// ADR-099 §4: „Wyślij do KSeF…” dla zaznaczonych faktur sprzedaży. Najpierw sprawdzenie bez zapisu, potem potwierdzenie i zlecenie; fakturę wysyła
// usługa Operations, a panel pokazuje jej stan. Ponowne zlecenie faktury będącej w drodze odrzuca serwer.
public sealed class KsefSendViewModel(IVatowiecApiClient api, Guid companyId, bool canEdit, Func<Func<Task>, Task> run, Action<string> report, Func<string, Task<bool>> confirm)
    : INotifyPropertyChanged
{
    public const string TabLabel = "Wyślij do KSeF";
    // UPO i numer w dokumencie pojawiają się chwilę po przyjęciu — tyle razy program pyta o nie jeszcze po zakończeniu wysyłki.
    public const int ExtraChecks = 24;

    private DocumentListItem[] rows = [];
    private KsefSendPreview? preview;
    private string status = "";
    private bool polling;
    private int extra;

    public event PropertyChangedEventHandler? PropertyChanged;
    public TimeSpan PollInterval { get; set; } = TimeSpan.FromSeconds(5);
    // Ekran dokumentów zamknięty — program przestaje pytać o stan; wysyłka na serwerze trwa dalej.
    public Func<bool> Closed { get; init; } = () => false;
    public Action? SessionLost { get; init; }
    // Dokumenty, których stan wysyłki się zmienił (numer KSeF na liście).
    public Func<int[], Task>? Refreshed { get; init; }
    public Task Polling { get; private set; } = Task.CompletedTask;

    public DocumentListItem[] Rows => rows;
    public KsefSendLine[] Lines { get; private set; } = [];
    public string Title => $"{TabLabel} — {DocumentBatchViewModel.Documents(rows.Length)}";
    public string[] Notes => preview is null ? [] : [.. preview.Problem is { } problem ? new[] { problem } : [], .. preview.Notes];
    public string Status { get => status; private set { status = value; Changed(); Changed(nameof(HasStatus)); } }
    public bool HasStatus => status.Length > 0;
    public bool CanCheck => canEdit && rows.Length is > 0 and <= KsefSendRequest.MaxItems;
    private KsefSendLine[] Ready => [.. Lines.Where(x => x.CanSend)];
    public bool CanSend => canEdit && preview is { Problem: null } && Ready.Length > 0;
    public string SendLabel => Ready.Length is var count and > 0 ? $"Wyślij ({count})" : "Wyślij";

    public void Show(IEnumerable<DocumentListItem> documents) { rows = [.. documents]; Changed(nameof(Title)); }

    public Task Load()
    {
        preview = null; Lines = []; Status = ""; ChangedAll();
        if (rows.Length <= KsefSendRequest.MaxItems) return Check();
        Status = $"Zaznaczono {rows.Length} dokumentów — naraz można wysłać najwyżej {KsefSendRequest.MaxItems}.";
        return Task.CompletedTask;
    }

    public Task Check() => !CanCheck ? Task.CompletedTask : run(async () =>
    {
        Accept(await api.PreviewKsefSubmissions(companyId, [.. rows.Select(x => x.Id)]));
        var ready = Ready.Length;
        Status = preview!.Problem is not null ? "" : ready == 0 ? "Żadnej z zaznaczonych faktur nie da się teraz wysłać." : $"Gotowe do wysłania: {ready} z {Lines.Length}.";
        Watch();
    });

    public Task Send() => !CanSend ? Task.CompletedTask : run(async () =>
    {
        var ready = Ready;
        var environment = preview!.Environment;
        var text = new List<string>
        {
            $"Wysłać do KSeF ({KsefText.Environment(environment)}): {DocumentBatchViewModel.Documents(ready.Length)} — {string.Join(", ", ready.Take(5).Select(x => x.Number))}{(ready.Length > 5 ? "…" : "")}?",
            environment == "Production" ? "Wysłanej faktury nie można zmienić ani wycofać — błąd poprawia tylko faktura korygująca." : "To środowisko do prób: faktura nie będzie miała skutków prawnych."
        };
        if (ready.Count(x => x.Warnings.Length > 0) is > 0 and var warned) text.Add($"Faktury z ostrzeżeniem: {warned}. Przeczytaj je w panelu przed wysłaniem.");
        if (!await confirm(string.Join(Environment.NewLine + Environment.NewLine, text))) { Status = "Nie wysłano — nic nie zostało zlecone."; return; }
        KsefSendPreview result;
        try { result = await api.CreateKsefSubmissions(companyId, new([.. ready.Select(x => new KsefSendItem(x.DocumentId, x.RowVersion))], environment)); }
        catch (Exception error) when (CellWriteQueue.IsUnknownOutcome(error) || error is ApiException { StatusCode: >= 500 })
        {
            preview = null; Lines = []; ChangedAll();
            Status = "Serwer nie odpowiedział — nie wiadomo, czy zlecenie zostało zapisane. Naciśnij „Sprawdź”: panel pokaże faktury, które są już wysyłane.";
            report(Status);
            return;
        }
        // Wiersze niewysłane teraz (z powodem) zostają w panelu.
        var sent = result.Rows.ToDictionary(x => x.DocumentId);
        Accept(result with { Rows = [.. preview.Rows.Select(x => sent.GetValueOrDefault(x.DocumentId, x))] });
        var ordered = result.Rows.Count(x => x.Submission is { IsActive: true } && x.Problem is null);
        Status = $"Zlecono wysłanie: {DocumentBatchViewModel.Documents(ordered)}." + (ordered < result.Rows.Length ? $" Nie zlecono: {result.Rows.Length - ordered} — powody są przy fakturach." : "") +
            " Wynik pokaże się tutaj i na liście dokumentów.";
        report(Status);
        Watch();
    });

    // Czekająca wysyłka — anulowanie; bez odpowiedzi KSeF od dawna — zakończenie z opisem, jak ustalono wynik.
    public Task Close(KsefSendLine line) => line is not { CanClose: true, Submission: { } submission } || !canEdit ? Task.CompletedTask : run(async () =>
    {
        var reason = line.Reason.Trim();
        if (line.NeedsReason && reason.Length < 5) { Status = "Wpisz, jak ustalono, że tej faktury nie ma w KSeF (na przykład: sprawdzono w Aplikacji Podatnika)."; return; }
        if (!await confirm(line.NeedsReason ? $"Zakończyć wysyłkę faktury {line.Number} jako niewysłaną? Zrób to tylko wtedy, gdy na pewno nie ma jej w KSeF — inaczej możesz wysłać ją drugi raz."
            : $"Anulować wysyłkę faktury {line.Number}? Jeszcze nie wyszła do KSeF.")) return;
        try { Set(await api.CloseKsefSubmission(companyId, submission.Id, new(reason.Length == 0 ? null : reason))); }
        catch (ApiException error) when (error.StatusCode is 404 or 409) { await ReadState(); Status = error.Message; return; }
        Status = $"Zakończono wysyłkę faktury {line.Number}. Naciśnij „Sprawdź”, żeby wysłać ją ponownie.";
        await (Refreshed?.Invoke([line.DocumentId]) ?? Task.CompletedTask);
    });

    // Urzędowe poświadczenie odbioru faktury — plik XML w katalogu raportów firmy.
    public Task SaveUpo(KsefSendLine line, string companyName) => line.Submission is not { HasUpo: true } submission ? Task.CompletedTask : run(async () =>
    {
        var content = await api.KsefSubmissionUpo(companyId, submission.Id);
        var directory = Directory.CreateDirectory(ReportFolders.Ksef(companyName)).FullName;
        var path = Path.Combine(directory, $"UPO {submission.KsefNumber}.xml");
        if (File.Exists(path) && !(await File.ReadAllBytesAsync(path)).AsSpan().SequenceEqual(content))
        {
            Status = $"UPO nie zapisano: w katalogu jest już inny plik o tej nazwie ({path}). Przenieś go i zapisz ponownie.";
            return;
        }
        await File.WriteAllBytesAsync(path, content);
        Status = $"Zapisano UPO: {path}";
        report(Status);
    });

    private void Accept(KsefSendPreview value)
    {
        preview = value;
        var reasons = Lines.ToDictionary(x => x.DocumentId, x => x.Reason);
        Lines = [.. value.Rows.Select(x => new KsefSendLine(x) { Reason = reasons.GetValueOrDefault(x.DocumentId, "") })];
        ChangedAll();
    }

    private bool Set(KsefSubmissionItem item)
    {
        if (Lines.FirstOrDefault(x => x.DocumentId == item.DocumentId) is not { } line) return false;
        var changed = line.Submission is not { } known || (known.Id, known.Status, known.HasUpo) != (item.Id, item.Status, item.HasUpo);
        line.Set(item);
        Changed(nameof(CanSend)); Changed(nameof(SendLabel));
        return changed;
    }

    private async Task ReadState()
    {
        int[] ids = [.. Lines.Where(x => x.Submission is not null).Select(x => x.DocumentId)];
        if (ids.Length == 0) return;
        var changed = (await api.KsefSubmissionStates(companyId, ids)).Where(Set).Select(x => x.DocumentId!.Value).ToArray();
        if (changed.Length > 0) await (Refreshed?.Invoke(changed) ?? Task.CompletedTask);
    }

    private bool IsWaiting => Lines.Any(x => x.Submission is { IsActive: true }) || extra > 0 && Lines.Any(x => x.Submission is { Status: "Accepted", HasUpo: false });

    private void Watch()
    {
        extra = ExtraChecks;
        if (!polling && Lines.Any(x => x.Submission is { IsActive: true })) Polling = Poll();
    }

    private async Task Poll()
    {
        polling = true;
        try
        {
            await BackgroundPolling.Run(Closed, () => IsWaiting, PollInterval, async () =>
            {
                await ReadState();
                if (Lines.All(x => x.Submission is not { IsActive: true })) extra--;
            }, report, "wysyłka do KSeF", SessionLost);
        }
        finally { polling = false; }
    }

    private void Changed([CallerMemberName] string? name = null) => PropertyChanged?.Invoke(this, new(name));
    private void ChangedAll() => Changed(string.Empty);
}

// Jedna faktura w panelu: czy da się wysłać, ostrzeżenia i stan wysyłki.
public sealed class KsefSendLine(KsefSendRow row) : INotifyPropertyChanged
{
    private string reason = "";
    public event PropertyChangedEventHandler? PropertyChanged;
    public int DocumentId => row.DocumentId;
    public string RowVersion => row.RowVersion;
    public string Number => row.Number is { Length: > 0 } number ? number : $"dokument nr {row.DocumentId}";
    public string Caption => row.Counterparty is { Length: > 0 } name ? $"{Number} — {name}" : Number;
    public string[] Warnings => row.Problem is null && !IsActive ? row.Warnings : [];
    public KsefSubmissionItem? Submission { get; private set; } = row.Submission;
    private bool IsActive => Submission?.IsActive == true;
    public bool CanSend => row.Problem is null && Submission is not { IsActive: true } && (Submission is not { Status: "Accepted" } accepted || accepted.Environment != "Production");
    public string State => Submission is not { } s || !IsActive && row.Problem is not null && s.Status is not "Accepted" ? row.Problem ?? "gotowa do wysłania"
        : $"{KsefText.Submission(s.Status, s.Environment)}{(s.KsefNumber is { } number ? $", numer KSeF {number}" : "")}{(s.StatusText is { Length: > 0 } text ? $". {text}" : "")}";
    // Czynna wysyłka i przyjęta faktura nie są problemem, nawet gdy drugi raz wysłać się jej nie da.
    public bool IsProblem => Submission is { Status: "Rejected" or "Failed" } || row.Problem is not null && !IsActive && Submission is not { Status: "Accepted" };
    public bool IsDone => Submission is { Status: "Accepted" };
    public bool IsPlain => !IsProblem && !IsDone;
    public bool HasUpo => Submission?.HasUpo == true;
    public bool CanClose => IsActive && Submission!.CanClose;
    public bool NeedsReason => CanClose && Submission!.Status != "Ready";
    public string CloseLabel => NeedsReason ? "Zakończ jako niewysłaną…" : "Anuluj wysyłkę";
    public string Reason { get => reason; set { reason = value ?? ""; Changed(); } }

    public void Set(KsefSubmissionItem item) { Submission = item; Changed(string.Empty); }
    private void Changed([CallerMemberName] string? name = null) => PropertyChanged?.Invoke(this, new(name));
}
