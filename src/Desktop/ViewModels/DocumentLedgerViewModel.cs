using System.Collections.ObjectModel;
using System.ComponentModel;
using System.Runtime.CompilerServices;
using Vatowiec.Desktop.Services;
using Vatowiec.SharedContracts;

namespace Vatowiec.Desktop.ViewModels;

// Napisy zakładki ewidencji dokumentu (księga albo ewidencja przychodów); Code — przedrostek nazw dla testów okna.
public sealed record LedgerTexts(string Code, string Empty, string Propose, string ProposeHint, string ProposalTitle, string ManualHint, string Save, string Withdraw,
    string ManualReport, string SavedOne, string SavedMany, string Changed, string NoChanges, string Withdrawn);

// Wpis zapisany w ewidencji i propozycja programu — wspólna postać dla obu ewidencji.
public sealed record LedgerItem<TDraft>(int Id, string RowVersion, int Lp, TDraft Draft);
public sealed record LedgerProposal<TDraft>(string DocumentRowVersion, TDraft[] Entries, string[] Blocking, string[] Info);

// Opis pól wpisu: kolumny w kolejności formularza i zamiana tekstu na wartość — ta sama co w komórce tabeli ewidencji.
public sealed record LedgerDefinition<TDraft>(TableDefinition Table, string[] Columns, Func<TDraft, string, string> Text, Func<TDraft, string, string?, TDraft> Change,
    Func<TDraft, string> Title, Func<TDraft, string> Totals, Func<TDraft, Dictionary<string, string[]>> Validate, Func<TDraft, int> Period, Func<DateOnly, TDraft> Manual);

// ADR-082 §4 i ADR-085 §3.2: zakładka ewidencji dokumentu — wpisy tego dokumentu (poprawa pól z wersją, wycofanie) i wpis
// pojedynczy: propozycja programu z uwagami, którą użytkownik może poprawić, a dopiero „Zapisz…” zapisuje. Propozycji
// z uwagą wstrzymującą nie zapisuje się bez świadomej poprawki użytkownika (program nie zgaduje — np. kwoty w złotych dokumentu
// w walucie wpisuje użytkownik). Dokument bez propozycji — „Wpisz ręcznie”: pusty wpis z datą wystawienia dokumentu.
// Ta klasa jest tym, co widzi widok (DocumentLedgerView); zapis i odczyt — DocumentLedgerViewModel<TDraft>.
public abstract class DocumentLedgerViewModel(LedgerTexts texts, bool canEdit) : INotifyPropertyChanged
{
    private string blocking = "", info = "";

    public event PropertyChangedEventHandler? PropertyChanged;
    public LedgerTexts Texts { get; } = texts;
    public bool CanEdit { get; } = canEdit;
    public ObservableCollection<LedgerDraftRow> Entries { get; } = [];
    public ObservableCollection<LedgerDraftRow> ProposalEntries { get; } = [];
    public bool HasEntries => Entries.Count > 0;
    public abstract bool HasProposal { get; }
    public bool CanPropose => CanEdit && !HasEntries;
    public bool CanSaveProposal => CanEdit && ProposalEntries.Count > 0;
    public abstract bool CanWriteManually { get; }
    public string Blocking { get => blocking; protected set { blocking = value; Changed(); Changed(nameof(HasBlocking)); } }
    public bool HasBlocking => blocking.Length > 0;
    public string Info { get => info; protected set { info = value; Changed(); Changed(nameof(HasInfo)); } }
    public bool HasInfo => info.Length > 0;

    public abstract Task Load();
    public abstract Task Propose();
    public abstract void WriteManually();
    public abstract Task SaveProposal();
    public abstract void CancelProposal();
    public abstract Task SaveEntry(LedgerDraftRow row);
    public abstract Task Withdraw(LedgerDraftRow row);
    public void Undo(LedgerDraftRow row) => row.Reset();

    protected void ChangedEntries() { Changed(nameof(HasEntries)); Changed(nameof(CanPropose)); Changed(nameof(CanWriteManually)); }
    protected void ChangedProposal() { Changed(nameof(HasProposal)); Changed(nameof(CanSaveProposal)); Changed(nameof(CanWriteManually)); }
    protected void Changed([CallerMemberName] string? name = null) => PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(name));
}

