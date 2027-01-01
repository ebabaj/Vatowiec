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
    public bool IsSummary { get; init; } // podsumowanie kwartału — wyróżnione, poza sumą miesięcy
    public int? ContactId { get; init; } // podatnik, którego dotyczy okres (ADR-084 §11.8)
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
        TaxOwnCell x => x.Saved?.Id,
        _ => null
    };
    // Wiersz jednego podatnika: ten sam okres u innego wspólnika to inny wiersz.
    public string Key => ContactId is { } contact ? $"{contact}/{Place}" : Place;
    // Ten sam wiersz po ponownym odczycie: rekord po Id, okres po miesiącu, stawka po źródle i wysokości.
    public string Place => item switch
    {
        IncomeTaxUnpaidCandidate x => $"{view}:{x.DocumentId}:{x.DueDate:yyyyMMdd}",
        LumpSumRow x => $"{view}:{x.Source}:{x.Rate}",
        TaxOwnCell x => $"{view}:{x.Name}:{x.Month}",
        IncomeTaxMonthSummary x => $"{view}:M:{x.Period}",
        CompanyTaxRow x => $"{view}:{x.Kind}:{x.Period}",
        _ => $"{view}:{Id ?? (item as IncomeTaxRow)?.Values.Period ?? (item as LumpSumPeriodRow)?.Values.Period}"
    };
}

// Okres w tabeli: nazwa do pokazania, kolejność według kalendarza (miesiące, a po nich podsumowanie ich kwartału).
public sealed record PeriodCell(int Order, string Text) : IComparable
{
    public int CompareTo(object? other) => other is PeriodCell x ? Order.CompareTo(x.Order) : 1;
    public override string ToString() => Text;
}

// ADR-086 §6: wielkość z reguł podatkowych do wpisania — na cały rok (Month puste) albo na miesiąc; Saved — wpisana wartość.
public sealed record TaxOwnCell(string Name, string Description, int? Month, TaxOwnValueItem? Saved);

// ADR-084 §7 i ADR-085 §5: wspólna część ekranów „Zaliczki na podatek dochodowy” i „Ryczałt” — rok i właściciel nad tabelą, jedna
// tabela zależna od widoku, wejście w widok szczegółowy i powrót do okresu, panel dodawania jednego wpisu, edycja w komórkach.
public abstract partial class TaxYearViewModel : INotifyPropertyChanged, ICountedTable
{
    public const string Periods = "Periods";
    public const string Adjustments = "Adjustments";
    public const string Payments = "Payments";
    public const string History = "History";
    public const string OwnData = "OwnData";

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
    protected string? periodPlace; // okres wskazany przed wejściem w widok szczegółowy
    private string? returnTo; // okres do wskazania po najbliższym odczycie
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

    public int[] Years { get; private set; }
    public int Year { get => year; set { if (value == 0 || value == year) return; year = value; ChangedChoice(false); } }
    public IncomeTaxOwner[] Owners { get; private set; } = [];
    public TaxCodeChoice[] OwnerChoices { get; private set; } = [];
    public bool HasManyOwners => Owners.Length > 1;

    // ADR-084 §11.8, ADR-085 §5.1: „Wszyscy podatnicy” — okresy wszystkich wspólników w jednej tabeli. contactId jest wtedy podatnikiem zaznaczonego wiersza,
    // więc każda operacja dotyczy właśnie jego; widoki szczegółowe pokazują jednego podatnika, a „Wróć” prowadzi z powrotem do wszystkich.
    public static readonly TaxCodeChoice EveryoneChoice = new("*", "Wszyscy podatnicy");
    protected bool everyone;
    protected virtual bool OffersEveryone => false;
    public bool IsEveryone => everyone && !company && IsPeriods;
    public bool RemembersEveryone => everyone && !company; // powrót na ekran, np. z księgi
    // Czy wiadomo, kogo dotyczy operacja: w widoku wszystkich — tylko z zaznaczonym wierszem.
    public bool HasTaxpayer => !IsCompany && (!IsEveryone || current is not null);

