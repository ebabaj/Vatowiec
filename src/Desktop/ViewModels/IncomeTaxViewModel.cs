using System.ComponentModel;
using System.Globalization;
using System.Runtime.CompilerServices;
using System.Runtime.ExceptionServices;
using Vatowiec.Desktop.Services;
using Vatowiec.SharedContracts;

namespace Vatowiec.Desktop.ViewModels;

// Krok obliczenia zaznaczonego okresu (panel pod tabelą).
public sealed record IncomeTaxStep(string Label, string Amount, bool IsResult = false);

// Wiersz ekranu zaliczek: okres roku, korekta, wpłata, podstawa uproszczona, strata, zapisana wersja albo niezapłacona faktura.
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
        _ => null
    };
    // Ten sam wiersz po ponownym odczycie: rekord po Id, okres po miesiącu.
    public string Key => item is IncomeTaxUnpaidCandidate x ? $"{view}:{x.DocumentId}:{x.DueDate:yyyyMMdd}" : $"{view}:{Id ?? (item as IncomeTaxRow)?.Values.Period}";
}

// ADR-084 §7: DOKUMENTY → Zaliczki na podatek dochodowy. Rok i podatnik nad tabelą; okresy roku z obliczeniem krok po kroku,
// a w osobnych widokach korekty, wpłaty, straty, podstawa uproszczona i zapisane wersje. Liczy serwer; ekran niczego nie zakłada.
public sealed class IncomeTaxViewModel : INotifyPropertyChanged, ICountedTable
{
    public const string Periods = "Periods";
    public const string Adjustments = "Adjustments";
    public const string Payments = "Payments";
    public const string Bases = "Bases";
    public const string Losses = "Losses";
    public const string History = "History";
    public const string Unpaid = "Unpaid";

    public static readonly TaxCodeChoice[] AdjustmentKinds = [.. TaxAdjustmentKinds.All.Select(x => new TaxCodeChoice(x, TaxAdjustmentKinds.Label(x)))];
    public static readonly TaxCodeChoice[] LossKinds = [.. TaxLossDeductionKinds.All.Select(x => new TaxCodeChoice(x, TaxLossDeductionKinds.Label(x)))];

    private readonly IVatowiecApiClient api;
    private readonly Guid companyId;
    private readonly bool canEdit;
    private readonly Func<Func<Task>, Task> run;
    private readonly Action<string> report;
    private readonly Func<string, TableSort[]>? sort;
    private readonly Func<string, TableFilter[]>? filters;
    private readonly CellEdits edits;
    private IncomeTaxYearResponse? data;
    private IncomeTaxTableRow[] all = [], rows = [];
    private IncomeTaxTableRow? current;
    private string view = Periods;
    private int year;
    private int? contactId, historyPeriod;
    private bool? yearEndInventory;
    private bool adding, oneTimeUsed;
    private Guid? operationId;
    private string newPeriod = "", newDate = "", newAmount = "", newText = "", newNotes = "", newSecond = "", newThird = "";
    private TaxCodeChoice newKind = AdjustmentKinds[0], newLossKind = LossKinds[0];
    public event PropertyChangedEventHandler? PropertyChanged;

    public IncomeTaxViewModel(IVatowiecApiClient api, Guid companyId, bool canEdit, Func<Func<Task>, Task> run, Action<string> report,
        Func<string, TableSort[]>? sort = null, Func<string, TableFilter[]>? filters = null, int? year = null, int? contactId = null, DateOnly? today = null)
    {
        this.api = api; this.companyId = companyId; this.canEdit = canEdit; this.run = run; this.report = report; this.sort = sort; this.filters = filters;
        edits = new(run, report);
        // Domyślnie rok poprzedniego miesiąca: w styczniu rozlicza się jeszcze grudzień.
        this.year = year ?? (today ?? DateOnly.FromDateTime(DateTime.Today)).AddMonths(-1).Year;
        this.contactId = contactId;
        Years = [.. IncomeTaxRules.TaxYears.Select(x => x.Year).Append(this.year).Distinct().Order()];
    }

    // --- Rok, podatnik, widok ---

    public int[] Years { get; }
    public int Year { get => year; set { if (value == 0 || value == year) return; year = value; yearEndInventory = null; historyPeriod = null; adding = false; if (view == History) view = Periods; _ = Reload(); } }
    public IncomeTaxOwner[] Owners => data?.Owners ?? [];
    public TaxCodeChoice[] OwnerChoices { get; private set; } = [];
    public bool HasManyOwners => Owners.Length > 1;
    public TaxCodeChoice? Owner
    {
        get => OwnerChoices.FirstOrDefault(x => x.Code == Text(contactId));
        set
        {
            if (value?.Code is not { } code || code == Text(contactId)) return;
            contactId = int.Parse(code, CultureInfo.InvariantCulture); yearEndInventory = null; historyPeriod = null; adding = false;
            if (view == History) view = Periods;
            _ = Reload();
        }
    }
    public int? ContactId => contactId;
    public string OwnerName => Owners.FirstOrDefault(x => x.ContactId == contactId)?.Name ?? "";
    public bool? YearEndInventory => yearEndInventory; // wybór na ekranie; null — jak w zapisanym rozliczeniu grudnia
    public string View => view;
    public bool IsPeriods => view == Periods;
    public string ViewTitle => view switch
    {
        Adjustments => "Korekty i odliczenia",
        Payments => "Wpłaty zaliczek",
        Bases => "Podstawa zaliczek uproszczonych — dochód z zeznania",
        Losses => "Straty z lat ubiegłych",
        Unpaid => "Niezapłacone faktury — 90 dni po terminie płatności",
        History => historyPeriod is { } x ? $"Zapisane wersje rozliczenia za {ClosedPeriodAreas.Month(x)}" : "Zapisane wersje",
        _ => ""
    };
    public string TableId => TableOf(view);
    public static string TableOf(string view) => view switch
    {
        Adjustments => "IncomeTaxAdjustments",
        Payments => "IncomeTaxPayments",
        Bases => "IncomeTaxBases",
        Losses => "IncomeTaxLosses",
        History => "IncomeTaxHistory",
        Unpaid => "IncomeTaxUnpaid",
        _ => "IncomeTaxPeriods"
    };
    public static readonly string[] Tables = [.. new[] { Periods, Adjustments, Payments, Bases, Losses, History, Unpaid }.Select(TableOf)];
    private TableDefinition Table => TableCatalog.Find(TableId)!;

