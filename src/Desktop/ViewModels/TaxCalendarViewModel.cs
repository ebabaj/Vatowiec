using System.ComponentModel;
using System.Globalization;
using System.Runtime.CompilerServices;
using System.Text;
using Vatowiec.Desktop.Services;
using Vatowiec.SharedContracts;

namespace Vatowiec.Desktop.ViewModels;

// ADR-100: wiersz kalendarza terminów (TableCatalog.TaxCalendar).
public sealed record TaxDeadlineRow(TaxDeadline Item) : ITableRowValues
{
    public object? Cell(string column) => column switch
    {
        "Date" => Item.Date,
        "Title" => Item.Title,
        "PeriodName" => Item.PeriodName,
        "Person" => Item.Person,
        "Amount" => Item.Amount,
        "State" => TaxDeadlineStates.Label(Item.State),
        "Note" => Item.Note,
        "Source" => Item.Source,
        "Sms" => TaxSmsText.Cell(Item),
        _ => null
    };
    public override string ToString() => $"{Item.Date:dd.MM.yyyy} {Item.Title}, {Item.PeriodName}";
}

public static class TaxCalendarText
{
    private static readonly CultureInfo Pl = CultureInfo.GetCultureInfo("pl-PL");

    // „dziś”, „jutro”, „za 5 dni”, „3 dni po terminie”.
    public static string Days(DateOnly date, DateOnly today) => (date.DayNumber - today.DayNumber) switch
    {
        0 => "dziś",
        1 => "jutro",
        > 1 and var days => $"za {days} dni",
        -1 => "1 dzień po terminie",
        var days => $"{-days} dni po terminie"
    };

    public static string Day(DateOnly date) => date.ToString("dddd, d MMMM yyyy", Pl) + " r.";
}

// ADR-100: RAPORTY → „Terminy podatkowe”. Terminy, kwoty i stan liczy serwer z ustawień i danych firmy; ekran prowadzi do właściwego miejsca,
// zapisuje oznaczenie „zrobione” i plik ICS do kalendarza.
public sealed class TaxCalendarViewModel : INotifyPropertyChanged, ICountedTable
{
    public const string TableId = "TaxCalendar";
    private const int MonthsInFile = 12;

    private readonly IVatowiecApiClient api;
    private readonly Guid companyId;
    private readonly string companyName;
    private readonly bool canEdit;
    private readonly Func<Func<Task>, Task> run;
    private readonly Action<string> report;
    private readonly Func<TableSort[]>? sort;
    private readonly Func<TableFilter[]>? filters;
    private readonly Func<DateTimeOffset> now;
    private readonly LatestRead reading;
    private TaxDeadlineRow[] all = [], rows = [];
    private TaxDeadlineRow? current;
    private IReadOnlyList<object> marked = [];
    private TaxSmsViewModel? sms;
    private bool showsSms;
    private int year;
    private bool showsDone;
    private string? wanted; // termin wskazany przez inny ekran — zaznaczany po pierwszym odczycie, także gdy jest już zrobiony
    public event PropertyChangedEventHandler? PropertyChanged;

    public TaxCalendarViewModel(IVatowiecApiClient api, Guid companyId, string companyName, bool canEdit, Func<Func<Task>, Task> run, Action<string> report,
        Func<TableSort[]>? sort = null, Func<TableFilter[]>? filters = null, Func<DateTimeOffset>? now = null, int? year = null, string? wanted = null)
    {
        (this.api, this.companyId, this.companyName, this.canEdit, this.run, this.report, this.sort, this.filters) = (api, companyId, companyName, canEdit, run, report, sort, filters);
        this.now = now ?? (() => DateTimeOffset.Now);
        this.year = year ?? Today.Year;
        this.wanted = wanted;
        Years = [.. Enumerable.Range(TaxCalendarLimits.First.Year, Today.Year + 2 - TaxCalendarLimits.First.Year)];
        reading = new(run, () => this.year, Read, () => Abandoned?.Invoke() == true);
    }

    public Func<bool>? Abandoned { get; init; }
    // ADR-105: prawo „Wysyłka SMS”; włącznik firmy przychodzi z terminami.
    public bool CanSendSms { get; init; }
    public Func<string, Task<bool>> Confirm { get; init; } = _ => Task.FromResult(false);
    public Func<bool> Closed { get; init; } = () => false;
    public Action? SessionLost { get; init; }
    public Func<Task>? OpenOwner { get; init; }
    private DateOnly Today => DateOnly.FromDateTime(now().DateTime);

