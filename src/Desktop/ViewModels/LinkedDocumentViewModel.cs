using System.ComponentModel;
using System.Runtime.CompilerServices;
using Vatowiec.Desktop.Services;
using Vatowiec.SharedContracts;

namespace Vatowiec.Desktop.ViewModels;

public sealed record LinkedDocumentAccess(IVatowiecApiClient Api, Guid CompanyId, bool CanEdit, bool CanSearchContractors, Func<Func<Task>, Task> Run,
    Action<string> Report, Func<string, Task<bool>> Confirm, Action<Action> Discard, TableArrangement Lines, TableArrangement Summaries)
{
    // ADR-092 §11.24: pytanie z trzema odpowiedziami (luka w numeracji).
    public Func<string, string[], Task<int?>>? Choose { get; init; }
    public TableArrangement Advances { get; init; } = TableArrangement.None;
}

// ADR-092 §3.2, krok 6: szczegóły dokumentu pod listą na ekranach, których wiersz nie jest dokumentem, tylko go wskazuje (faktura z KSeF,
// wiersz ewidencji VAT, wpis księgi albo ewidencji przychodów). Ekran podaje zaznaczony wiersz przez Follow; tu jest odczyt dokumentu, zapis
// komórek (DocumentCellWriter — ten sam co na ekranie Dokumenty), pytanie o niezapisaną wartość i „Cofnij”. ListChanged — zmiana dokumentu
// albo jego ewidencji: ekran odświeża swoją listę w tle.
public sealed class LinkedDocumentViewModel(LinkedDocumentAccess access) : INotifyPropertyChanged
{
    private const int UndoLimit = 50;
    private readonly List<DocumentUndoEntry> undo = [];
    private DocumentDetailsViewModel? details;
    private DocumentCellWriter? writer;
    private DocumentListItem? item;
    private CancellationTokenSource? wait;
    private string? place;
    private int? wanted;
    private bool undoing;

    public event PropertyChangedEventHandler? PropertyChanged;
    public Func<Task>? ListChanged { get; set; }
    public DocumentChoices? Choices { get; private set; }
    public Task Loading { get; private set; } = Task.CompletedTask;
    public Task ListRefreshing { get; private set; } = Task.CompletedTask;
    public int? DocumentId => wanted;

    public DocumentDetailsViewModel Details => details ??= new(access.Api, access.CompanyId, access.CanEdit, () => Choices, access.Run, access.Report, Reread, access.Lines, access.Summaries)
    {
        Writer = () => Cells,
        Confirm = access.Confirm,
        Current = id => item?.Id == id ? item : null,
        AdvanceTable = access.Advances
    };

    private DocumentDictionaryRow[] registers = [];
    private DocumentCellWriter Cells
    {
        get
        {
            if (writer is not null) return writer;
            writer = new DocumentCellWriter(access.Api, access.CompanyId, access.CanEdit, access.CanSearchContractors, access.Report, () => Choices, access.Confirm)
            {
                Registers = registers,
                Choose = access.Choose,
                AfterWrite = async id => { await Details.Refresh(id); RefreshList(); }
            };
            writer.StatesChanged += () => Details.ChangedCellStates();
            writer.RowReplaced += (_, fresh) => Accept(fresh);
            writer.Undoable += entry =>
            {
                undo.Add(entry);
                if (undo.Count > UndoLimit) undo.RemoveAt(0);
                ChangedUndo();
            };
            return writer;
        }
    }

    // Zaznaczony wiersz listy: row — null, gdy lista nie ma zaznaczenia; where — co lista pokazuje (widok, okres). Odświeżona lista bez zaznaczenia
    // zostawia szczegóły otwarte: dokument mógł zniknąć z niej właśnie po zmianie zrobionej w szczegółach. empty — opis wiersza bez dokumentu.
    public void Follow(object? row, int? documentId, string where, string title = "", string text = "")
    {
        if (row is null && (where == place || HasDraft)) return;
        place = where;
        if (row is not null && documentId is { } same && same == wanted) return;
        wanted = documentId;
        wait?.Cancel();
        item = null;
        Details.Show(null);
        if (row is null) { Details.ShowEmpty(null, ""); Changed(nameof(DocumentId)); return; }
        Details.ShowEmpty(documentId is null ? title : "", documentId is null ? text : "");
        Changed(nameof(DocumentId));
        if (documentId is not { } id) return;
        var next = wait = new CancellationTokenSource();
        Loading = Load(id, next.Token);
    }

