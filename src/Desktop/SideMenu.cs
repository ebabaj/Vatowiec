using Avalonia;
using Avalonia.Automation;
using Avalonia.Controls;
using Avalonia.Controls.Primitives;
using Avalonia.Data;
using Avalonia.Input;
using Avalonia.Interactivity;
using Avalonia.Layout;
using Avalonia.Media;
using Avalonia.Metadata;
using Avalonia.Threading;
using Avalonia.VisualTree;

namespace Vatowiec.Desktop;

// ADR-092 §3.1: menu programu w kolumnie po lewej. Przypięte zajmuje kolumnę; odpięte zostawia wąski pasek „Menu” i wysuwa się
// nad ekran — po najechaniu na lewą krawędź, kliknięciu paska albo klawiszem Alt. Chowa je Esc, wybór pozycji i kliknięcie poza menu.
public sealed class SideMenu : Panel
{
    public static readonly StyledProperty<bool> IsPinnedProperty =
        AvaloniaProperty.Register<SideMenu, bool>(nameof(IsPinned), true, defaultBindingMode: BindingMode.TwoWay);
    // Klucz otwartego ekranu — pozycja z tym samym SideMenu.Screen jest wyróżniona.
    public static readonly StyledProperty<string?> CurrentProperty = AvaloniaProperty.Register<SideMenu, string?>(nameof(Current));
    public static readonly AttachedProperty<string?> ScreenProperty = AvaloniaProperty.RegisterAttached<SideMenu, Button, string?>("Screen");
    public static string? GetScreen(Button item) => item.GetValue(ScreenProperty);
    public static void SetScreen(Button item, string? value) => item.SetValue(ScreenProperty, value);

    private static readonly TimeSpan ShowDelay = TimeSpan.FromMilliseconds(200), HideDelay = TimeSpan.FromMilliseconds(400);
    private static readonly Geometry PinShape = Geometry.Parse("M8,2 H16 V4 H15 V10 L17,13 V15 H13 V21 L12,23 L11,21 V15 H7 V13 L9,10 V4 H8 Z");

    private readonly StackPanel groups = new();
    private readonly Button rail = new() { Content = new TextBlock { Text = "☰" }, Width = WorkScreenMetrics.MenuRailWidth };
    private readonly ToggleButton pin = new() { Content = new Avalonia.Controls.Shapes.Path { Data = PinShape, Stretch = Stretch.Uniform, Width = 11, Height = 16 } };
    private readonly Border panel = new();
    private readonly Border company = new() { Child = new TextBlock(), IsVisible = false };
    private readonly DispatcherTimer hover = new();
    // Wysunięte samym najechaniem: nie zabiera kursora i chowa się, gdy mysz odjedzie.
    private bool byHover;
    private bool altAlone;
    private TopLevel? window;

    public bool IsPinned { get => GetValue(IsPinnedProperty); set => SetValue(IsPinnedProperty, value); }
    public string? Current { get => GetValue(CurrentProperty); set => SetValue(CurrentProperty, value); }
    // Nazwa otwartej firmy u góry menu; pusta (przed wyborem firmy) — bez ramki.
    public static readonly StyledProperty<string?> CompanyProperty = AvaloniaProperty.Register<SideMenu, string?>(nameof(Company));
    public string? Company { get => GetValue(CompanyProperty); set => SetValue(CompanyProperty, value); }
    [Content] public Controls Groups => groups.Children;
    // Wysunięte nad ekran (przypięte menu nie jest „otwarte” — nic nie zasłania).
    public bool IsOpen { get; private set; }
    // Koniec pracy w menu (wybór pozycji, Esc): kursor wraca do treści ekranu.
    public event EventHandler? Closed;

