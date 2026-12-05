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
    public event EventHandler<ColumnLayoutEventArgs>? LayoutPreview;
    public event EventHandler<ColumnLayoutEventArgs>? LayoutCommitted;
    public event Action<double?>? InsertionPointChanged;
    public TableCells()
    {
        Orientation = Avalonia.Layout.Orientation.Horizontal;
        Background = Brushes.Transparent;
        _ = new TableHeaderGestures(this, edit => LayoutPreview?.Invoke(this, edit), edit => LayoutCommitted?.Invoke(this, edit), x => InsertionPointChanged?.Invoke(x));
    }
    protected override void OnPropertyChanged(AvaloniaPropertyChangedEventArgs change)
    {
        base.OnPropertyChanged(change);
        if (change.Property != ValueProperty && change.Property != ColumnsProperty) return;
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
