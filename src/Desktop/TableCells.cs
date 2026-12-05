using System.Globalization;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Data;
using Avalonia.Interactivity;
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
    // ADR-057 krok 4: edycja w komórce. Kolumny edytowalne i stany komórek podaje model;
    // zatwierdzenie komórki zgłasza zdarzenie CellCommitted (bąbelkowe) z wierszem, kolumną i tekstem.
    public static readonly StyledProperty<string[]?> EditableColumnsProperty = AvaloniaProperty.Register<TableCells, string[]?>(nameof(EditableColumns));
    public string[]? EditableColumns { get => GetValue(EditableColumnsProperty); set => SetValue(EditableColumnsProperty, value); }
    public static readonly StyledProperty<IReadOnlyDictionary<string, TableCellState>?> CellStatesProperty =
        AvaloniaProperty.Register<TableCells, IReadOnlyDictionary<string, TableCellState>?>(nameof(CellStates));
    public IReadOnlyDictionary<string, TableCellState>? CellStates { get => GetValue(CellStatesProperty); set => SetValue(CellStatesProperty, value); }
    public static readonly RoutedEvent<TableCellEditEventArgs> CellCommittedEvent =
        RoutedEvent.Register<TableCells, TableCellEditEventArgs>(nameof(CellCommitted), RoutingStrategies.Bubble);
    public event EventHandler<TableCellEditEventArgs>? CellCommitted { add => AddHandler(CellCommittedEvent, value); remove => RemoveHandler(CellCommittedEvent, value); }
    public Control? Editor { get; private set; }
    private bool editing;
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
        if (change.Property != ValueProperty && change.Property != ColumnsProperty && change.Property != SortProperty && change.Property != FiltersProperty &&
            change.Property != EditableColumnsProperty && change.Property != CellStatesProperty) return;
        // Stany innych wierszy nie przebudowują tego wiersza (edycja w innej komórce trwa dalej).
        if (change.Property == CellStatesProperty && !RowStatesChanged(change.GetOldValue<IReadOnlyDictionary<string, TableCellState>?>())) return;
        if (editing) return; // po zakończeniu edycji Commit/Cancel przebudowuje wiersz z bieżących danych
        Rebuild();
    }

    private bool RowStatesChanged(IReadOnlyDictionary<string, TableCellState>? old)
    {
        if (Value == null || Columns == null) return false;
        foreach (var column in Columns)
        {
            var key = MainViewModel.CellKey(Value, column.Id);
            TableCellState? before = null, after = null;
            old?.TryGetValue(key, out before); CellStates?.TryGetValue(key, out after);
            if (before != after) return true;
        }
        return false;
    }

    private void Rebuild()
    {
        Children.Clear();
        if (Columns == null) return;
        foreach (var column in Columns)
        {
            var header = Value == null;
            var value = Value is CurrencySelection selection ? selection.Currency : Value;
            TableCellState? state = null;
            if (!header) CellStates?.TryGetValue(MainViewModel.CellKey(value!, column.Id), out state);
            var text = header ? column.Label : state is { Kind: "Saving" or "Error" } ? Format(StateValue(state.Text, column), column) : Format(Cell(value!, column.Id), column);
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
            else if (state is { Kind: "Warning" })
            {
                // Zapisano mimo ostrzeżenia: trójkącik z treścią ostrzeżenia w dymku.
                var panel = new DockPanel();
                var mark = new TextBlock { Text = "⚠", VerticalAlignment = Avalonia.Layout.VerticalAlignment.Center, Margin = new Thickness(0, 0, 4, 0) };
                mark.Classes.Add("tableCellWarning");
                ToolTip.SetTip(mark, state.Message);
                Avalonia.Automation.AutomationProperties.SetAutomationId(mark, "CellWarning" + column.Id);
                DockPanel.SetDock(mark, Avalonia.Controls.Dock.Right);
                panel.Children.Add(mark); panel.Children.Add(label); cell.Child = panel;
            }
            else cell.Child = label;
            if (state is { Kind: "Saving" }) label.Classes.Add("tableCellSaving");
            if (state is { Kind: "Error" })
            {
                // Wartość odrzucona zostaje w komórce; komunikat w dymku ramki.
                cell.Classes.Add("tableCellError");
                ToolTip.SetTip(cell, state.Message);
            }
            if (!header && EditableColumns?.Contains(column.Id, StringComparer.Ordinal) == true)
            {
                cell.Classes.Add("tableCellEditable");
                var editable = column; var editState = state;
                // Drugie naciśnięcie otwiera edytor; obsłużone, by element listy nie odebrał fokusu edytorowi.
                cell.AddHandler(PointerPressedEvent, (_, e) =>
                {
                    if (e.ClickCount % 2 != 0 || !e.GetCurrentPoint(cell).Properties.IsLeftButtonPressed || editing) return;
                    e.Handled = true; BeginEdit(cell, editable, editState);
                });
                // Podwójne kliknięcie edytowalnej komórki nie otwiera szczegółów kontrahenta.
                cell.DoubleTapped += (_, e) => e.Handled = true;
            }
            Children.Add(cell);
        }
    }

    private static object? StateValue(string? text, TableColumn column) => column.DataType == "Boolean" && text is "true" or "false" ? text == "true" : text;

    private void BeginEdit(Border cell, TableColumn column, TableCellState? state)
    {
        if (editing || Value == null) return;
        editing = true;
        var current = state is { Kind: "Saving" or "Error" } ? state.Text : TableFilters.Canonical(Cell(Value, column.Id));
        if (column.DataType == "Boolean")
        {
            var (yes, no) = column.Format == "Activity" ? ("Aktywny", "Nieaktywny") : ("Tak", "Nie");
            var combo = new ComboBox { ItemsSource = new[] { yes, no }, SelectedIndex = current == "false" ? 1 : 0, HorizontalAlignment = Avalonia.Layout.HorizontalAlignment.Stretch };
            Avalonia.Automation.AutomationProperties.SetAutomationId(combo, "CellEditor");
            combo.SelectionChanged += (_, _) => Commit(column, combo.SelectedIndex == 0 ? "true" : "false");
            combo.DropDownClosed += (_, _) => Avalonia.Threading.Dispatcher.UIThread.Post(Cancel);
            combo.KeyDown += (_, e) => { if (e.Key == Avalonia.Input.Key.Escape) { e.Handled = true; Cancel(); } };
            cell.Child = combo; Editor = combo;
            Avalonia.Threading.Dispatcher.UIThread.Post(() => { if (Editor == combo) { combo.Focus(); combo.IsDropDownOpen = true; } });
            return;
        }
        var box = new TextBox { Text = current ?? "", VerticalContentAlignment = Avalonia.Layout.VerticalAlignment.Center };
        box.Classes.Add("tableCellEditor");
        Avalonia.Automation.AutomationProperties.SetAutomationId(box, "CellEditor");
        box.KeyDown += (_, e) =>
        {
            if (e.Key is Avalonia.Input.Key.Enter or Avalonia.Input.Key.Tab or Avalonia.Input.Key.Up or Avalonia.Input.Key.Down) { e.Handled = true; Commit(column, box.Text); }
            else if (e.Key == Avalonia.Input.Key.Escape) { e.Handled = true; Cancel(); }
        };
        box.LostFocus += (_, _) => Commit(column, box.Text);
        cell.Child = box; Editor = box;
        Avalonia.Threading.Dispatcher.UIThread.Post(() => { if (Editor == box) { box.Focus(); box.SelectAll(); } });
    }

    // Zatwierdzenie: model zapisuje komórkę (pomija wartość bez zmian); wiersz z chwili zatwierdzenia.
    public void Commit(TableColumn column, string? text)
    {
        if (!editing) return;
        editing = false; Editor = null;
        var row = Value;
        Rebuild();
        if (row != null) RaiseEvent(new TableCellEditEventArgs(row, column, text));
    }

    public void Cancel()
    {
        if (!editing) return;
        editing = false; Editor = null;
        Rebuild();
    }
    private static bool SingleLine(TableColumn column) => column.DataType is "Decimal" or "Integer" or "Date" or "DateTime" or "Boolean";
    public static object? Cell(object value, string id)
    {
        if (value is ITableRowValues row) return row.Cell(id);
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

public sealed class TableCellEditEventArgs(object row, TableColumn column, string? text) : Avalonia.Interactivity.RoutedEventArgs(TableCells.CellCommittedEvent)
{
    public object Row { get; } = row;
    public TableColumn Column { get; } = column;
    public string? Text { get; } = text;
}

// ADR-057 krok 6: wiersz o kolumnach wyznaczanych w czasie działania (np. słownik z definicji kolumn) —
// wartość komórki podaje sam wiersz zamiast właściwości o nazwie kolumny.
public interface ITableRowValues
{
    object? Cell(string column);
}
