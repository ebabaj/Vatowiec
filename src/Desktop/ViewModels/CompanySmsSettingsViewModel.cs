using System.Collections.ObjectModel;
using System.ComponentModel;
using System.Runtime.CompilerServices;
using Vatowiec.Desktop.Services;
using Vatowiec.SharedContracts;

namespace Vatowiec.Desktop.ViewModels;

// Szablon w edycji. Szablon programu (Id 0, IsProgram) jest tylko do wglądu i do powielenia.
public sealed class SmsTemplateRow(SmsTemplate source, bool isProgram) : INotifyPropertyChanged
{
    private string name = source.Name, content = source.Content;
    private bool isDefault = source.IsDefault;
    public event PropertyChangedEventHandler? PropertyChanged;
    public int Id => source.Id;
    public bool IsProgram => isProgram;
    public string Name { get => name; set { name = value ?? ""; Changed(); Changed(nameof(Label)); } }
    public string Content { get => content; set { content = value ?? ""; Changed(); } }
    public bool IsDefault { get => isDefault; set { isDefault = value; Changed(); Changed(nameof(Label)); } }
    public string Label => (Name.Trim() is { Length: > 0 } text ? text : "(bez nazwy)") + (IsDefault ? " — domyślny" : "");
    public SmsTemplate Value() => new(Id, Name.Trim(), Content, IsDefault);
    private void Changed([CallerMemberName] string? property = null) => PropertyChanged?.Invoke(this, new(property));
}

// Należność programu albo własna zmienna: nazwa w SMS-ie i zapis liczby.
public sealed class SmsItemRow(SmsItem source) : INotifyPropertyChanged
{
    public static readonly TextChoice[] TypeChoices = [new(SmsItemTypes.Amount, "kwota"), new(SmsItemTypes.Text, "tekst"), new(SmsItemTypes.Date, "data")];
    public static readonly TextChoice[] ThousandsChoices = [new(" ", "spacja"), new("", "bez odstępu"), new(".", "kropka"), new(",", "przecinek"), new("'", "apostrof")];
    public static readonly TextChoice[] DecimalChoices = [new(",", "przecinek"), new(".", "kropka")];
    public static readonly TextChoice[] PlacesChoices = [new("2", "2"), new("1", "1"), new("0", "bez groszy")];

    private string name = source.Name;
    private TextChoice type = Find(TypeChoices, source.Type), thousands = Find(ThousandsChoices, source.Thousands), separator = Find(DecimalChoices, source.DecimalSeparator),
        places = Find(PlacesChoices, source.Decimals.ToString(System.Globalization.CultureInfo.InvariantCulture));

    private static TextChoice Find(TextChoice[] choices, string? code) => choices.FirstOrDefault(x => x.Code == code) ?? choices[0];

    public event PropertyChangedEventHandler? PropertyChanged;
    public string Code => source.Code;
    public bool IsOwn => !SmsItems.IsBuiltIn(source.Code);
    public string Original => IsOwn ? "" : SmsItems.BuiltIn.Single(x => x.Code == Code).Name;
    public string Name { get => name; set { name = value ?? ""; Changed(); } }
    public TextChoice Type { get => type; set { if (value is null) return; type = value; Changed(string.Empty); } }
    public TextChoice Thousands { get => thousands; set { if (value is null) return; thousands = value; Changed(string.Empty); } }
    public TextChoice Separator { get => separator; set { if (value is null) return; separator = value; Changed(string.Empty); } }
    public TextChoice Places { get => places; set { if (value is null) return; places = value; Changed(string.Empty); } }
    public bool IsAmount => type.Code == SmsItemTypes.Amount;
    public string Sample => !IsAmount ? "" : SmsItems.Problem(Value() with { Name = "x" }) is null ? $"{SmsItems.Amount(Value(), 1234m)} zł" : "ten sam znak dwa razy";

