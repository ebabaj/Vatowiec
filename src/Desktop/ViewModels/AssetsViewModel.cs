using System.ComponentModel;
using System.Globalization;
using System.Runtime.CompilerServices;
using Vatowiec.Desktop.Services;
using Vatowiec.SharedContracts;

namespace Vatowiec.Desktop.ViewModels;

// ADR-087 §3, §6: DOKUMENTY → Środki trwałe. Jedna lista środków trwałych, wartości niematerialnych i wyposażenia (różni je status), karta
// (AssetEditor), „Odpisy miesiąca” z zatwierdzaniem i zatwierdzone zestawienia. Na ekranie jest jedna tabela, jej układ zależy od widoku.
public sealed class AssetsViewModel : INotifyPropertyChanged, ICountedTable
{
    public const string List = "List";
    public const string Proposal = "Proposal";
    public const string Statements = "Statements";
    public const string StatementRows = "StatementRows";
    public static readonly string[] Tables = ["Assets", "AssetProposal", "AssetStatements", "AssetStatementRows", .. AssetEditor.Tables];
    private static string TableOf(string view) => view switch { Proposal => "AssetProposal", Statements => "AssetStatements", StatementRows => "AssetStatementRows", _ => "Assets" };

    private const string Depreciated = "Depreciated";
    public static readonly TaxCodeChoice[] StateChoices = [new("Used", "W używaniu"), new(AssetStates.Ended, "Wykreślone"), new(null, "Wszystkie")];
    public static readonly TaxCodeChoice[] KindChoices =
        [new(null, "Wszystko"), new(Depreciated, "Środki trwałe i wartości niematerialne"), .. AssetEditor.Statuses];

    private readonly IVatowiecApiClient api;
    private readonly Guid companyId;
    private readonly bool canEdit;
    private readonly Func<Func<Task>, Task> run;
    private readonly Action<string> report;
    private readonly Func<string, TableSort[]>? sort;
    private readonly Func<string, TableFilter[]>? filters;
    private readonly OwnFieldTable own; // ADR-089: pola własne środków
    private readonly CellEdits edits;
    private AssetListItem[] items = [];
    private AssetStatementItem[] statements = [];
    private AssetStatementItem? statement;
    private AssetProposal? proposal;
    private AssetEditor? card;
    private AssetRow[] all = [], rows = [];
    private AssetRow? current;
    private string view = List;
    private string cardBack = List; // widok, z którego otwarto kartę
    private int month;
    private string monthText = "";
    private int? year;
    private TaxCodeChoice state = StateChoices[0], kind = KindChoices[0];
    private Guid approvalId = Guid.NewGuid();

    public event PropertyChangedEventHandler? PropertyChanged;

    public AssetsViewModel(IVatowiecApiClient api, Guid companyId, bool canEdit, Func<Func<Task>, Task> run, Action<string> report,
        Func<string, TableSort[]>? sort = null, Func<string, TableFilter[]>? filters = null)
    {
        this.api = api; this.companyId = companyId; this.canEdit = canEdit; this.run = run; this.report = report; this.sort = sort; this.filters = filters;
        edits = new(run, report); own = new(api, companyId, OwnFieldPlaces.Asset);
        SetMonth(Today);
    }

    private static int Today => TablePeriods.Of(DateOnly.FromDateTime(DateTime.Today));
    private static string Code(int id) => id.ToString(CultureInfo.InvariantCulture);
    // Pytanie tak/nie — podaje okno (jak inne potwierdzenia ekranów).
    public Func<string, Task<bool>>? Confirm { get; set; }
    // Dokument, z którego pozycji zakłada się kartę — zamknięcie karty wraca do niego.
    public int? SourceDocument { get; private set; }

    // --- Stan ---

