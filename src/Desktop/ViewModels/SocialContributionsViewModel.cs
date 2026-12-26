using System.ComponentModel;
using System.Globalization;
using System.Runtime.CompilerServices;
using Vatowiec.Desktop.Services;
using Vatowiec.SharedContracts;

namespace Vatowiec.Desktop.ViewModels;

// ADR-081 §2.3: wiersz tabeli składek ZUS (TableCatalog.SocialContributions).
public sealed record SocialContributionRow(SocialContributionResponse Item, string? Owner = null) : ITableRowValues
{
    public object? Cell(string column) => column switch
    {
        "Period" => ClosedPeriodAreas.Month(Item.Period),
        "PaidOn" => Item.PaidOn,
        "Kind" => SocialContributionKinds.Label(Item.Kind),
        "Amount" => Item.Amount,
        "PersonName" => Item.PersonName,
        "Notes" => Item.Notes,
        "Owner" => Owner ?? (Item.ContactId is { } id ? $"kontakt {id}" : null),
        "Treatment" => SocialContributionTreatments.Label(Item.Treatment),
        _ => null
    };

    public override string ToString() => $"{SocialContributionKinds.Label(Item.Kind)} za {ClosedPeriodAreas.Month(Item.Period)}";
}

// ADR-081 §2.3: DOKUMENTY → Składki ZUS — zapłacone składki właściciela (do odliczeń w PIT i ryczałcie). Odczyt ViewDocuments,
// dodawanie, zmiany w komórkach i usuwanie EditDocuments; zapis w zamkniętym okresie PIT odrzuca serwer (period_closed).
public sealed class SocialContributionsViewModel(IVatowiecApiClient api, Guid companyId, bool canEdit,
    Func<Func<Task>, Task> run, Action<string> report, Func<TableSort[]>? sort = null, Func<TableFilter[]>? filters = null, TimeProvider? time = null)
    : INotifyPropertyChanged, ICountedTable
{
    public const string TableId = "SocialContributions";
    public static readonly TaxCodeChoice[] Kinds = [.. SocialContributionKinds.All.Select(x => new TaxCodeChoice(x, SocialContributionKinds.Label(x)))];
    public static readonly TaxCodeChoice[] Treatments = [.. SocialContributionTreatments.All.Select(x => new TaxCodeChoice(x, SocialContributionTreatments.Label(x)))];
    private static readonly string[] DateFormats = ["yyyy-MM-dd", "dd.MM.yyyy", "d.M.yyyy", "dd-MM-yyyy"];

    private SocialContributionRow[] all = [];
    private SocialContributionRow[] rows = [];
    private IReadOnlyList<object> marked = [];
    private bool adding, ownPaidOn, placing;
    private string newPeriod = "", newPeriodTo = "", newPaidOn = "", newAmount = "", newPerson = "", newNotes = "";
    private TaxCodeChoice newKind = Kinds[0];
    // Klucz operacji należy do treści wpisu: ponowienie po zerwanym połączeniu nie dodaje składki drugi raz.
    private readonly Dictionary<SocialContributionRequest, Guid> operations = [];
    // ADR-084 §5.6: właściciel (podatnik), czyją zaliczkę pomniejsza składka, i jej ujęcie.
    private static readonly TaxCodeChoice NoOwner = new(null, "(nie wskazano)");
    private TaxCodeChoice newOwner = NoOwner, newTreatment = Treatments[0];
    public event PropertyChangedEventHandler? PropertyChanged;

    public bool CanEdit => canEdit;
    public SocialContributionRow[] Rows => rows;
    public SocialContributionRow? Selected { get => marked is [SocialContributionRow row] ? row : null; set => Marked = value is null ? [] : [value]; }
    // Zaznaczone wiersze (RowSelection): „Powiel” i Ctrl+Enter w komórce działają na wszystkich, „Usuń” — na jednym.
    public IReadOnlyList<object> Marked { get => marked; set { if (placing) return; marked = value ?? []; ChangedAll(); } }
    private SocialContributionRow[] MarkedRows => [.. marked.OfType<SocialContributionRow>()];
    public bool CanDelete => canEdit && Selected is not null;
    public bool CanDuplicate => canEdit && !adding && marked.Count > 0;
    private DateOnly Today => PolishTime.Today(time ?? TimeProvider.System);
    public string Status => all.Length == 0 ? "Brak zapisanych składek. Dodaj zapłaconą składkę przyciskiem „Dodaj składkę”." : "";
    public string CountText => TableCounts.Text("Składki", TableCounts.Local(rows.Length, all.Length), rows.Length, false);
    public string CountHint => TableCounts.Hint("Składki", "firmy", "autofiltr", TableCounts.Local(rows.Length, all.Length), false);
    public string[] EditableColumns => !canEdit ? [] : ["Period", "PaidOn", "Kind", "Amount", "PersonName", "Notes", "Owner", "Treatment"];
    public decimal Total => rows.Sum(x => x.Item.Amount);
    public string TotalText => rows.Length == 0 ? "" : "Razem w tabeli: " + DocumentText.Amount(Total) + " zł"
        + string.Concat(SocialContributionKinds.All.Select(k => rows.Where(x => x.Item.Kind == k).Sum(x => x.Item.Amount) is var s && s != 0
            ? $" · {SocialContributionKinds.Label(k).ToLowerInvariant()}: {DocumentText.Amount(s)} zł" : ""));

    // Panel dodawania jednej składki (panel jednego elementu ma własne przyciski — ADR-079 §10).
    public bool IsAdding => adding;
    public string NewPeriod
    {
        get => newPeriod;
        set
        {
            if (newPeriod == (value ?? "")) return;
            newPeriod = value ?? "";
            if (!ownPaidOn) newPaidOn = ProposedPaidOn();
            RefreshSuggestions(suggestion.Code);
        }
    }
    // Ostatni miesiąc przy dodawaniu kilku naraz; puste — jeden miesiąc.
    public string NewPeriodTo { get => newPeriodTo; set { newPeriodTo = value ?? ""; Changed(); Changed(nameof(SaveLabel)); } }
    public string NewPaidOn { get => newPaidOn; set { if (newPaidOn == (value ?? "")) return; newPaidOn = value ?? ""; ownPaidOn = true; Changed(); } }
    public TaxCodeChoice NewKind { get => newKind; set { if (value is not null && value != newKind) { newKind = value; Propose(); } } }
    public string NewAmount
    {
        get => newAmount;
        set
        {
            if (newAmount == (value ?? "")) return;
            newAmount = value ?? "";
            // Kwota wpisana ręcznie nie jest już podpowiedzią.
            if (suggestion.Code is not null) { suggestion = OwnAmount; Changed(nameof(NewSuggestion)); }
            Changed();
        }
    }
    public string SaveLabel => string.IsNullOrWhiteSpace(newPeriodTo) ? "Zapisz składkę" : "Zapisz składki";

    // ADR-081 §2.3a: podpowiedzi kwot ZUS dla miesiąca i rodzaju; kwotę zatwierdza użytkownik.
    private static readonly TaxCodeChoice OwnAmount = new(null, "(własna kwota)");
    private TaxCodeChoice suggestion = OwnAmount;
    public TaxCodeChoice[] Suggestions { get; private set; } = [OwnAmount];
    public TaxCodeChoice NewSuggestion
    {
        get => suggestion;
        set
        {
            if (value is null || value == suggestion) return;
            suggestion = value;
            if (Suggested(NewMonth, value.Code) is { } x) newAmount = DocumentText.Amount(x.Amount);
            Changed(); Changed(nameof(NewAmount));
        }
    }
    public string SuggestionHint => newKind.Code == SocialContributionKinds.Social
        ? "Kwoty składek społecznych są bez Funduszu Pracy — nie odlicza się go od dochodu ani przychodu (w księdze jest kosztem). Mały ZUS plus wpisz ręcznie."
        : Suggestions.Any(x => x.Code == ZusContributions.LumpSumLow) || NewMonth is null
            ? "Przy ryczałcie wybierz próg według przychodu od początku roku. Przy skali i podatku liniowym składka zależy od dochodu — podpowiedź to najniższa kwota."
            : $"Kwot dla ryczałtu za {ClosedPeriodAreas.Month(NewMonth.Value)} program nie zna. ZUS podaje je w styczniu danego roku.";

    private int? NewMonth => CompanyTaxSettingsViewModel.ParseMonth(newPeriod);
    private ZusContribution? Suggested(int? period, string? code) =>
        period is { } p && code is not null ? ZusContributions.For(p, newKind.Code).FirstOrDefault(x => x.Code == code) : null;

    private string ProposedPaidOn()
    {
        var date = NewMonth is { } p && ZusContributions.Due(p) is var due && due <= Today ? due : Today;
        return date.ToString("dd.MM.yyyy", CultureInfo.InvariantCulture);
    }

    // Lista kwot dla miesiąca i rodzaju; wybrany wariant zostaje, a jego kwota jest liczona dla nowego miesiąca.
    private void RefreshSuggestions(string? code)
    {
        var had = suggestion.Code is not null;
        Suggestions = [OwnAmount, .. (NewMonth is { } p ? ZusContributions.For(p, newKind.Code) : []).Select(x => new TaxCodeChoice(x.Code, $"{x.Label} — {DocumentText.Amount(x.Amount)} zł"))];
        suggestion = Suggestions.FirstOrDefault(x => x.Code == code) ?? OwnAmount;
        if (Suggested(NewMonth, suggestion.Code) is { } x) newAmount = DocumentText.Amount(x.Amount);
        else if (had) newAmount = ""; // kwota innego miesiąca nie zostaje w polu
        ChangedAll();
    }

    // Wariant ostatniej składki tego rodzaju; bez niego kwota zostaje pusta.
    private void Propose()
    {
        newAmount = "";
        var last = all.Select(x => x.Item).Where(x => x.Kind == newKind.Code).OrderByDescending(x => x.Period).ThenByDescending(x => x.Id).FirstOrDefault();
        RefreshSuggestions(last is null ? null : ZusContributions.Find(last.Period, last.Kind, last.Amount)?.Code);
    }
    public string NewPerson { get => newPerson; set { newPerson = value ?? ""; Changed(); } }
    public string NewNotes { get => newNotes; set { newNotes = value ?? ""; Changed(); } }

    public TaxCodeChoice[] OwnerChoices { get; private set; } = [NoOwner];
    public bool HasOwners => OwnerChoices.Length > 1;
    public TaxCodeChoice NewOwner { get => newOwner; set { if (value is not null) { newOwner = value; Changed(); } } }
    public TaxCodeChoice NewTreatment { get => newTreatment; set { if (value is not null) { newTreatment = value; Changed(); } } }

    public Task Load() => run(async () => { await ReadOwners(); await Read(); });
    public Task Refresh() => run(Read);

    // Właściciele z karty własnej firmy; gdy serwer ich nie poda, ekran działa dalej — bez wyboru właściciela.
    private async Task ReadOwners()
    {
        try
        {
            var owners = (await api.IncomeTaxYear(companyId, DateTime.Today.Year, null, null)).Owners;
            OwnerChoices = [NoOwner, .. owners.Select(x => new TaxCodeChoice(x.ContactId.ToString(CultureInfo.InvariantCulture), x.Name))];
        }
        catch (Exception error) when (error is NotSupportedException or ApiException { StatusCode: not 401 }) { }
        newOwner = NoOwner;
    }

    private SocialContributionRow Wrap(SocialContributionResponse x) =>
        new(x, OwnerChoices.FirstOrDefault(o => o.Code is not null && o.Code == x.ContactId?.ToString(CultureInfo.InvariantCulture))?.Label);

    private static int? Contact(TaxCodeChoice? owner) => owner?.Code is { } code ? int.Parse(code, CultureInfo.InvariantCulture) : null;

    private async Task Read() => Accept(await api.SocialContributions(companyId, null));

    private void Accept(IEnumerable<SocialContributionResponse> items)
    {
        var ids = MarkedIds;
        all = [.. items.Select(Wrap)];
        Place(ids);
    }

    private int[] MarkedIds => [.. MarkedRows.Select(x => x.Item.Id)];

    private void Place(params int[] ids)
    {
        rows = LocalTable.Apply(all, TableCatalog.SocialContributions, sort?.Invoke() ?? [], filters?.Invoke() ?? [], (row, column) => row.Cell(column));
        marked = [.. rows.Where(x => ids.Contains(x.Item.Id))];
        // Lista po podmianie wierszy zgłasza jeszcze dawne zaznaczenie — nie może ono zastąpić nowego.
        placing = true;
        try { ChangedAll(); }
        finally { placing = false; }
        marked = [.. marked]; // nowy obiekt — lista ma ponownie przyjąć zaznaczenie
        Changed(nameof(Marked));
    }

    public Task Arrange()
    {
        Place(MarkedIds);
        return Task.CompletedTask;
    }

    public TableColumnValuesResponse ColumnValues(string column, string? search, TableFilter[] others) =>
        LocalTable.Values(all, TableCatalog.SocialContributions, column, others, search, (row, id) => row.Cell(id));

    public void StartAdding()
    {
        if (!canEdit) return;
        var last = all.OrderByDescending(x => x.Item.PaidOn).FirstOrDefault()?.Item;
        var previous = Today.AddMonths(-1);
        newPeriod = ClosedPeriodAreas.Month(previous.Year * 100 + previous.Month);
        newPeriodTo = ""; ownPaidOn = false;
        newPaidOn = ProposedPaidOn();
        newKind = Kinds[0]; newPerson = last?.PersonName ?? ""; newNotes = "";
        newTreatment = Treatments[0];
        newOwner = OwnerChoices.FirstOrDefault(x => x.Code is not null && x.Code == last?.ContactId?.ToString(CultureInfo.InvariantCulture)) ?? NoOwner;
        adding = true;
        Propose();
    }

    public void CancelAdding() { adding = false; ChangedAll(); }

    public Task Add() => !canEdit || !adding ? Task.CompletedTask : run(async () =>
    {
        var period = NewMonth ?? throw new ArgumentException("Za miesiąc: wpisz miesiąc, np. 11.2026.");
        var paid = ParseDate(newPaidOn) ?? throw new ArgumentException("Data zapłaty: wpisz datę dd.mm.rrrr.");
        var amount = DocumentText.Decimal(newAmount, "Kwota") ?? throw new ArgumentException("Kwota: wpisz kwotę składki.");
        var first = new SocialContributionRequest(period, paid, newKind.Code, amount, DocumentText.Text(newPerson), DocumentText.Text(newNotes),
            ContactId: Contact(newOwner), Treatment: newTreatment.Code!);
        if (string.IsNullOrWhiteSpace(newPeriodTo))
        {
            var added = await Send(first);
            adding = false;
            Place(added.Id);
            report($"Dodano składkę: {new SocialContributionRow(added)}, {DocumentText.Amount(added.Amount)} zł.");
            return;
        }
        var last = CompanyTaxSettingsViewModel.ParseMonth(newPeriodTo) ?? throw new ArgumentException("Do miesiąca: wpisz miesiąc, np. 11.2026, albo zostaw puste.");
        if (last < period) throw new ArgumentException("Do miesiąca: wpisz miesiąc nie wcześniejszy niż „Za miesiąc”.");
        // Cały zakres sprawdzamy przed pierwszym zapisem.
        var requests = new List<SocialContributionRequest>();
        var skipped = new List<int>();
        for (var month = period; month <= last; month = ZusContributions.Next(month))
        {
            if (requests.Count + skipped.Count >= 24) throw new ArgumentException("Naraz można dodać najwyżej 24 miesiące.");
            if (Exists(month, first.Kind, first.ContactId)) { skipped.Add(month); continue; }
            var date = ZusContributions.MovePayment(period, paid, month);
            if (date > Today) throw new ArgumentException($"Składka za {ClosedPeriodAreas.Month(month)} miałaby datę zapłaty {date:dd.MM.yyyy}, późniejszą niż dziś. Wpisz wcześniejszy ostatni miesiąc.");
            var value = suggestion.Code is null ? amount : Suggested(month, suggestion.Code)?.Amount
                ?? throw new ArgumentException($"Nie ma podpowiedzi kwoty za {ClosedPeriodAreas.Month(month)}. Wpisz wcześniejszy ostatni miesiąc.");
            requests.Add(first with { Period = month, PaidOn = date, Amount = value });
        }
        var omitted = skipped.Count == 0 ? "" : $" Pominięto miesiące, które już mają taką składkę: {string.Join(", ", skipped.Select(ClosedPeriodAreas.Month))}.";
        if (requests.Count == 0) { report("Nic nie dodano." + omitted); return; }
        await SendAll(requests);
        adding = false;
        ChangedAll();
        report($"Dodano składki: {requests.Count}, razem {DocumentText.Amount(requests.Sum(x => x.Amount!.Value))} zł.{omitted}");
    });

    private bool Exists(int period, string? kind, int? contactId) => all.Any(x => x.Item.Period == period && x.Item.Kind == kind && x.Item.ContactId == contactId);

    private async Task<SocialContributionResponse> Send(SocialContributionRequest request)
    {
        if (!operations.TryGetValue(request, out var id)) operations[request] = id = Guid.NewGuid();
        var added = await api.SaveSocialContribution(companyId, null, request with { OperationId = id });
        operations.Remove(request);
        all = [.. all, Wrap(added)];
        return added;
    }

    // Po błędzie w środku zapisane wpisy zostają na liście, a ponowienie dodaje tylko brakujące.
    private async Task SendAll(IEnumerable<SocialContributionRequest> requests)
    {
        var added = new List<int>();
        try { foreach (var request in requests) added.Add((await Send(request)).Id); }
        finally { if (added.Count > 0) Place([.. added]); }
    }

    // „Powiel”: każda zaznaczona składka za najbliższy następny miesiąc bez takiego wpisu. Nowe wiersze są zaznaczone, więc kolejne „Powiel” idzie dalej.
    public Task Duplicate() => !CanDuplicate ? Task.CompletedTask : run(async () =>
    {
        var requests = new List<SocialContributionRequest>();
        var check = false;
        foreach (var x in MarkedRows.Select(x => x.Item).OrderBy(x => x.Period).ThenBy(x => x.Id))
        {
            var month = ZusContributions.Next(x.Period);
            while (Exists(month, x.Kind, x.ContactId) || requests.Any(r => r.Period == month && r.Kind == x.Kind && r.ContactId == x.ContactId)) month = ZusContributions.Next(month);
            var date = ZusContributions.MovePayment(x.Period, x.PaidOn, month);
            var name = $"{SocialContributionKinds.Label(x.Kind)} za {ClosedPeriodAreas.Month(month)}";
            if (date > Today) throw new ArgumentException($"{name}: data zapłaty wypadałaby {date:dd.MM.yyyy}, później niż dziś. Dodaj tę składkę po zapłacie.");
            var known = ZusContributions.Find(x.Period, x.Kind, x.Amount);
            var amount = known is null ? x.Amount : ZusContributions.For(month, x.Kind).FirstOrDefault(o => o.Code == known.Code)?.Amount
                ?? throw new ArgumentException($"{name}: program nie zna jeszcze kwoty na ten miesiąc. Dodaj składkę przyciskiem „Dodaj składkę”.");
            check |= known is null && month / 100 != x.Period / 100;
            requests.Add(new(month, date, x.Kind, amount, x.PersonName, x.Notes, ContactId: x.ContactId, Treatment: x.Treatment));
        }
        await SendAll(requests);
        report($"Powielono składki: {string.Join(", ", requests.Select(x => $"{SocialContributionKinds.Label(x.Kind).ToLowerInvariant()} za {ClosedPeriodAreas.Month(x.Period)}"))}. "
            + (check ? "To nowy rok — sprawdź kwotę i datę zapłaty." : "Sprawdź datę zapłaty."));
    });

    public Task Delete() => Selected is not { } row || !canEdit ? Task.CompletedTask : run(async () =>
    {
        await api.DeleteSocialContribution(companyId, row.Item.Id, row.Item.RowVersion);
        all = [.. all.Where(x => x.Item.Id != row.Item.Id)];
        Place();
        report($"Usunięto składkę: {row}.");
    });

    // Edycja w komórce: zapis całego wpisu z jednym zmienionym polem i wersją wiersza (konflikt — 409, odśwież).
    private readonly CellEdits edits = new(run, report);
    public IReadOnlyDictionary<string, TableCellState> CellStates => edits.States;

    public async Task WriteCell(SocialContributionRow row, string column, string? text, bool toMarked = false)
    {
        // Ctrl+Enter: ta sama wartość we wszystkich zaznaczonych wierszach.
        int[] ids = toMarked && marked.Contains(row) ? MarkedIds : [row.Item.Id];
        foreach (var id in ids)
            if (all.FirstOrDefault(x => x.Item.Id == id) is { } current) await WriteOne(id == row.Item.Id ? row : current, column, text);
    }

    private Task WriteOne(SocialContributionRow row, string column, string? text) => !canEdit || !EditableColumns.Contains(column) ? Task.CompletedTask :
        edits.Write(row, column, text, () => Changed(nameof(CellStates)), async () =>
    {
        var before = TableFilters.Canonical(row.Cell(column)) ?? "";
        if ((text ?? "").Trim() == before) return;
        var request = column == "Owner" ? Changed(row.Item, "Notes", row.Item.Notes) with { ContactId = Contact(OwnerFrom(text)) } : Changed(row.Item, column, text);
        SocialContributionResponse updated;
        try { updated = await api.SaveSocialContribution(companyId, row.Item.Id, request); }
        catch (ApiException error) when (error.Code == "social_contribution_conflict")
        {
            await Read();
            throw;
        }
        all = [.. all.Select(x => x.Item.Id == updated.Id ? Wrap(updated) : x)];
        Place(MarkedIds is { Length: > 1 } ids && ids.Contains(updated.Id) ? ids : [updated.Id]);
        report("Zapisano zmianę składki.");
    });

    public static SocialContributionRequest Changed(SocialContributionResponse item, string column, string? text)
    {
        var value = DocumentText.Text(text);
        var request = new SocialContributionRequest(item.Period, item.PaidOn, item.Kind, item.Amount, item.PersonName, item.Notes, item.RowVersion,
            ContactId: item.ContactId, Treatment: item.Treatment);
        return column switch
        {
            "Period" => request with { Period = CompanyTaxSettingsViewModel.ParseMonth(value) ?? throw new ArgumentException("Za miesiąc: wpisz miesiąc, np. 11.2026.") },
            "PaidOn" => request with { PaidOn = ParseDate(value) ?? throw new ArgumentException("Data zapłaty: wpisz datę dd.mm.rrrr.") },
            "Kind" => request with { Kind = Kind(value) ?? throw new ArgumentException("Rodzaj: wpisz „Społeczne” albo „Zdrowotna”.") },
            "Amount" => request with { Amount = DocumentText.Decimal(value, "Kwota") ?? throw new ArgumentException("Kwota: wpisz kwotę składki.") },
            "PersonName" => request with { PersonName = value },
            "Notes" => request with { Notes = value },
            "Treatment" => request with
            {
                Treatment = Treatments.FirstOrDefault(x => x.Code == value || string.Equals(x.Label, value, StringComparison.CurrentCultureIgnoreCase))?.Code
                ?? throw new ArgumentException("Ujęcie: wybierz z listy.")
            },
            _ => throw new ArgumentException("Tej kolumny nie można zmienić.")
        };
    }

    private TaxCodeChoice OwnerFrom(string? text) => string.IsNullOrWhiteSpace(text) ? NoOwner
        : OwnerChoices.FirstOrDefault(x => x.Code == text || string.Equals(x.Label, text.Trim(), StringComparison.CurrentCultureIgnoreCase)) ?? throw new ArgumentException("Właściciel: wybierz z listy.");

    private Func<object, TableColumn, CellEditorSpec?>? cellEditor;
    public Func<object, TableColumn, CellEditorSpec?> CellEditor => cellEditor ??= (_, column) => column.Id switch
    {
        "Kind" => new(CellEditorKinds.Choice, [.. Kinds.Select(x => new CellChoice(x.Code, x.Label))]),
        "Treatment" => new(CellEditorKinds.Choice, [.. Treatments.Select(x => new CellChoice(x.Code, x.Label))]),
        "Owner" => new(CellEditorKinds.Choice, [.. OwnerChoices.Select(x => new CellChoice(x.Code, x.Label))]),
        _ => null
    };

    private static string? Kind(string? text) => SocialContributionKinds.All.FirstOrDefault(k =>
        string.Equals(k, text, StringComparison.OrdinalIgnoreCase) || string.Equals(SocialContributionKinds.Label(k), text, StringComparison.CurrentCultureIgnoreCase));

    public static DateOnly? ParseDate(string? text) =>
        DateOnly.TryParseExact((text ?? "").Trim(), DateFormats, CultureInfo.InvariantCulture, DateTimeStyles.None, out var date) ? date : null;

    private void Changed([CallerMemberName] string? name = null) => PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(name));
    private void ChangedAll() => Changed(string.Empty);
}