    public SmsItem Value() => source with { Name = Name.Trim(), Type = type.Code!, Thousands = thousands.Code!, Decimals = int.Parse(places.Code!, System.Globalization.CultureInfo.InvariantCulture), DecimalSeparator = separator.Code! };

    // Co wstawić do szablonu.
    public string Snippet => !IsOwn ? $"{{% if {Code} %}}{{{{ {Code}.nazwa }}}} {{{{ {Code}.kwota }}}} zł do {{{{ {Code}.termin }}}}{{% endif %}}" : IsAmount ? $"{Name.Trim()} {{{{ {Code} }}}} zł" : $"{{{{ {Code} }}}}";

    private void Changed([CallerMemberName] string? property = null) => PropertyChanged?.Invoke(this, new(property));
}

public sealed record SmsSnippet(string Label, string Text);

// ADR-105 §4 i §10: Ustawienia firmy → SMS — włącznik (domyślnie wyłączony), nadawca, szablony treści, nazwy i zapis należności, własne zmienne.
// Wszystko zapisuje jeden przycisk; szablony wypełnia i sprawdza serwer.
public sealed class CompanySmsSettingsViewModel(IVatowiecApiClient api, Guid companyId, ScreenHost host, Func<bool> isOpen, Func<bool> hasIntegrationsRight, Action<Guid> ensureCompany) : INotifyPropertyChanged
{
    private SmsCompanyResponse? settings;
    private bool isEnabled;
    private string senderName = "", newVariable = "", sample = "";
    private bool sampleFailed;
    private TextChoice dateFormat = DateChoices[0];
    private SmsTemplateRow? current;

    public static readonly TextChoice[] DateChoices = [.. SmsDates.All.Select(x => new TextChoice(x, SmsDates.Format(new(2026, 12, 7), x)))];

    public event PropertyChangedEventHandler? PropertyChanged;
    public bool CanManage => isOpen() && !host.IsBusy() && settings != null && hasIntegrationsRight();
    // ADR-110: niezapisane zmiany; stan na liście działów.
    private SettingsSnapshot? saved;
    public bool IsDirty => saved?.IsDirty == true;
    public bool? IsSwitchedOn => settings?.IsEnabled;
    private string?[] Values() => [isEnabled.ToString(), senderName, dateFormat.Code, daysBefore, sendTime, .. Items.Select(x => x.Value().ToString()), .. Templates.Where(x => !x.IsProgram).Select(x => x.Value().ToString())];
    public void Discard()
    {
        if (settings is { } value) Accept(value);
        NewVariable = "";
    }
    public bool IsEnabled { get => isEnabled; set { isEnabled = value; Changed(); } }
    public string SenderName { get => senderName; set { senderName = value ?? ""; Changed(); } }
    public string Status => settings is not { } s ? "Stan niepobrany"
        : (s.IsEnabled ? "Wysyłka SMS-ów jest włączona." : "Wysyłka SMS-ów jest wyłączona.") +
            (!s.InstallationReady ? " Administrator musi jeszcze podać klucz SMS-fly w Ustawieniach instalacji → SMS-fly." : "") +
            (Sender is { } name ? $" Nadawca: {name}." : " Nie ustalono nazwy nadawcy.");
    private string? Sender => settings?.SenderName ?? settings?.DefaultSender;
    public string SenderWarning => SmsSender.Warning(Sender) ?? "";

    // §11: propozycja przy planowaniu; w panelu wysyłki można ją zmienić.
    private string daysBefore = "", sendTime = "";
    public string DaysBefore { get => daysBefore; set { daysBefore = value ?? ""; Changed(); } }
    public string SendTime { get => sendTime; set { sendTime = value ?? ""; Changed(); } }
    public TextChoice DateFormat { get => dateFormat; set { if (value is null) return; dateFormat = value; Changed(); } }
    public ObservableCollection<SmsItemRow> Items { get; } = [];
    public ObservableCollection<SmsTemplateRow> Templates { get; } = [];
    public string NewVariable { get => newVariable; set { newVariable = value ?? ""; Changed(); } }

