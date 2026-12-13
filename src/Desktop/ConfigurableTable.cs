using Avalonia;
using Avalonia.Automation;
using Avalonia.Controls;
using Avalonia.Controls.Primitives;
using Avalonia.Input;
using Avalonia.Interactivity;
using Avalonia.Layout;
using Avalonia.Media;
using Avalonia.Metadata;
using Avalonia.Styling;
using Avalonia.VisualTree;
using Vatowiec.Desktop.Services;
using Vatowiec.Desktop.ViewModels;
using Vatowiec.SharedContracts;

namespace Vatowiec.Desktop;

public sealed class ColumnSortEventArgs(string columnId, bool add) : EventArgs
{
    public string ColumnId { get; } = columnId;
    public bool Add { get; } = add;
}

public sealed class ColumnFilterEventArgs(TableColumn column, Control anchor) : EventArgs
{
    public TableColumn Column { get; } = column;
    public Control Anchor { get; } = anchor;
}

// ADR-079 §9: polecenia z menu nagłówka tabeli (ptaszki kolumn, autofiltr, układ domyślny) — zdarzenie bąbelkowe,
// obsługuje je raz okno (MainWindow) dla wszystkich tabel.
public enum TableMenuAction { Column, AutoFilter, ResetMine, SaveInstallation, ResetInstallation }
public sealed class TableMenuEventArgs(RoutedEvent routedEvent, string tableId, TableMenuAction action, string? columnId = null, bool on = false)
    : RoutedEventArgs(routedEvent)
{
    public string TableId { get; } = tableId;
    public TableMenuAction Action { get; } = action;
    public string? ColumnId { get; } = columnId;
    public bool On { get; } = on;
}

// ADR-057: wspólna tabela. Nagłówek (prawy przycisk — kolumny i ustawienia widoku,
// przeciąganie — szerokość i kolejność), wiersze o stałej wysokości i suwak powiększenia.
public sealed class ConfigurableTable : Grid
{
    public const double RowHeight = 28;

    public static readonly StyledProperty<TableColumn[]?> ColumnsProperty =
        AvaloniaProperty.Register<ConfigurableTable, TableColumn[]?>(nameof(Columns));
    public static readonly StyledProperty<TableViewResponse?> ViewProperty =
        AvaloniaProperty.Register<ConfigurableTable, TableViewResponse?>(nameof(View));
    public static readonly StyledProperty<string> TableIdProperty = AvaloniaProperty.Register<ConfigurableTable, string>(nameof(TableId), "");
    public static readonly StyledProperty<Control?> RowsProperty =
        AvaloniaProperty.Register<ConfigurableTable, Control?>(nameof(Rows));
    public static readonly StyledProperty<string?> SettingsIdProperty =
        AvaloniaProperty.Register<ConfigurableTable, string?>(nameof(SettingsId));
    public static readonly StyledProperty<string?> SettingsLabelProperty =
        AvaloniaProperty.Register<ConfigurableTable, string?>(nameof(SettingsLabel));
    public static readonly StyledProperty<IBrush?> HeaderBackgroundProperty =
        AvaloniaProperty.Register<ConfigurableTable, IBrush?>(nameof(HeaderBackground));
    public static readonly StyledProperty<double> HeaderInsetProperty =
        AvaloniaProperty.Register<ConfigurableTable, double>(nameof(HeaderInset));
    public static readonly StyledProperty<TableSort[]?> SortProperty =
        AvaloniaProperty.Register<ConfigurableTable, TableSort[]?>(nameof(Sort));
    public static readonly StyledProperty<TableFilter[]?> FiltersProperty =
        AvaloniaProperty.Register<ConfigurableTable, TableFilter[]?>(nameof(Filters));
    // ADR-061: aktywna kolumna (komórka zaznaczonego wiersza) — dziedziczona przez wiersze tabeli.
    public static readonly AttachedProperty<string?> CurrentColumnProperty =
        AvaloniaProperty.RegisterAttached<ConfigurableTable, Control, string?>("CurrentColumn", inherits: true);
    public static string? GetCurrentColumn(Control control) => control.GetValue(CurrentColumnProperty);
    public string? CurrentColumn { get => GetValue(CurrentColumnProperty); set => SetValue(CurrentColumnProperty, value); }
    public static readonly StyledProperty<bool> ShowZoomProperty = AvaloniaProperty.Register<ConfigurableTable, bool>(nameof(ShowZoom));
    public bool ShowZoom { get => GetValue(ShowZoomProperty); set => SetValue(ShowZoomProperty, value); }
    public static readonly StyledProperty<double> ZoomProperty =
        AvaloniaProperty.Register<ConfigurableTable, double>(nameof(Zoom), TableZoomLevels.Default,
            defaultBindingMode: Avalonia.Data.BindingMode.TwoWay);
    // ADR-079 §9: tabele z wyłączonym autofiltrem i prawo do układu domyślnego instalacji — ustawiane raz na oknie,
    // dziedziczone przez wszystkie tabele (także w widokach ekranów).
    public static readonly AttachedProperty<string[]?> AutoFilterOffProperty =
        AvaloniaProperty.RegisterAttached<ConfigurableTable, Control, string[]?>("AutoFilterOff", inherits: true);
    public static string[]? GetAutoFilterOff(Control control) => control.GetValue(AutoFilterOffProperty);
    public static void SetAutoFilterOff(Control control, string[]? value) => control.SetValue(AutoFilterOffProperty, value);
    public static readonly AttachedProperty<bool> CanSetInstallationLayoutProperty =
        AvaloniaProperty.RegisterAttached<ConfigurableTable, Control, bool>("CanSetInstallationLayout", inherits: true);
    public static bool GetCanSetInstallationLayout(Control control) => control.GetValue(CanSetInstallationLayoutProperty);
    public static void SetCanSetInstallationLayout(Control control, bool value) => control.SetValue(CanSetInstallationLayoutProperty, value);
    public static readonly RoutedEvent<TableMenuEventArgs> TableMenuEvent =
        RoutedEvent.Register<ConfigurableTable, TableMenuEventArgs>("TableMenu", RoutingStrategies.Bubble);
    public bool IsAutoFilterOn => !(GetAutoFilterOff(this) ?? []).Contains(TableId, StringComparer.Ordinal);

