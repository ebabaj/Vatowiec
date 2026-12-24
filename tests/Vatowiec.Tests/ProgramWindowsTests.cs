using Vatowiec.Desktop.Services;
using Vatowiec.Desktop.ViewModels;

namespace Vatowiec.Tests;

// ADR-093: kilka firm naraz, każda w osobnym oknie, z jednym logowaniem.
[Collection("LocalSql")]
public sealed class ProgramWindowsTests
{
    private sealed class FakeWindow(ProgramWindows windows, MainViewModel model) : IProgramWindow
    {
        public bool IsActive { get; set; }
        public bool IsEnabled { get; set; } = true;
        public int Shown { get; private set; }
        public void BringToFront() => Shown++;
        public void Close() { windows.Unregister(model); model.Dispose(); }
    }

    private static (MainViewModel Model, ProgramWindows Windows, List<MainViewModel> Opened) Program(WorkspaceTestApi api, ILoginPreferencesStore? preferences = null)
    {
        var windows = new ProgramWindows(); var opened = new List<MainViewModel>();
        var model = new MainViewModel(_ => api, preferencesStore: preferences) { UserName = "fixture", Windows = windows };
        windows.Show = (next, _) => { opened.Add(next); windows.Register(next, new FakeWindow(windows, next)); };
        windows.Register(model, new FakeWindow(windows, model));
        return (model, windows, opened);
    }
    private static async Task<(MainViewModel Model, ProgramWindows Windows, MainViewModel Second)> TwoCompanies(WorkspaceTestApi api, ILoginPreferencesStore? preferences = null)
    {
        var (model, windows, opened) = Program(api, preferences);
        await model.Login("memory-only"); model.SelectedCompany = model.Companies.Single(x => x.CompanyId == WorkspaceTestApi.A); await model.OpenCompany();
        await model.OpenInNewWindow(model.Companies.Single(x => x.CompanyId == WorkspaceTestApi.B));
        return (model, windows, Assert.Single(opened));
    }

    [Fact]
    public async Task SecondCompany_OpensInOwnWindow_WithoutSecondLogin_AndClosingItKeepsTheFirst()
    {
        var api = new WorkspaceTestApi();
        var (first, windows, second) = await TwoCompanies(api);
        Assert.Equal(("Firma A", "Firma B"), (first.CurrentCompany, second.CurrentCompany));
        Assert.Equal(("VATowiec — Firma A", "VATowiec — Firma B"), (first.WindowTitle, second.WindowTitle));

        // Ta sama firma drugi raz: program pokazuje istniejące okno.
        await first.OpenInNewWindow(first.Companies.Single(x => x.CompanyId == WorkspaceTestApi.B));
        Assert.Equal(2, windows.Count); Assert.Equal(1, ((FakeWindow)windows.WindowOf(second)!).Shown);

        windows.Close(second);
        Assert.False(api.Disposed);
        await first.NavigateContractors(); await first.LoadContractors();
        Assert.True(first.IsWorkspace); Assert.NotEmpty(first.Contractors);
        windows.Close(first);
        Assert.True(api.Disposed);
    }

    [Fact]
    public async Task Logout_WaitsForUnsavedWorkInOtherWindow_ThenClosesIt()
    {
        var api = new WorkspaceTestApi();
        var (first, windows, second) = await TwoCompanies(api);
        await second.NavigateContractors(); await second.LoadContractors();
        second.SelectedContractor = second.Contractors[0]; await second.EditContractor(); second.Card!.Editor!.Name = "Niezapisana zmiana";
        Assert.True(second.HasUnsavedChanges);
        await first.Logout();
        Assert.True(first.IsWorkspace); Assert.Contains("„Firma B” są niezapisane zmiany", first.Message); Assert.Equal(2, windows.Count);

        second.CancelEditor(); second.ConfirmDiscard();
        Assert.False(second.HasUnsavedChanges);
        await first.Logout();
        Assert.True(first.IsLogin); Assert.Same(first, Assert.Single(windows.Models));
    }