    public TaxCodeChoice? Owner
    {
        get => IsCompany ? CompanyChoice : IsEveryone ? EveryoneChoice : OwnerChoices.FirstOrDefault(x => x.Code == Text(contactId));
        set
        {
            if (value?.Code is not { } code || code == Owner?.Code) return;
            var before = everyone || company;
            if (code == EveryoneChoice.Code || code == CompanyChoice.Code)
            {
                everyone = code == EveryoneChoice.Code;
                company = !everyone;
                // Z widoku szczegółowego — jak „Wróć do rozliczenia”.
                if (!IsPeriods) { choice++; ResetChoice(true); _ = Back(); return; }
            }
            else
            {
                if (IsPeriods) everyone = company = false;
                contactId = int.Parse(code, CultureInfo.InvariantCulture);
            }
            ChangedChoice(before || everyone || company);
        }
    }
    public int? ContactId => contactId;
    public string OwnerName => NameOf(contactId);
    protected string NameOf(int? contact) => Owners.FirstOrDefault(x => x.ContactId == contact)?.Name ?? "";
    // Dopisek do komunikatu, gdy w tabeli są rozliczenia kilku osób.
    protected string Whom(int? contact) => IsEveryone && NameOf(contact) is { Length: > 0 } name ? $" — {name}" : "";
    public string View => view;
    public bool IsPeriods => view == Periods;

    // Zmiana roku albo właściciela w trakcie odczytu: odpowiedź dla poprzedniego wyboru jest pomijana, a odczyt powtarza się dla nowego.
    private int choice, reading;

    // Odpowiedź dla poprzedniego wyboru — odczyt i tak się powtórzy.
    protected bool IsOutdated => reading != choice;

    private void ChangedChoice(bool sameYear)
    {
        choice++;
        historyPeriod = null; adding = false;
        var detail = !IsPeriods;
        if (view == History) view = Periods;
        ResetChoice(sameYear);
        if (detail && IsPeriods) returnTo = periodPlace; // widok dotyczył poprzedniej osoby — wraca do okresu, z którego go otwarto
        _ = Reload();
    }

    // keep — przejście między widokiem wszystkich a jednym podatnikiem tego samego roku: wybory przy podatnikach zostają.
    protected virtual void ResetChoice(bool keep) { }

    public abstract string TableId { get; }
    private TableDefinition Table => TableCatalog.Find(TableId)!;
    public bool CanEdit => canEdit;
    public abstract bool CanEditView { get; }
    public abstract string[] EditableColumns { get; }

    // --- Tabela ---

    public IncomeTaxTableRow[] Rows => rows;
    // Lista po wymianie wierszy czyści swoje zaznaczenie — wiersz nadal widoczny zostaje wskazany (inaczej znikało obliczenie okresu).
    public IncomeTaxTableRow? Current { get => current; set { if (value is null && rows.Contains(current)) { Changed(); return; } current = value; FollowTaxpayer(); ChangedAll(); } }
    private void FollowTaxpayer() { if (IsEveryone && current?.ContactId is { } contact) contactId = contact; }
    public string PartLabel => CountName;
    protected abstract string CountName { get; }
    public virtual string CountText => IsCompany ? CompanyCount : TableCounts.Text(CountName, TableCounts.Local(rows.Length, all.Length), rows.Length, false)
        + (all.Count(x => x.Selected) is > 0 and var marked ? $" · zaznaczone: {marked}" : "");
    public string CountHint => TableCounts.Hint(CountName, $"za {year} r.", "autofiltr", TableCounts.Local(rows.Length, all.Length), false);

    public Task Load() => Reload();
    public Task Refresh() => Reload();
    // Okno zamknięte albo z inną firmą — czekający odczyt listy przestaje czekać (LatestRead).
    public Func<bool>? Abandoned { get; init; }
    private LatestRead? latest;
    protected Task Reload() => (latest ??= new(run, () => (choice, view, historyPeriod), Read, Abandoned)).Run();
    protected Task Read() { reading = choice; return ReadYear(); }
    protected abstract Task ReadYear();

    // --- Reguły roku (ADR-086) i wielkości, które według nich wpisuje użytkownik ---

    protected TaxRuleSet[] rules = [];
    private TaxOwnValueItem[] ownValues = [];
    public bool HasOwnData => ownValues.Length > 0 || rules.Any(x => x.OwnData.Length > 0);

    protected void AcceptRules(TaxRuleSet[] set, int[] years, TaxOwnValueItem[] own)
    {
        rules = set; ownValues = own;
        // Lista lat zmienia się tylko z nowymi regułami — wymiana listy czyści wybór w ComboBox.
        int[] all = [.. years.Append(year).Distinct().Order()];
        if (!all.SequenceEqual(Years)) Years = all;
    }