    private readonly TableCells cells = new();
    private readonly ScrollViewer heading = new()
    {
        HorizontalScrollBarVisibility = ScrollBarVisibility.Hidden,
        VerticalScrollBarVisibility = ScrollBarVisibility.Disabled
    };
    private readonly ScrollViewer body = new()
    {
        HorizontalScrollBarVisibility = ScrollBarVisibility.Auto,
        VerticalScrollBarVisibility = ScrollBarVisibility.Disabled
    };
    private readonly Grid header;
    private readonly LayoutTransformControl scaled = new();
    private readonly TableZoomBar zoomBar = new() { HorizontalAlignment = HorizontalAlignment.Right, Margin = new Thickness(0, 4, 0, 0), IsVisible = false };

    public TableColumn[]? Columns { get => GetValue(ColumnsProperty); set => SetValue(ColumnsProperty, value); }
    // Pełny widok tabeli (wszystkie dostępne kolumny i ich widoczność) — dla menu nagłówka.
    public TableViewResponse? View { get => GetValue(ViewProperty); set => SetValue(ViewProperty, value); }
    public string TableId { get => GetValue(TableIdProperty); set => SetValue(TableIdProperty, value); }
    [Content]
    public Control? Rows { get => GetValue(RowsProperty); set => SetValue(RowsProperty, value); }
    public string? SettingsId { get => GetValue(SettingsIdProperty); set => SetValue(SettingsIdProperty, value); }
    public string? SettingsLabel { get => GetValue(SettingsLabelProperty); set => SetValue(SettingsLabelProperty, value); }
    public IBrush? HeaderBackground { get => GetValue(HeaderBackgroundProperty); set => SetValue(HeaderBackgroundProperty, value); }
    public double HeaderInset { get => GetValue(HeaderInsetProperty); set => SetValue(HeaderInsetProperty, value); }
    public double Zoom { get => GetValue(ZoomProperty); set => SetValue(ZoomProperty, value); }
    public TableSort[]? Sort { get => GetValue(SortProperty); set => SetValue(SortProperty, value); }
    public TableFilter[]? Filters { get => GetValue(FiltersProperty); set => SetValue(FiltersProperty, value); }
    // Części tabeli dla testów wyglądu i gestów (nagłówek, komórki nagłówka, przewijane wiersze).
    public Grid HeaderPanel => header;
    public TableCells HeaderCells => cells;
    public ScrollViewer Body => body;
    public ContextMenu? OpenedHeaderMenu { get; private set; }
    public event EventHandler<ColumnLayoutEventArgs>? LayoutPreview;
    public event EventHandler<ColumnLayoutEventArgs>? LayoutCommitted;
    public event EventHandler<ColumnSortEventArgs>? SortRequested;
    // Wiersze przewinięte blisko końca — czas doczytać kolejną porcję.
    public event EventHandler? MoreRowsRequested;
    public event EventHandler<ColumnFilterEventArgs>? FilterRequested;
    public event EventHandler? ClearFiltersRequested;

