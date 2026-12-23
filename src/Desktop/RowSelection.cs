using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.Primitives;
using Avalonia.Data;

namespace Vatowiec.Desktop;

// Zaznaczone wiersze listy w modelu ekranu (zamiast SelectedItem): Rows w kolejności tabeli, w obie strony. IsMany włącza zaznaczanie wielu
// wierszy — Shift (zakres), Ctrl (pojedyncze), Shift+strzałki, Ctrl+A. Zmiana wielu wierszy naraz to jedna zmiana w modelu.
public sealed class RowSelection
{
    private RowSelection() { }

    public static readonly AttachedProperty<IReadOnlyList<object>?> RowsProperty =
        AvaloniaProperty.RegisterAttached<RowSelection, ListBox, IReadOnlyList<object>?>("Rows", defaultBindingMode: BindingMode.TwoWay);
    public static readonly AttachedProperty<bool> IsManyProperty = AvaloniaProperty.RegisterAttached<RowSelection, ListBox, bool>("IsMany");
    private static readonly AttachedProperty<bool> IsApplyingProperty = AvaloniaProperty.RegisterAttached<RowSelection, ListBox, bool>("IsApplying");

    public static IReadOnlyList<object>? GetRows(ListBox list) => list.GetValue(RowsProperty);
    public static void SetRows(ListBox list, IReadOnlyList<object>? value) => list.SetValue(RowsProperty, value);
    public static bool GetIsMany(ListBox list) => list.GetValue(IsManyProperty);
    public static void SetIsMany(ListBox list, bool value) => list.SetValue(IsManyProperty, value);

    static RowSelection()
    {
        IsManyProperty.Changed.AddClassHandler<ListBox>((list, e) => list.SelectionMode = e.GetNewValue<bool>() ? SelectionMode.Multiple : SelectionMode.Single);
        RowsProperty.Changed.AddClassHandler<ListBox>((list, _) => Apply(list));
        // Wiersze mogą przyjść po zaznaczeniu (powrót na ekran).
        ItemsControl.ItemsSourceProperty.Changed.AddClassHandler<ListBox>((list, _) => { if (list.IsSet(RowsProperty)) Apply(list); });
        SelectingItemsControl.SelectionChangedEvent.AddClassHandler<ListBox>((list, e) =>
        {
            if (e.Source != list || !list.IsSet(RowsProperty) || list.GetValue(IsApplyingProperty) || list.ItemsSource is null || list.ItemCount == 0) return; // pusta lista to zmiana ekranu, nie wybór
            list.SetCurrentValue(RowsProperty, Selected(list));
        });
    }

    private static object[] Selected(ListBox list) => [.. list.Selection.SelectedItems.OfType<object>()];

    private static void Apply(ListBox list)
    {
        if (list.ItemsSource is null || list.ItemCount == 0 || list.GetValue(IsApplyingProperty)) return;
        var wanted = (GetRows(list) ?? []).ToHashSet(ReferenceEqualityComparer.Instance);
        if (wanted.SetEquals(Selected(list))) return;
        // Wiersz, od którego liczy się zaznaczanie z Shift, zostaje (podmiana treści wierszy, odświeżenie).
        var anchor = list.Selection.AnchorIndex;
        list.SetValue(IsApplyingProperty, true);
        list.Selection.BeginBatchUpdate();
        try
        {
            list.Selection.Clear();
            var index = 0;
            foreach (var item in list.ItemsSource)
            {
                if (item is not null && wanted.Contains(item)) list.Selection.Select(index);
                index++;
            }
        }
        finally
        {
            list.Selection.EndBatchUpdate();
            if (wanted.Count > 1 && anchor >= 0 && list.Selection.IsSelected(anchor)) list.Selection.AnchorIndex = anchor;
            list.SetValue(IsApplyingProperty, false);
        }
    }
}
