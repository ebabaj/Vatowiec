using System.ComponentModel;
using System.Runtime.CompilerServices;
using System.Text.Json;
using Vatowiec.Desktop.Services;
using Vatowiec.SharedContracts;

namespace Vatowiec.Desktop.ViewModels;

// ADR-087 §3, §5: karta środka trwałego, wartości niematerialnej albo wyposażenia — jedna, różni je status. Zakładka „Dane” to formularz,
// pozostałe pokazują jedną tabelę: składniki wartości, zasady odpisów, dotychczasowe odpisy, plan, zdarzenia i zapisane odpisy. Plan, uwagi
// i stawki z Wykazu liczy serwer po każdej zmianie szkicu; przekroczenie granicy z ustawy zapisuje się po potwierdzeniu.
public sealed class AssetEditor : INotifyPropertyChanged
{
    public const string Main = "Main";
    public const string Items = "Items";
    public const string Terms = "Terms";
    public const string Openings = "Openings";
    public const string Plan = "Plan";
    public const string Events = "Events";
    public const string WriteOffs = "WriteOffs";

    private static readonly TaxCodeChoice[] AllTabs =
    [
        new(Main, "Dane"), new(Items, "Składniki wartości"), new(Terms, "Zasady odpisów"), new(Openings, "Dotychczasowe odpisy"), new(Plan, "Plan odpisów"), new(Events, "Zdarzenia"),
        new(WriteOffs, "Zapisane odpisy")
    ];
    private static readonly TaxCodeChoice[] EquipmentTabs = [.. AllTabs.Where(x => x.Code is Main or Items or Events)];
    public static readonly string[] Tables = [.. AllTabs.Skip(1).Select(x => TableOf(x.Code!))];
    public static string TableOf(string tab) => tab == Main ? "AssetPlan" : "Asset" + tab;

    private static TaxCodeChoice[] Choices(IEnumerable<string> codes, Func<string, string> label, string? empty = null) =>
        [.. empty is null ? [] : new[] { new TaxCodeChoice(null, empty) }, .. codes.Select(x => new TaxCodeChoice(x, label(x)))];
    public static readonly TaxCodeChoice[] Statuses = Choices(AssetStatuses.All, x => AssetStatuses.Label(x));
    public static readonly TaxCodeChoice[] Intangibles = Choices(IntangibleKinds.All, x => IntangibleKinds.Label(x), "(nie wybrano)");
    public static readonly TaxCodeChoice[] Acquisitions = Choices(AssetAcquisitions.All, x => AssetAcquisitions.Label(x), "(nie wybrano)");
    public static readonly TaxCodeChoice[] Cars = Choices(AssetCarKinds.All, x => AssetCarKinds.Label(x), "(nie dotyczy)");
    public static readonly string[] Classes = [.. FixedAssetClasses.Search(null).Select(x => x.Text)];
    private static readonly TaxCodeChoice[] AssetEventChoices = Choices(AssetEventKinds.All.Where(x => x != AssetEventKinds.Reversal), x => AssetEventKinds.Label(x));
    private static readonly TaxCodeChoice[] EquipmentEventChoices = [.. AssetEventChoices.Where(x => AssetEventKinds.IsEnd(x.Code))];

    // Przeliczenie rusza chwilę po ostatniej zmianie — pisanie nie wysyła żądania za każdym znakiem.
    public static TimeSpan PreviewDelay { get; set; } = TimeSpan.FromMilliseconds(400);
    private static readonly JsonSerializerOptions Json = new(JsonSerializerDefaults.Web);

    private readonly IVatowiecApiClient api;
    private readonly Guid companyId;
    private readonly bool canEdit;
    private readonly Func<Func<Task>, Task> run;
    private readonly Action<string> report;
    private readonly Func<Func<string, Task<bool>>?> confirm;
    private readonly Func<string, TableSort[]>? sort;
    private readonly Func<string, TableFilter[]>? filters;
    // ADR-089: pola własne środka — zapis razem z kartą, osobnym żądaniem i tylko zmienionych pól.
    private readonly OwnFieldTable? own;
    public OwnValueInput[] OwnInputs { get; private set; } = [];
    public bool HasOwnFields => OwnInputs.Length > 0;
    private bool OwnChanged => OwnInputs.Any(x => x.IsChanged);
    private void ReadOwn() => OwnInputs = own?.Inputs(Id, ChangedAll) ?? [];

    private readonly List<AssetItemRow> items = [];
    private readonly List<AssetTermsRow> terms = [];
    private readonly List<AssetOpeningRow> openings = [];
    private AssetDetails? details;
    private AssetPreview? preview;
    private AssetRow[] all = [], rows = [];
    private AssetRow? current;
    private string tab = Main, problem = "";
    private string[] draftInfo = [];
    private bool dirty, loading;
    private int previewNumber;
    private Guid operationId = Guid.NewGuid();

    private string inventoryNumber = "", name = "", symbol = "", documentNumber = "", ksefNumber = "", acceptanceNumber = "", place = "", person = "", ownershipShare = "100", carLimit = "", subsidy = "", deductedVat = "", notes = "";
    private TaxCodeChoice status = Statuses[0], intangibleKind = Intangibles[0], acquisitionKind = Acquisitions[0], carKind = Cars[0];
    private DateTime? acquiredOn, acceptedOn, enteredOn;
    private bool isNew, isUsed, reclassified, costAccepted;
    private int? documentId;

