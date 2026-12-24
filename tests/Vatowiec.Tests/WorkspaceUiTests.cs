using System.Runtime.InteropServices;
using Avalonia;
using Avalonia.Automation;
using Avalonia.Controls;
using Avalonia.Controls.ApplicationLifetimes;
using Avalonia.Input;
using Avalonia.Interactivity;
using Avalonia.LogicalTree;
using Avalonia.Media.Imaging;
using Avalonia.Threading;
using Avalonia.VisualTree;
using Vatowiec.Desktop;
using Vatowiec.Desktop.Services;
using Vatowiec.Desktop.ViewModels;
using Vatowiec.SharedContracts;
using static Vatowiec.Tests.InstallationSecurityUiTests;

namespace Vatowiec.Tests;

[Collection("LocalSql")]
public sealed class WorkspaceUiTests
{
    [RealSecurityUiFact]
    public async Task NativeAvalonia_LoginMenuStatusColumnsAndReadOnlyKeyboard()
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
                    var api = new WorkspaceTestApi { AdditionalPermissions = ["VerifyRegistries"] }; using var model = new MainViewModel(_ => api);
                    var window = new MainWindow(model); lifetime.MainWindow = window;
                    try
                    {
                        window.Show(); await Task.Delay(150);
                        Assert.False(Find<Expander>(window, "ConnectionSettings").IsExpanded);
                        Assert.False(Find<TextBox>(window, "ApiAddress").IsEffectivelyVisible);
                        Find<Expander>(window, "ConnectionSettings").IsExpanded = true; await Task.Delay(120);
                        Assert.True(Find<TextBox>(window, "ApiAddress").IsEffectivelyVisible);
                        using (var personalModel = new MainViewModel(_ => new WorkspaceTestApi(), apiAddressOverride: PersonalApiIdentity.For(Guid.NewGuid())))
                        {
                            var personal = new MainWindow(personalModel); personal.Show(); await Task.Delay(100);
                            Assert.False(Find<Expander>(personal, "ConnectionSettings").IsEffectivelyVisible);
                            Assert.False(Find<TextBox>(personal, "ApiAddress").IsEffectivelyVisible); personal.Close();
                        }
                        Find<TextBox>(window, "Login").Text = "fixture"; Find<TextBox>(window, "Password").Text = "memory-only";
                        Click(window, "LoginButton"); await Until(() => model.IsCompanySelection && !model.IsBusy);
                        // „Dodaj firmę”: panel nad listą z kursorem w nazwie, Escape go zamyka, Enter zakłada firmę.
                        Click(window, "AddCompany"); await Until(() => model.IsNewCompanyVisible && Find<TextBox>(window, "AddCompanyName").IsFocused);
                        Key(window, Avalonia.Input.Key.Escape); await Until(() => !model.IsNewCompanyVisible);
                        Click(window, "AddCompany"); await Until(() => model.IsNewCompanyVisible && Find<TextBox>(window, "AddCompanyName").IsFocused);
                        Assert.False(Find<Button>(window, "AddCompanyCreate").IsEffectivelyEnabled);
                        Find<TextBox>(window, "AddCompanyName").Text = "Nowa firma fikcyjna"; await Task.Delay(100);
                        Assert.True(Find<Button>(window, "AddCompanyCreate").IsEffectivelyEnabled);
                        Directory.CreateDirectory(PersonalLocalPaths.VerificationDirectory);
                        using (var bitmap = new RenderTargetBitmap(new PixelSize((int)window.Bounds.Width, (int)window.Bounds.Height), new Vector(96, 96)))
                        { bitmap.Render(window); bitmap.Save(Path.Combine(PersonalLocalPaths.VerificationDirectory, "add-company.png"), PngBitmapEncoderOptions.Default); }
                        Find<Button>(window, "AddCompanyCreate").Command!.Execute(null);
                        await Until(() => model.NewCompany == null && !model.IsBusy); Assert.Contains("jest gotowa", model.Message);
                        model.SelectedCompany = model.Companies[0]; await model.OpenCompany(); await model.NavigateContractors(); await Task.Delay(100);
                        Assert.Equal(8, Find<SideMenu>(window, "ApplicationMenu").Groups.Count); // z RAPORTY (ADR-056), po lewej (ADR-092)
                        Assert.Contains("fixture", Find<TextBlock>(window, "CurrentUser").Text);
                        Assert.Contains("Firma A", Find<TextBlock>(window, "CurrentCompany").Text);
                        // ADR-058: „Nowy” zaczyna się od NIP — panel nad listą; Escape go zamyka.
                        model.NewContractor(); await Until(() => model.IsNewContractorStart);
                        Assert.True(Find<Border>(window, "NewContractorStart").IsEffectivelyVisible);
                        await Until(() => Find<TextBox>(window, "NewContractorNumber").IsFocused);
                        await Task.Delay(100);
                        Directory.CreateDirectory(PersonalLocalPaths.VerificationDirectory);
                        using (var bitmap = new RenderTargetBitmap(new PixelSize((int)window.Bounds.Width, (int)window.Bounds.Height), new Vector(96, 96)))
                        { bitmap.Render(window); bitmap.Save(Path.Combine(PersonalLocalPaths.VerificationDirectory, "new-contractor-start.png"), PngBitmapEncoderOptions.Default); }
                        Key(window, Avalonia.Input.Key.Escape); await Until(() => !model.IsNewContractorStart);
                        var list = Find<ListBox>(window, "Contractors"); Assert.Single(list.Items);
                        list.SelectedIndex = 0; Key(window, Avalonia.Input.Key.F2); await Until(() => model.IsContractorReadOnly && !model.IsBusy);
                        // ADR-059: podgląd karty — pola bez ramek; działania w kolumnie po prawej (bez zapisu, sprawdzenia dostępne).
                        await Task.Delay(150);
                        Assert.DoesNotContain(window.GetVisualDescendants().OfType<Button>(), b => AutomationProperties.GetAutomationId(b) == "SaveContractor");
                        Assert.True(Find<Button>(window, "EditContractor").IsEffectivelyVisible); Assert.True(Find<Button>(window, "VerifyGus").IsEffectivelyVisible);
                        Assert.True(Find<Button>(window, "CancelContractor").IsEffectivelyVisible);
                        Assert.False(Find<TextBox>(window, "ParentSearch").IsEffectivelyVisible);
                        // ADR-062: podgląd — podsumowanie nad zakładkami, zakładka Adresy, bez „Dane główne” i formularza.
                        Assert.True(model.Card!.IsAddressesTab); Assert.True(Find<ItemsControl>(window, "ContractorPreview").IsEffectivelyVisible);
                        Assert.DoesNotContain(window.GetVisualDescendants().OfType<TabItem>(), t => Equals(t.Header, "Dane główne") && t.IsEffectivelyVisible);
                        Assert.False(model.Card!.IsContractorForm); var nameBox = Find<TextBox>(window, "ContractorName");
                        Assert.True(!nameBox.GetVisualAncestors().Contains(window) || !nameBox.IsEffectivelyVisible); // ukryty formularz bywa odłączony od okna
                        await Task.Delay(100); Screenshot(window, "contractor-card-preview.png");
                        await model.Card!.VerifyRegistry("Gus"); Assert.True(model.Card!.IsVerificationsTab); Assert.Equal("Dane fikcyjne", model.Card!.Editor!.Name);
                        await Task.Delay(100); Screenshot(window, "contractor-verification.png");
                        Key(window, Avalonia.Input.Key.S, KeyModifiers.Control); Assert.Equal(0, api.Writes);
                        Key(window, Avalonia.Input.Key.Escape); await Until(() => !model.IsEditing);
                        // ADR-059: po zamknięciu karty i po zamknięciu menu kursor jest na wierszu listy — strzałki nie otwierają menu.
                        await Until(() => list.IsKeyboardFocusWithin);
                        var menu = Find<SideMenu>(window, "ApplicationMenu"); menu.Open(focus: true); await Until(() => menu.IsKeyboardFocusWithin); menu.Close();
                        await Until(() => list.IsKeyboardFocusWithin && !menu.IsOpen);
                        list.SelectedIndex = 0; Key(window, Avalonia.Input.Key.O, KeyModifiers.Control); await Until(() => model.IsContractorReadOnly && !model.IsBusy);
                        Key(window, Avalonia.Input.Key.Escape); await Until(() => !model.IsEditing);
                        list.SelectedIndex = 0; window.Activate(); await Task.Delay(100);
                        var row = (Control)list.ContainerFromIndex(0)!; Assert.NotNull(row);
                        var position = row.PointToScreen(new Point(50, 15)); SetCursorPos(position.X, position.Y);
                        mouse_event(2, 0, 0, 0, UIntPtr.Zero); mouse_event(4, 0, 0, 0, UIntPtr.Zero);
                        await Task.Delay(120);
                        mouse_event(2, 0, 0, 0, UIntPtr.Zero); mouse_event(4, 0, 0, 0, UIntPtr.Zero);
                        // ADR-057 krok 4: podwójne kliknięcie edytowalnej komórki edytuje ją w miejscu;
                        // szczegóły otwiera Ctrl+O (wyżej) albo „Pokaż”.
                        var rowCells = row.GetVisualDescendants().OfType<TableCells>().Single();
                        await Until(() => rowCells.Editor is TextBox); Assert.False(model.IsEditing);
                        rowCells.Cancel(); Assert.Null(rowCells.Editor); Assert.Equal(0, api.Writes);
                        // ADR-062: komórka zablokowana (np. NIP kontrahenta z dokumentami) — bez edytora, komunikat w pasku stanu.
                        rowCells.SetCurrentValue(TableCells.CellLockProperty, (object _, string column) => column == "Name" ? "Komórka zablokowana (test)." : null);
                        Assert.True(rowCells.BeginEdit("Name")); Assert.Null(rowCells.Editor); Assert.Equal("Komórka zablokowana (test).", model.Message);
                        rowCells.SetCurrentValue(TableCells.CellLockProperty, model.ContractorCellLock);
                        list.SelectedIndex = 0; Key(window, Avalonia.Input.Key.O, KeyModifiers.Control); await Until(() => model.IsContractorReadOnly && !model.IsBusy);
                        await model.StartContractorEdit(); Assert.False(Find<TextBox>(window, "ContractorName").IsReadOnly);
                        Assert.True(Find<TextBox>(window, "ParentSearch").IsEffectivelyVisible);
                        await Task.Delay(100); Screenshot(window, "contractor-card-edit.png");
                        Assert.True(Find<Button>(window, "SaveContractor").IsEffectivelyEnabled);
                        // W edycji dane z GUS od razu w formularzu (nazwa, REGON, nowy adres) — bez zapisu.
                        await model.Card!.VerifyRegistry("Gus"); Assert.Equal("Fikcyjna Alfa sp. z o.o.", model.Card!.Editor!.Name); Assert.True(model.Card!.HasRegistryAddressNote);
                        Assert.Equal(0, api.Writes); await Task.Delay(100); Screenshot(window, "contractor-card-edit-gus.png");
                        // ADR-060: zakładka Adresy — tabela pozycji (edytowalne komórki), kursor na wierszu; Ctrl+O otwiera
                        // zwarty formularz pod tabelą (wąskie pola numerów), Esc zamyka pozycję.
                        model.Card!.DiscardRegistryAddress(); model.Card!.SelectedTab = 1; await Until(() => model.Card!.DetailTableRows.Length == 2 && !model.IsBusy);
                        var details = Find<ListBox>(window, "DetailRows");
                        await Until(() => details.IsKeyboardFocusWithin);
                        Assert.Contains("BuildingNo", model.Card!.DetailEditableColumns);
                        Assert.True(Find<Button>(window, "NewDetail").IsEffectivelyVisible); Assert.True(Find<Button>(window, "EditDetail").IsEffectivelyVisible);
                        await Task.Delay(100); Screenshot(window, "contractor-addresses.png");
                        // ADR-061: aktywna komórka zaznaczonego wiersza — →/← ją przesuwają, F2 i pisanie edytują właśnie ją.
                        details.SelectedIndex = 0; var detailRow = (Control)details.ContainerFromIndex(0)!;
                        var detailTable = details.FindAncestorOfType<ConfigurableTable>()!; var detailCells = detailRow.GetVisualDescendants().OfType<TableCells>().Single();
                        detailTable.CurrentColumn = "PostalCode";
                        detailRow.RaiseEvent(new KeyEventArgs { RoutedEvent = InputElement.KeyDownEvent, Key = Avalonia.Input.Key.Right });
                        Assert.Equal("City", detailTable.CurrentColumn);
                        await Task.Delay(50); Screenshot(window, "table-current-cell.png");
                        detailRow.RaiseEvent(new KeyEventArgs { RoutedEvent = InputElement.KeyDownEvent, Key = Avalonia.Input.Key.F2 });
                        await Until(() => detailCells.Editor is TextBox { Text: "Testowo" }); detailCells.Cancel();
                        detailRow.RaiseEvent(new TextInputEventArgs { RoutedEvent = InputElement.TextInputEvent, Text = "W" });
                        await Until(() => detailCells.Editor is TextBox { Text: "W" }); detailCells.Cancel(); Assert.False(model.Card!.IsDetailEditing);
                        // Prawdziwe podwójne kliknięcie myszą komórki „Nr domu” w tabeli adresów (edycja karty) — edytor w komórce.
                        window.Activate(); await Task.Delay(100);
                        var buildingCell = detailCells.Children.OfType<Border>().ElementAt(Array.FindIndex(model.DetailColumns, c => c.Id == "BuildingNo"));
                        var buildingPoint = buildingCell.PointToScreen(new Point(10, 10)); SetCursorPos(buildingPoint.X, buildingPoint.Y);
                        mouse_event(2, 0, 0, 0, UIntPtr.Zero); mouse_event(4, 0, 0, 0, UIntPtr.Zero); await Task.Delay(50);
                        mouse_event(2, 0, 0, 0, UIntPtr.Zero); mouse_event(4, 0, 0, 0, UIntPtr.Zero);
                        await Until(() => detailCells.Editor is TextBox { Text: "12A" }); detailCells.Cancel(); Assert.False(model.Card!.IsDetailEditing);
                        details.SelectedIndex = 0; details.RaiseEvent(new KeyEventArgs { RoutedEvent = InputElement.KeyDownEvent, Key = Avalonia.Input.Key.O, KeyModifiers = KeyModifiers.Control }); await Until(() => model.Card!.IsDetailEditing && !model.IsBusy);
                        var building = Find<TextBox>(window, "DetailBuildingNo"); Assert.Equal("12A", building.Text);
                        Assert.True(building.Bounds.Width < 100);
                        await Until(() => Find<TextBox>(window, "DetailStreet").IsKeyboardFocusWithin);
                        await Task.Delay(100); Screenshot(window, "contractor-address-form.png");
                        Key(window, Avalonia.Input.Key.Escape); await Until(() => !model.Card!.IsDetailEditing);
                        await Until(() => details.IsKeyboardFocusWithin);
                        model.Card!.SelectedTab = 0;
                        model.CancelEditor(); Assert.True(model.DiscardPrompt); model.ConfirmDiscard(); await Until(() => !model.IsEditing);
                        // ADR-092 §11.9: karta według makiety — plakietka kodu, panel rejestrów, tabele historii; F2 poprawia wpis nazwy, Esc go zamyka.
                        ContractorCardLayoutTests.FillHistory(api);
                        window.Width = 1440; window.Height = 860;
                        list.SelectedIndex = 0; Key(window, Avalonia.Input.Key.O, KeyModifiers.Control); await Until(() => model.IsContractorReadOnly && !model.IsBusy);
                        await Until(() => Find<Border>(window, "RegistryPanel").IsEffectivelyVisible);
                        Assert.Equal("FIXTURE", Find<SelectableTextBlock>(window, "ContractorCardCode").Text);
                        model.Card!.SelectedTab = ContractorCardViewModel.NameHistoryTab;
                        var history = Find<ListBox>(window, "CardHistoryRows");
                        await Until(() => history.ItemCount == 2 && history.IsKeyboardFocusWithin);
                        await Task.Delay(150); Screenshot(window, "contractor-card-names.png");
                        Key(window, Avalonia.Input.Key.F2); await Until(() => model.Card is { IsNameEditing: true } && !model.IsBusy && Find<TextBox>(window, "NameHistoryName").IsKeyboardFocusWithin);
                        Assert.Equal("Dane fikcyjne", Find<TextBox>(window, "NameHistoryName").Text); Assert.True(Find<Button>(window, "NameHistorySave").IsEffectivelyVisible);
                        await Task.Delay(100); Screenshot(window, "contractor-card-name-edit.png");
                        Key(window, Avalonia.Input.Key.Escape); await Until(() => model.Card is { IsNameEditing: false } && model.IsEditing);
                        model.Card!.SelectedTab = ContractorCardViewModel.ChangesTab; await Until(() => history.ItemCount == 3);
                        await Task.Delay(150); Screenshot(window, "contractor-card-changes.png");
                        Key(window, Avalonia.Input.Key.Escape); await Until(() => !model.IsEditing);
                        // ADR-079 §9: ptaszki kolumn w menu nagłówka — ostatniej widocznej kolumny nie da się ukryć.
                        var contractorTable = TableUi.Table(window, "Contractors");
                        await TableUi.ShowColumns(contractorTable, model, ["Name"]);
                        Assert.Equal(new[] { "Name" }, model.ContractorTable.VisibleColumns);
                        var columnMenu = await TableUi.OpenHeaderMenu(contractorTable);
                        Assert.False(TableUi.ColumnItem(columnMenu, contractorTable, "Name").IsEnabled);
                        columnMenu.Close(); await Task.Delay(80);
                        window.Width = 940; window.Height = 650; await Task.Delay(100);
                        var status = Find<Border>(window, "SessionStatusBar"); Assert.True(status.IsEffectivelyVisible);
                        Assert.True(status.PointToScreen(default).Y < window.PointToScreen(new Point(0, window.Bounds.Height)).Y);
                        Directory.CreateDirectory(PersonalLocalPaths.VerificationDirectory);
                        using (var bitmap = new RenderTargetBitmap(new PixelSize((int)window.Bounds.Width, (int)window.Bounds.Height), new Vector(96, 96)))
                        { bitmap.Render(window); bitmap.Save(Path.Combine(PersonalLocalPaths.VerificationDirectory, "workspace-columns.png"), PngBitmapEncoderOptions.Default); }
                        await model.Logout(); Assert.False(status.IsEffectivelyVisible); Assert.Empty(model.StatusBarText);
                        finished.TrySetResult();
                    }
                    catch (Exception e) { finished.TrySetException(e); }
                    finally { window.Close(); lifetime.Shutdown(); }
                })).StartWithClassicDesktopLifetime([], ShutdownMode.OnExplicitShutdown);
            }
            catch (Exception e) { finished.TrySetException(e); }
        })
        { IsBackground = true, Name = "Avalonia workspace verification" };
        thread.SetApartmentState(ApartmentState.STA); thread.Start();
        await finished.Task.WaitAsync(TimeSpan.FromSeconds(45)); Assert.True(thread.Join(TimeSpan.FromSeconds(5)));
    }
    private static void Key(Window window, Key key, KeyModifiers modifiers = KeyModifiers.None) => window.RaiseEvent(new KeyEventArgs
    { RoutedEvent = InputElement.KeyDownEvent, Key = key, KeyModifiers = modifiers });
    private static void Screenshot(Window window, string file)
    {
        Directory.CreateDirectory(PersonalLocalPaths.VerificationDirectory);
        using var bitmap = new RenderTargetBitmap(new PixelSize((int)window.Bounds.Width, (int)window.Bounds.Height), new Vector(96, 96));
        bitmap.Render(window); bitmap.Save(Path.Combine(PersonalLocalPaths.VerificationDirectory, file), PngBitmapEncoderOptions.Default);
    }
    private static T Find<T>(Window window, string id) where T : Control => window.GetVisualDescendants().OfType<T>()
        .Concat(window.GetLogicalDescendants().OfType<T>()).Distinct().Single(c => AutomationProperties.GetAutomationId(c) == id);
    [DllImport("user32.dll")] private static extern bool SetCursorPos(int x, int y);
    [DllImport("user32.dll")] private static extern void mouse_event(uint flags, uint dx, uint dy, uint data, UIntPtr info);
}
