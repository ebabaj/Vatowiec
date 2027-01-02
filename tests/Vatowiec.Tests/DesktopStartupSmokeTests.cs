using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.ApplicationLifetimes;
using Avalonia.Headless;
using Avalonia.Threading;
using Vatowiec.Desktop;
using Vatowiec.Desktop.ViewModels;
using Vatowiec.SharedContracts;
using static Vatowiec.Tests.InstallationSecurityUiTests;

namespace Vatowiec.Tests;

/// <summary>
/// Test dymny startu klienta: prawdziwe okno główne z prawdziwymi powiązaniami XAML, ale w trybie
/// Avalonia Headless (bez ekranu), więc działa w CI bez VATOWIEC_REAL_UI. Testy z [RealSecurityUiFact]
/// są w CI pomijane i nie zauważyły pętli powiązań z ADR-067 (StackOverflow przy otwarciu okna,
/// 2026-12-07 – 2026-12-10). Przepełnienie stosu zabija cały proces testów — przebieg kończy się błędem.
/// </summary>
[Collection("LocalSql")]
public sealed class DesktopStartupSmokeTests
{
    [Fact]
    public async Task MainWindow_SurvivesStartupLoginAndMainScreens()
    {
        var finished = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var thread = new Thread(() =>
        {
            try
            {
                AppBuilder.Configure<SecurityTestApp>().UseHeadless(new AvaloniaHeadlessPlatformOptions { UseHeadlessDrawing = true })
                    .AfterSetup(_ => Dispatcher.UIThread.Post(async () =>
                    {
                        var lifetime = (IClassicDesktopStyleApplicationLifetime)Application.Current!.ApplicationLifetime!;
                        var api = new WorkspaceTestApi();
                        using var model = new MainViewModel(_ => api) { UserName = "fixture" };
                        var window = new MainWindow(model) { Width = 1400, Height = 900 }; lifetime.MainWindow = window;
                        try
                        {
                            // Ekran logowania: tu padał program po ADR-067.
                            window.Show(); await Settle();
                            Assert.True(model.IsLogin);
                            await model.Login("memory-only"); await Settle();
                            Assert.True(model.IsCompanySelection);
                            model.SelectedCompany = model.Companies[0]; await model.OpenCompany(); await Settle();
                            Assert.True(model.IsDashboard);
                            await model.NavigateContractors(); await Settle();
                            Assert.Single(model.Contractors);
                            // Karta kontrahenta: podgląd, edycja (forma działalności) i kontakty (stanowisko).
                            model.SelectedContractor = model.Contractors[0];
                            await model.ShowContractor(); await Settle();
                            Assert.True(model.IsContractorReadOnly);
                            await model.StartContractorEdit(); await Settle();
                            Assert.False(model.IsContractorReadOnly);
                            model.Card!.SelectedTab = 2; await Settle();
                            Assert.True(model.Card!.IsContactsTab);
                            model.Card!.NewDetail(); await Settle();
                            Assert.True(model.Card!.IsDetailEditing);
                            model.Card!.CancelDetail(); await Settle();
                            model.CancelEditor(); if (model.DiscardPrompt) model.ConfirmDiscard(); await Settle();
                            Assert.False(model.IsEditing);
                            await model.Logout(); await Settle();
                            Assert.True(model.IsLogin);
                            await MarksManyRows();
                            await TableKeyboardLikeSpreadsheet();
                            await TableCopyChecks.Run();
                            TableCopyChecks.EveryTableSupportsCopy(window);
                            DocumentWindowChecks.EveryTableClearsFilters(window);
                            await DocumentWindowChecks.FiltersAreClearedFromToolbar();
                            await DocumentWindowChecks.CellValueFiltersTable();
                            await DocumentWindowChecks.FiltersButtonFollowsVisibleTable();
                            await DocumentWindowChecks.HeaderSortsWithChosenClick();
                            await LastRowAboveHorizontalScrollBar();
                            await RowBuildsItsCellsOnce();
                            await OversizedWindowFitsScreen(window);
                            await DocumentWindowChecks.SwitchedCompanyKeepsMenu();
                            await DocumentWindowChecks.RememberedVatRegisterIsShown();
                            await DocumentWindowChecks.OperationsFitLowWindow();
                            await DocumentWindowChecks.KpirSumsMatchServer();
                            await DocumentWindowChecks.AdvancesAreShownForFinalInvoice();
                            await DocumentWindowChecks.DocumentsAreBrowsedInForm();
                            await DocumentWindowChecks.NumberGapIsAskedInWindow_AndKindOpensItsSeries();
                            await DocumentWindowChecks.CounterpartyIsTakenFromSuggestions();
                            await DocumentWindowChecks.NewDocumentIsTypedInTableRow();
                            await DocumentWindowChecks.NewSaleNeedsThreeValues();
                            await DocumentWindowChecks.NewPurchaseStartsFromKind();
                            await DocumentWindowChecks.SaleIsTypedWhileServerAnswers();
                            await DocumentWindowChecks.EmptyCompanyShowsFirstSteps();
                            await DocumentWindowChecks.LineIsSavedAsProductFromRowMenu();
                            await DocumentWindowChecks.EmptyLineDateStaysEmpty();
                            await DocumentWindowChecks.TypedDateIsSavedWhenAnotherDocumentIsClicked();
                            await DocumentWindowChecks.AddedLineKeepsDescriptionAssignment();
                            finished.TrySetResult();
                        }
                        catch (Exception e) { finished.TrySetException(e); }
                        finally
                        {
                            if (model.HasUnsavedChanges) { window.Close(); model.ConfirmDiscard(); }
                            else window.Close();
                            lifetime.Shutdown();
                        }
                    })).StartWithClassicDesktopLifetime([], ShutdownMode.OnExplicitShutdown);
            }
            catch (Exception e) { finished.TrySetException(e); }
        })
        { IsBackground = true, Name = "Avalonia headless startup smoke test" };
        thread.Start();
        await finished.Task.WaitAsync(TimeSpan.FromSeconds(120)); Assert.True(thread.Join(TimeSpan.FromSeconds(5)));
    }

