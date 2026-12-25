using System.ComponentModel;
using System.Globalization;
using Avalonia;
using Avalonia.Automation;
using Avalonia.Controls;
using Avalonia.Layout;
using Vatowiec.Desktop.ViewModels;
using Vatowiec.SharedContracts;

namespace Vatowiec.Desktop;

// ADR-092 §3.4: zakładki miesięcy pod listą — „‹ 2026 ›”, dwanaście miesięcy z liczbą rekordów do uzupełnienia i „Zakres…”
// (kwartał, rok, dowolne miesiące). DataContext: TablePeriodState; przy zakresie podświetlone są wszystkie objęte miesiące.
public sealed class MonthTabs : StackPanel
{
    private static readonly DateTimeFormatInfo Polish = CultureInfo.GetCultureInfo("pl-PL").DateTimeFormat;
    public static readonly StyledProperty<string> AutomationPrefixProperty = AvaloniaProperty.Register<MonthTabs, string>(nameof(AutomationPrefix), "");
    public static readonly StyledProperty<DocumentMonthCount[]?> CountsProperty = AvaloniaProperty.Register<MonthTabs, DocumentMonthCount[]?>(nameof(Counts));
    public string AutomationPrefix { get => GetValue(AutomationPrefixProperty); set => SetValue(AutomationPrefixProperty, value); }
    // Liczby miesięcy pokazanego roku; miesiąc bez liczby — nie wiadomo albo nic do uzupełnienia.
    public DocumentMonthCount[]? Counts { get => GetValue(CountsProperty); set => SetValue(CountsProperty, value); }

    public static readonly StyledProperty<string> CountLabelProperty = AvaloniaProperty.Register<MonthTabs, string>(nameof(CountLabel), "do uzupełnienia");
    public string CountLabel { get => GetValue(CountLabelProperty); set => SetValue(CountLabelProperty, value); }

    // Ekran jednego miesiąca (np. VAT-UE) — bez „Zakres…”.
    public static readonly StyledProperty<bool> SingleMonthProperty = AvaloniaProperty.Register<MonthTabs, bool>(nameof(SingleMonth));
    public bool SingleMonth { get => GetValue(SingleMonthProperty); set => SetValue(SingleMonthProperty, value); }

    private readonly Button previous = Tab("‹", "Poprzedni rok"), next = Tab("›", "Następny rok"), range = Tab("Zakres…", "Zakres miesięcy (od – do)");
    private readonly TextBlock year = new() { VerticalAlignment = VerticalAlignment.Center, FontWeight = Avalonia.Media.FontWeight.Bold, Margin = new Thickness(4, 0) };
    private readonly Button[] months = new Button[12];
    private readonly Border[] badges = new Border[12];
    private readonly TablePeriodPicker picker = new();
    private TablePeriodState? watched;
    public Control RangePicker => picker.Content;
    public IReadOnlyList<Button> Months => months;
    // Liczba na znaczniku miesiąca (null — bez znacznika).
    public string? CountOf(int month) => badges[month - 1] is { IsVisible: true, Child: TextBlock count } ? count.Text : null;

    public MonthTabs()
    {
        Orientation = Orientation.Horizontal;
        Classes.Add("monthTabs");
        Children.Add(previous); Children.Add(year); Children.Add(next);
        for (var i = 0; i < 12; i++)
        {
            var month = i + 1;
            var tab = months[i] = Tab(Polish.AbbreviatedMonthGenitiveNames[i], Polish.MonthNames[i]);
            tab.Classes.Add("month");
            badges[i] = new Border { Child = new TextBlock(), IsVisible = false };
            badges[i].Classes.Add("monthCount");
            tab.Content = new StackPanel { Orientation = Orientation.Horizontal, Children = { new TextBlock { Text = Polish.AbbreviatedMonthGenitiveNames[i] }, badges[i] } };
            tab.Click += (_, _) => Act(s => s.SetRange(s.From / 100 * 100 + month, s.From / 100 * 100 + month));
            Children.Add(tab);
        }
        Children.Add(range);
        previous.Click += (_, _) => Act(s => s.SetRange(s.From - 100, s.To - 100));
        next.Click += (_, _) => Act(s => s.SetRange(s.From + 100, s.To + 100));
        range.Click += (_, _) => { if (DataContext is TablePeriodState state) picker.Open(state, range); };
    }

    private void Act(Func<TablePeriodState, Task> action)
    {
        if (DataContext is TablePeriodState state) UiActions.Run(() => action(state), _ => { });
    }

    protected override void OnDataContextChanged(EventArgs e)
    {
        base.OnDataContextChanged(e);
        Watch(DataContext as TablePeriodState);
    }
    protected override void OnAttachedToVisualTree(VisualTreeAttachmentEventArgs e) { base.OnAttachedToVisualTree(e); Watch(DataContext as TablePeriodState); }
    protected override void OnDetachedFromVisualTree(VisualTreeAttachmentEventArgs e) { base.OnDetachedFromVisualTree(e); Watch(null); }

    private void Watch(TablePeriodState? state)
    {
        if (!ReferenceEquals(state, watched))
        {
            if (watched is not null) watched.PropertyChanged -= PeriodChanged;
            watched = state;
            if (watched is not null) watched.PropertyChanged += PeriodChanged;
        }
        Show();
    }
    private void PeriodChanged(object? sender, PropertyChangedEventArgs e) => Show();

    protected override void OnPropertyChanged(AvaloniaPropertyChangedEventArgs change)
    {
        base.OnPropertyChanged(change);
        if (change.Property == CountsProperty || change.Property == CountLabelProperty) Show();
        if (change.Property == SingleMonthProperty) range.IsVisible = !SingleMonth;
        if (change.Property != AutomationPrefixProperty) return;
        var prefix = AutomationPrefix;
        AutomationProperties.SetAutomationId(previous, prefix + "PeriodPrevious");
        AutomationProperties.SetAutomationId(next, prefix + "PeriodNext");
        AutomationProperties.SetAutomationId(range, prefix + "PeriodFrom");
        for (var i = 0; i < 12; i++) AutomationProperties.SetAutomationId(months[i], $"{prefix}Month{i + 1:00}");
        picker.AutomationPrefix = prefix;
    }

    private void Show()
    {
        if (watched is not { } state) return;
        var shown = state.From / 100;
        year.Text = shown.ToString(CultureInfo.InvariantCulture);
        // Zakres wychodzący poza pokazany rok — pełny zapis na przycisku, żeby zakładki nie wprowadzały w błąd.
        range.Content = state.From == state.To ? "Zakres…" : $"Zakres: {state.ShortLabel}";
        range.Classes.Set("selected", state.From != state.To);
        for (var i = 0; i < 12; i++)
        {
            var month = shown * 100 + i + 1;
            var open = Counts?.FirstOrDefault(x => x.Period == month)?.Incomplete ?? 0;
            var selected = month >= state.From && month <= state.To;
            ((TextBlock)badges[i].Child!).Text = open.ToString(CultureInfo.InvariantCulture);
            badges[i].IsVisible = open > 0;
            months[i].Classes.Set("selected", selected);
            var name = $"{Polish.MonthNames[i]} {shown}" + (open > 0 ? $" — {CountLabel}: {open}" : "");
            ToolTip.SetTip(months[i], name);
            AutomationProperties.SetName(months[i], name + (selected ? ", wybrany" : ""));
        }
    }

    private static Button Tab(string text, string name)
    {
        var button = new Button { Content = text };
        button.Classes.Add("monthTab");
        AutomationProperties.SetName(button, name);
        ToolTip.SetTip(button, name);
        return button;
    }
}
