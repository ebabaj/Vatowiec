using System.ComponentModel;
using System.Runtime.CompilerServices;
using Vatowiec.Desktop.Services;
using Vatowiec.SharedContracts;

namespace Vatowiec.Desktop.ViewModels;

// ADR-105: jak pokazać SMS przy terminie — w tabeli, w szczegółach i w panelu.
public static class TaxSmsText
{
    public static string Day(DateTimeOffset at) => PolishTime.Local(at).ToString("dd.MM.yyyy");
    public static string Time(DateTimeOffset at) => PolishTime.Local(at).ToString("dd.MM.yyyy HH:mm");

    // Komórka tabeli: „Doręczony 10.12.2026”; przy kilku właścicielach z nazwiskami.
    public static string? Cell(TaxDeadline deadline) => deadline.Sms is not { Length: > 0 } sent ? null
        : string.Join("; ", sent.Select(x => (sent.Length > 1 ? x.Message.Recipient + ": " : "") + (x.Message.IsPlanned ? Label(x.Message) : $"{Label(x.Message)} {Day(x.Message.StatusAtUtc)}") + (IsChanged(deadline, x) ? " — inna kwota" : "")));

    // Przyjęty przez serwis SMS, którego chwila jeszcze nie nadeszła, to dla użytkownika SMS zaplanowany.
    public static string Label(TaxSmsItem x) => x.IsPlanned ? $"Zaplanowany na {Time(x.ScheduledAt!.Value)}" : SmsStatuses.Label(x.Status);

    public static bool IsChanged(TaxDeadline deadline, TaxDeadlineSms sms) => sms.Message.Status != SmsStatuses.NotSent && deadline.Amount is { } now && now != sms.Amount;

    public static string Line(TaxDeadline deadline, TaxDeadlineSms sms) => $"SMS do: {sms.Message.Recipient} — {State(sms.Message)}" +
        (IsChanged(deadline, sms) ? $" W SMS-ie podano {DocumentText.Amount(sms.Amount)} zł, a teraz kwota wynosi {DocumentText.Amount(deadline.Amount)} zł." + (sms.Message.IsPlanned ? " Zatrzymaj go w koncie SMS-fly, zanim wyjdzie, i zaplanuj nowy." : "") : "");

    public static string State(TaxSmsItem x) => (x.IsPlanned ? Label(x) : $"{Label(x)}, {Time(x.StatusAtUtc)}") + (SmsStatuses.IsQueued(x.Status) && x.ScheduledAt is { } start ? $", zaplanowany na {Time(start)}" : "") + $"{(x.Cost is { } cost ? $", koszt {Price(cost)}" : "")}." + (x.StatusText is { Length: > 0 } text ? " " + text : "");

    public static string Price(decimal value) => value.ToString("0.00##", System.Globalization.CultureInfo.GetCultureInfo("pl-PL")) + " zł netto";
}

// ADR-105 §2: panel „Wyślij SMS do właściciela” pod terminami. Treść i odbiorców podaje serwer; wysyłkę zleca użytkownik po potwierdzeniu, wykonuje ją
// usługa Operations, a panel pokazuje stan.
public sealed class TaxSmsViewModel(IVatowiecApiClient api, Guid companyId, Func<Func<Task>, Task> run, Action<string> report, Func<string, Task<bool>> confirm) : INotifyPropertyChanged
{
    public const string TabLabel = "Wyślij SMS do właściciela";
    // O doręczenie serwis pyta się coraz rzadziej, więc po wysłaniu panel odświeża stan jeszcze przez dwie minuty; później pokaże go odświeżenie ekranu.
    public const int ExtraChecks = 24;

    private TaxDeadline[] deadlines = [];
    private TaxSmsPreview? preview;
    private string status = "";
    private bool plainLetters, polling, refilling, proposed;
    private int extra;
    private int? templateId; // puste — domyślny szablon firmy
    private readonly Dictionary<string, string> typed = new(StringComparer.Ordinal); // wartości własnych zmiennych zostają przy zmianie szablonu
    private LatestRead? refill;

