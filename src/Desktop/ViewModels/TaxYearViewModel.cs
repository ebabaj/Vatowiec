using System.ComponentModel;
using System.Globalization;
using System.Runtime.CompilerServices;
using Vatowiec.Desktop.Services;
using Vatowiec.SharedContracts;

namespace Vatowiec.Desktop.ViewModels;

// Krok obliczenia zaznaczonego okresu (panel pod tabelą).
public sealed record IncomeTaxStep(string Label, string Amount, bool IsResult = false);

// Wiersz ekranu zaliczek albo ryczałtu: okres roku, stawka, wpis użytkownika, zapisana wersja albo niezapłacona faktura.
public sealed class IncomeTaxTableRow(string view, object item, Func<string, object?> cell, string? rowVersion = null) : EditorRow, ITableRowValues
{
    private bool selected;
    // Zaznaczenie do wpisu zbiorczego — tylko w podpowiedziach niezapłaconych faktur.
    public bool Selected { get => selected; set => Set(ref selected, value); }
    public bool HasCheck => item is IncomeTaxUnpaidCandidate;
    public string Name => item is IncomeTaxUnpaidCandidate x ? x.Number ?? $"dokument {x.DocumentId}" : "";
    public string View => view;
    public object Item => item; // ID rekordu na pasku stanu
    public string? RowVersion => rowVersion;
    public object? Cell(string column) => cell(column);
    public int? Id => item switch
    {
        TaxAdjustmentItem x => x.Id,
        IncomeTaxPaymentItem x => x.Id,
        TaxSimplifiedBaseItem x => x.Id,
        TaxLossItem x => x.Id,
        IncomeTaxSaved x => x.Id,
        IncomeTaxUnpaidCandidate x => x.DocumentId,
        LumpSumAdjustmentItem x => x.Id,
        PrivateRentItem x => x.Id,
        LumpSumSaved x => x.Id,
        _ => null
    };
    // Ten sam wiersz po ponownym odczycie: rekord po Id, okres po miesiącu, stawka po źródle i wysokości.
    public string Key => item switch
    {
        IncomeTaxUnpaidCandidate x => $"{view}:{x.DocumentId}:{x.DueDate:yyyyMMdd}",
        LumpSumRow x => $"{view}:{x.Source}:{x.Rate}",
        _ => $"{view}:{Id ?? (item as IncomeTaxRow)?.Values.Period ?? (item as LumpSumPeriodRow)?.Values.Period}"
    };
}

// ADR-084 §7 i ADR-085 §5: wspólna część ekranów „Zaliczki na podatek dochodowy” i „Ryczałt” — rok i właściciel nad tabelą, jedna
// tabela zależna od widoku, wejście w widok szczegółowy i powrót do okresu, panel dodawania jednego wpisu, edycja w komórkach.
public abstract class TaxYearViewModel : INotifyPropertyChanged, ICountedTable
{
    public const string Periods = "Periods";
    public const string Adjustments = "Adjustments";
    public const string Payments = "Payments";
    public const string History = "History";

    protected readonly IVatowiecApiClient api;
    protected readonly Guid companyId;
    protected readonly bool canEdit;
    protected readonly Func<Func<Task>, Task> run;
    protected readonly Action<string> report;
    private readonly Func<string, TableSort[]>? sort;
    private readonly Func<string, TableFilter[]>? filters;
    private readonly CellEdits edits;
    protected IncomeTaxTableRow[] all = [], rows = [];
    protected IncomeTaxTableRow? current;
    protected string view = Periods;
    protected int year;
    protected int? contactId, historyPeriod;
    protected string? periodKey; // okres wskazany przed wejściem w widok szczegółowy
    protected bool adding;
    protected Guid? operationId;
    protected string newPeriod = "", newDate = "", newAmount = "", newText = "", newNotes = "";
    public event PropertyChangedEventHandler? PropertyChanged;

    protected TaxYearViewModel(IVatowiecApiClient api, Guid companyId, bool canEdit, Func<Func<Task>, Task> run, Action<string> report,
        Func<string, TableSort[]>? sort, Func<string, TableFilter[]>? filters, IEnumerable<int> years, int? year, int? contactId, DateOnly? today)
    {
        this.api = api; this.companyId = companyId; this.canEdit = canEdit; this.run = run; this.report = report; this.sort = sort; this.filters = filters;
        edits = new(run, report);
        // Domyślnie rok poprzedniego miesiąca: w styczniu rozlicza się jeszcze grudzień.
        this.year = year ?? (today ?? DateOnly.FromDateTime(DateTime.Today)).AddMonths(-1).Year;
        this.contactId = contactId;
        Years = [.. years.Append(this.year).Distinct().Order()];
    }

    // --- Rok, właściciel, widok ---

