using System.Collections.ObjectModel;
using System.ComponentModel;
using System.Runtime.CompilerServices;
using Vatowiec.Desktop.Services;
using Vatowiec.SharedContracts;

namespace Vatowiec.Desktop.ViewModels;

// ADR-082 §4: zakładka „Księga” dokumentu — wpisy księgi tego dokumentu (poprawa pól z wersją, wycofanie) i wpis
// pojedynczy: „Do księgi” pokazuje propozycję programu z uwagami, użytkownik może poprawić miesiąc, datę, opis i kwoty,
// a dopiero „Zapisz w księdze” zapisuje. Propozycji z uwagą wstrzymującą nie zapisuje się bez świadomej poprawki
// użytkownika (program nie zgaduje — np. kwoty w złotych dokumentu w walucie wpisuje użytkownik). Dokument bez propozycji
// (brak pozycji lub kategorii) — „Wpisz ręcznie”: pusty wpis z datą wystawienia dokumentu.
// Operacje wykonuje przekazany run (zajętość, błędy, komunikat) — jak DocumentVatRegisterViewModel.
public sealed class DocumentKpirViewModel(IVatowiecApiClient api, Guid companyId, int documentId, bool canEdit,
    Func<Func<Task>, Task> run, Action<string> report, DateOnly? issueDate = null) : INotifyPropertyChanged
{
    private KpirProposal? proposal;
    private Guid operationId;
    private bool manual;
    private string blocking = "", info = "";

    public event PropertyChangedEventHandler? PropertyChanged;
    public bool CanEdit { get; } = canEdit;
    public ObservableCollection<KpirDraftRow> Entries { get; } = [];
    public ObservableCollection<KpirDraftRow> ProposalEntries { get; } = [];
    public bool HasEntries => Entries.Count > 0;
    public bool HasProposal => proposal is not null;
    public bool CanPropose => CanEdit && !HasEntries;
    public bool CanSaveProposal => CanEdit && ProposalEntries.Count > 0;
    public bool CanWriteManually => CanEdit && proposal is { Entries.Length: 0 } && !HasEntries && ProposalEntries.Count == 0;
    public string Blocking { get => blocking; private set { blocking = value; Changed(); Changed(nameof(HasBlocking)); } }
    public bool HasBlocking => blocking.Length > 0;
    public string Info { get => info; private set { info = value; Changed(); Changed(nameof(HasInfo)); } }
    public bool HasInfo => info.Length > 0;

    public Task Load() => run(async () => Apply(await api.KpirState(companyId, documentId)));

    public void Apply(KpirDocumentEntries state)
    {
        Entries.Clear();
        foreach (var entry in state.Entries) Entries.Add(new KpirDraftRow(entry.Entry, entry, CanEdit));
        Changed(nameof(HasEntries)); Changed(nameof(CanPropose)); Changed(nameof(CanWriteManually));
    }

    // „Do księgi”: propozycja programu (nic nie zapisuje).
    public Task Propose() => !CanEdit ? Task.CompletedTask : run(async () =>
    {
        proposal = await api.KpirPropose(companyId, documentId);
        operationId = Guid.NewGuid();
        manual = false;
        ProposalEntries.Clear();
        foreach (var entry in proposal.Entries) ProposalEntries.Add(new KpirDraftRow(entry, null, true));
        Blocking = string.Join(Environment.NewLine, proposal.Blocking);
        Info = string.Join(Environment.NewLine, proposal.Info);
        report(proposal.Entries.Length == 0 ? "Program nie proponuje wpisu — szczegóły w uwagach."
            : proposal.Blocking.Length > 0 ? "Propozycja ma uwagi wstrzymujące (na pomarańczowo). Popraw wpis albo usuń przyczynę i przygotuj propozycję ponownie."
            : "Propozycja wpisu gotowa. Sprawdź, popraw w razie potrzeby i zapisz.");
        ChangedProposal();
    });

    // Dokument bez propozycji: pusty wpis do uzupełnienia przez użytkownika (rodzaj „Ręczny”), z datą wystawienia dokumentu.
    public void WriteManually()
    {
        if (!CanWriteManually) return;
        var date = issueDate ?? DateOnly.FromDateTime(DateTime.Today);
        ProposalEntries.Add(new KpirDraftRow(new KpirEntryDraft(date.Year * 100 + date.Month, date, KpirEntryKinds.Manual), null, true));
        manual = true;
        report("Wpisz kwoty w kolumnach księgi i zapisz.");
        ChangedProposal();
    }

    public Task SaveProposal() => run(async () =>
    {
        if (proposal is not { } current || !CanSaveProposal) return;
        if (current.Blocking.Length > 0 && !manual && !ProposalEntries.Any(x => x.IsChanged))
        {
            report("Propozycja ma uwagi wstrzymujące — popraw wpis (np. kwoty) albo usuń przyczynę w dokumencie i użyj „Do księgi” ponownie.");
            return;
        }
        KpirEntryDraft[] drafts;
        try { drafts = [.. ProposalEntries.Select(x => x.Draft())]; }
        catch (ArgumentException error) { report(error.Message); return; }
        if (drafts.Select(x => x.Validate()).FirstOrDefault(x => x.Count > 0) is { } errors)
        {
            report(string.Join(" ", errors.Values.SelectMany(x => x).Distinct()));
            return;
        }
        Apply(await api.KpirSave(companyId, documentId, new KpirSaveRequest(operationId, current.DocumentRowVersion, drafts)));
        report(drafts.Length == 1 ? "Zapisano wpis w księdze." : $"Zapisano w księdze: {drafts.Length} wpisy.");
        CancelProposal();
    });

    public void CancelProposal()
    {
        proposal = null;
        manual = false;
        ProposalEntries.Clear();
        Blocking = ""; Info = "";
        ChangedProposal();
    }

    // Zapis poprawionego wpisu: cały wpis z wersją wiersza; potem odczyt od nowa (Lp. zależy od całej księgi).
    public Task SaveEntry(KpirDraftRow row) => !CanEdit || row.Item is not { } item ? Task.CompletedTask : run(async () =>
    {
        if (!row.IsChanged) { report("Wpis księgi nie ma zmian do zapisania."); return; }
        KpirEntryDraft draft;
        try { draft = row.Draft(); }
        catch (ArgumentException error) { report(error.Message); return; }
        if (draft.Validate() is { Count: > 0 } errors) { report(string.Join(" ", errors.Values.SelectMany(x => x).Distinct())); return; }
        try { await api.UpdateKpirEntry(companyId, item.Id, new KpirUpdateRequest(item.RowVersion, draft)); }
        catch (ApiException error) when (error.Code == "kpir_entry_conflict")
        {
            Apply(await api.KpirState(companyId, documentId));
            throw;
        }
        Apply(await api.KpirState(companyId, documentId));
        report(draft.Period != item.Entry.Period ? $"Wpis przeniesiony do miesiąca {ClosedPeriodAreas.Month(draft.Period)}." : "Zapisano zmianę wpisu księgi.");
    });

    public void Undo(KpirDraftRow row) => row.Reset();

    public Task Withdraw(KpirDraftRow row) => !CanEdit || row.Item is not { } item ? Task.CompletedTask : run(async () =>
    {
        Apply(await api.WithdrawKpirEntry(companyId, item.Id, item.RowVersion));
        report("Wpis wycofano z księgi. Dokument zostaje; zmiana jest w historii.");
    });

    private void ChangedProposal()
    {
        Changed(nameof(HasProposal)); Changed(nameof(CanSaveProposal)); Changed(nameof(CanWriteManually));
    }

    private void Changed([CallerMemberName] string? name = null) => PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(name));
}