    public bool CanEdit => canEdit;
    public bool CanEditView => view switch { Periods or History => false, Losses => data?.CanEditLosses == true, _ => canEdit } && data?.ContactId is not null;
    public bool IsSimplified => data?.Mode == AdvancePaymentModes.Simplified || data?.SimplifiedBases.Length > 0;
    public string TermsText => data?.Form is { } form && data.Mode is { } mode
        ? $"{IncomeTaxForms.Label(form)} · zaliczki: {AdvancePaymentModes.Label(mode).ToLowerInvariant()}" : "";
    public string TermsHint => data?.RulesSource is { } source ? $"Reguły {data.RulesVersion}: {source}" : "";
    public string Problem => data?.Problem ?? "";

    // --- Tabela ---

    public IncomeTaxTableRow[] Rows => rows;
    public IncomeTaxTableRow? Current { get => current; set { current = value; ChangedAll(); } }
    public string CountText => TableCounts.Text(CountName, TableCounts.Local(rows.Length, all.Length), rows.Length, false)
        + (all.Count(x => x.Selected) is > 0 and var marked ? $" · zaznaczone: {marked}" : "");
    public string CountHint => TableCounts.Hint(CountName, $"za {year} r.", "autofiltr", TableCounts.Local(rows.Length, all.Length), false);
    private string CountName => view switch { Adjustments => "Korekty", Payments => "Wpłaty", Bases => "Podstawy", Losses => "Straty", History => "Wersje", Unpaid => "Faktury", _ => "Okresy" };
    public string ListStatus => data is null || Problem.Length > 0 && IsPeriods || all.Length > 0 ? "" : view switch
    {
        Adjustments => $"Brak korekt i odliczeń w {year} r.",
        Payments => $"Brak wpisanych wpłat zaliczek za {year} r.",
        Bases => $"Brak dochodu z zeznania dla zaliczek uproszczonych {year} r.",
        Losses => "Brak strat z lat ubiegłych.",
        History => "Tego okresu jeszcze nie zapisano.",
        Unpaid => data.Mode == AdvancePaymentModes.Simplified ? "Przy zaliczkach uproszczonych tych korekt nie stosuje się (art. 44 ust. 17 dotyczy zaliczek z ust. 3 i 3f–3h)."
            : $"Brak faktur z księgi, dla których 90 dni od terminu płatności przypada w {year} r.",
        _ => $"Nie ma jeszcze okresów do rozliczenia w {year} r."
    };

    public Task Load() => Reload();
    public Task Refresh() => Reload();
    private Task Reload() => run(Read);

    private async Task Read()
    {
        var response = await api.IncomeTaxYear(companyId, year, contactId, yearEndInventory);
        var saved = view == History && historyPeriod is { } period && response.ContactId is { } id ? await api.IncomeTaxHistory(companyId, id, period) : [];
        var unpaid = view == Unpaid && response.ContactId is { } taxpayer && response.Mode != AdvancePaymentModes.Simplified
            ? await api.IncomeTaxUnpaid(companyId, year, taxpayer) : [];
        data = response;
        contactId = response.ContactId;
        // Stała lista wyboru, dopóki podatnicy się nie zmienią (ComboBox porównuje pozycje).
        TaxCodeChoice[] choices = [.. response.Owners.Select(x => new TaxCodeChoice(Text(x.ContactId), x.Name))];
        if (!choices.SequenceEqual(OwnerChoices)) OwnerChoices = choices;
        all = view switch
        {
            Adjustments => [.. response.Adjustments.Select(AdjustmentRow)],
            Payments => [.. response.Payments.Select(PaymentRow)],
            Bases => [.. response.SimplifiedBases.Select(BaseRow)],
            Losses => [.. response.Losses.Select(LossRow)],
            History => [.. saved.Select(HistoryRow)],
            Unpaid => [.. unpaid.Select(x => UnpaidRow(x, all.Any(old => old.Selected && old.Key == UnpaidKey(x))))],
            _ => [.. response.Periods.Select(PeriodRow)]
        };
        ArrangeRows();
    }

    private void ArrangeRows()
    {
        var key = current?.Key;
        rows = LocalTable.Apply(all, Table, sort?.Invoke(TableId) ?? [], filters?.Invoke(TableId) ?? [], (row, column) => row.Cell(column));
        // Po odczycie okresów — ostatnio wskazany, a bez niego pierwszy do zapisania.
        current = all.FirstOrDefault(x => x.Key == key)
            ?? (IsPeriods ? all.FirstOrDefault(x => ((IncomeTaxRow)x.Item).Saved is null) ?? all.LastOrDefault() : null);
        ChangedAll();
    }

    public Task Arrange() { ArrangeRows(); return Task.CompletedTask; }

    public TableColumnValuesResponse ColumnValues(string column, string? search, TableFilter[] others) =>
        LocalTable.Values(all, Table, column, others, search, (row, id) => row.Cell(id));