    public event PropertyChangedEventHandler? PropertyChanged;
    public TimeSpan PollInterval { get; set; } = TimeSpan.FromSeconds(5);
    public Func<bool> Closed { get; init; } = () => false;
    public Action? SessionLost { get; init; }
    // Stan SMS-a się zmienił — lista terminów czyta się ponownie.
    public Func<Task>? Refreshed { get; init; }
    // Kontakt „Właściciel” na karcie własnej firmy; null — użytkownik nie może edytować kontrahentów.
    public Func<Task>? OpenOwner { get; init; }
    public Func<DateTimeOffset> Now { get; init; } = () => DateTimeOffset.Now;
    public Task Polling { get; private set; } = Task.CompletedTask;

    public TaxDeadline[] Deadlines => deadlines;
    public TaxSmsLine[] Lines { get; private set; } = [];
    public string Title => $"{TabLabel} — terminy: {deadlines.Length}";
    public string[] Notes => preview is null ? [] : [.. preview.Problem is { } problem ? new[] { problem } : [], .. preview.Notes];
    public string Sender => preview?.SenderName is { } name ? $"Nadawca: {name}" : "";
    public string Status { get => status; private set { status = value; Changed(); Changed(nameof(HasStatus)); } }
    public bool HasStatus => status.Length > 0;
    public bool HasLines => Lines.Length > 0;
    public bool CanCheck => deadlines.Length is > 0 and <= TaxSmsRequest.MaxDeadlines;
    public bool CanOpenOwner => OpenOwner is not null && preview is not null && (Lines.Any(x => x.Problem.Length > 0) || Lines.Length == 0 && preview is { Problem: not null, SenderName: not null });
    private TaxSmsLine[] Ready => [.. Lines.Where(x => x.IsReady)];
    public bool CanSend => preview is { Problem: null } && !refilling && Ready is { Length: > 0 } ready && ready.All(x => x.PlanProblem.Length == 0);

    // ADR-105 §10: szablon i własne zmienne. Każda zmiana wypełnia treść od nowa — do tego czasu nie da się wysłać.
    public SmsTemplate[] Templates => preview?.Templates ?? [];
    public bool HasTemplates => Templates.Length > 1;
    public SmsTemplate? Template
    {
        get => Templates.FirstOrDefault(x => x.Id == preview?.TemplateId);
        set { if (value is null || value.Id == (templateId ?? preview?.TemplateId)) return; templateId = value.Id; Refill(); }
    }
    public TaxSmsField[] Fields { get; private set; } = [];
    public bool HasFields => Fields.Length > 0;
    public Task Refilling { get; private set; } = Task.CompletedTask;

    private void Refill()
    {
        refilling = true;
        Changed(nameof(CanSend));
        refill ??= new(run, () => (deadlines, templateId, string.Join('\n', Fields.Select(x => x.Code + "=" + x.Text))), ReadPreview, Closed);
        Refilling = refill.Run();
    }

    private void FieldChanged(TaxSmsField field) { typed[field.Code] = field.Text; Refill(); }
    public string SendLabel => (IsNow ? "Wyślij" : "Zaplanuj") + (Ready.Length is var count and > 0 ? $" ({count})" : "");

    // --- Kiedy wysłać (ADR-105 §11) ---

    public static readonly TextChoice[] PlanChoices = [new(SmsPlanModes.Now, "Wyślij teraz"), new(SmsPlanModes.BeforeDeadline, "Wyślij X dni przed terminem płatności"), new(SmsPlanModes.At, "Wyślij w wybranym dniu i o wybranej godzinie")];
    private TextChoice plan = PlanChoices[1];
    private string days = "", time = "";
    private DateTime? day;

