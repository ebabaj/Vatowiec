using System.Runtime.InteropServices;
using Avalonia;
using Avalonia.Automation;
using Avalonia.Controls;
using Avalonia.Controls.ApplicationLifetimes;
using Avalonia.Controls.Presenters;
using Avalonia.Controls.Primitives;
using Avalonia.LogicalTree;
using Avalonia.Media;
using Avalonia.Media.Imaging;
using Avalonia.Threading;
using Avalonia.VisualTree;
using Vatowiec.Desktop;
using Vatowiec.Desktop.ViewModels;
using Vatowiec.SharedContracts;
using static Vatowiec.Tests.InstallationSecurityUiTests;

namespace Vatowiec.Tests;

[Collection("LocalSql")]
public sealed class TableAppearanceUiTests
{
    [RealSecurityUiFact]
    public async Task Network_PolishTitlesSharedAppearanceAndBulkCurrencyCheckboxes()
    {
        if (!OperatingSystem.IsWindows()) throw new PlatformNotSupportedException();
        var finished = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var thread = new Thread(() =>
        {
            try
            {
                AppBuilder.Configure<SecurityTestApp>().UsePlatformDetect().AfterSetup(_ => Dispatcher.UIThread.Post(async () =>
                {
                    var lifetime = (IClassicDesktopStyleApplicationLifetime)Application.Current!.ApplicationLifetime!;
                    var api = new WorkspaceTestApi
                    {
                        AdditionalPermissions = ["ManageCurrencies"],
                        CurrencyData = [new(WorkspaceTestApi.A, "EUR", "euro", true, "AAAAAAAAAAE="),
                            new(WorkspaceTestApi.A, "USD", "dolar", false, "AAAAAAAAAAE="),
                            new(WorkspaceTestApi.A, "PLN", "złoty", true, "AAAAAAAAAAE=")]
                    };
                    var writes = new List<CurrencyActivityRequest>();
                    api.CurrencyActivity = value =>
                    {
                        writes.Add(value);
                        api.CurrencyData = [api.CurrencyData[0] with { IsActive = value.IsActive },
                            api.CurrencyData[1] with { IsActive = value.IsActive }, api.CurrencyData[2]];
                        return new(WorkspaceTestApi.A, value.IsActive, api.CurrencyData[..2], ["PLN"]);
                    };
                    using var model = new MainViewModel(_ => api) { UserName = "fixture" };
                    var window = new MainWindow(model); lifetime.MainWindow = window;
                    var output = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "Vatowiec", "Verification", "ADR-042", "table-appearance");
                    Directory.CreateDirectory(output);
                    try
                    {
                        window.Show(); window.Activate(); window.Topmost = true; await Task.Delay(150);
                        // Wszystkie listy rekordów mają wspólną czcionkę. Przeniesienie pozostałych list
                        // do wspólnej tabeli to krok 6 ADR-057 — wtedy wróci sprawdzenie przynależności.
                        foreach (var list in window.GetLogicalDescendants().OfType<ListBox>())
                        {
                            Assert.Equal(14, list.FontSize); Assert.Equal("Figtree", list.FontFamily.Name);
                        }
                        var sections = window.GetLogicalDescendants().OfType<HeaderedContentControl>().Where(x => x.Classes.Contains("tableSection")).ToArray();
                        Assert.NotEmpty(sections);
                        foreach (var section in sections)
                        {
                            section.ApplyTemplate();
                            var header = section.GetVisualDescendants().OfType<Border>().Single(x => x.TemplatedParent == section && x.Classes.Contains("tableHeader"));
                            Assert.Equal(34, header.Height);
                            Assert.Equal(Color.Parse("#F7F9F8"), Assert.IsAssignableFrom<ISolidColorBrush>(header.Background).Color);
                        }
                        await model.Login("memory-only"); model.SelectedCompany = model.Companies[0]; await model.OpenCompany(); await model.NavigateContractors();
                        foreach (var width in new[] { 900, 1200 })
                        {
                            window.Width = width; model.IsMenuPinned = false; await model.NavigateContractors(); await Task.Delay(120);
                            await CheckTable(window, model, "Contractors", "Contractors", output, width);
                            await model.OpenCurrencies(true); await Task.Delay(120);
                            await CheckTable(window, model, "Currencies", "CurrencyList", output, width);
                            model.Currencies!.ShowCurrencySettings(false); await Task.Delay(120);
                            await CheckTable(window, model, "CurrencyRates", "RateList", output, width);
                            model.CloseCurrencies(); await Task.Delay(100);
                        }
                        // ADR-057 krok 2: kliknięcie nagłówka sortuje (▲, potem ▼), przewinięcie do końca doczytuje.
                        await model.NavigateContractors(); await Task.Delay(120);
                        var contractorTable = TableUi.Table(window, "Contractors");
                        var sorted = contractorTable.Columns![0].Id;
                        await TableUi.ClickHeader(contractorTable, 0);
                        await Until(() => model.ContractorSort.Length == 1 && !model.IsContractorLoading);
                        Assert.Equal(new[] { new TableSort(sorted) }, api.LastSearch!.Sort);
                        Assert.Contains(contractorTable.HeaderCells.GetVisualDescendants().OfType<TextBlock>(), x => x.Text == "▲");
                        await TableUi.ClickHeader(contractorTable, 0);
                        await Until(() => model.ContractorSort is [{ Descending: true }] && !model.IsContractorLoading);
                        Assert.Contains(contractorTable.HeaderCells.GetVisualDescendants().OfType<TextBlock>(), x => x.Text == "▼");
                        api.PendingSearch = Task.FromResult(Enumerable.Range(0, 101).Select(i =>
                            new ContractorResponse(i + 1, WorkspaceTestApi.A, $"K{i:D3}", "Fikcyjny kontrahent " + i, "PL", RowVersion: "AAAAAAAAAAE=")).ToArray());
                        await model.LoadContractors(); await Task.Delay(150);
                        Assert.Equal(100, model.Contractors.Count); Assert.Equal(0, api.LastSearch.Offset);
                        var contractorList = Find<ListBox>(window, "Contractors");
                        var rowsScroll = contractorList.GetVisualDescendants().OfType<ScrollViewer>().First(x => x.TemplatedParent == contractorList);
                        // Druga porcja zaczyna się od ostatniego wczytanego wiersza (TableChunks).
                        api.PendingSearch = Task.FromResult(Enumerable.Range(99, 51).Select(i =>
                            new ContractorResponse(i + 1, WorkspaceTestApi.A, $"K{i:D3}", "Fikcyjny kontrahent " + i, "PL", RowVersion: "AAAAAAAAAAE=")).ToArray());
                        rowsScroll.Offset = new Vector(0, rowsScroll.Extent.Height);
                        await Until(() => model.Contractors.Count == 150 && !model.IsContractorLoading);
                        Assert.Equal(99, api.LastSearch.Offset); Assert.Equal(new[] { new TableSort(sorted, true) }, api.LastSearch.Sort);
                        SaveImage(window, Path.Combine(output, "contractors-sorted-scrolled.png"));
                        // ADR-057 krok 3: lejek otwiera autofiltr z listą wartości i liczbami.
                        var funnel = contractorTable.HeaderCells.GetVisualDescendants().OfType<Button>().Single(x => x.Classes.Contains("tableFilterButton"));
                        Assert.DoesNotContain("active", funnel.Classes);
                        funnel.RaiseEvent(new Avalonia.Interactivity.RoutedEventArgs(Button.ClickEvent));
                        var flyout = ((MainWindow)window).OpenedFilter!; await flyout.Loading; await Task.Delay(150);
                        Assert.Equal(new[] { "FIXTURE (3)", "INNY (1)", "(puste) (2)" }, flyout.ValueBoxes.Select(x => (string)x.Content!));
                        Assert.Equal(sorted, api.LastValues!.Column);
                        SaveImage(window, Path.Combine(output, "contractors-filter-open.png"));
                        flyout.ValueBoxes[1].IsChecked = false;
                        await flyout.Apply(); await Until(() => !model.IsContractorLoading && model.ContractorFilters.Length == 1);
                        var applied = Assert.Single(api.LastSearch!.Filters!);
                        Assert.Equal((sorted, "FIXTURE", true), (applied.Column, string.Join(",", applied.Values!), applied.Empty));
                        await Task.Delay(100); // nagłówek powstaje od nowa przy najbliższym rozmieszczeniu (ADR-109)
                        funnel = contractorTable.HeaderCells.GetVisualDescendants().OfType<Button>().Single(x => x.Classes.Contains("tableFilterButton"));
                        Assert.Contains("active", funnel.Classes);
                        var tableMenu = await TableUi.OpenHeaderMenu(contractorTable);
                        var clearAll = tableMenu.Items.OfType<MenuItem>().Single(x => Equals(x.Header, "Usuń wszystkie filtry"));
                        Assert.True(clearAll.IsEnabled);
                        clearAll.RaiseEvent(new Avalonia.Interactivity.RoutedEventArgs(MenuItem.ClickEvent)); tableMenu.Close();
                        await Until(() => !model.IsContractorLoading && model.ContractorFilters.Length == 0);
                        Assert.Null(api.LastSearch.Filters);
                        // ADR-057 krok 4: podwójne kliknięcie komórki otwiera edytor, Enter zapisuje pole w tle,
                        // zapis mimo ostrzeżenia zostawia trójkącik; Esc anuluje bez zapisu.
                        api.PendingSearch = Task.FromResult(new[] { new ContractorResponse(5, WorkspaceTestApi.A, "K005", "Nazwa", "PL", RowVersion: "AAAAAAAAAAE=") });
                        await model.LoadContractors(); await Task.Delay(150);
                        var nameIndex = Array.FindIndex(model.ContractorColumns, c => c.Id == "Code"); Assert.True(nameIndex >= 0);
                        TableCells RowCells() => ((ListBoxItem)Find<ListBox>(window, "Contractors").ContainerFromIndex(0)!).GetVisualDescendants().OfType<TableCells>().Single();
                        api.FieldWrite = r => new(model.Contractors[0] with { Code = r.Value!, RowVersion = "AAAAAAAAAAI=" }, "Kod: ostrzeżenie testowe");
                        await TableUi.DoubleClick((Control)RowCells().Children[nameIndex]);
                        await Until(() => RowCells().Editor is TextBox { IsFocused: true });
                        Assert.False(model.IsEditing); // edycja w komórce, nie formularz szczegółów
                        var cellEditor = (TextBox)RowCells().Editor!;
                        Assert.Equal("K005", cellEditor.Text);
                        cellEditor.Text = "K005-PO";
                        await TableUi.Press(0x0D); // Enter
                        await Until(() => model.Contractors[0].Code == "K005-PO" && model.ContractorCellStates.ContainsKey("5|Code"));
                        var written = api.FieldWrites[^1];
                        Assert.Equal(("Code", "K005-PO", "K005"), (written.Field, written.Value, written.Seen));
                        Assert.Null(RowCells().Editor);
                        var mark = RowCells().GetVisualDescendants().OfType<TextBlock>().Single(x => x.Classes.Contains("tableCellWarning"));
                        Assert.Equal("Kod: ostrzeżenie testowe", ToolTip.GetTip(mark));
                        SaveImage(window, Path.Combine(output, "contractors-cell-warning.png"));
                        var count = api.FieldWrites.Count;
                        await TableUi.DoubleClick((Control)RowCells().Children[nameIndex]);
                        await Until(() => RowCells().Editor is TextBox { IsFocused: true });
                        ((TextBox)RowCells().Editor!).Text = "PORZUCONY";
                        await TableUi.Press(0x1B); // Esc
                        Assert.Null(RowCells().Editor); Assert.Equal(count, api.FieldWrites.Count);
                        Assert.Equal("K005-PO", model.Contractors[0].Code);
                        // Odrzucona wartość zostaje w komórce z czerwoną ramką i komunikatem w dymku.
                        api.FieldWrite = _ => throw new Vatowiec.Desktop.Services.ApiException(422, "Brak prawa do zapisu mimo ostrzeżenia.");
                        await TableUi.DoubleClick((Control)RowCells().Children[nameIndex]);
                        await Until(() => RowCells().Editor is TextBox { IsFocused: true });
                        ((TextBox)RowCells().Editor!).Text = "ODRZUCONY";
                        await TableUi.Press(0x0D);
                        await Until(() => model.ContractorCellStates.TryGetValue("5|Code", out var s) && s.Kind == "Error");
                        var errorCell = (Border)RowCells().Children[nameIndex];
                        Assert.Contains("tableCellError", errorCell.Classes); Assert.Equal("Brak prawa do zapisu mimo ostrzeżenia.", ToolTip.GetTip(errorCell));
                        Assert.Contains(errorCell.GetVisualDescendants().OfType<TextBlock>(), x => x.Text == "ODRZUCONY");
                        SaveImage(window, Path.Combine(output, "contractors-cell-error.png"));
                        await model.OpenCurrencies(true); await Task.Delay(120);
                        Find<CheckBox>(window, "ShowInactiveCurrencies").IsChecked = true; await Task.Delay(120); // domyślnie tylko waluty aktywne
                        var checks = window.GetVisualDescendants().OfType<CheckBox>().Where(x => x.DataContext is CurrencySelection).ToArray();
                        Assert.Equal(3, checks.Length);
                        var usd = checks.Single(x => ((CurrencySelection)x.DataContext!).Code == "USD");
                        PointerClick(usd); await Until(() => model.Currencies!.VisibleCurrencySelections.Single(c => c.Code == "USD").IsChecked);
                        Assert.Contains("1 z 3", Find<TextBlock>(window, "CurrencySelectionCount").Text);
                        Click(window, "SelectVisibleCurrencies"); Assert.All(model.Currencies!.VisibleCurrencySelections, c => Assert.True(c.IsChecked));
                        Click(window, "ClearCurrencySelection"); Assert.All(model.Currencies!.VisibleCurrencySelections, c => Assert.False(c.IsChecked));
                        Find<TextBox>(window, "CurrencySearch").Text = "USD"; await Task.Delay(80);
                        Click(window, "SelectVisibleCurrencies"); Assert.Equal("USD", Assert.Single(model.Currencies!.VisibleCurrencySelections, c => c.IsChecked).Code);
                        Click(window, "SelectAllCurrencies"); Assert.Contains("3 z 3", model.Currencies!.CurrencySelectionCount);
                        Click(window, "DeactivateCurrencies"); Assert.True(model.Currencies!.CurrencyActivityPrompt); Assert.Empty(writes);
                        Click(window, "CancelCurrencyActivity"); Assert.False(model.Currencies!.CurrencyActivityPrompt); Assert.Empty(writes);
                        Click(window, "DeactivateCurrencies"); Click(window, "ConfirmCurrencyActivity"); await Until(() => !model.IsBusy && !model.Currencies!.CurrencyActivityPrompt);
                        Assert.False(Assert.Single(writes).IsActive); Assert.False(writes[0].All); Assert.Equal(3, writes[0].Currencies.Length);
                        Assert.True(model.Currencies!.CurrencyRows.Single(c => c.Code == "PLN").IsActive);
                        Assert.All(model.Currencies!.CurrencyRows.Where(c => c.Code != "PLN"), c => Assert.False(c.IsActive));
                        Find<TextBox>(window, "CurrencySearch").Text = "";
                        Click(window, "ActivateAllCurrencies"); Assert.True(model.Currencies!.CurrencyActivityPrompt);
                        Click(window, "ConfirmCurrencyActivity"); await Until(() => !model.IsBusy && !model.Currencies!.CurrencyActivityPrompt);
                        Assert.Equal(2, writes.Count); Assert.True(writes[1].All && writes[1].IsActive && writes[1].Confirm);
                        Assert.All(model.Currencies!.CurrencyRows, c => Assert.True(c.IsActive));
                        SaveImage(window, Path.Combine(output, "currency-checkboxes.png"));
                        await model.Logout(); finished.TrySetResult();
                    }
                    catch (Exception e) { SaveImage(window, Path.Combine(output, "failure.png")); finished.TrySetException(e); }
                    finally { window.Close(); lifetime.Shutdown(); }
                })).StartWithClassicDesktopLifetime([], ShutdownMode.OnExplicitShutdown);
            }
            catch (Exception e) { finished.TrySetException(e); }
        })
        { IsBackground = true, Name = "Network table appearance verification" };
        thread.SetApartmentState(ApartmentState.STA); thread.Start();
        await finished.Task.WaitAsync(TimeSpan.FromSeconds(60)); Assert.True(thread.Join(TimeSpan.FromSeconds(5)));
    }

    private static async Task CheckTable(Window window, MainViewModel model, string tableId, string listId, string output, int width)
    {
        var table = TableUi.Table(window, listId);
        Assert.DoesNotContain(table.GetVisualDescendants().OfType<Button>(), x => Equals(x.Content, "⚙"));
        var header = table.HeaderPanel;
        Assert.Equal(Color.Parse("#F7F9F8"), Assert.IsAssignableFrom<ISolidColorBrush>(header.Background).Color);
        Assert.Equal(34, header.Bounds.Height);
        // Etykiety kolumn (bez ikony lejka i znacznika sortowania).
        Assert.All(table.HeaderCells.GetVisualDescendants().OfType<TextBlock>().Where(x => x is not AccessText && !x.Classes.Contains("tableSortMarker")), label =>
        {
            Assert.Equal(14, label.FontSize); Assert.Equal("Figtree", label.FontFamily.Name);
            Assert.Equal(FontWeight.SemiBold, label.FontWeight); Assert.Equal(new Thickness(6, 0), label.Margin);
            Assert.Equal(TextTrimming.CharacterEllipsis, label.TextTrimming);
        });
        var list = Find<ListBox>(window, listId); list.SelectedIndex = 0; await Task.Delay(80);
        var row = Assert.IsType<ListBoxItem>(list.ContainerFromIndex(0));
        Assert.Equal(ConfigurableTable.RowHeight, row.Bounds.Height, 1);
        var presenter = row.GetVisualDescendants().OfType<ContentPresenter>().Single(x => x.Name == "PART_ContentPresenter" && x.TemplatedParent == row);
        Assert.Equal(Color.Parse("#DCEFE8"), Assert.IsAssignableFrom<ISolidColorBrush>(presenter.Background).Color);
        // ADR-079 §9: menu nagłówka — „Kolumny” (ptaszki), autofiltr, usunięcie filtrów i układ domyślny; bez osobnego okna.
        var menu = await TableUi.OpenHeaderMenu(table);
        // ADR-094: przed układem domyślnym zapis tabeli do arkusza.
        // ADR-089 §14: skrót do pól własnych tylko w tabelach, które je mają.
        string[] own = tableId == "Contractors" ? ["Zarządzaj polami własnymi…"] : [];
        string[] expected = ["Kolumny", .. own, "Autofiltr", "Usuń wszystkie filtry", "Sortuj dwuklikiem", "Zapisz do arkusza (XLSX)", "Przywróć domyślny układ"];
        Assert.Equal(expected, menu.Items.OfType<MenuItem>().Select(x => x.Header as string).Take(expected.Length));
        menu.Close(); await Task.Delay(60);
        var first = table.Columns![0].Id;
        await TableUi.ShowColumns(table, model, [first]);
        Assert.Single(table.Columns!);
        // Ostatniej widocznej kolumny nie da się ukryć — jej ptaszek jest nieaktywny.
        menu = await TableUi.OpenHeaderMenu(table);
        Assert.False(TableUi.ColumnItem(menu, table, first).IsEnabled);
        menu.Close(); await Task.Delay(80);
        SaveImage(window, Path.Combine(output, $"{tableId}-{width}.png"));
    }

    private static void SaveImage(Window window, string path)
    {
        using var bitmap = new RenderTargetBitmap(new PixelSize((int)window.Bounds.Width, (int)window.Bounds.Height), new Vector(96, 96));
        bitmap.Render(window); bitmap.Save(path, PngBitmapEncoderOptions.Default);
    }
    private static void PointerClick(Control control)
    {
        var point = control.PointToScreen(new Point(control.Bounds.Width / 2, control.Bounds.Height / 2));
        Assert.True(SetCursorPos(point.X, point.Y));
        mouse_event(2, 0, 0, 0, UIntPtr.Zero); mouse_event(4, 0, 0, 0, UIntPtr.Zero);
    }
    [DllImport("user32.dll")] private static extern bool SetCursorPos(int x, int y);
    [DllImport("user32.dll")] private static extern void mouse_event(uint flags, uint dx, uint dy, uint data, UIntPtr info);
}