    public SideMenu()
    {
        rail.Classes.Add("menuRail"); pin.Classes.Add("menuPin"); panel.Classes.Add("menuPanel");
        AutomationProperties.SetAutomationId(rail, "MenuRail"); AutomationProperties.SetName(rail, "Menu"); ToolTip.SetTip(rail, "Menu (Alt)");
        AutomationProperties.SetAutomationId(pin, "MenuPin"); AutomationProperties.SetName(pin, "Przypnij menu");
        var title = new TextBlock { Text = "VATowiec", VerticalAlignment = VerticalAlignment.Center };
        title.Classes.Add("menuTitle");
        var logo = new Border { Child = new TextBlock { Text = "V" } };
        logo.Classes.Add("menuLogo");
        DockPanel.SetDock(pin, Dock.Right); DockPanel.SetDock(logo, Dock.Left);
        var header = new DockPanel { Children = { pin, logo, title } };
        header.Classes.Add("menuHeader");
        DockPanel.SetDock(header, Dock.Top);
        company.Classes.Add("menuCompany"); DockPanel.SetDock(company, Dock.Top);
        AutomationProperties.SetAutomationId(company, "MenuCompany");
        panel.Child = new DockPanel { Children = { header, company, new ScrollViewer { Content = groups, HorizontalScrollBarVisibility = ScrollBarVisibility.Disabled } } };
        Children.Add(rail); Children.Add(panel);

        rail.Click += (_, _) => Open(focus: true);
        pin.IsCheckedChanged += (_, _) => { if (pin.IsChecked is { } value) SetCurrentValue(IsPinnedProperty, value); };
        rail.PointerEntered += (_, _) => { if (!IsOpen) After(ShowDelay); };
        PointerExited += (_, _) => { if (!IsOpen) hover.Stop(); else if (byHover) After(HideDelay); };
        PointerEntered += (_, _) => { if (IsOpen) hover.Stop(); };
        hover.Tick += (_, _) => Hovered();
        groups.AddHandler(Button.ClickEvent, (_, e) => { if (e.Source is Button { Tag: not SideMenuGroup }) Close(); });
        AddHandler(KeyDownEvent, MenuKeyDown);
        Arrange();
    }

    private void After(TimeSpan delay) { hover.Stop(); hover.Interval = delay; hover.Start(); }

    private void Hovered()
    {
        hover.Stop();
        if (!IsOpen) { if (rail.IsPointerOver && !IsPinned) { byHover = true; Show(true); } }
        // Podczas krótkiej operacji programu menu jest wyłączone i nie widzi myszy — czeka do jej końca.
        else if (!IsEffectivelyEnabled) After(HideDelay);
        else if (byHover && !IsPointerOver && !IsKeyboardFocusWithin) Show(false);
    }

    // Alt, kliknięcie „Menu” albo Alt+litera grupy: kursor na otwartym ekranie albo na pierwszej pozycji.
    public void Open(bool focus, SideMenuGroup? group = null)
    {
        if (!IsEffectivelyEnabled || !IsEffectivelyVisible) return;
        hover.Stop(); byHover = false;
        if (!IsPinned) Show(true);
        if (group is not null) group.IsExpanded = true;
        if (!focus) return;
        Dispatcher.UIThread.Post(() =>
        {
            var target = group is not null ? Targets().FirstOrDefault(x => group.Entries.Contains(x)) ?? group.Header
                : Targets().FirstOrDefault(x => x.Classes.Contains("current")) ?? Targets().FirstOrDefault();
            target?.Focus(NavigationMethod.Directional);
        }, DispatcherPriority.Loaded);
    }

    public void Close()
    {
        Show(false);
        Closed?.Invoke(this, EventArgs.Empty);
    }

    private void Show(bool open)
    {
        hover.Stop();
        IsOpen = open && !IsPinned;
        if (!IsOpen) byHover = false;
        Arrange();
    }

    private void Arrange()
    {
        rail.IsVisible = !IsPinned;
        panel.IsVisible = IsPinned || IsOpen;
        panel.Classes.Set("floating", !IsPinned);
        pin.IsChecked = IsPinned;
        ToolTip.SetTip(pin, IsPinned ? "Odepnij — menu będzie się chować" : "Przypnij — menu zostanie na stałe");
        InvalidateMeasure();
    }