// Wpis księgi w formularzu: pola do poprawienia jako tekst (etykieta i dymek z kolumną wzoru jak w tabeli księgi).
// Draft() składa wpis tylko ze zmienionych pól — tą samą zamianą tekstu co edycja komórki tabeli księgi.
public sealed class KpirDraftRow : EditorRow
{
    public static readonly string[] Columns = ["Period", "EventDate", "ProofNumber", "CounterpartyTaxId", "CounterpartyName", "CounterpartyAddress",
        "Description", "SalesRevenue", "OtherRevenue", "PurchaseGoods", "IncidentalCosts", "Salaries", "OtherExpenses", "FreeAmount", "FreeText",
        "ResearchAmount", "ResearchDescription", "Notes"];

    private readonly KpirEntryDraft source;

    public KpirDraftRow(KpirEntryDraft entry, KpirEntryItem? item, bool editable)
    {
        source = entry;
        Item = item;
        IsEditable = editable;
        Fields = [.. Columns.Select(column => new KpirFieldEdit(column, Text(entry, column), editable))];
        foreach (var field in Fields) field.PropertyChanged += (_, _) => { Notify(nameof(IsChanged)); Notify(nameof(Totals)); };
    }

    public KpirEntryItem? Item { get; }
    public bool IsEditable { get; }
    public KpirFieldEdit[] Fields { get; }
    public bool IsChanged => Fields.Any(x => x.IsChanged);