    public event PropertyChangedEventHandler? PropertyChanged;

    public AssetEditor(IVatowiecApiClient api, Guid companyId, bool canEdit, Func<Func<Task>, Task> run, Action<string> report, Func<Func<string, Task<bool>>?> confirm,
        AssetDetails? details, AssetDraft? draft = null, Func<string, TableSort[]>? sort = null, Func<string, TableFilter[]>? filters = null, OwnFieldTable? own = null)
    {
        this.own = own;
        this.api = api; this.companyId = companyId; this.canEdit = canEdit; this.run = run; this.report = report; this.confirm = confirm; this.sort = sort; this.filters = filters;
        if (details is not null) Accept(details);
        else
        {
            ReadOwn();
            Fill(draft?.Data ?? new(null, null));
            draftInfo = draft?.Info ?? [];
            SchedulePreview();
        }
    }

    // --- Stan karty ---

    public int? Id => details?.Id;
    public bool IsUnsaved => details is null;
    public bool IsDirty => dirty || OwnChanged;
    public bool IsLocked => details?.Locked == true;
    public bool CanEdit => canEdit;
    public bool CanEditValue => canEdit && !IsLocked;
    public bool CanSave => canEdit && (IsDirty || IsUnsaved);
    public bool CanDelete => canEdit && details is { Locked: false };
    public bool IsEnded => details?.State == AssetStates.Ended;
    public int? DocumentToOpen => documentId;
    public bool IsDepreciated => status.Code != AssetStatuses.Equipment;
    public bool IsFixedAsset => status.Code == AssetStatuses.FixedAsset;
    public bool IsIntangible => status.Code == AssetStatuses.Intangible;
    public bool ShowsCar => IsFixedAsset && (carKind.Code is not null || Symbol.StartsWith("741", StringComparison.Ordinal));
    public bool ShowsOwnCarLimit => ShowsCar && carKind.Code is not (null or AssetCarKinds.Rented);
    public bool ShowsCostAccepted => IsDepreciated && (costAccepted || Info.Any(x => x.Contains("jest już w kosztach księgi", StringComparison.Ordinal)));

    private string StatusName => status.Label.ToLowerInvariant();
    public string Title => IsUnsaved ? "Nowa karta" : $"{details!.Data.InventoryNumber} — {details.Data.Name}";
    public string StateText => details is null ? "jeszcze niezapisana" : $"{StatusName}, {AssetStates.Label(details.State)}"
        + (details.WriteOffs.Where(x => x.StatementId is not null).Select(x => (int?)x.Period).Max() is { } last ? $" · odpisy zatwierdzone do {ClosedPeriodAreas.Month(last)}" : "");
    public string LockedText => !IsLocked ? "" : "Są zatwierdzone odpisy: wartość zmienia zdarzenie (np. ulepszenie), a stawkę — nowe zasady od późniejszego miesiąca.";

    private AssetPlan? PlanData => preview?.Plan ?? details?.Plan;
    private string[] Warnings => preview?.Warnings ?? details?.Warnings ?? [];
    private string[] Info => preview?.Info ?? details?.Info ?? [];
    private decimal WrittenOff => details?.WriteOffs.Sum(x => x.Amount) ?? openings.Sum(x => AssetText.Number(x.Amount) ?? 0);

    // Błąd wpisu, braki wstrzymujące plan i przekroczenia — pomarańczowe pod kartą.
    public string ProblemText => string.Join("\n", new[] { problem }.Concat(preview is { Errors.Count: > 0 } p ? p.Errors.Values.SelectMany(x => x) : []).Concat(PlanData?.Blocking ?? []).Concat(Warnings)
        .Where(x => x.Length > 0).Distinct());
    public string InfoText => string.Join("\n", draftInfo.Concat(Info).Distinct());
    public string SummaryText
    {
        get
        {
            var value = PlanData?.Rows.FirstOrDefault(x => !x.Booked)?.Value ?? preview?.InitialValue ?? PlanData?.Rows.LastOrDefault()?.Value ?? details?.Data.InitialValue ?? 0;
            var text = $"Wartość początkowa {DocumentText.Amount(value)} zł";
            if (!IsDepreciated || PlanData is not { } plan) return text;
            text += $" · umorzenie {DocumentText.Amount(WrittenOff)} zł · netto {DocumentText.Amount(value - WrittenOff)} zł";
            if (plan.Rows.FirstOrDefault(x => !x.Booked) is { } next) text += $" · następny odpis {DocumentText.Amount(next.Amount)} zł za {ClosedPeriodAreas.Month(next.Period)}";
            return plan.LastPeriod is { } last && plan.Blocking.Length == 0 ? text + $" · koniec {ClosedPeriodAreas.Month(last)}" : text;
        }
    }

    // --- Pola formularza ---