    public int[] Years { get; }
    public int Year { get => year; set { if (value == 0 || value == year) return; year = value; ChangedChoice(); } }
    public IncomeTaxOwner[] Owners { get; private set; } = [];
    public TaxCodeChoice[] OwnerChoices { get; private set; } = [];
    public bool HasManyOwners => Owners.Length > 1;
    public TaxCodeChoice? Owner
    {
        get => OwnerChoices.FirstOrDefault(x => x.Code == Text(contactId));
        set
        {
            if (value?.Code is not { } code || code == Text(contactId)) return;
            contactId = int.Parse(code, CultureInfo.InvariantCulture);
            ChangedChoice();
        }
    }
    public int? ContactId => contactId;
    public string OwnerName => Owners.FirstOrDefault(x => x.ContactId == contactId)?.Name ?? "";
    public string View => view;
    public bool IsPeriods => view == Periods;

    private void ChangedChoice()
    {
        historyPeriod = null; adding = false;
        if (view == History) view = Periods;
        ResetChoice();
        _ = Reload();
    }

    protected virtual void ResetChoice() { }

    public abstract string TableId { get; }
    private TableDefinition Table => TableCatalog.Find(TableId)!;
    public bool CanEdit => canEdit;
    public abstract bool CanEditView { get; }
    public abstract string[] EditableColumns { get; }

    // --- Tabela ---

    public IncomeTaxTableRow[] Rows => rows;
    // Lista po wymianie wierszy czyści swoje zaznaczenie — wiersz nadal widoczny zostaje wskazany (inaczej znikało obliczenie okresu).
    public IncomeTaxTableRow? Current { get => current; set { if (value is null && rows.Contains(current)) { Changed(); return; } current = value; ChangedAll(); } }
    protected abstract string CountName { get; }
    public string CountText => TableCounts.Text(CountName, TableCounts.Local(rows.Length, all.Length), rows.Length, false)
        + (all.Count(x => x.Selected) is > 0 and var marked ? $" · zaznaczone: {marked}" : "");
    public string CountHint => TableCounts.Hint(CountName, $"za {year} r.", "autofiltr", TableCounts.Local(rows.Length, all.Length), false);

    public Task Load() => Reload();
    public Task Refresh() => Reload();
    protected Task Reload() => run(Read);
    protected abstract Task Read();

    protected void Accept(IncomeTaxOwner[] owners, int? contact, IncomeTaxTableRow[] items)
    {
        Owners = owners;
        contactId = contact;
        // Stała lista wyboru, dopóki właściciele się nie zmienią (ComboBox porównuje pozycje).
        TaxCodeChoice[] choices = [.. owners.Select(x => new TaxCodeChoice(Text(x.ContactId), x.Name))];
        if (!choices.SequenceEqual(OwnerChoices)) OwnerChoices = choices;
        all = items;
        ArrangeRows();
    }

    protected void ArrangeRows()
    {
        var key = current?.Key;
        rows = LocalTable.Apply(all, Table, sort?.Invoke(TableId) ?? [], filters?.Invoke(TableId) ?? [], (row, column) => row.Cell(column));
        // Po odczycie okresów — ostatnio wskazany, a bez niego pierwszy do zapisania.
        current = all.FirstOrDefault(x => x.Key == key) ?? (IsPeriods ? all.FirstOrDefault(x => !IsSaved(x)) ?? all.LastOrDefault() : null);
        ChangedAll();
    }

    protected abstract bool IsSaved(IncomeTaxTableRow period);

    public Task Arrange() { ArrangeRows(); return Task.CompletedTask; }

    public TableColumnValuesResponse ColumnValues(string column, string? search, TableFilter[] others) =>
        LocalTable.Values(all, Table, column, others, search, (row, id) => row.Cell(id));

    // Wpłaty za okres: miesiąc albo trzy miesiące kwartału.
    protected static IncomeTaxPaymentItem[] PaymentsOf(IEnumerable<IncomeTaxPaymentItem> payments, int period, string? mode) =>
        [.. payments.Where(x => x.Value.Period <= period && x.Value.Period > period - (mode == AdvancePaymentModes.Quarterly ? 3 : 1))];

    // Jedyna wpłata okresu, którą można poprawić w komórce okresu.
    protected static IncomeTaxPaymentItem OnlyPayment(IncomeTaxPaymentItem[] payments) => payments switch
    {
        [var one] => one,
        [] => throw new ArgumentException("Nie ma jeszcze wpłaty za ten okres — użyj „Dodaj wpłatę” (data i kwota)."),
        _ => throw new ArgumentException("Za ten okres jest kilka wpłat — popraw je w widoku „Wpłaty”.")
    };

    protected static string StateText(bool saved, bool changed, bool blocked) =>
        saved ? changed ? "zmieniło się po zapisie" : "zapisano" : blocked ? "wstrzymane" : "nie zapisano";

