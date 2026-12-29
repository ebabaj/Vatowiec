using System.Globalization;
using Avalonia;
using Avalonia.Automation;
using Avalonia.Controls;
using Avalonia.Headless;
using Avalonia.Input;
using Avalonia.Input.Platform;
using Avalonia.LogicalTree;
using Avalonia.Threading;
using Avalonia.VisualTree;
using Vatowiec.Desktop;
using Vatowiec.Desktop.ViewModels;
using Vatowiec.SharedContracts;

namespace Vatowiec.Tests;

// ADR-079 §16: kopiowanie wartości komórki do schowka.
public sealed class TableCopyTests
{
    private static readonly TableColumn Amount = new("Amount", "Wartość brutto", "Decimal", 0, Format: "N2"), Note = new("Note", "Uwagi", "Text", 1);

    [Theory]
    [InlineData("1234567.89", "N2", "1234567,89")]
    [InlineData("-1234.5", "#,##0.00", "-1234,50")]
    [InlineData("0", "N2", "0,00")]
    [InlineData("12345.678901", "#,##0.00######", "12345,678901")]
    [InlineData("23", "0.##", "23")]
    public void Amount_IsCopiedAsShown_WithoutGroupSeparators(string value, string format, string expected)
    {
        var shown = decimal.Parse(value, CultureInfo.InvariantCulture).ToString(format, CultureInfo.GetCultureInfo("pl-PL"));
        Assert.Equal(expected, TableCells.ForClipboard(shown, Amount with { Format = format }));
        // Kolumna tekstowa z kwotą sformatowaną przez ekran (np. część deklaracyjna JPK) zachowuje się tak samo.
        Assert.Equal(expected, TableCells.ForClipboard(shown, Note));
    }

    [Theory]
    [InlineData("\u22121\u202F234,50", "-1234,50")] // minus i wąski odstęp typograficzny
    [InlineData("1234.5", "1234,5")] // wartość w trakcie zapisu ma postać z kropką
    [InlineData("1 234,50", "1234,50")]
    [InlineData("12 34 zł?", "12 34 zł?")] // odrzucony tekst zostaje, jaki jest
    [InlineData("", "")]
    public void NumberColumn_OtherSpellings(string shown, string expected) => Assert.Equal(expected, TableCells.ForClipboard(shown, Amount));

    [Theory]
    [InlineData("61 1090 1014 0000 0712 1981 2874")]
    [InlineData("22 555 10 20")]
    [InlineData("500 600 700")]
    [InlineData("FV 1/2026")]
    [InlineData("02.11.2026")]
    [InlineData("2026.11")]
    [InlineData("Usługa\u00A0A 1\u00A0000 szt.")]
    [InlineData("0012")]
    public void Text_IsCopiedUnchanged(string shown) => Assert.Equal(shown, TableCells.ForClipboard(shown, Note));

    [Fact]
    public void Message_SaysCopiedOnlyWhenClipboardHasTheValue()
    {
        using var model = new MainViewModel(_ => new WorkspaceTestApi());
        model.ReportCopiedCell("Wartość brutto", copied: true, empty: false);
        Assert.Equal(("Skopiowano wartość z kolumny „Wartość brutto”.", MessageTone.Info), (model.Message, model.MessageTone));
        model.ReportCopiedCell("Uwagi", copied: true, empty: true);
        Assert.Equal(MessageTone.Info, model.MessageTone); Assert.Contains("jest pusta — schowek wyczyszczono", model.Message);
        foreach (var empty in new[] { false, true })
        {
            model.ReportCopiedCell("Wartość brutto", copied: false, empty);
            Assert.Equal(MessageTone.Error, model.MessageTone); Assert.StartsWith("Nie skopiowano", model.Message);
        }
    }
}

// Sprawdzenia w oknie bez ekranu; uruchamia je DesktopStartupSmokeTests (Avalonia startuje raz na proces).
internal static class TableCopyChecks
{
    private sealed class Row(params (string Column, object? Value)[] values) : ITableRowValues
    {
        public object? Cell(string columnId) => values.FirstOrDefault(x => x.Column == columnId).Value;
    }

    private static async Task Settle(int milliseconds = 60) { Dispatcher.UIThread.RunJobs(); await Task.Delay(milliseconds); Dispatcher.UIThread.RunJobs(); }

