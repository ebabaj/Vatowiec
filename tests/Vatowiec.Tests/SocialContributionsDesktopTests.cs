using Avalonia.Controls;
using Vatowiec.Desktop.Services;
using Vatowiec.Desktop.ViewModels;
using Vatowiec.SharedContracts;
using static Vatowiec.Tests.InstallationSecurityUiTests;

namespace Vatowiec.Tests;

// ADR-081 §2.3: ekran DOKUMENTY → Składki ZUS — dodanie z panelu (klucz operacji, kody), zmiana w komórce (cały wpis
// z wersją, jedno pole), usunięcie, suma, brak zapisów bez prawa. Atrapa API, bez sieci.
public sealed class SocialContributionsDesktopTests
{
    private static readonly Guid Company = Guid.NewGuid();

    [Fact]
    public async Task AddEditCellAndDeleteUseCodesAndVersions()
    {
        var api = new FakeApi();
        var messages = new List<string>();
        var model = new SocialContributionsViewModel(api, Company, true, action => action(), messages.Add);
        await model.Load();
        Assert.Single(model.Rows);
        Assert.Equal("Składki: 1", model.CountText);

        model.StartAdding();
        Assert.True(model.IsAdding);
        model.NewPeriod = "11.2026"; model.NewPaidOn = "10.12.2026"; model.NewAmount = "1 773,96";
        model.NewKind = SocialContributionsViewModel.Kinds.Single(x => x.Code == SocialContributionKinds.Social);
        await model.Add();
        var sent = Assert.Single(api.Saved);
        Assert.Equal((202611, new DateOnly(2026, 12, 10), SocialContributionKinds.Social, 1773.96m), (sent.Period, sent.PaidOn!.Value, sent.Kind, sent.Amount!.Value));
        Assert.NotNull(sent.OperationId);
        Assert.Null(sent.RowVersion);
        Assert.False(model.IsAdding);
        Assert.Equal(2, model.Rows.Length);
        Assert.Contains("1 773,96", model.TotalText.Replace(' ', ' '));

        var first = model.Rows.Single(x => x.Item.Id == 1);
        await model.WriteCell(first, "Kind", "społeczne");
        var update = api.Saved[^1];
        Assert.Equal((SocialContributionKinds.Social, "AAE=", (Guid?)null, 500m), (update.Kind, update.RowVersion, update.OperationId, update.Amount!.Value));
        Assert.Equal("Zapisano zmianę składki.", messages[^1]);
        await model.WriteCell(model.Rows.Single(x => x.Item.Id == 1), "Period", "2026-10");
        Assert.Equal(202610, api.Saved[^1].Period);

        model.Selected = model.Rows.Single(x => x.Item.Id == 1);
        await model.Delete();
        Assert.Equal((1, "AAQ="), api.Deleted);
        Assert.DoesNotContain(model.Rows, x => x.Item.Id == 1);

        Assert.Throws<ArgumentException>(() => SocialContributionsViewModel.Changed(first.Item, "Kind", "inna"));
        Assert.Equal(new DateOnly(2026, 1, 5), SocialContributionsViewModel.ParseDate("5.1.2026"));
    }

    [Fact]
    public async Task WithoutPermissionNothingIsSent()
    {
        var api = new FakeApi();
        var model = new SocialContributionsViewModel(api, Company, false, action => action(), _ => { });
        await model.Load();
        model.StartAdding();
        Assert.False(model.IsAdding);
        Assert.Empty(model.EditableColumns);
        await model.WriteCell(model.Rows[0], "Amount", "1");
        model.Selected = model.Rows[0];
        await model.Delete();
        Assert.Empty(api.Saved);
        Assert.Null(api.Deleted);
    }

    private sealed class Clock(int year, int month, int day) : TimeProvider
    {
        public override DateTimeOffset GetUtcNow() => new(year, month, day, 12, 0, 0, TimeSpan.Zero);
    }

    private static async Task<(SocialContributionsViewModel Model, List<string> Messages)> Open(FakeApi api)
    {
        var messages = new List<string>();
        var model = new SocialContributionsViewModel(api, Company, true, async action =>
        {
            try { await action(); }
            catch (Exception error) when (error is ArgumentException or HttpRequestException) { messages.Add(error.Message); }
        }, messages.Add, time: new Clock(2026, 12, 26));
        await model.Load();
        return (model, messages);
    }

    private static SocialContributionResponse Paid(int id, int period, DateOnly paidOn, string kind, decimal amount) => new(id, period, paidOn, kind, amount, null, null, "AAE=");