    public string InventoryNumber { get => inventoryNumber; set => Edit(ref inventoryNumber, value ?? ""); }
    public string Name { get => name; set => Edit(ref name, value ?? ""); }
    public TaxCodeChoice Status
    {
        get => status;
        set
        {
            if (value is null || value == status) return;
            status = value;
            if (!VisibleTabs.Any(x => x.Code == tab)) tab = Main;
            if (newEventKind is not null && !EventChoices.Contains(newEventKind)) newEventKind = null;
            Touched();
            Arrange(null);
        }
    }
    public string Symbol
    {
        get => symbol;
        set
        {
            // Lista podpowiedzi podaje „741 — Samochody osobowe”; zapisuje się sam symbol.
            var text = (value ?? "").Trim();
            if (text.Split('—')[0].Trim() is var code && FixedAssetClasses.IsKind(code)) text = code;
            Edit(ref symbol, text);
        }
    }
    public string SymbolName => FixedAssetClasses.Find(symbol)?.Name ?? (symbol.Length == 0 ? "Wpisz symbol albo fragment nazwy." : "Nie ma takiego rodzaju w KŚT — symbol ma 3 cyfry.");
    public TaxCodeChoice IntangibleKind { get => intangibleKind; set { if (value is not null) Edit(ref intangibleKind, value); } }
    public TaxCodeChoice AcquisitionKind { get => acquisitionKind; set { if (value is not null) Edit(ref acquisitionKind, value); } }
    public TaxCodeChoice CarKind { get => carKind; set { if (value is not null) Edit(ref carKind, value); } }
    public DateTime? AcquiredOn { get => acquiredOn; set => Edit(ref acquiredOn, value); }
    public DateTime? AcceptedOn { get => acceptedOn; set => Edit(ref acceptedOn, value); }
    public DateTime? EnteredOn { get => enteredOn; set { if (value == enteredOn) return; enteredOn = value; FollowEntry(); Touched(); } }
    public string DocumentNumber { get => documentNumber; set => Edit(ref documentNumber, value ?? ""); }
    public string KsefNumber { get => ksefNumber; set => Edit(ref ksefNumber, value ?? ""); }
    public string AcceptanceNumber { get => acceptanceNumber; set => Edit(ref acceptanceNumber, value ?? ""); }
    public string Place { get => place; set => Edit(ref place, value ?? ""); }
    public string Person { get => person; set => Edit(ref person, value ?? ""); }
    public string OwnershipShare { get => ownershipShare; set => Edit(ref ownershipShare, value ?? ""); }
    public string CarLimit { get => carLimit; set => Edit(ref carLimit, value ?? ""); }
    public string Subsidy { get => subsidy; set => Edit(ref subsidy, value ?? ""); }
    public string DeductedVat { get => deductedVat; set => Edit(ref deductedVat, value ?? ""); }
    public bool IsNew { get => isNew; set => Edit(ref isNew, value); }
    public bool IsUsed { get => isUsed; set => Edit(ref isUsed, value); }
    public bool Reclassified { get => reclassified; set => Edit(ref reclassified, value); }
    public bool CostInLedgerAccepted { get => costAccepted; set => Edit(ref costAccepted, value); }
    public string Notes { get => notes; set => Edit(ref notes, value ?? ""); }

    // Jeden składnik wartości wpisuje się wprost w formularzu; kilka — w zakładce „Składniki wartości”, a tu widać ich sumę.
    public bool HasSingleItem => items.Count <= 1;
    public string ValueText
    {
        get => items.Count switch { 0 => "", 1 => items[0].Amount, _ => DocumentText.Amount(items.Sum(x => AssetText.Number(x.Amount) ?? 0)) };
        set
        {
            if (!HasSingleItem || (value ?? "") == ValueText) return;
            if (items.Count == 0) items.Add(new() { DocumentId = documentId, DocumentNumber = documentNumber });
            items[0].Amount = value ?? "";
            Touched();
        }
    }
    public bool CanEditSingleValue => CanEditValue && HasSingleItem;
    public string ValueHint => HasSingleItem ? items.Count == 1 ? items[0].Name : "cena z dokumentu i wydatki do dnia przyjęcia do używania" : $"suma {items.Count} składników — zmiana w zakładce „Składniki wartości”";

    // Zasady pokazywane w formularzu — ostatnie; wcześniejsze są w zakładce „Zasady odpisów”.
    public AssetTermsRow CurrentTerms => terms[^1];
    public bool CanEditTerms => CanEditRow(CurrentTerms);
    public TaxRuleRate[] Rates => CurrentTerms.UsesRate ? preview?.Rates ?? [] : [];
    public bool HasRates => Rates.Length > 0 && CanEditTerms;
    public void TakeRate(TaxRuleRate value) { if (CanEditTerms) CurrentTerms.Rate = DocumentText.Format(value.Rate); }

    private int? EntryPeriod => enteredOn is { } x ? TablePeriods.Of(DateOnly.FromDateTime(x)) : null;
    private int LastBooked => details?.WriteOffs.Select(x => x.Period).DefaultIfEmpty(0).Max() ?? 0;

    // Pierwsze zasady obowiązują od miesiąca wprowadzenia do ewidencji.
    private void FollowEntry()
    {
        if (!IsLocked && EntryPeriod is { } entry) terms[0].FromPeriod = ClosedPeriodAreas.Month(entry);
    }

