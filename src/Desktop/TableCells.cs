using System.Globalization;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Data;
using Avalonia.Controls.Primitives;
using Avalonia.Input;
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
    private bool filterable;
    // Lejki autofiltru w nagłówku (ADR-079 §9: można je wyłączyć z menu nagłówka).
    public bool Filterable { get => filterable; set { if (filterable == value) return; filterable = value; if (!editing) BuildLater(); } }
    public event Action<TableColumn, Control>? FilterClicked;
    // ADR-079 §18: nagłówek sortuje dwuklikiem zamiast pojedynczym kliknięciem (wybór użytkownika, podaje go tabela).
    public bool SortsOnDoubleClick { get; set; }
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
    // ADR-092 §4.1: wartość do uzupełnienia (np. dokument bez kategorii VAT) — żółte tło i dymek z objaśnieniem.
    public static readonly StyledProperty<Func<object, string, string?>?> CellMissingProperty =
        AvaloniaProperty.Register<TableCells, Func<object, string, string?>?>(nameof(CellMissing));
    public Func<object, string, string?>? CellMissing { get => GetValue(CellMissingProperty); set => SetValue(CellMissingProperty, value); }
    // ADR-092 §11.17: wartość będąca odsyłaczem (np. „W księdze: Tak”) — model podaje opis do dymka, kliknięcie tekstu zgłasza CellLinkOpened.
    public static readonly StyledProperty<Func<object, string, string?>?> CellLinkProperty =
        AvaloniaProperty.Register<TableCells, Func<object, string, string?>?>(nameof(CellLink));
    public Func<object, string, string?>? CellLink { get => GetValue(CellLinkProperty); set => SetValue(CellLinkProperty, value); }
    public static readonly RoutedEvent<TableCellLinkEventArgs> CellLinkOpenedEvent =
        RoutedEvent.Register<TableCells, TableCellLinkEventArgs>("CellLinkOpened", RoutingStrategies.Bubble);
    public static readonly RoutedEvent<TableCellLockedEventArgs> CellLockedEvent =
        RoutedEvent.Register<TableCells, TableCellLockedEventArgs>(nameof(CellLocked), RoutingStrategies.Bubble);
    public event EventHandler<TableCellLockedEventArgs>? CellLocked { add => AddHandler(CellLockedEvent, value); remove => RemoveHandler(CellLockedEvent, value); }
    // ADR-079: rodzaj edytora komórki (słownik, wyszukiwanie odwołania…) — null: według typu kolumny.
    public static readonly StyledProperty<Func<object, TableColumn, CellEditorSpec?>?> CellEditorProperty =
        AvaloniaProperty.Register<TableCells, Func<object, TableColumn, CellEditorSpec?>?>(nameof(CellEditor));
    public Func<object, TableColumn, CellEditorSpec?>? CellEditor { get => GetValue(CellEditorProperty); set => SetValue(CellEditorProperty, value); }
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
        if (change.Property == ValueProperty) Watch(Value);
        if (change.Property != ValueProperty && change.Property != ColumnsProperty && change.Property != SortProperty && change.Property != FiltersProperty &&
            change.Property != EditableColumnsProperty && change.Property != CellStatesProperty &&
            change.Property != CellLockProperty && change.Property != CellWarningProperty && change.Property != CellMissingProperty && change.Property != CellLinkProperty) return;
        // Ogólne odświeżenie ekranu podaje nową tablicę tych samych kolumn — bez zmiany treści nie ma czego budować od nowa.
        if (change.Property == ColumnsProperty && SameItems(change.GetOldValue<TableColumn[]?>(), Columns)) return;
        if (change.Property == EditableColumnsProperty && SameItems(change.GetOldValue<string[]?>(), EditableColumns)) return;
        // Stany innych wierszy nie przebudowują tego wiersza (edycja w innej komórce trwa dalej).
        if (change.Property == CellStatesProperty && !RowStatesChanged(change.GetOldValue<IReadOnlyDictionary<string, TableCellState>?>())) return;
        if (editing) return; // po zakończeniu edycji Commit/Cancel przebudowuje wiersz z bieżących danych
        BuildLater();
    }

    // ADR-109: nowy wiersz dostaje po kolei wartość, kolumny, stany komórek i reguły ekranu. Komórki powstają raz, przy najbliższym
    // rozmieszczaniu, a nie od nowa po każdym z tych przypisań.
    private bool stale;
    private void BuildLater() { stale = true; InvalidateMeasure(); }
    private void Built() { if (stale && !editing) Rebuild(); }
    protected override Size MeasureOverride(Size availableSize) { Built(); return base.MeasureOverride(availableSize); }

    private static bool SameItems<T>(T[]? before, T[]? after) => before != null && after != null && before.AsSpan().SequenceEqual(after);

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
        Built();
        if (editing || Value == null || Columns?.FirstOrDefault(c => c.Id == columnId) is not { } column ||
            EditableColumns?.Contains(columnId, StringComparer.Ordinal) != true || !cellsById.TryGetValue(columnId, out var cell)) return false;
        if (CellLock?.Invoke(Value, columnId) is { } locked) { RaiseEvent(new TableCellLockedEventArgs(Value, column, locked)); return true; }
        BeginEdit(cell, column, StateOf(Value, columnId), initialText);
        return true;
    }

    // Otwarta komórka wiersza, który lista właśnie podmienia: nic nie zapisujemy, a ten sam edytor otwiera się w nowym wierszu.
    internal sealed record Draft(string Column, string? Text, int Caret, bool Entering);
    internal Draft? Suspend()
    {
        if (!editing || Editor is not { } editor || ConfigurableTable.GetCurrentColumn(this) is not { } column) return null;
        var box = editor as TextBox ?? editor.GetVisualDescendants().OfType<TextBox>().FirstOrDefault();
        var draft = new Draft(column, editor is ComboBox combo ? combo.Tag as string : box?.Text, box?.CaretIndex ?? 0, entering);
        editing = false; Editor = null;
        return draft;
    }
    internal bool Resume(Draft draft)
    {
        if (!BeginEdit(draft.Column, draft.Text) || Editor is not { } editor) return false;
        entering = draft.Entering;
        if (editor is not ComboBox && (editor as TextBox ?? editor.GetVisualDescendants().OfType<TextBox>().FirstOrDefault()) is { } box) Focus(box, () => PlaceCaret(box, draft.Caret));
        return true;
    }
    private static void PlaceCaret(TextBox box, int? at = null)
    {
        var place = Math.Min(at ?? int.MaxValue, box.Text?.Length ?? 0);
        box.CaretIndex = place; box.SelectionStart = place; box.SelectionEnd = place;
    }

    // Delete na zaznaczonej komórce: wartość pusta idzie tą samą drogą co wpisana — o tym, czy pole może być puste, decyduje zapis
    // ekranu. Pola Tak/Nie i listy bez pozycji pustej nie mają czego czyścić.
    public bool Clear(string columnId)
    {
        if (editing || Value is not { } row || Columns?.FirstOrDefault(c => c.Id == columnId) is not { } column ||
            EditableColumns?.Contains(columnId, StringComparer.Ordinal) != true) return false;
        if (CellLock?.Invoke(row, columnId) is { } locked) { RaiseEvent(new TableCellLockedEventArgs(row, column, locked)); return true; }
        var spec = EditorFor(column);
        var empty = spec.Kind == CellEditorKinds.Choice ? spec.Choices?.FirstOrDefault(x => string.IsNullOrEmpty(x.Value)) : null;
        if (spec.Kind == CellEditorKinds.Boolean || spec.Kind == CellEditorKinds.Choice && empty == null) return true;
        this.FindAncestorOfType<ConfigurableTable>()?.SetLocalCellState(MainViewModel.CellKey(row, columnId), null);
        Rebuild();
        RaiseEvent(new TableCellEditEventArgs(row, column, empty?.Value, empty));
        return true;
    }

    internal void Refresh() { if (!editing) BuildLater(); }

    private void Rebuild()
    {
        stale = false;
        Children.Clear();
        cellsById.Clear();
        if (Columns == null) return;
        foreach (var column in Columns)
        {
            var header = Value == null;
            var value = Value is CurrencySelection selection ? selection.Currency : Value;
            var state = header ? null : StateOf(value!, column.Id);
            var text = header ? column.Label : Shown(value!, column, state);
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
            if (header) { label.Classes.Add("tableColumnTitle"); label.Classes.Set("filtered", Filters?.Any(f => f.Column == column.Id) == true); }
            // Nagłówek z objaśnieniem (np. pole JPK w Rejestrach VAT) — dymek zawsze: nazwa kolumny i objaśnienie.
            if (header && column.Hint is { Length: > 0 } hint) ToolTip.SetTip(label, column.Label + Environment.NewLine + hint);
            else TrimmedTextToolTip.Attach(label);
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
            if (!header && CellLink?.Invoke(value!, column.Id) is { } link)
            {
                label.Classes.Add("tableCellLink");
                label.HorizontalAlignment = Avalonia.Layout.HorizontalAlignment.Left;
                ToolTip.SetTip(label, link);
                var (linkRow, linkColumn) = (value!, column.Id);
                // Po puszczeniu przycisku — wiersz jest już zaznaczony; Ctrl i Shift tylko zaznaczają wiersze.
                label.Tapped += (_, e) =>
                {
                    if (e.KeyModifiers != KeyModifiers.None) return;
                    e.Handled = true; RaiseEvent(new TableCellLinkEventArgs(linkRow, linkColumn));
                };
                label.DoubleTapped += (_, e) => e.Handled = true;
            }
            if (!header && state == null && CellMissing?.Invoke(value!, column.Id) is { } missing) { cell.Classes.Add("tableCellMissing"); ToolTip.SetTip(cell, missing); }
            if (state is { Kind: "Saving" }) { label.Classes.Add("tableCellSaving"); ToolTip.SetTip(cell, state.Message); }
            if (state is { Kind: "Saved" }) { cell.Classes.Add("tableCellSaved"); ToolTip.SetTip(cell, state.Message); }
            if (Failed(state))
            {
                // ADR-079: wartość odrzucona zostaje w komórce do decyzji użytkownika; komunikat w dymku ramki.
                // Konflikt i wynik nieustalony mają własny wygląd (nie wiadomo, co jest w bazie).
                cell.Classes.Add("tableCellError");
                if (state!.Kind == "Conflict") cell.Classes.Add("tableCellConflict");
                if (state.Kind == "Unknown") cell.Classes.Add("tableCellUnknown");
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
                if (!Failed(state)) ToolTip.SetTip(cell, lockMessage);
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
            else if (!header && EditableColumns is { Length: > 0 }) cell.Classes.Add("tableCellReadOnly");
            Children.Add(cell);
        }
        MarkCurrent();
    }

    // Tekst pokazywany w komórce: wartość wiersza, a w trakcie zapisu i po odrzuceniu — wartość wpisana.
    private static string Shown(object value, TableColumn column, TableCellState? state) =>
        Format(state is { Kind: "Saving" } || Failed(state) ? StateValue(state!.Text, column) : Cell(value, column.Id), column);

    // ADR-079 §16: ten sam tekst do schowka.
    internal string? TextToCopy(TableColumn column) => (Value is CurrencySelection selection ? selection.Currency : Value) is { } value
        ? ForClipboard(Shown(value, column, StateOf(value, column.Id)), column) : null;

    internal bool ShowsFailed(TableColumn column) => Value is { } value && Failed(StateOf(value, column.Id));

    // Liczba bez odstępów między tysiącami (w tabeli są to spacje nierozdzielające, z którymi arkusz bierze kwotę za tekst), z przecinkiem
    // i zwykłym minusem. Odstępy w tekście (telefon, rachunek) zostają.
    public static string ForClipboard(string shown, TableColumn column) =>
        ShownNumber.IsMatch(shown) && (column.DataType is "Decimal" or "Integer" || shown.AsSpan().ContainsAny('\u00A0', '\u202F'))
            ? string.Concat(shown.Where(c => !char.IsWhiteSpace(c))).Replace('\u2212', '-').Replace('.', ',') : shown;
    private static readonly System.Text.RegularExpressions.Regex ShownNumber =
        new(@"^[-\u2212]?\d+(?:[ \u00A0\u202F]\d{3})*(?:[,.]\d+)?$", System.Text.RegularExpressions.RegexOptions.CultureInvariant);

    private static object? StateValue(string? text, TableColumn column) => column.DataType == "Boolean" && text is "true" or "false" ? text == "true" : text;

    // ADR-079: stany komórki, w których wartość odrzucona zostaje w komórce do decyzji użytkownika.
    internal static bool Failed(TableCellState? state) => state is { Kind: "Error" or "Validation" or "Conflict" or "Unknown" };

    private CellEditorSpec EditorFor(TableColumn column) => (Value != null ? CellEditor?.Invoke(Value, column) : null) ?? CellEditorSpec.For(column);

    // Stan komórki: z modelu (zapis, błąd serwera) albo lokalny stan walidacji tabeli (wartość, której nie dało się
    // nawet wysłać — np. błędna data). Lokalny stan przeżywa odświeżenie listy, bo klucz to rekord i kolumna.
    private TableCellState? StateOf(object value, string column)
    {
        var key = MainViewModel.CellKey(value, column);
        TableCellState? state = null;
        CellStates?.TryGetValue(key, out state);
        return state ?? (key.Length > 0 ? this.FindAncestorOfType<ConfigurableTable>()?.LocalCellState(key) : null);
    }

    protected override void OnAttachedToVisualTree(VisualTreeAttachmentEventArgs e)
    {
        base.OnAttachedToVisualTree(e);
        Watch(Value);
        if (!editing && Value != null && this.FindAncestorOfType<ConfigurableTable>()?.HasLocalCellStates == true) BuildLater();
    }

    protected override void OnDetachedFromVisualTree(VisualTreeAttachmentEventArgs e)
    {
        base.OnDetachedFromVisualTree(e);
        Watch(null);
    }

    // ADR-079 §13: wiersz zmieniający się w miejscu (pozycja szkicu dokumentu — zmiana w panelu szczegółów albo przeliczenie)
    // odświeża komórki sam; wiersze-rekordy z API są niezmienne i nie zgłaszają zmian.
    private System.ComponentModel.INotifyPropertyChanged? watched;
    private bool refreshPosted;
    private void Watch(object? value)
    {
        if (watched != null) watched.PropertyChanged -= RowPropertyChanged;
        watched = value as System.ComponentModel.INotifyPropertyChanged is { } row && row is ITableRowValues && VisualRoot != null ? row : null;
        if (watched != null) watched.PropertyChanged += RowPropertyChanged;
    }
    private void RowPropertyChanged(object? sender, System.ComponentModel.PropertyChangedEventArgs e)
    {
        if (refreshPosted || e.PropertyName == "IsSelected") return; // zaznaczenie nie zmienia treści komórek
        refreshPosted = true;
        Avalonia.Threading.Dispatcher.UIThread.Post(() => { refreshPosted = false; if (!editing && sender == Value) BuildLater(); });
    }

    private void BeginEdit(Border cell, TableColumn column, TableCellState? state, string? initialText = null)
    {
        if (editing || Value == null) return;
        editing = true; leave = null;
        entering = initialText != null;
        this.FindAncestorOfType<ConfigurableTable>()?.SetCurrentValue(ConfigurableTable.CurrentColumnProperty, column.Id);
        var spec = EditorFor(column);
        var current = state is { Kind: "Saving" } || Failed(state) ? state!.Text : spec.Selected ??
            (Value is IDefaultedValues shown && shown.IsDefault(column.Id) ? null : TableFilters.Canonical(Cell(Value, column.Id)));
        Control editor = spec.Kind switch
        {
            CellEditorKinds.Boolean => BooleanEditor(column, current, initialText),
            CellEditorKinds.Choice => ChoiceEditor(column, spec, current, initialText),
            CellEditorKinds.Lookup => LookupEditor(column, spec, current, initialText),
            CellEditorKinds.Date => DateEditor(column, current, initialText),
            _ => TextEditor(column, spec.Kind, current, initialText)
        };
        Avalonia.Automation.AutomationProperties.SetAutomationId(editor, "CellEditor");
        cell.Child = editor; Editor = editor;
    }

    // ADR-092 §3.5: klawisze wspólne edytorów. Enter / Tab zatwierdzają i przechodzą (z Shift wstecz), Ctrl+Enter zatwierdza i zostaje,
    // a przy kilku zaznaczonych wierszach wpisuje wartość do wszystkich (o ile ekran to obsługuje — TableCellEditEventArgs.ToMarked).
    // Po rozpoczęciu wpisywania strzałki zatwierdzają i przechodzą; po F2 albo dwukliku należą do tekstu, a F2 to przełącza.
    private bool entering;
    private Move? EditKey(KeyEventArgs e, bool arrows) => e.Key switch
    {
        Key.Enter => e.KeyModifiers.HasFlag(KeyModifiers.Control) ? Move.Fill : e.KeyModifiers.HasFlag(KeyModifiers.Shift) ? Move.EnterBack : Move.Enter,
        Key.Tab => e.KeyModifiers.HasFlag(KeyModifiers.Shift) ? Move.Previous : Move.Next,
        Key.Up when arrows && entering && e.KeyModifiers == KeyModifiers.None => Move.Up,
        Key.Down when arrows && entering && e.KeyModifiers == KeyModifiers.None => Move.Down,
        Key.Left when arrows && entering && e.KeyModifiers == KeyModifiers.None => Move.Left,
        Key.Right when arrows && entering && e.KeyModifiers == KeyModifiers.None => Move.Right,
        _ => null
    };

    // Strzałka, której pole tekstowe nie użyło (↑/↓, koniec tekstu), nie wychodzi do listy — inaczej zmieniłaby wiersz i zakończyła edycję.
    private static void KeepArrows(TextBox box) => box.KeyDown += (_, e) => { if (e.Key is Key.Up or Key.Down or Key.Left or Key.Right) e.Handled = true; };

    private void Focus(Control editor, Action? after = null) => Avalonia.Threading.Dispatcher.UIThread.Post(() =>
    {
        if (Editor == null || !(Editor == editor || Editor.IsVisualAncestorOf(editor))) return;
        editor.Focus(); after?.Invoke();
    });

    private TextBox TextEditor(TableColumn column, string kind, string? current, string? initialText)
    {
        var box = new TextBox { Text = initialText ?? CellValues.EditText(kind, current), VerticalContentAlignment = Avalonia.Layout.VerticalAlignment.Center };
        box.Classes.Add("tableCellEditor");
        if (kind is CellEditorKinds.Decimal or CellEditorKinds.Integer) box.TextAlignment = TextAlignment.Right;
        box.AddHandler(KeyDownEvent, (_, e) =>
        {
            if (EditKey(e, true) is { } move) { e.Handled = true; TryCommit(column, kind, box, box.Text, move); }
            else if (e.Key == Key.F2) { e.Handled = true; entering = !entering; }
            else if (e.Key == Key.Escape) { e.Handled = true; Cancel(true); }
        }, RoutingStrategies.Tunnel);
        KeepArrows(box);
        leave = () => CommitOrKeepInvalid(column, kind, box.Text);
        box.LostFocus += (_, _) => CommitOrKeepInvalid(column, kind, box.Text);
        Focus(box, () => { if (initialText is null) box.SelectAll(); else box.CaretIndex = box.Text?.Length ?? 0; });
        return box;
    }

    // Data: wpisanie z klawiatury (dd.mm.rrrr, także bez kropek) albo wybór w kalendarzu (przycisk, Alt+↓, F4).
    private Control DateEditor(TableColumn column, string? current, string? initialText)
    {
        var box = new TextBox { Text = initialText ?? CellValues.EditText(CellEditorKinds.Date, current), VerticalContentAlignment = Avalonia.Layout.VerticalAlignment.Center };
        box.Classes.Add("tableCellEditor");
        var calendar = new Avalonia.Controls.Calendar { SelectionMode = CalendarSelectionMode.SingleDate, IsTodayHighlighted = true };
        Avalonia.Automation.AutomationProperties.SetAutomationId(calendar, "CellEditorCalendar");
        var flyout = new Flyout { Content = calendar, Placement = PlacementMode.BottomEdgeAlignedLeft };
        var button = new Button { Content = "▾", Focusable = false, Padding = new Thickness(4, 0), MinWidth = 0, MinHeight = 0, VerticalAlignment = Avalonia.Layout.VerticalAlignment.Stretch };
        Avalonia.Automation.AutomationProperties.SetName(button, "Wybierz datę z kalendarza");
        Avalonia.Automation.AutomationProperties.SetAutomationId(button, "CellEditorCalendarButton");
        ToolTip.SetTip(button, "Kalendarz (Alt+↓)");
        var panel = new DockPanel();
        DockPanel.SetDock(button, Avalonia.Controls.Dock.Right);
        panel.Children.Add(button); panel.Children.Add(box);
        var picked = false;
        void Open()
        {
            if (CellValues.TryDate(box.Text ?? "", out var shown)) { calendar.SelectedDate = shown.ToDateTime(TimeOnly.MinValue); calendar.DisplayDate = calendar.SelectedDate.Value; }
            flyout.ShowAt(box);
        }
        button.Click += (_, e) => { e.Handled = true; Open(); };
        calendar.SelectedDatesChanged += (_, _) =>
        {
            if (!flyout.IsOpen || calendar.SelectedDate is not { } date) return;
            picked = true; box.Text = DateOnly.FromDateTime(date).ToString("dd.MM.yyyy", CultureInfo.InvariantCulture);
            flyout.Hide();
            TryCommit(column, CellEditorKinds.Date, box, box.Text, Move.Stay);
        };
        flyout.Closed += (_, _) => { if (editing && !picked) Focus(box); };
        box.AddHandler(KeyDownEvent, (_, e) =>
        {
            if (e.Key == Key.F4 || e.Key == Key.Down && e.KeyModifiers.HasFlag(KeyModifiers.Alt)) { e.Handled = true; Open(); return; }
            if (EditKey(e, true) is { } move) { e.Handled = true; TryCommit(column, CellEditorKinds.Date, box, box.Text, move); }
            else if (e.Key == Key.F2) { e.Handled = true; entering = !entering; }
            else if (e.Key == Key.Escape) { e.Handled = true; Cancel(true); }
        }, RoutingStrategies.Tunnel);
        KeepArrows(box);
        leave = () => CommitOrKeepInvalid(column, CellEditorKinds.Date, box.Text);
        // Przejście do kalendarza nie kończy edycji; opuszczenie komórki — tak.
        box.LostFocus += (_, _) => Avalonia.Threading.Dispatcher.UIThread.Post(() =>
        {
            if (!editing || flyout.IsOpen || box.IsFocused) return;
            CommitOrKeepInvalid(column, CellEditorKinds.Date, box.Text);
        });
        Focus(box, () => { if (initialText is null) box.SelectAll(); else box.CaretIndex = box.Text?.Length ?? 0; });
        return panel;
    }

    // Wartość logiczna: pole wyboru. Spacja albo kliknięcie zmienia i od razu zapisuje (zmiana jest kompletna).
    private CheckBox BooleanEditor(TableColumn column, string? current, string? initialText)
    {
        var box = new CheckBox { IsChecked = current == "true", HorizontalAlignment = Avalonia.Layout.HorizontalAlignment.Center, Margin = new Thickness(4, 0) };
        if (column.Format == "Activity") box.Content = current == "true" ? "Aktywny" : "Nieaktywny";
        var before = box.IsChecked;
        box.IsCheckedChanged += (_, _) => { if (box.IsChecked != before) Commit(column, box.IsChecked == true ? "true" : "false", Move.Stay); };
        box.KeyDown += (_, e) =>
        {
            if (EditKey(e, false) is { } move) { e.Handled = true; Commit(column, box.IsChecked == true ? "true" : "false", move); }
            else if (e.Key == Key.Escape) { e.Handled = true; Cancel(true); }
        };
        box.LostFocus += (_, _) => Cancel(false);
        Focus(box, () => { if (initialText == " ") box.IsChecked = !box.IsChecked; });
        return box;
    }

    // Słownik: wyłącznie pozycja z listy (wartość pozycji, nie wpisany tekst). Lista otwiera się od razu; pisanie zawęża ją do pozycji
    // zawierających wpisany tekst (Backspace cofa), ↑/↓ wybierają, Enter i Tab zapisują i przechodzą dalej.
    private ComboBox ChoiceEditor(TableColumn column, CellEditorSpec spec, string? current, string? initialText)
    {
        var choices = spec.Choices ?? [];
        var initial = choices.FirstOrDefault(c => string.Equals(c.Value, current, StringComparison.Ordinal)) ??
            choices.FirstOrDefault(c => string.Equals(c.Label, current, StringComparison.OrdinalIgnoreCase));
        var combo = new ComboBox { ItemsSource = choices, SelectedItem = initial, HorizontalAlignment = Avalonia.Layout.HorizontalAlignment.Stretch, IsTextSearchEnabled = false };
        combo.Classes.Add("tableCellChoice");
        var typed = "";
        void Narrow(string text)
        {
            var found = choices.Where(c => c.Label.Contains(text, StringComparison.CurrentCultureIgnoreCase)).ToArray();
            if (found.Length == 0) return; // znak, po którym nic by nie zostało, jest pomijany
            typed = text; combo.Tag = text;
            // Zaczynające się od wpisanego tekstu mają pierwszeństwo wyboru; kolejność listy zostaje.
            var pick = text.Length == 0 ? initial : found.FirstOrDefault(c => c.Label.StartsWith(text, StringComparison.CurrentCultureIgnoreCase)) ?? found[0];
            combo.ItemsSource = found; combo.SelectedItem = pick;
        }
        if (!string.IsNullOrWhiteSpace(initialText)) Narrow(initialText);
        Move? closing = null;
        void Finish(Move move)
        {
            if (combo.SelectedItem is CellChoice chosen && !ReferenceEquals(chosen, initial)) Commit(column, chosen.Value, move, chosen);
            else if (move != Move.Stay) Commit(column, initial?.Value ?? current, move, initial);
            else Cancel(true);
        }
        leave = () =>
        {
            if (combo.SelectedItem is CellChoice chosen && !ReferenceEquals(chosen, initial)) Commit(column, chosen.Value, null, chosen);
            else Cancel(false);
        };
        combo.DropDownClosed += (_, _) => Avalonia.Threading.Dispatcher.UIThread.Post(() => { if (editing && Editor == combo) Finish(closing ?? Move.Stay); });
        combo.AddHandler(KeyDownEvent, (_, e) =>
        {
            if (e.Key == Key.Escape) { e.Handled = true; Cancel(true); combo.IsDropDownOpen = false; }
            else if (TableKeys.IsCopy(e))
            {
                e.Handled = true; this.FindAncestorOfType<ConfigurableTable>()?.Copy(column, (combo.SelectedItem as CellChoice)?.Label ?? "");
            }
            else if (EditKey(e, false) is { } move)
            {
                e.Handled = true;
                if (combo.IsDropDownOpen) { closing = move; combo.IsDropDownOpen = false; } else Finish(move);
            }
            else if (e.Key is Key.Up or Key.Down && e.KeyModifiers == KeyModifiers.None)
            {
                e.Handled = true;
                if (combo.ItemCount > 0) combo.SelectedIndex = Math.Clamp(combo.SelectedIndex + (e.Key == Key.Down ? 1 : -1), 0, combo.ItemCount - 1);
            }
            else if (e.Key == Key.Back && typed.Length > 0) { e.Handled = true; Narrow(typed[..^1]); }
        }, RoutingStrategies.Tunnel);
        combo.AddHandler(TextInputEvent, (_, e) =>
        {
            if (string.IsNullOrEmpty(e.Text) || char.IsControl(e.Text[0])) return;
            e.Handled = true; Narrow(typed + e.Text);
        }, RoutingStrategies.Tunnel);
        combo.LostFocus += (_, _) => Avalonia.Threading.Dispatcher.UIThread.Post(() =>
        {
            if (editing && Editor == combo && !combo.IsDropDownOpen && !combo.IsKeyboardFocusWithin) Finish(Move.Stay);
        });
        Focus(combo, () => combo.IsDropDownOpen = true);
        return combo;
    }

    // Odwołanie (np. kontrahent): wyszukiwanie po wpisanym tekście, zapis tylko pozycji wybranej z podpowiedzi.
    private AutoCompleteBox LookupEditor(TableColumn column, CellEditorSpec spec, string? current, string? initialText)
    {
        var box = new AutoCompleteBox
        {
            Text = initialText ?? current ?? "",
            MinimumPrefixLength = 2,
            MinimumPopulateDelay = TimeSpan.FromMilliseconds(250),
            FilterMode = AutoCompleteFilterMode.None,
            HorizontalAlignment = Avalonia.Layout.HorizontalAlignment.Stretch
        };
        box.Classes.Add("tableCellLookup");
        // ADR-092 §11.22: gdy do wpisanego tekstu pasuje tylko jedna pozycja, Enter i Tab ją przyjmują, także naciśnięte, zanim przyszła odpowiedź.
        CellChoice[] found = []; string? foundFor = null, asked = null; Move? waiting = null;
        CellChoice? Only() => foundFor == box.Text && found is [var one] ? one : null;
        if (spec.Search is { } search) box.AsyncPopulator = async (text, token) =>
        {
            var answer = (await search(text ?? "", token)).ToArray();
            if (token.IsCancellationRequested) return answer.Cast<object>();
            (found, foundFor) = (answer, text ?? "");
            Avalonia.Threading.Dispatcher.UIThread.Post(() =>
            {
                if (waiting is not { } move || !editing || Editor != box) return;
                waiting = null;
                if (Only() is { } one) Commit(column, one.Value, move, one);
                else if (found.Length == 0) Invalid(box, "Nie znaleziono pozycji. Popraw wpisany tekst. Esc — rezygnacja.");
            });
            return answer.Cast<object>();
        };
        Move? closing = null;
        void Finish(Move move)
        {
            var text = box.Text?.Trim() ?? "";
            if (box.SelectedItem is CellChoice chosen && chosen.Label == box.Text) Commit(column, chosen.Value, move, chosen);
            else if (text == (current ?? "")) { if (move != Move.Stay) Commit(column, current, move); else Cancel(true); }
            else if (text.Length == 0) Commit(column, null, move);
            else if (Only() is { } one) Commit(column, one.Value, move, one);
            else if (foundFor != box.Text && asked != box.Text && text.Length >= box.MinimumPrefixLength && spec.Search is not null) (waiting, asked) = (move, box.Text);
            else Invalid(box, "Wybierz pozycję z listy podpowiedzi (wpisz co najmniej 2 znaki). Esc — rezygnacja.");
        }
        box.DropDownClosed += (_, _) => Avalonia.Threading.Dispatcher.UIThread.Post(() =>
        {
            var move = closing; closing = null;
            if (!editing || Editor != box) return;
            if (move != null || box.SelectedItem is CellChoice chosen && chosen.Label == box.Text) Finish(move ?? Move.Stay);
        });
        box.AddHandler(KeyDownEvent, (_, e) =>
        {
            waiting = null;
            if (box.IsDropDownOpen)
            {
                if (EditKey(e, false) is { } accept && box.SelectedItem is null && Only() is { } one)
                {
                    e.Handled = true; Commit(column, one.Value, accept, one); box.IsDropDownOpen = false;
                    return;
                }
                // Lista podpowiedzi otwarta: Enter wybiera pozycję (AutoCompleteBox), Tab przyjmuje wskazaną; potem przejście jak bez listy.
                closing = EditKey(e, false);
                if (e.Key == Key.Tab) { e.Handled = true; box.IsDropDownOpen = false; }
                return;
            }
            if (EditKey(e, false) is { } move) { e.Handled = true; Finish(move); }
            else if (e.Key == Key.Escape) { e.Handled = true; Cancel(true); }
        }, RoutingStrategies.Tunnel);
        leave = () =>
        {
            if (box.SelectedItem is CellChoice chosen && chosen.Label == box.Text) Commit(column, chosen.Value, null, chosen);
            else if ((box.Text?.Trim() ?? "") == (current ?? "")) Cancel(false);
            else KeepInvalid(column, box.Text, "Nie wybrano pozycji z listy podpowiedzi — wartość nie została zapisana.");
        };
        box.LostFocus += (_, _) => Avalonia.Threading.Dispatcher.UIThread.Post(() =>
        {
            if (!editing || Editor != box || box.IsDropDownOpen || box.IsKeyboardFocusWithin) return;
            if (box.SelectedItem is CellChoice chosen && chosen.Label == box.Text) Finish(Move.Stay);
            else if ((box.Text?.Trim() ?? "") == (current ?? "")) Cancel(false);
            else KeepInvalid(column, box.Text, "Nie wybrano pozycji z listy podpowiedzi — wartość nie została zapisana.");
        });
        // AutoCompleteBox po otrzymaniu fokusu sam zaznacza całą treść — druga wpisana litera zastąpiłaby pierwszą. Fokus dostaje więc od razu pole
        // tekstowe, a kursor stoi za wpisanym tekstem.
        Focus(box, () =>
        {
            if (box.GetVisualDescendants().OfType<TextBox>().FirstOrDefault() is not { } inner) return;
            if (initialText is null) { inner.SelectAll(); return; }
            PlaceCaret(inner);
            Avalonia.Threading.Dispatcher.UIThread.Post(() => { if (Editor == box && inner.SelectionStart != inner.SelectionEnd) PlaceCaret(inner); }, Avalonia.Threading.DispatcherPriority.Loaded);
        });
        return box;
    }

    // Zatwierdzenie otwartej komórki bez powrotu kursora — tak jak po jej opuszczeniu, ale od razu: opuszczenie kończy edycję dopiero po
    // obsłudze kliknięcia, gdy wiersze mogą już należeć do innego dokumentu.
    private Action? leave;
    public void Leave() { if (editing) { if (leave is { } finish) finish(); else Cancel(false); } }

    // Enter/Tab z wartością, której nie da się zapisać: edytor zostaje otwarty z czerwoną ramką i opisem błędu.
    private void TryCommit(TableColumn column, string kind, Control box, string? text, Move move)
    {
        var (value, error) = CellValues.Normalize(kind, text);
        if (error != null) { Invalid(box, error); return; }
        Commit(column, value, move);
    }

    private static void Invalid(Control box, string error)
    {
        box.Classes.Add("tableCellInvalid");
        ToolTip.SetTip(box, error);
        ToolTip.SetIsOpen(box, true);
    }

    // Opuszczenie komórki: poprawna wartość — zapis; niepoprawna — zostaje w komórce jako błąd walidacji (nie znika).
    private void CommitOrKeepInvalid(TableColumn column, string kind, string? text)
    {
        if (!editing) return;
        var (value, error) = CellValues.Normalize(kind, text);
        if (error != null) KeepInvalid(column, text, error);
        else Commit(column, value, null);
    }

    private void KeepInvalid(TableColumn column, string? text, string error)
    {
        if (!editing || Value == null) return;
        var key = MainViewModel.CellKey(Value, column.Id);
        var table = this.FindAncestorOfType<ConfigurableTable>();
        if (key.Length == 0 || table == null) { Cancel(false); return; }
        editing = false; Editor = null;
        table.SetLocalCellState(key, new("Validation", text, error));
        Rebuild();
    }

    // Stay, Fill — ta sama komórka (Fill to Ctrl+Enter); Enter, EnterBack — wiersz niżej / wyżej z powrotem do kolumny, od której zaczęto Tab; Next, Previous — komórka edytowalna (Tab);
    // Up, Down, Left, Right — sąsiednia komórka (strzałki).
    public enum Move { Stay, Fill, Up, Down, Left, Right, Enter, EnterBack, Next, Previous }

    // Zatwierdzenie: model zapisuje komórkę (pomija wartość bez zmian); wiersz z chwili zatwierdzenia.
    // Po zatwierdzeniu z klawiatury kursor wraca na wiersz (albo sąsiedni) — można iść dalej strzałkami.
    public void Commit(TableColumn column, string? text) => Commit(column, text, null);
    private void Commit(TableColumn column, string? text, Move? move, CellChoice? choice = null)
    {
        if (!editing) return;
        editing = false; Editor = null;
        var row = Value;
        var table = this.FindAncestorOfType<ConfigurableTable>();
        var target = move is { } step ? table?.Plan(this, step) : null;
        if (row != null) table?.SetLocalCellState(MainViewModel.CellKey(row, column.Id), null);
        Rebuild();
        if (row != null) RaiseEvent(new TableCellEditEventArgs(row, column, text, choice, move == Move.Fill));
        if (target is { } next) table!.Go(this, next);
    }

    public void Cancel() => Cancel(false);
    private void Cancel(bool refocus)
    {
        if (!editing) return;
        editing = false; Editor = null;
        var table = this.FindAncestorOfType<ConfigurableTable>();
        // Esc: rezygnacja — także z wartości odrzuconej walidacją (wraca zapisana wartość).
        if (refocus && Value != null && ConfigurableTable.GetCurrentColumn(this) is { } current)
            table?.SetLocalCellState(MainViewModel.CellKey(Value, current), null);
        Rebuild();
        if (refocus) table?.Go(this, table.Plan(this, Move.Stay));
    }
    public static object? Cell(object value, string id)
    {
        if (value is ITableRowValues row) return row.Cell(id);
        if (OwnColumns.Is(id)) return OwnColumns.Cell(value switch { ContractorResponse own => own.OwnValues, DocumentListItem own => own.OwnValues, _ => null }, id);
        if (value is ContractorResponse c && id.StartsWith("Address", StringComparison.Ordinal))
            return c.RegisteredAddress?.GetType().GetProperty(id[7..])?.GetValue(c.RegisteredAddress);
        if (value is RateResponse && id == "Table") id = "TableType";
        if (value is ContractorResponse && id == "LegalForm") id = nameof(ContractorResponse.LegalFormName);
        return value.GetType().GetProperty(id)?.GetValue(value);
    }
    // Tekst komórki — wspólny z zapisem tabeli do arkusza (ADR-094).
    internal static string Format(object? value, TableColumn column) => value switch
    {
        null => "",
        bool active when column.Format == "Activity" => active ? "Aktywny" : "Nieaktywny",
        bool yes => yes ? "Tak" : "Nie",
        DateTimeOffset date => PolishTime.Local(date).ToString(column.Format, CultureInfo.GetCultureInfo("pl-PL")),
        IFormattable formatted => formatted.ToString(column.Format, CultureInfo.GetCultureInfo("pl-PL")),
        _ => value.ToString() ?? ""
    };
}

