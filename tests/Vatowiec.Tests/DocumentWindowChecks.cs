using Avalonia;
using Avalonia.Automation;
using Avalonia.Controls;
using Avalonia.Headless;
using Avalonia.Input;
using Avalonia.LogicalTree;
using Avalonia.Threading;
using Avalonia.VisualTree;
using Vatowiec.Desktop;
using Vatowiec.Desktop.ViewModels;
using Vatowiec.SharedContracts;

namespace Vatowiec.Tests;

// Przegląd 2026-12-24 (E1, E2, E5): okno główne z ekranem Dokumenty w trybie bez ekranu — edycja szczegółów pod listą i listy
// wyboru formularza. Wywołuje je DesktopStartupSmokeTests (Avalonia uruchamia się raz na proces). Dane fikcyjne.
internal static class DocumentWindowChecks
{
    private static async Task Settle(int milliseconds = 60)
    {
        Dispatcher.UIThread.RunJobs(); await Task.Delay(milliseconds); Dispatcher.UIThread.RunJobs();
    }

    private static DocumentListItem Item(int id) => new(id, 1, "FS", "Sale", $"FV {id}/2026", null, new(2026, 11, 2), null, "PLN", 123m, null, null, 1, "Dane fikcyjne", "AAAAAAAAAAE=");

    private static async Task InWindow(Func<MainWindow, MainViewModel, WorkspaceTestApi, Task> check, string? invoiceKind = "VAT")
    {
        var api = new WorkspaceTestApi
        {
            AdditionalPermissions = ["ViewDocuments", "EditDocuments"],
            DocumentList = [Item(7), Item(9)],
            DocumentInvoiceKind = invoiceKind,
            OpenedDocument = new DocumentResponse(7, WorkspaceTestApi.A, new DocumentData(new DocumentHeaderData(1, Number: "FV 7/2026", IssueDate: new(2026, 11, 2), SaleDate: new(2026, 11, 1), CurrencyCode: "PLN"),
                Lines: [new(1, Name: "Usługa A", NetAmount: 60m, VatAmount: 13.8m, VatRateId: 1), new(2, Name: "Usługa B", NetAmount: 40m, VatAmount: 9.2m, VatRateId: 1)],
                Descriptions: [new(1, 1, "Klucz", "Opis drugiej pozycji")]), null, DateTimeOffset.UtcNow, DateTimeOffset.UtcNow, "AAAAAAAAAAE=")
            { LineIds = [71, 72] }
        };
        var delay = DocumentDetailsViewModel.Delay;
        DocumentDetailsViewModel.Delay = TimeSpan.FromMilliseconds(20);
        using var model = new MainViewModel(_ => api) { UserName = "fixture" };
        var window = new MainWindow(model) { Width = 1700, Height = 1000 };
        try
        {
            window.Show(); await Settle();
            await model.Login("memory-only"); model.SelectedCompany = model.Companies[0]; await model.OpenCompany(); await Settle();
            await model.OpenDocuments(); await Settle();
            await check(window, model, api);
        }
        finally
        {
            DocumentDetailsViewModel.Delay = delay;
            window.Close();
            if (model.DiscardPrompt) model.ConfirmDiscard();
            await Settle();
        }
    }

    // ADR-049 §7.4: zakładka „Zaliczki” pojawia się przy fakturze końcowej, a jej tabela pokazuje dane każdej zaliczki.
    internal static Task AdvancesAreShownForFinalInvoice() => InWindow(async (window, model, api) =>
    {
        var screen = model.Documents!;
        var plain = api.OpenedDocument!;
        screen.Selected = screen.Rows[0]; await screen.Details.Loading; await Settle();
        var tab = window.GetVisualDescendants().OfType<TabItem>().Single(x => x.IsEffectivelyVisible && Equals(x.Header, "Księga")).GetVisualParent()!.GetVisualChildren().OfType<TabItem>().Last();
        Assert.Equal(("Zaliczki", false), (tab.Header, tab.IsVisible));
        api.OpenedDocument = plain with
        {
            Id = 9,
            Advances = [new(DocumentAdvanceSources.Document, "ZAL 3/2026", new(2026, 10, 5), "5555555555-20261005-AAAAAAAAAAAA-01", 246m, "PLN", 5),
                new(DocumentAdvanceSources.Missing, null, null, "5555555555-20261010-BBBBBBBBBBBB-01", null, null, null)]
        };
        screen.Selected = screen.Rows[1]; await screen.Details.Loading; await Settle();
        Assert.True(tab.IsVisible);
        screen.Details.Tab = DocumentDetailsViewModel.AdvancesTab; await Settle(500);
        var table = window.GetVisualDescendants().OfType<ConfigurableTable>().Single(x => x.Name == "DetailAdvanceTable" && x.IsEffectivelyVisible);
        var texts = table.GetVisualDescendants().OfType<TextBlock>().Select(x => x.Text).ToArray();
        Assert.Superset(new HashSet<string?> { "Numer faktury zaliczkowej", "ZAL 3/2026", "5555555555-20261010-BBBBBBBBBBBB-01", DocumentAdvanceRow.InDocuments, DocumentAdvanceRow.Missing }, texts.ToHashSet());
    });

    private static TableFiltersButton[] FiltersButtons(Window window) => [.. window.GetVisualDescendants().OfType<TableFiltersButton>().Where(x => x.IsEffectivelyVisible)];
    private static async Task ClickOn(Window window, Control control)
    {
        var point = control.TranslatePoint(new Point(control.Bounds.Width / 2, control.Bounds.Height / 2), window)!.Value;
        window.MouseDown(point, MouseButton.Left); window.MouseUp(point, MouseButton.Left); await Settle();
    }

