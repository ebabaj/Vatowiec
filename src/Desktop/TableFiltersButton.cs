using Avalonia;
using Avalonia.Automation;
using Avalonia.Controls;
using Avalonia.Layout;
using Avalonia.Media;

namespace Vatowiec.Desktop;

// ADR-079 §17: usuwa wszystkie filtry kolumn jednej tabeli i pokazuje, ile ich działa. Na pasku filtrów ekranu (WorkScreen) dotyczy jego
// głównej tabeli; każda inna tabela pokazuje własny nad nagłówkiem, dopóki ma filtry. Samo usuwanie robi okno, tak jak z menu nagłówka.
public sealed class TableFiltersButton : Button
{
    public const string Label = "Usuń filtry kolumn";
    private readonly TextBlock number = new();
    private ConfigurableTable? table;
    protected override Type StyleKeyOverride => typeof(Button);

    public TableFiltersButton()
    {
        var icon = new Avalonia.Controls.Shapes.Path { Data = MenuIcons.Data(MenuIcon.ClearFilters), Width = 16, Height = 16, Stretch = Stretch.None, VerticalAlignment = VerticalAlignment.Center };
        icon.Classes.Add("tableFiltersIcon");
        var badge = new Border { Child = number, VerticalAlignment = VerticalAlignment.Center };
        badge.Classes.Add("tableFiltersCount");
        Content = new StackPanel { Orientation = Orientation.Horizontal, Children = { icon, badge } };
        Classes.Add("tableFilters");
        ToolTip.SetShowOnDisabled(this, true);
        Click += (_, _) => table?.ClearFilters();
        Show();
    }

    public int Count { get; private set; }

    public ConfigurableTable? Table
    {
        get => table;
        set
        {
            if (table == value) return;
            if (table is { } old) old.PropertyChanged -= TableChanged;
            table = value;
            if (table is { } current) current.PropertyChanged += TableChanged;
            Show();
        }
    }

    private void TableChanged(object? sender, AvaloniaPropertyChangedEventArgs e)
    {
        if (e.Property == ConfigurableTable.FiltersProperty || e.Property == ConfigurableTable.ColumnsProperty || e.Property == ConfigurableTable.TableIdProperty ||
            e.Property == ConfigurableTable.AutoFilterOffProperty) Show();
    }

    private void Show()
    {
        var filters = table?.Filters ?? [];
        Count = filters.Length;
        IsVisible = table is { IsAutoFilterOn: true };
        IsEnabled = Count > 0;
        Classes.Set("active", Count > 0);
        number.Text = Count.ToString(System.Globalization.CultureInfo.InvariantCulture);
        var names = string.Join(", ", filters.Select(f => table!.Columns?.FirstOrDefault(c => c.Id == f.Column)?.Label ?? f.Column));
        ToolTip.SetTip(this, Count == 0 ? "Tabela nie ma filtrów kolumn. Filtr włącza lejek w nagłówku kolumny."
            : $"{Label} ({Count}): {names}. Okres i pozostałe pola nad tabelą się nie zmieniają.");
        AutomationProperties.SetName(this, Count == 0 ? Label : $"{Label} ({Count})");
        AutomationProperties.SetAutomationId(this, table?.TableId + "ClearFiltersButton");
    }
}