    public int[] Years { get; }
    public int Year { get => year; set { if (value == 0 || value == year) return; year = value; Changed(); _ = Load(); } }
    // Zrobione są ukryte, żeby lista pokazywała to, co zostało.
    public bool ShowsDone { get => showsDone; set { if (showsDone == value) return; showsDone = value; Arrange(current?.Item.Key); } }

    public TaxDeadlineRow[] Rows => rows;
    // Lista czyści zaznaczenie przy podmianie wierszy — bieżącego wiersza to nie zmienia.
    public TaxDeadlineRow? Current { get => current; set { if (value is null && current is not null && rows.Contains(current) || value == current && IsOne) return; Mark(value is null ? [] : [value]); } }
    public bool HasCurrent => current is not null;

    // --- Zaznaczone terminy (RowSelection): jeden — szczegóły, kilka — wspólny SMS ---

    public IReadOnlyList<object> Marked
    {
        get => marked;
        set
        {
            var wanted = (value ?? []).ToHashSet(ReferenceEqualityComparer.Instance);
            var chosen = rows.Where(wanted.Contains).ToArray();
            // Podmiana wierszy listy czyści zaznaczenie w tabeli — wybór użytkownika zostaje.
            if (chosen.Length == 0 && marked.Count > 0) _ = Restore();
            else if (!chosen.SequenceEqual(marked)) Mark(chosen);
        }
    }
    public bool IsOne => marked.Count <= 1;
    public bool ShowsCard => HasCurrent && IsOne && !showsSms;
    public bool ShowsMany => !IsOne && !showsSms;
    public string ManyTitle => $"Zaznaczone terminy: {marked.Count}";
    public string[] ManyRows => IsOne ? [] : [.. marked.OfType<TaxDeadlineRow>().Select(x => x + (x.Item.Person is { } person ? $", {person}" : "") + (x.Item.Amount is { } amount ? $" — {DocumentText.Amount(amount)} zł" : ""))];

    private void Mark(TaxDeadlineRow[] chosen)
    {
        var keep = showsSms && chosen.Select(x => x.Item.Key).ToHashSet().SetEquals(Sms.Deadlines.Select(x => x.Key));
        marked = chosen;
        current = chosen.FirstOrDefault(x => x.Item.Key == current?.Item.Key) ?? chosen.FirstOrDefault();
        // Otwarty panel dotyczy konkretnych terminów: inny wybór go zamyka.
        if (keep) Sms.Show(chosen.Select(x => x.Item)); else showsSms = false;
        ChangedAll();
    }

    // Tabela dostaje z powrotem poprzednie wiersze dopiero po obsłudze kliknięcia.
    private async Task Restore()
    {
        var shown = marked;
        await Task.Yield();
        if (!ReferenceEquals(marked, shown)) return;
        marked = [.. shown];
        Changed(nameof(Marked));
    }

    // --- SMS do właściciela (ADR-105) ---

    public bool SmsEnabled { get; private set; }
    public bool HasSmsOperation => CanSendSms && SmsEnabled;
    public TaxSmsViewModel Sms => sms ??= new(api, companyId, run, report, text => Confirm(text)) { Closed = () => Closed(), SessionLost = SessionLost, Refreshed = Read, OpenOwner = OpenOwner, Now = now };
    public bool ShowsSms => showsSms;
    public string? PanelLabel => showsSms ? TaxSmsViewModel.TabLabel : null;

    public Task SendSms()
    {
        if (!HasSmsOperation || marked.Count == 0) return Task.CompletedTask;
        Sms.Show(marked.OfType<TaxDeadlineRow>().Select(x => x.Item));
        showsSms = true;
        ChangedAll();
        return Sms.Load();
    }
    public void CloseSms() { showsSms = false; ChangedAll(); }
    public string[] Remarks { get; private set; } = [];
    public bool HasRemarks => Remarks.Length > 0;
    public string Status => all.Length == 0 ? "Nie ma terminów w tym roku." : rows.Length == 0 && !showsDone && all.All(x => !x.Item.IsPending) ? "Wszystkie terminy tego roku są zrobione." : "";
    public string CountText => TableCounts.Text("Terminy", TableCounts.Local(rows.Length, all.Length), rows.Length, false);
    public string CountHint => TableCounts.Hint("Terminy", "roku", "autofiltr albo „Pokaż także zrobione”", TableCounts.Local(rows.Length, all.Length), false);

    // --- Szczegóły zaznaczonego terminu ---