    // ADR-079 §17: przycisk na pasku filtrów liczy filtry kolumn i usuwa je jednym kliknięciem; okres, wyszukiwanie i firma zostają.
    internal static Task FiltersAreClearedFromToolbar() => InWindow(async (window, model, api) =>
    {
        var table = window.GetVisualDescendants().OfType<ConfigurableTable>().Single(x => x.Name == "DocumentTable");
        var button = Assert.Single(FiltersButtons(window));
        Assert.Equal((0, false, "DocumentsClearFiltersButton"), (button.Count, button.IsEffectivelyEnabled, AutomationProperties.GetAutomationId(button)));
        Assert.True(button.TranslatePoint(new Point(0, button.Bounds.Height), window)!.Value.Y <= table.TranslatePoint(default, window)!.Value.Y);
        var width = button.Bounds.Width;
        TextBlock Title(string column) => table.HeaderCells.GetVisualDescendants().OfType<TextBlock>().Single(x => x.Classes.Contains("tableColumnTitle") && x.Text == model.DocumentColumns.Single(c => c.Id == column).Label);
        Assert.DoesNotContain("filtered", Title("Number").Classes);

        model.Documents!.SearchText = "FV"; await model.ChangeSort("Documents", "Number", false); await Settle();
        await model.ApplyFilter("Documents", "Number", new("Number", ["FV 7/2026"]));
        await model.ApplyFilter("Documents", "IssueDate", new("IssueDate", From: "2026-11-01", To: "2026-11-30")); await Settle();
        var before = api.DocumentSearches[^1]; var company = model.SelectedCompany; var period = model.Documents.Period.Value;
        Assert.Equal((2, 2, true), (before.Filters!.Length, button.Count, button.IsEffectivelyEnabled));
        Assert.Equal(width, button.Bounds.Width, 1.0); // pasek nie zmienia układu
        Assert.Contains(button.GetVisualDescendants().OfType<TextBlock>(), x => x.Text == "2" && x.IsEffectivelyVisible);
        Assert.Equal("Usuń filtry kolumn (2)", AutomationProperties.GetName(button));
        Assert.Contains(Title("Number").Text!, (string)ToolTip.GetTip(button)!);
        Assert.Contains("filtered", Title("Number").Classes);
        // Menu nagłówka zostaje i ma to samo polecenie.
        table.OpenHeaderMenu(); await Settle();
        Assert.True(table.OpenedHeaderMenu!.Items.OfType<MenuItem>().Single(x => Equals(x.Header, "Usuń wszystkie filtry")).IsEnabled);
        table.OpenedHeaderMenu.Close(); await Settle();

        var searches = api.DocumentSearches.Count;
        await ClickOn(window, button);
        var after = api.DocumentSearches[^1];
        Assert.Equal(searches + 1, api.DocumentSearches.Count); Assert.Null(after.Filters); Assert.Empty(model.DocumentFilters);
        Assert.Equal((before.Period, before.Text, "FV"), (after.Period, after.Text, after.Text)); Assert.Equal(before.Sort, after.Sort);
        Assert.Equal((period, company), (model.Documents.Period.Value, model.SelectedCompany));
        Assert.Equal((0, false), (button.Count, button.IsEffectivelyEnabled)); Assert.DoesNotContain("filtered", Title("Number").Classes);
        Assert.Contains("Przycisk „Usuń filtry kolumn”", model.Trail.Text);

        // Tabela szczegółów ma własny przycisk nad nagłówkiem — tylko gdy ma filtry; pasek ekranu liczy dalej filtry listy.
        model.Documents.Selected = model.Documents.Rows[0]; await model.Documents.Details.Loading; await Settle();
        await model.ApplyFilter("Documents", "Number", new("Number", ["FV 7/2026"]));
        await model.ApplyFilter("DocumentLines", "Name", new("Name", ["Usługa A"])); await Settle();
        var own = Assert.Single(FiltersButtons(window), x => x != button);
        Assert.Equal((1, "DetailLineTable", 1), (own.Count, own.Table!.Name, button.Count));
        await ClickOn(window, own);
        Assert.Empty(model.FiltersOf("DocumentLines")); Assert.Single(model.DocumentFilters); Assert.Same(button, Assert.Single(FiltersButtons(window)));
    });

    // ADR-079 §19: „Filtruj według tej wartości” z menu komórki — serwer dostaje filtr tej kolumny, a filtry pozostałych, sortowanie, okres i szukany tekst zostają.
    internal static Task CellValueFiltersTable() => InWindow(async (window, model, api) =>
    {
        api.DocumentList = [Item(7), Item(9)];
        model.Documents!.SearchText = "FV"; await model.ChangeSort("Documents", "Number", true); await Settle();
        await model.ApplyFilter("Documents", "IssueDate", new("IssueDate", From: "2026-11-01", To: "2026-11-30"));
        await model.ApplyFilter("Documents", "Number", new("Number", ["coś innego"])); await Settle();
        var table = window.GetVisualDescendants().OfType<ConfigurableTable>().Single(x => x.Name == "DocumentTable");
        var list = window.GetVisualDescendants().OfType<ListBox>().Single(x => x.Name == "DocumentRowsList");
        async Task<MenuItem> Menu(int row, string column)
        {
            var cells = list.ContainerFromIndex(row)!.GetVisualDescendants().OfType<TableCells>().Single();
            var cell = (Control)cells.Children[model.DocumentColumns.Select((c, i) => (c.Id, i)).Single(x => x.Id == column).i];
            var at = cell.TranslatePoint(new Point(Math.Min(12, cell.Bounds.Width / 2), cell.Bounds.Height / 2), window)!.Value;
            window.MouseDown(at, MouseButton.Right); window.MouseUp(at, MouseButton.Right); await Settle();
            Assert.Equal([ConfigurableTable.CopyLabel, ConfigurableTable.FilterLabel], table.OpenedCellMenu!.Items.OfType<MenuItem>().Take(2).Select(x => x.Header as string));
            return table.OpenedCellMenu.Items.OfType<MenuItem>().Single(x => AutomationProperties.GetAutomationId(x) == "FilterByCellValue");
        }
        var before = api.DocumentSearches[^1]; var count = api.DocumentSearches.Count;
        var item = await Menu(1, "Number"); Assert.True(item.IsEnabled);
        item.RaiseEvent(new Avalonia.Interactivity.RoutedEventArgs(MenuItem.ClickEvent)); await Settle(150);
        table.OpenedCellMenu!.Close(); await Settle();
        var after = api.DocumentSearches[^1];
        Assert.Equal(count + 1, api.DocumentSearches.Count);
        Assert.Equal([Item(9).Number!], after.Filters!.Single(x => x.Column == "Number").Values!);
        Assert.Equal(("2026-11-01", 2), (after.Filters!.Single(x => x.Column == "IssueDate").From, after.Filters!.Length));
        Assert.Equal((before.Period, before.Text, before.Sort![0]), (after.Period, after.Text, after.Sort![0]));
        Assert.Contains("Przycisk „Filtruj według tej wartości”", model.Trail.Text);
        // Bez autofiltru lejka nie ma, więc nie ma też tej pozycji.
        table.RaiseEvent(new TableMenuEventArgs(ConfigurableTable.TableMenuEvent, "Documents", TableMenuAction.AutoFilter, on: false)); await Settle(150);
        var number = list.ContainerFromIndex(0)!; var point = number.TranslatePoint(new Point(60, number.Bounds.Height / 2), window)!.Value;
        window.MouseDown(point, MouseButton.Right); window.MouseUp(point, MouseButton.Right); await Settle();
        Assert.DoesNotContain(table.OpenedCellMenu!.Items.OfType<MenuItem>(), x => Equals(x.Header, ConfigurableTable.FilterLabel));
        table.OpenedCellMenu.Close(); await Settle();
    });