    [Fact]
    public async Task ExpiredSession_LoginInOneWindow_ReturnsOthersToTheirCompanies()
    {
        var clock = new AdjustableClock();
        var api = new WorkspaceTestApi { Expires = clock.Now.AddMinutes(30) };
        var windows = new ProgramWindows(); MainViewModel? second = null;
        using var first = new MainViewModel(_ => api, clock) { UserName = "fixture", Windows = windows };
        windows.Show = (next, _) => { second = next; windows.Register(next, new FakeWindow(windows, next)); };
        windows.Register(first, new FakeWindow(windows, first));
        await first.Login("memory-only"); first.SelectedCompany = first.Companies[0]; await first.OpenCompany();
        await first.OpenInNewWindow(first.Companies[1]);
        clock.Now += TimeSpan.FromHours(1);
        first.CheckExpiry(); second!.CheckExpiry();
        Assert.True(first.IsLogin); Assert.True(second.IsLogin);

        api.Expires = clock.Now.AddMinutes(30);
        await first.Login("memory-only");
        for (var i = 0; i < 200 && !second.IsWorkspace; i++) await Task.Delay(10);
        Assert.Equal("Firma B", second.CurrentCompany);
    }

    [Fact]
    public async Task Windows_KeepEachOthersPreferences()
    {
        var store = new MemoryLoginPreferencesStore();
        var (first, _, second) = await TwoCompanies(new(), store);
        first.IsMenuPinned = false; second.TableZoom = 125;
        var saved = Assert.Single(store.Load().Profiles!);
        Assert.False(saved.MenuPinned); Assert.Equal(125, saved.TableZoom);
    }

    [Fact]
    public async Task ProgramStartedAgain_OpensCompanyList_OrShowsWaitingWindow()
    {
        var (model, windows, opened) = Program(new());
        windows.OpenAnother();
        Assert.Empty(opened); Assert.Equal(1, ((FakeWindow)windows.WindowOf(model)!).Shown); // ekran logowania
        await model.Login("memory-only"); model.SelectedCompany = model.Companies[0]; await model.OpenCompany();
        windows.OpenAnother();
        var list = Assert.Single(opened);
        for (var i = 0; i < 200 && list.IsBusy; i++) await Task.Delay(10);
        Assert.True(list.IsCompanySelection); Assert.Equal(2, list.Companies.Length);
        windows.OpenAnother();
        Assert.Single(opened); Assert.Equal(1, ((FakeWindow)windows.WindowOf(list)!).Shown); // okno z listą firm już czeka
    }

    [Fact]
    public async Task SecondStart_WakesRunningProgram()
    {
        if (!OperatingSystem.IsWindows()) return;
        var name = @"Local\Vatowiec.Test." + Guid.NewGuid().ToString("N");
        Assert.False(PersonalSingleInstance.Awaken(name));
        using var running = PersonalSingleInstance.TryAcquire(name);
        Assert.NotNull(running);
        var awakened = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        running.Awakened += () => awakened.TrySetResult();
        Assert.True(PersonalSingleInstance.Awaken(name));
        await awakened.Task.WaitAsync(TimeSpan.FromSeconds(10));
    }

    [Fact]
    public async Task TemporaryFiles_OfOneCompany_StayWhenAnotherIsClosed()
    {
        var root = Path.Combine(Path.GetTempPath(), "VatowiecTempFilesTest", Guid.NewGuid().ToString("N"));
        try
        {
            var a = await DocumentTempFiles.Write("a", [1], root, WorkspaceTestApi.A); var b = await DocumentTempFiles.Write("b", [1], root, WorkspaceTestApi.B);
            DocumentTempFiles.Clear(root, WorkspaceTestApi.A);
            Assert.False(File.Exists(a)); Assert.True(File.Exists(b));
            DocumentTempFiles.Clear(root);
            Assert.False(File.Exists(b));
        }
        finally { if (Directory.Exists(root)) Directory.Delete(root, true); }
    }

    private sealed class AdjustableClock : TimeProvider
    {
        public DateTimeOffset Now { get; set; } = new(2026, 12, 24, 10, 0, 0, TimeSpan.Zero);
        public override DateTimeOffset GetUtcNow() => Now;
    }
}