    // Wybrany dzień i godzina zaczynają od propozycji z ustawień firmy.
    public TextChoice Plan
    {
        get => plan;
        set
        {
            if (value is null || value == plan) return;
            if (value.Code == SmsPlanModes.At && (Ready.Length > 0 ? Ready : Lines.Where(x => x.CanEdit)).Select(x => x.At).Where(x => x is not null).Min() is { } first) day = PolishTime.Local(first).Date;
            plan = value;
            Replan();
        }
    }
    public bool IsNow => plan.Code == SmsPlanModes.Now;
    public bool IsBeforeDeadline => plan.Code == SmsPlanModes.BeforeDeadline;
    public bool IsAt => plan.Code == SmsPlanModes.At;
    public string Days { get => days; set { if (value is null || value == days) return; days = value; Replan(); } }
    public string Time { get => time; set { if (value is null || value == time) return; time = value; Replan(); } }
    public DateTime? Day { get => day; set { if (value == day) return; day = value; Replan(); } }

    public static TimeOnly? ReadTime(string text) => TimeOnly.TryParseExact(text.Trim(), ["HH:mm", "H:mm"], System.Globalization.CultureInfo.InvariantCulture, System.Globalization.DateTimeStyles.None, out var value) ? value : null;

    // Każda wiadomość liczy się od najwcześniejszego terminu, który sama podaje.
    private (DateTimeOffset? At, string? Problem) When(DateOnly? deadline)
    {
        if (IsNow) return (null, null);
        if (ReadTime(time) is not { } hour) return (null, "Podaj godzinę wysłania, np. 09:00.");
        if (IsAt) return day is { } chosen ? SmsSchedule.Moment(DateOnly.FromDateTime(chosen), hour, Now()) : (null, "Wybierz dzień wysłania.");
        if (!int.TryParse(days.Trim(), System.Globalization.NumberStyles.None, System.Globalization.CultureInfo.InvariantCulture, out var count) || count > SmsSchedule.MaxDays) return (null, $"Podaj liczbę dni roboczych od 0 do {SmsSchedule.MaxDays}.");
        return deadline is { } last ? SmsSchedule.Moment(SmsSchedule.WorkingDaysBefore(last, count), hour, Now()) : (null, null);
    }

    private void Replan() { foreach (var line in Lines) line.Replan(); ChangedAll(); }

    // Polskie litery skracają SMS z 160 do 70 znaków, więc bez nich wiadomość bywa tańsza.
    public bool PlainLetters
    {
        get => plainLetters;
        set { if (plainLetters == value) return; plainLetters = value; foreach (var line in Lines) line.UsePlain(value); Changed(); }
    }

    public void Show(IEnumerable<TaxDeadline> items) { deadlines = [.. items]; Changed(nameof(Title)); }

    public Task Load()
    {
        preview = null; Lines = []; Status = ""; proposed = false; ChangedAll();
        if (deadlines.Length <= TaxSmsRequest.MaxDeadlines) return run(ReadPreview);
        Status = $"Zaznaczono {deadlines.Length} terminów — naraz można wybrać najwyżej {TaxSmsRequest.MaxDeadlines}.";
        return Task.CompletedTask;
    }

    // Najpierw lista terminów: kwota albo termin mogły się zmienić od otwarcia panelu, a serwer przyjmuje tylko bieżące.
    public Task Check() => !CanCheck ? Task.CompletedTask : run(async () =>
    {
        await (Refreshed?.Invoke() ?? Task.CompletedTask);
        await ReadPreview();
    });

    private async Task ReadPreview()
    {
        var wanted = (templateId, Values: Fields.Select(x => x.Value()).OfType<TaxSmsValue>().ToArray());
        var value = await api.PreviewTaxSms(companyId, new([.. deadlines.Select(TaxSmsDeadline.Of)], wanted.templateId, wanted.Values));
        // Szablon z innymi zmiennymi: wartości wpisane wcześniej w tym panelu trzeba jeszcze podać.
        if (value.Fields.Any(x => typed.ContainsKey(x.Code) && wanted.Values.All(v => v.Code != x.Code) && new TaxSmsField(x, typed[x.Code], _ => { }).Value() is not null))
            value = await api.PreviewTaxSms(companyId, new([.. deadlines.Select(TaxSmsDeadline.Of)], wanted.templateId, [.. value.Fields.Select(x => new TaxSmsField(x, typed.GetValueOrDefault(x.Code, ""), _ => { }).Value()).OfType<TaxSmsValue>()]));
        Accept(value);
        Status = "";
        Watch();
    }