    public static string PeriodName(int period, string? mode) =>
        mode == AdvancePaymentModes.Quarterly ? $"{(period % 100 + 2) / 3}. kwartał {period / 100}" : ClosedPeriodAreas.Month(period);

    protected static string Zloty(decimal? value) => value is { } x ? DocumentText.Amount(x) + " zł" : "—";

    // --- Widoki ---

    protected abstract int? CurrentPeriod { get; }

    public Task Open(string target)
    {
        if (target == History)
        {
            if (CurrentPeriod is not { } period) return Task.CompletedTask;
            historyPeriod = period;
        }
        if (IsPeriods) periodKey = current?.Key;
        adding = false;
        view = target;
        current = null;
        all = rows = [];
        ChangedAll();
        return Reload();
    }

    public async Task Back()
    {
        await Open(Periods);
        if (all.FirstOrDefault(x => x.Key == periodKey) is { } row) Current = row;
    }

    // --- Dodawanie (panel jednego wpisu pod tabelą) ---

    public bool IsAdding => adding;
    public string NewPeriod { get => newPeriod; set { newPeriod = value ?? ""; Changed(); } }
    public string NewDate { get => newDate; set { newDate = value ?? ""; Changed(); } }
    public string NewAmount { get => newAmount; set { newAmount = value ?? ""; Changed(); } }
    public string NewText { get => newText; set { newText = value ?? ""; Changed(); } }
    public string NewNotes { get => newNotes; set { newNotes = value ?? ""; Changed(); } }

    // Pola panelu na początku: okres wskazany na liście okresów i dzisiejsza data.
    protected void BeginAdding()
    {
        newPeriod = periodKey?.Split(':')[^1] is { Length: 6 } key ? ClosedPeriodAreas.Month(int.Parse(key, CultureInfo.InvariantCulture)) : $"01.{year}";
        newDate = DateTime.Today.ToString("dd.MM.yyyy", CultureInfo.InvariantCulture);
        newAmount = newText = newNotes = "";
        operationId = Guid.NewGuid();
        adding = true;
    }

    public void CancelAdding() { adding = false; operationId = null; ChangedAll(); }

    // --- Edycja w komórkach i zamiana tekstu na wartości ---

    public IReadOnlyDictionary<string, TableCellState> CellStates => edits.States;

    protected Task EditCell(IncomeTaxTableRow row, string column, string? text, Func<string?, Task> write) =>
        row.View != view || !EditableColumns.Contains(column) ? Task.CompletedTask : edits.Write(row, column, text, () => Changed(nameof(CellStates)), async () =>
    {
        if ((text ?? "").Trim() == (TableFilters.Canonical(row.Cell(column)) ?? "")) return;
        try { await write(DocumentText.Text(text)); }
        catch (ApiException error) when (error.Code == "income_tax_item_conflict")
        {
            await Read();
            throw;
        }
    });

    protected static ArgumentException ReadOnly() => new("Tej kolumny nie można zmienić.");

    protected static string? Code(TaxCodeChoice[] choices, string? text) => choices.FirstOrDefault(x =>
        x.Code == text || string.Equals(x.Label, text, StringComparison.CurrentCultureIgnoreCase))?.Code;

    protected static int Month(string? text) => CompanyTaxSettingsViewModel.ParseMonth(text) ?? throw new ArgumentException("Miesiąc: wpisz np. 01.2027.");

    protected static DateOnly Date(string? text, string name = "Data wpłaty") =>
        SocialContributionsViewModel.ParseDate(text) ?? throw new ArgumentException($"{name}: wpisz datę dd.mm.rrrr.");

    protected static decimal Number(string? text, string name) => DocumentText.Decimal(text, name) ?? throw new ArgumentException($"{name}: wpisz kwotę.");

    protected static int FullYear(string? text, string name) =>
        int.TryParse((text ?? "").Trim(), NumberStyles.None, CultureInfo.InvariantCulture, out var value) && value is >= 2000 and <= 9990
            ? value : throw new ArgumentException($"{name}: wpisz rok, np. 2025.");

    protected static string? Text(int? value) => value?.ToString(CultureInfo.InvariantCulture);

    public static IncomeTaxPaymentDraft Changed(IncomeTaxPaymentDraft x, string column, string? value) => column switch
    {
        "Period" => x with { Period = Month(value) },
        "PaidOn" => x with { PaidOn = Date(value) },
        "Amount" => x with { Amount = Number(value, "Kwota") },
        "Notes" => x with { Notes = value },
        _ => throw ReadOnly()
    };

    protected void Changed([CallerMemberName] string? name = null) => PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(name));
    protected void ChangedAll() => Changed(string.Empty);
}
