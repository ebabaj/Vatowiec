using Avalonia.Controls;
using Vatowiec.Desktop.Services;
using Vatowiec.Desktop.ViewModels;
using Vatowiec.SharedContracts;
using static Vatowiec.Tests.InstallationSecurityUiTests;

namespace Vatowiec.Tests;

// ADR-100: ekran „Terminy podatkowe” i najbliższe terminy na pulpicie. Atrapa API, dane fikcyjne.
public sealed class TaxCalendarDesktopTests : IDisposable
{
    private readonly string root = Path.Combine(Path.GetTempPath(), "VatowiecTaxCalendarTest", Guid.NewGuid().ToString("N"));
    private readonly List<string> messages = [];
    private readonly TaxCalendarFakeApi api = new();

    public void Dispose()
    {
        ReportFolders.DocumentsRootForTests.Value = null;
        if (Directory.Exists(root)) Directory.Delete(root, true);
    }

    private TaxCalendarViewModel Screen(bool canEdit = true)
    {
        ReportFolders.DocumentsRootForTests.Value = root;
        return new(api, Guid.Parse("aaaaaaaa-0000-4000-8000-000000000001"), "Firma: Test", canEdit, action => action(), messages.Add, now: () => new(2026, 11, 10, 9, 0, 0, TimeSpan.FromHours(1)));
    }

    [Fact]
    public async Task ShowsPendingOfYear_SelectsNearest_AndExplainsMovedDate()
    {
        var screen = Screen();
        await screen.Load();
        Assert.Equal((new DateOnly(2026, 1, 1), new DateOnly(2026, 12, 31)), api.Reads[^1]);
        Assert.Equal(["Plik JPK_V7M", "Składki ZUS i deklaracja DRA", "Wpłata VAT"], screen.Rows.Select(x => x.Item.Title)); // bez zrobionego
        Assert.Equal("Składki ZUS i deklaracja DRA", screen.Current!.Item.Title); // najbliższy od dziś, nie najstarszy
        Assert.Contains("za 10 dni", screen.CurrentDate);
        Assert.Equal("", screen.CurrentStatutory);
        screen.Current = screen.Rows[2];
        Assert.Contains("25 grudnia 2026", screen.CurrentStatutory);
        Assert.Equal("1 234,56 zł", screen.CurrentAmount.Replace('\u00a0', ' ').Replace('\u202f', ' '));
        screen.ShowsDone = true;
        Assert.Equal(4, screen.Rows.Length);
        Assert.Equal("Wpłata VAT", screen.Current!.Item.Title);
        screen.Current = null; // lista czyści zaznaczenie przy podmianie wierszy
        Assert.NotNull(screen.Current);
        screen.Year = 2025;
        Assert.Equal((new DateOnly(2025, 1, 1), new DateOnly(2025, 12, 31)), api.Reads[^1]);
        Assert.Equal([2023, 2024, 2025, 2026, 2027], screen.Years);
    }

    [Fact]
    public async Task Mark_AndUnmark_NeedEditRight()
    {
        var screen = Screen();
        await screen.Load();
        Assert.Equal((true, false), (screen.CanMark, screen.CanUnmark));
        await screen.Mark();
        Assert.Equal(new(TaxDeadlineKinds.Social, 202610, null, true), api.Marks.Single());
        Assert.DoesNotContain(screen.Rows, x => x.Item.Kind == TaxDeadlineKinds.Social);
        screen.ShowsDone = true;
        screen.Current = screen.Rows.Single(x => x.Item.Kind == TaxDeadlineKinds.Social);
        Assert.Equal((false, true, "Oznaczone jako zrobione (Tester)"), (screen.CanMark, screen.CanUnmark, screen.CurrentState));
        await screen.Unmark();
        Assert.False(api.Marks[^1].Done);
        var reader = Screen(canEdit: false);
        await reader.Load();
        Assert.Equal((false, false), (reader.CanMark, reader.CanUnmark));
    }

    [Fact]
    public async Task SaveCalendar_WritesPendingFromTodayForYear()
    {
        var screen = Screen();
        await screen.Load();
        await screen.SaveCalendar();
        Assert.Equal((new DateOnly(2026, 11, 10), new DateOnly(2027, 11, 10)), api.Reads[^1]);
        var file = Assert.Single(Directory.GetFiles(Path.Combine(root, "Firma_ Test", "Raporty", "Terminy")));
        Assert.Equal("Terminy_2026-11-10.ics", Path.GetFileName(file));
        var text = (await File.ReadAllTextAsync(file)).Replace("\r\n ", "");
        Assert.Equal(3, text.Split("BEGIN:VEVENT").Length - 1);
        Assert.Contains("UID:Social-202610-aaaaaaaa000040008000000000000001@vatowiec", text);
        Assert.Contains("(Firma: Test)", text);
        Assert.Contains(file, messages[^1]);
    }