    public AssetEditor? Card => card;
    public bool IsCard => card is not null;
    public bool IsList => !IsCard && view == List;
    public bool IsProposal => !IsCard && view == Proposal;
    public bool IsStatements => !IsCard && view == Statements;
    public bool IsStatementRows => !IsCard && view == StatementRows;
    public bool CanEdit => canEdit;
    public bool IsDirty => card?.IsDirty == true || edits.States.Count > 0;
    public string Title => card?.Title ?? view switch { Proposal => "Odpisy miesiąca", Statements => "Zestawienia odpisów", StatementRows => $"Zestawienie {statement?.Number}", _ => "" };
    public bool ShowsTable => card?.IsTable ?? true;

    public TaxCodeChoice State { get => state; set { if (value is null || value == state) return; state = value; Arrange(current?.Item); } }
    public TaxCodeChoice Kind { get => kind; set { if (value is null || value == kind) return; kind = value; Arrange(current?.Item); } }

    // Rok ewidencji i tabeli odpisów na wydruku.
    private string printYear = Code(DateTime.Today.Year);
    public string PrintYearText { get => printYear; set { printYear = value ?? ""; ChangedAll(); } }
    public int? PrintYear => int.TryParse(printYear.Trim(), NumberStyles.None, CultureInfo.InvariantCulture, out var x) && x is >= 2000 and <= 9998 ? x : null;

    public string ProblemText => IsProposal ? string.Join("\n", proposal?.Blocking ?? []) : "";
    public string FooterText => view switch
    {
        _ when IsCard => "",
        Proposal when proposal is { } p => string.Join("\n", new[] { ProposalSummary(p) }.Concat(p.Info)),
        Statements when all.Length == 0 => "Nie ma jeszcze zatwierdzonych odpisów.",
        Statements => Totals(Listed<AssetStatementItem>().Sum(x => x.Amount), Listed<AssetStatementItem>().Sum(x => x.Cost)),
        StatementRows when statement is { } s => Totals(s.Amount, s.Cost) + (s.Notes is { Length: > 0 } text ? " " + text : ""),
        List when items.Length == 0 => "Kartoteka jest pusta. „Nowa karta” zakłada środek ręcznie; z faktury zakupu — przycisk „Załóż środek trwały” przy pozycji dokumentu.",
        List when Listed<AssetListItem>().ToArray() is { Length: > 0 } x =>
            $"Razem: wartość początkowa {DocumentText.Amount(x.Sum(a => a.Value))} zł, umorzenie {DocumentText.Amount(x.Sum(a => a.Written))} zł.",
        _ => ""
    };
    private IEnumerable<T> Listed<T>() => rows.Select(x => x.Item).OfType<T>();
    private static string Totals(decimal amount, decimal cost) => $"Razem: odpisy {DocumentText.Amount(amount)} zł, w tym koszt {DocumentText.Amount(cost)} zł.";
    private static string ProposalSummary(AssetProposal p) => p.Rows.All(x => x.Problem is not null) ? $"Nie ma odpisów do zatwierdzenia za {ClosedPeriodAreas.Month(p.Period)}."
        : Totals(p.Amount, p.Cost) + (p.InLedger ? $" Po zatwierdzeniu powstanie dokument {p.Number} i wpis w księdze." : " Bez wpisu w księdze — w tym miesiącu odpisy nie są kosztem.");

    // --- Odczyt ---

    public Task Load() => run(ReadList);

    private async Task ReadItems()
    {
        items = await api.Assets(companyId);
        await own.Read();
    }

    private async Task ReadList()
    {
        await ReadItems();
        if (!IsCard) { view = List; Arrange(current?.Item); }
    }

    public Task Refresh() => card is { } open ? open.Reload() : run(() => view switch
    {
        Proposal => ReadProposal(),
        Statements => ReadStatements(current?.Item),
        StatementRows => ReadStatements(statement),
        _ => ReadList()
    });

    // --- Karta ---

