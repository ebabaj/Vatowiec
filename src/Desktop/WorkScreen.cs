using System.Collections;
using Avalonia;
using Avalonia.Automation;
using Avalonia.Controls;
using Avalonia.Data;
using Avalonia.Layout;
using Avalonia.LogicalTree;
using Avalonia.Media;
using Vatowiec.Desktop.ViewModels;

namespace Vatowiec.Desktop;

// ADR-079: wymiary kolumny operacji i odstępy szablonu ekranu — jedno miejsce dla wszystkich ekranów i formularzy.
public static class WorkScreenMetrics
{
    // Szerokość kolumny operacji po prawej (przyciski mają tę samą szerokość — całą kolumnę).
    public const double OperationColumnWidth = 180;
    // Odstęp między obszarem roboczym a kolumną operacji.
    public const double OperationColumnGap = 14;
    public const double OperationButtonMinHeight = 36;
    // Odstęp między przyciskami i dodatkowy odstęp przed nową grupą operacji (WorkspaceOperation.Gap).
    public const double OperationSpacing = 8;
    public const double OperationGroupGap = 14;
    public const double SectionSpacing = 8;
    public static readonly Thickness OperationColumnLeftMargin = new(OperationColumnGap, 0, 0, 0);
    public static readonly Thickness OperationMargin = new(0, 0, 0, OperationSpacing);
    public static readonly Thickness OperationGapMargin = new(0, OperationGroupGap, 0, OperationSpacing);
    public const double TitleFontSize = 23;
    // ADR-092 §3.2: lista i szczegóły — uchwyt granicy i najmniejsza wysokość każdej części.
    public const double DetailsSplitterHeight = 12;
    public const double DetailsMinHeight = 110;
    // ADR-092 §3.1: menu po lewej — przypięte (albo wysunięte) i pasek po odpięciu.
    public const double MenuWidth = 216;
    public const double MenuRailWidth = 34;
    // ADR-092 §3.6: odstęp treści ekranu od krawędzi okna; pasek miesięcy sięga krawędzi, więc go znosi.
    public static readonly Thickness ScreenMargin = new(16, 10, 16, 12);
    public static readonly Thickness StripMargin = new(-16, 10, -16, -12);
}

// ADR-079: pionowa kolumna operacji — przyciski jednakowej szerokości, dłuższy opis w kilku wierszach,
// „Zamknij” zawsze na końcu (porządek listy ustala model ekranu; kolumna przesuwa „Zamknij” na koniec, gdyby nie był).
// Model podaje nową listę operacji przy każdej zmianie stanu ekranu (dostępność, podpowiedzi). Przy tym samym zestawie
// operacji kolumna zachowuje swoje przyciski i podmienia tylko ich dane — gdyby przyciski powstawały od nowa, kliknięcie,
// w którego trakcie zmienił się stan ekranu (wciśnięcie przycisku zabiera fokus tabeli), ginęłoby między dwoma przyciskami.
public sealed class OperationColumn : ItemsControl
{
    public static readonly StyledProperty<IEnumerable?> OperationsProperty = AvaloniaProperty.Register<OperationColumn, IEnumerable?>(nameof(Operations));
    public IEnumerable? Operations { get => GetValue(OperationsProperty); set => SetValue(OperationsProperty, value); }
    private readonly Avalonia.Collections.AvaloniaList<Button> buttons = [];

    // Wygląd (szablon) zwykłej listy elementów — bez tego kontrolka pochodna nie ma motywu i nic nie rysuje.
    protected override Type StyleKeyOverride => typeof(ItemsControl);

    public OperationColumn()
    {
        Width = WorkScreenMetrics.OperationColumnWidth;
        VerticalAlignment = VerticalAlignment.Top;
        AutomationProperties.SetAutomationId(this, "WorkspaceOperations");
        ItemsSource = buttons;
    }

    // Kolejność: jak podał model, ale operacja zamknięcia ekranu zawsze ostatnia.
    public static IReadOnlyList<WorkspaceOperation> Ordered(IEnumerable<WorkspaceOperation> operations)
    {
        var list = operations.ToList();
        return [.. list.Where(o => !o.IsClose), .. list.Where(o => o.IsClose)];
    }

    // Kolumna ukrytego ekranu (np. lista kontrahentów pod otwartą kartą) nie trzyma przycisków cudzych operacji —
    // lista czeka do chwili, gdy kolumna znów jest widoczna (wtedy układ ją mierzy).
    private IReadOnlyList<WorkspaceOperation>? pending;

    protected override void OnPropertyChanged(AvaloniaPropertyChangedEventArgs change)
    {
        base.OnPropertyChanged(change);
        if (change.Property != OperationsProperty) return;
        pending = Ordered(change.NewValue is IEnumerable source ? source.OfType<WorkspaceOperation>() : []);
        if (IsEffectivelyVisible) Show();
        else { buttons.Clear(); InvalidateMeasure(); }
    }