    [Fact]
    public async Task Dashboard_ShowsNearestPending_AndStaysSilentOnError()
    {
        var cards = new DashboardDeadlinesViewModel(api, Guid.NewGuid(), () => new(2026, 11, 10));
        await cards.Load();
        Assert.Equal((new DateOnly(2026, 9, 11), new DateOnly(2026, 12, 11)), api.Reads[^1]);
        Assert.Equal(3, cards.Items.Length);
        Assert.Equal((true, "16 dni po terminie"), (cards.Items[0].IsLate, cards.Items[0].Days));
        Assert.True(cards.IsVisible); Assert.False(cards.HasMore);
        api.Fails = true;
        var silent = new DashboardDeadlinesViewModel(api, Guid.NewGuid(), () => new(2026, 11, 10));
        await silent.Load();
        Assert.False(silent.IsVisible);
    }
}

public sealed class TaxCalendarFakeApi : IVatowiecApiClient
{
    public readonly List<(DateOnly From, DateOnly To)> Reads = [];
    public readonly List<TaxDeadlineMarkRequest> Marks = [];
    public bool Fails;

    public Task<TaxCalendarResponse> TaxCalendar(Guid companyId, DateOnly from, DateOnly to)
    {
        if (Fails) throw new ApiException(500, "Błąd.");
        Reads.Add((from, to));
        var marked = Marks.LastOrDefault()?.Done == true;
        return Task.FromResult(new TaxCalendarResponse(from, to, [
            new(TaxDeadlineKinds.JpkVat, 202609, null, new(2026, 10, 25), new(2026, 10, 25), "Plik JPK_V7M", "wrzesień 2026", null, null, TaxDeadlineStates.Overdue, null, "ustawa"),
            new(TaxDeadlineKinds.IncomeTax, 202609, 5, new(2026, 10, 20), new(2026, 10, 20), "Zaliczka", "wrzesień 2026", "Jan Fikcyjny", 0, TaxDeadlineStates.Done, null, "ustawa"),
            new(TaxDeadlineKinds.Social, 202610, null, new(2026, 11, 20), new(2026, 11, 20), "Składki ZUS i deklaracja DRA", "październik 2026", null, null, marked ? TaxDeadlineStates.Marked : TaxDeadlineStates.Open, null, "ustawa", marked ? "Tester" : null),
            new(TaxDeadlineKinds.VatPayment, 202611, null, new(2026, 12, 28), new(2026, 12, 25), "Wpłata VAT", "listopad 2026", null, 1234.56m, TaxDeadlineStates.Open, null, "ustawa")], []));
    }

    public Task MarkTaxDeadline(Guid companyId, TaxDeadlineMarkRequest value) { Marks.Add(value); return Task.CompletedTask; }

    public Task<SessionResponse> Login(string userName, string password) => throw new NotSupportedException();
    public Task<CompanyResponse[]> Companies() => throw new NotSupportedException();
    public Task<CompanyProfileResponse> Profile(Guid companyId) => throw new NotSupportedException();
    public Task<ContractorResponse> Contractor(Guid companyId, int id) => throw new NotSupportedException();
    public Task<ContractorResponse> SaveContractor(Guid companyId, ContractorWriteRequest value, bool isNew) => throw new NotSupportedException();
    public Task Logout() => throw new NotSupportedException();
    public Task<ContractorResponse[]> Contractors(Guid companyId, string? search = null, string? country = null, bool? active = null, int offset = 0, int limit = 50) => throw new NotSupportedException();
    public void Dispose() { }
}

// Pulpit i ekran w prawdziwym oknie (VATOWIEC_REAL_UI=1, osobny przebieg).
public sealed partial class DesktopTests
{
    [RealSecurityUiFact]
    public Task TaxCalendar_DashboardTableAndDetails_InRealWindow()
    {
        var api = new FakeApi { Permissions = ["ViewProfile", "ViewContractors", "ViewDocuments", "EditDocuments"] };
        return InRealWindow(api, "operator", async (window, model) =>
        {
            model.SelectedCompany = model.Companies[0]; await model.OpenCompany();
            var cards = await Shown<ItemsControl>(window, "DashboardDeadlineItems");
            await Until(() => cards.ItemCount == 3);
            Snapshot(window, "terminy-pulpit");
            Click(window, "DashboardAllDeadlines");
            var rows = await Shown<ListBox>(window, "TaxCalendarRows");
            await Until(() => rows.ItemCount == 3 && rows.SelectedItem is TaxDeadlineRow);
            Assert.True(Find<Button>(window, "TaxCalendarMark").IsEffectivelyEnabled);
            Snapshot(window, "terminy");
            Click(window, "TaxCalendarClose");
            await Until(() => model.IsDashboard);
        });
    }

    private sealed partial class FakeApi
    {
        public readonly TaxCalendarFakeApi Calendar = new();
        public Task<TaxCalendarResponse> TaxCalendar(Guid companyId, DateOnly from, DateOnly to) => Calendar.TaxCalendar(companyId, from, to);
    }
}