    public static async Task Run()
    {
        Row[] rows = [new(("Id", 1), ("Amount", 1234567.89m), ("Note", "abc")), new(("Id", 2), ("Amount", -10m), ("Note", null)), new(("Id", 3), ("Amount", null), ("Note", "x")),
            .. Enumerable.Range(4, 60).Select(i => new Row(("Id", i), ("Amount", (decimal)i), ("Note", "n" + i)))];
        TableColumn[] columns = [new("Id", "Nr", "Integer", 0), new("Amount", "Wartość brutto", "Decimal", 1, Format: "N2"), new("Note", "Uwagi", "Text", 2), new("Kind", "Rodzaj", "Text", 3)];
        var list = new ListBox
        {
            ItemsSource = rows,
            ItemTemplate = new Avalonia.Controls.Templates.FuncDataTemplate<Row>((row, _) => new TableCells
            {
                Value = row,
                Columns = columns,
                EditableColumns = ["Note", "Kind"], // kwota jest tylko do odczytu
                CellEditor = (_, column) => column.Id == "Kind" ? new CellEditorSpec(CellEditorKinds.Choice, [new("A", "Alfa"), new("B", "Beta")]) : null
            })
        };
        RowSelection.SetIsMany(list, true);
        var written = new List<string>(); var results = new List<(string Column, bool Copied, bool Empty)>();
        var available = true;
        var table = new ConfigurableTable { TableId = "Copy", Columns = columns, Rows = list, ClipboardWriter = text => { if (available) written.Add(text); return Task.FromResult(available); } };
        table.AddHandler(ConfigurableTable.CellCopiedEvent, (_, e) => results.Add((e.Column.Id, e.Copied, e.WasEmpty)));
        var window = new Window { Width = 900, Height = 400, Content = table, Styles = { new Avalonia.Markup.Xaml.Styling.StyleInclude((Uri?)null) { Source = new Uri("avares://Vatowiec.Desktop/TableStyles.axaml") } } }; // tło komórek jak w oknie głównym
        window.Show(); await Settle();
        const RawInputModifiers ctrl = RawInputModifiers.Control;
        async Task Press(Key key, RawInputModifiers modifiers = RawInputModifiers.None)
        {
            window.KeyPress(key, modifiers, PhysicalKey.None, null); window.KeyRelease(key, modifiers, PhysicalKey.None, null); await Settle();
        }
        TableCells Cells(int row) => list.ContainerFromIndex(row)!.GetVisualDescendants().OfType<TableCells>().Single();
        Point At(int row, int column) { var cell = (Control)Cells(row).Children[column]; return cell.TranslatePoint(new Point(cell.Bounds.Width / 2, cell.Bounds.Height / 2), window)!.Value; }
        async Task Click(int row, int column, MouseButton button = MouseButton.Left, RawInputModifiers modifiers = RawInputModifiers.None)
        {
            window.MouseDown(At(row, column), button, modifiers); window.MouseUp(At(row, column), button, modifiers); await Settle();
        }
        try
        {
            // Kliknięta komórka tylko do odczytu.
            await Click(0, 1); await Press(Key.C, ctrl);
            Assert.Equal(["1234567,89"], written); Assert.Equal(("Amount", true, false), Assert.Single(results));
            // Strzałki i Ctrl+Insert; pusta komórka czyści schowek, zamiast zostawić w nim poprzednią kwotę.
            await Press(Key.Right); await Press(Key.Insert, ctrl); Assert.Equal("abc", written[^1]);
            await Click(2, 1); await Press(Key.C, ctrl); Assert.Equal("", written[^1]); Assert.Equal(("Amount", true, true), results[^1]);
            // Samo C pisze w komórce, a prawy Alt (Ctrl+Alt) i Ctrl+Shift nie kopiują.
            var count = written.Count;
            await Press(Key.C); await Press(Key.C, ctrl | RawInputModifiers.Alt); await Press(Key.C, ctrl | RawInputModifiers.Shift); Assert.Equal(count, written.Count);
            // Kilka zaznaczonych wierszy: komórka wiersza wskazanego jako ostatni.
            await Click(0, 1); await Click(1, 1, modifiers: ctrl); Assert.Equal(2, list.Selection.Count);
            await Press(Key.C, ctrl); Assert.Equal("-10,00", written[^1]);

            // Otwarty edytor: Ctrl+C należy do pola tekstowego i kopiuje zaznaczony fragment.
            await Click(0, 2); await Press(Key.F2);
            var box = Assert.IsType<TextBox>(Cells(0).Editor);
            box.SelectionStart = 1; box.SelectionEnd = 3; count = written.Count;
            await Press(Key.C, ctrl); await Settle();
            Assert.Equal(count, written.Count); Assert.Same(box, Cells(0).Editor); Assert.Equal("bc", await window.Clipboard!.TryGetTextAsync());
            await Press(Key.Escape);
            // Otwarta lista nie ma tekstu do zaznaczenia — kopiuje się wskazana pozycja, a edycja trwa dalej.
            await Click(0, 3); window.KeyTextInput("b"); await Settle();
            var combo = Assert.IsType<ComboBox>(Cells(0).Editor); await Press(Key.C, ctrl);
            Assert.Equal("Beta", written[^1]); Assert.Same(combo, Cells(0).Editor); await Press(Key.Escape); await Settle();

            // Menu komórki: wartość wskazanej komórki, także w wierszu, który nie był zaznaczony.
            await Click(0, 2, MouseButton.Right);
            var item = Assert.Single(table.OpenedCellMenu!.Items.OfType<MenuItem>());
            Assert.True(table.OpenedCellMenu.IsOpen); Assert.Equal((ConfigurableTable.CopyLabel, "CopyCellValue", true), (item.Header, AutomationProperties.GetAutomationId(item), item.IsEnabled));
            item.RaiseEvent(new Avalonia.Interactivity.RoutedEventArgs(MenuItem.ClickEvent)); await Settle();
            Assert.Equal("abc", written[^1]); table.OpenedCellMenu.Close(); await Settle();
            await Click(1, 1, MouseButton.Right);
            item = Assert.Single(table.OpenedCellMenu!.Items.OfType<MenuItem>()); item.RaiseEvent(new Avalonia.Interactivity.RoutedEventArgs(MenuItem.ClickEvent)); await Settle();
            Assert.Equal("-10,00", written[^1]); table.OpenedCellMenu.Close(); await Settle();
            // Klawisz menu nadal otwiera „Kolumny” (ADR-092 §3.3).
            Assert.Null(table.OpenedHeaderMenu);

            // Wiersz z kursorem przewinięty poza widok.
            await Click(1, 1); list.ScrollIntoView(rows.Length - 1); await Settle(); await Press(Key.C, ctrl); Assert.Equal("-10,00", written[^1]);

            // Niedostępny schowek: bez powodzenia; po zwolnieniu ponowne Ctrl+C działa.
            available = false; count = written.Count; await Press(Key.C, ctrl);
            Assert.Equal((count, ("Amount", false, false)), (written.Count, results[^1]));
            available = true; await Press(Key.C, ctrl); Assert.Equal((count + 1, true), (written.Count, results[^1].Copied));

            // Skrót naciśnięty, gdy poprzednie kopiowanie jeszcze czeka na schowek: na końcu zostaje ostatnia komórka, a komunikat jest jeden.
            var gate = new TaskCompletionSource<bool>(); var order = new List<string>();
            table.ClipboardWriter = text => { order.Add(text); return order.Count == 1 ? gate.Task : Task.FromResult(true); };
            count = results.Count;
            await Press(Key.C, ctrl); await Press(Key.Left); await Press(Key.C, ctrl); await Press(Key.Right); await Press(Key.Right); await Press(Key.Left); await Press(Key.Left); await Press(Key.C, ctrl);
            Assert.Equal(["-10,00"], order); gate.SetResult(false); await Settle();
            Assert.Equal(["-10,00", "2"], order); Assert.Equal((count + 1, ("Id", true, false)), (results.Count, results[^1]));
        }
        finally { window.Close(); await Settle(); }
    }

    // Każda tabela okna głównego ma listę wierszy, którą obsługuje wspólne kopiowanie.
    public static void EveryTableSupportsCopy(Window window)
    {
        var tables = window.GetLogicalDescendants().OfType<ConfigurableTable>().ToArray();
        Assert.True(tables.Length > 25, $"Znaleziono tylko {tables.Length} tabel.");
        Assert.All(tables, x => Assert.True(x.Rows is ListBox, $"Tabela {x.TableId} nie ma wspólnej listy wierszy."));
    }
}
