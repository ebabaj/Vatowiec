using Avalonia;
using Avalonia.Automation;
using Avalonia.Controls;
using Avalonia.Controls.Primitives;
using Avalonia.Data;
using Avalonia.Input;
using Avalonia.Interactivity;
using Avalonia.Layout;
using Avalonia.Media;
using Avalonia.VisualTree;
using Vatowiec.Desktop.ViewModels;

namespace Vatowiec.Desktop;

// ADR-110: lista działów po lewej stronie ustawień (instalacji i firmy). Jak kolumna operacji: przy tym samym zestawie działów zachowuje
// przyciski i podmienia tylko ich dane, więc zmiana stanu programu w trakcie kliknięcia nie gubi go.
public sealed class SettingsSectionList : ContentControl
{
    public static readonly StyledProperty<SettingsSectionGroup[]?> GroupsProperty = AvaloniaProperty.Register<SettingsSectionList, SettingsSectionGroup[]?>(nameof(Groups));
    public SettingsSectionGroup[]? Groups { get => GetValue(GroupsProperty); set => SetValue(GroupsProperty, value); }
    protected override Type StyleKeyOverride => typeof(ContentControl);

    private readonly List<Button> buttons = [];
    private string[] shown = [];
    private bool returnFocus;

    public SettingsSectionList()
    {
        Width = WorkScreenMetrics.SettingsListWidth;
        HorizontalContentAlignment = HorizontalAlignment.Stretch;
        VerticalContentAlignment = VerticalAlignment.Stretch;
        AddHandler(KeyDownEvent, MoveFocus);
    }

    protected override void OnPropertyChanged(AvaloniaPropertyChangedEventArgs change)
    {
        base.OnPropertyChanged(change);
        if (change.Property == GroupsProperty) Show();
        // Na czas odczytu ekran jest nieczynny i traci kursor — wraca on na wybrany dział.
        else if (change.Property == IsEffectivelyEnabledProperty && returnFocus && IsEffectivelyEnabled && IsEffectivelyVisible && TopLevel.GetTopLevel(this)?.FocusManager?.GetFocusedElement() is null)
            buttons.FirstOrDefault(IsSelected)?.Focus(NavigationMethod.Directional);
    }

    private void Show()
    {
        // Ekran ukryty (np. otwarto Użytkowników): lista zostaje, żeby po powrocie nic nie skakało.
        if (Groups is not { Length: > 0 } groups) return;
        string[] keys = [.. groups.SelectMany(g => g.Sections.Select(s => g.Title + "/" + s.Key))];
        if (!shown.SequenceEqual(keys, StringComparer.Ordinal))
        {
            shown = keys; buttons.Clear();
            var panel = new StackPanel();
            foreach (var group in groups)
            {
                var title = new TextBlock { Text = group.Title };
                title.Classes.Add("settingsGroup");
                panel.Children.Add(title);
                foreach (var section in group.Sections) { var button = Create(section); buttons.Add(button); panel.Children.Add(button); }
            }
            Content = new ScrollViewer { HorizontalScrollBarVisibility = ScrollBarVisibility.Disabled, Content = panel };
        }
        foreach (var (button, section) in buttons.Zip(groups.SelectMany(g => g.Sections)))
        {
            button.DataContext = section;
            button.Classes.Set("selected", section.IsSelected);
        }
    }

    private static bool IsSelected(Button button) => button.DataContext is SettingsSection { IsSelected: true };

