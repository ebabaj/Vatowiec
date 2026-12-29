using Avalonia;
using Avalonia.Automation;
using Avalonia.Controls;
using Avalonia.Controls.ApplicationLifetimes;
using Avalonia.Media.Imaging;
using Avalonia.Threading;
using Avalonia.VisualTree;
using Vatowiec.Desktop;
using Vatowiec.Desktop.ViewModels;
using static Vatowiec.Tests.InstallationSecurityUiTests;

namespace Vatowiec.Tests;

// ADR-092 §3.1: menu po lewej z pinezką w prawdziwym oknie. Zrzuty: %LOCALAPPDATA%\Vatowiec\Verification\ADR-092.
[Collection("LocalSql")]
public sealed class SideMenuUiTests
{
    private const byte Enter = 0x0D, Down = 0x28, Escape = 0x1B, Alt = 0xA4, S = 0x53;

    [RealSecurityUiFact]
    public async Task Menu_IsPinnedOrHidden_AndWorksFromKeyboard()
    {
        if (!OperatingSystem.IsWindows()) throw new PlatformNotSupportedException();
        var completion = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var thread = new Thread(() =>
        {
            try
            {
                AppBuilder.Configure<SecurityTestApp>().UsePlatformDetect().AfterSetup(_ => Dispatcher.UIThread.Post(async () =>
                {
                    var lifetime = (IClassicDesktopStyleApplicationLifetime)Application.Current!.ApplicationLifetime!;
                    var api = DocumentCatalogDesktopTests.Api(); api.PendingKsef = new(12, 3);
                    using var model = new MainViewModel(_ => api) { UserName = "fixture" };
                    var window = new MainWindow(model) { Width = 1280, Height = 720 }; lifetime.MainWindow = window;
                    var output = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "Vatowiec", "Verification", "ADR-092");
                    Directory.CreateDirectory(output);
                    try
                    {
                        window.Show(); await Task.Delay(150);
                        await model.Login("memory-only"); model.SelectedCompany = model.Companies[0]; await model.OpenCompany(); await Task.Delay(100);
                        await model.OpenDocuments(); await Task.Delay(200);
                        await Steps(window, model, api, output);
                        completion.TrySetResult();
                    }
                    catch (Exception ex) { Save(window, Path.Combine(output, "menu-failure.png")); completion.TrySetException(ex); }
                    finally { window.Close(); lifetime.Shutdown(); }
                })).StartWithClassicDesktopLifetime([], ShutdownMode.OnExplicitShutdown);
            }
            catch (Exception ex) { completion.TrySetException(ex); }
        });
        thread.SetApartmentState(ApartmentState.STA); thread.Start();
        await completion.Task.WaitAsync(TimeSpan.FromSeconds(60));
        thread.Join(TimeSpan.FromSeconds(10));
    }

    private static async Task Steps(Window window, MainViewModel model, WorkspaceTestApi api, string output)
    {
        var menu = window.GetVisualDescendants().OfType<SideMenu>().Single();
        T Part<T>(string id) where T : Control => window.GetVisualDescendants().OfType<T>().Single(x => AutomationProperties.GetAutomationId(x) == id);
        var rows = Part<ListBox>("DocumentRows");
        var table = TableUi.Table(window, "DocumentRows");
        window.Activate(); await Task.Delay(80);

        // Wszystkie pozycje dawnego menu górnego są w menu po lewej; otwarty ekran jest wyróżniony.
        string[] ids = [.. menu.Groups.OfType<SideMenuGroup>().SelectMany(x => x.Entries.OfType<Button>()).Select(x => AutomationProperties.GetAutomationId(x)!)];
        Assert.Equal(["MenuContractors", "MenuProducts", "MenuDocuments", "MenuKsef", "MenuVatRegisters", "MenuKpir", "MenuRevenue", "MenuAssets", "MenuIncomeTax", "MenuLumpSum", "MenuSocialContributions",
            "MenuTaxCalendar", "MenuDeclarations", "MenuJpkV7", "MenuVatYear", "MenuLedgerVat", "MenuEuSummary", "MenuTaxReturns", "MenuJpkLedger", "MenuReportsFolder", "MenuVatImport", "MenuFakturaXl", "MenuLegacyImport", "MenuLegacyContractors", "MenuLegacyProducts", "MenuCurrencies", "MenuRates", "MenuDocumentDictionaries",
            "CompanySettings", "CompanyBackups", "ChangeCompany", "MenuReportBug", "MenuAbout", "MenuLicenses", "OwnPassword", "ForgetLoginSignedIn", "InstallationSettings", "LogoutWorkspace"], ids);
        Assert.True(menu.IsPinned); Assert.Equal(WorkScreenMetrics.MenuWidth, menu.Bounds.Width);
        Assert.Contains("current", Part<Button>("MenuDocuments").Classes);
        Assert.Equal(model.IsInstallationAdministrator, Part<Button>("InstallationSettings").IsVisible);
        // ADR-092 §11.10: żółta liczba faktur z KSeF bez dokumentu.
        var badge = Assert.Single(Part<Button>("MenuKsef").GetVisualDescendants().OfType<Border>(), x => x.Classes.Contains("menuBadge") && x.IsEffectivelyVisible);
        Assert.Equal("12", ((TextBlock)badge.Child!).Text);
        Save(window, Path.Combine(output, "menu-pinned-1280x720.png"));

        // Menu pod prawym przyciskiem w polach tekstowych jest po polsku (właściciel 2026-12-23).
        var box = window.GetVisualDescendants().OfType<TextBox>().First(x => x.IsEffectivelyVisible);
        var flyout = Assert.IsType<MenuFlyout>(box.ContextFlyout);
        flyout.ShowAt(box); await Task.Delay(100);
        Assert.Equal(["Wytnij", "Kopiuj", "Wklej"], flyout.Items.OfType<MenuItem>().Select(x => x.Header?.ToString()));
        flyout.Hide(); rows.Focus(); await Task.Delay(50);

        // Alt przenosi kursor na otwarty ekran, Esc oddaje go tabeli.
        await Until(() => rows.IsKeyboardFocusWithin);
        await TableUi.Press(Alt);
        await Until(() => Part<Button>("MenuDocuments").IsFocused);
        await TableUi.Press(Down);
        Assert.True(Part<Button>("MenuKsef").IsFocused);
        await TableUi.Press(Escape);
        await Until(() => rows.IsKeyboardFocusWithin);

        // Odpięte: zostaje pasek, a ekran zyskuje szerokość. Wybór jest zapamiętany.
        var width = table.Bounds.Width;
        await TableUi.Click(Part<Avalonia.Controls.Primitives.ToggleButton>("MenuPin"));
        Assert.False(model.IsMenuPinned);
        await TableUi.Click(rows.ContainerFromIndex(1)!.GetVisualDescendants().OfType<TextBlock>().First(x => x.Text == "Dane fikcyjne")); // obok wysuniętego menu, w widocznej części tabeli
        await Until(() => !menu.IsOpen && menu.Bounds.Width == WorkScreenMetrics.MenuRailWidth);
        await Task.Delay(100);
        Assert.True(table.Bounds.Width > width + 150);
        Save(window, Path.Combine(output, "menu-hidden-1280x720.png"));

        // Alt wysuwa menu nad ekran, Esc je chowa; szerokość ekranu się nie zmienia.
        width = table.Bounds.Width;
        await TableUi.Press(Alt);
        await Until(() => menu.IsOpen && Part<Button>("MenuDocuments").IsFocused);
        await Task.Delay(100);
        Assert.Equal(width, table.Bounds.Width);
        Save(window, Path.Combine(output, "menu-open-1280x720.png"));
        await TableUi.Press(Escape);
        await Until(() => !menu.IsOpen && rows.IsKeyboardFocusWithin);

        // Kliknięcie „Menu” i kliknięcie poza menu.
        await TableUi.Click(Part<Button>("MenuRail"));
        await Until(() => menu.IsOpen);
        await TableUi.Click(Part<TextBlock>("SessionExpiry"));
        await Until(() => !menu.IsOpen);

        // Alt+S rozwija SŁOWNIKI, wybór pozycji otwiera ekran i chowa menu.
        await TableUi.Press(S, Alt);
        await Until(() => menu.IsOpen && Part<Button>("MenuCurrencies").IsFocused || Part<Button>("MenuDocumentDictionaries").IsFocused);
        Part<Button>("MenuDocumentDictionaries").Focus();
        await TableUi.Press(Enter);
        await Until(() => model.DocumentDictionaries is not null && !model.IsBusy && !menu.IsOpen);
        await Until(() => Part<Button>("MenuDocumentDictionaries").Classes.Contains("current"));

        // Najechanie na lewą krawędź wysuwa menu bez zabierania kursora, odjechanie je chowa.
        var focused = window.FocusManager!.GetFocusedElement();
        await TableUi.Hover(Part<Button>("MenuRail"));
        await Until(() => menu.IsOpen);
        Assert.Same(focused, window.FocusManager!.GetFocusedElement());
        await TableUi.Hover(Part<TextBlock>("SessionExpiry"));
        await Until(() => !menu.IsOpen);

        // Każda pozycja ma ikonę; nazwa pozycji zostaje zwykłym tekstem.
        Assert.All(menu.Groups.OfType<SideMenuGroup>().SelectMany(x => x.Entries.OfType<Button>()), x => { Assert.NotEqual(MenuIcon.None, SideMenu.GetIcon(x)); Assert.IsType<string>(x.Content); });

        Assert.All(Enum.GetValues<MenuIcon>().Where(x => x != MenuIcon.None), x => Assert.False(MenuIcons.Data(x).Bounds.Width <= 0));

        // Firma u góry (menu wysunięte): lista firm rozwija się w menu, Esc ją zwija, litera wybiera firmę, Enter ją otwiera.
        Button[] Firms() => [.. window.GetVisualDescendants().OfType<Button>().Where(x => AutomationProperties.GetAutomationId(x) == "MenuCompanyItem" && x.IsEffectivelyVisible)];
        await TableUi.Click(Part<Button>("MenuRail"));
        await TableUi.Click(Part<Button>("MenuCompany"));
        await Until(() => menu.ShowsCompanies && Firms().Length == 2);
        await Task.Delay(100);
        Assert.True(menu.IsOpen); Assert.Contains("current", Firms()[0].Classes);
        Save(window, Path.Combine(output, "menu-companies-1280x720.png"));
        await TableUi.Press(Escape);
        await Until(() => !menu.ShowsCompanies); Assert.True(menu.IsOpen);
        await TableUi.Press(Enter);
        await Until(() => menu.ShowsCompanies);
        await TableUi.Press(Down); await TableUi.Press(Down);
        await Until(() => Firms()[1].IsFocused);
        await TableUi.Press(Enter);
        await Until(() => model.CurrentCompany == "Firma B" && !model.IsBusy && !menu.IsOpen && !menu.ShowsCompanies);
        Assert.True(model.IsWorkspace); Assert.False(model.IsDocumentsScreen);

        // ADR-093: ikona okna przy firmie otwiera ją w osobnym oknie z tym samym logowaniem; pierwsze okno zostaje przy swojej firmie.
        await TableUi.Click(Part<Button>("MenuRail"));
        await TableUi.Click(Part<Button>("MenuCompany"));
        await Until(() => Firms().Length == 2);
        await Task.Delay(100);
        Save(window, Path.Combine(output, "menu-companies-window-1280x720.png"));
        await TableUi.Click(Part<Button>("MenuCompanyWindow"));
        await Until(() => model.Windows.Count == 2 && model.Windows.Models.Last() is { IsBusy: false, CurrentCompany: "Firma A" });
        Assert.Equal("Firma B", model.CurrentCompany); Assert.False(menu.IsOpen);
        var second = Assert.IsType<MainWindow>(model.Windows.WindowOf(model.Windows.Models.Last()));
        await Task.Delay(150);
        Assert.Equal("VATowiec — Firma A", second.Title); Assert.NotEqual(window.Position, second.Position);
        second.Close();
        await Until(() => model.Windows.Count == 1); Assert.True(model.IsWorkspace); Assert.False(api.Disposed);
        window.Activate(); await Task.Delay(100);

        // Pinezka z powrotem.
        await TableUi.Click(Part<Button>("MenuRail"));
        await TableUi.Click(Part<Avalonia.Controls.Primitives.ToggleButton>("MenuPin"));
        await Until(() => menu.Bounds.Width == WorkScreenMetrics.MenuWidth);
        Assert.True(model.IsMenuPinned);
    }

    private static void Save(Window window, string path)
    {
        using var bitmap = new RenderTargetBitmap(new PixelSize((int)window.Bounds.Width, (int)window.Bounds.Height));
        bitmap.Render(window); bitmap.Save(path, PngBitmapEncoderOptions.Default);
    }
}