    public ConfigurableTable()
    {
        RowDefinitions = new RowDefinitions("*,Auto");
        heading.Content = cells;
        header = new Grid();
        header.Classes.Add("tableHeader");
        header.Children.Add(heading);
        var insertion = new Border { Width = 2, Background = Brushes.DodgerBlue, IsVisible = false, IsHitTestVisible = false, HorizontalAlignment = HorizontalAlignment.Left };
        header.Children.Add(insertion);
        cells.InsertionPointChanged += x =>
        {
            var point = x.HasValue ? cells.TranslatePoint(new Point(x.Value, 0), header) : null;
            insertion.IsVisible = point.HasValue;
            if (point.HasValue) insertion.Margin = new Thickness(Math.Clamp(point.Value.X, 0, Math.Max(0, heading.Bounds.Width - 2)), 0, 0, 0);
        };
        cells.LayoutPreview += (_, edit) => LayoutPreview?.Invoke(this, edit);
        cells.LayoutCommitted += (_, edit) => LayoutCommitted?.Invoke(this, edit);
        cells.SortClicked += (column, add) => SortRequested?.Invoke(this, new(column, add));
        cells.Filterable = IsAutoFilterOn;
        cells.FilterClicked += (column, anchor) => FilterRequested?.Invoke(this, new(column, anchor));
        AddHandler(ScrollViewer.ScrollChangedEvent, RowsScrolled);
        header.ContextRequested += (_, e) =>
        {
            OpenedHeaderMenu = HeaderMenu(); OpenedHeaderMenu.Open(header); e.Handled = true;
        };

        var content = new Grid { RowDefinitions = new RowDefinitions("Auto,*") };
        SetRow(body, 1);
        content.Children.Add(header);
        content.Children.Add(body);
        scaled.Child = content;
        scaled.ClipToBounds = true;
        Children.Add(scaled);

        // ADR-079: powiększenie tabel jest jedno — suwak w pasku stanu okna (makieta właściciela). Własny suwak tabeli
        // (ShowZoom) tylko dla tabeli poza oknem głównym.
        zoomBar.Bind(TableZoomBar.ZoomProperty, new Avalonia.Data.Binding(nameof(Zoom)) { Source = this, Mode = Avalonia.Data.BindingMode.TwoWay });
        SetRow(zoomBar, 1);
        Children.Add(zoomBar);
        ApplyZoom();

        Styles.Add(new Style(x => x.OfType<ListBox>())
        {
            Setters = { new Setter(TemplatedControl.PaddingProperty, new Thickness(0)), new Setter(TemplatedControl.BorderThicknessProperty, new Thickness(0)) }
        });
        Styles.Add(new Style(x => x.OfType<ListBoxItem>())
        {
            Setters =
            {
                new Setter(TemplatedControl.PaddingProperty, new Thickness(0)),
                new Setter(ContentControl.HorizontalContentAlignmentProperty, HorizontalAlignment.Stretch),
                new Setter(ContentControl.VerticalContentAlignmentProperty, VerticalAlignment.Stretch),
                new Setter(FocusAdornerProperty, null),
                new Setter(HeightProperty, RowHeight), new Setter(MinHeightProperty, RowHeight)
            }
        });
        // ADR-061: klawiatura w wierszach — ←/→ zmienia aktywną komórkę, F2 i pisanie zaczynają jej edycję.
        AddHandler(KeyDownEvent, RowsKeyDown, RoutingStrategies.Tunnel);
        AddHandler(TextInputEvent, RowsTextInput, RoutingStrategies.Tunnel);
        body.ScrollChanged += (_, _) => heading.Offset = new Vector(body.Offset.X, 0);
        heading.ScrollChanged += (_, _) =>
        {
            if (Math.Abs(body.Offset.X - heading.Offset.X) > 0.01) body.Offset = new Vector(heading.Offset.X, 0);
        };
    }