    private void Accept(AssetDetails value)
    {
        details = value; preview = null; problem = ""; draftInfo = [];
        previewNumber++; // odpowiedź na wcześniejszy szkic już nie dotyczy tej karty
        operationId = Guid.NewGuid();
        addingEvent = correcting = false;
        Fill(value.Data);
        dirty = false;
        ReadOwn();
        Arrange(null);
        if (canEdit && IsDepreciated && !IsLocked) SchedulePreview(); // stawki Wykazu dla symbolu
    }

    private void Fill(AssetData x)
    {
        loading = true;
        foreach (var row in terms) row.PropertyChanged -= TermsChanged;
        status = Statuses.FirstOrDefault(c => c.Code == x.Status) ?? Statuses[0];
        (inventoryNumber, name, symbol, documentNumber, ksefNumber, acceptanceNumber) = (x.InventoryNumber ?? "", x.Name ?? "", x.Symbol ?? "", x.DocumentNumber ?? "", x.KsefNumber ?? "", x.AcceptanceNumber ?? "");
        (place, person, notes, ownershipShare) = (x.Place ?? "", x.Person ?? "", x.Notes ?? "", DocumentText.Format(x.OwnershipShare));
        (carLimit, subsidy, deductedVat) = (DocumentText.Format(x.CarLimit), x.Subsidy == 0 ? "" : DocumentText.Format(x.Subsidy), DocumentText.Format(x.DeductedVat));
        intangibleKind = Intangibles.FirstOrDefault(c => c.Code == x.IntangibleKind) ?? Intangibles[0];
        acquisitionKind = Acquisitions.FirstOrDefault(c => c.Code == x.AcquisitionKind) ?? Acquisitions[0];
        carKind = Cars.FirstOrDefault(c => c.Code == x.CarKind) ?? Cars[0];
        (acquiredOn, acceptedOn, enteredOn, documentId) = (DocumentText.Date(x.AcquiredOn), DocumentText.Date(x.AcceptedOn), DocumentText.Date(x.EnteredOn), x.DocumentId);
        (isNew, isUsed, reclassified, costAccepted) = (x.IsNew, x.IsUsed, x.Reclassified, x.CostInLedgerAccepted);
        items.Clear(); items.AddRange((x.Items ?? []).Select(AssetItemRow.From));
        openings.Clear(); openings.AddRange((x.Openings ?? []).Select(AssetOpeningRow.From));
        terms.Clear(); terms.AddRange((x.Terms ?? []).Select(AssetTermsRow.From));
        if (terms.Count == 0) terms.Add(new() { FromPeriod = EntryPeriod is { } entry ? ClosedPeriodAreas.Month(entry) : "" });
        foreach (var row in terms) row.PropertyChanged += TermsChanged;
        if (!VisibleTabs.Any(c => c.Code == tab)) tab = Main;
        loading = false;
    }

    private void TermsChanged(object? sender, PropertyChangedEventArgs e)
    {
        if (!loading && e.PropertyName is not (nameof(AssetTermsRow.Title) or nameof(AssetTermsRow.UsesRate) or nameof(AssetTermsRow.UsesMonths) or nameof(AssetTermsRow.IsOneOff) or nameof(AssetTermsRow.IsDepreciated)))
            Touched();
    }

    // Dane karty ze szkicu; nieczytelna liczba albo miesiąc — komunikat zamiast zapisu.
    public AssetData Data()
    {
        static DateOnly? Day(DateTime? x) => DocumentText.Date(x);
        var first = IsLocked ? null : (int?)(EntryPeriod ?? CompanyTaxSettingsViewModel.ParseMonth(terms[0].FromPeriod) ?? TablePeriods.Of(DateOnly.FromDateTime(DateTime.Today)));
        var built = IsDepreciated ? terms.Select((x, i) => x.Build(i == 0 ? first : null)).ToArray() : [];
        if (built.Length > 1 && built.Any(x => x is null)) throw new ArgumentException("Wybierz metodę amortyzacji.");
        return new(DocumentText.Text(inventoryNumber), DocumentText.Text(name), status.Code!, IsFixedAsset || status.Code == AssetStatuses.Equipment ? DocumentText.Text(symbol) : null,
            IsIntangible ? intangibleKind.Code : null, Day(acquiredOn), Day(acceptedOn), Day(enteredOn), acquisitionKind.Code, documentId, DocumentText.Text(documentNumber), DocumentText.Text(ksefNumber),
            DocumentText.Text(acceptanceNumber), DocumentText.Text(place), DocumentText.Text(person), DocumentText.Decimal(ownershipShare, "Udział we własności") ?? 100,
            IsFixedAsset ? carKind.Code : null, IsFixedAsset ? DocumentText.Decimal(carLimit, "Limit kosztu samochodu") : null, DocumentText.Decimal(subsidy, "Dotacja") ?? 0,
            DocumentText.Decimal(deductedVat, "VAT odliczony"), isNew, isUsed, reclassified, costAccepted, DocumentText.Text(notes),
            [.. items.Where(x => x.Amount.Trim().Length > 0 || items.Count > 1).Select(x => x.Build())], [.. built.OfType<AssetTerms>()], IsDepreciated ? [.. openings.Select(x => x.Build())] : []);
    }

