using Avalonia;
using Avalonia.Automation;
using Avalonia.Controls;
using Vatowiec.Desktop.ViewModels;

namespace Vatowiec.Desktop;

// ADR-082 §11: zwarte zestawienie sum pod tabelą — nagłówek i po jednym wierszu na okres. Gdy brakuje szerokości, kolejne grupy kolumn przechodzą do
// następnej linii (z powtórzonym opisem wierszy); grupa dzieli się tylko wtedy, gdy sama jest szersza niż okno. Kwoty tylko pokazuje — liczy je serwer.
public sealed class AmountSummary : Panel
{
    public const double ColumnGap = 12, GroupGap = 26, LineGap = 4;
    public static readonly StyledProperty<AmountTable?> TableProperty = AvaloniaProperty.Register<AmountSummary, AmountTable?>(nameof(Table));
    public AmountTable? Table { get => GetValue(TableProperty); set => SetValue(TableProperty, value); }

    private sealed record Column(int Group, Control[] Cells);
    // Komórki kolumny: nagłówek i po jednej kwocie na wiersz. Opisy wierszy są gotowe dla najgorszego przypadku — każda kolumna w osobnej linii.
    private Column[] columns = [];
    private Control[][] labels = [];
    private Column[][] lines = [];
    public int LineCount => lines.Length;

    protected override void OnPropertyChanged(AvaloniaPropertyChangedEventArgs change)
    {
        base.OnPropertyChanged(change);
        if (change.Property == TableProperty) Build();
    }

    private void Build()
    {
        Children.Clear();
        (columns, labels, lines) = ([], [], []);
        if (Table is not { } table) return;
        columns = [.. table.Groups.SelectMany((group, index) => group.Select(column => new Column(index, [Cell(column.Label, "summaryHead", column),
            .. column.Values.Select((value, row) => Cell(DocumentText.Amount(value), "summaryAmount", column, table.Rows[row], value == 0))])))];
        labels = [.. columns.Select(_ => (Control[])[Cell("", "summaryHead"), .. table.Rows.Select(x => Cell(x, "summaryRow"))])];
        foreach (var label in labels.SelectMany(x => x)) ToolTip.SetTip(label, table.Hint);
        Children.AddRange(labels.SelectMany(x => x));
        Children.AddRange(columns.SelectMany(x => x.Cells));
    }

    private static Control Cell(string text, string look, AmountColumn? column = null, string? row = null, bool isZero = false)
    {
        // Kwotę można zaznaczyć i skopiować.
        TextBlock cell = row is null ? new TextBlock() : new SelectableTextBlock();
        cell.Text = text; cell.ClipToBounds = true;
        cell.Classes.Add(look);
        cell.Classes.Set("total", column?.IsTotal == true);
        cell.Classes.Set("zero", isZero);
        if (column?.Hint is { } hint) ToolTip.SetTip(cell, hint);
        if (row is not null) AutomationProperties.SetName(cell, $"{column!.Name ?? column.Label}, {row}");
        return cell;
    }

    private static double Widest(IEnumerable<Control> column) => Math.Ceiling(column.Max(x => x.DesiredSize.Width));
    private double LabelWidth => labels.Length == 0 ? 0 : Widest(labels[0]);
    private double[] RowHeights => columns.Length == 0 ? [] : [.. labels[0].Select((_, row) => Math.Ceiling(columns.Select(x => x.Cells).Append(labels[0]).Max(x => x[row].DesiredSize.Height)))];

    // Miejsce kolumn w linii od lewej; odstęp przed nową grupą jest większy.
    private IEnumerable<(Column Column, double Left, double Width)> Places(IReadOnlyList<Column> line)
    {
        var left = LabelWidth;
        for (var i = 0; i < line.Count; i++)
        {
            left += i > 0 && line[i - 1].Group != line[i].Group ? GroupGap : ColumnGap;
            var width = Widest(line[i].Cells);
            yield return (line[i], left, width);
            left += width;
        }
    }

    private double LineWidth(IReadOnlyList<Column> line) => Places(line).Select(x => x.Left + x.Width).LastOrDefault();

    protected override Size MeasureOverride(Size availableSize)
    {
        foreach (var child in Children) child.Measure(Size.Infinity);
        var found = new List<List<Column>>();
        void Add(Column[] part)
        {
            if (found.Count > 0 && LineWidth([.. found[^1], .. part]) <= availableSize.Width) found[^1].AddRange(part);
            else found.Add([.. part]);
        }
        foreach (var group in columns.GroupBy(x => x.Group).Select(x => x.ToArray()))
            if (LineWidth(group) <= availableSize.Width) Add(group);
            else foreach (var column in group) Add([column]);
        lines = [.. found.Select(x => x.ToArray())];
        if (lines.Length == 0) return default;
        return new(Math.Min(lines.Max(LineWidth), availableSize.Width), lines.Length * RowHeights.Sum() + (lines.Length - 1) * LineGap);
    }

    protected override Size ArrangeOverride(Size finalSize)
    {
        double top = 0;
        var heights = RowHeights;
        void Place(Control[] column, double left, double width)
        {
            var y = top;
            for (var row = 0; row < column.Length; y += heights[row++]) column[row].Arrange(new(left, y, width, heights[row]));
        }
        for (var line = 0; line < labels.Length; line++)
        {
            if (line >= lines.Length) { foreach (var label in labels[line]) label.Arrange(default); continue; }
            Place(labels[line], 0, LabelWidth);
            foreach (var (column, left, width) in Places(lines[line])) Place(column.Cells, left, width);
            top += heights.Sum() + LineGap;
        }
        return finalSize;
    }
}