    private sealed class MarkedRows : System.ComponentModel.INotifyPropertyChanged
    {
        public event System.ComponentModel.PropertyChangedEventHandler? PropertyChanged;
        public string[] Rows { get; private set; } = ["A", "B", "C", "D", "E"];
        public IReadOnlyList<object> Marked { get; set { field = value; Changes++; } } = [];
        public int Changes;
        public void Replace(string[] rows, object[] marked)
        {
            Rows = rows; PropertyChanged?.Invoke(this, new(nameof(Rows)));
            Marked = marked; PropertyChanged?.Invoke(this, new(nameof(Marked)));
        }
    }

    // RowSelection: Shift i Ctrl z myszą oraz Ctrl+A, prawdziwą drogą zdarzeń okna; wymiana wierszy z modelu odtwarza zaznaczenie.
    // Zgłoszenie #4 i uwaga właściciela 2026-12-24: każde okno większe niż ekran (dowolny rozmiar, także dialog) zostaje
    // zmniejszone i przesunięte tak, żeby było całe na ekranie razem z paskiem tytułu.
    private static async Task OversizedWindowFitsScreen(Window owner)
    {
        WindowPlacement.KeepAllOnScreen();
        var screen = owner.Screens?.ScreenFromWindow(owner) ?? owner.Screens?.Primary;
        Assert.NotNull(screen);
        var area = screen!.WorkingArea;
        var dialog = new Window { Width = 6000, Height = 4000, MinWidth = 5000, MinHeight = 3000, WindowStartupLocation = WindowStartupLocation.CenterOwner };
        _ = dialog.ShowDialog(owner); await Settle();
        try
        {
            var frame = PixelSize.FromSize(dialog.FrameSize ?? dialog.ClientSize, screen.Scaling);
            Assert.True(dialog.Position.X >= area.X && dialog.Position.Y >= area.Y, $"Pasek tytułu poza ekranem: {dialog.Position}, obszar {area}.");
            Assert.True(dialog.Position.X + frame.Width <= area.Right + 1 && dialog.Position.Y + frame.Height <= area.Bottom + 1,
                $"Okno wystaje poza ekran: {dialog.Position} + {frame}, obszar {area}.");
        }
        finally { dialog.Close(); await Settle(); }
    }