    // --- Przeliczenie szkicu na serwerze ---

    public Task Previewing { get; private set; } = Task.CompletedTask;

    private void SchedulePreview() => Previewing = Preview(++previewNumber);

    private async Task Preview(int number)
    {
        await Task.Delay(PreviewDelay);
        if (number != previewNumber) return;
        try
        {
            var data = Data();
            var result = await api.PreviewAsset(companyId, new(Id, data));
            if (number != previewNumber) return;
            preview = result; problem = "";
        }
        catch (ArgumentException error) { problem = error.Message; }
        catch (Exception error) when (error is ApiException or HttpRequestException or TaskCanceledException or JsonException)
        {
            if (number != previewNumber) return;
            problem = "Nie przeliczono planu — " + (error is ApiException ? error.Message : "sprawdź połączenie z serwerem i zmień dowolne pole, żeby ponowić.");
        }
        if (tab == Plan) Arrange(current?.Item); else ChangedAll();
    }

    private void Edit<T>(ref T field, T value)
    {
        if (EqualityComparer<T>.Default.Equals(field, value)) return;
        field = value;
        Touched();
    }

    private void Touched()
    {
        if (loading) return;
        dirty = true;
        SchedulePreview();
        ChangedAll();
    }

    // --- Zakładki i tabela ---

    public TaxCodeChoice[] VisibleTabs => IsDepreciated ? AllTabs : EquipmentTabs;
    public string Tab => tab;
    public bool IsMain => tab == Main;
    public bool IsTable => tab != Main;
    public bool ShowsEvents => tab == Events;
    public TaxCodeChoice? SelectedTab
    {
        get => VisibleTabs.FirstOrDefault(x => x.Code == tab);
        set { if (value?.Code is { } code) Open(code); }
    }

    public void Open(string value)
    {
        if (value == tab || !VisibleTabs.Any(x => x.Code == value)) return;
        tab = value; addingEvent = correcting = false;
        Arrange(null);
    }

    public string TableId => TableOf(tab);
    private TableDefinition Table => TableCatalog.Find(TableId)!;
    public AssetRow[] Rows => rows;
    public AssetRow? Current { get => current; set { if (value is null && rows.Contains(current)) { Changed(); return; } current = value; ChangedAll(); } }
    public string PartLabel => CountName;
    private string CountName => AllTabs.First(x => x.Code == tab).Label;
    public string CountText => IsMain ? "" : TableCounts.Text(CountName, TableCounts.Local(rows.Length, all.Length), rows.Length, false);
    public string CountHint => IsMain ? "" : TableCounts.Hint(CountName, "", "autofiltr", TableCounts.Local(rows.Length, all.Length), false);
    public string EmptyText => IsMain || all.Length > 0 ? "" : tab switch
    {
        Items => "Brak składników wartości — „Dodaj wiersz”.",
        Openings => "Wpisz tu odpisy zrobione przed założeniem karty w programie (najprościej jedną sumę za każdy rok). Dla nowego środka zostaw puste.",
        Plan => "Plan pojawi się po uzupełnieniu karty.",
        Events => "Ulepszenie, sprzedaż, likwidacja i inne zmiany po przyjęciu do używania.",
        WriteOffs => "Nie ma jeszcze zapisanych odpisów.",
        _ => ""
    };

    private void Arrange(object? item)
    {
        all = [.. TableRows()];
        rows = LocalTable.Apply(all, Table, sort?.Invoke(TableId) ?? [], filters?.Invoke(TableId) ?? [], (row, column) => row.Cell(column));
        current = item is null ? null : all.FirstOrDefault(x => Equals(x.Item, item));
        ChangedAll();
    }
    public void Arrange() => Arrange(current?.Item);

    public TableColumnValuesResponse ColumnValues(string column, string? search, TableFilter[] others) =>
        LocalTable.Values(all, Table, column, others, search, (row, id) => row.Cell(id));

    private IEnumerable<AssetRow> TableRows() => tab switch
    {
        Items => items.Select(x => new AssetRow(x, x.Cell)),
        Terms => terms.Select(x => new AssetRow(x, x.Cell)),
        Openings => openings.Select(x => new AssetRow(x, x.Cell)),
        Plan => (PlanData?.Rows ?? []).Select(x => new AssetRow(x, column => column switch
        {
            "Period" => AssetRow.Month(x.Period),
            "Kind" => AssetWriteOffKinds.Label(x.Kind),
            "Amount" => x.Amount,
            "Cost" => x.Cost,
            "NotCost" => x.NotCost,
            "Total" => x.Total,
            "Value" => x.Value,
            "Net" => x.Net,
            "Booked" => x.Booked,
            "Notes" => x.Notes,
            _ => null
        })),
        Events => (details?.Events ?? []).Select(x => new AssetRow(x, column => column switch
        {
            "Date" => x.Event.Date,
            "Kind" => x.Reverses is { } reversed && details!.Events.FirstOrDefault(e => e.Id == reversed) is { } target ? $"Cofnięcie: {AssetEventKinds.Label(target.Event.Kind).ToLowerInvariant()}"
                : AssetEventKinds.Label(x.Event.Kind),
            "FromPeriod" => x.Reverses is null ? AssetRow.Month(x.Event.Effective) : null,
            "ToPeriod" => AssetRow.Month(x.Event.ToPeriod),
            "Amount" => x.Event.Amount,
            "ResidualExcluded" => AssetEventKinds.IsEnd(x.Event.Kind) ? x.Event.ResidualExcluded : null,
            "DocumentNumber" => x.Event.DocumentNumber,
            "Notes" => x.Event.Notes,
            "State" => x.ReversedBy is not null ? "cofnięte" : x.Reverses is not null ? "" : "obowiązuje",
            "ActorName" => x.ActorName,
            "CreatedAt" => x.CreatedAtUtc,
            _ => null
        })),
        WriteOffs => (details?.WriteOffs ?? []).Select(x => new AssetRow(x, column => column switch
        {
            "Period" => AssetRow.Month(x.Period),
            "Kind" => AssetWriteOffKinds.Label(x.Kind),
            "Amount" => x.Amount,
            "Cost" => x.Cost,
            "StatementNumber" => x.StatementNumber,
            _ => null
        })),
        _ => []
    };