// Operacje wykonuje przekazany run (zajętość, błędy, komunikat) — jak DocumentVatRegisterViewModel.
public abstract class DocumentLedgerViewModel<TDraft>(LedgerDefinition<TDraft> definition, LedgerTexts texts, bool canEdit,
    Func<Func<Task>, Task> run, Action<string> report, DateOnly? issueDate, string conflictCode, OwnFieldTable own) : DocumentLedgerViewModel(texts, canEdit) where TDraft : class
{
    private LedgerProposal<TDraft>? proposal;
    private Guid operationId;
    private bool manual;

    protected abstract Task<LedgerItem<TDraft>[]> ReadEntries();
    protected abstract Task<LedgerProposal<TDraft>> ReadProposal();
    protected abstract Task<LedgerItem<TDraft>[]> WriteEntries(Guid operation, string documentRowVersion, TDraft[] drafts);
    protected abstract Task UpdateEntry(LedgerItem<TDraft> item, TDraft draft);
    protected abstract Task<LedgerItem<TDraft>[]> RemoveEntry(LedgerItem<TDraft> item);

    public override bool HasProposal => proposal is not null;
    public override bool CanWriteManually => CanEdit && proposal is { Entries.Length: 0 } && !HasEntries && ProposalEntries.Count == 0;

    public override Task Load() => run(async () => await Accept(await ReadEntries()));

    protected async Task Accept(LedgerItem<TDraft>[] items)
    {
        // ADR-089: pola własne są przy zapisanym wpisie — czytamy je osobno dla każdego (zwykle jednego) wpisu dokumentu.
        foreach (var item in items) await own.Read(item.Id);
        Entries.Clear();
        foreach (var item in items) Entries.Add(new LedgerDraftRow<TDraft>(definition, item.Draft, item, CanEdit, own));
        ChangedEntries();
    }

    // Propozycja programu (nic nie zapisuje).
    public override Task Propose() => !CanEdit ? Task.CompletedTask : run(async () =>
    {
        proposal = await ReadProposal();
        operationId = Guid.NewGuid();
        manual = false;
        ProposalEntries.Clear();
        foreach (var entry in proposal.Entries) ProposalEntries.Add(new LedgerDraftRow<TDraft>(definition, entry, null, true));
        Blocking = string.Join(Environment.NewLine, proposal.Blocking);
        Info = string.Join(Environment.NewLine, proposal.Info);
        report(proposal.Entries.Length == 0 ? "Program nie proponuje wpisu — szczegóły w uwagach."
            : proposal.Blocking.Length > 0 ? "Propozycja ma uwagi wstrzymujące (na pomarańczowo). Popraw wpis albo usuń przyczynę i przygotuj propozycję ponownie."
            : "Propozycja wpisu gotowa. Sprawdź, popraw w razie potrzeby i zapisz.");
        ChangedProposal();
    });

    // Dokument bez propozycji: pusty wpis do uzupełnienia przez użytkownika (rodzaj „Ręczny”), z datą wystawienia dokumentu.
    public override void WriteManually()
    {
        if (!CanWriteManually) return;
        ProposalEntries.Add(new LedgerDraftRow<TDraft>(definition, definition.Manual(issueDate ?? DateOnly.FromDateTime(DateTime.Today)), null, true));
        manual = true;
        report(Texts.ManualReport);
        ChangedProposal();
    }

    public override Task SaveProposal() => run(async () =>
    {
        if (proposal is not { } current || !CanSaveProposal) return;
        if (current.Blocking.Length > 0 && !manual && !ProposalEntries.Any(x => x.IsChanged))
        {
            report($"Propozycja ma uwagi wstrzymujące — popraw wpis (np. kwoty) albo usuń przyczynę w dokumencie i użyj „{Texts.Propose}” ponownie.");
            return;
        }
        if (Drafts(ProposalEntries) is not { } drafts) return;
        await Accept(await WriteEntries(operationId, current.DocumentRowVersion, drafts));
        report(drafts.Length == 1 ? Texts.SavedOne : $"{Texts.SavedMany}: {drafts.Length} wpisy.");
        CancelProposal();
    });

    public override void CancelProposal()
    {
        proposal = null;
        manual = false;
        ProposalEntries.Clear();
        Blocking = ""; Info = "";
        ChangedProposal();
    }

    // Zapis poprawionego wpisu: cały wpis z wersją wiersza; potem odczyt od nowa (Lp. zależy od całej ewidencji).
    public override Task SaveEntry(LedgerDraftRow row) => !CanEdit || row is not LedgerDraftRow<TDraft> { Item: { } item } ? Task.CompletedTask : run(async () =>
    {
        if (!row.IsChanged) { report(Texts.NoChanges); return; }
        if (Drafts([row]) is not [var draft]) return;
        try
        {
            await own.Save(item.Id, OwnValueInput.Changes(row.OwnInputs));
            if (row.Fields.Any(x => x.IsChanged)) await UpdateEntry(item, draft);
        }
        catch (ApiException error) when (error.Code == conflictCode || error.Code == OwnFieldTable.ConflictCode)
        {
            await Accept(await ReadEntries());
            throw;
        }
        await Accept(await ReadEntries());
        var period = definition.Period(draft);
        report(period != definition.Period(item.Draft) ? $"Wpis przeniesiony do miesiąca {ClosedPeriodAreas.Month(period)}." : Texts.Changed);
    });

    public override Task Withdraw(LedgerDraftRow row) => !CanEdit || row is not LedgerDraftRow<TDraft> { Item: { } item } ? Task.CompletedTask : run(async () =>
    {
        await Accept(await RemoveEntry(item));
        report(Texts.Withdrawn);
    });

    // Wpisy z pól formularza albo null z komunikatem, co poprawić.
    private TDraft[]? Drafts(IEnumerable<LedgerDraftRow> rows)
    {
        try { return [.. rows.Select(x => ((LedgerDraftRow<TDraft>)x).Valid())]; }
        catch (ArgumentException error) { report(error.Message); return null; }
    }
}