    // Niezapisana wartość albo propozycja w szczegółach: przejście na inny dokument najpierw pyta, a zaznaczenie zostaje.
    public bool Holds(int? documentId, Action again)
    {
        if (documentId == wanted || !HasDraft) return false;
        access.Discard(() => { Details.DropDraft(); again(); });
        return true;
    }

    // Odrzucona zmiana zaznaczenia: tabela ma już inny wiersz, więc zaznacza się ponownie dopiero po zakończeniu jej zdarzenia.
    public static async Task Later(Action action) { await Task.Yield(); action(); }

    public bool HasDraft => details?.HasDraft == true;
    // Zapis w toku, odrzucona wartość albo propozycja — wyjście z ekranu pyta o porzucenie.
    public bool HasPending => HasDraft || writer?.States.Values.Any(s => s.Kind != "Saved") == true;

    private async Task Load(int id, CancellationToken token)
    {
        try { await Task.Delay(DocumentDetailsViewModel.Delay, token); }
        catch (OperationCanceledException) { return; }
        try
        {
            await Prepare();
            var fresh = await access.Api.DocumentRow(access.CompanyId, id);
            if (token.IsCancellationRequested || wanted != id) return;
            item = fresh;
            Details.Show(fresh, true);
            await Details.Loading;
        }
        catch (Exception error) when (QuietRead.Failed(error))
        {
            if (wanted == id) Details.ShowEmpty("Nie wczytano dokumentu: " + (error is ApiException refused ? refused.Message : "brak odpowiedzi serwera. Zaznacz wiersz ponownie."), "");
        }
    }

    // Słowniki dokumentów — raz, przy pierwszym dokumencie.
    private async Task Prepare()
    {
        if (Choices is not null) return;
        var loaded = new DocumentChoices(await access.Api.DocumentLookups(access.CompanyId));
        try { loaded.Display = DocumentDisplaySettings.From(await access.Api.DocumentSettings(access.CompanyId)); }
        catch (ApiException error) when (error.StatusCode is 403 or 404 or 405) { }
        catch (NotSupportedException) { }
        try { registers = await access.Api.DocumentDictionaryRows(access.CompanyId, "VatRegisters"); }
        catch (ApiException) { }
        catch (NotSupportedException) { }
        if (writer is not null) writer.Registers = registers;
        Choices = loaded;
        Changed(nameof(Choices));
    }

    private void Accept(DocumentListItem fresh)
    {
        if (wanted != fresh.Id) return;
        item = fresh;
        Details.Show(fresh);
    }

    // Lista zmieniła dokument albo jego ewidencję (komórka wiersza, wycofanie, wpis zbiorczy) — szczegóły odczytują go ponownie.
    public Task Refreshing { get; private set; } = Task.CompletedTask;
    public void Refresh() { if (wanted is { } id && item is not null && !HasDraft) Refreshing = Read(id); }

    private async Task Read(int id)
    {
        try { Accept(await access.Api.DocumentRow(access.CompanyId, id)); }
        catch (Exception error) when (QuietRead.Failed(error)) { }
        await Details.Refresh(id);
    }

    // Działanie na zakładce ewidencji.
    private async Task Reread(int id) { await Read(id); RefreshList(); }
    private void RefreshList() { if (ListChanged is { } changed) ListRefreshing = changed(); }

    public bool CanUndo => undo.Count > 0 && !undoing;
    public string UndoHint => undo.Count == 0 ? "Cofa zmiany dokumentów zrobione w szczegółach pod listą." : $"Cofnie ostatnią zmianę dokumentu {undo[^1].Number ?? $"nr {undo[^1].DocumentId}"}.";
    public async Task Undo()
    {
        if (!CanUndo) return;
        var entry = undo[^1];
        undoing = true; ChangedUndo();
        try { if (await Cells.Undo(entry, () => item?.Id == entry.DocumentId ? item : null)) undo.Remove(entry); }
        finally { undoing = false; ChangedUndo(); }
    }

    // Ekran zamknięty albo odłożony (otwarty formularz dokumentu): kolejka zapisów kończy pracę, po powrocie powstaje nowa.
    public void Stop() { writer?.Stop(); writer = null; }

    private void ChangedUndo() { Changed(nameof(CanUndo)); Changed(nameof(UndoHint)); }
    private void Changed([CallerMemberName] string? name = null) => PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(name));
}