    public Task OpenOwnerContact() => CanOpenOwner ? OpenOwner!() : Task.CompletedTask;

    public Task Send() => !CanSend ? Task.CompletedTask : run(async () =>
    {
        // Panel mógł być otwarty długo — zaplanowana chwila mogła w tym czasie minąć.
        Replan();
        if (!CanSend) { report(Ready.Select(x => x.PlanProblem).FirstOrDefault(x => x.Length > 0) ?? "Sprawdź treść SMS-ów."); return; }
        var ready = Ready;
        var text = IsNow ? new List<string> { $"Wysłać SMS do: {string.Join(", ", ready.Select(x => $"{x.Recipient} ({x.Phone})"))}?", "Wysłanego SMS-a nie można cofnąć." }
            : [$"Zaplanować SMS do: {string.Join(", ", ready.Select(x => $"{x.Recipient} ({x.Phone}) — {TaxSmsText.Time(x.At!.Value)}"))}?",
                "Program od razu przekaże SMS do SMS-fly, a serwis wyśle go o tej godzinie, także przy wyłączonym komputerze. Po przekazaniu nie da się go odwołać ani zmienić w programie — tylko w koncie SMS-fly. Jeśli kwota podatku się zmieni, SMS i tak poda kwotę z dzisiaj."];
        foreach (var line in ready.Where(x => x.WasSent)) text.Add(line.Latest!.IsPlanned ? $"{line.Recipient} — SMS o tym terminie jest już zaplanowany na {TaxSmsText.Time(line.Latest.ScheduledAt!.Value)}. Dostanie kolejny." : $"{line.Recipient} — o tym terminie wysłano już SMS {TaxSmsText.Time(line.Latest.CreatedAtUtc)}. Dostanie kolejny.");
        if (!await confirm(string.Join(Environment.NewLine + Environment.NewLine, text))) { Status = "Nie wysłano — nic nie zostało zlecone."; return; }
        TaxSmsItem[] result;
        // Pytanie też mogło czekać na odpowiedź.
        Replan();
        if (!CanSend) { report("Zaplanowana godzina minęła, zanim potwierdzono wysyłkę. Wybierz późniejszą."); return; }
        try { result = await api.SendTaxSms(companyId, new(Guid.NewGuid(), [.. ready.Select(x => x.Message())])); }
        catch (Exception error) when (CellWriteQueue.IsUnknownOutcome(error) || error is ApiException { StatusCode: >= 500 })
        {
            preview = null; Lines = []; ChangedAll();
            Status = "Serwer nie odpowiedział — nie wiadomo, czy zlecenie zostało zapisane. Naciśnij „Sprawdź”: panel pokaże SMS-y, które są już wysyłane.";
            report(Status);
            return;
        }
        foreach (var item in result) Lines.FirstOrDefault(x => x.ContactId == item.ContactId)?.Ordered(item);
        ChangedAll();
        Status = IsNow ? $"Zlecono SMS-y: {result.Length}. Wynik pokaże się tutaj i na liście terminów." : $"Zaplanowano SMS-y: {result.Length}. Program przekazuje je teraz do SMS-fly — poczekaj na stan „Zaplanowany”.";
        report(Status);
        await (Refreshed?.Invoke() ?? Task.CompletedTask);
        Watch();
    });

    // Dopóki usługa nie przekazała SMS-a do serwisu (np. nie ma internetu), da się go odwołać tutaj.
    public Task Cancel(TaxSmsLine line) => line.Latest is not { } item || !line.CanCancel ? Task.CompletedTask : run(async () =>
    {
        foreach (var x in await api.CancelTaxSms(companyId, item.Id)) if (x.Id == line.Latest?.Id) line.Set(x);
        ChangedAll();
        await (Refreshed?.Invoke() ?? Task.CompletedTask);
    });