    public string CurrentTitle => current?.Item is { } x ? x.Title + (x.Person is null ? "" : " — " + x.Person) : "";
    public string CurrentPeriod => current?.Item.PeriodName ?? "";
    public string CurrentDate => current?.Item is { } x ? $"{TaxCalendarText.Day(x.Date)} ({TaxCalendarText.Days(x.Date, Today)})" : "";
    public string CurrentStatutory => current?.Item is { } x && x.Date != x.StatutoryDate
        ? $"Dzień z przepisu to {TaxCalendarText.Day(x.StatutoryDate)} Wypada w dniu wolnym, więc termin przechodzi na najbliższy dzień roboczy (art. 12 § 5 Ordynacji podatkowej)." : "";
    public string CurrentAmount => current?.Item.Amount is { } x ? DocumentText.Amount(x) + " zł" : "";
    public string CurrentState => current?.Item is { } x ? TaxDeadlineStates.Label(x.State) + (x.MarkedBy is null ? "" : $" ({x.MarkedBy})") : "";
    public string CurrentNote => current?.Item.Note ?? "";
    public string CurrentSource => current?.Item.Source ?? "";
    public string[] CurrentSms => current?.Item is { Sms: { } sent } x ? [.. sent.Select(s => TaxSmsText.Line(x, s))] : [];

    // --- Przelew do urzędu (ADR-101) ---

    private TaxPayment? Payment => current?.Item.Payment;
    public bool HasPayment => Payment is not null;
    public bool HasPaymentAccount => IsOne && Payment?.Account is not null;
    public string PaymentAccount => PaymentAccountText(Payment?.Account);
    public string PaymentRecipient => Payment?.Recipient ?? "Urząd Skarbowy";
    public string PaymentTitle => Payment?.Title ?? "";
    public string PaymentRemark => string.Join(" ", new[] { Payment?.Problem, Payment?.Note, HasPaymentAccount && PaymentQr is null ? "Kod QR pojawi się, gdy będzie znana kwota." : null }.Where(x => x is not null));
    public string? PaymentQr => Payment is { } x ? TransferQr.Text(x.Account, current!.Item.Amount, PaymentRecipient, x.Title) : null;
    public bool HasPaymentQr => PaymentQr is not null;
    public Func<string, Task<bool>>? CopyToClipboard { get; set; }

    public static string PaymentAccountText(string? account) => account is not { Length: 26 } ? ""
        : account[..2] + " " + string.Join(" ", Enumerable.Range(0, 6).Select(x => account.Substring(2 + 4 * x, 4)));

    public Task CopyAccount() => Copy(Payment?.Account, "numer rachunku");
    public Task CopyTitle() => Copy(Payment?.Title, "tytuł przelewu");

    private async Task Copy(string? text, string what)
    {
        if (text is null || CopyToClipboard is not { } copy) return;
        report(await copy(text) ? $"Skopiowano {what}: {text}" : "Nie udało się skopiować — schowek jest zajęty przez inny program. Zaznacz tekst pod listą i skopiuj go klawiszami Ctrl+C.");
    }

    public bool CanMark => canEdit && IsOne && current?.Item.IsPending == true;
    public bool CanUnmark => canEdit && IsOne && current?.Item.State == TaxDeadlineStates.Marked;

    // --- Odczyt ---

    public Task Load() => reading.Run();

    private async Task Read()
    {
        var asked = year;
        var result = await api.TaxCalendar(companyId, new(asked, 1, 1), new(asked, 12, 31));
        if (asked != year) return;
        var key = wanted ?? current?.Item.Key;
        all = [.. result.Deadlines.Select(x => new TaxDeadlineRow(x))];
        if (wanted is not null)
        {
            if (all.FirstOrDefault(x => x.Item.Key == wanted) is not { } found) report("Tego terminu nie ma w kalendarzu. Sprawdź ustawienia podatkowe firmy za ten okres.");
            else showsDone |= !found.Item.IsPending;
            wanted = null;
        }
        Remarks = result.Remarks;
        SmsEnabled = result.SmsEnabled;
        Arrange(key);
    }

    private void Arrange(string? key)
    {
        rows = LocalTable.Apply([.. all.Where(x => showsDone || x.Item.IsPending)], TableCatalog.TaxCalendar, sort?.Invoke() ?? [], filters?.Invoke() ?? [], (row, column) => row.Cell(column));
        // Bez wskazanego wiersza zaznaczony jest najbliższy termin.
        current = rows.FirstOrDefault(x => x.Item.Key == key) ?? rows.FirstOrDefault(x => x.Item.Date >= Today) ?? rows.LastOrDefault();
        var before = marked.OfType<TaxDeadlineRow>().Select(x => x.Item.Key).ToHashSet();
        var many = rows.Where(x => before.Contains(x.Item.Key)).ToArray();
        Mark(before.Count > 1 && many.Length > 1 && before.Contains(current?.Item.Key ?? "") ? many : current is null ? [] : [current]);
    }

    public Task Arrange()
    {
        Arrange(current?.Item.Key);
        return Task.CompletedTask;
    }