    // ADR-092 §11.28: „Poprzedni / Następny dokument” w kolumnie operacji formularza — pytanie o niezapisane zmiany, zakładka i wiersz po zamknięciu.
    internal static Task DocumentsAreBrowsedInForm() => InWindow(async (window, model, api) =>
    {
        api.OpenedDocument = null;
        api.DocumentList = [.. Enumerable.Range(1, 60).Select(Item)];
        var screen = model.Documents!;
        await screen.Search(); await Settle();
        Button Operation(string id) => window.GetVisualDescendants().OfType<Button>().Single(x => x.IsEffectivelyVisible && AutomationProperties.GetAutomationId(x) == id);
        screen.Selected = screen.Rows[0]; await Settle();
        await screen.Open(); await Settle();
        var column = window.GetVisualDescendants().OfType<OperationColumn>().Single(x => x.IsEffectivelyVisible).GetVisualDescendants().OfType<Button>().Where(x => x.Classes.Contains("operation")).ToArray();
        Assert.Equal(["PreviousDocument", "NextDocument", "CloseDocument"], column[^3..].Select(AutomationProperties.GetAutomationId));
        Assert.Equal((false, true), (Operation("PreviousDocument").IsEffectivelyEnabled, Operation("NextDocument").IsEffectivelyEnabled));
        var tabs = window.GetVisualDescendants().OfType<TabControl>().Single(x => x.Name == "DocumentTabs");
        tabs.SelectedIndex = 3; await Settle();
        await ClickOn(window, Operation("NextDocument"));
        Assert.Equal((2, 3, true), (screen.Editor!.Response!.Id, tabs.SelectedIndex, Operation("PreviousDocument").IsEffectivelyEnabled));

        // Trzy odpowiedzi w oknie pytania; „Anuluj” zostawia dokument i wpisaną treść.
        screen.Editor.Number = "ZMIENIONY"; await Settle();
        foreach (var (answer, shown) in new[] { ("CancelChoice", 2), ("Choice1", 3) })
        {
            await ClickOn(window, Operation("NextDocument")); for (var i = 0; i < 40 && window.OwnedWindows.Count == 0; i++) await Settle(25);
            var question = Assert.Single(window.OwnedWindows);
            Assert.Contains(question.GetVisualDescendants().OfType<TextBlock>(), x => x.Text == DocumentsViewModel.UnsavedQuestion);
            Assert.Equal(["Anuluj", .. DocumentsViewModel.UnsavedAnswers], question.GetVisualDescendants().OfType<Button>().Select(x => x.Content));
            Press(Part<Button>(question, answer)); await Settle();
            Assert.Equal((shown, 0), (screen.Editor!.Response!.Id, window.OwnedWindows.Count));
            if (shown == 2) Assert.Equal("ZMIENIONY", screen.Editor.Number);
        }
        Assert.Empty(api.SavedDocuments);
        while (screen.CanGoNext) await screen.Next();
        await Settle();
        Assert.Equal((60, false), (screen.Editor!.Response!.Id, Operation("NextDocument").IsEffectivelyEnabled));
        await ClickOn(window, Operation("CloseDocument")); await Settle();
        // Lista stoi na ostatnio oglądanym dokumencie, a jego wiersz widać.
        var list = window.GetVisualDescendants().OfType<ListBox>().Single(x => x.Name == "DocumentRowsList");
        Assert.Equal((60, 59), (screen.Selected!.Id, list.SelectedIndex));
        var row = Assert.IsAssignableFrom<Control>(list.ContainerFromIndex(59));
        Assert.InRange(row.TranslatePoint(default, list)!.Value.Y, 0, list.Bounds.Height - row.Bounds.Height + 1);
        Assert.Contains("Przycisk „Następny dokument”", model.Trail.Text);
    });

    // ADR-079 §18: nagłówek sortuje pojedynczym kliknięciem albo dwuklikiem; Shift, przeciąganie, szerokość i autofiltr działają w obu trybach.
    internal static Task HeaderSortsWithChosenClick() => InWindow(async (window, model, api) =>
    {
        var table = window.GetVisualDescendants().OfType<ConfigurableTable>().Single(x => x.Name == "DocumentTable");
        // Odstęp dłuższy niż czas dwukliku: następne kliknięcie jest znowu pierwsze.
        static Task Pause() => Settle(550);
        Point At(string column, double x = 20)
        {
            var left = 0d;
            foreach (var c in table.HeaderCells.Columns!) { if (c.Id == column) break; left += c.Width ?? TableLayouts.DefaultWidth(c.Id); }
            return table.HeaderCells.TranslatePoint(new Point(left + x, table.HeaderCells.Bounds.Height / 2), window)!.Value;
        }
        double Width(string column) => model.DocumentColumns.Single(c => c.Id == column).Width ?? TableLayouts.DefaultWidth(column);
        async Task Click(string column, int count = 1, RawInputModifiers modifiers = RawInputModifiers.None)
        {
            await Pause();
            for (var i = 0; i < count; i++) { window.MouseDown(At(column), MouseButton.Left, modifiers); window.MouseUp(At(column), MouseButton.Left, modifiers); await Settle(30); }
            await Settle();
        }
        async Task Drag(Point from, Point to)
        {
            await Pause();
            window.MouseDown(from, MouseButton.Left); window.MouseMove(new Point((from.X + to.X) / 2, from.Y), RawInputModifiers.LeftMouseButton);
            window.MouseMove(to, RawInputModifiers.LeftMouseButton); window.MouseUp(to, MouseButton.Left); await Settle(150);
        }
        async Task Choose()
        {
            table.OpenHeaderMenu(); await Settle();
            var item = table.OpenedHeaderMenu!.Items.OfType<MenuItem>().Single(x => Equals(x.Header, "Sortuj dwuklikiem"));
            Assert.Equal(model.SortsOnDoubleClick, item.IsChecked);
            item.RaiseEvent(new Avalonia.Interactivity.RoutedEventArgs(MenuItem.ClickEvent)); table.OpenedHeaderMenu.Close(); await Settle();
        }
        (string, bool)[] Sort() => [.. model.DocumentSort.Select(x => (x.Column, x.Descending))];
        var shown = table.HeaderCells.Columns!.Select(x => x.Id).ToArray();
        var (first, second) = ("Number", "IssueDate");
        Assert.Contains(first, shown); Assert.Contains(second, shown);

        foreach (var twice in new[] { false, true })
        {
            Assert.Equal(twice, model.SortsOnDoubleClick);
            // Każda tabela okna, także na ekranach jeszcze nieotwartych.
            Assert.All(window.GetLogicalDescendants().OfType<ConfigurableTable>(), x => Assert.Equal((x.TableId, twice), (x.TableId, x.HeaderCells.SortsOnDoubleClick)));
            var clicks = twice ? 2 : 1;
            if (twice) { await Click(first); await Click(second, 1, RawInputModifiers.Shift); Assert.Empty(Sort()); }
            await Click(first, clicks); Assert.Equal([(first, false)], Sort());
            await Click(second, clicks, RawInputModifiers.Shift); Assert.Equal([(first, false), (second, false)], Sort());
            await Click(second, clicks, RawInputModifiers.Shift); Assert.Equal([(first, false), (second, true)], Sort());

            // Szerokość i kolejność kolumn — pojedynczym przeciągnięciem, bez zmiany sortowania.
            var width = Width(first);
            await Drag(At(first, width), At(first, width + 40)); Assert.Equal(width + 40, Width(first), 1.0);
            var order = model.DocumentColumns.Select(x => x.Id).ToArray();
            var (left, right) = Array.IndexOf(order, first) < Array.IndexOf(order, second) ? (first, second) : (second, first);
            await Drag(At(right), At(left, 4));
            var moved = model.DocumentColumns.Select(x => x.Id).ToArray();
            Assert.True(Array.IndexOf(moved, right) < Array.IndexOf(moved, left), string.Join(", ", moved));
            Assert.Equal([(first, false), (second, true)], Sort());

            // Lejek otwiera filtr jednym kliknięciem i nie sortuje.
            var funnel = table.HeaderCells.GetVisualDescendants().OfType<Button>().Single(x => AutomationProperties.GetAutomationId(x) == "Filter" + first);
            await Pause(); var opened = window.OpenedFilter;
            await ClickOn(window, funnel); Assert.NotSame(opened, window.OpenedFilter); window.OpenedFilter!.Flyout.Hide(); await Settle();
            Assert.Equal([(first, false), (second, true)], Sort());

            // Trzeci stan: bez sortowania.
            await Click(first, clicks); await Click(first, clicks); await Click(first, clicks);
            while (model.DocumentSort.Length > 0) await model.ChangeSort("Documents", model.DocumentSort[0].Column, false);
            await Choose();
        }
        Assert.False(model.SortsOnDoubleClick);
    });

