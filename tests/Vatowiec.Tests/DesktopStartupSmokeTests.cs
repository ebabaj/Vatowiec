using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.ApplicationLifetimes;
using Avalonia.Headless;
using Avalonia.Threading;
using Vatowiec.Desktop;
using Vatowiec.Desktop.ViewModels;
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
        await finished.Task.WaitAsync(TimeSpan.FromSeconds(60)); Assert.True(thread.Join(TimeSpan.FromSeconds(5)));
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

    // Daje powiązaniom i układowi okna czas na przeliczenie po każdym kroku.
    private static async Task Settle()
    {
        Dispatcher.UIThread.RunJobs();
        await Task.Delay(50);
        Dispatcher.UIThread.RunJobs();
    }
}