    // Menu prawego przycisku na nagłówku (ADR-079 §9, uwaga właściciela 2026-12-12): „Kolumny” — ptaszki przy nazwach,
    // menu nie zamyka się po kliknięciu (StaysOpenOnClick), zmiana od razu w tabeli i zapis układu; „Autofiltr” włącza
    // i wyłącza lejki; usunięcie filtrów; układ domyślny (mój i — dla administratora instalacji — dla wszystkich).
    public void OpenHeaderMenu(bool showColumns = false)
    {
        OpenedHeaderMenu = HeaderMenu(showColumns); OpenedHeaderMenu.Open(header);
    }

    private MenuItem? columnsMenu;
    private ContextMenu HeaderMenu(bool showColumns = false)
    {
        var id = SettingsId ?? TableId;
        var menu = new ContextMenu();
        var columns = new MenuItem { Header = "Kolumny" };
        AutomationProperties.SetAutomationId(columns, id + "Menu");
        if (SettingsLabel != null) AutomationProperties.SetName(columns, SettingsLabel);
        if (View is { } view)
            foreach (var column in ColumnOrder(view).Select(c => view.Columns.FirstOrDefault(x => x.Id == c)).OfType<TableColumn>())
            {
                var item = new MenuItem { Header = column.Label, ToggleType = MenuItemToggleType.CheckBox, StaysOpenOnClick = true, Tag = column.Id };
                AutomationProperties.SetAutomationId(item, id + "Column" + column.Id);
                item.Click += (_, e) =>
                {
                    e.Handled = true;
                    var shown = View?.VisibleColumns.Contains(column.Id, StringComparer.Ordinal) == true;
                    RaiseEvent(new TableMenuEventArgs(TableMenuEvent, TableId, TableMenuAction.Column, column.Id, !shown));
                    // Kliknięcie samo przełącza znacznik — po obsłudze znaczniki odpowiadają zapisanemu widokowi.
                    Avalonia.Threading.Dispatcher.UIThread.Post(SyncColumnItems);
                };
                columns.Items.Add(item);
            }
        columnsMenu = columns;
        SyncColumnItems();
        menu.Items.Add(columns);
        var autoFilter = new MenuItem { Header = "Autofiltr", ToggleType = MenuItemToggleType.CheckBox, IsChecked = IsAutoFilterOn };
        AutomationProperties.SetAutomationId(autoFilter, id + "AutoFilter");
        ToolTip.SetTip(autoFilter, "Lejki filtrów w nagłówku; wyłączenie usuwa filtry tej tabeli");
        autoFilter.Click += (_, _) => RaiseEvent(new TableMenuEventArgs(TableMenuEvent, TableId, TableMenuAction.AutoFilter, on: !IsAutoFilterOn));
        menu.Items.Add(autoFilter);
        var clear = new MenuItem { Header = "Usuń wszystkie filtry", IsEnabled = Filters is { Length: > 0 } };
        AutomationProperties.SetAutomationId(clear, id + "ClearFilters");
        clear.Click += (_, _) => ClearFiltersRequested?.Invoke(this, EventArgs.Empty);
        menu.Items.Add(clear);
        menu.Items.Add(new Separator());
        menu.Items.Add(Command("Przywróć domyślny układ", id + "ResetLayout", TableMenuAction.ResetMine,
            "Usuwa mój układ tej tabeli — obowiązuje domyślny układ instalacji albo fabryczny"));
        if (GetCanSetInstallationLayout(this))
        {
            menu.Items.Add(Command("Zapisz układ jako domyślny dla wszystkich", id + "SaveInstallationLayout", TableMenuAction.SaveInstallation,
                "Administrator instalacji: ten układ dostają użytkownicy bez własnego układu tabeli"));
            menu.Items.Add(Command("Usuń domyślny układ instalacji", id + "ResetInstallationLayout", TableMenuAction.ResetInstallation, null));
        }
        if (showColumns) menu.Opened += (_, _) => columns.IsSubMenuOpen = true;
        return menu;

        MenuItem Command(string header, string automationId, TableMenuAction action, string? hint)
        {
            var item = new MenuItem { Header = header };
            AutomationProperties.SetAutomationId(item, automationId);
            if (hint != null) ToolTip.SetTip(item, hint);
            item.Click += (_, _) => RaiseEvent(new TableMenuEventArgs(TableMenuEvent, TableId, action));
            return item;
        }
    }