    // ADR-082 §11: zestawienie sum KPiR pokazuje kwoty serwera pod właściwym nagłówkiem, w każdej szerokości okna w całości i bez zabierania miejsca tabeli.
    internal static Task KpirSumsMatchServer() => InWindow(async (window, model, api) =>
    {
        var (month, year) = (KpirSummaryTests.Month, KpirSummaryTests.Year);
        api.KpirSums = (month, year);
        await model.OpenKpir(); await Settle();
        (string Label, decimal Month, decimal Year)[] expected =
        [
            ("Sprzedaż", month.SalesRevenue, year.SalesRevenue), ("Pozostałe", month.OtherRevenue, year.OtherRevenue), ("Razem przychód", month.TotalRevenue, year.TotalRevenue),
            ("Zakup towarów", month.PurchaseGoods, year.PurchaseGoods), ("Koszty uboczne", month.IncidentalCosts, year.IncidentalCosts), ("Wynagrodzenia", month.Salaries, year.Salaries),
            ("Pozostałe", month.OtherExpenses, year.OtherExpenses), ("Razem wydatki", month.TotalExpenses, year.TotalExpenses),
            ("Kolumna wolna", month.FreeAmount, year.FreeAmount), ("Koszty B+R", month.ResearchAmount, year.ResearchAmount)
        ];
        var lines = new List<int>();
        foreach (var width in new[] { 1700, 1200, 900 })
        {
            window.Width = width; await Settle();
            var sums = window.GetVisualDescendants().OfType<AmountSummary>().Single(x => x.IsEffectivelyVisible);
            lines.Add(sums.LineCount);
            Rect Place(Control x) => new(x.TranslatePoint(default, sums)!.Value, x.Bounds.Size);
            var texts = sums.GetVisualChildren().OfType<TextBlock>().ToArray();
            var heads = texts.Where(x => x.Classes.Contains("summaryHead") && x.Text != "").ToArray();
            Assert.Equal(expected.Select(x => x.Label), heads.Select(x => x.Text));
            var names = texts.Where(x => x.Classes.Contains("summaryRow") && x.Bounds.Height > 0).ToArray();
            Assert.Equal(sums.LineCount * 2, names.Length);
            foreach (var ((label, monthAmount, yearAmount), title) in expected.Zip(heads))
            {
                var head = Place(title);
                // Pod nagłówkiem: najpierw okres, potem od początku roku.
                var below = texts.Where(x => x.Classes.Contains("summaryAmount") && Math.Abs(Place(x).Right - head.Right) < 0.6 && Place(x).Y > head.Y).OrderBy(x => Place(x).Y).Take(2).ToArray();
                Assert.Equal((label, DocumentText.Amount(monthAmount), DocumentText.Amount(yearAmount)), (label, below[0].Text, below[1].Text));
                Assert.All(below, x => Assert.Equal(label.StartsWith("Razem", StringComparison.Ordinal) ? Avalonia.Media.FontWeight.SemiBold : Avalonia.Media.FontWeight.Normal, x.FontWeight));
                Assert.All(below.Append(title), x => Assert.Equal(Avalonia.Media.TextAlignment.Right, x.TextAlignment));
                Assert.All(below.Append(title), x =>
                {
                    Assert.True(x.Bounds.Width >= x.DesiredSize.Width - 0.6, $"{width}: {x.Text} ucięte");
                    Assert.InRange(Place(x).Right, 0, sums.Bounds.Width + 0.6);
                    Assert.InRange(Place(x).Bottom, 0, sums.Bounds.Height + 0.6);
                });
            }
            Assert.True(sums.TranslatePoint(new Point(sums.Bounds.Width, 0), window)!.Value.X <= window.Bounds.Width - WorkScreenMetrics.OperationColumnWidth, $"{width}: sumy pod kolumną operacji");
            Assert.InRange(sums.Bounds.Height, 1, sums.LineCount * 62);
        }
        Assert.Equal(1, lines[0]);
        Assert.True(lines[2] is > 1 and <= 4, $"linie zestawienia: {string.Join(", ", lines)}");
        // Rzadkie kolumny bez kwot znikają, bez śladu w zestawieniu.
        api.KpirSums = (month with { FreeAmount = 0, ResearchAmount = 0 }, year with { FreeAmount = 0, ResearchAmount = 0 });
        await model.Kpir!.Load(); await Settle();
        Assert.DoesNotContain(window.GetVisualDescendants().OfType<AmountSummary>().Single(x => x.IsEffectivelyVisible).GetVisualChildren().OfType<TextBlock>(), x => x.Text is "Kolumna wolna" or "Koszty B+R");
    });

    // Ekran z kilkoma widokami: przycisk dotyczy tabeli, którą widać.
    internal static Task FiltersButtonFollowsVisibleTable() => InWindow(async (window, model, api) =>
    {
        await model.OpenVatRegisters(); await Settle();
        Assert.Equal("EntryTable", Assert.Single(FiltersButtons(window)).Table!.Name);
        model.VatRegisters!.View = VatRegistersViewModel.Views[1]; await Settle();
        Assert.Equal("PendingTable", Assert.Single(FiltersButtons(window)).Table!.Name);
        // Ekran bez paska filtrów: przycisk stoi w wierszu tytułu.
        model.CloseDocumentArea(); await model.OpenDeclarations(); await Settle();
        var button = Assert.Single(FiltersButtons(window));
        var title = window.GetVisualDescendants().OfType<TextBlock>().Single(x => x.IsEffectivelyVisible && AutomationProperties.GetAutomationId(x) == "ScreenTitle");
        Assert.Equal(("DeclarationTable", 0), (button.Table!.Name, Grid.GetRow(button)));
        Assert.InRange(button.TranslatePoint(default, window)!.Value.Y, title.TranslatePoint(default, window)!.Value.Y - 8, title.TranslatePoint(new Point(0, title.Bounds.Height), window)!.Value.Y);
    });

    // Każda tabela okna głównego jest podłączona do wspólnego usuwania filtrów.
    internal static void EveryTableClearsFilters(Window window)
    {
        var handler = typeof(ConfigurableTable).GetField(nameof(ConfigurableTable.ClearFiltersRequested), System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.NonPublic)!;
        var tables = window.GetLogicalDescendants().OfType<ConfigurableTable>().ToArray();
        Assert.True(tables.Length > 25, $"Znaleziono tylko {tables.Length} tabel.");
        Assert.All(tables, x => Assert.True(handler.GetValue(x) is not null, $"Tabela {x.TableId} ({x.Name}) nie obsługuje usuwania filtrów."));
    }