    // Wysunięty panel leży nad ekranem, więc nie zwiększa szerokości zajmowanej przez menu.
    protected override Size MeasureOverride(Size availableSize)
    {
        rail.Measure(availableSize.WithWidth(WorkScreenMetrics.MenuRailWidth));
        panel.Measure(availableSize.WithWidth(WorkScreenMetrics.MenuWidth));
        return new(IsPinned ? WorkScreenMetrics.MenuWidth : WorkScreenMetrics.MenuRailWidth, Math.Max(rail.DesiredSize.Height, panel.DesiredSize.Height));
    }

    protected override Size ArrangeOverride(Size finalSize)
    {
        rail.Arrange(new(0, 0, WorkScreenMetrics.MenuRailWidth, finalSize.Height));
        panel.Arrange(new(0, 0, WorkScreenMetrics.MenuWidth, finalSize.Height));
        return finalSize;
    }

    protected override void OnPropertyChanged(AvaloniaPropertyChangedEventArgs change)
    {
        base.OnPropertyChanged(change);
        if (change.Property == IsPinnedProperty)
        {
            // Odpięte przez użytkownika w menu zostaje wysunięte, dopóki z niego nie wyjdzie.
            if (!IsPinned && IsKeyboardFocusWithin) { byHover = true; Show(true); }
            else Show(false);
        }
        else if (change.Property == CurrentProperty) Mark();
        else if (change.Property == CompanyProperty)
        {
            ((TextBlock)company.Child!).Text = Company; company.IsVisible = !string.IsNullOrEmpty(Company); ToolTip.SetTip(company, Company);
        }
        else if (change.Property == IsVisibleProperty && !IsVisible) Show(false);
        else if (change.Property == IsKeyboardFocusWithinProperty && !IsKeyboardFocusWithin && IsOpen) { byHover = true; After(HideDelay); }
    }

    private void Mark()
    {
        foreach (var group in groups.Children.OfType<SideMenuGroup>())
        {
            var current = false;
            foreach (var item in group.Entries.OfType<Button>())
            {
                var on = Current is { } key && GetScreen(item) == key;
                item.Classes.Set("current", on);
                current |= on;
            }
            if (current) group.IsExpanded = true;
        }
    }

    protected override void OnAttachedToVisualTree(VisualTreeAttachmentEventArgs e)
    {
        base.OnAttachedToVisualTree(e);
        window = TopLevel.GetTopLevel(this);
        window?.AddHandler(KeyDownEvent, WindowKeyDown, RoutingStrategies.Tunnel, handledEventsToo: true);
        window?.AddHandler(KeyUpEvent, WindowKeyUp, RoutingStrategies.Tunnel, handledEventsToo: true);
        window?.AddHandler(PointerPressedEvent, WindowPointerPressed, RoutingStrategies.Tunnel, handledEventsToo: true);
        if (window is Window opened) opened.Deactivated += Deactivated;
        Mark();
    }

    protected override void OnDetachedFromVisualTree(VisualTreeAttachmentEventArgs e)
    {
        hover.Stop();
        window?.RemoveHandler(KeyDownEvent, WindowKeyDown);
        window?.RemoveHandler(KeyUpEvent, WindowKeyUp);
        window?.RemoveHandler(PointerPressedEvent, WindowPointerPressed);
        if (window is Window opened) opened.Deactivated -= Deactivated;
        window = null;
        base.OnDetachedFromVisualTree(e);
    }

    private void Deactivated(object? sender, EventArgs e) => altAlone = false; // Alt+Tab

    private void WindowPointerPressed(object? sender, PointerPressedEventArgs e)
    {
        altAlone = false;
        if (IsOpen && e.Source is Visual source && !this.IsVisualAncestorOf(source)) Show(false);
    }

    // Tylko lewy Alt: prawy służy polskim literom.
    private void WindowKeyDown(object? sender, KeyEventArgs e)
    {
        if (e.Key == Key.LeftAlt) { altAlone = e.KeyModifiers is KeyModifiers.None or KeyModifiers.Alt; return; }
        altAlone = false;
        if (e.Handled || e.KeyModifiers != KeyModifiers.Alt || e.Key is < Key.A or > Key.Z) return;
        if (groups.Children.OfType<SideMenuGroup>().FirstOrDefault(x => x.IsEffectivelyEnabled && x.AccessKey == (char)('A' + (e.Key - Key.A))) is not { } group || !IsEffectivelyVisible) return;
        e.Handled = true;
        Open(focus: true, group);
    }