    protected override Size MeasureOverride(Size availableSize)
    {
        Show();
        return base.MeasureOverride(availableSize);
    }

    private void Show()
    {
        if (pending is not { } operations) return;
        pending = null;
        var same = buttons.Count == operations.Count && buttons.Select((b, i) => b.DataContext is WorkspaceOperation shown &&
            shown.AutomationId == operations[i].AutomationId && shown.Gap == operations[i].Gap).All(x => x);
        if (same)
        {
            for (var i = 0; i < operations.Count; i++) buttons[i].DataContext = operations[i];
            return;
        }
        buttons.Clear();
        // Pierwsza operacja ekranu (np. „Nowy dokument”, „Zapisz”) jest główna — wypełniona akcentem.
        for (var i = 0; i < operations.Count; i++) buttons.Add(Create(operations[i], i == 0 && !operations[i].IsClose));
    }

    private static Button Create(WorkspaceOperation operation, bool primary)
    {
        var text = new TextBlock { TextWrapping = TextWrapping.Wrap, TextAlignment = TextAlignment.Center };
        text.Bind(TextBlock.TextProperty, new Binding(nameof(WorkspaceOperation.Label)));
        var button = new Button
        {
            DataContext = operation,
            Content = text,
            HorizontalAlignment = HorizontalAlignment.Stretch,
            HorizontalContentAlignment = HorizontalAlignment.Center,
            VerticalContentAlignment = VerticalAlignment.Center,
            MinHeight = WorkScreenMetrics.OperationButtonMinHeight,
            Padding = new Thickness(10, 8)
        };
        ToolTip.SetShowOnDisabled(button, true);
        button.Classes.Add("operation");
        button.Bind(Button.CommandProperty, new Binding(nameof(WorkspaceOperation.Command)));
        button.Bind(AutomationProperties.AutomationIdProperty, new Binding(nameof(WorkspaceOperation.AutomationId)));
        button.Bind(AutomationProperties.NameProperty, new Binding(nameof(WorkspaceOperation.Label)));
        button.Bind(ToolTip.TipProperty, new Binding(nameof(WorkspaceOperation.Hint)));
        if (primary) button.Classes.Add("primary");
        if (operation.Gap) button.Classes.Add("operationGap");
        return button;
    }
}

// ADR-079: wspólny szablon ekranu roboczego — tytuł, opcjonalny pasek wyszukiwania i filtrów, obszar roboczy (Content),
// opcjonalny komunikat pod nim (Footer) i pionowa kolumna operacji po prawej. Globalny pasek stanu jest w oknie.
public sealed class WorkScreen : ContentControl
{
    public static readonly StyledProperty<string?> TitleProperty = AvaloniaProperty.Register<WorkScreen, string?>(nameof(Title));
    public static readonly StyledProperty<object?> ToolbarProperty = AvaloniaProperty.Register<WorkScreen, object?>(nameof(Toolbar));
    public static readonly StyledProperty<object?> FooterProperty = AvaloniaProperty.Register<WorkScreen, object?>(nameof(Footer));
    public static readonly StyledProperty<IEnumerable?> OperationsProperty = AvaloniaProperty.Register<WorkScreen, IEnumerable?>(nameof(Operations));

    // ADR-092 §3.4: pasek na dole ekranu na całą szerokość okna (miesiące).
    public static readonly StyledProperty<object?> StripProperty = AvaloniaProperty.Register<WorkScreen, object?>(nameof(Strip));

    public string? Title { get => GetValue(TitleProperty); set => SetValue(TitleProperty, value); }
    public object? Toolbar { get => GetValue(ToolbarProperty); set => SetValue(ToolbarProperty, value); }
    public object? Footer { get => GetValue(FooterProperty); set => SetValue(FooterProperty, value); }
    public IEnumerable? Operations { get => GetValue(OperationsProperty); set => SetValue(OperationsProperty, value); }
    public object? Strip { get => GetValue(StripProperty); set => SetValue(StripProperty, value); }

    protected override void OnPropertyChanged(AvaloniaPropertyChangedEventArgs change)
    {
        base.OnPropertyChanged(change);
        // Pasek i komunikat są logicznymi dziećmi ekranu (jak nagłówek HeaderedContentControl) — dziedziczą DataContext.
        if (change.Property != ToolbarProperty && change.Property != FooterProperty && change.Property != StripProperty) return;
        if (change.Property == ToolbarProperty && change.NewValue is Control toolbar) toolbar.Classes.Add("screenToolbar");
        if (change.OldValue is ILogical old) LogicalChildren.Remove(old);
        if (change.NewValue is ILogical added && !LogicalChildren.Contains(added)) LogicalChildren.Add(added);
    }
}
