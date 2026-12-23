using System.ComponentModel;
using System.Runtime.CompilerServices;
using Vatowiec.Desktop.Services;
using Vatowiec.SharedContracts;

namespace Vatowiec.Desktop.ViewModels;

// ADR-092 §4.7: wspólny przebieg zmiany zaznaczonych dokumentów w miejscu szczegółów („Przypisz kategorie”, „Uzupełnij z kartoteki”).
// Najpierw sprawdzenie bez zapisu (ile się zmieni, co zostanie pominięte i dlaczego, o co pyta serwer), potem zapis dokument po
// dokumencie. Skutki liczy wyłącznie serwer.
public abstract class DocumentBatchViewModel(IVatowiecApiClient api, Guid companyId, bool canEdit, Func<Func<Task>, Task> run, Action<string> report,
    Func<string, Task<bool>> confirm, Func<bool> cellsSaving) : INotifyPropertyChanged
{
    public const int ShownReasons = 200;

    private sealed record Planned(DocumentListItem Row, DocumentFieldsRequest Request);

    private DocumentListItem[] rows = [];
    private Planned[]? ready;
    private DocumentQuestion[] questions = [];
    private readonly HashSet<int> written = [];
    private bool resuming;
    private string status = "";

    public event PropertyChangedEventHandler? PropertyChanged;
    // Kursor na „Zapisz” po sprawdzeniu.
    public event Action? SaveFocusRequested;
    // Zapisany dokument — nowy wiersz listy; na końcu wpisy do „Cofnij” i dokumenty pominięte.
    public Action<DocumentListItem>? Saved { get; init; }
    public Action<DocumentUndoEntry[], int[]>? Finished { get; init; }

    public DocumentListItem[] Rows { get => rows; protected set => rows = value; }
    public bool CanEdit => canEdit;
    public string Status { get => status; protected set { status = value; Changed(); Changed(nameof(HasStatus)); } }
    public bool HasStatus => status.Length > 0;
    public string[] Notes { get; private set; } = [];
    public string[] Reasons { get; private set; } = [];
    public bool HasReasons => Reasons.Length > 0;
    public bool CanCheck => canEdit && rows.Length >= Least && !resuming && HasChoice;
    public bool CanSave => canEdit && ready is { Length: > 0 };

    protected IVatowiecApiClient Api => api;
    protected Guid CompanyId => companyId;
    protected bool IsResuming => resuming;
    protected Task Run(Func<Task> work) => run(work);
    protected void Report(string text) => report(text);

    protected virtual int Least => 1;
    protected abstract bool HasChoice { get; }
    protected abstract DocumentFieldsRequest? Request(DocumentListItem row);
    // Powody pominięcia: nic do zrobienia dla dokumentu, zapis niczego by nie zmienił.
    protected abstract string NothingChosen { get; }
    protected abstract string Unchanged { get; }
    // Wyjaśnienia serwera do pokazania już przy sprawdzeniu.
    protected virtual string[] Explained(DocumentFieldsResponse response) => [];

    public static string Side(DocumentListItem row) => row.Direction == VatRegisterSides.Purchase ? VatRegisterSides.Purchase : VatRegisterSides.Sale;
    public static string Documents(int count) => $"{count} {(count == 1 ? "dokument" : count % 10 is 2 or 3 or 4 && count % 100 is not (12 or 13 or 14) ? "dokumenty" : "dokumentów")}";
    protected static string Name(DocumentListItem row) => row.Number is { Length: > 0 } number ? number : $"nr {row.Id}";

    // Zmiana wyboru albo zaznaczenia: poprzednie sprawdzenie nie opisuje już tego, co zostałoby zapisane.
    protected void Forget()
    {
        ready = null; resuming = false; questions = []; Notes = []; Reasons = []; written.Clear();
        Status = "";
        ChangedResult();
    }

    public Task Check() => !CanCheck ? Task.CompletedTask : run(async () =>
    {
        if (cellsSaving()) { Status = "Trwa zapis komórki — sprawdź ponownie za chwilę."; return; }
        List<Planned> change = [];
        List<string> skipped = [];
        List<string> explained = [];
        List<DocumentQuestion> asked = [];
        List<Planned> planned = [];
        foreach (var row in rows)
            if (Request(row) is { } request) planned.Add(new(row, request)); else skipped.Add($"{Name(row)} — {NothingChosen}");
        var done = 0;
        foreach (var part in planned.Chunk(DocumentBatchRequest.MaxItems))
        {
            Status = $"Sprawdzanie {done} z {planned.Count}…";
            var results = (await api.BatchDocuments(companyId, new([.. part.Select(x => new DocumentBatchItem(x.Row.Id, x.Request))], Preview: true))).ToDictionary(x => x.DocumentId);
            foreach (var item in part)
                switch (results.GetValueOrDefault(item.Row.Id))
                {
                    case { Questions: { } question }:
                        asked.AddRange(question.Questions);
                        change.Add(item with { Request = item.Request with { Agreement = question.Token } });
                        break;
                    case { Saved: { Undo: not null } response }:
                        change.Add(item);
                        explained.AddRange(Explained(response).Select(x => $"{Name(item.Row)} — {x}"));
                        break;
                    case { Saved: { } same }: skipped.Add($"{Name(item.Row)} — {(Explained(same) is { Length: > 0 } why ? string.Join(" ", why) : Unchanged)}"); break;
                    case { Message: { } message }: skipped.Add($"{Name(item.Row)} — {message}"); break;
                    default: skipped.Add($"{Name(item.Row)} — brak odpowiedzi o tym dokumencie"); break;
                }
            done += part.Length;
        }
        ready = [.. change]; questions = [.. asked];
        Notes = [.. Grouped(questions), .. Limited(explained)];
        Reasons = Limited(skipped);
        Status = change.Count == 0 ? "Żaden z zaznaczonych dokumentów się nie zmieni." : $"Zmieni się: {Documents(change.Count)}." + (skipped.Count > 0 ? $" Pominięte: {skipped.Count}." : "");
        ChangedResult();
        if (change.Count > 0) SaveFocusRequested?.Invoke();
    });

    // To samo pytanie dla wielu dokumentów (np. miesiąc wysłany) — jeden wiersz z liczbą dokumentów.
    private static string[] Grouped(DocumentQuestion[] list) => [.. list.GroupBy(x => x.Message).OrderByDescending(x => x.Count()).Select(x => x.Count() == 1 ? x.Key : $"{x.Key} ({Documents(x.Count())})")];
    private static string[] Limited(List<string> list) => list.Count <= ShownReasons ? [.. list] : [.. list.Take(ShownReasons), $"… i {list.Count - ShownReasons} więcej"];

    public Task Save() => !CanSave ? Task.CompletedTask : run(async () =>
    {
        if (cellsSaving()) { Status = "Trwa zapis komórki — zapisz ponownie za chwilę."; return; }
        if (questions.Length > 0 && !resuming)
        {
            var notes = Grouped(questions);
            var text = string.Join(Environment.NewLine + Environment.NewLine, [$"Zmieni się: {Documents(ready!.Length)}.", .. notes.Take(8), .. notes.Length > 8 ? new[] { $"… i {notes.Length - 8} innych pytań — pełna lista jest w panelu." } : []]);
            if (!await confirm(text)) { Status = "Nie zapisano — dokumenty są bez zmian."; return; }
        }
        var left = new Queue<Planned[]>(ready!.Chunk(DocumentBatchRequest.MaxItems));
        var all = ready!.Length;
        List<DocumentUndoEntry> undo = [];
        List<string> refused = [];
        var (resumed, saved) = (resuming, 0);
        if (!resuming) written.Clear();
        try
        {
            while (left.TryPeek(out var part))
            {
                Status = $"Zapisywanie {saved + refused.Count} z {all}…";
                var results = (await api.BatchDocuments(companyId, new([.. part.Select(x => new DocumentBatchItem(x.Row.Id, x.Request))]))).ToDictionary(x => x.DocumentId);
                left.Dequeue();
                foreach (var item in part)
                    switch (results.GetValueOrDefault(item.Row.Id))
                    {
                        case { Saved: { } response }:
                            saved++; written.Add(item.Row.Id);
                            if (response.Undo is { } back) undo.Add(new(item.Row.Id, response.Item.Number, back));
                            Saved?.Invoke(response.Item);
                            break;
                        case { Questions: not null }: refused.Add($"{Name(item.Row)} — skutki zmieniły się od sprawdzenia, sprawdź ponownie"); break;
                        case { } failure: refused.Add($"{Name(item.Row)} — {failure.Message ?? "nie zapisano"}"); break;
                        default: refused.Add($"{Name(item.Row)} — brak odpowiedzi o tym dokumencie"); break;
                    }
            }
        }
        catch (Exception error) when (CellWriteQueue.IsUnknownOutcome(error) || error is ApiException { StatusCode: >= 500 })
        {
            // Ta sama porcja z tymi samymi kluczami operacji: to, co serwer zdążył zapisać, nie zapisze się drugi raz.
            ready = [.. left.SelectMany(x => x)]; resuming = true;
            Finished?.Invoke([.. undo], []);
            Status = $"Przerwano: zapisano na pewno {saved} z {all}, o {ready.Length} serwer nie odpowiedział. Naciśnij „Zapisz”, żeby dokończyć — nic nie zapisze się dwa razy.";
            ChangedResult();
            report(Status);
            return;
        }
        catch { Finished?.Invoke([.. undo], []); throw; }
        ready = null; resuming = false; questions = [];
        var skipped = rows.Where(x => !written.Contains(x.Id)).Select(x => x.Id).ToArray();
        var summary = $"Zapisano: {Documents(written.Count)}." + (skipped.Length > 0 ? $" Pominięte: {skipped.Length}" + (refused.Count == 1 ? $" — {refused[0].TrimEnd('.')}." : ".") : "") +
            (undo.Count > 0 && !resumed ? " „Cofnij” (Ctrl+Z) cofa całą operację." : "");
        // Pominięte zostają zaznaczone — z powodami w panelu; te już sprawdzone jako pominięte mają powód ze sprawdzenia.
        string[] reasons = [.. refused.Take(ShownReasons), .. Reasons];
        Done();
        Finished?.Invoke([.. undo], skipped);
        Reasons = reasons; Notes = [];
        Status = summary;
        ChangedResult();
        report(summary);
    });

    // Po pełnym zapisie: wybór, który opisywał poprzedni stan dokumentów.
    protected virtual void Done() { }

    private void ChangedResult()
    {
        Changed(nameof(Notes)); Changed(nameof(Reasons)); Changed(nameof(HasReasons)); Changed(nameof(CanCheck)); Changed(nameof(CanSave));
    }
    protected void Changed([CallerMemberName] string? name = null) => PropertyChanged?.Invoke(this, new(name));
    protected void ChangedAll() => Changed(string.Empty);
}