    private void WindowKeyUp(object? sender, KeyEventArgs e)
    {
        if (e.Key != Key.LeftAlt || !altAlone) return;
        altAlone = false;
        if (IsKeyboardFocusWithin) Close(); else Open(focus: true);
    }

    private Button[] Targets() => [.. groups.GetVisualDescendants().OfType<Button>().Where(x => x.IsEffectivelyVisible && x.IsEffectivelyEnabled)];

    private void MenuKeyDown(object? sender, KeyEventArgs e)
    {
        if (e.KeyModifiers != KeyModifiers.None) return;
        if (e.Key == Key.Escape) { e.Handled = true; Close(); return; }
        if (e.Source is not Button button) return;
        var group = button.Tag as SideMenuGroup;
        var targets = Targets();
        var index = Array.IndexOf(targets, button);
        void Go(Control? target) { e.Handled = true; target?.Focus(NavigationMethod.Directional); }
        switch (e.Key)
        {
            case Key.Down when targets.Length > 0: Go(targets[(index + 1) % targets.Length]); break;
            case Key.Up when targets.Length > 0: Go(targets[(Math.Max(index, 0) + targets.Length - 1) % targets.Length]); break;
            case Key.Home when targets.Length > 0: Go(targets[0]); break;
            case Key.End when targets.Length > 0: Go(targets[^1]); break;
            case Key.Right when group is { IsExpanded: false }: e.Handled = true; group.IsExpanded = true; break;
            case Key.Right when group is not null && index + 1 < targets.Length: Go(targets[index + 1]); break;
            case Key.Left when group is not null: e.Handled = true; group.IsExpanded = false; break;
            case Key.Left: Go(groups.Children.OfType<SideMenuGroup>().FirstOrDefault(x => x.Entries.Contains(button))?.Header); break;
        }
    }
}

// Grupa menu: nagłówek zwija i rozwija pozycje. Podkreślenie w nazwie wskazuje literę skrótu (Alt+litera), jak w menu programów Windows.
public sealed class SideMenuGroup : StackPanel
{
    public static readonly StyledProperty<string?> LabelProperty = AvaloniaProperty.Register<SideMenuGroup, string?>(nameof(Label));
    public static readonly StyledProperty<bool> IsExpandedProperty = AvaloniaProperty.Register<SideMenuGroup, bool>(nameof(IsExpanded));

    private readonly StackPanel items = new();
    private readonly TextBlock arrow = new();
    private readonly AccessText text = new();

    public string? Label { get => GetValue(LabelProperty); set => SetValue(LabelProperty, value); }
    public bool IsExpanded { get => GetValue(IsExpandedProperty); set => SetValue(IsExpandedProperty, value); }
    [Content] public Controls Entries => items.Children;
    public Button Header { get; }
    public char? AccessKey => Label?.IndexOf('_') is >= 0 and var at && at + 1 < Label.Length ? char.ToUpperInvariant(Label[at + 1]) : null;

    public SideMenuGroup()
    {
        arrow.Classes.Add("menuArrow");
        DockPanel.SetDock(arrow, Dock.Right);
        Header = new Button { Tag = this, Content = new DockPanel { Children = { arrow, text } } };
        Header.Classes.Add("menuGroup");
        Header.Click += (_, _) => IsExpanded = !IsExpanded;
        Children.Add(Header); Children.Add(items);
        Arrange();
    }

    protected override void OnPropertyChanged(AvaloniaPropertyChangedEventArgs change)
    {
        base.OnPropertyChanged(change);
        if (change.Property == IsExpandedProperty) Arrange();
        else if (change.Property == LabelProperty) { text.Text = Label; AutomationProperties.SetName(Header, Label?.Replace("_", "")); }
    }

    private void Arrange() { items.IsVisible = IsExpanded; arrow.Text = IsExpanded ? "▾" : "▸"; }
}