    [Fact]
    public async Task Duplicate_AddsNextFreeMonthAndGoesOn()
    {
        var api = new FakeApi(Paid(1, 202609, new(2026, 10, 20), SocialContributionKinds.Health, 830.58m), Paid(2, 202609, new(2026, 10, 15), SocialContributionKinds.Social, 700m),
            Paid(3, 202610, new(2026, 11, 20), SocialContributionKinds.Health, 830.58m));
        var (model, messages) = await Open(api);
        Assert.False(model.CanDuplicate);
        model.Marked = [.. model.Rows.Where(x => x.Item.Period == 202609)];
        Assert.True(model.CanDuplicate); Assert.False(model.CanDelete);
        await model.Duplicate();
        // Zdrowotna za październik już jest, więc następna wolna to listopad; termin 20.12 (niedziela) przechodzi na 21.12.
        Assert.Equal([(202611, new DateOnly(2026, 12, 21), 830.58m), (202610, new DateOnly(2026, 11, 15), 700m)], api.Saved.Select(x => (x.Period, x.PaidOn!.Value, x.Amount!.Value)));
        Assert.Equal([202610, 202611], model.Marked.Cast<SocialContributionRow>().Select(x => x.Item.Period).Order());
        model.Selected = model.Rows.Single(x => x.Item.Period == 202611);
        await model.Duplicate();
        Assert.Equal(2, api.Saved.Count);
        Assert.Contains("20.01.2027", messages[^1]);
    }

    [Fact]
    public async Task Range_UsesSuggestedAmountAndSkipsExistingMonths()
    {
        var api = new FakeApi(Paid(1, 202603, new(2026, 4, 20), SocialContributionKinds.Health, 830.58m));
        var (model, messages) = await Open(api);
        model.StartAdding();
        Assert.Equal(("11.2026", "21.12.2026", ""), (model.NewPeriod, model.NewPaidOn, model.NewAmount)); // bez wcześniejszych społecznych kwoty nie zgadujemy
        model.NewKind = SocialContributionsViewModel.Kinds.Single(x => x.Code == SocialContributionKinds.Health);
        Assert.Equal((ZusContributions.LumpSumMiddle, 830.58m), (model.NewSuggestion.Code, DocumentText.Decimal(model.NewAmount, "Kwota")));
        model.NewPeriod = "01.2026"; model.NewPeriodTo = "05.2026";
        Assert.Equal("20.02.2026", model.NewPaidOn);
        await model.Add();
        Assert.Equal([(202601, new DateOnly(2026, 2, 20)), (202602, new(2026, 3, 20)), (202604, new(2026, 5, 20)), (202605, new(2026, 6, 22))], api.Saved.Select(x => (x.Period, x.PaidOn!.Value)));
        Assert.All(api.Saved, x => Assert.Equal(830.58m, x.Amount));
        Assert.Contains("03.2026", messages[^1]);
        Assert.False(model.IsAdding);

        // Zakres sięgający przyszłej zapłaty nie zapisuje niczego.
        model.StartAdding();
        model.NewAmount = "100"; model.NewPeriodTo = "12.2026";
        await model.Add();
        Assert.Equal(4, api.Saved.Count);
        Assert.True(model.IsAdding);
    }

    [Fact]
    public async Task Suggestion_FollowsMonthAndGivesWayToOwnAmount()
    {
        var (model, _) = await Open(new FakeApi());
        model.StartAdding();
        model.NewSuggestion = model.Suggestions.Single(x => x.Code == ZusContributions.FullSick);
        Assert.Equal(1788.29m, DocumentText.Decimal(model.NewAmount, "Kwota"));
        model.NewPeriod = "01.2027";
        Assert.Equal(1904.66m, DocumentText.Decimal(model.NewAmount, "Kwota"));
        model.NewPeriod = "01.2028";
        Assert.Equal("", model.NewAmount);
        model.NewPeriod = "06.2026";
        model.NewSuggestion = model.Suggestions[^1];
        model.NewAmount = "500";
        Assert.Null(model.NewSuggestion.Code);
        model.NewPaidOn = "05.07.2026"; model.NewPeriod = "07.2026";
        Assert.Equal(("500", "05.07.2026"), (model.NewAmount, model.NewPaidOn));
    }

    [Fact]
    public async Task LostAnswer_IsRepeatedWithTheSameKey()
    {
        var api = new FakeApi { LoseAnswers = 1 };
        var (model, _) = await Open(api);
        model.Marked = [model.Rows[0]];
        // 11.2026 → 12.2026 byłoby w przyszłości, więc próba na dodaniu z panelu.
        model.StartAdding();
        model.NewPeriod = "10.2026"; model.NewAmount = "100";
        await model.Add();
        Assert.True(model.IsAdding);
        await model.Add();
        Assert.Equal(2, api.Saved.Count);
        Assert.Equal(api.Saved[0], api.Saved[1]);
    }

    [Fact]
    public async Task CtrlEnter_WritesToAllMarkedRows()
    {
        var api = new FakeApi(Paid(1, 202609, new(2026, 10, 20), SocialContributionKinds.Health, 1m), Paid(2, 202610, new(2026, 11, 20), SocialContributionKinds.Health, 2m),
            Paid(3, 202611, new(2026, 12, 21), SocialContributionKinds.Health, 3m));
        var (model, _) = await Open(api);
        model.Marked = [.. model.Rows.Where(x => x.Item.Id != 3)];
        await model.WriteCell(model.Rows.Single(x => x.Item.Id == 1), "Amount", "830,58", true);
        Assert.All(api.Saved, x => Assert.Equal(830.58m, x.Amount));
        Assert.Equal(2, api.Saved.Count);
        Assert.Equal(2, model.Marked.Count);
    }