    private void Accept(TaxSmsPreview value)
    {
        // Propozycja z ustawień firmy; to, co użytkownik już zmienił w panelu, zostaje.
        if (!proposed) (proposed, plan, days, time, day) = (true, PlanChoices[1], value.DaysBefore.ToString(System.Globalization.CultureInfo.InvariantCulture), value.SendTime.ToString("HH:mm", System.Globalization.CultureInfo.InvariantCulture), null);
        preview = value;
        refilling = false;
        templateId = value.Templates.Length > 0 ? value.TemplateId : templateId;
        if (!Fields.Select(x => x.Item).SequenceEqual(value.Fields)) Fields = [.. value.Fields.Select(x => new TaxSmsField(x, typed.GetValueOrDefault(x.Code, ""), FieldChanged))];
        var before = Lines.ToDictionary(x => x.ContactId);
        Lines = [.. value.Drafts.Select(x => new TaxSmsLine(x, value.Drafts.Length == 1, value.PartPrice, plainLetters, LineChanged, When))];
        foreach (var line in Lines) if (before.TryGetValue(line.ContactId, out var old)) line.Keep(old);
        ChangedAll();
    }

    private void LineChanged() { Changed(nameof(CanSend)); Changed(nameof(SendLabel)); }

    private bool IsWaiting => Lines.Any(x => x.IsQueued) || extra > 0 && Lines.Any(x => x.IsOnTheWay);

    private void Watch()
    {
        extra = ExtraChecks;
        if (!polling && IsWaiting) Polling = Poll();
    }

    private async Task Poll()
    {
        polling = true;
        try
        {
            await BackgroundPolling.Run(Closed, () => IsWaiting, PollInterval, async () =>
            {
                var states = (await api.TaxSmsStates(companyId, [.. Lines.Where(x => x.IsQueued || x.IsOnTheWay).Select(x => x.Latest!.Id)])).ToDictionary(x => x.Id);
                var changed = false;
                foreach (var line in Lines) if (line.Latest is { } known && states.GetValueOrDefault(known.Id) is { } item) changed |= line.Set(item);
                if (!Lines.Any(x => x.IsQueued)) extra--;
                if (changed) { ChangedAll(); await (Refreshed?.Invoke() ?? Task.CompletedTask); }
            }, report, "wysyłka SMS", SessionLost);
        }
        finally { polling = false; }
    }

    private void Changed([CallerMemberName] string? name = null) => PropertyChanged?.Invoke(this, new(name));
    private void ChangedAll() => Changed(string.Empty);
}

// Własna zmienna szablonu, np. PIT-4: wartość wpisuje operator, program jej nie zna ani nie zgaduje.
public sealed class TaxSmsField(SmsItem item, string value, Action<TaxSmsField> changed) : INotifyPropertyChanged
{
    private string text = value;
    public event PropertyChangedEventHandler? PropertyChanged;
    public SmsItem Item => item;
    public string Code => item.Code;
    public string Label => item.Name;
    public string Hint => item.Type switch { SmsItemTypes.Text => "tekst", SmsItemTypes.Date => "dd.mm.rrrr", _ => "0,00" };
    public string Text
    {
        get => text;
        set { if (value is null || value == text) return; text = value; PropertyChanged?.Invoke(this, new(string.Empty)); changed(this); }
    }
    public string Problem => text.Trim().Length == 0 || Value() is not null ? "" : item.Type == SmsItemTypes.Date ? "Podaj datę, np. 20.12.2026." : "Podaj kwotę, np. 1234,50.";

    // null — nie podano albo nie da się odczytać; w treści zostaje wtedy „[… : brak]”.
    public TaxSmsValue? Value() => text.Trim() is not { Length: > 0 } entered ? null : item.Type switch
    {
        SmsItemTypes.Text => new(Code, Text: entered),
        SmsItemTypes.Date => DateOnly.TryParseExact(entered, ["dd.MM.yyyy", "d.M.yyyy", "yyyy-MM-dd"], System.Globalization.CultureInfo.InvariantCulture, System.Globalization.DateTimeStyles.None, out var date) ? new(Code, Date: date) : null,
        _ => UserNumbers.TryDecimal(UserNumbers.WithoutDigitSpaces(entered), out var amount) && amount is >= 0 and < 1_000_000_000_000m && decimal.Round(amount, 2) == amount ? new(Code, Amount: amount) : null
    };
}