    private Button Create(SettingsSection section)
    {
        var title = new TextBlock { TextWrapping = TextWrapping.Wrap, VerticalAlignment = VerticalAlignment.Center };
        title.Bind(TextBlock.TextProperty, new Binding(nameof(SettingsSection.Title)));
        var state = new TextBlock { VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(8, 0, 0, 0) };
        state.Classes.Add("settingsState");
        state.Bind(TextBlock.TextProperty, new Binding(nameof(SettingsSection.State)));
        state.DataContextChanged += (_, _) =>
        {
            var tone = (state.DataContext as SettingsSection)?.Tone;
            state.Classes.Set("good", tone == SettingsTone.Good); state.Classes.Set("attention", tone == SettingsTone.Attention);
        };
        var content = new Grid { ColumnDefinitions = new("*,Auto") };
        content.Children.Add(title); content.Children.Add(state); Grid.SetColumn(state, 1);
        if (section.OpensScreen)
        {
            var arrow = new TextBlock { Text = "›", VerticalAlignment = VerticalAlignment.Center };
            arrow.Classes.Add("settingsState");
            content.Children.Add(arrow); Grid.SetColumn(arrow, 1);
        }
        var button = new Button
        {
            DataContext = section,
            Content = content,
            HorizontalAlignment = HorizontalAlignment.Stretch,
            HorizontalContentAlignment = HorizontalAlignment.Stretch,
        };
        button.Classes.Add("settingsSection");
        button.Bind(Button.CommandProperty, new Binding(nameof(SettingsSection.Command)));
        button.Bind(AutomationProperties.AutomationIdProperty, new Binding(nameof(SettingsSection.AutomationId)));
        button.Bind(AutomationProperties.NameProperty, new Binding(nameof(SettingsSection.Title)));
        button.Bind(AutomationProperties.HelpTextProperty, new Binding(nameof(SettingsSection.State)));
        button.Bind(ToolTip.TipProperty, new Binding(nameof(SettingsSection.Hint)));
        button.GotFocus += (_, _) => returnFocus = true;
        return button;
    }

    private void MoveFocus(object? sender, KeyEventArgs e)
    {
        if (e.KeyModifiers != KeyModifiers.None || e.Key is not (Key.Up or Key.Down or Key.Home or Key.End) || buttons.Count == 0) return;
        var current = buttons.FindIndex(x => x.IsFocused);
        if (current < 0) return;
        e.Handled = true;
        buttons[e.Key switch { Key.Home => 0, Key.End => buttons.Count - 1, Key.Up => Math.Max(0, current - 1), _ => Math.Min(buttons.Count - 1, current + 1) }].Focus(NavigationMethod.Directional);
    }

    // Kursor poza listą (np. w polu formularza) nie ma na nią wracać.
    protected override void OnAttachedToVisualTree(VisualTreeAttachmentEventArgs e)
    {
        base.OnAttachedToVisualTree(e);
        window = TopLevel.GetTopLevel(this);
        window?.AddHandler(GotFocusEvent, Elsewhere, RoutingStrategies.Bubble, true);
    }

    protected override void OnDetachedFromVisualTree(VisualTreeAttachmentEventArgs e)
    {
        window?.RemoveHandler(GotFocusEvent, Elsewhere);
        window = null;
        base.OnDetachedFromVisualTree(e);
    }

    private TopLevel? window;
    private void Elsewhere(object? sender, RoutedEventArgs e) { if (e.Source is Visual source && !this.IsVisualAncestorOf(source)) returnFocus = false; }
}

// ADR-110: pola kluczy i haseł obu ekranów ustawień — jedyne miejsce, z którego operacje je odczytują.
internal sealed class SecretFields : ISecretFields
{
    private readonly TextBox[] boxes;
    public SecretFields(Action changed, params TextBox[] boxes)
    {
        this.boxes = boxes;
        foreach (var box in boxes) box.PropertyChanged += (_, e) => { if (e.Property == TextBox.TextProperty) changed(); };
    }
    public bool IsTyped(string? automationId = null) => boxes.Any(x => !string.IsNullOrEmpty(x.Text) && (automationId is null || AutomationProperties.GetAutomationId(x) == automationId));
    public void Clear() { foreach (var box in boxes) if (!string.IsNullOrEmpty(box.Text)) box.Text = ""; }
    public string Take(string automationId)
    {
        var box = boxes.Single(x => AutomationProperties.GetAutomationId(x) == automationId);
        var text = box.Text ?? "";
        box.Text = "";
        return text;
    }
}
