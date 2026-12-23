using Avalonia;
using Avalonia.Automation;
using Avalonia.Controls;
using Avalonia.Controls.Templates;
using Avalonia.Data;
using Avalonia.Input;
using Avalonia.Media;
using Avalonia.Threading;
using Avalonia.VisualTree;
using Vatowiec.Desktop.Services;

namespace Vatowiec.Desktop;

// ADR-092 §3.2: lista u góry (wiersz 0), szczegóły zaznaczonego rekordu pod nią (Grid.Row="2"), między nimi granica do przeciągania
// myszą albo strzałkami. Share — udział szczegółów w procentach; ekran zapamiętuje go lokalnie.
public sealed class ListDetailsGrid : Grid
{
    public static readonly StyledProperty<int> ShareProperty =
        AvaloniaProperty.Register<ListDetailsGrid, int>(nameof(Share), DetailsShare.Default, defaultBindingMode: BindingMode.TwoWay, coerce: (_, x) => DetailsShare.Normalize(x));
    public int Share { get => GetValue(ShareProperty); set => SetValue(ShareProperty, value); }

    // Widok bez szczegółów (np. lista spisów z natury) — lista zajmuje cały ekran, a granica znika.
    public static readonly StyledProperty<bool> ShowsDetailsProperty = AvaloniaProperty.Register<ListDetailsGrid, bool>(nameof(ShowsDetails), true);
    public bool ShowsDetails { get => GetValue(ShowsDetailsProperty); set => SetValue(ShowsDetailsProperty, value); }

    private readonly GridSplitter splitter = new()
    {
        ResizeDirection = GridResizeDirection.Rows,
        Height = WorkScreenMetrics.DetailsSplitterHeight,
        HorizontalAlignment = Avalonia.Layout.HorizontalAlignment.Stretch,
        Background = Brushes.Transparent,
        Template = new FuncControlTemplate<GridSplitter>((_, _) => new Border { Background = Brushes.Transparent, Child = Handle() })
    };

    private static Border Handle()
    {
        var handle = new Border { HorizontalAlignment = Avalonia.Layout.HorizontalAlignment.Center, VerticalAlignment = Avalonia.Layout.VerticalAlignment.Center };
        handle.Classes.Add("splitterHandle");
        return handle;
    }

    public ListDetailsGrid()
    {
        RowDefinitions = [new RowDefinition(1, GridUnitType.Star), new RowDefinition(GridLength.Auto), new RowDefinition(1, GridUnitType.Star)];
        RowDefinitions[0].MinHeight = RowDefinitions[2].MinHeight = WorkScreenMetrics.DetailsMinHeight;
        SetRow(splitter, 1);
        AutomationProperties.SetAutomationId(splitter, "DetailsSplitter");
        AutomationProperties.SetName(splitter, "Granica między listą a szczegółami");
        ToolTip.SetTip(splitter, "Przeciągnij, aby zmienić wysokość listy i szczegółów");
        Children.Add(splitter);
        splitter.DragCompleted += (_, _) => Remember();
        splitter.AddHandler(KeyUpEvent, (_, e) => { if (e.Key is Key.Up or Key.Down) Remember(); }, handledEventsToo: true);
        Arrange();
    }

    protected override void OnPropertyChanged(AvaloniaPropertyChangedEventArgs change)
    {
        base.OnPropertyChanged(change);
        if (change.Property == ShareProperty || change.Property == ShowsDetailsProperty) Arrange();
        if (change.Property == ShowsDetailsProperty && ShowsDetails) Dispatcher.UIThread.Post(ShowSelected, DispatcherPriority.Background);
    }

    // Lista skróciła się o miejsce szczegółów — zaznaczony wiersz ma zostać widoczny.
    private void ShowSelected()
    {
        var list = Children.Where(x => GetRow(x) == 0).SelectMany(x => x.GetVisualDescendants()).OfType<ListBox>().FirstOrDefault(x => x.IsEffectivelyVisible);
        if (list?.SelectedItem is { } selected) list.ScrollIntoView(selected);
    }

    private void Arrange()
    {
        splitter.IsVisible = ShowsDetails;
        RowDefinitions[2].MinHeight = ShowsDetails ? WorkScreenMetrics.DetailsMinHeight : 0;
        RowDefinitions[0].Height = new GridLength(100 - Share, GridUnitType.Star);
        RowDefinitions[2].Height = ShowsDetails ? new GridLength(Share, GridUnitType.Star) : new GridLength(0);
    }

    private void Remember()
    {
        double list = RowDefinitions[0].ActualHeight, details = RowDefinitions[2].ActualHeight;
        if (list + details > 0) SetCurrentValue(ShareProperty, DetailsShare.Normalize(100 * details / (list + details)));
    }
}