    private IncomeTaxPaymentItem[] PaymentsOf(int period) =>
        [.. (data?.Payments ?? []).Where(x => x.Value.Period <= period && x.Value.Period > period - (data?.Mode == AdvancePaymentModes.Quarterly ? 3 : 1))];

    public static string State(IncomeTaxRow x) => x.Saved is null ? x.Values.Blocking.Length > 0 ? "wstrzymane" : "nie zapisano"
        : x.ChangedAfterSave ? "zmieniło się po zapisie" : "zapisano";

    private IncomeTaxTableRow PeriodRow(IncomeTaxRow item)
    {
        var payments = PaymentsOf(item.Values.Period);
        return new(Periods, item, column => column switch
        {
            "Paid" => payments.Length == 0 ? null : payments.Sum(x => x.Value.Amount),
            "PaidOn" => payments.Select(x => x.Value.PaidOn).Max(),
            "PaymentNotes" => payments.Length == 1 ? payments[0].Value.Notes : null,
            "Remaining" => item.Values.Remaining,
            "State" => State(item),
            "IsClosed" => item.IsClosed,
            "Version" => item.Saved?.Version,
            "SavedAt" => item.Saved?.SavedAtUtc,
            _ => Amount(item.Values, column)
        });
    }

    private static object? Amount(IncomeTaxPeriod x, string column) => column switch
    {
        "Period" => ClosedPeriodAreas.Month(x.Period),
        "Revenue" => x.Revenue,
        "Costs" => x.Costs,
        "OtherRevenue" => x.OtherRevenue,
        "OtherCosts" => x.OtherCosts,
        "InventoryDifference" => x.InventoryDifference,
        "Income" => x.Income,
        "LossDeduction" => x.LossDeduction,
        "SocialDeduction" => x.SocialDeduction,
        "HealthDeduction" => x.HealthDeduction,
        "OtherDeduction" => x.OtherDeduction,
        "UnpaidIncrease" => x.UnpaidIncrease,
        "UnpaidDecrease" => x.UnpaidDecrease,
        "TaxBase" => x.TaxBase,
        "Tax" => x.Tax,
        "DueEarlier" => x.DueEarlier,
        "Due" => x.Due,
        "PaidEarlier" => x.PaidEarlier,
        "ToPay" => x.ToPay,
        "DueDate" => x.DueDate,
        _ => null
    };

    private static IncomeTaxTableRow AdjustmentRow(TaxAdjustmentItem x) => new(Adjustments, x, column => column switch
    {
        "Period" => ClosedPeriodAreas.Month(x.Value.Period),
        "Kind" => TaxAdjustmentKinds.Label(x.Value.Kind!),
        "Amount" => x.Value.Amount,
        "Description" => x.Value.Description,
        "DocumentNumber" => x.DocumentNumber ?? (x.Value.DocumentId is { } id ? $"dokument {id}" : null),
        "Notes" => x.Value.Notes,
        _ => null
    }, x.RowVersion);

    private static IncomeTaxTableRow PaymentRow(IncomeTaxPaymentItem x) => new(Payments, x, column => column switch
    {
        "Period" => ClosedPeriodAreas.Month(x.Value.Period),
        "PaidOn" => x.Value.PaidOn,
        "Amount" => x.Value.Amount,
        "Notes" => x.Value.Notes,
        _ => null
    }, x.RowVersion);

    private static IncomeTaxTableRow BaseRow(TaxSimplifiedBaseItem x) => new(Bases, x, column => column switch
    {
        "FromPeriod" => ClosedPeriodAreas.Month(x.Value.FromPeriod),
        "ReturnYear" => Text(x.Value.ReturnYear),
        "Income" => x.Value.Income,
        "Notes" => x.Value.Notes,
        _ => null
    }, x.RowVersion);

    // Strata z odliczeniem w wybranym roku; limit liczy ta sama reguła co serwer (TaxLossRules).
    private IncomeTaxTableRow LossRow(TaxLossItem x)
    {
        var deductions = x.Value.Deductions ?? [];
        var now = deductions.FirstOrDefault(d => d.Year == year);
        var amount = x.Value.Amount ?? 0;
        return new(Losses, x, column => column switch
        {
            "Year" => Text(x.Value.Year),
            "Amount" => amount,
            "DeductedBefore" => x.Value.DeductedBefore,
            "OneTimeUsed" => x.Value.OneTimeUsed,
            "OtherYears" => deductions.Where(d => d.Year != year).Sum(d => d.Amount),
            "Deduction" => now?.Amount,
            "DeductionKind" => now is null ? null : TaxLossDeductionKinds.Label(now.Kind),
            "Limit" => TaxLossRules.Limit(x.Value.Year, amount, x.Value.DeductedBefore, x.Value.OneTimeUsed, deductions, year, now?.Kind ?? TaxLossDeductionKinds.Half),
            "Left" => amount - x.Value.DeductedBefore - deductions.Sum(d => d.Amount),
            "LastYear" => Text(x.Value.Year + TaxLossRules.Years),
            "Notes" => x.Value.Notes,
            _ => null
        }, x.RowVersion);
    }

    private static IncomeTaxTableRow HistoryRow(IncomeTaxSaved x) => new(History, x, column => column switch
    {
        "Version" => x.Version,
        "SavedAt" => x.SavedAtUtc,
        "ActorName" => x.ActorName,
        "Form" => IncomeTaxForms.Label(x.Form),
        "Mode" => AdvancePaymentModes.Label(x.Mode),
        "RulesVersion" => x.RulesVersion,
        _ => Amount(x.Values, column)
    });

    // --- Niezapłacone faktury: podpowiedzi korekt (art. 44 ust. 17 ustawy o PIT) ---