// Wiadomość do jednego właściciela. Własny podatek jest w niej zawsze; o VAT firmy decyduje użytkownik (przy jednym właścicielu jest od razu dodany).
public sealed class TaxSmsLine : INotifyPropertyChanged
{
    private readonly TaxSmsDraft draft;
    private readonly decimal? partPrice;
    private readonly Action changed;
    private string full = "", text = "";
    private readonly Func<DateOnly?, (DateTimeOffset? At, string? Problem)> when;
    private bool selected, includeVat, plain, ordered;

    public TaxSmsLine(TaxSmsDraft draft, bool isOnly, decimal? partPrice, bool plain, Action changed, Func<DateOnly?, (DateTimeOffset? At, string? Problem)> when)
    {
        this.when = when;
        (this.draft, this.partPrice, this.plain, this.changed) = (draft, partPrice, plain, changed);
        includeVat = draft.Vat.Length > 0 && (isOnly || draft.Own.Length == 0);
        Latest = draft.Previous.FirstOrDefault(); // od najnowszego
        // Odbiorca VAT i ponowna wysyłka zawsze wymagają wyboru użytkownika.
        selected = draft.Problem is null && !IsQueued && !WasSent && (isOnly || draft.Own.Length > 0);
        Reset();
    }

    public event PropertyChangedEventHandler? PropertyChanged;
    public int ContactId => draft.ContactId;
    public string Recipient => draft.Recipient;
    public string Phone => draft.Phone ?? "";
    public string Caption => Phone.Length == 0 ? Recipient : $"{Recipient}, {Phone}";
    public string Problem => draft.Problem ?? "";
    public TaxSmsItem? Latest { get; private set; }
    public bool IsQueued => Latest is { } x && SmsStatuses.IsQueued(x.Status);
    public bool IsOnTheWay => Latest?.Status is SmsStatuses.Accepted or SmsStatuses.Sent;
    public bool WasSent => Latest is { } && draft.Previous.Any(x => x.Status != SmsStatuses.NotSent);
    // Po zleceniu treść zostaje do wglądu; następny SMS — po „Sprawdź”.
    public bool CanEdit => draft.Problem is null && !IsQueued && !ordered;
    public bool HasVatChoice => CanEdit && draft.Vat.Length > 0 && draft.Own.Length > 0;
    public bool IsSelected { get => selected; set { if (selected == value) return; selected = value; Changed(); Changed(nameof(ShowsText)); Changed(nameof(Warning)); changed(); } }
    public bool IncludeVat { get => includeVat; set { if (includeVat == value) return; includeVat = value; Reset(); Changed(string.Empty); changed(); } }
    public bool ShowsText => Problem.Length == 0 && (selected || ordered);
    public string Text
    {
        get => text;
        set
        {
            // Pole oddaje to, co przed chwilą pokazało — wtedy pełna treść (z polskimi literami) zostaje.
            if (value == text) return;
            full = value ?? "";
            text = plain ? SmsText.WithoutPolishLetters(full) : full;
            Changed(); Changed(nameof(Info)); Changed(nameof(Warning)); changed();
        }
    }
    public string Info
    {
        get
        {
            var clean = SmsText.Clean(text);
            var size = SmsText.Measure(clean);
            return $"Znaków: {size.Characters}, części SMS: {size.Parts}" + (partPrice is { } price && size.Parts > 0 ? $", koszt około {TaxSmsText.Price(price * size.Parts)}" : "") + (SmsText.Measure(SmsText.WithoutPolishLetters(clean)).Parts is var plain && plain < size.Parts ? $". Bez polskich liter wystarczą części: {plain}." : ".");
        }
    }
    public string State => Latest is not { } x ? "" : ordered || IsQueued ? TaxSmsText.State(x) : $"Poprzedni SMS o tym terminie: {TaxSmsText.State(x)}" + (WasSent ? " Zaznacz odbiorcę, żeby wysłać kolejny." : "");
    public bool IsProblem => Latest?.Status is SmsStatuses.NotSent or SmsStatuses.Undelivered or SmsStatuses.Unknown;
    public bool IsDone => Latest?.Status == SmsStatuses.Delivered;
    public bool IsPlain => State.Length > 0 && !IsProblem && !IsDone;
    public bool IsReady => CanEdit && selected && SmsText.Clean(text).Length is > 0 and <= SmsText.MaxLength && !SmsTemplates.HasGap(text);