    // Wiersz dla każdej wielkości z reguł: roczna — jeden, miesięczna — na każdy miesiąc obowiązywania; na końcu wartości, których reguły już nie używają.
    protected IncomeTaxTableRow[] OwnRows()
    {
        var cells = new List<TaxOwnCell>();
        foreach (var item in rules.SelectMany(x => x.OwnData).DistinctBy(x => (x.Name, x.Monthly)))
        {
            int?[] months = item.Monthly
                ? [.. Enumerable.Range(1, 12).Where(m => rules.Any(x => x.Covers(year * 100 + m) && x.OwnData.Any(o => o.Name == item.Name && o.Monthly))).Select(m => (int?)m)] : [null];
            cells.AddRange(months.Select(m => new TaxOwnCell(item.Name, item.Description, m, ownValues.FirstOrDefault(x => x.Value.Name == item.Name && x.Value.Month == m))));
        }
        cells.AddRange(ownValues.Where(x => cells.All(c => c.Saved?.Id != x.Id)).Select(x => new TaxOwnCell(x.Value.Name!, "(reguły tego roku jej nie używają)", x.Value.Month, x)));
        return [.. cells.Select(x => new IncomeTaxTableRow(OwnData, x, column => column switch
        {
            "Description" => x.Description,
            "Month" => x.Month is { } m ? ClosedPeriodAreas.Month(year * 100 + m) : "cały rok",
            "Amount" => x.Saved?.Value.Amount,
            "Notes" => x.Saved?.Value.Notes,
            "Name" => x.Name,
            _ => null
        }, x.Saved?.RowVersion))];
    }

    protected static readonly string[] OwnColumns = ["Amount", "Notes"];

    // Pusta wartość usuwa wpis (wielkość znów jest nieznana), zero jest wartością.
    protected async Task WriteOwn(TaxOwnCell cell, string column, string? value, Func<int?, IncomeTaxWriteRequest<TaxOwnValueDraft>, Task> save, Func<int, string, Task> delete)
    {
        if (contactId is not { } contact) return;
        if (column == "Amount" && value is null)
        {
            if (cell.Saved is { } old) await delete(old.Id, old.RowVersion);
            return;
        }
        if (cell.Saved is null && column != "Amount") throw new ArgumentException("Najpierw wpisz wartość.");
        var draft = cell.Saved?.Value ?? new TaxOwnValueDraft(contact, year, cell.Month, cell.Name, null);
        draft = column == "Amount" ? draft with { Amount = Number(value, "Wartość") } : draft with { Notes = value };
        await (cell.Saved is { } saved ? save(saved.Id, new(draft, saved.RowVersion)) : save(null, new(draft, OperationId: Guid.NewGuid())));
    }

    // Kroki z reguł: co i ile odjęto albo dodano; gdy limit nie pozwolił na całość, w nawiasie kwota, która przysługiwała.
    protected static IEnumerable<IncomeTaxStep> RuleSteps(TaxStepResult[]? steps, string place) => (steps ?? [])
        .Where(x => x.Place == place && x.Action != TaxRuleActions.Unpaid && (x.Used != 0 || x.Amount != 0))
        .Select(x => new IncomeTaxStep(x.Name + (x.Amount != x.Used ? $" (z {Zloty(x.Amount)})" : ""), (x.Action == TaxRuleActions.Deduct ? "− " : "") + Zloty(x.Used)));

    protected void Accept(IncomeTaxOwner[] owners, int? contact, IncomeTaxTableRow[] items)
    {
        if (IsOutdated) return;
        Owners = owners;
        contactId = contact;
        if (owners.Length < 2) everyone = company = false; // został jeden podatnik — zwykły ekran
        // Stała lista wyboru, dopóki właściciele się nie zmienią (ComboBox porównuje pozycje).
        TaxCodeChoice[] choices = [.. OffersEveryone && owners.Length > 1 ? new[] { EveryoneChoice, CompanyChoice } : [], .. owners.Select(x => new TaxCodeChoice(Text(x.ContactId), x.Name))];
        if (!choices.SequenceEqual(OwnerChoices)) OwnerChoices = choices;
        all = items;
        ArrangeRows();
    }

    protected void ArrangeRows()
    {
        var place = returnTo ?? current?.Place;
        returnTo = null;
        rows = LocalTable.Apply(all, Table, sort?.Invoke(TableId) ?? [], filters?.Invoke(TableId) ?? [], (row, column) => row.Cell(column));
        // Po odczycie okresów — ostatnio wskazany, a bez niego pierwszy do zapisania.
        current = Find(place, contactId) ?? (IsCompany ? LastCounted() : IsPeriods ? FirstToSettle(contactId) : null);
        FollowTaxpayer();
        ChangedAll();
        TableRows.Select(rows, current);
    }