    // --- Wiersze szkicu ---

    private bool CanEditRow(object? item) => canEdit && (!IsLocked || (item is AssetTermsRow row && CompanyTaxSettingsViewModel.ParseMonth(row.FromPeriod) is { } from && from > LastBooked));
    public string[] EditableColumns => !canEdit || (IsLocked && tab != Terms) ? [] : tab switch
    {
        Items => ["Name", "Amount", "DocumentNumber"],
        Openings => ["Period", "Amount", "Cost"],
        Terms => ["FromPeriod", "Method", "Rate", "Factor", "Months", "Frequency", "OneOffLimit", "OneOffAmount", "OneOffPeriod", "RestMethod", "BusinessShare", "SeasonFrom", "SeasonTo", "SeasonFullRate", "Notes"],
        _ => []
    };
    private Func<object, TableColumn, CellEditorSpec?>? cellEditor;
    public Func<object, TableColumn, CellEditorSpec?> CellEditor => cellEditor ??= (row, column) =>
        row is AssetRow { Item: AssetTermsRow } && AssetTermsRow.ChoicesOf(column.Id) is { } choices ? new(CellEditorKinds.Choice, [.. choices.Select(x => new CellChoice(x.Code, x.Label))]) : null;

    public void SetCell(AssetRow row, string column, string? text)
    {
        if (!all.Contains(row) || !EditableColumns.Contains(column)) return;
        try
        {
            if (!CanEditRow(row.Item)) throw new ArgumentException("Te zasady mają już zatwierdzone odpisy. Dodaj wiersz z zasadami od późniejszego miesiąca.");
            switch (row.Item)
            {
                case AssetItemRow item: item.SetCell(column, text); break;
                case AssetOpeningRow opening: opening.SetCell(column, text); break;
                case AssetTermsRow value when column == "FromPeriod" && ReferenceEquals(value, terms[0]):
                    throw new ArgumentException("Pierwsze zasady obowiązują od miesiąca wprowadzenia do ewidencji — zmień datę w zakładce „Dane”.");
                case AssetTermsRow value: value.SetCell(column, text); break;
            }
            Touched();
        }
        catch (ArgumentException error) { report(error.Message); }
        Arrange(row.Item);
    }

    public bool HasDraftRows => tab is Items or Terms or Openings;
    public bool CanAddRow => canEdit && HasDraftRows && (!IsLocked || tab == Terms);
    public bool CanRemoveRow => CanAddRow && current is { Item: var item } && CanEditRow(item) && !(item is AssetTermsRow && terms.Count == 1);

    public void AddRow()
    {
        if (!CanAddRow) return;
        object added;
        if (tab == Items) { var row = new AssetItemRow { Name = items.Count == 0 ? "Cena zakupu" : "" }; items.Add(row); added = row; }
        else if (tab == Openings) { var row = new AssetOpeningRow(); openings.Add(row); added = row; }
        else
        {
            // Nowa stawka najczęściej od stycznia (art. 22i ust. 5) — pierwszy styczeń po ostatnich zasadach i zatwierdzonych odpisach.
            var after = Math.Max(LastBooked, CompanyTaxSettingsViewModel.ParseMonth(CurrentTerms.FromPeriod) ?? EntryPeriod ?? TablePeriods.Of(DateOnly.FromDateTime(DateTime.Today)));
            var row = CurrentTerms.Copy(ClosedPeriodAreas.Month((after / 100 + 1) * 100 + 1));
            row.PropertyChanged += TermsChanged;
            terms.Add(row); added = row;
        }
        Touched();
        Arrange(added);
    }

    public void RemoveRow()
    {
        if (!CanRemoveRow || current is not { Item: var item }) return;
        if (item is AssetItemRow value) items.Remove(value);
        else if (item is AssetOpeningRow opening) openings.Remove(opening);
        else if (item is AssetTermsRow row) { row.PropertyChanged -= TermsChanged; terms.Remove(row); FollowEntry(); }
        Touched();
        Arrange(null);
    }

    // --- Zapis ---