    private int? AssetId => current?.Item switch { AssetListItem x => x.Id, AssetProposalRow x => x.AssetId, AssetStatementRow x => x.AssetId, _ => null };
    public bool CanOpenCard => !IsCard && AssetId is not null;
    public Task OpenCard() => CanOpenCard && AssetId is { } id ? OpenCard(id) : Task.CompletedTask;
    public Task OpenCard(int id) => run(async () =>
    {
        var details = await api.Asset(companyId, id);
        await own.Read(id);
        Show(new(api, companyId, canEdit, run, report, () => Confirm, details, null, sort, filters, own));
    });
    public Task NewCard(int? documentId = null, int? lineId = null) => !canEdit ? Task.CompletedTask : run(async () =>
    {
        var draft = await api.NewAsset(companyId, documentId, lineId);
        await own.Read();
        SourceDocument = documentId;
        Show(new(api, companyId, canEdit, run, report, () => Confirm, null, draft, sort, filters, own));
    });

    private void Show(AssetEditor opened)
    {
        cardBack = view; card = opened;
        opened.PropertyChanged += (_, _) => { if (card == opened) ChangedAll(); };
        ChangedAll();
    }

    // Powrót z karty do widoku, z którego ją otwarto — z odświeżonymi danymi.
    public Task CloseCard()
    {
        if (card is not { } closed) return Task.CompletedTask;
        card = null; SourceDocument = null; view = cardBack;
        ChangedAll();
        return run(async () =>
        {
            await ReadItems();
            if (view == Proposal) await ReadProposal();
            else Arrange(view == List && closed.Id is { } id ? items.FirstOrDefault(x => x.Id == id) : current?.Item);
        });
    }

    public async Task DeleteCard()
    {
        if (card is { } open && await open.Delete()) await CloseCard();
    }

    public int? DocumentToOpen => card is { } open ? open.DocumentToOpen
        : view == StatementRows ? statement?.DocumentId : current?.Item switch { AssetListItem x => x.DocumentId, AssetStatementItem x => x.DocumentId, _ => null };

    // --- Odpisy miesiąca ---

    public string Month { get => monthText; set { monthText = value ?? ""; Changed(); } }
    private void SetMonth(int value) { month = value; monthText = ClosedPeriodAreas.Month(value); }
    public bool InLedger => IsProposal && proposal?.InLedger == true;
    public TaxCodeChoice[] DocumentKinds { get; private set; } = [];
    public TaxCodeChoice[] Categories { get; private set; } = [];
    private TaxCodeChoice? documentKind, category;
    public TaxCodeChoice? DocumentKind { get => documentKind; set { if (value is null) return; documentKind = value; Changed(); } }
    public TaxCodeChoice? Category { get => category; set { if (value is null) return; category = value; Changed(); } }

    // Najwcześniejszy miesiąc z niezatwierdzonym odpisem; gdy wszystko zatwierdzone — bieżący.
    private int FirstMissing() => items.Select(x => x.NextPeriod).Where(x => x <= Today).Min() ?? Today;

    public Task OpenProposal() => run(async () => { SetMonth(FirstMissing()); await ReadProposal(); });
    public Task MoveMonth(int delta) => run(async () => { SetMonth(TablePeriods.Shift(month, delta)); await ReadProposal(); });
    public Task ShowMonth() => run(async () => { SetMonth(AssetText.Month(monthText, "Miesiąc")); await ReadProposal(); });

    private async Task ReadProposal()
    {
        if (DocumentKinds.Length == 0)
        {
            var lookups = await api.DocumentLookups(companyId);
            DocumentKinds = [.. lookups.Kinds.Where(x => x.IsActive && x.Direction == "Internal").Select(x => new TaxCodeChoice(Code(x.Id), x.Name is { Length: > 0 } name ? $"{x.Symbol} — {name}" : x.Symbol))];
            Categories = [.. lookups.AccountingCategories.Where(x => x.IsActive).Select(x => new TaxCodeChoice(Code(x.Id), x.Name is { Length: > 0 } name ? $"{x.Code} — {name}" : x.Code))];
        }
        var read = await api.AssetProposal(companyId, month);
        proposal = read; view = Proposal; approvalId = Guid.NewGuid();
        if (read.DocumentKindId is { } kindId) documentKind = DocumentKinds.FirstOrDefault(x => x.Code == Code(kindId)) ?? documentKind;
        if (read.CategoryId is { } categoryId) category = Categories.FirstOrDefault(x => x.Code == Code(categoryId)) ?? category;
        Arrange(current?.Item);
    }