    private readonly Dictionary<string, decimal> unpaidAmounts = []; // kwoty wpisane przez użytkownika przed zapisem korekty
    private readonly Dictionary<string, string> unpaidResults = [];
    private readonly Dictionary<string, (TaxAdjustmentDraft Draft, Guid Id)> unpaidOperations = []; // ponowienie po zerwaniu nie tworzy drugiej korekty
    public bool IsUnpaid => view == Unpaid;
    public double HeaderInset => IsUnpaid ? 28 : 0;

    private static string UnpaidKey(IncomeTaxUnpaidCandidate x) => $"{Unpaid}:{x.DocumentId}:{x.DueDate:yyyyMMdd}";

    private static string? Waiting(IncomeTaxUnpaidCandidate x) => x.Day90 >= DateOnly.FromDateTime(DateTime.Today) ? "90 dni jeszcze nie minęło" : null;

    private IncomeTaxTableRow UnpaidRow(IncomeTaxUnpaidCandidate x, bool selected)
    {
        var key = UnpaidKey(x);
        var row = new IncomeTaxTableRow(Unpaid, x, column => column switch
        {
            "KindSymbol" => x.KindSymbol,
            "Number" => x.Number,
            "IssueDate" => x.IssueDate,
            "CounterpartyName" => x.CounterpartyName,
            "Effect" => x.Kind == TaxAdjustmentKinds.UnpaidLiability ? "zwiększenie" : "zmniejszenie",
            "TotalAmount" => x.TotalAmount,
            "CurrencyCode" => x.CurrencyCode,
            "DueDate" => x.DueDate,
            "Day90" => x.Day90,
            "Period" => ClosedPeriodAreas.Month(x.Period),
            "LedgerAmount" => x.LedgerAmount,
            "Amount" => UnpaidAmount(x),
            "State" => unpaidResults.GetValueOrDefault(key) ?? x.Exclusion ?? Waiting(x) ?? (UnpaidAmount(x) is null ? x.Note : null) ?? "do decyzji: niezapłacona?",
            _ => null
        })
        { Selected = selected };
        row.PropertyChanged += (_, e) => { if (e.PropertyName == nameof(IncomeTaxTableRow.Selected)) { Changed(nameof(CanApplyUnpaid)); Changed(nameof(CountText)); } };
        return row;
    }

    private decimal? UnpaidAmount(IncomeTaxUnpaidCandidate x) => unpaidAmounts.TryGetValue(UnpaidKey(x), out var own) ? own : x.Amount;

    public bool CanApplyUnpaid => IsUnpaid && CanEditView && all.Any(x => x.Selected);

    public void SelectAllUnpaid(bool value)
    {
        if (!IsUnpaid) return;
        // „Zaznacz wszystkie” — wiersze widoczne po filtrach, poza wyłączonymi z przepisu; „Odznacz” — wszystkie.
        foreach (var row in value ? rows : all) row.Selected = value && row.Item is IncomeTaxUnpaidCandidate { Exclusion: null } x && Waiting(x) is null;
        ChangedAll();
    }

    // Każda zaznaczona faktura to osobna korekta z numerem dokumentu; wyłączone, przedwczesne i bez kwoty są pomijane z powodem.
    public Task ApplyUnpaid() => !CanApplyUnpaid || contactId is not { } contact ? Task.CompletedTask : run(async () =>
    {
        int saved = 0, skipped = 0, errors = 0;
        Exception? stopped = null;
        foreach (var row in all.Where(x => x.Selected).ToArray())
        {
            var x = (IncomeTaxUnpaidCandidate)row.Item;
            if ((x.Exclusion ?? Waiting(x) ?? (UnpaidAmount(x) is null ? "wpisz kwotę korekty" : null)) is { } reason)
            {
                unpaidResults[row.Key] = "pominięta — " + reason; skipped++;
                continue;
            }
            var draft = new TaxAdjustmentDraft(contact, x.Period, x.Kind, UnpaidAmount(x), $"niezapłacona, termin {x.DueDate:dd.MM.yyyy}, 90. dzień {x.Day90:dd.MM.yyyy}", x.DocumentId);
            if (!unpaidOperations.TryGetValue(row.Key, out var operation) || operation.Draft != draft) unpaidOperations[row.Key] = operation = (draft, Guid.NewGuid());
            try
            {
                await api.SaveIncomeTaxItem(companyId, IncomeTaxItems.Adjustments, null, new IncomeTaxWriteRequest<TaxAdjustmentDraft>(draft, OperationId: operation.Id));
                unpaidOperations.Remove(row.Key); unpaidAmounts.Remove(row.Key); unpaidResults.Remove(row.Key);
                row.Selected = false; saved++;
            }
            catch (ApiException error) when (error.StatusCode is >= 400 and < 500 and not (401 or 403 or 408))
            {
                unpaidResults[row.Key] = "błąd — " + error.Message; errors++;
            }
            catch (Exception error)
            {
                unpaidResults[row.Key] = "wynik nieustalony — ponów, korekta nie zapisze się drugi raz";
                stopped = error; break;
            }
        }
        if (stopped is not null) { ArrangeRows(); ExceptionDispatchInfo.Throw(stopped); }
        await Read();
        report($"Korekty za niezapłacone faktury — zapisano: {saved}, pominięto: {skipped}, błędy: {errors}." + (skipped + errors > 0 ? " Powody są w kolumnie „Stan”." : ""));
    });

    // --- Cofnięcie korekty po zapłacie (art. 44 ust. 21 i 22) ---

    private int? newDocumentId;

    private static string? PaidKind(string? kind) => kind switch
    {
        TaxAdjustmentKinds.UnpaidLiability => TaxAdjustmentKinds.LiabilityPaid,
        TaxAdjustmentKinds.UnpaidReceivable => TaxAdjustmentKinds.ReceivablePaid,
        _ => null
    };