    // Uwagi (przekroczenie granicy z ustawy) wstrzymują zapis do potwierdzenia; błędy danych zgłasza serwer.
    private async Task Accepting(string what, Func<bool, Task> write)
    {
        string[]? warnings = null;
        await run(async () =>
        {
            try { await write(false); }
            catch (ApiException error) when (error.Code == "asset_warnings") { warnings = error.Errors?.GetValueOrDefault("Warnings") ?? [error.Message]; }
        });
        if (warnings is null) return;
        if (confirm() is { } ask && await ask($"Uwagi do sprawdzenia:\n\n{string.Join("\n", warnings.Select(x => "• " + x))}\n\n{what} mimo to?")) await run(() => write(true));
        else report("Nie zapisano — uwagi są pod kartą.");
    }

    public Task Save() => !CanSave ? Task.CompletedTask : Accepting("Zapisać kartę", async accept =>
    {
        var changes = OwnValueInput.Changes(OwnInputs);
        if (dirty || IsUnsaved)
        {
            var (data, typed) = (Data(), OwnInputs);
            Accept(await api.SaveAsset(companyId, Id, new(data, details?.RowVersion, IsUnsaved ? operationId : null, accept)));
            OwnInputs = typed; // karta zapisana; wpisane pola własne zostają w formularzu do zapisu poniżej
            ChangedAll();
        }
        if (changes.Length > 0)
        {
            await own!.Save(details!.Id, changes);
            ReadOwn();
            ChangedAll();
        }
        report($"Zapisano kartę {details!.Data.InventoryNumber}.");
    });

    public Task Reload() => Id is not { } id ? Task.CompletedTask : run(async () =>
    {
        var read = await api.Asset(companyId, id);
        if (own is not null) await own.Read(id);
        Accept(read);
    });

    public async Task<bool> Delete()
    {
        if (!CanDelete || details is not { } x || confirm() is not { } ask || !await ask($"Usunąć kartę {x.Data.InventoryNumber} — {x.Data.Name}?")) return false;
        var done = false;
        await run(async () => { await api.DeleteAsset(companyId, x.Id, x.RowVersion); done = true; report($"Usunięto kartę {x.Data.InventoryNumber}."); });
        return done;
    }

    // --- Zdarzenia ---

    private bool addingEvent;
    private TaxCodeChoice? newEventKind;
    private DateTime? newEventDate;
    private string newEventFrom = "", newEventTo = "", newEventAmount = "", newEventDocument = "", newEventNotes = "";
    private bool newEventExcluded;
    private Guid eventOperationId = Guid.NewGuid();

    public TaxCodeChoice[] EventChoices => IsDepreciated ? AssetEventChoices : EquipmentEventChoices;
    public bool CanAddEvent => canEdit && details is { State: not AssetStates.Ended } && !IsDirty;
    public string AddEventHint => IsUnsaved || IsDirty ? "Najpierw zapisz kartę." : details!.State == AssetStates.Ended ? "Środek jest wykreślony. Pomyłkę cofa „Cofnij zdarzenie”." : "Ulepszenie, zmiana wartości, wstrzymanie odpisów, sprzedaż, likwidacja…";
    public bool IsAddingEvent => addingEvent && ShowsEvents;
    public TaxCodeChoice? NewEventKind { get => newEventKind; set { if (value is null) return; newEventKind = value; ChangedAll(); } }
    public DateTime? NewEventDate { get => newEventDate; set { newEventDate = value; Changed(); } }
    public string NewEventFrom { get => newEventFrom; set { newEventFrom = value ?? ""; Changed(); } }
    public string NewEventTo { get => newEventTo; set { newEventTo = value ?? ""; Changed(); } }
    public string NewEventAmount { get => newEventAmount; set { newEventAmount = value ?? ""; Changed(); } }
    public bool NewEventExcluded { get => newEventExcluded; set { newEventExcluded = value; Changed(); } }
    public string NewEventDocument { get => newEventDocument; set { newEventDocument = value ?? ""; Changed(); } }
    public string NewEventNotes { get => newEventNotes; set { newEventNotes = value ?? ""; Changed(); } }
    public bool EventHasAmount => AssetEventKinds.Values.Contains(newEventKind?.Code);
    public bool EventHasPeriod => EventHasAmount || EventIsPause;
    public bool EventIsPause => newEventKind?.Code == AssetEventKinds.Suspension;
    public bool EventHasResidual => IsDepreciated && AssetEventKinds.ResidualIsCost(newEventKind?.Code);
    public string EventHint => newEventKind?.Code switch
    {
        AssetEventKinds.Improvement => "Kwota wydatków na ulepszenie. Wartość rośnie, gdy wydatki roku przekroczą próg z reguł; wyższy odpis od następnego miesiąca, chyba że podasz inny.",
        AssetEventKinds.Detachment => "O ile maleje wartość początkowa po odłączeniu części.",
        AssetEventKinds.Attachment => "O ile rośnie wartość początkowa po przyłączeniu części.",
        AssetEventKinds.ValueCorrection => "Zmiana wartości początkowej, np. po fakturze korygującej; zmniejszenie wpisz ze znakiem minus. Różnicę odpisów już zatwierdzonych zapisuje „Koryguj odpisy”.",
        AssetEventKinds.Suspension => "Miesiące bez odpisów, np. przy zawieszeniu działalności. Puste „do” — do odwołania.",
        AssetEventKinds.Sale or AssetEventKinds.Liquidation or AssetEventKinds.Theft or AssetEventKinds.Shortage => IsDepreciated
            ? "Ostatni odpis przypada na miesiąc zdarzenia, a niezamortyzowana część staje się kosztem tego miesiąca. Przychód ze sprzedaży wpisuje się dokumentem."
            : "Kończy używanie wyposażenia. Przychód ze sprzedaży wpisuje się dokumentem.",
        AssetEventKinds.PrivateUse or AssetEventKinds.Donation or AssetEventKinds.Contribution => IsDepreciated ? "Ostatni odpis przypada na miesiąc zdarzenia; niezamortyzowana część nie jest kosztem." : "Kończy używanie wyposażenia.",
        _ => "Wybierz, co się stało."
    };

