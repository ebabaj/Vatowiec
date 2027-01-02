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

public sealed class CellFilterEventArgs(TableColumn column, object row) : EventArgs
{
    public TableColumn Column { get; } = column;
    public object Row { get; } = row;
}

// ADR-079 §9: polecenia z menu nagłówka tabeli (ptaszki kolumn, autofiltr, układ domyślny) — zdarzenie bąbelkowe,
// obsługuje je raz okno (MainWindow) dla wszystkich tabel.
public enum TableMenuAction { Column, AutoFilter, SortOnDoubleClick, ResetMine, SaveInstallation, ResetInstallation, SaveSheet, OwnFields }
public sealed class TableMenuEventArgs(RoutedEvent routedEvent, string tableId, TableMenuAction action, string? columnId = null, bool on = false)
    : RoutedEventArgs(routedEvent)
{
    public string TableId { get; } = tableId;
    public TableMenuAction Action { get; } = action;
    public string? ColumnId { get; } = columnId;
    public bool On { get; } = on;
}

// ADR-079 §16: wynik kopiowania komórki (zdarzenie bąbelkowe, komunikat pokazuje okno). Copied — schowek ma nową wartość.
public sealed class TableCellCopiedEventArgs(TableColumn column, bool copied, bool empty) : RoutedEventArgs(ConfigurableTable.CellCopiedEvent)
{
    public TableColumn Column { get; } = column;
    public bool Copied { get; } = copied;
    public bool WasEmpty { get; } = empty;
}