    public SmsTemplateRow? Current
    {
        get => current;
        // Lista czyści wybór, gdy podmienia się jej wiersze — wtedy zostaje bieżący.
        set { if (value is null && Templates.Count > 0) { Changed(); return; } current = value; SetSample("", false); Changed(string.Empty); }
    }
    public bool CanEditTemplate => CanManage && current is { IsProgram: false };
    public bool IsDefault
    {
        get => current?.IsDefault == true;
        set
        {
            if (current is null || value == current.IsDefault) return;
            // Zawsze jest dokładnie jeden domyślny; po odznaczeniu własnego wraca szablon programu.
            var wanted = value ? current : Templates.First(x => x.IsProgram);
            foreach (var x in Templates) x.IsDefault = ReferenceEquals(x, wanted);
            Changed();
        }
    }
    public string Sample => sample;
    public bool IsSampleText => sample.Length > 0 && !sampleFailed;
    public bool IsSampleProblem => sample.Length > 0 && sampleFailed;
    public string SampleInfo => IsSampleText && SmsText.Measure(sample) is var size ? $"Przykładowe kwoty. Znaków: {size.Characters}, części SMS: {size.Parts}." : "";
    public SmsSnippet[] Snippets => [new("firma", "{{ firma }}"), new("właściciel", "{{ wlasciciel }}"), new("okres", "{{ okres }}"), new("najbliższy termin", "{{ termin }}"),
        new("lista należności", "{% for n in naleznosci %}{{ n.nazwa }} za {{ n.okres }}: {{ n.kwota }} zł do {{ n.termin }}{% unless forloop.last %}, {% endunless %}{% endfor %}"),
        .. Items.Select(x => new SmsSnippet(x.Name.Trim().Length > 0 ? x.Name.Trim() : x.Code, x.Snippet))];

    public async Task Load()
    {
        settings = null; saved?.Forget();
        try { Accept(await api.SmsCompany(companyId)); }
        catch (NotSupportedException) { }
    }

    private void Accept(SmsCompanyResponse value)
    {
        ensureCompany(value.CompanyId);
        settings = value;
        (IsEnabled, SenderName) = (value.IsEnabled, value.SenderName ?? "");
        dateFormat = DateChoices.FirstOrDefault(x => x.Code == value.DateFormat) ?? DateChoices[0];
        (daysBefore, sendTime) = (value.DaysBefore.ToString(System.Globalization.CultureInfo.InvariantCulture), value.SendTime.ToString("HH:mm", System.Globalization.CultureInfo.InvariantCulture));
        Items.Clear();
        foreach (var x in value.Items) Items.Add(Watch(new SmsItemRow(x)));
        var chosen = current?.Name;
        Templates.Clear(); current = null;
        Templates.Add(new(new(0, SmsTemplates.ProgramName, SmsTemplates.Program, !value.Templates.Any(x => x.IsDefault)), true));
        foreach (var x in value.Templates) Templates.Add(Watch(new SmsTemplateRow(x, false)));
        Current = Templates.FirstOrDefault(x => x.Name == chosen) ?? Templates.First(x => x.IsDefault);
        (saved ??= new(Values)).Accept();
        Changed(nameof(IsDirty));
    }

    private T Watch<T>(T row) where T : INotifyPropertyChanged { row.PropertyChanged += (_, _) => Changed(nameof(IsDirty)); return row; }