    public TableColumnValuesResponse ColumnValues(string column, string? search, TableFilter[] others) =>
        LocalTable.Values([.. all.Where(x => showsDone || x.Item.IsPending)], TableCatalog.TaxCalendar, column, others, search, (row, name) => row.Cell(name));

    // --- Zapis ---

    public Task Mark() => CanMark ? Write(true) : Task.CompletedTask;
    public Task Unmark() => CanUnmark ? Write(false) : Task.CompletedTask;

    private Task Write(bool done) => run(async () =>
    {
        var item = current!.Item;
        await api.MarkTaxDeadline(companyId, new(item.Kind, item.Period, item.ContactId, done));
        await Read();
        report(done ? $"Oznaczono jako zrobione: {item.Title}, {item.PeriodName}." : $"Cofnięto oznaczenie: {item.Title}, {item.PeriodName}.");
    });

    // Plik do kalendarza: niezrobione terminy od dziś na rok, niezależnie od wybranego roku i filtrów.
    public Task SaveCalendar() => run(async () =>
    {
        var result = await api.TaxCalendar(companyId, Today, Today.AddMonths(MonthsInFile));
        var items = result.Deadlines.Where(x => x.IsPending).ToArray();
        if (items.Length == 0) { report("Nie ma terminów do zapisania w kalendarzu."); return; }
        var file = Path.Combine(Directory.CreateDirectory(ReportFolders.Deadlines(companyName)).FullName, $"Terminy_{Today:yyyy-MM-dd}.ics");
        await File.WriteAllTextAsync(file, IcsCalendar.Build("Terminy podatkowe — " + companyName, items.Select(Event), now()), new UTF8Encoding(false));
        report($"Zapisano {items.Length} terminów: {file}. Otwórz ten plik, a kalendarz doda terminy z przypomnieniem dzień wcześniej.");
    });

    private IcsEvent Event(TaxDeadline x) => new($"{x.Key}-{companyId:N}@vatowiec", x.Date, $"{x.Title} — {x.PeriodName} ({companyName})",
        string.Join("\n", new[] { x.Person, x.Amount is { } amount ? $"Kwota: {DocumentText.Amount(amount)} zł" : null, x.Note, x.Source }.Where(t => !string.IsNullOrEmpty(t))));

    public void OpenFolder() => DeclarationsViewModel.Launch(Directory.CreateDirectory(ReportFolders.Deadlines(companyName)).FullName);

    private void Changed([CallerMemberName] string? name = null) => PropertyChanged?.Invoke(this, new(name));
    private void ChangedAll() => Changed(string.Empty);
}

public sealed record DashboardDeadline(TaxDeadline Item, DateOnly Today)
{
    public string Day => Item.Date.ToString("dd.MM.yyyy", CultureInfo.InvariantCulture);
    public string Days => TaxCalendarText.Days(Item.Date, Today);
    public string Title => Item.Title + (Item.Person is null ? "" : " — " + Item.Person);
    public string Text => Item.PeriodName + (Item.Amount is { } x ? " · " + DocumentText.Amount(x) + " zł" : "") + (Item.State == TaxDeadlineStates.Correction ? " · sprawdź korektę" : "");
    public bool IsLate => Item.State is TaxDeadlineStates.Overdue or TaxDeadlineStates.Correction;
}

// ADR-100 §5: najbliższe terminy na pulpicie. Czyta w tle i bez komunikatów błędu, jak pierwsze kroki firmy.
public sealed class DashboardDeadlinesViewModel(IVatowiecApiClient api, Guid companyId, Func<DateOnly> today) : INotifyPropertyChanged
{
    private const int Before = 60, After = 31, Shown = 6;
    private int reads;
    public event PropertyChangedEventHandler? PropertyChanged;
    public Guid CompanyId => companyId;
    public DashboardDeadline[] Items { get; private set; } = [];
    public bool IsVisible => Items.Length > 0;
    public string More { get; private set; } = "";
    public bool HasMore => More.Length > 0;

    public async Task Load()
    {
        var read = ++reads;
        var day = today();
        TaxCalendarResponse result;
        try { result = await api.TaxCalendar(companyId, day.AddDays(-Before), day.AddDays(After)); }
        catch (Exception ex) when (MainViewModel.IsExpected(ex) || ex is NotSupportedException) { return; }
        if (read != reads) return;
        var pending = result.Deadlines.Where(x => x.IsPending).ToArray();
        Items = [.. pending.Take(Shown).Select(x => new DashboardDeadline(x, day))];
        More = pending.Length > Shown ? $"i jeszcze {pending.Length - Shown}" : "";
        PropertyChanged?.Invoke(this, new(string.Empty));
    }
}