    // Kolumna operacji w niskim oknie: przyciski są ciaśniejsze, a „Zapisz do arkusza” i „Zamknij” nie znikają pod dolną krawędzią.
    // Gdy nie starcza nawet tego, kolumnę się przewija.
    internal static Task OperationsFitLowWindow() => InWindow(async (window, model, api) =>
    {
        foreach (var (height, first, scrolls) in new[] { (1000, 0, false), (720, 1, false), (640, 2, false), (480, 2, true), (1000, 0, false) })
        {
            window.Height = height; await Settle();
            var column = window.GetVisualDescendants().OfType<OperationColumn>().Single(x => x.IsEffectivelyVisible);
            var buttons = column.GetVisualDescendants().OfType<Button>().Where(x => x.Classes.Contains("operation")).ToArray();
            Assert.Equal(["DocumentsSheet", "CloseDocuments"], buttons[^2..].Select(AutomationProperties.GetAutomationId));
            Assert.All(buttons, x => Assert.Equal((height, WorkScreenMetrics.OperationSizes[first].MinHeight), (height, x.MinHeight)));
            Assert.All(buttons, x => Assert.Equal(WorkScreenMetrics.OperationColumnWidth, x.Bounds.Width, 1.0));
            if (scrolls) { buttons[^1].BringIntoView(); await Settle(); }
            var strip = window.GetVisualDescendants().OfType<MonthTabs>().Single(x => x.IsEffectivelyVisible).TranslatePoint(default, window)!.Value.Y;
            foreach (var button in scrolls ? buttons[^1..] : buttons)
                Assert.True(button.TranslatePoint(new Point(0, button.Bounds.Height), window)!.Value.Y <= strip, $"{height}: {AutomationProperties.GetAutomationId(button)} pod dolną krawędzią");
        }
    });

    // Zgłoszenie właściciela 2026-12-25: zapamiętany rejestr zakupu — pole wyboru pokazywało „Cała sprzedaż”, a tabela zakup.
    internal static Task RememberedVatRegisterIsShown() => InWindow(async (window, model, api) =>
    {
        foreach (var code in new[] { "Purchase", "Sale:1", "Purchase:5", "Sale" })
        {
            if (code == "Purchase") api.MoreRegisters = [new(5, new() { ["Code"] = "ZAKUP", ["Name"] = "Zakup (100%)", ["Kind"] = "Purchase", ["IsActive"] = "true" }, "AAAAAAAAAAE=")];
            await model.OpenVatRegisters(); await Settle();
            model.VatRegisters!.Register = model.VatRegisters.Registers.Single(x => x.Code == code); await Settle();
            model.CloseDocumentArea(); await Settle();
            // Lista rejestrów przychodzi dopiero po narysowaniu ekranu, jak z prawdziwego serwera.
            api.DictionaryDelay = TimeSpan.FromMilliseconds(80);
            var opening = model.OpenVatRegisters(); await Settle(20);
            await opening; api.DictionaryDelay = null; await Settle();
            var box = window.GetVisualDescendants().OfType<ComboBox>().Single(x => AutomationProperties.GetAutomationId(x) == "VatRegisterChoice");
            Assert.Equal(code, model.VatRegisters!.Register.Code);
            Assert.Equal(model.VatRegisters.Register.Label, (box.SelectedItem as TextChoice)?.Label);
            Assert.DoesNotContain("Trwa inna operacja", model.Message);
        }
        // Wybór w trakcie odczytu jest odrzucony — pole wraca do rejestru, który pokazuje tabela.
        api.DictionaryDelay = TimeSpan.FromMilliseconds(400);
        var busy = model.VatRegisters!.Load(); await Settle(20);
        var choice = window.GetVisualDescendants().OfType<ComboBox>().Single(x => AutomationProperties.GetAutomationId(x) == "VatRegisterChoice");
        choice.SelectedItem = model.VatRegisters.Registers.Single(x => x.Code == "Purchase"); await Settle(20);
        Assert.Contains("Trwa inna operacja", model.Message);
        Assert.Equal("Sale", (choice.SelectedItem as TextChoice)?.Code);
        await busy; api.DictionaryDelay = null; await Settle();
        Assert.Equal(model.VatRegisters.Register.Code, (choice.SelectedItem as TextChoice)?.Code);
    });

    private static T Part<T>(Window window, string id) where T : Control => window.GetVisualDescendants().OfType<T>().Single(x => AutomationProperties.GetAutomationId(x) == id && x.IsEffectivelyVisible);
    private static void Press(Button button) => button.RaiseEvent(new Avalonia.Interactivity.RoutedEventArgs(Button.ClickEvent));

    // ADR-092 §11.24: usunięcie faktury ze środka serii — okno z trzema odpowiedziami i lista zmian; z rodzaju dokumentu przycisk prowadzi do serii.
    internal static Task NumberGapIsAskedInWindow_AndKindOpensItsSeries() => InWindow(async (window, model, api) =>
    {
        async Task<Window> Dialog()
        {
            for (var i = 0; i < 40 && window.OwnedWindows.Count == 0; i++) await Settle(25);
            var dialog = Assert.Single(window.OwnedWindows); await Settle();
            return dialog;
        }
        api.RemovalQuestion = new("zgoda", [new(DocumentQuestion.NumberGap, "Zwolni się numer dokumentu FV 7/2026.") { Field = DocumentFields.Number, Renumber = [new(9, "FV 9/2026", "FV 8/2026")] }]);
        var documents = model.Documents!;
        documents.Selected = documents.Rows.Single(x => x.Id == 7); await Settle();
        var removing = documents.Remove();
        var dialog = await Dialog();
        Assert.Equal(["Zostaw lukę", "Przenumeruj następne"], new[] { "Choice0", "Choice1" }.Select(x => Part<Button>(dialog, x).Content as string));
        Assert.True(Part<Button>(dialog, "CancelChoice").IsFocused);
        Press(Part<Button>(dialog, "CancelChoice")); await removing; await Settle();
        Assert.Equal(2, api.DocumentList.Length);

        removing = documents.Remove();
        dialog = await Dialog(); Press(Part<Button>(dialog, "Choice1")); await Settle();
        dialog = await Dialog();
        Assert.Contains(dialog.GetVisualDescendants().OfType<TextBlock>(), x => x.Text?.Contains("FV 9/2026 → FV 8/2026") == true);
        Press(dialog.GetVisualDescendants().OfType<Button>().Single(x => !x.IsCancel)); await removing; await Settle();
        Assert.Equal([DocumentFields.Number], api.Removals[^1].Agreement!.Renumber);
        Assert.DoesNotContain(api.DocumentList, x => x.Id == 7);

        model.CloseDocumentArea(); await Settle();
        await model.OpenDocumentDictionaries("DocumentKinds"); await Settle();
        var screen = model.DocumentDictionaries!;
        screen.Selected = screen.Rows[0]; screen.Open(); await Settle();
        var button = window.GetVisualDescendants().OfType<Button>().Single(x => AutomationProperties.GetAutomationId(x) == "OpenSeries" && x.IsEffectivelyVisible && x.Content as string == "Otwórz serię…");
        Press(button);
        for (var i = 0; i < 40 && screen.GapsText is null; i++) await Settle(25);
        Assert.Equal("Brakuje numerów dokumentów: 15/2026, 17/2026.", Part<SelectableTextBlock>(window, "SeriesGaps").Text);
        screen.Cancel();
    });

    private static ListBox List(Window window, string id) => window.GetVisualDescendants().OfType<ListBox>().Single(x => AutomationProperties.GetAutomationId(x) == id);

    private static async Task Press(Window window, Key key)
    {
        window.KeyPress(key, RawInputModifiers.None, PhysicalKey.None, null); window.KeyRelease(key, RawInputModifiers.None, PhysicalKey.None, null); await Settle();
    }

    private static async Task Click(Window window, Control target)
    {
        var at = target.TranslatePoint(new Point(30, target.Bounds.Height / 2), window)!.Value;
        window.MouseDown(at, MouseButton.Left); window.MouseUp(at, MouseButton.Left); await Settle();
    }