// ADR-057: wspólna tabela. Nagłówek (prawy przycisk — kolumny i ustawienia widoku,
// przeciąganie — szerokość i kolejność), wiersze o stałej wysokości i suwak powiększenia.
public sealed class ConfigurableTable : Grid
{
    public const double RowHeight = 28;
    // ADR-092 §3.2: tabela szczegółów pod listą — zmiana jej zawartości nie zabiera kursora z listy (przechodzi się do niej F6).
    public bool IsDetails { get => isDetails; set { isDetails = value; card.Classes.Set("surfaceCard", !value); } }
    private bool isDetails;
    private readonly Border card = new();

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
    // ADR-079 §18: sortowanie dwuklikiem nagłówka — jeden wybór użytkownika dla wszystkich tabel, ustawiany na oknie.
    public static readonly AttachedProperty<bool> SortOnDoubleClickProperty =
        AvaloniaProperty.RegisterAttached<ConfigurableTable, Control, bool>("SortOnDoubleClick", inherits: true);
    public static bool GetSortOnDoubleClick(Control control) => control.GetValue(SortOnDoubleClickProperty);
    public static void SetSortOnDoubleClick(Control control, bool value) => control.SetValue(SortOnDoubleClickProperty, value);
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
    // Poziomy suwak nie chowa się, więc motyw Fluent kładzie go pod wierszami, a nie na nich — chowany suwak
    // zasłaniał ostatni wiersz (uwaga użytkownika wydania 0.1.5).
    private readonly ScrollViewer body = new()
    {
        HorizontalScrollBarVisibility = ScrollBarVisibility.Auto,
        VerticalScrollBarVisibility = ScrollBarVisibility.Disabled,
        AllowAutoHide = false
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
    public ContextMenu? OpenedCellMenu { get; private set; }
    public event EventHandler<ColumnLayoutEventArgs>? LayoutPreview;
    public event EventHandler<ColumnLayoutEventArgs>? LayoutCommitted;
    public event EventHandler<ColumnSortEventArgs>? SortRequested;
    // Wiersze przewinięte blisko końca — czas doczytać kolejną porcję.
    public event EventHandler? MoreRowsRequested;
    public event EventHandler<ColumnFilterEventArgs>? FilterRequested;
    public event EventHandler? ClearFiltersRequested;

    // ADR-079 §17: przycisk usuwania filtrów tej tabeli jest na pasku ekranu (WorkScreen); inaczej tabela pokazuje własny, dopóki ma filtry.
    private readonly TableFiltersButton ownFilters = new() { HorizontalAlignment = HorizontalAlignment.Left, Margin = new Thickness(4) };
    private readonly Panel ownFiltersRow = new() { IsVisible = false };
    private WorkScreen? screen;
    public bool HasSharedFiltersButton { get => hasSharedFilters; internal set { hasSharedFilters = value; ShowOwnFilters(); } }
    private bool hasSharedFilters;
    private void ShowOwnFilters() => ownFiltersRow.IsVisible = !hasSharedFilters && Filters is { Length: > 0 };
    public void ClearFilters() => ClearFiltersRequested?.Invoke(this, EventArgs.Empty);

    public ConfigurableTable()
    {
        RowDefinitions = new RowDefinitions("Auto,*,Auto");
        ownFilters.Table = this;
        ownFiltersRow.Children.Add(ownFilters);
        Children.Add(ownFiltersRow);
        heading.Content = cells;
        header = new Grid();
        header.Classes.Add("tableHeader");
        header.Children.Add(heading);
        var insertion = new Border { Width = 2, IsVisible = false, IsHitTestVisible = false, HorizontalAlignment = HorizontalAlignment.Left };
        insertion.Bind(Border.BackgroundProperty, insertion.GetResourceObservable("AppAccentBrush"));
        var line = new Border { IsHitTestVisible = false };
        line.Classes.Add("tableHeaderLine");
        header.Children.Add(line);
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
        cells.SortsOnDoubleClick = GetSortOnDoubleClick(this);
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
        // Lista jest białą kartą o zaokrąglonych rogach; tabela szczegółów leży już na karcie szczegółów.
        var clip = new Border { Child = scaled };
        clip.Classes.Add("surfaceClip");
        card.Child = clip;
        card.Classes.Add("surfaceCard");
        SetRow(card, 1);
        Children.Add(card);

        // ADR-079: powiększenie tabel jest jedno — suwak w pasku stanu okna (makieta właściciela). Własny suwak tabeli
        // (ShowZoom) tylko dla tabeli poza oknem głównym.
        zoomBar.Bind(TableZoomBar.ZoomProperty, new Avalonia.Data.Binding(nameof(Zoom)) { Source = this, Mode = Avalonia.Data.BindingMode.TwoWay });
        SetRow(zoomBar, 2);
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
        AddHandler(PointerPressedEvent, (_, _) => tabOrigin = null, RoutingStrategies.Tunnel, handledEventsToo: true);
        // ADR-092 §3.3: klawisz menu i Shift+F10 na wierszu otwierają menu kolumn (nagłówek nie przyjmuje fokusu).
        AddHandler(ContextRequestedEvent, (_, e) =>
        {
            if (RowsList(e) is null) return;
            if (!e.TryGetPosition(this, out Point _)) { e.Handled = true; OpenHeaderMenu(showColumns: true); }
            else if ((e.Source as Visual)?.FindAncestorOfType<ListBoxItem>(true) is { } row) { e.Handled = true; OpenCellMenu(row, e.Source as Visual); }
        });
        body.ScrollChanged += (_, _) => { heading.Offset = new Vector(body.Offset.X, 0); KeepRowsBarInView(); };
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

    // ADR-079 §16: prawy przycisk na wierszu — „Kopiuj wartość” wskazanej komórki i pozycje ekranu dla tego wiersza.
    public const string CopyLabel = "Kopiuj wartość";
    internal Func<object, IEnumerable<MenuItem>>? RowMenu { get; set; }
    // ADR-079 §19: „tylko wiersze z tą wartością” — ta sama droga co lejek kolumny (na serwerze, gdy lista przychodzi porcjami).
    public const string FilterLabel = "Filtruj według tej wartości";
    public event EventHandler<CellFilterEventArgs>? CellFilterRequested;
    private void OpenCellMenu(ListBoxItem row, Visual? source)
    {
        // Kolumnę ustawiło już naciśnięcie przycisku na komórce; za ostatnią kolumną nie ma czego kopiować.
        var column = source?.FindAncestorOfType<TableCells>(true) is { } cells && source != cells ? Columns?.FirstOrDefault(c => c.Id == CurrentColumn) : null;
        var rowCells = row.GetVisualDescendants().OfType<TableCells>().FirstOrDefault();
        var text = column is null ? null : rowCells?.TextToCopy(column);
        var copy = new MenuItem { Header = CopyLabel, InputGesture = new KeyGesture(Key.C, KeyModifiers.Control), IsEnabled = text is not null };
        AutomationProperties.SetAutomationId(copy, "CopyCellValue");
        copy.Click += (_, _) => { if (text is not null) Copy(column!, text); };
        OpenedCellMenu = new ContextMenu();
        OpenedCellMenu.Items.Add(copy);
        if (IsAutoFilterOn && CellFilterRequested is { } requested && rowCells?.Value is { } shown)
        {
            // Wartość odrzucona przy zapisie nie jest wartością wiersza — nie ma według czego filtrować.
            var filter = new MenuItem { Header = FilterLabel, IsEnabled = column is { Searchable: true } && text is not null && !rowCells.ShowsFailed(column) };
            AutomationProperties.SetAutomationId(filter, "FilterByCellValue");
            filter.Click += (_, _) => requested(this, new(column!, shown));
            OpenedCellMenu.Items.Add(filter);
        }
        foreach (var item in row.DataContext is { } value ? RowMenu?.Invoke(value) ?? [] : []) OpenedCellMenu.Items.Add(item);
        OpenedCellMenu.Open(this);
    }

    public static readonly RoutedEvent<TableCellCopiedEventArgs> CellCopiedEvent =
        RoutedEvent.Register<ConfigurableTable, TableCellCopiedEventArgs>("CellCopied", RoutingStrategies.Bubble);
    // Zapis do schowka; testy podstawiają własny.
    public Func<string, Task<bool>>? ClipboardWriter { get; set; }

    // Zajęty schowek jest ponawiany do sekundy. Skrót naciśnięty w tym czasie nie ściga się z poprzednim: na końcu w schowku jest
    // ostatnio wskazana komórka i tylko jej dotyczy komunikat.
    private static (ConfigurableTable Table, TopLevel? Window, TableColumn Column, string Text)? toCopy;
    private static bool copying;
    internal void Copy(TableColumn column, string text)
    {
        toCopy = (this, TopLevel.GetTopLevel(this), column, text);
        if (!copying) UiActions.Run(CopyLatest, _ => RaiseEvent(new TableCellCopiedEventArgs(column, false, text.Length == 0)));
    }
    private static async Task CopyLatest()
    {
        copying = true;
        try
        {
            while (toCopy is { } cell)
            {
                toCopy = null;
                var copied = await (cell.Table.ClipboardWriter?.Invoke(cell.Text) ?? ClipboardText.Write(cell.Window, cell.Text));
                if (toCopy is null) cell.Table.RaiseEvent(new TableCellCopiedEventArgs(cell.Column, copied, cell.Text.Length == 0));
            }
        }
        finally { copying = false; }
    }

    private bool CopyCurrent(ListBox list)
    {
        if (CurrentRow(list) is not (>= 0 and var index) || Columns?.FirstOrDefault(c => c.Id == Current()) is not { } column) return false;
        if (list.ContainerFromIndex(index) is null) list.ScrollIntoView(index); // wiersz przewinięty poza widok
        if (SelectedCells(list)?.TextToCopy(column) is not { } text) return false;
        Copy(column, text);
        return true;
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
        // ADR-089 §14: pola własne definiuje administrator instalacji — stąd wprost do pól tej kartoteki.
        if (GetCanSetInstallationLayout(this) && OwnColumns.PlaceOf(TableId) is { } place)
            menu.Items.Add(Command("Zarządzaj polami własnymi…", id + "OwnFields", TableMenuAction.OwnFields,
                $"Otwiera Ustawienia instalacji → Pola własne z polami miejsca „{OwnFieldPlaces.Label(place)}”. „Zamknij” wraca tutaj"));
        var autoFilter = new MenuItem { Header = "Autofiltr", ToggleType = MenuItemToggleType.CheckBox, IsChecked = IsAutoFilterOn };
        AutomationProperties.SetAutomationId(autoFilter, id + "AutoFilter");
        ToolTip.SetTip(autoFilter, "Lejki filtrów w nagłówku; wyłączenie usuwa filtry tej tabeli");
        autoFilter.Click += (_, _) => RaiseEvent(new TableMenuEventArgs(TableMenuEvent, TableId, TableMenuAction.AutoFilter, on: !IsAutoFilterOn));
        menu.Items.Add(autoFilter);
        var clear = new MenuItem { Header = "Usuń wszystkie filtry", IsEnabled = Filters is { Length: > 0 } };
        AutomationProperties.SetAutomationId(clear, id + "ClearFilters");
        clear.Click += (_, _) => ClearFilters();
        menu.Items.Add(clear);
        var doubleClick = GetSortOnDoubleClick(this);
        var sorting = new MenuItem { Header = "Sortuj dwuklikiem", ToggleType = MenuItemToggleType.CheckBox, IsChecked = doubleClick };
        AutomationProperties.SetAutomationId(sorting, id + "SortOnDoubleClick");
        ToolTip.SetTip(sorting, "Dotyczy wszystkich tabel. Z ptaszkiem tabelę sortuje dwuklik nagłówka, bez ptaszka — jedno kliknięcie. Shift dodaje kolejny poziom sortowania");
        sorting.Click += (_, _) => RaiseEvent(new TableMenuEventArgs(TableMenuEvent, TableId, TableMenuAction.SortOnDoubleClick, on: !doubleClick));
        menu.Items.Add(sorting);
        menu.Items.Add(new Separator());
        menu.Items.Add(Command("Zapisz do arkusza (XLSX)", id + "SaveSheet", TableMenuAction.SaveSheet,
            "Widoczne kolumny i wszystkie wiersze tabeli z jej filtrami i kolejnością — plik dla LibreOffice, OpenOffice i Excela"));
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

    // Bieżący wiersz: z fokusem (przy kilku zaznaczonych to ostatnio wskazany), inaczej pierwszy zaznaczony.
    private static int CurrentRow(ListBox list, TableCells? cells = null)
    {
        var row = cells?.FindAncestorOfType<ListBoxItem>() ?? list.GetRealizedContainers().FirstOrDefault(x => x.IsKeyboardFocusWithin);
        var index = row is null ? -1 : list.IndexFromContainer(row);
        return index >= 0 && list.Selection.IsSelected(index) ? index : list.SelectedIndex;
    }
    private TableCells? SelectedCells(ListBox list) => CurrentRow(list) is >= 0 and var index && list.ContainerFromIndex(index) is { } row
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

    // ADR-092 §3.5: klawiatura jak w Excelu. Enter / Shift+Enter — wiersz niżej / wyżej (po serii Tabów w kolumnie, od której ją
    // zaczęto), Tab / Shift+Tab — następna / poprzednia komórka edytowalna, także w sąsiednim wierszu. Rekord otwiera Ctrl+O (TableKeys).
    private string? tabOrigin;
    // §11.22: wiersz wypełniany krok po kroku — Enter prowadzi do następnego pola, które musi wpisać użytkownik (null — zwykłe przejście); Tab chodzi po wszystkich.
    internal Func<object, string, string?>? NextToFill { get; set; }

    private void RowsKeyDown(object? sender, KeyEventArgs e)
    {
        // Zaznaczony fragment w otwartej komórce kopiuje samo pole tekstowe (RowsList go pomija).
        if (TableKeys.IsCopy(e) && (RowsList(e) ?? (e.Source == body.Content ? body.Content as ListBox : null)) is { } copied) { e.Handled = CopyCurrent(copied); return; }
        if (RowsList(e) is not { } list) return;
        if ((e.Key is Key.Enter or Key.Tab) && (e.KeyModifiers is KeyModifiers.None or KeyModifiers.Shift))
        {
            e.Handled = true;
            var back = e.KeyModifiers == KeyModifiers.Shift;
            Go(list, Plan(SelectedCells(list), e.Key == Key.Enter ? back ? TableCells.Move.EnterBack : TableCells.Move.Enter
                : back ? TableCells.Move.Previous : TableCells.Move.Next));
            return;
        }
        if (e.KeyModifiers != KeyModifiers.None) return;
        if (e.Key is Key.Up or Key.Down or Key.Left or Key.Right) tabOrigin = null;
        if (e.Key is Key.Left or Key.Right) { MoveCurrent(e.Key == Key.Left ? -1 : 1); e.Handled = true; }
        else if (e.Key == Key.F2 && Current() is { } column && SelectedCells(list)?.BeginEdit(column) == true) e.Handled = true;
        else if (e.Key == Key.Delete && Current() is { } cleared && SelectedCells(list)?.Clear(cleared) == true) e.Handled = true;
    }

    private void RowsTextInput(object? sender, TextInputEventArgs e)
    {
        if (string.IsNullOrEmpty(e.Text) || char.IsControl(e.Text[0]) || RowsList(e) is not { } list || Current() is not { } column) return;
        if (SelectedCells(list)?.BeginEdit(column, e.Text) == true) e.Handled = true;
    }

    // Cel przejścia wyznaczony przed zapisem: wiersz (rekord, a gdy zniknie z listy — miejsce) i kolumna. Zapis może zmienić
    // kolejność albo treść listy, a kursor ma trafić do wiersza, który użytkownik widział jako następny.
    internal readonly record struct CellTarget(object? Row, int Index, string? Column, bool Stays = false);

    internal CellTarget Plan(TableCells? cells, TableCells.Move move)
    {
        if (body.Content is not ListBox list || Columns is not { Length: > 0 } columns) return default;
        var row = CurrentRow(list, cells); var column = Array.FindIndex(columns, c => c.Id == Current());
        if (move == TableCells.Move.Enter && row >= 0 && column >= 0 && list.Items[row] is { } filled && NextToFill?.Invoke(filled, columns[column].Id) is { } wanted &&
            Array.FindIndex(columns, c => c.Id == wanted) is var place and >= 0) { tabOrigin = null; return new(filled, row, columns[place].Id); }
        switch (move)
        {
            case TableCells.Move.Enter or TableCells.Move.EnterBack:
                var next = row + (move == TableCells.Move.Enter ? 1 : -1);
                if (next >= 0 && next < list.ItemCount)
                {
                    row = next;
                    if (tabOrigin is { } origin && Array.FindIndex(columns, c => c.Id == origin) is var start and >= 0) column = start;
                }
                tabOrigin = null;
                break;
            case TableCells.Move.Next or TableCells.Move.Previous:
                tabOrigin ??= columns[column].Id;
                if (NextCell(list, cells, columns, Math.Max(row, 0), column, move == TableCells.Move.Next ? 1 : -1) is { } found) (row, column) = found;
                break;
            case TableCells.Move.Up when row > 0: row--; tabOrigin = null; break;
            case TableCells.Move.Down when row < list.ItemCount - 1: row++; tabOrigin = null; break;
            case TableCells.Move.Left when column > 0: column--; tabOrigin = null; break;
            case TableCells.Move.Right when column < columns.Length - 1: column++; tabOrigin = null; break;
        }
        return new(row >= 0 && row < list.ItemCount ? list.Items[row] : null, row, columns[column].Id, move is TableCells.Move.Stay or TableCells.Move.Fill);
    }

    // Tab pomija komórki tylko do odczytu i zablokowane; w tabeli bez kolumn edytowalnych przechodzi po wszystkich.
    private static (int Row, int Column)? NextCell(ListBox list, TableCells? cells, TableColumn[] columns, int row, int column, int step)
    {
        var editable = cells?.EditableColumns is { Length: > 0 } ids ? ids.ToHashSet(StringComparer.Ordinal) : null;
        if (editable != null && !columns.Any(c => editable.Contains(c.Id))) editable = null;
        while (true)
        {
            column += step;
            if (column < 0 || column >= columns.Length) { row += step; column = step > 0 ? 0 : columns.Length - 1; }
            if (row < 0 || row >= list.ItemCount) return null;
            if (editable == null || editable.Contains(columns[column].Id) && list.Items[row] is { } item && cells!.CellLock?.Invoke(item, columns[column].Id) == null)
                return (row, column);
        }
    }

    // ADR-092 §11.19: nowy wiersz tabeli — kursor w jego pierwszej pustej komórce, którą można wpisać.
    internal void GoToFirstEmpty(object row, IReadOnlyCollection<string> editable, Func<object, string, string?>? locked, string? wanted = null)
    {
        if (body.Content is not ListBox list || Columns is not { Length: > 0 } columns) return;
        bool Open(TableColumn c) => editable.Contains(c.Id) && locked?.Invoke(row, c.Id) is null;
        var column = columns.FirstOrDefault(c => c.Id == wanted) ?? columns.FirstOrDefault(c => Open(c) && TableCells.Cell(row, c.Id) is null or "") ?? columns.FirstOrDefault(Open) ?? columns[0];
        Go(list, new(row, list.Items.IndexOf(row), column.Id));
    }

    // Po zatwierdzeniu komórki albo przejściu klawiszem: zaznaczony wiersz, aktywna kolumna i fokus na wierszu. Kolejna komórka
    // jest zaznaczona, a nie otwarta do edycji — pisanie od razu zastępuje jej treść (jak w Excelu).
    internal void Go(TableCells? cells, CellTarget target) { if (body.Content is ListBox list) Go(list, target, cells); }
    private void Go(ListBox list, CellTarget target, TableCells? cells = null)
    {
        if (target.Column != null && Columns is { } columns)
            MoveCurrent(Array.FindIndex(columns, c => c.Id == target.Column) - Array.FindIndex(columns, c => c.Id == Current()));
        var place = -1;
        if (list.ItemCount > 0 && target.Index >= 0)
        {
            place = target.Row == null ? -1 : list.Items.IndexOf(target.Row);
            if (place < 0) place = Math.Min(target.Index, list.ItemCount - 1);
            // Ta sama komórka nie zwija zaznaczenia kilku wierszy.
            if (!target.Stays || !list.Selection.IsSelected(place)) list.SelectedIndex = place;
        }
        Avalonia.Threading.Dispatcher.UIThread.Post(() =>
        {
            var index = target.Stays && place >= 0 && list.Selection.IsSelected(place) ? place : list.SelectedIndex;
            if (index >= 0) list.ScrollIntoView(index);
            if (index >= 0 && list.ContainerFromIndex(index) is { } row) row.Focus(NavigationMethod.Directional);
            else cells?.Focus();
        });
    }

    // §11.22: zapis komórki podmienia wiersz (TableRows.Replace) — kursor i otwarta komórka przechodzą do nowego wiersza, zanim program
    // obsłuży następny klawisz.
    protected override void OnAttachedToVisualTree(VisualTreeAttachmentEventArgs e) { base.OnAttachedToVisualTree(e); screen = this.FindAncestorOfType<WorkScreen>(); screen?.AddTable(this); TableRows.Replacing += RowReplacing; TableRows.Refreshed += RowsRefreshed; }
    protected override void OnDetachedFromVisualTree(VisualTreeAttachmentEventArgs e) { base.OnDetachedFromVisualTree(e); screen?.RemoveTable(this); screen = null; TableRows.Replacing -= RowReplacing; TableRows.Refreshed -= RowsRefreshed; }
    private void RowsRefreshed(object rows, object current)
    {
        if (body.Content is ListBox list && ReferenceEquals(list.ItemsSource, rows) && list.SelectedItem != current && list.Items.Contains(current)) list.SelectedItem = current;
    }
    private void RowReplacing(object rows, int index)
    {
        if (body.Content is not ListBox list || !ReferenceEquals(list.ItemsSource, rows) || list.ContainerFromIndex(index) is not { IsKeyboardFocusWithin: true } old) return;
        var draft = old.GetVisualDescendants().OfType<TableCells>().FirstOrDefault()?.Suspend();
        Avalonia.Threading.Dispatcher.UIThread.Post(() =>
        {
            if (TopLevel.GetTopLevel(list)?.FocusManager?.GetFocusedElement() is Visual focused && focused.IsEffectivelyVisible && !list.IsVisualAncestorOf(focused)) return;
            if (list.ContainerFromIndex(index) is not { } row) return;
            if (draft is null || row.GetVisualDescendants().OfType<TableCells>().FirstOrDefault()?.Resume(draft) != true) row.Focus(NavigationMethod.Directional);
        }, Avalonia.Threading.DispatcherPriority.Loaded);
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

    // Lista wierszy ma szerokość wszystkich kolumn, więc jej pionowy suwak leżałby przy ostatniej kolumnie — w wąskim oknie
    // poza ekranem. Suwak przesuwamy o tę część listy, która wystaje z prawej strony widoku.
    private ScrollBar? rowsBar;
    private void KeepRowsBarInView()
    {
        if (body.Content is not ListBox { Scroll: ScrollViewer rows }) return;
        if (rowsBar?.TemplatedParent != rows)
            rowsBar = rows.GetVisualDescendants().OfType<ScrollBar>().FirstOrDefault(x => x.TemplatedParent == rows && x.Orientation == Orientation.Vertical);
        if (rowsBar is null) return;
        var hidden = Math.Max(0, body.Extent.Width - body.Viewport.Width - body.Offset.X);
        rowsBar.RenderTransform = hidden > 0 ? new TranslateTransform(-hidden, 0) : null;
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
        if (change.Property == FiltersProperty) { cells.Filters = Filters; ShowOwnFilters(); }
        if (change.Property == ViewProperty) SyncColumnItems();
        if (change.Property == AutoFilterOffProperty || change.Property == TableIdProperty) cells.Filterable = IsAutoFilterOn;
        if (change.Property == SortOnDoubleClickProperty) cells.SortsOnDoubleClick = GetSortOnDoubleClick(this);
    }
}
