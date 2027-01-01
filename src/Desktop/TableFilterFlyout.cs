using System.Globalization;
using Avalonia;
using Avalonia.Automation;
using Avalonia.Controls;
using Avalonia.Layout;
using Avalonia.Threading;
using Vatowiec.Desktop.ViewModels;
using Vatowiec.SharedContracts;

namespace Vatowiec.Desktop;

// ADR-057 krok 3: autofiltr kolumny jak w arkuszu — lista wartości z liczbą wierszy (liczoną przez
// serwer przy pozostałych filtrach), pole szukania, „(puste)” oraz zakres od–do dla dat i liczb.
public sealed class TableFilterFlyout
{
    private static readonly CultureInfo Polish = CultureInfo.GetCultureInfo("pl-PL");
    private readonly TableColumn column;
    private readonly Func<string?, Task<TableColumnValuesResponse>> load;
    private readonly Func<TableFilter?, Task> apply;
    private readonly HashSet<string?> chosen = [];
    private readonly HashSet<string?> rejected = [];
    private readonly bool allByDefault;
    private readonly StackPanel list = new() { Spacing = 2 };
    private readonly TextBlock info = new() { TextWrapping = Avalonia.Media.TextWrapping.Wrap, Opacity = 0.75 };
    private readonly CheckBox all = new() { Content = "(Zaznacz wszystko)" };
    private readonly TextBox search = new() { PlaceholderText = "Szukaj wartości" };
    private readonly TextBox from = new() { Width = 130 };
    private readonly TextBox to = new() { Width = 130 };
    private readonly DispatcherTimer debounce = new() { Interval = TimeSpan.FromMilliseconds(300) };
    private TableColumnValue[] shown = [];
    private bool more;
    private long generation;

    public Flyout Flyout { get; }
    public StackPanel Content { get; } = new() { Spacing = 8, Width = 320, Margin = new Thickness(4) };
    public IReadOnlyList<CheckBox> ValueBoxes => list.Children.OfType<CheckBox>().ToArray();
    public Task Loading { get; private set; } = Task.CompletedTask;