    public string Title =>
        (Item is { Lp: > 0 } item ? $"Lp. {item.Lp} · " : "") + KpirEntryKinds.Label(source.EntryKind) + " wpis" +
        (source.KsefNumber is { Length: > 0 } ksef ? $" · numer KSeF {ksef}" : "");

    public string Totals
    {
        get
        {
            try { var draft = Draft(); return $"Razem przychód: {DocumentText.Amount(draft.TotalRevenue)}   Razem wydatki: {DocumentText.Amount(draft.TotalExpenses)}"; }
            catch (ArgumentException) { return "Razem: popraw kwoty"; }
        }
    }

    public KpirEntryDraft Draft()
    {
        var draft = source;
        foreach (var field in Fields.Where(x => x.IsChanged)) draft = KpirViewModel.Changed(draft, field.Column, field.Text);
        return draft;
    }

    public void Reset()
    {
        foreach (var field in Fields) field.Text = field.Original;
    }

    public static string Text(KpirEntryDraft entry, string column) => column switch
    {
        "Period" => ClosedPeriodAreas.Month(entry.Period),
        "EventDate" => DocumentText.Date(entry.EventDate, ""),
        "ProofNumber" => entry.ProofNumber ?? "",
        "CounterpartyTaxId" => entry.CounterpartyTaxId ?? "",
        "CounterpartyName" => entry.CounterpartyName ?? "",
        "CounterpartyAddress" => entry.CounterpartyAddress ?? "",
        "Description" => entry.Description ?? "",
        "FreeText" => entry.FreeText ?? "",
        "ResearchDescription" => entry.ResearchDescription ?? "",
        "Notes" => entry.Notes ?? "",
        _ when KpirViewModel.AmountColumns.TryGetValue(column, out var field) => DocumentText.Amount(entry.Amount(field)),
        _ => ""
    };
}

public sealed class KpirFieldEdit : EditorRow
{
    private string text;

    public KpirFieldEdit(string column, string original, bool editable)
    {
        Column = column;
        Original = text = original;
        IsEditable = editable;
        var definition = TableCatalog.KpirEntries.Columns.Single(x => x.Id == column);
        Label = definition.Label;
        Hint = definition.Hint;
        IsAmount = KpirViewModel.AmountColumns.ContainsKey(column);
        Width = column switch
        {
            "Period" => 80,
            "EventDate" => 100,
            "Description" or "CounterpartyName" or "CounterpartyAddress" or "Notes" => 260,
            _ when IsAmount => 120,
            _ => 160
        };
    }

    public string Column { get; }
    public string Label { get; }
    public string? Hint { get; }
    public bool IsAmount { get; }
    public bool IsEditable { get; }
    public double Width { get; }
    public string Original { get; }
    public bool IsChanged => (Text ?? "").Trim() != Original;

    public string Text
    {
        get => text;
        set { Set(ref text, value ?? ""); Notify(nameof(IsChanged)); }
    }
}