    private static IEnumerable<string> ColumnOrder(TableViewResponse view) =>
        (view.ColumnOrder ?? []).Where(id => view.Columns.Any(c => c.Id == id))
            .Concat(view.Columns.OrderBy(c => c.Order).Select(c => c.Id)).Distinct(StringComparer.Ordinal);

    // Znaczniki i dostępność pozycji „Kolumny” według bieżącego widoku (ostatniej widocznej kolumny nie da się ukryć).
    private void SyncColumnItems()
    {
        if (columnsMenu == null || View is not { } view) return;
        var visible = view.VisibleColumns.ToHashSet(StringComparer.Ordinal);
        foreach (var item in columnsMenu.Items.OfType<MenuItem>())
        {
            if (item.Tag is not string column || view.Columns.FirstOrDefault(c => c.Id == column) is not { } definition) continue;
            var shown = visible.Contains(column);
            item.IsChecked = shown;
            item.IsEnabled = !shown || definition.CanHide && visible.Count > 1;
            ToolTip.SetTip(item, definition.CanHide ? definition.Hint : "Kolumna obowiązkowa — zawsze widoczna");
        }
    }

    // Zdarzenie z wiersza listy (nie z pola edycji komórki ani innego pola tekstowego).
    private ListBox? RowsList(RoutedEventArgs e) =>
        e.Source is Visual source && body.Content is ListBox list && list.IsVisualAncestorOf(source) &&
        !source.GetSelfAndVisualAncestors().TakeWhile(v => v != list).Any(v => v is TextBox or ComboBox) ? list : null;

    private TableCells? SelectedCells(ListBox list) => list.SelectedIndex >= 0 && list.ContainerFromIndex(list.SelectedIndex) is { } row
        ? row.GetVisualDescendants().OfType<TableCells>().FirstOrDefault() : null;

    private string? Current() => Columns is { Length: > 0 } columns
        ? columns.Any(c => c.Id == CurrentColumn) ? CurrentColumn : columns[0].Id : null;

    private void MoveCurrent(int step)
    {
        if (Columns is not { Length: > 0 } columns) return;
        var index = Math.Clamp(Array.FindIndex(columns, c => c.Id == Current()) + step, 0, columns.Length - 1);
        CurrentColumn = columns[index].Id;
        // Przewinięcie, żeby aktywna komórka była widoczna.
        var left = columns.Take(index).Sum(c => c.Width ?? TableLayouts.DefaultWidth(c)); var width = columns[index].Width ?? TableLayouts.DefaultWidth(columns[index]);
        if (left < body.Offset.X) body.Offset = new Vector(left, 0);
        else if (left + width > body.Offset.X + body.Viewport.Width) body.Offset = new Vector(left + width - body.Viewport.Width, 0);
    }

    private void RowsKeyDown(object? sender, KeyEventArgs e)
    {
        if (RowsList(e) is not { } list) return;
        if (e.KeyModifiers != KeyModifiers.None) return;
        if (e.Key is Key.Left or Key.Right) { MoveCurrent(e.Key == Key.Left ? -1 : 1); e.Handled = true; }
        else if (e.Key == Key.F2 && Current() is { } column && SelectedCells(list)?.BeginEdit(column) == true) e.Handled = true;
    }

    private void RowsTextInput(object? sender, TextInputEventArgs e)
    {
        if (string.IsNullOrEmpty(e.Text) || char.IsControl(e.Text[0]) || RowsList(e) is not { } list || Current() is not { } column) return;
        if (SelectedCells(list)?.BeginEdit(column, e.Text) == true) e.Handled = true;
    }