    public bool CanApprove => canEdit && IsProposal && proposal is { Blocking.Length: 0 } p && p.Rows.Any(x => x.Problem is null);
    public string ApproveHint => !canEdit ? "Zatwierdzanie wymaga prawa do edycji dokumentów." : proposal?.Blocking.Length > 0 ? "Najpierw usuń przeszkody opisane pod tabelą."
        : "Zapisuje odpisy wszystkich środków, których program nie pominął. Pomyłkę cofa „Wycofaj” na liście zestawień.";

    public Task Approve() => !CanApprove || proposal is not { } p ? Task.CompletedTask : run(async () =>
    {
        static int? Id(TaxCodeChoice? x) => x?.Code is { } code ? int.Parse(code, CultureInfo.InvariantCulture) : null;
        var saved = await api.ApproveAssetStatement(companyId, new(p.Period, p.Token, approvalId, p.InLedger ? Id(documentKind) : null, p.InLedger ? Id(category) : null));
        await ReadItems();
        // Zaległe miesiące zatwierdza się po kolei — program od razu pokazuje następny.
        if (FirstMissing() is var next && next < Today && next != p.Period) { SetMonth(next); await ReadProposal(); }
        else await ReadStatements(saved);
        report($"Zatwierdzono odpisy za {ClosedPeriodAreas.Month(p.Period)}: {DocumentText.Amount(saved.Amount)} zł, w tym koszt {DocumentText.Amount(saved.Cost)} zł ({saved.Number}).");
    });

    // --- Zestawienia ---

    public TaxCodeChoice[] Years { get; private set; } = [new(null, "Wszystkie lata")];
    public TaxCodeChoice? Year
    {
        get => Years.FirstOrDefault(x => x.Code == (year is { } y ? Code(y) : null)) ?? Years[0];
        set
        {
            if (value is null || value == Year) return;
            year = value.Code is { } code ? int.Parse(code, CultureInfo.InvariantCulture) : null;
            Arrange(current?.Item);
        }
    }

    public Task OpenStatements() => run(() => ReadStatements(null));

    private async Task ReadStatements(AssetStatementItem? keep)
    {
        statements = await api.AssetStatements(companyId);
        TaxCodeChoice[] years = [new(null, "Wszystkie lata"), .. statements.Select(x => x.Period / 100).Distinct().OrderDescending().Select(x => new TaxCodeChoice(Code(x), Code(x)))];
        if (!years.SequenceEqual(Years)) Years = years;
        view = Statements; statement = null;
        Arrange(keep);
    }
    private Task ReadStatements(object? keep) => ReadStatements(keep as AssetStatementItem);

    public AssetStatementItem? CurrentStatement => IsCard ? null : view == StatementRows ? statement : current?.Item as AssetStatementItem;
    public void OpenStatement()
    {
        if (!IsStatements || current?.Item is not AssetStatementItem x) return;
        statement = x; view = StatementRows;
        Arrange(null);
    }

    // Enter i dwukrotne kliknięcie: pozycje zestawienia albo karta środka.
    public Task Enter()
    {
        if (!IsStatements) return OpenCard();
        OpenStatement();
        return Task.CompletedTask;
    }

    public async Task Withdraw()
    {
        if (!canEdit || CurrentStatement is not { } x || Confirm is not { } ask) return;
        if (!await ask($"Wycofać zestawienie {x.Number} za {ClosedPeriodAreas.Month(x.Period)}?" + (x.InLedger ? " Program usunie też jego dokument i wpis w księdze." : ""))) return;
        await run(async () =>
        {
            await api.WithdrawAssetStatement(companyId, x.Id, x.RowVersion);
            await ReadItems();
            await ReadStatements((AssetStatementItem?)null);
            report($"Wycofano zestawienie {x.Number}.");
        });
    }

