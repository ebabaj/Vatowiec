using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.ApplicationLifetimes;
using Avalonia.Controls.Primitives;
using Avalonia.Media.Imaging;
using Avalonia.Threading;
using Avalonia.VisualTree;
using Vatowiec.Desktop;
using Vatowiec.Desktop.ViewModels;
using static Vatowiec.Tests.InstallationSecurityUiTests;

namespace Vatowiec.Tests;

[Collection("LocalSql")]
public sealed class WorkspaceLayoutUiTests
{
    [RealSecurityUiFact]
    public async Task Network_FixedHeaderWithThreeAndFifteenColumnsAt9001200AndMaximized()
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
                    using var model = new MainViewModel(_ => new WorkspaceTestApi()) { UserName = "fixture" };
                    var window = new MainWindow(model); lifetime.MainWindow = window;
                    try
                    {
                        window.Show(); window.Activate(); window.Topmost = true; await Task.Delay(150);
                        await model.Login("memory-only");
                        model.SelectedCompany = model.Companies[0]; await model.OpenCompany(); await model.NavigateContractors(); await Task.Delay(150);
                        var output = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "Vatowiec", "Verification", "ADR-042", "fixed-header");
                        Directory.CreateDirectory(output);
                        var measurements = new List<object>();
                        foreach (var (width, state, scenario) in new[]
                        {
                            (900, WindowState.Normal, "900"), (1200, WindowState.Normal, "1200"),
                            (1200, WindowState.Maximized, "maximized"), (900, WindowState.Normal, "restored-900")
                        })
                        {
                            window.WindowState = WindowState.Normal;
                            window.Width = width; window.Height = 760; window.WindowState = state; await model.NavigateContractors(); await Task.Delay(200);
                            Assert.Equal(state, window.WindowState);
                            await VerifyHeader(window, model, "Contractors", output, scenario, measurements);
                            await model.OpenCurrencies(settings: true); await Task.Delay(100);
                            await VerifyHeader(window, model, "CurrencyList", output, scenario, measurements);
                            model.Currencies!.ShowCurrencySettings(false); await Task.Delay(100);
                            await VerifyHeader(window, model, "RateList", output, scenario, measurements);
                            model.CloseCurrencies(); await Task.Delay(100);
                        }
                        File.WriteAllText(Path.Combine(output, "measurements.json"), System.Text.Json.JsonSerializer.Serialize(measurements, new System.Text.Json.JsonSerializerOptions { WriteIndented = true }));
                        await model.Logout(); finished.TrySetResult();
                    }
                    catch (Exception e)
                    {
                        var output = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "Vatowiec", "Verification", "ADR-042", "fixed-header");
                        Directory.CreateDirectory(output); SaveImage(window, Path.Combine(output, "failure.png"));
                        finished.TrySetException(e);
                    }
                    finally { window.Close(); lifetime.Shutdown(); }
                })).StartWithClassicDesktopLifetime([], ShutdownMode.OnExplicitShutdown);
            }
            catch (Exception e) { finished.TrySetException(e); }
        })
        { IsBackground = true, Name = "Network layout verification" };
        thread.SetApartmentState(ApartmentState.STA); thread.Start();
        await finished.Task.WaitAsync(TimeSpan.FromSeconds(60));
        Assert.True(thread.Join(TimeSpan.FromSeconds(5)));
    }

    private static async Task VerifyHeader(Window window, MainViewModel model, string id, string output, string scenario, List<object> measurements)
    {
        var table = TableUi.Table(window, id);
        var heading = table.HeaderCells;
        var body = table.Body;
        var headerScroll = heading.GetVisualAncestors().OfType<ScrollViewer>().First();
        foreach (var requestedCount in new[] { 3, 15 })
        {
            var view = table.View!;
            var order = (view.ColumnOrder ?? []).Concat(view.Columns.OrderBy(c => c.Order).Select(c => c.Id)).Distinct()
                .Where(c => view.Columns.Any(x => x.Id == c)).ToArray();
            var count = Math.Min(requestedCount, order.Length);
            await TableUi.ShowColumns(table, model, order.Take(count).ToArray()); await Task.Delay(100);
            Assert.Equal(count, table.Columns!.Length);
            Assert.DoesNotContain(table.GetVisualDescendants().OfType<Button>(), x => Equals(x.Content, "⚙"));
            var maximum = Math.Max(0, body.Extent.Width - body.Viewport.Width);
            var scrollbar = body.GetVisualDescendants().OfType<ScrollBar>().Single(x => x.TemplatedParent == body && x.Orientation == Avalonia.Layout.Orientation.Horizontal);
            Assert.Equal(maximum > 0, scrollbar.IsVisible);
            foreach (var offset in new[] { 0d, maximum / 2, maximum })
            {
                body.Offset = new Vector(offset, 0); await Task.Delay(80);
                Assert.Equal(body.Offset.X, headerScroll.Offset.X, 1);
                Assert.Equal(body.Viewport.Width, headerScroll.Viewport.Width, 1);
                var header = Assert.IsType<Grid>(headerScroll.Parent);
                Assert.Same(table.HeaderPanel, header);
                Assert.Equal(table.Bounds.Width - 2, header.Bounds.Width, 1); // karta tabeli ma ramkę 1 px z każdej strony
                Assert.Equal(table.Bounds.Width - 2, headerScroll.Bounds.Width, 1);
                Assert.True(body.TranslatePoint(default, table)!.Value.Y >= header.TranslatePoint(default, table)!.Value.Y + header.Bounds.Height - 0.5);
                Assert.NotNull(header.Background);

                var dataRows = table.GetVisualDescendants().OfType<TableCells>().Where(x => x.Value != null).ToArray();
                Assert.NotEmpty(dataRows);
                foreach (var row in dataRows)
                {
                    Assert.Equal(heading.Children.Count, row.Children.Count);
                    for (var i = 0; i < heading.Children.Count; i++)
                        Assert.Equal(heading.Children[i].TranslatePoint(default, table)!.Value.X, row.Children[i].TranslatePoint(default, table)!.Value.X, 1);
                }
                measurements.Add(new
                {
                    Table = id,
                    Scenario = scenario,
                    WindowWidth = window.Bounds.Width,
                    Columns = count,
                    Offset = body.Offset.X,
                    TableWidth = table.Bounds.Width,
                    HeaderWidth = header.Bounds.Width,
                    Viewport = body.Viewport.Width
                });
                SaveImage(window, Path.Combine(output, $"{id}-{scenario}-{count}-{offset:0}.png"));
            }
        }
        var menu = await TableUi.OpenHeaderMenu(table); menu.Close(); await Task.Delay(80);
    }

    private static void SaveImage(Window window, string path)
    {
        using var bitmap = new RenderTargetBitmap(new PixelSize((int)window.Bounds.Width, (int)window.Bounds.Height), new Vector(96, 96));
        bitmap.Render(window); bitmap.Save(path, PngBitmapEncoderOptions.Default);
    }
}