    internal sealed class FakeApi : IVatowiecApiClient
    {
        public FakeApi(params SocialContributionResponse[] rows) { if (rows.Length > 0) items = [.. rows]; }
        public int LoseAnswers;
        public readonly List<SocialContributionRequest> Saved = [];
        public (int Id, string RowVersion)? Deleted;
        private readonly List<SocialContributionResponse> items = [new(1, 202611, new DateOnly(2026, 12, 8), SocialContributionKinds.Health, 500m, null, null, "AAE=")];
        private int version = 1;

        public Task<SocialContributionResponse[]> SocialContributions(Guid companyId, int? year) => Task.FromResult(items.ToArray());
        public Task<SocialContributionResponse> SaveSocialContribution(Guid companyId, int? id, SocialContributionRequest value)
        {
            Saved.Add(value);
            if (LoseAnswers-- > 0) throw new HttpRequestException("Utracono odpowiedź.");
            var saved = new SocialContributionResponse(id ?? items.Max(x => x.Id) + 1, value.Period, value.PaidOn!.Value, value.Kind!, value.Amount!.Value,
                value.PersonName, value.Notes, Convert.ToBase64String([0, (byte)++version]));
            items.RemoveAll(x => x.Id == saved.Id);
            items.Add(saved);
            return Task.FromResult(saved);
        }
        public Task DeleteSocialContribution(Guid companyId, int id, string rowVersion) { Deleted = (id, rowVersion); items.RemoveAll(x => x.Id == id); return Task.CompletedTask; }

        public Task<SessionResponse> Login(string userName, string password) => throw new NotSupportedException();
        public Task<CompanyResponse[]> Companies() => throw new NotSupportedException();
        public Task<CompanyProfileResponse> Profile(Guid companyId) => throw new NotSupportedException();
        public Task<ContractorResponse> Contractor(Guid companyId, int id) => throw new NotSupportedException();
        public Task<ContractorResponse> SaveContractor(Guid companyId, ContractorWriteRequest value, bool isNew) => throw new NotSupportedException();
        public Task Logout() => throw new NotSupportedException();
        public Task<ContractorResponse[]> Contractors(Guid companyId, string? search = null, string? country = null, bool? active = null, int offset = 0, int limit = 50) => throw new NotSupportedException();
        public void Dispose() { }
    }
}

public sealed partial class DesktopTests
{
    [RealSecurityUiFact]
    public Task SocialContributions_SuggestDuplicateAndMark_InRealWindow()
    {
        var api = new FakeApi { Permissions = ["ViewProfile", "ViewContractors", "ViewDocuments", "EditDocuments"] };
        return InRealWindow(api, "operator", async (window, model) =>
        {
            model.SelectedCompany = model.Companies[0]; await model.OpenCompany();
            await model.OpenSocialContributions();
            var rows = await Shown<ListBox>(window, "SocialContributions");
            await Until(() => rows.ItemCount == 2);
            Click(window, "SocialContributionAdd");
            var choice = await Shown<ComboBox>(window, "SocialContributionSuggestion");
            var screen = model.SocialContributions!;
            screen.NewPeriod = "05.2026"; screen.NewPeriodTo = "06.2026";
            choice.SelectedIndex = 1;
            await Until(() => screen.NewSuggestion.Code == ZusContributions.FullSick && screen.NewAmount.Length > 0);
            Snapshot(window, "skladki-dodawanie");
            Click(window, "SocialContributionSave");
            await Until(() => rows.ItemCount == 4 && !screen.IsAdding);
            Assert.Equal(2, rows.SelectedItems!.Count);
            screen.Selected = screen.Rows.Single(x => x.Item is { Period: 202606, Kind: SocialContributionKinds.Social });
            await Until(() => rows.SelectedItems!.Count == 1);
            Click(window, "SocialContributionDuplicate");
            await Until(() => rows.ItemCount == 5);
            Click(window, "SocialContributionDuplicate");
            await Until(() => rows.ItemCount == 6);
            Assert.Equal((202608, 202608), (Assert.IsType<SocialContributionRow>(rows.SelectedItem).Item.Period, screen.Selected!.Item.Period));
            Snapshot(window, "skladki-powiel");
        });
    }

    private sealed partial class FakeApi
    {
        public readonly SocialContributionsDesktopTests.FakeApi Contributions = new(
            new(1, 202604, new DateOnly(2026, 5, 20), SocialContributionKinds.Social, 1788.29m, null, null, "AAE="),
            new(2, 202604, new DateOnly(2026, 5, 20), SocialContributionKinds.Health, 830.58m, null, null, "AAE="));
        public Task<SocialContributionResponse[]> SocialContributions(Guid companyId, int? year) => Contributions.SocialContributions(companyId, year);
        public Task<SocialContributionResponse> SaveSocialContribution(Guid companyId, int? id, SocialContributionRequest value) => Contributions.SaveSocialContribution(companyId, id, value);
        public Task DeleteSocialContribution(Guid companyId, int id, string rowVersion) => Contributions.DeleteSocialContribution(companyId, id, rowVersion);
    }
}