    public void StartEvent()
    {
        if (!CanAddEvent) return;
        Open(Events);
        addingEvent = true; newEventKind = null; newEventDate = DateTime.Today; newEventExcluded = false;
        newEventFrom = newEventTo = newEventAmount = newEventDocument = newEventNotes = "";
        eventOperationId = Guid.NewGuid();
        ChangedAll();
    }
    public void CancelEvent() { addingEvent = false; ChangedAll(); }

    public Task AddEvent() => !addingEvent || details is not { } x ? Task.CompletedTask : Accepting("Zapisać zdarzenie", async accept =>
    {
        if (newEventKind?.Code is not { } kind) throw new ArgumentException("Wybierz rodzaj zdarzenia.");
        static int? Period(string text, string label) => string.IsNullOrWhiteSpace(text) ? null : AssetText.Month(text, label);
        var draft = new AssetEventDraft(kind, DocumentText.Date(newEventDate), EventHasPeriod ? Period(newEventFrom, "Od miesiąca") : null, EventIsPause ? Period(newEventTo, "Do miesiąca") : null,
            EventHasAmount ? DocumentText.Decimal(newEventAmount, "Kwota") : null, EventHasResidual && newEventExcluded, null, DocumentText.Text(newEventDocument), DocumentText.Text(newEventNotes));
        Accept(await api.AddAssetEvent(companyId, x.Id, new(draft, x.RowVersion, eventOperationId, accept)));
        report($"Zapisano zdarzenie: {AssetEventKinds.Label(kind).ToLowerInvariant()}.");
    });

    public bool CanReverse => canEdit && !IsDirty && current?.Item is AssetEventItem { ReversedBy: null, Reverses: null };
    public async Task Reverse()
    {
        if (!CanReverse || details is not { } x || current?.Item is not AssetEventItem item || confirm() is not { } ask) return;
        if (!await ask($"Cofnąć zdarzenie „{AssetEventKinds.Label(item.Event.Kind)}” z {DocumentText.Date(item.Event.Date, "")}? Zostanie w historii jako cofnięte.")) return;
        await run(async () =>
        {
            Accept(await api.ReverseAssetEvent(companyId, x.Id, item.Id, new(null, x.RowVersion, Guid.NewGuid())));
            report("Cofnięto zdarzenie.");
        });
    }

    // --- Korekta zatwierdzonych odpisów ---

    private bool correcting;
    private string correctionPeriod = "", correctionReason = "";
    private Guid correctionOperationId = Guid.NewGuid();
    public bool CanCorrect => canEdit && !IsDirty && details is { Plan: { } plan } && (plan.Difference != 0 || plan.CostDifference != 0);
    public bool IsCorrecting => correcting && IsTable;
    public string CorrectionText => details is not { Plan: { } plan } ? "" : $"Różnica między planem a zatwierdzonymi odpisami: odpis {DocumentText.Amount(plan.Difference)} zł, w tym koszt {DocumentText.Amount(plan.CostDifference)} zł.";
    public string CorrectionPeriod { get => correctionPeriod; set { correctionPeriod = value ?? ""; Changed(); } }
    public string CorrectionReason { get => correctionReason; set { correctionReason = value ?? ""; Changed(); } }

    public void StartCorrection()
    {
        if (!CanCorrect) return;
        Open(Plan);
        correcting = true; correctionReason = ""; correctionOperationId = Guid.NewGuid();
        correctionPeriod = LastBooked > 0 ? ClosedPeriodAreas.Month(LastBooked) : "";
        ChangedAll();
    }
    public void CancelCorrection() { correcting = false; ChangedAll(); }

    public Task Correct() => !correcting || details is not { } x ? Task.CompletedTask : run(async () =>
    {
        var statement = await api.CorrectAsset(companyId, new(x.Id, AssetText.Month(correctionPeriod, "Miesiąc korekty"), DocumentText.Text(correctionReason), x.RowVersion, correctionOperationId));
        Accept(await api.Asset(companyId, x.Id));
        report($"Zapisano korektę odpisów {statement.Number}.");
    });

    private void Changed([CallerMemberName] string? property = null) => PropertyChanged?.Invoke(this, new(property));
    private void ChangedAll() => PropertyChanged?.Invoke(this, new(null));
}