    private static async Task MarksManyRows()
    {
        var rows = new MarkedRows();
        var list = new ListBox { DataContext = rows };
        RowSelection.SetIsMany(list, true);
        list.Bind(ItemsControl.ItemsSourceProperty, new Avalonia.Data.Binding(nameof(MarkedRows.Rows)));
        list.Bind(RowSelection.RowsProperty, new Avalonia.Data.Binding(nameof(MarkedRows.Marked)) { Mode = Avalonia.Data.BindingMode.TwoWay });
        var window = new Window { Width = 300, Height = 400, Content = list };
        window.Show(); await Settle();
        async Task Click(int index, Avalonia.Input.RawInputModifiers modifiers = Avalonia.Input.RawInputModifiers.None)
        {
            var row = list.ContainerFromIndex(index)!;
            var point = row.TranslatePoint(new Point(10, row.Bounds.Height / 2), window)!.Value;
            window.MouseDown(point, Avalonia.Input.MouseButton.Left, modifiers);
            window.MouseUp(point, Avalonia.Input.MouseButton.Left, modifiers);
            await Settle();
        }
        try
        {
            await Click(1);
            Assert.Equal(["B"], rows.Marked);
            var before = rows.Changes;
            await Click(3, Avalonia.Input.RawInputModifiers.Shift);
            Assert.Equal(["B", "C", "D"], rows.Marked);
            Assert.Equal(1, rows.Changes - before); // zakres to jedna zmiana w modelu
            await Click(2, Avalonia.Input.RawInputModifiers.Control);
            Assert.Equal(["B", "D"], rows.Marked);
            rows.Replace(["D", "X", "B"], ["B", "D"]); await Settle();
            Assert.Equal([0, 2], list.Selection.SelectedIndexes);
            Assert.Equal(["B", "D"], rows.Marked.Order());
            await Click(1);
            Assert.Equal(["X"], rows.Marked);
            window.KeyPress(Avalonia.Input.Key.A, Avalonia.Input.RawInputModifiers.Control, Avalonia.Input.PhysicalKey.A, "a"); await Settle();
            Assert.Equal(3, rows.Marked.Count);
        }
        finally { window.Close(); }
    }

    private sealed class KeyRow(int id) : ITableRowValues
    {
        public Dictionary<string, string?> Values { get; } = new() { ["Id"] = $"W{id}", ["Name"] = $"n{id}", ["Kind"] = "A", ["Note"] = $"u{id}" };
        public object? Cell(string column) => Values.GetValueOrDefault(column);
    }