    private static async Task<ListBox> EditFirstDate(Window window, DocumentsViewModel screen)
    {
        screen.Selected = screen.Rows[0]; await Settle(150); await screen.Details.Loading; await Settle();
        var lines = List(window, "DocumentDetailLines");
        lines.SelectedIndex = 0;
        lines.FindAncestorOfType<ConfigurableTable>()!.CurrentColumn = "LineSaleDate";
        lines.ContainerFromIndex(0)!.Focus(); await Settle();
        await Press(window, Key.F2);
        Assert.NotNull(lines.ContainerFromIndex(0)!.GetVisualDescendants().OfType<TableCells>().Single().Editor);
        return lines;
    }

    // ADR-092 §11.26: prawy przycisk na pozycji → kartoteka towarów; znak ⚠ przy miesiącu VAT innym niż miesiąc dokumentu.
    public static Task LineIsSavedAsProductFromRowMenu() => InWindow(async (window, model, api) =>
    {
        api.CatalogProducts = [new(2, null, "Usługa B")];
        api.DocumentList = [Item(7) with { VatPeriods = "202612", VatPeriod = 202612, VatRegisterIds = "1" }, Item(9)];
        model.CloseDocumentArea(); await Settle(); await model.OpenDocuments(); await Settle();
        var screen = model.Documents!;
        var mark = window.GetVisualDescendants().OfType<TextBlock>().Single(x => AutomationProperties.GetAutomationId(x) == "CellWarningVatPeriod");
        Assert.Contains("grudzień 2026", ToolTip.GetTip(mark) as string);

        screen.Selected = screen.Rows[0]; await Settle(150); await screen.Details.Loading; await Settle();
        var lines = List(window, "DocumentDetailLines");
        var table = lines.FindAncestorOfType<ConfigurableTable>()!;
        var row = lines.ContainerFromIndex(1)!;
        var at = row.TranslatePoint(new Point(30, row.Bounds.Height / 2), window)!.Value;
        window.MouseDown(at, MouseButton.Right); window.MouseUp(at, MouseButton.Right); await Settle();
        var items = table.OpenedCellMenu!.Items.OfType<MenuItem>().ToArray(); var item = items[^1];
        Assert.Equal([ConfigurableTable.CopyLabel, ConfigurableTable.FilterLabel, DocumentDetailsView.SaveAsProductLabel], items.Select(x => x.Header as string)); // ADR-079 §16, §19
        Assert.True(table.OpenedCellMenu.IsOpen); Assert.True(item.IsEnabled);
        item.RaiseEvent(new Avalonia.Interactivity.RoutedEventArgs(MenuItem.ClickEvent)); await Settle(150);
        Assert.Equal("Usługa B", Assert.Single(api.SavedDictionaryRows).Values["Name"]);
        Assert.Equal((DocumentFields.Product, "2", (int?)2), (api.DocumentPatches[^1].Changes[0].Field, api.DocumentPatches[^1].Changes[0].Value, api.DocumentPatches[^1].Changes[0].Line));
        Assert.Contains("Przycisk „Zapisz w kartotece towarów i usług”", model.Trail.Text);
        table.OpenedCellMenu.Close(); await Settle();
    });

    // E2: F2 i Enter na pustej dacie pozycji niczego nie zapisują.
    public static Task EmptyLineDateStaysEmpty() => InWindow(async (window, model, api) =>
    {
        await EditFirstDate(window, model.Documents!);
        await Press(window, Key.Enter);
        Assert.Empty(api.DocumentPatches);
    });

    // E1: wartość wpisana w szczegółach zapisuje się po kliknięciu innego dokumentu.
    public static Task TypedDateIsSavedWhenAnotherDocumentIsClicked() => InWindow(async (window, model, api) =>
    {
        var lines = await EditFirstDate(window, model.Documents!);
        window.KeyTextInput("15.11.2026"); await Settle();
        var list = window.GetVisualDescendants().OfType<ListBox>().Single(x => x.ItemsSource == (System.Collections.IEnumerable)model.Documents!.Rows);
        await Click(window, list.ContainerFromIndex(1)!); await Settle(150);
        Assert.Equal(9, model.Documents!.Selected?.Id);
        var sent = Assert.Single(api.DocumentPatches);
        Assert.Equal(("Line.LineSaleDate", "2026-11-15", (int?)1), (sent.Changes[0].Field, sent.Changes[0].Value, sent.Changes[0].Line));
    });

    // E5: dodanie pozycji nie kasuje przypisania opisu do pozycji.
    public static Task AddedLineKeepsDescriptionAssignment() => InWindow(async (window, model, _) =>
    {
        var screen = model.Documents!;
        await screen.OpenId(7); await Settle();
        var editor = screen.Editor!;
        Assert.Equal(1, editor.Descriptions[0].Line.Id);
        var tabs = window.GetVisualDescendants().OfType<TabControl>().Single(x => x.IsEffectivelyVisible && x.Items.OfType<TabItem>().Any(t => (t.Header as string) == "Opisy"));
        tabs.SelectedItem = tabs.Items.OfType<TabItem>().Single(t => (t.Header as string) == "Opisy"); await Settle();
        Assert.Equal(1, editor.Descriptions[0].Line.Id);
        tabs.SelectedIndex = 0; await Settle();
        editor.AddLine(); await Settle();
        Assert.Equal(1, editor.Descriptions[0].Line.Id);
        tabs.SelectedItem = tabs.Items.OfType<TabItem>().Single(t => (t.Header as string) == "Opisy"); await Settle();
        editor.AddLine(); await Settle();
        Assert.Equal(1, editor.Descriptions[0].Line.Id);
    });

    // ADR-092 §11.19: „Nowy dokument” dodaje wiersz na górze tabeli, a cały dokument da się wpisać klawiaturą bez formularza.
    public static Task NewDocumentIsTypedInTableRow() => InWindow(async (window, model, api) =>
    {
        api.KeepNewDocuments = true;
        var screen = model.Documents!;
        var button = window.GetVisualDescendants().OfType<Button>().Single(x => AutomationProperties.GetAutomationId(x) == "NewDocument" && x.IsEffectivelyVisible);
        await Click(window, button); await Settle(200);
        Assert.False(screen.IsEditing);
        Assert.Equal((8, 8), (screen.Rows[0].Id, screen.Selected?.Id));
        Assert.Equal(0, Assert.Single(Assert.Single(api.SavedDocuments).Data.Parties!).ContractorId);
        var list = window.GetVisualDescendants().OfType<ListBox>().Single(x => x.ItemsSource == (System.Collections.IEnumerable)screen.Rows);
        var table = list.FindAncestorOfType<ConfigurableTable>()!;
        Assert.Equal("Number", table.CurrentColumn);
        async Task Enter(string column, string text)
        {
            for (var i = 0; table.CurrentColumn != column; i++) { Assert.True(i < 12, $"Tab nie doszedł do {column}, jest {table.CurrentColumn}"); await Press(window, Key.Tab); }
            window.KeyTextInput(text); await Settle(40);
            await Press(window, Key.Tab); await Settle(80);
        }
        await Enter("Number", "FV/12");
        await Enter("IssueDate", "05.12.2026");
        await Enter("NetTotal", "100");
        await Enter("VatTotal", "23");
        Assert.Equal(["Number", "IssueDate", "NetTotal", "VatTotal"], api.DocumentPatches.Select(x => x.Changes[0].Field));
        var row = screen.Rows[0];
        Assert.Equal((8, "FV/12", new DateOnly(2026, 12, 5), 100m, 23m, 123m), (row.Id, row.Number, row.IssueDate!.Value, row.NetTotal, row.VatTotal, row.TotalAmount));
        Assert.DoesNotContain(screen.CellStates.Values, x => x.Kind is "Error" or "Conflict" or "Validation");
    }, invoiceKind: null);

