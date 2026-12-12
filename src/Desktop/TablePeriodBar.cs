using System.Globalization;
using Avalonia;
using Avalonia.Automation;
using Avalonia.Controls;
using Avalonia.Controls.Primitives;
using Avalonia.Data;
using Avalonia.Layout;
using Vatowiec.Desktop.ViewModels;
using Vatowiec.SharedContracts;

namespace Vatowiec.Desktop;

// ADR-057 krok 5 / ADR-079: wybór okresu nad tabelą w jednej linii — „◀ 11.2026 ▶” i rodzaj daty podziału.
// Zakres zapisany symbolicznie („2026”, „01–03.2026”, „11.2025–02.2026”); kliknięcie okresu otwiera dwa kalendarze
// miesięcy (od – do). ◀/▶ przesuwa miesiąc albo cały zakres o jego długość (uwaga właściciela 2026-12-12).
// DataContext: TablePeriodState. Błędy wczytania listy obsługuje model (MainViewModel.Run).
public sealed class TablePeriodBar : StackPanel
{
    public static readonly StyledProperty<string> AutomationPrefixProperty =
        AvaloniaProperty.Register<TablePeriodBar, string>(nameof(AutomationPrefix), "");

    private readonly Button previous = Arrow("◀", "Poprzedni okres"), next = Arrow("▶", "Następny okres");
    private readonly Button period = new()
    {
        MinWidth = 92,
        Padding = new Thickness(8, 2),
        VerticalAlignment = VerticalAlignment.Center,
        HorizontalContentAlignment = HorizontalAlignment.Center,
        FontWeight = Avalonia.Media.FontWeight.SemiBold
    };
    private readonly ComboBox kind = new() { Width = 170, Margin = new Thickness(8, 0, 0, 0), VerticalAlignment = VerticalAlignment.Center };
    private readonly MonthGrid first = new("Od"), last = new("Do");
    private readonly Button apply = new() { Content = "Zastosuj" }, cancel = new() { Content = "Anuluj" };
    private readonly Button oneMonth = new() { Content = "Jeden miesiąc" }, quarter = new() { Content = "Kwartał" }, year = new() { Content = "Cały rok" };
    private readonly Flyout flyout = new() { Placement = PlacementMode.BottomEdgeAlignedLeft };

    public string AutomationPrefix { get => GetValue(AutomationPrefixProperty); set => SetValue(AutomationPrefixProperty, value); }
    public TablePeriodState? State => DataContext as TablePeriodState;
    // Okienko zakresu (dwa kalendarze miesięcy) — dla testów natywnych.
    public Control RangePicker => (Control)flyout.Content!;

    public TablePeriodBar()
    {
        Orientation = Orientation.Horizontal;
        Spacing = 4;
        Children.Add(previous); Children.Add(period); Children.Add(next); Children.Add(kind);
        period.Bind(ContentControl.ContentProperty, new Binding(nameof(TablePeriodState.ShortLabel)));
        period.Bind(ToolTip.TipProperty, new Binding(nameof(TablePeriodState.Label)) { StringFormat = "{0} — kliknij, aby wybrać zakres miesięcy (od – do)" });
        kind.Bind(IsVisibleProperty, new Binding(nameof(TablePeriodState.HasKindChoice)));
        kind.Bind(ItemsControl.ItemsSourceProperty, new Binding(nameof(TablePeriodState.Kinds)));
        kind.Bind(SelectingItemsControl.SelectedItemProperty, new Binding(nameof(TablePeriodState.Kind)) { Mode = BindingMode.TwoWay });
        ToolTip.SetTip(kind, "Data, według której lista dzieli się na miesiące");

        var calendars = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 16 };
        calendars.Children.Add(first); calendars.Children.Add(last);
        var shortcuts = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 6 };
        shortcuts.Children.Add(oneMonth); shortcuts.Children.Add(quarter); shortcuts.Children.Add(year);
        var actions = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 6, HorizontalAlignment = HorizontalAlignment.Right };
        actions.Children.Add(apply); actions.Children.Add(cancel);
        var content = new StackPanel { Spacing = 10 };
        content.Children.Add(calendars); content.Children.Add(shortcuts); content.Children.Add(actions);
        flyout.Content = content;

        previous.Click += (_, _) => Act(s => s.Previous());
        next.Click += (_, _) => Act(s => s.Next());
        period.Click += (_, _) => Open();
        // Skróty ustawiają oba kalendarze od miesiąca „Od”; zapis — „Zastosuj”.
        oneMonth.Click += (_, _) => last.Selected = first.Selected;
        quarter.Click += (_, _) =>
        {
            var start = first.Selected / 100 * 100 + (first.Selected % 100 - 1) / 3 * 3 + 1;
            first.Selected = start; last.Selected = start + 2;
        };
        year.Click += (_, _) => { first.Selected = first.Selected / 100 * 100 + 1; last.Selected = first.Selected / 100 * 100 + 12; };
        apply.Click += (_, _) => { flyout.Hide(); Act(s => s.SetRange(first.Selected, last.Selected)); };
        cancel.Click += (_, _) => flyout.Hide();
        AutomationProperties.SetName(kind, "Data podziału na miesiące");
        AutomationProperties.SetName(period, "Okres listy");
    }

    private void Open()
    {
        if (State is not { } state) return;
        first.Selected = state.From; last.Selected = state.To;
        flyout.ShowAt(period);
    }

    private void Act(Func<TablePeriodState, Task> action)
    {
        if (State is { } state) UiActions.Run(() => action(state), _ => { });
    }

    protected override void OnPropertyChanged(AvaloniaPropertyChangedEventArgs change)
    {
        base.OnPropertyChanged(change);
        if (change.Property != AutomationPrefixProperty) return;
        var prefix = AutomationPrefix;
        AutomationProperties.SetAutomationId(previous, prefix + "PeriodPrevious");
        AutomationProperties.SetAutomationId(next, prefix + "PeriodNext");
        AutomationProperties.SetAutomationId(period, prefix + "PeriodFrom");
        AutomationProperties.SetAutomationId(kind, prefix + "PeriodKind");
        AutomationProperties.SetAutomationId(apply, prefix + "PeriodApply");
        first.AutomationPrefix = prefix + "PeriodStart"; last.AutomationPrefix = prefix + "PeriodEnd";
    }

    private static Button Arrow(string text, string name)
    {
        var button = new Button { Content = text, Width = 32, Padding = new Thickness(0, 2), VerticalAlignment = VerticalAlignment.Center, HorizontalContentAlignment = HorizontalAlignment.Center };
        AutomationProperties.SetName(button, name);
        return button;
    }
}