    // W widoku wszystkich wskazany może być tylko wiersz widoczny: operacja nie może dotyczyć kogoś, kogo ukrył filtr.
    private IncomeTaxTableRow[] Selectable => IsEveryone || IsCompany ? rows : all;

    private IncomeTaxTableRow? Find(string? place, int? contact) =>
        place is null ? null : Selectable.FirstOrDefault(x => x.Place == place && (x.ContactId is null || x.ContactId == contact));

    // Pierwszy okres do zapisania, a gdy zapisano wszystkie — ostatni; najpierw u tego samego podatnika.
    private IncomeTaxTableRow? FirstToSettle(int? contact)
    {
        IncomeTaxTableRow[] settled = [.. Selectable.Where(IsSettled)], own = [.. settled.Where(x => x.ContactId == contact)];
        if (own.Length > 0) settled = own;
        return settled.FirstOrDefault(x => !IsSaved(x)) ?? settled.LastOrDefault();
    }

    protected abstract bool IsSaved(IncomeTaxTableRow period);
    // Wiersz okresu, za który liczy się zaliczkę (przy kwartalnych miesiące są tylko zestawieniem).
    protected virtual bool IsSettled(IncomeTaxTableRow period) => true;

    public Task Arrange() { ArrangeRows(); return Task.CompletedTask; }

    public TableColumnValuesResponse ColumnValues(string column, string? search, TableFilter[] others) =>
        LocalTable.Values(all, Table, column, others, search, (row, id) => row.Cell(id));

    // Wpłaty za okres: miesiąc albo trzy miesiące kwartału.
    protected static IncomeTaxPaymentItem[] PaymentsOf(IEnumerable<IncomeTaxPaymentItem> payments, int period, string? mode) =>
        [.. payments.Where(x => x.Value.Period <= period && x.Value.Period > period - (mode == AdvancePaymentModes.Quarterly ? 3 : 1))];

    // --- Wpłata wpisywana w tabeli okresów (ADR-084 §11.4): kwota i data w dowolnej kolejności; zapis, gdy znane są obie ---

    private readonly Dictionary<(int Contact, int Period), IncomeTaxPaymentDraft> started = [];
    private readonly Dictionary<IncomeTaxPaymentDraft, Guid> paymentKeys = []; // ponowienie po utraconej odpowiedzi nie doda drugiej wpłaty
    public bool HasStartedPayments => started.Count > 0;

    private IncomeTaxPaymentDraft? Started(int? contact, int period) => contact is { } id ? started.GetValueOrDefault((id, period)) : null;

    // Podatnika podaje wiersz, a nie zaznaczenie: Enter i Tab przesuwają zaznaczenie, zanim skończy się zapis.
    protected Func<string, object?> PaymentCells(int? contact, int period, IncomeTaxPaymentItem[] payments)
    {
        if (payments.Length > 0 && contact is { } id) started.Remove((id, period));
        return column => column switch
        {
            "Paid" => payments.Length == 0 ? Started(contact, period)?.Amount : payments.Sum(x => x.Value.Amount),
            "PaidOn" => payments.Length == 0 ? Started(contact, period)?.PaidOn : payments.Max(x => x.Value.PaidOn),
            "PaymentNotes" => payments switch { [] => Started(contact, period)?.Notes, [var one] => one.Value.Notes, _ => null },
            _ => null
        };
    }