// Text — wartość w postaci kanonicznej (data yyyy-MM-dd, liczba z kropką, "true"/"false", wartość pozycji słownika);
// Choice — wybrana pozycja słownika lub odwołania (null przy wartości wpisanej).
public sealed class TableCellEditEventArgs(object row, TableColumn column, string? text, CellChoice? choice = null, bool toMarked = false) : Avalonia.Interactivity.RoutedEventArgs(TableCells.CellCommittedEvent)
{
    public CellChoice? Choice { get; } = choice;
    // Ctrl+Enter: wartość dla wszystkich zaznaczonych wierszy.
    public bool ToMarked { get; } = toMarked;
    public object Row { get; } = row;
    public TableColumn Column { get; } = column;
    public string? Text { get; } = text;
}

public sealed class TableCellLinkEventArgs(object row, string column) : Avalonia.Interactivity.RoutedEventArgs(TableCells.CellLinkOpenedEvent)
{
    public object Row { get; } = row;
    public string Column { get; } = column;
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

// Komórka pokazująca wartość domyślną, której rekord nie ma (np. data pozycji z nagłówka dokumentu): edycja zaczyna się od pustego pola,
// żeby samo Enter niczego nie zapisało.
public interface IDefaultedValues
{
    bool IsDefault(string column);
}