    public Task Back()
    {
        if (IsCard) return CloseCard();
        var opened = statement;
        view = view == StatementRows ? Statements : List;
        Arrange(view == Statements ? opened : null);
        return Task.CompletedTask;
    }

    // --- Tabela ---

    public string TableId => card?.TableId ?? TableOf(view);
    private TableDefinition Table => own.With(TableCatalog.Find(TableOf(view))!);
    public AssetRow[] Rows => card?.Rows ?? rows;
    public AssetRow? Current
    {
        get => card is { } open ? open.Current : current;
        set
        {
            if (card is { } open) { open.Current = value; return; }
            if (value is null && rows.Contains(current)) { Changed(); return; }
            current = value; ChangedAll();
        }
    }
    public string PartLabel => card?.PartLabel ?? CountName;
    private string CountName => view switch { Proposal => "Odpisy", Statements => "Zestawienia", StatementRows => "Pozycje", _ => "Środki" };
    public string CountText => card?.CountText ?? TableCounts.Text(CountName, TableCounts.Local(rows.Length, all.Length), rows.Length, false);
    public string CountHint => card?.CountHint ?? TableCounts.Hint(CountName, "", "autofiltr", TableCounts.Local(rows.Length, all.Length), false);

    public Task Arrange()
    {
        if (card is { } open) open.Arrange(); else Arrange(current?.Item);
        return Task.CompletedTask;
    }

    private void Arrange(object? item)
    {
        all = [.. TableRows()];
        rows = LocalTable.Apply(all, Table, sort?.Invoke(TableOf(view)) ?? [], filters?.Invoke(TableOf(view)) ?? [], (row, column) => row.Cell(column));
        current = item is null ? null : all.FirstOrDefault(x => SameRow(x.Item, item));
        ChangedAll();
    }
    private static bool SameRow(object a, object b) => (a, b) switch
    {
        (AssetListItem x, AssetListItem y) => x.Id == y.Id,
        (AssetStatementItem x, AssetStatementItem y) => x.Id == y.Id,
        (AssetProposalRow x, AssetProposalRow y) => x.AssetId == y.AssetId && x.Kind == y.Kind,
        _ => Equals(a, b)
    };

    public TableColumnValuesResponse ColumnValues(string column, string? search, TableFilter[] others) =>
        card is { } open ? open.ColumnValues(column, search, others) : LocalTable.Values(all, Table, column, others, search, (row, id) => row.Cell(id));

    private IEnumerable<AssetRow> TableRows() => view switch
    {
        Proposal => (proposal?.Rows ?? []).Select(x => new AssetRow(x, column => column switch
        {
            "InventoryNumber" => x.InventoryNumber,
            "Name" => x.Name,
            "Kind" => AssetWriteOffKinds.Label(x.Kind),
            "Amount" => x.Problem is null ? x.Amount : null,
            "Cost" => x.Problem is null ? x.Cost : null,
            "Notes" => x.Notes,
            "Problem" => x.Problem,
            _ => null
        })),
        Statements => statements.Where(x => year is null || x.Period / 100 == year).Select(x => new AssetRow(x, column => column switch
        {
            "Period" => AssetRow.Month(x.Period),
            "Kind" => AssetStatementKinds.Label(x.Kind),
            "Number" => x.Number,
            "Amount" => x.Amount,
            "Cost" => x.Cost,
            "Count" => x.Rows.Select(r => r.AssetId).Distinct().Count(),
            "InLedger" => x.InLedger,
            "Notes" => x.Notes,
            "ActorName" => x.ActorName,
            "CreatedAt" => x.CreatedAtUtc,
            _ => null
        })),
        StatementRows => (statement?.Rows ?? []).Select(x => new AssetRow(x, column => column switch
        {
            "InventoryNumber" => x.InventoryNumber,
            "Name" => x.Name,
            "Period" => AssetRow.Month(x.Period),
            "Kind" => AssetWriteOffKinds.Label(x.Kind),
            "Amount" => x.Amount,
            "Cost" => x.Cost,
            _ => null
        })),
        _ => items.Where(x => (state.Code is null || (state.Code == AssetStates.Ended) == (x.State == AssetStates.Ended))
            && (kind.Code is null || (kind.Code == Depreciated ? x.Status != AssetStatuses.Equipment : x.Status == kind.Code))).Select(x => new AssetRow(x, column => OwnColumns.Is(column) ? OwnColumns.Cell(own.Of(x.Id), column) : ListCell(x, column)))
    };