    // ADR-092 §3.5: Enter, Tab, strzałki, F2, Delete i lista wyboru — prawdziwą drogą klawiszy okna, na wspólnej tabeli.
    private static async Task TableKeyboardLikeSpreadsheet()
    {
        KeyRow[] rows = [.. Enumerable.Range(0, 4).Select(i => new KeyRow(i))];
        TableColumn[] columns = [new("Id", "Nr", "Text", 0), new("Name", "Nazwa", "Text", 1), new("Kind", "Rodzaj", "Text", 2), new("Note", "Uwagi", "Text", 3)];
        var edits = new List<(string Row, string Column, string? Text)>();
        var list = new ListBox
        {
            ItemsSource = rows,
            ItemTemplate = new Avalonia.Controls.Templates.FuncDataTemplate<KeyRow>((row, _) => new TableCells
            {
                Value = row,
                Columns = columns,
                EditableColumns = ["Name", "Kind", "Note"],
                CellLock = (r, column) => r == rows[2] && column == "Name" ? "zablokowane" : null,
                CellEditor = (_, column) => column.Id == "Kind" ? new CellEditorSpec(CellEditorKinds.Choice, [new(null, "(brak)"), new("A", "Alfa"), new("B", "Beta"), new("G", "Gamma beta")]) : null
            })
        };
        var table = new ConfigurableTable { TableId = "Keys", Columns = columns, Rows = list };
        table.AddHandler(TableCells.CellCommittedEvent, (_, e) =>
        {
            var row = (KeyRow)e.Row;
            if ((string?)row.Cell(e.Column.Id) == e.Text) return;
            row.Values[e.Column.Id] = e.Text; edits.Add(($"{row.Cell("Id")}", e.Column.Id, e.Text));
        });
        var opened = 0;
        list.KeyDown += (_, e) => { if (TableKeys.IsOpen(e)) opened++; };
        var window = new Window { Width = 800, Height = 400, Content = table };
        window.Show(); await Settle();
        TableCells Cells(int index) => Avalonia.VisualTree.VisualExtensions.GetVisualDescendants(list.ContainerFromIndex(index)!).OfType<TableCells>().Single();
        async Task Press(Avalonia.Input.Key key, Avalonia.Input.RawInputModifiers modifiers = Avalonia.Input.RawInputModifiers.None)
        {
            window.KeyPress(key, modifiers, Avalonia.Input.PhysicalKey.None, null); window.KeyRelease(key, modifiers, Avalonia.Input.PhysicalKey.None, null); await Settle();
        }
        async Task Type(string text) { foreach (var x in text) { window.KeyTextInput(x.ToString()); await Settle(); } }
        void At(int row, string column) => Assert.Equal((row, column, true), (list.SelectedIndex, table.CurrentColumn, list.IsKeyboardFocusWithin));
        async Task Start(int row, string column) { list.SelectedIndex = row; table.CurrentColumn = column; list.ContainerFromIndex(row)!.Focus(); await Settle(); }
        const Avalonia.Input.RawInputModifiers shift = Avalonia.Input.RawInputModifiers.Shift;
        try
        {
            await Start(0, "Id");
            await Press(Avalonia.Input.Key.Enter); At(1, "Id");
            await Press(Avalonia.Input.Key.Enter, shift); At(0, "Id");
            await Press(Avalonia.Input.Key.Enter, shift); At(0, "Id"); // pierwszy wiersz
            // Tab pomija kolumnę tylko do odczytu, a po ostatniej komórce przechodzi do następnego wiersza; Enter wraca do kolumny startu.
            await Press(Avalonia.Input.Key.Tab); At(0, "Name"); Assert.Null(Cells(0).Editor);
            await Press(Avalonia.Input.Key.Tab); await Press(Avalonia.Input.Key.Tab); At(0, "Note");
            await Press(Avalonia.Input.Key.Tab); At(1, "Name");
            await Press(Avalonia.Input.Key.Tab, shift); At(0, "Note");
            await Press(Avalonia.Input.Key.Enter); At(1, "Id");
            // Zablokowana komórka wiersza 2 jest pomijana.
            await Start(1, "Note"); await Press(Avalonia.Input.Key.Tab); At(2, "Kind");
            // Pisanie zastępuje treść; Enter i Tab zapisują i przechodzą.
            await Start(0, "Name"); await Type("ab"); await Press(Avalonia.Input.Key.Tab); At(0, "Kind"); Assert.Equal("ab", rows[0].Cell("Name")); Assert.Null(Cells(0).Editor);
            await Start(0, "Note"); await Type("x"); await Press(Avalonia.Input.Key.Enter); At(1, "Note"); Assert.Equal("x", rows[0].Cell("Note"));
            await Type("y"); await Press(Avalonia.Input.Key.Enter, shift); At(0, "Note"); Assert.Equal("y", rows[1].Cell("Note"));
            // Strzałki: po pisaniu zapisują i przechodzą, po F2 należą do tekstu.
            await Type("q"); await Press(Avalonia.Input.Key.Left); At(0, "Kind"); Assert.Equal("q", rows[0].Cell("Note"));
            await Start(0, "Name"); await Press(Avalonia.Input.Key.F2); await Press(Avalonia.Input.Key.Left);
            Assert.IsType<TextBox>(Cells(0).Editor); await Press(Avalonia.Input.Key.Down); Assert.IsType<TextBox>(Cells(0).Editor);
            await Press(Avalonia.Input.Key.F2); await Press(Avalonia.Input.Key.Down); At(1, "Name");
            var before = edits.Count;
            await Type("nie"); await Press(Avalonia.Input.Key.Escape); At(1, "Name"); Assert.Equal((before, "n1"), (edits.Count, rows[1].Cell("Name")));
            await Press(Avalonia.Input.Key.Delete); At(1, "Name"); Assert.Null(rows[1].Cell("Name"));
            // Lista: pisanie zawęża, strzałka wybiera, Tab i Enter zapisują; Esc nie zapisuje.
            await Start(1, "Kind"); await Type("be");
            var combo = Assert.IsType<ComboBox>(Cells(1).Editor); Assert.Equal(["Beta", "Gamma beta"], combo.Items.OfType<CellChoice>().Select(x => x.Label));
            await Press(Avalonia.Input.Key.Down); await Press(Avalonia.Input.Key.Tab); await Settle(); At(1, "Note"); Assert.Equal("G", rows[1].Cell("Kind"));
            await Start(0, "Kind"); await Type("b"); await Press(Avalonia.Input.Key.Enter); await Settle(); At(1, "Kind"); Assert.Equal("B", rows[0].Cell("Kind"));
            await Type("a"); await Press(Avalonia.Input.Key.Escape); await Settle(); At(1, "Kind"); Assert.Equal("G", rows[1].Cell("Kind"));
            await Press(Avalonia.Input.Key.Delete); Assert.Null(rows[1].Cell("Kind"));
            // Rekord otwiera Ctrl+O, Enter nie.
            Assert.Equal(0, opened); await Press(Avalonia.Input.Key.O, Avalonia.Input.RawInputModifiers.Control); Assert.Equal(1, opened);
        }
        finally { window.Close(); }
    }