    public bool CanSettle => CanEditView && !adding && current?.Item is TaxAdjustmentItem x && PaidKind(x.Value.Kind) is not null;

    // Panel dodawania wypełniony odwrotną korektą; miesiąc zapłaty i kwotę (przy zapłacie części) sprawdza użytkownik.
    public void StartSettlement()
    {
        if (!CanSettle || current?.Item is not TaxAdjustmentItem x) return;
        StartAdding();
        newKind = AdjustmentKinds.First(k => k.Code == PaidKind(x.Value.Kind));
        newAmount = x.Value.Amount is { } amount ? DocumentText.Amount(amount) : "";
        newText = "zapłata" + (x.DocumentNumber is { } number ? " " + number : "");
        newPeriod = ""; // miesiąc zapłaty zna tylko użytkownik
        newDocumentId = x.Value.DocumentId;
        ChangedAll();
    }

    // --- Obliczenie okresu krok po kroku ---

    private IncomeTaxRow? Row => IsPeriods ? current?.Item as IncomeTaxRow : null;
    private IncomeTaxPeriod? Shown => Row?.Values ?? (view == History ? (current?.Item as IncomeTaxSaved)?.Values : null);
    public bool HasDetails => Shown is not null;
    public string DetailsTitle => Shown is { } x
        ? $"Obliczenie za {PeriodName(x.Period, data?.Mode)}" + (view == History ? $" — wersja {((IncomeTaxSaved)current!.Item).Version}" : " — kwoty od początku roku") : "";
    public IncomeTaxStep[] Steps => Shown is { } x ? StepsOf(x, data?.Form, data?.Mode) : [];
    public string BlockingText => Row is { } x ? string.Join("\n", x.Values.Blocking) : "";
    public string InfoText => Row is { } x ? string.Join("\n", x.Values.Info) : "";
    public string SavedText => Row is not { } x ? "" : x.Saved is { } saved
        ? $"Zapisano wersję {saved.Version}: {Zloty(saved.Values.ToPay)} do wpłaty, {saved.SavedAtUtc.ToLocalTime():dd.MM.yyyy HH:mm}, {saved.ActorName}."
            + (x.ChangedAfterSave ? $" Od tego czasu dane się zmieniły — teraz wychodzi {Zloty(x.Values.ToPay)}. Zapisana wersja zostaje bez zmian." : "")
        : "Rozliczenia tego okresu jeszcze nie zapisano.";

    public static string PeriodName(int period, string? mode) =>
        mode == AdvancePaymentModes.Quarterly ? $"{(period % 100 + 2) / 3}. kwartał {period / 100}" : ClosedPeriodAreas.Month(period);

    private static string Zloty(decimal? value) => value is { } x ? DocumentText.Amount(x) + " zł" : "—";

    public static IncomeTaxStep[] StepsOf(IncomeTaxPeriod x, string? form, string? mode)
    {
        var simplified = mode == AdvancePaymentModes.Simplified;
        var steps = new List<IncomeTaxStep> { new("Przychody z księgi (udział podatnika)", Zloty(x.Revenue)), new("Koszty z księgi (udział podatnika)", "− " + Zloty(x.Costs)) };
        void Optional(string label, decimal value, string sign = "")
        {
            if (value != 0) steps.Add(new(label, sign + Zloty(value)));
        }
        Optional("Inne przychody i dane otwarcia", x.OtherRevenue);
        Optional("Inne koszty i dane otwarcia", x.OtherCosts, "− ");
        Optional("Różnica spisów z natury", x.InventoryDifference);
        steps.Add(new(x.Income < 0 ? "Strata" : "Dochód", Zloty(x.Income), true));
        Optional("Strata z lat ubiegłych", x.LossDeduction, "− ");
        Optional("Składki społeczne", x.SocialDeduction, "− ");
        Optional("Składka zdrowotna", x.HealthDeduction, "− ");
        Optional("Inne odliczenia", x.OtherDeduction, "− ");
        Optional("Niezapłacone zobowiązania (zwiększenie)", x.UnpaidIncrease);
        Optional("Nieotrzymane należności (zmniejszenie)", x.UnpaidDecrease, "− ");
        steps.Add(new("Podstawa opodatkowania (pełne złote)", Zloty(x.TaxBase), true));
        steps.Add(new(form == IncomeTaxForms.Linear ? "Podatek liniowy od początku roku" : "Podatek według skali od początku roku", Zloty(x.Tax)));
        if (simplified && x.SimplifiedIncome is { } income) steps.Add(new($"Dochód z zeznania za {x.SimplifiedReturnYear} r.", Zloty(income)));
        Optional("Zaliczki należne za wcześniejsze okresy", x.DueEarlier, simplified ? "" : "− ");
        steps.Add(new(simplified ? "Zaliczka uproszczona za okres" : "Zaliczka należna za okres", Zloty(x.Due), true));
        Optional("Wpłacono za wcześniejsze okresy", x.PaidEarlier, "− ");
        steps.Add(new($"Do wpłaty do {x.DueDate:dd.MM.yyyy}", Zloty(x.ToPay), true));
        if (x.Paid != 0) { steps.Add(new("Wpłacono za ten okres", "− " + Zloty(x.Paid))); steps.Add(new("Pozostaje do wpłaty", Zloty(x.Remaining), true)); }
        return [.. steps];
    }

    // --- Zapis rozliczenia i wybór spisu na 31 grudnia ---

