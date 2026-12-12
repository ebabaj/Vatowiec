using System.Collections;
using Avalonia;
using Avalonia.Automation;
using Avalonia.Controls;
using Avalonia.Controls.Templates;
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
    public const double OperationButtonMinHeight = 38;
    // Odstęp między przyciskami i dodatkowy odstęp przed nową grupą operacji (WorkspaceOperation.Gap).
    public const double OperationSpacing = 8;
    public const double OperationGroupGap = 14;
    public const double SectionSpacing = 8;
    public static readonly Thickness OperationColumnLeftMargin = new(OperationColumnGap, 0, 0, 0);
    public static readonly Thickness OperationMargin = new(0, 0, 0, OperationSpacing);
    public static readonly Thickness OperationGapMargin = new(0, OperationGroupGap, 0, OperationSpacing);
    public const double TitleFontSize = 22;
}

// ADR-079: pionowa kolumna operacji — przyciski jednakowej szerokości, dłuższy opis w kilku wierszach,
// „Zamknij” zawsze na końcu (porządek listy ustala model ekranu; kolumna przesuwa „Zamknij” na koniec, gdyby nie był).
public sealed class OperationColumn : ItemsControl
{
    // Wygląd (szablon) zwykłej listy elementów — bez tego kontrolka pochodna nie ma motywu i nic nie rysuje.
    protected override Type StyleKeyOverride => typeof(ItemsControl);

    public OperationColumn()
    {
        Width = WorkScreenMetrics.OperationColumnWidth;
        VerticalAlignment = VerticalAlignment.Top;
        AutomationProperties.SetAutomationId(this, "WorkspaceOperations");
        ItemTemplate = new FuncDataTemplate<WorkspaceOperation>((operation, _) =>
        {
            var text = new TextBlock { TextWrapping = TextWrapping.Wrap, TextAlignment = TextAlignment.Center };
            text.Bind(TextBlock.TextProperty, new Binding(nameof(WorkspaceOperation.Label)));
            var button = new Button
            {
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
            if (operation?.Gap == true) button.Classes.Add("operationGap");
            return button;
        });
    }

    // Kolejność: jak podał model, ale operacja zamknięcia ekranu zawsze ostatnia.
    public static IReadOnlyList<WorkspaceOperation> Ordered(IEnumerable<WorkspaceOperation> operations)
    {
        var list = operations.ToList();
        return [.. list.Where(o => !o.IsClose), .. list.Where(o => o.IsClose)];
    }

    protected override void OnPropertyChanged(AvaloniaPropertyChangedEventArgs change)
    {
        base.OnPropertyChanged(change);
        if (change.Property != ItemsSourceProperty || change.NewValue is not IEnumerable<WorkspaceOperation> source) return;
        var list = source as IReadOnlyList<WorkspaceOperation> ?? source.ToList();
        var misplaced = list.SkipWhile(o => !o.IsClose).Any(o => !o.IsClose);
        if (misplaced) SetCurrentValue(ItemsSourceProperty, Ordered(list));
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

    public string? Title { get => GetValue(TitleProperty); set => SetValue(TitleProperty, value); }
    public object? Toolbar { get => GetValue(ToolbarProperty); set => SetValue(ToolbarProperty, value); }
    public object? Footer { get => GetValue(FooterProperty); set => SetValue(FooterProperty, value); }
    public IEnumerable? Operations { get => GetValue(OperationsProperty); set => SetValue(OperationsProperty, value); }

    protected override void OnPropertyChanged(AvaloniaPropertyChangedEventArgs change)
    {
        base.OnPropertyChanged(change);
        // Pasek i komunikat są logicznymi dziećmi ekranu (jak nagłówek HeaderedContentControl) — dziedziczą DataContext.
        if (change.Property != ToolbarProperty && change.Property != FooterProperty) return;
        if (change.OldValue is ILogical old) LogicalChildren.Remove(old);
        if (change.NewValue is ILogical added && !LogicalChildren.Contains(added)) LogicalChildren.Add(added);
    }
}

// ADR-079: dymek kolumny obowiązkowej w oknie „Kolumny…”.
public static class ColumnHints
{
    public static readonly Avalonia.Data.Converters.IValueConverter Mandatory =
        new Avalonia.Data.Converters.FuncValueConverter<bool, string?>(canHide => canHide ? null : "Kolumna obowiązkowa — zawsze widoczna");
}