    // Ponowne wypełnienie treści nie zmienia wyboru odbiorcy ani VAT.
    public void Keep(TaxSmsLine old)
    {
        if (!CanEdit || !old.CanEdit) return;
        selected = old.selected;
        if (HasVatChoice && includeVat != old.includeVat) { includeVat = old.includeVat; Reset(); }
    }

    // Treść z luką po brakującej wartości nie wyjdzie; pominięta kwota to tylko ostrzeżenie — użytkownik może chcieć jej nie podawać.
    public string Warning
    {
        get
        {
            if (!CanEdit || !ShowsText) return "";
            if (SmsTemplates.HasGap(text)) return "W treści brakuje wartości oznaczonej „brak”. Wpisz ją powyżej albo usuń z treści.";
            var missing = Included.Where(x => x.AmountText is { } amount && !SmsText.Clean(text).Contains(SmsText.Clean(amount), StringComparison.Ordinal)).Select(x => $"{x.Title ?? "Podatek"} {x.AmountText} zł").ToArray();
            return missing.Length == 0 ? "" : $"Treść nie podaje kwoty: {string.Join(", ", missing)}.";
        }
    }
    private TaxSmsDeadline[] Included => includeVat ? [.. draft.Own, .. draft.Vat] : draft.Own;

    private void Reset() { Replan(); full = (includeVat ? draft.VatText : draft.OwnText) ?? ""; text = plain ? SmsText.WithoutPolishLetters(full) : full; }

    public void UsePlain(bool value) { if (ordered) return; plain = value; text = plain ? SmsText.WithoutPolishLetters(full) : full; Changed(nameof(Text)); Changed(nameof(Info)); Changed(nameof(Warning)); changed(); }

    public TaxSmsMessage Message() => new(ContactId, draft.Phone, text, Included, WasSent) { SendAt = At };

    // --- Kiedy wyjdzie ---

    public DateTimeOffset? At { get; private set; } // puste — od razu
    public string PlanProblem { get; private set; } = "";
    public bool ShowsPlanProblem => CanEdit && ShowsText && PlanProblem.Length > 0;
    public string PlanText => !CanEdit || !ShowsText || At is not { } at ? "" : $"Wysłanie: {Weekday(at)} {TaxSmsText.Time(at)}. Najwcześniejszy termin: {Earliest:dd.MM.yyyy}." + (Earliest is { } last && PolishTime.Date(at) > last ? " SMS wyjdzie już po terminie." : "");
    private static string Weekday(DateTimeOffset at) => System.Globalization.CultureInfo.GetCultureInfo("pl-PL").DateTimeFormat.GetDayName(PolishTime.Local(at).DayOfWeek) is var name ? name + "," : "";
    private DateOnly? Earliest => Included.Length == 0 ? null : Included.Min(x => x.Date);
    public bool CanCancel => Latest is { Status: SmsStatuses.Queued };

    public void Replan()
    {
        if (ordered) return;
        (At, var problem) = when(Earliest);
        PlanProblem = problem ?? "";
        Changed(string.Empty);
    }

    public void Ordered(TaxSmsItem item) { ordered = true; Latest = item; Changed(string.Empty); }

    public bool Set(TaxSmsItem item)
    {
        if (Latest is { } x && (x.Status, x.StatusText) == (item.Status, item.StatusText)) return false;
        Latest = item;
        Changed(string.Empty);
        return true;
    }

    private void Changed([CallerMemberName] string? name = null) => PropertyChanged?.Invoke(this, new(name));
}
