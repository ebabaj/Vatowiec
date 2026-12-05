using Avalonia;
using Avalonia.Automation;
using Avalonia.Controls;
using Avalonia.Controls.Primitives;
using Avalonia.Interactivity;
using Avalonia.Layout;
using Avalonia.Media;
using Avalonia.Metadata;
using Avalonia.Styling;
using Vatowiec.Desktop.Services;
using Vatowiec.SharedContracts;

namespace Vatowiec.Desktop;

public sealed class ColumnVisibilityEventArgs(string columnId, bool visible) : EventArgs
{
    public string ColumnId { get; } = columnId;
    public bool Visible { get; } = visible;
}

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

// ADR-057: wspólna tabela. Nagłówek (prawy przycisk — kolumny i ustawienia widoku,
// przeciąganie — szerokość i kolejność), wiersze o stałej wysokości i suwak powiększenia.
public sealed class ConfigurableTable : Grid
{
    public const double RowHeight = 50;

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
    public static readonly StyledProperty<double> ZoomProperty =
        AvaloniaProperty.Register<ConfigurableTable, double>(nameof(Zoom), TableZoomLevels.Default,
            defaultBindingMode: Avalonia.Data.BindingMode.TwoWay);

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
    private readonly Slider zoom = new()
    {
        Minimum = TableZoomLevels.Minimum,
        Maximum = TableZoomLevels.Maximum,
        TickFrequency = TableZoomLevels.Step,
        IsSnapToTickEnabled = true,
        SmallChange = TableZoomLevels.Step,
        LargeChange = 10,
        Width = 140,
        VerticalAlignment = VerticalAlignment.Center
    };
    private readonly Button zoomReset = new() { MinWidth = 56, Padding = new Thickness(6, 2) };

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
    public event EventHandler<RoutedEventArgs>? ConfigureColumns;
    public event EventHandler<ColumnLayoutEventArgs>? LayoutPreview;
    public event EventHandler<ColumnLayoutEventArgs>? LayoutCommitted;
    public event EventHandler<ColumnVisibilityEventArgs>? ColumnVisibilityChanged;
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
        cells.Filterable = true;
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

        var minus = new Button { Content = "−", Width = 28, Padding = new Thickness(0, 2) };
        var plus = new Button { Content = "+", Width = 28, Padding = new Thickness(0, 2) };
        AutomationProperties.SetName(minus, "Pomniejsz tabelę"); AutomationProperties.SetName(plus, "Powiększ tabelę");
        AutomationProperties.SetName(zoom, "Powiększenie tabeli"); AutomationProperties.SetName(zoomReset, "Powiększenie 100%");
        ToolTip.SetTip(zoomReset, "Przywróć 100%");
        minus.Click += (_, _) => Zoom = TableZoomLevels.Normalize(Zoom - TableZoomLevels.Step);
        plus.Click += (_, _) => Zoom = TableZoomLevels.Normalize(Zoom + TableZoomLevels.Step);
        zoomReset.Click += (_, _) => Zoom = TableZoomLevels.Default;
        zoom.ValueChanged += (_, e) => { if (Math.Abs(e.NewValue - Zoom) > 0.01) Zoom = TableZoomLevels.Normalize(e.NewValue); };
        var zoomBar = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 4, HorizontalAlignment = HorizontalAlignment.Right, Margin = new Thickness(0, 4, 0, 0) };
        zoomBar.Children.Add(minus); zoomBar.Children.Add(zoom); zoomBar.Children.Add(plus); zoomBar.Children.Add(zoomReset);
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
                new Setter(HeightProperty, RowHeight), new Setter(MinHeightProperty, RowHeight)
            }
        });
        body.ScrollChanged += (_, _) => heading.Offset = new Vector(body.Offset.X, 0);
        heading.ScrollChanged += (_, _) =>
        {
            if (Math.Abs(body.Offset.X - heading.Offset.X) > 0.01) body.Offset = new Vector(heading.Offset.X, 0);
        };
    }

    // Menu prawego przycisku na nagłówku: widoczność kolumn (od razu) i pełne ustawienia widoku.
    private ContextMenu HeaderMenu()
    {
        var menu = new ContextMenu();
        var columns = new MenuItem { Header = "Kolumny" };
        AutomationProperties.SetAutomationId(columns, (SettingsId ?? TableId) + "Menu");
        if (View is { } view)
        {
            var visible = view.VisibleColumns.ToHashSet(StringComparer.Ordinal);
            var order = view.ColumnOrder ?? view.Columns.OrderBy(c => c.Order).Select(c => c.Id).ToArray();
            foreach (var column in order.Select(id => view.Columns.FirstOrDefault(c => c.Id == id)).OfType<TableColumn>())
            {
                var shown = visible.Contains(column.Id);
                var item = new MenuItem
                {
                    Header = column.Label,
                    ToggleType = MenuItemToggleType.CheckBox,
                    IsChecked = shown,
                    IsEnabled = !shown || (column.CanHide && visible.Count > 1)
                };
                item.Click += (_, _) => ColumnVisibilityChanged?.Invoke(this, new(column.Id, !shown));
                columns.Items.Add(item);
            }
        }
        menu.Items.Add(columns);
        var clear = new MenuItem { Header = "Usuń wszystkie filtry", IsEnabled = Filters is { Length: > 0 } };
        AutomationProperties.SetAutomationId(clear, (SettingsId ?? TableId) + "ClearFilters");
        clear.Click += (_, _) => ClearFiltersRequested?.Invoke(this, EventArgs.Empty);
        menu.Items.Add(clear);
        menu.Items.Add(new Separator());
        var settings = new MenuItem { Header = "Ustawienia widoku…" };
        if (SettingsId != null) AutomationProperties.SetAutomationId(settings, SettingsId);
        if (SettingsLabel != null) AutomationProperties.SetName(settings, SettingsLabel);
        settings.Click += (_, e) => ConfigureColumns?.Invoke(this, e);
        menu.Items.Add(settings);
        return menu;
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
        if (Math.Abs(zoom.Value - value) > 0.01) zoom.Value = value;
        zoomReset.Content = $"{value}%";
    }

    protected override void OnPropertyChanged(AvaloniaPropertyChangedEventArgs change)
    {
        base.OnPropertyChanged(change);
        if (change.Property == ColumnsProperty) cells.Columns = Columns;
        if (change.Property == RowsProperty) body.Content = Rows;
        if (change.Property == HeaderBackgroundProperty) header.Background = HeaderBackground;
        if (change.Property == HeaderInsetProperty) cells.Margin = new Thickness(HeaderInset, 0, 0, 0);
        if (change.Property == ZoomProperty) ApplyZoom();
        if (change.Property == SortProperty) cells.Sort = Sort;
        if (change.Property == FiltersProperty) cells.Filters = Filters;
    }
}