    // Uwaga użytkownika wydania 0.1.5: poziomy suwak pojawiał się na ostatnim wierszu księgi i go zasłaniał.
    private static async Task LastRowAboveHorizontalScrollBar()
    {
        KeyRow[] rows = [.. Enumerable.Range(0, 40).Select(i => new KeyRow(i))];
        TableColumn[] columns = [.. Enumerable.Range(0, 12).Select(i => new TableColumn($"C{i}", $"Kolumna {i}", "Text", i) { Width = 160 })];
        var list = new ListBox
        {
            ItemsSource = rows,
            ItemTemplate = new Avalonia.Controls.Templates.FuncDataTemplate<KeyRow>((row, _) => new TableCells { Value = row, Columns = columns })
        };
        var table = new ConfigurableTable { TableId = "Wide", Columns = columns, Rows = list };
        var window = new Window { Width = 700, Height = 400, Content = table };
        window.Show(); await Settle();
        try
        {
            // Zgłoszenie #21: w wąskim oknie pionowy suwak zostaje przy prawej krawędzi, także po przewinięciu w poziomie.
            var viewer = (ScrollViewer)list.Scroll!;
            var vertical = Avalonia.VisualTree.VisualExtensions.GetVisualDescendants(viewer).OfType<Avalonia.Controls.Primitives.ScrollBar>()
                .Single(x => x.Orientation == Avalonia.Layout.Orientation.Vertical && x.TemplatedParent == viewer);
            void AtRightEdge(string when)
            {
                var right = vertical.TranslatePoint(new Point(vertical.Bounds.Width, 0), window)!.Value.X;
                Assert.True(vertical.IsVisible && vertical.Bounds.Width > 0 && Math.Abs(right - window.Bounds.Width) <= 2,
                    $"{when}: pionowy suwak kończy się na {right:0.#}, okno ma szerokość {window.Bounds.Width:0.#}.");
            }
            AtRightEdge("Wąskie okno");
            table.Body.Offset = new Vector(300, 0); await Settle(); AtRightEdge("Po przewinięciu w poziomie");
            table.Body.Offset = new Vector(table.Body.Extent.Width, 0); await Settle(); AtRightEdge("Na końcu kolumn");
            table.Body.Offset = default; await Settle(); AtRightEdge("Z powrotem na początku");
            window.Width = 900; await Settle(); AtRightEdge("Po zmianie szerokości okna");
            window.Width = 700; table.Zoom = 130; await Settle(); AtRightEdge("W powiększeniu");
            table.Zoom = 100; await Settle(); AtRightEdge("Bez powiększenia");
            list.ScrollIntoView(rows.Length - 1); await Settle();
            var bar = Avalonia.VisualTree.VisualExtensions.GetVisualDescendants(table.Body).OfType<Avalonia.Controls.Primitives.ScrollBar>()
                .Single(x => x.Orientation == Avalonia.Layout.Orientation.Horizontal && x.TemplatedParent == table.Body);
            Assert.True(bar.IsVisible && bar.Bounds.Height > 0, "Tabela szersza niż okno ma poziomy suwak.");
            var last = list.ContainerFromIndex(rows.Length - 1)!;
            var bottom = last.TranslatePoint(new Point(0, last.Bounds.Height), window)!.Value.Y;
            var barTop = bar.TranslatePoint(new Point(0, 0), window)!.Value.Y;
            Assert.True(bottom <= barTop + 0.5, $"Ostatni wiersz kończy się na {bottom:0.#}, suwak zaczyna się na {barTop:0.#}.");
            // Kolumny mieszczą się — bez suwaka i bez pustego paska pod wierszami.
            window.Width = 2400; await Settle();
            Assert.False(bar.IsVisible);
            bottom = last.TranslatePoint(new Point(0, last.Bounds.Height), window)!.Value.Y;
            Assert.True(bottom >= window.Bounds.Height - 1, $"Ostatni wiersz kończy się na {bottom:0.#} w oknie wysokości {window.Bounds.Height:0.#}.");
        }
        finally { window.Close(); }
    }

