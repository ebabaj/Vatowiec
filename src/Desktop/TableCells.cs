using System.Globalization;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Data;
using Avalonia.Media;
using Vatowiec.Desktop.ViewModels;
using Vatowiec.SharedContracts;

namespace Vatowiec.Desktop;

// Shared by table headers and rows. Only server-authorized catalog columns reach this presenter.
public sealed class TableCells : StackPanel
{
    public static readonly StyledProperty<object?> ValueProperty = AvaloniaProperty.Register<TableCells, object?>(nameof(Value));
    public static readonly StyledProperty<TableColumn[]?> ColumnsProperty = AvaloniaProperty.Register<TableCells, TableColumn[]?>(nameof(Columns));
    public object? Value { get => GetValue(ValueProperty); set => SetValue(ValueProperty, value); }
    public TableColumn[]? Columns { get => GetValue(ColumnsProperty); set => SetValue(ColumnsProperty, value); }
    public static readonly StyledProperty<TableSort[]?> SortProperty = AvaloniaProperty.Register<TableCells, TableSort[]?>(nameof(Sort));
    // ADR-057: znacznik sortowania w nagłówku (▲/▼, przy kilku poziomach z numerem).
    public TableSort[]? Sort { get => GetValue(SortProperty); set => SetValue(SortProperty, value); }
    public event Action<string, bool>? SortClicked;
    public static readonly StyledProperty<TableFilter[]?> FiltersProperty = AvaloniaProperty.Register<TableCells, TableFilter[]?>(nameof(Filters));
    public TableFilter[]? Filters { get => GetValue(FiltersProperty); set => SetValue(FiltersProperty, value); }
    public bool Filterable { get; set; }
    public event Action<TableColumn, Control>? FilterClicked;
    public event EventHandler<ColumnLayoutEventArgs>? LayoutPreview;
    public event EventHandler<ColumnLayoutEventArgs>? LayoutCommitted;
    public event Action<double?>? InsertionPointChanged;
    public TableCells()
    {
        Orientation = Avalonia.Layout.Orientation.Horizontal;
        Background = Brushes.Transparent;
        _ = new TableHeaderGestures(this, edit => LayoutPreview?.Invoke(this, edit), edit => LayoutCommitted?.Invoke(this, edit), x => InsertionPointChanged?.Invoke(x),
            (column, add) => SortClicked?.Invoke(column, add));
    }
    protected override void OnPropertyChanged(AvaloniaPropertyChangedEventArgs change)
    {
        base.OnPropertyChanged(change);
        if (change.Property != ValueProperty && change.Property != ColumnsProperty && change.Property != SortProperty && change.Property != FiltersProperty) return;
        Children.Clear();
        if (Columns == null) return;
        foreach (var column in Columns)
        {
            var header = Value == null;
            var value = Value is CurrencySelection selection ? selection.Currency : Value;
            var text = header ? column.Label : Format(Cell(value!, column.Id), column);
            // ADR-057: stała wysokość wiersza — tekst do dwóch wierszy, liczby i daty w jednym.
            var oneLine = !header && SingleLine(column);
            var label = new TextBlock
            {
                Text = text,
                TextWrapping = oneLine ? TextWrapping.NoWrap : TextWrapping.Wrap,
                TextTrimming = TextTrimming.CharacterEllipsis,
                MaxLines = oneLine ? 1 : 2,
                TextAlignment = !header && column.DataType is "Decimal" or "Integer" ? TextAlignment.Right : TextAlignment.Left
            };
            label.Classes.Add("tableCell");
            if (header) label.Classes.Add("tableColumnTitle");
            TrimmedTextToolTip.Attach(label);
            var cell = new Border { Width = column.Width ?? TableLayouts.DefaultWidth(column.Id) };
            cell.Classes.Add(header ? "tableHeaderCell" : "tableGridCell");
            if (Value is CurrencySelection check && column == Columns[0])
            {
                var panel = new DockPanel();
                var box = new CheckBox { IsChecked = check.IsChecked, DataContext = check };
                box.Bind(CheckBox.IsCheckedProperty, new Binding(nameof(CurrencySelection.IsChecked)) { Mode = BindingMode.TwoWay });
                DockPanel.SetDock(box, Avalonia.Controls.Dock.Left);
                panel.Children.Add(box); panel.Children.Add(label); cell.Child = panel;
            }
            else if (header)
            {
                // ADR-057: nagłówek — nazwa, znacznik sortowania (▲/▼) i lejek autofiltru po prawej.
                var panel = new DockPanel();
                if (Filterable)
                {
                    var active = Filters?.Any(f => f.Column == column.Id) == true;
                    var funnel = new Button
                    {
                        Content = "",
                        FontFamily = new FontFamily("Segoe Fluent Icons, Segoe MDL2 Assets"),
                        FontSize = 11,
                        Padding = new Thickness(3),
                        Margin = new Thickness(0, 0, 4, 0),
                        MinWidth = 0,
                        MinHeight = 0,
                        VerticalAlignment = Avalonia.Layout.VerticalAlignment.Center,
                        Focusable = false
                    };
                    funnel.Classes.Add("tableFilterButton");
                    if (active) funnel.Classes.Add("active");
                    Avalonia.Automation.AutomationProperties.SetName(funnel, (active ? "Filtr aktywny: " : "Filtruj: ") + column.Label);
                    Avalonia.Automation.AutomationProperties.SetAutomationId(funnel, "Filter" + column.Id);
                    ToolTip.SetTip(funnel, active ? "Filtr aktywny — zmień lub wyczyść" : "Autofiltr");
                    funnel.Click += (_, e) => { FilterClicked?.Invoke(column, funnel); e.Handled = true; };
                    DockPanel.SetDock(funnel, Avalonia.Controls.Dock.Right);
                    panel.Children.Add(funnel);
                }
                if (Array.FindIndex(Sort ?? [], s => s.Column == column.Id) is var level and >= 0)
                {
                    var marker = new TextBlock
                    {
                        Text = (Sort![level].Descending ? "▼" : "▲") + (Sort.Length > 1 ? (level + 1).ToString(CultureInfo.InvariantCulture) : ""),
                        VerticalAlignment = Avalonia.Layout.VerticalAlignment.Center,
                        Margin = new Thickness(0, 0, 4, 0),
                        FontSize = 11
                    };
                    marker.Classes.Add("tableSortMarker");
                    Avalonia.Automation.AutomationProperties.SetName(marker, Sort[level].Descending ? "Sortowanie malejąco" : "Sortowanie rosnąco");
                    DockPanel.SetDock(marker, Avalonia.Controls.Dock.Right);
                    panel.Children.Add(marker);
                }
                panel.Children.Add(label); cell.Child = panel;
            }
            else cell.Child = label;
            Children.Add(cell);
        }
    }
    private static bool SingleLine(TableColumn column) => column.DataType is "Decimal" or "Integer" or "Date" or "DateTime" or "Boolean";
    public static object? Cell(object value, string id)
    {
        if (value is ContractorResponse c && id.StartsWith("Address", StringComparison.Ordinal))
            return c.RegisteredAddress?.GetType().GetProperty(id[7..])?.GetValue(c.RegisteredAddress);
        if (value is RateResponse && id == "Table") id = "TableType";
        return value.GetType().GetProperty(id)?.GetValue(value);
    }
    private static string Format(object? value, TableColumn column) => value switch
    {
        null => "",
        bool active when column.Format == "Activity" => active ? "Aktywny" : "Nieaktywny",
        bool yes => yes ? "Tak" : "Nie",
        DateTimeOffset date => (column.Format?.Contains("UTC", StringComparison.Ordinal) == true ? date.ToUniversalTime() : date.ToLocalTime()).ToString(column.Format, CultureInfo.GetCultureInfo("pl-PL")),
        IFormattable formatted => formatted.ToString(column.Format, CultureInfo.GetCultureInfo("pl-PL")),
        _ => value.ToString() ?? ""
    };
}
