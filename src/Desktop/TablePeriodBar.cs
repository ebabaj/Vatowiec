using Avalonia;
using Avalonia.Automation;
using Avalonia.Controls;
using Avalonia.Controls.Primitives;
using Avalonia.Data;
using Avalonia.Layout;
using Vatowiec.Desktop.ViewModels;

namespace Vatowiec.Desktop;

// ADR-057 krok 5: wybór okresu nad tabelą — „◀ grudzień 2026 ▶”, opcjonalny zakres „do” i data podziału.
// DataContext: TablePeriodState. Błędy wczytania listy obsługuje model (MainViewModel.Run).
public sealed class TablePeriodBar : WrapPanel
{
    public static readonly StyledProperty<string> AutomationPrefixProperty =
        AvaloniaProperty.Register<TablePeriodBar, string>(nameof(AutomationPrefix), "");

    private readonly Button previous = Arrow("◀", "Poprzedni miesiąc"), next = Arrow("▶", "Następny miesiąc");
    private readonly Button previousTo = Arrow("◀", "Poprzedni miesiąc końca zakresu"), nextTo = Arrow("▶", "Następny miesiąc końca zakresu");
    private readonly TextBlock from = Month(), to = Month();
    private readonly CheckBox range = new() { Content = "zakres do", Margin = new Thickness(12, 0, 6, 0), VerticalAlignment = VerticalAlignment.Center };
    private readonly ComboBox kind = new() { Width = 190, Margin = new Thickness(12, 0, 0, 0), VerticalAlignment = VerticalAlignment.Center };
    private readonly StackPanel end = new() { Orientation = Orientation.Horizontal, Spacing = 4 };

    public string AutomationPrefix { get => GetValue(AutomationPrefixProperty); set => SetValue(AutomationPrefixProperty, value); }
    public TablePeriodState? State => DataContext as TablePeriodState;

    public TablePeriodBar()
    {
        var start = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 4 };
        start.Children.Add(previous); start.Children.Add(from); start.Children.Add(next);
        end.Children.Add(previousTo); end.Children.Add(to); end.Children.Add(nextTo);
        Children.Add(start); Children.Add(range); Children.Add(end);
        var by = new TextBlock { Text = "według:", Margin = new Thickness(16, 0, 0, 0), VerticalAlignment = VerticalAlignment.Center, Opacity = 0.75 };
        Children.Add(by);
        Children.Add(kind);
        by.Bind(IsVisibleProperty, new Binding(nameof(TablePeriodState.HasKindChoice)));
        kind.Bind(IsVisibleProperty, new Binding(nameof(TablePeriodState.HasKindChoice)));

        from.Bind(TextBlock.TextProperty, new Binding(nameof(TablePeriodState.FromLabel)));
        to.Bind(TextBlock.TextProperty, new Binding(nameof(TablePeriodState.ToLabel)));
        range.Bind(ToggleButton.IsCheckedProperty, new Binding(nameof(TablePeriodState.IsRange)) { Mode = BindingMode.TwoWay });
        end.Bind(IsVisibleProperty, new Binding(nameof(TablePeriodState.IsRange)));
        kind.Bind(ItemsControl.ItemsSourceProperty, new Binding(nameof(TablePeriodState.Kinds)));
        kind.Bind(SelectingItemsControl.SelectedItemProperty, new Binding(nameof(TablePeriodState.Kind)) { Mode = BindingMode.TwoWay });

        previous.Click += (_, _) => Act(s => s.Previous());
        next.Click += (_, _) => Act(s => s.Next());
        previousTo.Click += (_, _) => Act(s => s.PreviousTo());
        nextTo.Click += (_, _) => Act(s => s.NextTo());
        AutomationProperties.SetName(range, "Zakres miesięcy");
        AutomationProperties.SetName(kind, "Data podziału na miesiące");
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
        AutomationProperties.SetAutomationId(from, prefix + "PeriodFrom");
        AutomationProperties.SetAutomationId(range, prefix + "PeriodRange");
        AutomationProperties.SetAutomationId(previousTo, prefix + "PeriodToPrevious");
        AutomationProperties.SetAutomationId(nextTo, prefix + "PeriodToNext");
        AutomationProperties.SetAutomationId(to, prefix + "PeriodTo");
        AutomationProperties.SetAutomationId(kind, prefix + "PeriodKind");
    }

    private static Button Arrow(string text, string name)
    {
        var button = new Button { Content = text, Width = 32, Padding = new Thickness(0, 2), VerticalAlignment = VerticalAlignment.Center, HorizontalContentAlignment = HorizontalAlignment.Center };
        AutomationProperties.SetName(button, name);
        return button;
    }

    private static TextBlock Month() => new()
    {
        MinWidth = 140,
        TextAlignment = Avalonia.Media.TextAlignment.Center,
        VerticalAlignment = VerticalAlignment.Center,
        FontWeight = Avalonia.Media.FontWeight.SemiBold
    };
}