// Wpis w formularzu: pola do poprawienia jako tekst (etykieta i dymek z kolumną wzoru jak w tabeli ewidencji).
public abstract class LedgerDraftRow : EditorRow
{
    public abstract string Title { get; }
    public abstract string Totals { get; }
    public bool IsEditable { get; protected init; }
    public LedgerFieldEdit[] Fields { get; protected init; } = [];
    // ADR-089: pola własne zapisanego wpisu (propozycja i nowy wpis jeszcze ich nie mają).
    public OwnValueInput[] OwnInputs { get; protected init; } = [];
    public bool IsChanged => Fields.Any(x => x.IsChanged) || OwnInputs.Any(x => x.IsChanged);

    public void Reset()
    {
        foreach (var field in Fields) field.Text = field.Original;
        foreach (var own in OwnInputs) own.Reset();
    }
}

public sealed class LedgerDraftRow<TDraft> : LedgerDraftRow where TDraft : class
{
    private readonly LedgerDefinition<TDraft> definition;
    private readonly TDraft source;

    public LedgerDraftRow(LedgerDefinition<TDraft> definition, TDraft entry, LedgerItem<TDraft>? item, bool editable, OwnFieldTable? own = null)
    {
        this.definition = definition;
        source = entry;
        Item = item;
        IsEditable = editable;
        Fields = [.. definition.Columns.Select(column => new LedgerFieldEdit(definition.Table.Columns.Single(x => x.Id == column), definition.Text(entry, column), editable))];
        foreach (var field in Fields) field.PropertyChanged += (_, _) => { Notify(nameof(IsChanged)); Notify(nameof(Totals)); };
        if (item is not null && own is not null) OwnInputs = own.Inputs(item.Id, () => Notify(nameof(IsChanged)));
    }

    public LedgerItem<TDraft>? Item { get; }
    public override string Title => (Item is { Lp: > 0 } item ? $"Lp. {item.Lp} · " : "") + definition.Title(source);

    public override string Totals
    {
        get
        {
            try { return definition.Totals(Draft()); }
            catch (ArgumentException) { return "Razem: popraw kwoty"; }
        }
    }

    // Wpis tylko ze zmienionych pól.
    public TDraft Draft()
    {
        var draft = source;
        foreach (var field in Fields.Where(x => x.IsChanged)) draft = definition.Change(draft, field.Column, field.Text);
        return draft;
    }

    public TDraft Valid()
    {
        var draft = Draft();
        return definition.Validate(draft) is { Count: > 0 } errors ? throw new ArgumentException(string.Join(" ", errors.Values.SelectMany(x => x).Distinct())) : draft;
    }
}

public sealed class LedgerFieldEdit : EditorRow
{
    private string text;

    public LedgerFieldEdit(TableColumn column, string original, bool editable)
    {
        Column = column.Id;
        Label = column.Label;
        Hint = column.Hint;
        Original = text = original;
        IsEditable = editable;
        Width = column.Id switch
        {
            "Period" => 80,
            "EventDate" or "EntryDate" or "RevenueDate" => 100,
            "Description" or "CounterpartyName" or "CounterpartyAddress" or "Notes" => 260,
            _ when column.DataType == "Decimal" => 120,
            _ => 160
        };
    }

    public string Column { get; }
    public string Label { get; }
    public string? Hint { get; }
    public bool IsEditable { get; }
    public double Width { get; }
    public string Original { get; }
    public bool IsChanged => Text.Trim() != Original;

    public string Text
    {
        get => text;
        set { Set(ref text, value ?? ""); Notify(nameof(IsChanged)); }
    }
}