    // Po zatwierdzeniu komórki z klawiatury: kursor na ten sam albo sąsiedni wiersz / kolumnę.
    // ADR-079: Tab / Shift+Tab przechodzi do następnej / poprzedniej komórki edytowalnej tego wiersza (pomija
    // kolumny tylko do odczytu i zablokowane) i od razu ją edytuje — kolejne pola wpisuje się bez myszy.
    internal void AfterCellEdit(TableCells cells, TableCells.Move move)
    {
        if (body.Content is not ListBox list) return;
        string? nextEditable = null;
        if (move is TableCells.Move.Left or TableCells.Move.Right)
        {
            var step = move == TableCells.Move.Left ? -1 : 1;
            nextEditable = NextEditable(cells, step);
            if (nextEditable == null) MoveCurrent(step);
            else MoveCurrent(Array.FindIndex(Columns!, c => c.Id == nextEditable) - Array.FindIndex(Columns!, c => c.Id == Current()));
        }
        var index = list.SelectedIndex;
        if (move == TableCells.Move.Up && index > 0) list.SelectedIndex = index - 1;
        if (move == TableCells.Move.Down && index >= 0 && index < list.ItemCount - 1) list.SelectedIndex = index + 1;
        Avalonia.Threading.Dispatcher.UIThread.Post(() =>
        {
            if (list.SelectedIndex >= 0) list.ScrollIntoView(list.SelectedIndex);
            if (list.SelectedIndex >= 0 && list.ContainerFromIndex(list.SelectedIndex) is { } row) row.Focus(NavigationMethod.Directional);
            else cells.Focus();
            if (nextEditable != null) SelectedCells(list)?.BeginEdit(nextEditable);
        });
    }

    private string? NextEditable(TableCells cells, int step)
    {
        if (Columns is not { Length: > 0 } columns || cells.Value is not { } row || cells.EditableColumns is not { Length: > 0 } editable) return null;
        for (var i = Array.FindIndex(columns, c => c.Id == Current()) + step; i >= 0 && i < columns.Length; i += step)
            if (editable.Contains(columns[i].Id, StringComparer.Ordinal) && cells.CellLock?.Invoke(row, columns[i].Id) == null) return columns[i].Id;
        return null;
    }

    // ADR-079: lokalne stany walidacji komórek (wartość, której nie dało się wysłać do zapisu) — klucz MainViewModel.CellKey.
    // Trzyma je tabela, nie wiersz: wiersze są tworzone na nowo przy przewijaniu i odświeżeniu, a błąd ma zostać.
    private Dictionary<string, TableCellState> localStates = new(StringComparer.Ordinal);
    public bool HasLocalCellStates => localStates.Count > 0;
    public TableCellState? LocalCellState(string key) => localStates.GetValueOrDefault(key);
    public void SetLocalCellState(string key, TableCellState? state)
    {
        if (key.Length == 0) return;
        if (state == null) localStates.Remove(key); else localStates[key] = state;
    }
    // Zmiana firmy, wylogowanie — wiersze innej bazy mogą mieć te same identyfikatory.
    public void ClearLocalCellStates()
    {
        if (localStates.Count == 0) return;
        localStates = new(StringComparer.Ordinal);
        foreach (var row in body.GetVisualDescendants().OfType<TableCells>()) row.Refresh();
    }

    // Pionowe przewijanie należy do listy wierszy (jej własny ScrollViewer), nie do nagłówka.
    private void RowsScrolled(object? sender, ScrollChangedEventArgs e)
    {
        if (e.Source is not ScrollViewer rows || rows == body || rows == heading || rows.Extent.Height <= 0) return;
        if (e.OffsetDelta.Y == 0 && e.ExtentDelta.Y == 0 && e.ViewportDelta.Y == 0) return;
        if (rows.Offset.Y + rows.Viewport.Height >= rows.Extent.Height - RowHeight * 5) MoreRowsRequested?.Invoke(this, EventArgs.Empty);
    }

    private void ApplyZoom()
    {
        var value = TableZoomLevels.Normalize(Zoom);
        scaled.LayoutTransform = new ScaleTransform(value / 100d, value / 100d);
    }

    protected override void OnPropertyChanged(AvaloniaPropertyChangedEventArgs change)
    {
        base.OnPropertyChanged(change);
        if (change.Property == ColumnsProperty) cells.Columns = Columns;
        if (change.Property == RowsProperty) body.Content = Rows;
        if (change.Property == HeaderBackgroundProperty) header.Background = HeaderBackground;
        if (change.Property == HeaderInsetProperty) cells.Margin = new Thickness(HeaderInset, 0, 0, 0);
        if (change.Property == ZoomProperty) ApplyZoom();
        if (change.Property == ShowZoomProperty) zoomBar.IsVisible = ShowZoom;
        if (change.Property == SortProperty) cells.Sort = Sort;
        if (change.Property == FiltersProperty) cells.Filters = Filters;
        if (change.Property == ViewProperty) SyncColumnItems();
        if (change.Property == AutoFilterOffProperty || change.Property == TableIdProperty) cells.Filterable = IsAutoFilterOn;
    }
}