    // ADR-092 §11.23: „Nowy” zaczyna od FS z kursorem na rodzaju; wpisanie FZ zamienia go na zakup, a Enter prowadzi po polach zakupu.
    public static Task NewPurchaseStartsFromKind() => InWindow(async (window, model, api) =>
    {
        api.KeepNewDocuments = true; api.HasPurchaseKind = true; api.PatchDelay = TimeSpan.FromMilliseconds(40);
        api.AccountingCategoryList = [new(1, "TOWARY", "Zakup towarów", true)];
        model.CloseDocumentArea(); await Settle(); await model.OpenDocuments(); await Settle(200);
        var screen = model.Documents!;
        await screen.AddRow(); await Settle(250);
        var table = window.GetVisualDescendants().OfType<ListBox>().Single(x => x.ItemsSource == (System.Collections.IEnumerable)screen.Rows).FindAncestorOfType<ConfigurableTable>()!;
        List<string> visited = [];
        async Task Enter(string field, string text)
        {
            Assert.Equal((field, 8), (table.CurrentColumn!, screen.Selected?.Id ?? 0)); visited.Add(field);
            foreach (var letter in text) { window.KeyTextInput(letter.ToString()); await Settle(20); }
            await Press(window, Key.Enter); await Settle(400);
        }
        await Enter(DocumentFields.Kind, "FZ");
        Assert.Equal(("Purchase", "FZ", null), (screen.Rows[0].Direction, screen.Rows[0].KindSymbol, screen.Rows[0].Number));
        table.CurrentColumn = DocumentFields.Number;
        await Enter(DocumentFields.Number, "F/7");
        await Enter(DocumentFields.IssueDate, "05.12.2026");
        await Enter(DocumentFields.ItemName, "stal");
        await Enter(DocumentFields.NetTotal, "100");
        await Enter(DocumentFields.VatRate, "23");
        Assert.Equal(DocumentFields.VatRegister, table.CurrentColumn);
        Assert.Equal((100m, 23m, 123m), (screen.Rows[0].NetTotal, screen.Rows[0].VatTotal, screen.Rows[0].TotalAmount));
        // Rejestru i kategorii program nie wybiera — kursor na nie prowadzi.
        Assert.Null(screen.Rows[0].VatRegisterIds); Assert.Null(screen.Rows[0].AccountingCategoryIds);
        Assert.Equal(DocumentFields.AccountingCategory, screen.NextToFill(screen.Rows[0], DocumentFields.VatRegister, [DocumentFields.AccountingCategory]));
        Assert.All(api.DocumentPatches, x => Assert.True(x.Defaults));
        Assert.DoesNotContain(screen.CellStates.Values, x => x.Kind is "Error" or "Conflict" or "Validation");
    });

    // ADR-092 §11.22: „Nowy” przy sprzedaży — jedno kliknięcie (albo Ctrl+N) i trzy wpisane wartości; Enter prowadzi po nich, a potem zostaje w wierszu.
    public static async Task NewSaleNeedsThreeValues()
    {
        foreach (var keyboard in new[] { false, true })
            await InWindow(async (window, model, api) =>
            {
                api.KeepNewDocuments = true;
                var screen = model.Documents!;
                if (keyboard)
                {
                    window.GetVisualDescendants().OfType<ListBox>().Single(x => x.ItemsSource == (System.Collections.IEnumerable)screen.Rows).Focus(); await Settle();
                    window.KeyPress(Key.N, RawInputModifiers.Control, PhysicalKey.None, null); window.KeyRelease(Key.N, RawInputModifiers.Control, PhysicalKey.None, null);
                }
                else await Click(window, window.GetVisualDescendants().OfType<Button>().Single(x => AutomationProperties.GetAutomationId(x) == "NewDocument" && x.IsEffectivelyVisible));
                await Settle(250);
                Assert.True(Assert.Single(api.SavedDocuments).Defaults);
                Assert.Equal(8, screen.Selected?.Id);
                var table = window.GetVisualDescendants().OfType<ListBox>().Single(x => x.ItemsSource == (System.Collections.IEnumerable)screen.Rows).FindAncestorOfType<ConfigurableTable>()!;
                Assert.Equal((DocumentFields.Kind, "FS"), (table.CurrentColumn, screen.Rows[0].KindSymbol));
                await Press(window, Key.Enter); await Settle();
                Assert.Equal(DocumentFields.Counterparty, table.CurrentColumn);
                // Enter naciśnięty od razu, przed odpowiedzią wyszukiwania: jedyny pasujący kontrahent.
                foreach (var letter in "fikc") { window.KeyTextInput(letter.ToString()); await Settle(20); }
                await Press(window, Key.Enter); await Settle(700);
                Assert.Equal(DocumentFields.ItemName, table.CurrentColumn);
                window.KeyTextInput("odlew"); await Settle(40); await Press(window, Key.Enter); await Settle(80);
                Assert.Equal(DocumentFields.NetTotal, table.CurrentColumn);
                window.KeyTextInput("1000"); await Settle(40); await Press(window, Key.Enter); await Settle(80);
                Assert.Equal((DocumentFields.NetTotal, 8), (table.CurrentColumn, screen.Selected?.Id ?? 0));
                Assert.Equal([DocumentFields.Counterparty, DocumentFields.ItemName, DocumentFields.NetTotal], api.DocumentPatches.Select(x => x.Changes[0].Field));
                Assert.All(api.DocumentPatches, x => Assert.True(x.Defaults));
                Assert.Equal((1, "odlew", 1000m), (screen.Rows[0].CounterpartyId ?? 0, screen.Rows[0].ItemName, screen.Rows[0].NetTotal));
                Assert.DoesNotContain(screen.CellStates.Values, x => x.Kind is "Error" or "Conflict" or "Validation");
            });
    }

