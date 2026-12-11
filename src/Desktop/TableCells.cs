using System.Globalization;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Data;
using Avalonia.Interactivity;
using Avalonia.Media;
using Avalonia.VisualTree;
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
    // ADR-062: komórka kolumny edytowalnej zablokowana w danym wierszu (np. NIP kontrahenta z dokumentami) — model
    // podaje komunikat; próba edycji (F2, pisanie, podwójne kliknięcie) zgłasza CellLocked zamiast otwierać edytor.
    public static readonly StyledProperty<Func<object, string, string?>?> CellLockProperty =
        AvaloniaProperty.Register<TableCells, Func<object, string, string?>?>(nameof(CellLock));
    public Func<object, string, string?>? CellLock { get => GetValue(CellLockProperty); set => SetValue(CellLockProperty, value); }
    // ADR-062: stałe ostrzeżenie zapisanej wartości (np. błędna suma kontrolna NIP) — trójkącik także po ponownym wczytaniu.
    public static readonly StyledProperty<Func<object, string, string?>?> CellWarningProperty =
        AvaloniaProperty.Register<TableCells, Func<object, string, string?>?>(nameof(CellWarning));
    public Func<object, string, string?>? CellWarning { get => GetValue(CellWarningProperty); set => SetValue(CellWarningProperty, value); }
    public static readonly RoutedEvent<TableCellLockedEventArgs> CellLockedEvent =
        RoutedEvent.Register<TableCells, TableCellLockedEventArgs>(nameof(CellLocked), RoutingStrategies.Bubble);
    public event EventHandler<TableCellLockedEventArgs>? CellLocked { add => AddHandler(CellLockedEvent, value); remove => RemoveHandler(CellLockedEvent, value); }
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
        if (change.Property == ConfigurableTable.CurrentColumnProperty) { MarkCurrent(); return; }
        if (change.Property != ValueProperty && change.Property != ColumnsProperty && change.Property != SortProperty && change.Property != FiltersProperty &&
            change.Property != EditableColumnsProperty && change.Property != CellStatesProperty &&
            change.Property != CellLockProperty && change.Property != CellWarningProperty) return;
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

    // ADR-061: aktywna komórka — ramka komórki bieżącej kolumny (styl działa tylko w zaznaczonym wierszu).
    private readonly Dictionary<string, Border> cellsById = new(StringComparer.Ordinal);
    private void MarkCurrent()
    {
        var current = ConfigurableTable.GetCurrentColumn(this);
        foreach (var (id, cell) in cellsById) cell.Classes.Set("currentCell", id == current);
    }

    // Edycja komórki z klawiatury (F2 albo pisanie): tekst początkowy zastępuje wartość, kursor na końcu.
    public bool BeginEdit(string columnId, string? initialText = null)
    {
        if (editing || Value == null || Columns?.FirstOrDefault(c => c.Id == columnId) is not { } column ||
            EditableColumns?.Contains(columnId, StringComparer.Ordinal) != true || !cellsById.TryGetValue(columnId, out var cell)) return false;
        if (CellLock?.Invoke(Value, columnId) is { } locked) { RaiseEvent(new TableCellLockedEventArgs(Value, column, locked)); return true; }
        TableCellState? state = null;
        CellStates?.TryGetValue(MainViewModel.CellKey(Value, columnId), out state);
        BeginEdit(cell, column, state, initialText);
        return true;
    }

    private void Rebuild()
    {
        Children.Clear();
        cellsById.Clear();
        if (Columns == null) return;
        foreach (var column in Columns)
        {
            var header = Value == null;
            var value = Value is CurrencySelection selection ? selection.Currency : Value;
            TableCellState? state = null;
            if (!header) CellStates?.TryGetValue(MainViewModel.CellKey(value!, column.Id), out state);
            var text = header ? column.Label : state is { Kind: "Saving" or "Error" } ? Format(StateValue(state.Text, column), column) : Format(Cell(value!, column.Id), column);
            // ADR-061 (decyzja właściciela 2026-12-05): wiersz i nagłówek w jednej linii; ucięty tekst — dymek.
            var label = new TextBlock
            {
                Text = text,
                TextWrapping = TextWrapping.NoWrap,
                TextTrimming = TextTrimming.CharacterEllipsis,
                MaxLines = 1,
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
                if (Filterable && column.Searchable)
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
            else if ((state is { Kind: "Warning" } ? state.Message : state == null ? CellWarning?.Invoke(value!, column.Id) : null) is { } warning)
            {
                // Zapisano mimo ostrzeżenia (albo zapisana wartość ma stałe ostrzeżenie): trójkącik z treścią w dymku.
                var panel = new DockPanel();
                var mark = new TextBlock { Text = "⚠", VerticalAlignment = Avalonia.Layout.VerticalAlignment.Center, Margin = new Thickness(0, 0, 4, 0) };
                mark.Classes.Add("tableCellWarning");
                ToolTip.SetTip(mark, warning);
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
            if (!header)
            {
                // Kliknięcie komórki ustawia aktywną kolumnę tabeli (wiersz zaznacza lista).
                var clicked = column.Id;
                cell.AddHandler(PointerPressedEvent, (_, _) => this.FindAncestorOfType<ConfigurableTable>()?.SetCurrentValue(ConfigurableTable.CurrentColumnProperty, clicked),
                    RoutingStrategies.Tunnel | RoutingStrategies.Bubble, handledEventsToo: true);
                cellsById[column.Id] = cell;
            }
            var lockMessage = header || EditableColumns?.Contains(column.Id, StringComparer.Ordinal) != true ? null : CellLock?.Invoke(value!, column.Id);
            if (lockMessage != null)
            {
                // Zablokowana: bez edytora, z wyjaśnieniem w dymku i komunikatem przy próbie edycji.
                cell.Classes.Add("tableCellLocked");
                if (state is not { Kind: "Error" }) ToolTip.SetTip(cell, lockMessage);
                var lockedColumn = column; var lockedRow = value!;
                cell.AddHandler(PointerPressedEvent, (_, e) =>
                {
                    if (e.ClickCount % 2 != 0 || !e.GetCurrentPoint(cell).Properties.IsLeftButtonPressed) return;
                    e.Handled = true; RaiseEvent(new TableCellLockedEventArgs(lockedRow, lockedColumn, lockMessage));
                });
                cell.DoubleTapped += (_, e) => e.Handled = true;
            }
            else if (!header && EditableColumns?.Contains(column.Id, StringComparer.Ordinal) == true)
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
        MarkCurrent();
    }

    private static object? StateValue(string? text, TableColumn column) => column.DataType == "Boolean" && text is "true" or "false" ? text == "true" : text;

    private void BeginEdit(Border cell, TableColumn column, TableCellState? state, string? initialText = null)
    {
        if (editing || Value == null) return;
        editing = true;
        this.FindAncestorOfType<ConfigurableTable>()?.SetCurrentValue(ConfigurableTable.CurrentColumnProperty, column.Id);
        var current = state is { Kind: "Saving" or "Error" } ? state.Text : TableFilters.Canonical(Cell(Value, column.Id));
        if (column.DataType == "Boolean")
        {
            var (yes, no) = column.Format == "Activity" ? ("Aktywny", "Nieaktywny") : ("Tak", "Nie");
            var combo = new ComboBox { ItemsSource = new[] { yes, no }, SelectedIndex = current == "false" ? 1 : 0, HorizontalAlignment = Avalonia.Layout.HorizontalAlignment.Stretch };
            Avalonia.Automation.AutomationProperties.SetAutomationId(combo, "CellEditor");
            combo.SelectionChanged += (_, _) => Commit(column, combo.SelectedIndex == 0 ? "true" : "false", Move.Stay);
            combo.DropDownClosed += (_, _) => Avalonia.Threading.Dispatcher.UIThread.Post(() => Cancel(true));
            combo.KeyDown += (_, e) => { if (e.Key == Avalonia.Input.Key.Escape) { e.Handled = true; Cancel(true); } };
            cell.Child = combo; Editor = combo;
            Avalonia.Threading.Dispatcher.UIThread.Post(() => { if (Editor == combo) { combo.Focus(); combo.IsDropDownOpen = true; } });
            return;
        }
        var box = new TextBox { Text = initialText ?? current ?? "", VerticalContentAlignment = Avalonia.Layout.VerticalAlignment.Center };
        box.Classes.Add("tableCellEditor");
        Avalonia.Automation.AutomationProperties.SetAutomationId(box, "CellEditor");
        // Enter zatwierdza i zostaje w komórce, strzałki ↑/↓ — wiersz wyżej/niżej, Tab — następna kolumna, Esc — rezygnacja.
        box.KeyDown += (_, e) =>
        {
            var move = e.Key switch
            {
                Avalonia.Input.Key.Enter => Move.Stay,
                Avalonia.Input.Key.Up => Move.Up,
                Avalonia.Input.Key.Down => Move.Down,
                Avalonia.Input.Key.Tab => e.KeyModifiers.HasFlag(Avalonia.Input.KeyModifiers.Shift) ? Move.Left : Move.Right,
                _ => (Move?)null
            };
            if (move is { } m) { e.Handled = true; Commit(column, box.Text, m); }
            else if (e.Key == Avalonia.Input.Key.Escape) { e.Handled = true; Cancel(true); }
        };
        box.LostFocus += (_, _) => Commit(column, box.Text, null);
        cell.Child = box; Editor = box;
        Avalonia.Threading.Dispatcher.UIThread.Post(() =>
        {
            if (Editor != box) return;
            box.Focus();
            if (initialText is null) box.SelectAll(); else box.CaretIndex = box.Text?.Length ?? 0;
        });
    }

    public enum Move { Stay, Up, Down, Left, Right }

    // Zatwierdzenie: model zapisuje komórkę (pomija wartość bez zmian); wiersz z chwili zatwierdzenia.
    // Po zatwierdzeniu z klawiatury kursor wraca na wiersz (albo sąsiedni) — można iść dalej strzałkami.
    public void Commit(TableColumn column, string? text) => Commit(column, text, null);
    private void Commit(TableColumn column, string? text, Move? move)
    {
        if (!editing) return;
        editing = false; Editor = null;
        var row = Value;
        var table = this.FindAncestorOfType<ConfigurableTable>();
        Rebuild();
        if (row != null) RaiseEvent(new TableCellEditEventArgs(row, column, text));
        if (move is { } m) table?.AfterCellEdit(this, m);
    }

    public void Cancel() => Cancel(false);
    private void Cancel(bool refocus)
    {
        if (!editing) return;
        editing = false; Editor = null;
        var table = this.FindAncestorOfType<ConfigurableTable>();
        Rebuild();
        if (refocus) table?.AfterCellEdit(this, Move.Stay);
    }
    public static object? Cell(object value, string id)
    {
        if (value is ITableRowValues row) return row.Cell(id);
        if (value is ContractorResponse c && id.StartsWith("Address", StringComparison.Ordinal))
            return c.RegisteredAddress?.GetType().GetProperty(id[7..])?.GetValue(c.RegisteredAddress);
        if (value is RateResponse && id == "Table") id = "TableType";
        if (value is ContractorResponse && id == "LegalForm") id = nameof(ContractorResponse.LegalFormName);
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

public sealed class TableCellLockedEventArgs(object row, TableColumn column, string message) : Avalonia.Interactivity.RoutedEventArgs(TableCells.CellLockedEvent)
{
    public object Row { get; } = row;
    public TableColumn Column { get; } = column;
    public string Message { get; } = message;
}

// ADR-057 krok 6: wiersz o kolumnach wyznaczanych w czasie działania (np. słownik z definicji kolumn) —
// wartość komórki podaje sam wiersz zamiast właściwości o nazwie kolumny.
public interface ITableRowValues
{
    object? Cell(string column);
}