    public bool CanSave => canEdit && Row is { Values.Blocking.Length: 0, IsClosed: false } x && (x.Saved is null || x.ChangedAfterSave || x.Saved.Values.ToPay != x.Values.ToPay);
    public string? SaveHint => !canEdit ? "Zapis wymaga prawa do edycji dokumentów."
        : Row is { IsClosed: true } ? "Okres podatku dochodowego jest zamknięty — otwiera się go w Ustawieniach firmy → Podatki."
        : Row is { Values.Blocking.Length: > 0 } ? "Najpierw wyjaśnij uwagi pokazane pod tabelą."
        : "Zapisuje wynik jako kolejną, niezmienną wersję rozliczenia. Późniejsza zmiana księgi jej nie nadpisze.";

    public Task Save() => !CanSave || Row is not { } row || contactId is not { } contact ? Task.CompletedTask : run(async () =>
    {
        IncomeTaxSaved saved;
        try
        {
            saved = await api.SaveIncomeTax(companyId, new(Guid.NewGuid(), contact, row.Values.Period, row.Token, row.Values.YearEndInventory));
        }
        catch (ApiException error) when (error.Code == "income_tax_stale")
        {
            await Read(); // od razu świeże obliczenie do obejrzenia
            throw;
        }
        await Read();
        report($"Zapisano rozliczenie za {PeriodName(saved.Values.Period, saved.Mode)} (wersja {saved.Version}): do wpłaty {Zloty(saved.Values.ToPay)}.");
    });

    public bool HasVariant => Row?.Values.Variant is not null;
    public string VariantText => Row?.Values is { Variant: { } other } x
        ? $"Spis z natury na 31 grudnia: pokazano zaliczkę {(x.YearEndInventory ? "ze spisem" : "bez spisu")} — {Zloty(x.ToPay)}; {(other.YearEndInventory ? "ze spisem" : "bez spisu")} byłoby {Zloty(other.ToPay)}. Wybierasz Ty (operacja po prawej)."
        : "";
    public string VariantOperation => Row?.Values.YearEndInventory == true ? "Licz bez spisu na 31 grudnia" : "Licz ze spisem na 31 grudnia";

    public Task SwitchVariant()
    {
        if (Row?.Values is not { Variant: not null } x) return Task.CompletedTask;
        yearEndInventory = !x.YearEndInventory;
        return Reload();
    }

    // --- Widoki ---

    public Task Open(string target)
    {
        if (target == History)
        {
            if (Row is not { } row) return Task.CompletedTask;
            historyPeriod = row.Values.Period;
        }
        if (IsPeriods) periodKey = current?.Key;
        adding = false;
        view = target;
        current = null;
        all = rows = [];
        ChangedAll();
        return Reload();
    }

    private string? periodKey; // okres wskazany przed wejściem w widok szczegółowy

    public async Task Back()
    {
        await Open(Periods);
        if (all.FirstOrDefault(x => x.Key == periodKey) is { } row) Current = row;
    }

    // --- Dodawanie (panel jednego wpisu pod tabelą) ---

    public bool IsAdding => adding;
    public bool AddsAdjustment => view == Adjustments;
    public bool AddsPayment => view == Payments;
    public bool AddsBase => view == Bases;
    public bool AddsLoss => view == Losses;
    public string AddTitle => view switch { Payments => "Nowa wpłata zaliczki", Bases => "Dochód z zeznania", Losses => "Strata z lat ubiegłych", _ => "Nowa korekta albo odliczenie" };
    public string AddHint => view switch
    {
        Payments => "Wpłatę można wpisać także do zamkniętego okresu.",
        Bases => $"Dochód z działalności z zeznania złożonego w poprzednim roku, czyli za {year - 2} r. Gdy nie przekraczał 30 000 zł — za {year - 3} r. Przy korekcie zeznania dodaj kolejny wpis od miesiąca po jej złożeniu.",
        Losses => $"Odliczenie wpisane tu dotyczy {year} r. Najwyższą kwotę pokaże kolumna „Najwyżej w tym roku”.",
        _ => "Kwotę wpisz bez znaku — zwiększenie albo zmniejszenie wynika z rodzaju."
    };
    public string NewPeriod { get => newPeriod; set { newPeriod = value ?? ""; Changed(); } }
    public string NewDate { get => newDate; set { newDate = value ?? ""; Changed(); } }
    public string NewAmount { get => newAmount; set { newAmount = value ?? ""; Changed(); } }
    public string NewText { get => newText; set { newText = value ?? ""; Changed(); } }
    public string NewNotes { get => newNotes; set { newNotes = value ?? ""; Changed(); } }
    // Podstawa: rok zeznania; strata: rok straty.
    public string NewSecond { get => newSecond; set { newSecond = value ?? ""; Changed(); } }
    // Strata: odliczenie w wybranym roku (NewText — odliczono wcześniej).
    public string NewThird { get => newThird; set { newThird = value ?? ""; Changed(); } }
    public bool NewOneTimeUsed { get => oneTimeUsed; set { oneTimeUsed = value; Changed(); } }
    public TaxCodeChoice NewKind { get => newKind; set { if (value is not null) { newKind = value; Changed(); } } }
    public TaxCodeChoice NewLossKind { get => newLossKind; set { if (value is not null) { newLossKind = value; Changed(); } } }

    public void StartAdding()
    {
        if (!CanEditView || IsUnpaid) return;
        newPeriod = view == Bases ? $"01.{year}" : periodKey?.Split(':')[^1] is { Length: 6 } key ? ClosedPeriodAreas.Month(int.Parse(key, CultureInfo.InvariantCulture)) : $"01.{year}";
        newDate = DateTime.Today.ToString("dd.MM.yyyy", CultureInfo.InvariantCulture);
        newAmount = newText = newNotes = newThird = "";
        newSecond = view switch { Bases => Text(year - 2)!, Losses => Text(year - 1)!, _ => "" };
        newDocumentId = null;
        newKind = AdjustmentKinds[0]; newLossKind = LossKinds[0]; oneTimeUsed = false;
        operationId = Guid.NewGuid();
        adding = true;
        ChangedAll();
    }