    // ADR-109: wiersz dostaje wartość, kolumny i reguły ekranu osobnymi przypisaniami, ale komórki buduje raz.
    private static async Task RowBuildsItsCellsOnce()
    {
        var asked = 0;
        TableColumn[] columns = [new("Id", "Nr", "Text", 0), new("Name", "Nazwa", "Text", 1)];
        var row = new TableCells { CellMissing = (_, _) => { asked++; return null; }, Value = new KeyRow(1), Columns = columns, EditableColumns = ["Name"], CellLock = (_, _) => null };
        var window = new Window { Width = 400, Height = 100, Content = row };
        window.Show(); await Settle();
        try
        {
            Assert.Equal((columns.Length, columns.Length), (row.Children.Count, asked));
            // Zmiana wartości i kolumn przed następnym rozmieszczeniem — też jedna budowa, już z nową treścią.
            row.Value = new KeyRow(2); row.Columns = [.. columns, new("Note", "Uwagi", "Text", 2)]; await Settle();
            Assert.Equal((3, columns.Length + 3), (row.Children.Count, asked));
            Assert.Equal(["W2", "n2", "u2"], row.Children.OfType<Border>().Select(x => ((TextBlock)x.Child!).Text));
            // Edycja zaczęta tuż po zmianie wiersza dotyczy nowej wartości.
            row.Value = new KeyRow(3); Assert.True(row.BeginEdit("Name")); Assert.Equal("n3", Assert.IsType<TextBox>(row.Editor).Text);
        }
        finally { window.Close(); }
    }

    // Daje powiązaniom i układowi okna czas na przeliczenie po każdym kroku.
    private static async Task Settle()
    {
        Dispatcher.UIThread.RunJobs();
        await Task.Delay(50);
        Dispatcher.UIThread.RunJobs();
    }
}