    private static object? ListCell(AssetListItem x, string column) => column switch
    {
        "InventoryNumber" => x.InventoryNumber,
        "Name" => x.Name,
        "Status" => AssetStatuses.Label(x.Status),
        "Symbol" => x.Symbol,
        "AcquiredOn" => x.AcquiredOn,
        "AcceptedOn" => x.AcceptedOn,
        "EnteredOn" => x.EnteredOn,
        "Method" => x.Method is null ? null : DepreciationMethods.Label(x.Method),
        "Rate" => x.Rate,
        "InitialValue" => x.InitialValue,
        "Value" => x.Value,
        "Written" => x.Status == AssetStatuses.Equipment ? null : x.Written,
        "WrittenCost" => x.Status == AssetStatuses.Equipment ? null : x.WrittenCost,
        "Net" => x.Status == AssetStatuses.Equipment ? null : x.Net,
        "Monthly" => x.Monthly,
        "NextPeriod" => AssetRow.Month(x.NextPeriod),
        "LastPeriod" => AssetRow.Month(x.LastPeriod),
        "State" => AssetStates.Label(x.State),
        "Place" => x.Place,
        "Person" => x.Person,
        "DocumentNumber" => x.DocumentNumber,
        "EndKind" => x.EndKind is null ? null : AssetEventKinds.Label(x.EndKind),
        "EndedOn" => x.EndedOn,
        "Problem" => x.Problem,
        "Notes" => x.Notes,
        _ => null
    };

    // --- Edycja w komórkach: lista zapisuje pole od razu, karta zmienia szkic ---

    private static readonly string[] ListColumns = ["InventoryNumber", "Name", "Place", "Person", "DocumentNumber", "Notes"];
    public string[] EditableColumns => card?.EditableColumns ?? (canEdit && view == List ? [.. ListColumns, .. own.Columns] : []);
    public Func<object, TableColumn, CellEditorSpec?>? CellEditor => card?.CellEditor;
    public IReadOnlyDictionary<string, TableCellState> CellStates => edits.States;

    public Task WriteCell(AssetRow row, string column, string? text)
    {
        if (card is { } open) { open.SetCell(row, column, text); return Task.CompletedTask; }
        if (!all.Contains(row) || !EditableColumns.Contains(column) || row.Item is not AssetListItem item) return Task.CompletedTask;
        return edits.Write(row, column, text, () => Changed(nameof(CellStates)), async () =>
        {
            if (OwnColumns.Is(column))
            {
                try { if (!await own.Write(item.Id, column, text)) return; }
                catch (ApiException error) when (error.Code == OwnFieldTable.ConflictCode) { await ReadList(); throw; }
                Arrange(current?.Item);
                report("Zapisano pole własne środka.");
                return;
            }
            var seen = DocumentText.Text(row.Cell(column) as string);
            if (DocumentText.Text(text) == seen) return;
            var saved = await api.SaveAssetField(companyId, item.Id, new(column, DocumentText.Text(text), seen));
            items = [.. items.Select(x => x.Id == saved.Id ? saved : x)];
            Arrange(saved);
        });
    }

    private void Changed([CallerMemberName] string? property = null) => PropertyChanged?.Invoke(this, new(property));
    private void ChangedAll() => PropertyChanged?.Invoke(this, new(null));
}