    // „Dodaj wpłatę” przy okresie: widok wpłat z panelem wypełnionym kwotą do zapłaty (do sprawdzenia przez użytkownika).
    public async Task PayCurrent()
    {
        if (!canEdit || Row?.Values is not { } x) return;
        await Open(Payments);
        StartAdding();
        if (x.Remaining is > 0 and var rest) NewAmount = DocumentText.Amount(rest);
    }

    public void CancelAdding() { adding = false; operationId = null; ChangedAll(); }

    public Task Add() => !CanEditView || !adding || contactId is not { } contact ? Task.CompletedTask : run(async () =>
    {
        var operation = operationId ??= Guid.NewGuid();
        switch (view)
        {
            case Adjustments:
                await Create(IncomeTaxItems.Adjustments, new TaxAdjustmentDraft(contact, Month(newPeriod), newKind.Code, Number(newAmount, "Kwota"), DocumentText.Text(newText), newDocumentId, DocumentText.Text(newNotes)));
                break;
            case Payments:
                await Create(IncomeTaxItems.Payments, new IncomeTaxPaymentDraft(contact, Month(newPeriod), Date(newDate), Number(newAmount, "Kwota"), DocumentText.Text(newNotes)));
                break;
            case Bases:
                await Create(IncomeTaxItems.SimplifiedBases, new TaxSimplifiedBaseDraft(contact, Month(newPeriod), FullYear(newSecond, "Zeznanie za rok"), Number(newAmount, "Dochód"), DocumentText.Text(newNotes)));
                break;
            case Losses:
                await Create(IncomeTaxItems.Losses, new TaxLossDraft(contact, FullYear(newSecond, "Rok straty"), Number(newAmount, "Kwota straty"),
                    DocumentText.Decimal(newText, "Odliczono wcześniej") ?? 0, oneTimeUsed,
                    DocumentText.Decimal(newThird, $"Odliczenie w {year} r.") is { } deduction && deduction != 0 ? [new(year, deduction, newLossKind.Code!)] : null, DocumentText.Text(newNotes)));
                break;
        }

        async Task Create<T>(string path, T draft) where T : class
        {
            await api.SaveIncomeTaxItem(companyId, path, null, new IncomeTaxWriteRequest<T>(draft, OperationId: operation));
            adding = false; operationId = null;
            await Read();
            report("Zapisano: " + AddTitle.ToLowerInvariant() + ".");
        }
    });

    public bool CanDelete => CanEditView && !IsUnpaid && current?.Id is not null;

    public Task Delete() => !CanDelete || current is not { Id: { } id, RowVersion: { } version } ? Task.CompletedTask : run(async () =>
    {
        await api.DeleteIncomeTaxItem(companyId, PathOf(view), id, version);
        current = null;
        await Read();
        report("Usunięto wpis. Poprzednie dane zostają w historii zmian.");
    });

    private static string PathOf(string view) => view switch
    {
        Payments => IncomeTaxItems.Payments,
        Bases => IncomeTaxItems.SimplifiedBases,
        Losses => IncomeTaxItems.Losses,
        _ => IncomeTaxItems.Adjustments
    };

    // --- Edycja w komórkach: zapis całego wpisu z jednym zmienionym polem i wersją wiersza ---

    public string[] EditableColumns => view switch
    {
        Periods => canEdit ? ["Paid", "PaidOn", "PaymentNotes"] : [],
        _ when !CanEditView => [],
        Adjustments => ["Period", "Kind", "Amount", "Description", "Notes"],
        Payments => ["Period", "PaidOn", "Amount", "Notes"],
        Bases => ["FromPeriod", "ReturnYear", "Income", "Notes"],
        Unpaid => ["Amount"],
        Losses => ["Year", "Amount", "DeductedBefore", "OneTimeUsed", "Deduction", "DeductionKind", "Notes"],
        _ => []
    };

    private Func<object, TableColumn, CellEditorSpec?>? cellEditor;
    public Func<object, TableColumn, CellEditorSpec?> CellEditor => cellEditor ??= (_, column) => column.Id switch
    {
        "Kind" => new(CellEditorKinds.Choice, [.. AdjustmentKinds.Select(x => new CellChoice(x.Code, x.Label))]),
        "DeductionKind" => new(CellEditorKinds.Choice, [.. LossKinds.Select(x => new CellChoice(x.Code, x.Label))]),
        _ => null
    };

    public IReadOnlyDictionary<string, TableCellState> CellStates => edits.States;