    // Uwagi właściciela 2026-12-26, z odpowiedzią serwera po chwili (jak w prawdziwym programie): pierwsza litera kontrahenta nie jest zaznaczona,
    // po zapisie kursor zostaje w wierszu, a wartość pisana w trakcie zapisu poprzedniej nie ginie. Ilość i cena w „Pozycjach” dają kwoty.
    public static Task SaleIsTypedWhileServerAnswers() => InWindow(async (window, model, api) =>
    {
        api.KeepNewDocuments = true; api.PatchDelay = TimeSpan.FromMilliseconds(120);
        var screen = model.Documents!;
        ConfigurableTable Table(System.Collections.IEnumerable rows) => window.GetVisualDescendants().OfType<ListBox>().Single(x => x.ItemsSource == rows).FindAncestorOfType<ConfigurableTable>()!;
        var table = Table(screen.Rows);
        string? Typed() => table.GetVisualDescendants().OfType<TableCells>().Select(x => x.Editor).OfType<Control>().FirstOrDefault() is { } editor
            ? (editor as TextBox ?? editor.GetVisualDescendants().OfType<TextBox>().First()).Text : null;
        bool OnRow() => window.FocusManager?.GetFocusedElement() is Control { DataContext: DocumentListItem { Id: 8 } };
        await screen.AddRow(); await Settle(250); await Press(window, Key.Enter); await Settle();
        foreach (var letter in "fikc") { window.KeyTextInput(letter.ToString()); await Settle(20); }
        Assert.Equal("fikc", Typed());
        await Press(window, Key.Enter); await Settle(700);
        Assert.Equal((DocumentFields.ItemName, true), (table.CurrentColumn, OnRow()));
        window.KeyTextInput("odlew"); await Settle(20); await Press(window, Key.Tab);
        // Następną wartość zaczyna się pisać, zanim nazwa się zapisze.
        window.KeyTextInput("2"); await Settle(250);
        Assert.Equal(2, api.DocumentPatches.Count);
        Assert.Equal(("2", true), (Typed(), OnRow()));
        window.KeyTextInput("5"); await Settle(20); await Press(window, Key.Tab); await Settle(250);
        Assert.Equal((25m, "odlew", true), (screen.Rows[0].NetTotal, screen.Rows[0].ItemName, OnRow()));
        // Tab po zapisie idzie do następnej komórki tego samego wiersza, a nie do filtrów nad listą.
        while (table.CurrentColumn != DocumentFields.Currency) { var before = table.CurrentColumn; await Press(window, Key.Tab); Assert.NotEqual(before, table.CurrentColumn); Assert.True(OnRow()); }
        window.KeyTextInput("P"); await Settle(40); await Press(window, Key.Enter); await Settle(250);
        Assert.Equal("PLN", screen.Rows[0].CurrencyCode);
        // „Pozycje” pod listą: 25 × 150 zł.
        screen.Details.Tab = DocumentDetailsViewModel.LinesTab; await Settle(500);
        var lines = Table(screen.Details.Lines);
        async Task Line(string column, string value)
        {
            lines.CurrentColumn = column;
            var list = lines.GetVisualDescendants().OfType<ListBox>().Single(); list.SelectedIndex = 0; list.ContainerFromIndex(0)!.Focus(); await Settle(20);
            foreach (var letter in value) window.KeyTextInput(letter.ToString());
            await Settle(20); await Press(window, Key.Tab); await Settle(300);
        }
        await Line("VatRate", "23"); await Line("Quantity", "25"); await Line("UnitPriceNet", "150");
        var line = screen.Details.Lines[0];
        Assert.Equal((3750m, 862.5m, 4612.5m), ((decimal?)line.Cell("NetAmount"), (decimal?)line.Cell("VatAmount"), (decimal?)line.Cell("GrossAmount")));
        Assert.Equal((3750m, 862.5m, 4612.5m), (screen.Rows[0].NetTotal, screen.Rows[0].VatTotal, screen.Rows[0].TotalAmount));
        Assert.DoesNotContain(screen.CellStates.Values, x => x.Kind is "Error" or "Conflict" or "Validation");
    });

    // ADR-092 §11.20: pusta firma — pulpit pokazuje pierwsze kroki, a przycisk kliknięty myszą prowadzi do celu.
    public static Task EmptyCompanyShowsFirstSteps() => InWindow(async (window, model, api) =>
    {
        api.KeepNewDocuments = true; api.DocumentList = []; api.DocumentCount = new(0, 0);
        api.TaxSettingsData = new(WorkspaceTestApi.A, null, null, null, null, null, "AAAAAAAAAAE=", true);
        model.CloseDocumentArea(); await Settle(200);
        Assert.True(model.IsDashboard);
        Button[] Buttons() => [.. window.GetVisualDescendants().OfType<Button>().Where(x => x.IsEffectivelyVisible && x.DataContext is CompanyStartAction)];
        Assert.Equal(["StartTaxForm", "StartIncomeTaxOffice", "StartVat", "StartAddDocument", "StartKsef"], Buttons().Select(AutomationProperties.GetAutomationId).Take(5));
        Assert.Equal("StartTaxForm", AutomationProperties.GetAutomationId(Assert.Single(Buttons(), x => x.Classes.Contains("primary"))));
        await Click(window, Buttons().Single(x => AutomationProperties.GetAutomationId(x) == "StartAddDocument")); await Settle(300);
        Assert.False(model.IsDashboard);
        Assert.Single(api.SavedDocuments);
        Assert.Single(model.Documents!.Rows);
    });

    // Zgłoszenie właściciela 2026-12-25: kontrahent wybrany myszą albo klawiaturą z listy podpowiedzi jest kontrahentem dokumentu.
    public static async Task CounterpartyIsTakenFromSuggestions()
    {
        foreach (var way in new[] { "mysz", "Enter", "Tab", "klik obok" })
            await InWindow(async (window, model, _) =>
            {
                var screen = model.Documents!;
                screen.New(); await Settle(150);
                var editor = screen.Editor!;
                // Własna firma jest drugą stroną od razu, a pusty szkic nie pyta o porzucenie.
                Assert.True((editor.IsPurchase ? editor.Buyer : editor.Seller).IsOwnCompany); Assert.False(editor.IsDirty);
                var box = window.GetVisualDescendants().OfType<AutoCompleteBox>().Single(x => AutomationProperties.GetAutomationId(x) == "DocumentCounterparty");
                box.GetVisualDescendants().OfType<TextBox>().First().Focus(); await Settle();
                foreach (var letter in "fikc") { window.KeyTextInput(letter.ToString()); await Settle(20); }
                await Settle(500);
                Assert.True(box.IsDropDownOpen, way);
                if (way == "mysz")
                {
                    var popup = box.GetVisualDescendants().OfType<Avalonia.Controls.Primitives.Popup>().Single();
                    var row = popup.Child!.GetVisualDescendants().OfType<ListBoxItem>().First();
                    var top = TopLevel.GetTopLevel(row)!;
                    var at = row.TranslatePoint(new Point(20, row.Bounds.Height / 2), top)!.Value;
                    top.MouseDown(at, MouseButton.Left); top.MouseUp(at, MouseButton.Left); await Settle(200);
                }
                else
                {
                    await Press(window, Key.Down);
                    if (way == "klik obok") { window.GetVisualDescendants().OfType<TextBox>().First(x => x.Name == "DocumentNumberInput").Focus(); await Settle(); }
                    else await Press(window, way == "Enter" ? Key.Enter : Key.Tab);
                    await Settle(200);
                }
                Assert.Equal((way, false, 1), (way, editor.IsCounterpartyPending, editor.CounterpartyId ?? -1));
                Assert.True((editor.IsPurchase ? editor.Seller : editor.Buyer).HasContractor, way);
            });
    }

    // Zgłoszenie właściciela 2026-12-25: po przełączeniu firmy z menu wszystkie pozycje menu były niedostępne.
    public static Task SwitchedCompanyKeepsMenu() => InWindow(async (window, model, _) =>
    {
        foreach (var company in new[] { WorkspaceTestApi.B, WorkspaceTestApi.A })
        {
            await model.LoadMenuCompanies(); await model.SwitchCompany(company); await Settle(150);
            Assert.Equal(company, model.SelectedCompany?.CompanyId);
            Assert.True(model.CanViewDocuments); Assert.True(model.CanViewContractors);
            Assert.True(window.GetVisualDescendants().OfType<Button>().Single(x => AutomationProperties.GetAutomationId(x) == "MenuDocuments").IsEnabled);
        }
    });
}
