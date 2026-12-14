using System.ComponentModel;
using System.Globalization;
using System.Runtime.CompilerServices;
using Vatowiec.Desktop.Services;
using Vatowiec.SharedContracts;

namespace Vatowiec.Desktop.ViewModels;

// ADR-081 §2.3: wiersz tabeli składek ZUS (TableCatalog.SocialContributions).
public sealed record SocialContributionRow(SocialContributionResponse Item) : ITableRowValues
{
    public object? Cell(string column) => column switch
    {
        "Period" => ClosedPeriodAreas.Month(Item.Period),
        "PaidOn" => Item.PaidOn,
        "Kind" => SocialContributionKinds.Label(Item.Kind),
        "Amount" => Item.Amount,
        "PersonName" => Item.PersonName,
        "Notes" => Item.Notes,
        _ => null
    };

    public override string ToString() => $"{SocialContributionKinds.Label(Item.Kind)} za {ClosedPeriodAreas.Month(Item.Period)}";
}

// ADR-081 §2.3: DOKUMENTY → Składki ZUS — zapłacone składki właściciela (do odliczeń w PIT i ryczałcie). Odczyt ViewDocuments,
// dodawanie, zmiany w komórkach i usuwanie EditDocuments; zapis w zamkniętym okresie PIT odrzuca serwer (period_closed).
public sealed class SocialContributionsViewModel(IVatowiecApiClient api, Guid companyId, bool canEdit,
    Func<Func<Task>, Task> run, Action<string> report, Func<TableSort[]>? sort = null, Func<TableFilter[]>? filters = null)
    : INotifyPropertyChanged, ICountedTable
{
    public const string TableId = "SocialContributions";
    public static readonly TaxCodeChoice[] Kinds = [.. SocialContributionKinds.All.Select(x => new TaxCodeChoice(x, SocialContributionKinds.Label(x)))];
    private static readonly string[] DateFormats = ["yyyy-MM-dd", "dd.MM.yyyy", "d.M.yyyy", "dd-MM-yyyy"];

    private SocialContributionRow[] all = [];
    private SocialContributionRow[] rows = [];
    private SocialContributionRow? selected;
    private bool adding;
    private string newPeriod = "", newPaidOn = "", newAmount = "", newPerson = "", newNotes = "";
    private TaxCodeChoice newKind = Kinds[0];
    private Guid? operationId;
    public event PropertyChangedEventHandler? PropertyChanged;

    public bool CanEdit => canEdit;
    public SocialContributionRow[] Rows => rows;
    public SocialContributionRow? Selected { get => selected; set { selected = value; ChangedAll(); } }
    public bool CanDelete => canEdit && selected is not null;
    public string Status => all.Length == 0 ? "Brak zapisanych składek. Dodaj zapłaconą składkę przyciskiem „Dodaj składkę”." : "";
    public string CountText => TableCounts.Text("Składki", TableCounts.Local(rows.Length, all.Length), rows.Length, false);
    public string CountHint => TableCounts.Hint("Składki", "firmy", "autofiltr", TableCounts.Local(rows.Length, all.Length), false);
    public string[] EditableColumns => !canEdit ? [] : ["Period", "PaidOn", "Kind", "Amount", "PersonName", "Notes"];
    public decimal Total => rows.Sum(x => x.Item.Amount);
    public string TotalText => rows.Length == 0 ? "" : "Razem w tabeli: " + DocumentText.Amount(Total) + " zł"
        + string.Concat(SocialContributionKinds.All.Select(k => rows.Where(x => x.Item.Kind == k).Sum(x => x.Item.Amount) is var s && s != 0
            ? $" · {SocialContributionKinds.Label(k).ToLowerInvariant()}: {DocumentText.Amount(s)} zł" : ""));

    // Panel dodawania jednej składki (panel jednego elementu ma własne przyciski — ADR-079 §10).
    public bool IsAdding => adding;
    public string NewPeriod { get => newPeriod; set { newPeriod = value ?? ""; Changed(); } }
    public string NewPaidOn { get => newPaidOn; set { newPaidOn = value ?? ""; Changed(); } }
    public TaxCodeChoice NewKind { get => newKind; set { if (value is not null) { newKind = value; Changed(); } } }
    public string NewAmount { get => newAmount; set { newAmount = value ?? ""; Changed(); } }
    public string NewPerson { get => newPerson; set { newPerson = value ?? ""; Changed(); } }
    public string NewNotes { get => newNotes; set { newNotes = value ?? ""; Changed(); } }

    public Task Load() => run(Read);
    public Task Refresh() => run(Read);

    private async Task Read() => Accept(await api.SocialContributions(companyId, null));

    private void Accept(IEnumerable<SocialContributionResponse> items)
    {
        var id = selected?.Item.Id;
        all = [.. items.Select(x => new SocialContributionRow(x))];
        Arrange(id);
    }

    private void Arrange(int? id)
    {
        rows = LocalTable.Apply(all, TableCatalog.SocialContributions, sort?.Invoke() ?? [], filters?.Invoke() ?? [], (row, column) => row.Cell(column));
        selected = all.FirstOrDefault(x => x.Item.Id == id);
        ChangedAll();
    }

    public Task Arrange()
    {
        Arrange(selected?.Item.Id);
        return Task.CompletedTask;
    }

    public TableColumnValuesResponse ColumnValues(string column, string? search, TableFilter[] others) =>
        LocalTable.Values(all, TableCatalog.SocialContributions, column, others, search, (row, id) => row.Cell(id));

    public void StartAdding()
    {
        if (!canEdit) return;
        var last = all.OrderByDescending(x => x.Item.PaidOn).FirstOrDefault()?.Item;
        var previous = DateTime.Today.AddMonths(-1);
        newPeriod = ClosedPeriodAreas.Month(previous.Year * 100 + previous.Month);
        newPaidOn = DateTime.Today.ToString("dd.MM.yyyy", CultureInfo.InvariantCulture);
        newKind = Kinds[0]; newAmount = ""; newPerson = last?.PersonName ?? ""; newNotes = "";
        operationId = Guid.NewGuid();
        adding = true;
        ChangedAll();
    }

    public void CancelAdding() { adding = false; operationId = null; ChangedAll(); }

    public Task Add() => !canEdit || !adding ? Task.CompletedTask : run(async () =>
    {
        var period = CompanyTaxSettingsViewModel.ParseMonth(newPeriod) ?? throw new ArgumentException("Za miesiąc: wpisz miesiąc, np. 11.2026.");
        var paid = ParseDate(newPaidOn) ?? throw new ArgumentException("Data zapłaty: wpisz datę dd.mm.rrrr.");
        var amount = DocumentText.Decimal(newAmount, "Kwota") ?? throw new ArgumentException("Kwota: wpisz kwotę składki.");
        var request = new SocialContributionRequest(period, paid, newKind.Code, amount, DocumentText.Text(newPerson), DocumentText.Text(newNotes),
            OperationId: operationId ??= Guid.NewGuid());
        var added = await api.SaveSocialContribution(companyId, null, request);
        adding = false; operationId = null;
        all = [.. all, new SocialContributionRow(added)];
        Arrange(added.Id);
        report($"Dodano składkę: {new SocialContributionRow(added)}, {DocumentText.Amount(added.Amount)} zł.");
    });

    public Task Delete() => selected is not { } row || !canEdit ? Task.CompletedTask : run(async () =>
    {
        await api.DeleteSocialContribution(companyId, row.Item.Id, row.Item.RowVersion);
        all = [.. all.Where(x => x.Item.Id != row.Item.Id)];
        Arrange(null);
        report($"Usunięto składkę: {row}.");
    });

    // Edycja w komórce: zapis całego wpisu z jednym zmienionym polem i wersją wiersza (konflikt — 409, odśwież).
    private readonly CellEdits edits = new(run, report);
    public IReadOnlyDictionary<string, TableCellState> CellStates => edits.States;

    public Task WriteCell(SocialContributionRow row, string column, string? text) => !canEdit || !EditableColumns.Contains(column) ? Task.CompletedTask :
        edits.Write(row, column, text, () => Changed(nameof(CellStates)), async () =>
    {
        var before = TableFilters.Canonical(row.Cell(column)) ?? "";
        if ((text ?? "").Trim() == before) return;
        var request = Changed(row.Item, column, text);
        SocialContributionResponse updated;
        try { updated = await api.SaveSocialContribution(companyId, row.Item.Id, request); }
        catch (ApiException error) when (error.Code == "social_contribution_conflict")
        {
            await Read();
            throw;
        }
        all = [.. all.Select(x => x.Item.Id == updated.Id ? new SocialContributionRow(updated) : x)];
        Arrange(updated.Id);
        report("Zapisano zmianę składki.");
    });

    public static SocialContributionRequest Changed(SocialContributionResponse item, string column, string? text)
    {
        var value = DocumentText.Text(text);
        var request = new SocialContributionRequest(item.Period, item.PaidOn, item.Kind, item.Amount, item.PersonName, item.Notes, item.RowVersion);
        return column switch
        {
            "Period" => request with { Period = CompanyTaxSettingsViewModel.ParseMonth(value) ?? throw new ArgumentException("Za miesiąc: wpisz miesiąc, np. 11.2026.") },
            "PaidOn" => request with { PaidOn = ParseDate(value) ?? throw new ArgumentException("Data zapłaty: wpisz datę dd.mm.rrrr.") },
            "Kind" => request with { Kind = Kind(value) ?? throw new ArgumentException("Rodzaj: wpisz „Społeczne” albo „Zdrowotna”.") },
            "Amount" => request with { Amount = DocumentText.Decimal(value, "Kwota") ?? throw new ArgumentException("Kwota: wpisz kwotę składki.") },
            "PersonName" => request with { PersonName = value },
            "Notes" => request with { Notes = value },
            _ => throw new ArgumentException("Tej kolumny nie można zmienić.")
        };
    }

    private static string? Kind(string? text) => SocialContributionKinds.All.FirstOrDefault(k =>
        string.Equals(k, text, StringComparison.OrdinalIgnoreCase) || string.Equals(SocialContributionKinds.Label(k), text, StringComparison.CurrentCultureIgnoreCase));

    public static DateOnly? ParseDate(string? text) =>
        DateOnly.TryParseExact((text ?? "").Trim(), DateFormats, CultureInfo.InvariantCulture, DateTimeStyles.None, out var date) ? date : null;

    private void Changed([CallerMemberName] string? name = null) => PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(name));
    private void ChangedAll() => Changed(string.Empty);
}