    protected async Task WritePayment(int? taxpayer, int period, string? mode, IncomeTaxPaymentItem[] payments, string column, string? value, Func<int?, IncomeTaxWriteRequest<IncomeTaxPaymentDraft>, Task> save)
    {
        var field = column switch { "Paid" => "Amount", "PaymentNotes" => "Notes", _ => column };
        if (payments.Length > 0)
        {
            var saved = OnlyPayment(payments);
            await save(saved.Id, new(Changed(saved.Value, field, value), saved.RowVersion));
            await Read();
            report("Zapisano zmianę.");
            return;
        }
        if (taxpayer is not { } contact) return;
        var draft = Started(contact, period) ?? new(contact, period, null, null);
        draft = (field, value) switch
        {
            ("Amount", null) => draft with { Amount = null },
            ("PaidOn", null) => draft with { PaidOn = null },
            _ => Changed(draft, field, value)
        };
        if (value is not null && draft.Validate().TryGetValue(field, out var errors)) throw new ArgumentException(errors[0]);
        if (draft is { Amount: { } amount, PaidOn: { } date })
        {
            if (!paymentKeys.TryGetValue(draft, out var key)) paymentKeys[draft] = key = Guid.NewGuid();
            await save(null, new(draft, OperationId: key));
            paymentKeys.Remove(draft);
            started.Remove((contact, period));
            await Read();
            report($"Zapisano wpłatę za {PeriodName(period, mode)}{Whom(contact)}: {Zloty(amount)}, {date:dd.MM.yyyy}.");
            return;
        }
        if (draft is { Amount: null, PaidOn: null, Notes: null }) started.Remove((contact, period)); else started[(contact, period)] = draft;
        Changed(nameof(CellStates)); // te same wiersze: kursor zostaje w tabeli
        report(draft switch
        {
            { Amount: null, PaidOn: null, Notes: null } => "Usunięto niezapisaną wpłatę.",
            { Amount: null, PaidOn: null } => "Wpisz jeszcze kwotę i datę wpłaty — wtedy wpłata się zapisze.",
            { Amount: null } => "Wpisz jeszcze kwotę — wtedy wpłata się zapisze.",
            _ => "Wpisz jeszcze datę wpłaty — wtedy wpłata się zapisze."
        });
    }

    // Brakujące pole rozpoczętej wpłaty ma znacznik w tabeli.
    private Dictionary<string, TableCellState> WithStartedPayments()
    {
        var states = new Dictionary<string, TableCellState>(edits.States);
        foreach (var row in IsPeriods ? all : [])
            if (((row.Item as IncomeTaxRow)?.Values.Period ?? (row.Item as LumpSumPeriodRow)?.Values.Period) is { } period && Started(row.ContactId ?? contactId, period) is { } draft)
            {
                if (draft.Amount is null) states.TryAdd(MainViewModel.CellKey(row, "Paid"), new("Warning", null, "Wpisz kwotę — bez niej wpłata nie jest zapisana."));
                if (draft.PaidOn is null) states.TryAdd(MainViewModel.CellKey(row, "PaidOn"), new("Warning", null, "Wpisz datę wpłaty — bez niej wpłata nie jest zapisana."));
            }
        return states;
    }

    // Jedyna wpłata okresu, którą można poprawić w komórce okresu.
    private static IncomeTaxPaymentItem OnlyPayment(IncomeTaxPaymentItem[] payments) => payments switch
    {
        [var one] => one,
        _ => throw new ArgumentException("Za ten okres jest kilka wpłat — popraw je w widoku „Wpłaty”.")
    };

    protected static string StateText(bool saved, bool changed, bool blocked) =>
        saved ? changed ? "zmieniło się po zapisie" : "zapisano" : blocked ? "wstrzymane" : "nie zapisano";

    public static string PeriodName(int period, string? mode) =>
        mode == AdvancePaymentModes.Quarterly ? $"{(period % 100 + 2) / 3}. kwartał {period / 100}" : ClosedPeriodAreas.Month(period);

    protected static string Zloty(decimal? value) => value is { } x ? DocumentText.Amount(x) + " zł" : "—";

    // --- Widoki ---

    protected abstract int? CurrentPeriod { get; }
    public int? ShownPeriod => CurrentPeriod;

    public Task Open(string target)
    {
        if (target == History)
        {
            if (CurrentPeriod is not { } period) return Task.CompletedTask;
            historyPeriod = period;
        }
        if (IsPeriods && target != Periods) periodPlace = current?.Place;
        adding = false;
        view = target;
        current = null;
        all = rows = [];
        ChangedAll();
        return Reload();
    }

    public async Task Back()
    {
        var contact = contactId; // w widoku wszystkich odczyt wskazuje wiersz i przestawia podatnika
        await Open(Periods);
        if ((Find(periodPlace, contact) ?? (IsEveryone ? FirstToSettle(contact) : null)) is { } row) Current = row;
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
        newPeriod = periodPlace?.Split(':')[^1] is { Length: 6 } key ? ClosedPeriodAreas.Month(int.Parse(key, CultureInfo.InvariantCulture)) : $"01.{year}";
        newDate = DateTime.Today.ToString("dd.MM.yyyy", CultureInfo.InvariantCulture);
        newAmount = newText = newNotes = "";
        operationId = Guid.NewGuid();
        adding = true;
    }

    public void CancelAdding() { adding = false; operationId = null; ChangedAll(); }

    // --- Edycja w komórkach i zamiana tekstu na wartości ---

    public IReadOnlyDictionary<string, TableCellState> CellStates => started.Count == 0 ? edits.States : WithStartedPayments();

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