    public Task Save() => !CanManage ? Task.CompletedTask : host.Run(async () =>
    {
        var sender = SenderName.Trim();
        if (sender.Length > 0 && !SmsSender.IsValid(sender)) throw new ArgumentException(SmsSender.Rule);
        if (Items.Select(x => SmsItems.Problem(x.Value())).FirstOrDefault(x => x is not null) is { } problem) throw new ArgumentException(problem);
        if (!int.TryParse(DaysBefore.Trim(), System.Globalization.NumberStyles.None, System.Globalization.CultureInfo.InvariantCulture, out var days) || days > SmsSchedule.MaxDays) throw new ArgumentException($"Podaj liczbę dni roboczych przed terminem: od 0 do {SmsSchedule.MaxDays}.");
        if (TaxSmsViewModel.ReadTime(SendTime) is not { } time) throw new ArgumentException("Podaj godzinę wysyłania SMS-ów, np. 09:00.");
        Accept(await api.SaveSmsCompany(companyId, new(IsEnabled, sender.Length == 0 ? null : sender, settings!.RowVersion)
        {
            DateFormat = dateFormat.Code,
            DaysBefore = days,
            SendTime = time,
            Items = [.. Items.Select(x => x.Value())],
            Templates = [.. Templates.Where(x => !x.IsProgram).Select(x => x.Value())]
        }));
        host.Report(settings!.IsEnabled ? "Zapisano ustawienia SMS. SMS-y z tej firmy są włączone — wysyła je użytkownik z prawem „Wysyłka SMS” na ekranie RAPORTY → Terminy podatkowe." : "Zapisano ustawienia SMS. SMS-y w tej firmie są wyłączone.");
    });

    // --- Szablony ---

    // Nowy szablon zaczyna od treści zaznaczonego, żeby nie pisać go od zera.
    public void AddTemplate()
    {
        if (!CanManage) return;
        var names = Templates.Select(x => x.Name.Trim()).ToHashSet(StringComparer.CurrentCultureIgnoreCase);
        var number = 1;
        while (names.Contains($"Szablon {number}")) number++;
        var row = new SmsTemplateRow(new(0, $"Szablon {number}", current?.Content ?? SmsTemplates.Program), false);
        Watch(row);
        Templates.Add(row);
        Current = row;
    }

    public void RemoveTemplate()
    {
        if (!CanEditTemplate) return;
        var row = current!;
        IsDefault = false;
        Templates.Remove(row);
        Current = Templates.First(x => x.IsDefault);
    }

    public Task ShowSample() => !CanManage || current is not { } row ? Task.CompletedTask : host.Run(async () =>
    {
        var result = await api.TestSmsTemplate(companyId, new(row.Content, [.. Items.Select(x => x.Value())], dateFormat.Code));
        if (ReferenceEquals(row, current)) SetSample(result.Problem ?? result.Text ?? "", result.Problem is not null);
    });

    private void SetSample(string text, bool failed)
    {
        (sample, sampleFailed) = (text, failed);
        foreach (var x in new[] { nameof(Sample), nameof(IsSampleText), nameof(IsSampleProblem), nameof(SampleInfo) }) Changed(x);
    }

    // --- Własne zmienne ---

    public void AddVariable()
    {
        if (!CanManage || NewVariable.Trim() is not { Length: > 0 } name) return;
        if (name.Length > SmsItems.MaxName || Items.Any(x => string.Equals(x.Name.Trim(), name, StringComparison.CurrentCultureIgnoreCase))) { host.Report($"Zmienna „{name}” już jest albo ma za długą nazwę."); return; }
        Items.Add(Watch(new SmsItemRow(new(SmsItems.NewCode(name, Items.Select(x => x.Code)), name))));
        NewVariable = "";
        Changed(nameof(IsDirty));
        Changed(nameof(Snippets));
    }

    public void RemoveVariable(SmsItemRow row)
    {
        if (!CanManage || !row.IsOwn) return;
        Items.Remove(row);
        Changed(nameof(IsDirty));
        Changed(nameof(Snippets));
    }

    private void Changed([CallerMemberName] string? name = null) => PropertyChanged?.Invoke(this, new(name));
    internal void Refresh() => Changed(string.Empty);
}
