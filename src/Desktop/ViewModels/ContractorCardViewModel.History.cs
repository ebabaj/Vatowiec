using Vatowiec.Desktop.Services;
using Vatowiec.SharedContracts;

namespace Vatowiec.Desktop.ViewModels;

// Wiersz tabeli historii karty: wpis historii nazwy albo zmiana jednego pola. Item — rekord do ID na pasku stanu.
public sealed class CardHistoryRow(object item) : ITableRowValues
{
    public object Item { get; } = item;
    public ContractorNameItem? Name => Item as ContractorNameItem;

    // Wartość do sortowania i filtra; Cell — to, co widać („od zawsze”, „58 dokumentów”).
    public object? Value(string column) => (Item, column) switch
    {
        (ContractorNameItem x, "ValidFrom") => x.ValidFrom,
        (ContractorNameItem x, "Name") => x.Name,
        (ContractorNameItem x, "Documents") => x.Documents,
        (ContractorNameItem x, "IsCurrent") => x.IsCurrent,
        (ContractorChangeItem x, "At") => x.At,
        (ContractorChangeItem x, "Actor") => x.Actor,
        (ContractorChangeItem x, "Subject") => x.Subject,
        (ContractorChangeItem x, "Field") => x.Field,
        (ContractorChangeItem x, "Before") => x.Before,
        (ContractorChangeItem x, "After") => x.After,
        _ => null
    };
    public object? Cell(string column) => (Item, column) switch
    {
        (ContractorNameItem { ValidFrom: var from }, "ValidFrom") when from == ContractorNameItem.Always => "od zawsze",
        (ContractorNameItem { Documents: { } count }, "Documents") => RegistryPanel.Count(count, "dokument", "dokumenty", "dokumentów"),
        _ => Value(column)
    };
    public override string ToString() => Item.ToString() ?? "";
}

// ADR-092 §11.9: zakładki „Historia nazwy” i „Historia zmian” — jedna wspólna tabela (lista w pamięci, sortowanie i autofiltr jak w pozycjach karty).
public sealed partial class ContractorCardViewModel
{
    private const int ChangesLimit = 2000;
    private ContractorChangeItem[] changes = [];
    private bool olderChanges;
    private CardHistoryRow[] historyRows = [];

    public bool IsChangesTab => tab == ChangesTab;
    public bool IsHistoryTab => IsNameHistoryTab || IsChangesTab;
    public string HistoryTableId => IsChangesTab ? TableCatalog.ContractorChanges.Id : TableCatalog.ContractorNames.Id;
    private TableDefinition HistoryDefinition => IsChangesTab ? TableCatalog.ContractorChanges : TableCatalog.ContractorNames;
    public CardHistoryRow[] HistoryRows => historyRows;
    public CardHistoryRow? SelectedHistoryRow
    {
        get => selectedHistoryRow;
        // Podmiana listy czyści zaznaczenie w tabeli — zostaje, dopóki wiersz jest na liście.
        set
        {
            if (value is null && selectedHistoryRow is not null && historyRows.Contains(selectedHistoryRow)) return;
            selectedHistoryRow = value;
            if (nameHistory is not null) nameHistory.Selected = value?.Name;
            Changed(); access.OperationsChanged();
        }
    }
    private CardHistoryRow? selectedHistoryRow;
    public string HistoryNote => IsChangesTab
        ? RegistryPanel.Count(changes.Length, "zmiana", "zmiany", "zmian") + (historyRows.Length < changes.Length ? $", po filtrze {historyRows.Length}" : "") + "." +
          (olderChanges ? " Pokazano najnowsze zmiany; starsze są w bazie firmy." : "")
        : "Dokument pokazuje nazwę i adres obowiązujące w dniu wystawienia. Zmiana nazwy to nowy wpis od daty; „Popraw wpis” służy do literówek.";

    private IEnumerable<CardHistoryRow> AllHistoryRows() => IsChangesTab ? changes.Select(x => new CardHistoryRow(x)) : (nameHistory?.Items ?? []).Select(x => new CardHistoryRow(x));

    internal Task ArrangeHistory()
    {
        var selected = nameHistory?.Selected?.Id;
        historyRows = LocalTable.Apply(AllHistoryRows(), HistoryDefinition, access.HistoryTable.Sort(), access.HistoryTable.Filters(), (row, column) => row.Value(column));
        selectedHistoryRow = selected is null ? null : historyRows.FirstOrDefault(x => x.Name?.Id == selected);
        Changed(nameof(HistoryRows)); Changed(nameof(SelectedHistoryRow)); Changed(nameof(HistoryNote));
        return Task.CompletedTask;
    }

    internal TableColumnValuesResponse HistoryColumnValues(string columnId, string? search, TableFilter[] others) =>
        LocalTable.Values(AllHistoryRows(), HistoryDefinition, columnId, others, search, (row, column) => row.Value(column));

    public Task LoadChanges() => host.Run(async () =>
    {
        if (editor is not { IsNew: false } current) return;
        await access.EnsureTableView(TableCatalog.ContractorChanges.Id);
        List<ContractorChangeItem> rows = [];
        var more = true;
        const int page = 200;
        for (var offset = 0; more && offset < ChangesLimit; offset += page)
        {
            var answer = await api.ContractorChanges(companyId, current.Id, offset, page);
            if (answer.ContractorId != current.Id) throw new ApiException(502, "Odpowiedź historii zmian dotyczy innego kontrahenta.");
            rows.AddRange(answer.Rows); more = answer.HasMore;
        }
        if (detached || editor?.Id != current.Id || !IsChangesTab) return;
        changes = [.. rows]; olderChanges = more;
        await ArrangeHistory();
    });

    private async Task LoadNames(ContractorNameHistoryViewModel names)
    {
        await host.Run(() => access.EnsureTableView(TableCatalog.ContractorNames.Id));
        await names.Load();
    }

    // W podglądzie najpierw przejście do edycji na tej samej zakładce, jak przy „Dodaj adres”.
    public Task AddName() => WithNameEdit(x => x.StartNew());
    public Task CorrectName()
    {
        if (nameHistory?.Selected?.Id is not { } id) return Task.CompletedTask;
        return WithNameEdit(x => { x.Selected = x.Items.FirstOrDefault(n => n.Id == id); x.StartEdit(); });
    }
    public bool IsNameEditing => nameHistory is { IsEditing: true };
    public void CancelName() { nameHistory?.Cancel(); host.ChangedAll(); }
    private async Task WithNameEdit(Action<ContractorNameHistoryViewModel> start)
    {
        if (busy) return;
        if (nameHistory is { CanEdit: false } && CanStartContractorEdit) await access.StartEdit(true);
        if (nameHistory is not { CanEdit: true } history) return;
        start(history);
        host.ChangedAll();
    }

    private void ResetHistory()
    {
        changes = []; olderChanges = false; historyRows = []; selectedHistoryRow = null;
    }
}