// Kalendarz miesięcy jednego końca zakresu: „◀ 2026 ▶” i siatka 12 miesięcy; wybrany miesiąc jest wyróżniony.
public sealed class MonthGrid : StackPanel
{
    private static readonly string[] Names = CultureInfo.GetCultureInfo("pl-PL").DateTimeFormat.AbbreviatedMonthGenitiveNames[..12];
    private readonly TextBlock yearText = new() { FontWeight = Avalonia.Media.FontWeight.SemiBold, VerticalAlignment = VerticalAlignment.Center, MinWidth = 48, TextAlignment = Avalonia.Media.TextAlignment.Center };
    private readonly ToggleButton[] months = new ToggleButton[12];
    private int shownYear, selected;

    public MonthGrid(string title)
    {
        Spacing = 6;
        var header = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 6 };
        var back = new Button { Content = "◀", Width = 28, Padding = new Thickness(0, 2), HorizontalContentAlignment = HorizontalAlignment.Center };
        var forward = new Button { Content = "▶", Width = 28, Padding = new Thickness(0, 2), HorizontalContentAlignment = HorizontalAlignment.Center };
        AutomationProperties.SetName(back, title + ": poprzedni rok"); AutomationProperties.SetName(forward, title + ": następny rok");
        header.Children.Add(new TextBlock { Text = title + ":", VerticalAlignment = VerticalAlignment.Center, Width = 30 });
        header.Children.Add(back); header.Children.Add(yearText); header.Children.Add(forward);
        back.Click += (_, _) => ShowYear(shownYear - 1);
        forward.Click += (_, _) => ShowYear(shownYear + 1);
        var grid = new UniformGrid { Columns = 3 };
        for (var i = 0; i < 12; i++)
        {
            var month = i + 1;
            var button = months[i] = new ToggleButton { Content = Names[i], Width = 64, Margin = new Thickness(2), HorizontalContentAlignment = HorizontalAlignment.Center };
            ToolTip.SetTip(button, CultureInfo.GetCultureInfo("pl-PL").DateTimeFormat.MonthNames[i]);
            button.Click += (_, _) => Selected = shownYear * 100 + month;
            grid.Children.Add(button);
        }
        Children.Add(header); Children.Add(grid);
    }

    public string AutomationPrefix
    {
        set { for (var i = 0; i < 12; i++) AutomationProperties.SetAutomationId(months[i], value + (i + 1).ToString("00", CultureInfo.InvariantCulture)); }
    }

    // Wybrany miesiąc RRRRMM.
    public int Selected
    {
        get => selected;
        set { if (!TablePeriods.ValidMonth(value)) return; selected = value; ShowYear(value / 100); }
    }

    private void ShowYear(int value)
    {
        if (value is < 2000 or > 9999) return;
        shownYear = value;
        yearText.Text = value.ToString(CultureInfo.InvariantCulture);
        for (var i = 0; i < 12; i++) months[i].IsChecked = selected == value * 100 + i + 1;
    }
}