    public TableFilterFlyout(TableColumn column, TableFilter? current, Func<string?, Task<TableColumnValuesResponse>> load, Func<TableFilter?, Task> apply,
        Action<Exception> report)
    {
        this.column = column; this.load = load; this.apply = apply;
        allByDefault = current?.Values == null && current?.Empty != true;
        if (current?.Values != null) foreach (var value in current.Values) chosen.Add(TableFilters.Normal(column, value));
        if (current?.Empty == true) chosen.Add(null);
        Content.Children.Add(new TextBlock { Text = "Filtr: " + column.Label, FontWeight = Avalonia.Media.FontWeight.SemiBold });
        if (TableFilters.HasRange(column))
        {
            var hint = column.DataType is "Date" or "DateTime" ? "dd.mm.rrrr" : "liczba";
            from.PlaceholderText = "od (" + hint + ")"; to.PlaceholderText = "do (" + hint + ")";
            from.Text = Show(current?.From); to.Text = Show(current?.To);
            AutomationProperties.SetAutomationId(from, "FilterFrom"); AutomationProperties.SetAutomationId(to, "FilterTo");
            var range = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 8 };
            range.Children.Add(from); range.Children.Add(to);
            Content.Children.Add(range);
        }
        if (TableFilters.HasValueList(column))
        {
            AutomationProperties.SetAutomationId(search, "FilterSearch");
            AutomationProperties.SetAutomationId(all, "FilterAll");
            search.TextChanged += (_, _) => { debounce.Stop(); debounce.Start(); };
            debounce.Tick += (_, _) => { debounce.Stop(); Loading = Reload(); };
            all.IsCheckedChanged += (_, _) =>
            {
                if (all.IsChecked == null) return;
                foreach (var box in ValueBoxes) box.IsChecked = all.IsChecked;
            };
            Content.Children.Add(search);
            Content.Children.Add(all);
            Content.Children.Add(new ScrollViewer { Content = list, MaxHeight = 260 });
        }
        Content.Children.Add(info);
        var buttons = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 8, HorizontalAlignment = HorizontalAlignment.Right };
        var ok = new Button { Content = "Filtruj", IsDefault = true };
        var clear = new Button { Content = "Wyczyść filtr" };
        var cancel = new Button { Content = "Anuluj" };
        AutomationProperties.SetAutomationId(ok, "ApplyFilter"); AutomationProperties.SetAutomationId(clear, "ClearFilter");
        ok.Click += (_, _) => UiActions.Run(Apply, report);
        clear.Click += (_, _) => UiActions.Run(() => { Flyout!.Hide(); return apply(null); }, report);
        cancel.Click += (_, _) => Flyout!.Hide();
        buttons.Children.Add(clear); buttons.Children.Add(cancel); buttons.Children.Add(ok);
        Content.Children.Add(buttons);
        Flyout = new Flyout { Content = Content, Placement = PlacementMode.BottomEdgeAlignedLeft };
        Flyout.Closed += (_, _) => debounce.Stop();
        if (TableFilters.HasValueList(column)) Loading = Reload();
    }

    public void ShowAt(Control anchor) => Flyout.ShowAt(anchor);

    public string SearchText { get => search.Text ?? ""; set { search.Text = value; debounce.Stop(); Loading = Reload(); } }

    private async Task Reload()
    {
        var current = ++generation;
        info.Text = "Wczytywanie wartości…";
        try
        {
            var text = search.Text?.Trim();
            var result = await load(string.IsNullOrEmpty(text) ? null : text);
            if (current != generation) return;
            Remember();
            shown = result.Values.Select(v => v with { Value = TableFilters.Normal(column, v.Value) }).Where(v => column.DataType == "Text" || string.IsNullOrEmpty(text) ||
                Label(v.Value).Contains(text, StringComparison.CurrentCultureIgnoreCase)).ToArray();
            more = result.More;
            list.Children.Clear();
            foreach (var value in shown)
            {
                var box = new CheckBox { Content = $"{Label(value.Value)} ({value.Count.ToString("N0", Polish)})", Tag = value.Value };
                box.IsChecked = Checked(value.Value);
                box.IsCheckedChanged += (_, _) => UpdateAll();
                list.Children.Add(box);
            }
            UpdateAll();
            info.Text = shown.Length == 0 ? "Brak wartości." : more ? $"Pokazano pierwsze {TableFilters.ValueListLimit} wartości — zawęź wyszukiwaniem." : "";
        }
        catch (Exception ex) when (current == generation)
        {
            // Stabilizacja 2 (przegląd §2.1 A9): bez surowego tekstu wyjątku (np. angielskiego z HttpClient).
            info.Text = "Nie udało się wczytać wartości: " + ex switch
            {
                Vatowiec.Desktop.Services.ApiException api => api.Message,
                HttpRequestException => "brak połączenia z serwerem.",
                OperationCanceledException or TimeoutException => "serwer nie odpowiedział w oczekiwanym czasie.",
                System.Text.Json.JsonException => "serwer zwrócił nieczytelną odpowiedź.",
                _ => $"nieoczekiwany błąd ({ex.GetType().Name})."
            };
        }
    }

    private bool Checked(string? value) => allByDefault ? !rejected.Contains(value) : chosen.Contains(value);

    // Zapamiętuje zaznaczenia przed wczytaniem innej listy (np. po zmianie wyszukiwania).
    private void Remember()
    {
        foreach (var box in ValueBoxes)
        {
            var value = (string?)box.Tag;
            if (box.IsChecked == true) { chosen.Add(value); rejected.Remove(value); }
            else { chosen.Remove(value); rejected.Add(value); }
        }
    }

    private void UpdateAll()
    {
        var boxes = ValueBoxes;
        var count = boxes.Count(b => b.IsChecked == true);
        all.IsChecked = boxes.Count > 0 && count == boxes.Count ? true : count == 0 ? false : null;
    }

    public async Task Apply()
    {
        string? low = null, high = null;
        if (TableFilters.HasRange(column))
        {
            low = Canonical(from.Text); high = Canonical(to.Text);
            if (low == "" || high == "") { info.Text = "Popraw zakres: " + (column.DataType is "Date" or "DateTime" ? "data dd.mm.rrrr." : "liczba."); return; }
        }
        string[]? values = null; var empty = false;
        if (TableFilters.HasValueList(column))
        {
            var boxes = ValueBoxes;
            var picked = boxes.Where(b => b.IsChecked == true).Select(b => (string?)b.Tag).ToArray();
            var searching = !string.IsNullOrWhiteSpace(search.Text);
            var everything = !searching && picked.Length == boxes.Count;
            if (!everything)
            {
                if (picked.Length == 0) { info.Text = "Zaznacz co najmniej jedną wartość."; return; }
                values = picked.Where(v => v != null).Select(v => v!).ToArray();
                empty = picked.Contains(null);
            }
        }
        var filter = values == null && !empty && low == null && high == null ? null : new TableFilter(column.Id, values, empty, low, high);
        Flyout.Hide();
        await apply(filter);
    }

    private string Label(string? value)
    {
        if (value == null) return "(puste)";
        return column.DataType switch
        {
            "Boolean" when column.Format == "Activity" => value == "true" ? "Aktywny" : "Nieaktywny",
            "Boolean" => value == "true" ? "Tak" : "Nie",
            "Date" or "DateTime" when DateOnly.TryParseExact(value, "yyyy-MM-dd", CultureInfo.InvariantCulture, DateTimeStyles.None, out var date) => date.ToString("dd.MM.yyyy", Polish),
            "Decimal" or "Integer" when decimal.TryParse(value, TableFilters.NumberStyle, CultureInfo.InvariantCulture, out var number) => number.ToString(column.Format, Polish),
            _ => value
        };
    }

    // Zakres: pusty → brak granicy (null), niepoprawny → "" (błąd), poprawny → postać kanoniczna.
    private string? Canonical(string? text)
    {
        text = text?.Trim();
        if (string.IsNullOrEmpty(text)) return null;
        if (column.DataType is "Date" or "DateTime")
            return DateOnly.TryParseExact(text, ["dd.MM.yyyy", "d.M.yyyy", "yyyy-MM-dd"], Polish, DateTimeStyles.None, out var date)
                ? date.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture) : "";
        return UserNumbers.TryDecimal(UserNumbers.WithoutDigitSpaces(text), out var number)
            ? number.ToString(CultureInfo.InvariantCulture) : "";
    }

    private string? Show(string? canonical)
    {
        if (canonical == null) return null;
        if (column.DataType is "Date" or "DateTime" && DateOnly.TryParseExact(canonical, "yyyy-MM-dd", CultureInfo.InvariantCulture, DateTimeStyles.None, out var date))
            return date.ToString("dd.MM.yyyy", Polish);
        return decimal.TryParse(canonical, TableFilters.NumberStyle, CultureInfo.InvariantCulture, out var number) ? number.ToString(Polish) : canonical;
    }
}