    public Task WriteCell(IncomeTaxTableRow row, string column, string? text) => row.View != view || !EditableColumns.Contains(column) ? Task.CompletedTask :
        edits.Write(row, column, text, () => Changed(nameof(CellStates)), async () =>
    {
        if ((text ?? "").Trim() == (TableFilters.Canonical(row.Cell(column)) ?? "")) return;
        var value = DocumentText.Text(text);
        // Kwota podpowiedzi zostaje na ekranie do „Dodaj korekty”; puste pole przywraca kwotę programu.
        if (row.Item is IncomeTaxUnpaidCandidate)
        {
            if (DocumentText.Decimal(value, "Kwota korekty") is { } own) unpaidAmounts[row.Key] = own; else unpaidAmounts.Remove(row.Key);
            unpaidResults.Remove(row.Key);
            ArrangeRows();
            return;
        }
        try
        {
            switch (row.Item)
            {
                case IncomeTaxRow period:
                    var payment = PaymentsOf(period.Values.Period) switch
                    {
                        [var one] => one,
                        [] => throw new ArgumentException("Nie ma jeszcze wpłaty za ten okres — użyj „Dodaj wpłatę” (data i kwota)."),
                        _ => throw new ArgumentException("Za ten okres jest kilka wpłat — popraw je w widoku „Wpłaty”.")
                    };
                    await Update(IncomeTaxItems.Payments, payment.Id, payment.RowVersion, Changed(payment.Value, column switch { "Paid" => "Amount", "PaymentNotes" => "Notes", _ => column }, value));
                    break;
                case TaxAdjustmentItem x: await Update(IncomeTaxItems.Adjustments, x.Id, x.RowVersion, Changed(x.Value, column, value)); break;
                case IncomeTaxPaymentItem x: await Update(IncomeTaxItems.Payments, x.Id, x.RowVersion, Changed(x.Value, column, value)); break;
                case TaxSimplifiedBaseItem x: await Update(IncomeTaxItems.SimplifiedBases, x.Id, x.RowVersion, Changed(x.Value, column, value)); break;
                case TaxLossItem x: await Update(IncomeTaxItems.Losses, x.Id, x.RowVersion, Changed(x.Value, year, column, value)); break;
            }
        }
        catch (ApiException error) when (error.Code == "income_tax_item_conflict")
        {
            await Read();
            throw;
        }
        await Read();
        report("Zapisano zmianę.");

        Task Update<T>(string path, int id, string version, T draft) where T : class =>
            api.SaveIncomeTaxItem(companyId, path, id, new IncomeTaxWriteRequest<T>(draft, version));
    });

    private static ArgumentException ReadOnly() => new("Tej kolumny nie można zmienić.");

    public static TaxAdjustmentDraft Changed(TaxAdjustmentDraft x, string column, string? value) => column switch
    {
        "Period" => x with { Period = Month(value) },
        "Kind" => x with { Kind = Code(AdjustmentKinds, value) ?? throw new ArgumentException("Rodzaj: wybierz z listy.") },
        "Amount" => x with { Amount = Number(value, "Kwota") },
        "Description" => x with { Description = value },
        "Notes" => x with { Notes = value },
        _ => throw ReadOnly()
    };

    public static IncomeTaxPaymentDraft Changed(IncomeTaxPaymentDraft x, string column, string? value) => column switch
    {
        "Period" => x with { Period = Month(value) },
        "PaidOn" => x with { PaidOn = Date(value) },
        "Amount" => x with { Amount = Number(value, "Kwota") },
        "Notes" => x with { Notes = value },
        _ => throw ReadOnly()
    };

    public static TaxSimplifiedBaseDraft Changed(TaxSimplifiedBaseDraft x, string column, string? value) => column switch
    {
        "FromPeriod" => x with { FromPeriod = Month(value) },
        "ReturnYear" => x with { ReturnYear = FullYear(value, "Zeznanie za rok") },
        "Income" => x with { Income = Number(value, "Dochód") },
        "Notes" => x with { Notes = value },
        _ => throw ReadOnly()
    };

    // Odliczenie w wybranym roku: pusta kwota albo zero usuwa je; sposób bez kwoty nie ma sensu.
    public static TaxLossDraft Changed(TaxLossDraft x, int year, string column, string? value)
    {
        var items = x.Deductions ?? [];
        var now = items.FirstOrDefault(d => d.Year == year);
        TaxLossDraft With(TaxLossDeductionItem? item) => x with { Deductions = [.. items.Where(d => d.Year != year).Concat(item is null ? [] : new[] { item }).OrderBy(d => d.Year)] };
        return column switch
        {
            "Year" => x with { Year = FullYear(value, "Rok straty") },
            "Amount" => x with { Amount = Number(value, "Kwota straty") },
            "DeductedBefore" => x with { DeductedBefore = DocumentText.Decimal(value, "Odliczono wcześniej") ?? 0 },
            "OneTimeUsed" => x with { OneTimeUsed = value == "true" },
            "Deduction" => DocumentText.Decimal(value, $"Odliczenie w {year} r.") is { } amount && amount != 0
                ? With(now is null ? new(year, amount, TaxLossDeductionKinds.Half) : now with { Amount = amount }) : With(null),
            "DeductionKind" => now is null ? throw new ArgumentException($"Najpierw wpisz kwotę odliczenia w {year} r.")
                : With(now with { Kind = Code(LossKinds, value) ?? throw new ArgumentException("Sposób odliczenia: wybierz z listy.") }),
            "Notes" => x with { Notes = value },
            _ => throw ReadOnly()
        };
    }

    private static string? Code(TaxCodeChoice[] choices, string? text) => choices.FirstOrDefault(x =>
        x.Code == text || string.Equals(x.Label, text, StringComparison.CurrentCultureIgnoreCase))?.Code;

    private static int Month(string? text) => CompanyTaxSettingsViewModel.ParseMonth(text) ?? throw new ArgumentException("Miesiąc: wpisz np. 01.2027.");

    private static DateOnly Date(string? text) => SocialContributionsViewModel.ParseDate(text) ?? throw new ArgumentException("Data wpłaty: wpisz datę dd.mm.rrrr.");

    private static decimal Number(string? text, string name) => DocumentText.Decimal(text, name) ?? throw new ArgumentException($"{name}: wpisz kwotę.");

    private static int FullYear(string? text, string name) =>
        int.TryParse((text ?? "").Trim(), NumberStyles.None, CultureInfo.InvariantCulture, out var value) && value is >= 2000 and <= 9990
            ? value : throw new ArgumentException($"{name}: wpisz rok, np. 2025.");

    private static string? Text(int? value) => value?.ToString(CultureInfo.InvariantCulture);

    private void Changed([CallerMemberName] string? name = null) => PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(name));
    private void ChangedAll() => Changed(string.Empty);
}
