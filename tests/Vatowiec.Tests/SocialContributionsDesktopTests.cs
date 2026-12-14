using Vatowiec.Desktop.Services;
using Vatowiec.Desktop.ViewModels;
using Vatowiec.SharedContracts;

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

    private sealed class FakeApi : IVatowiecApiClient
    {
        public readonly List<SocialContributionRequest> Saved = [];
        public (int Id, string RowVersion)? Deleted;
        private readonly List<SocialContributionResponse> items = [new(1, 202611, new DateOnly(2026, 12, 8), SocialContributionKinds.Health, 500m, null, null, "AAE=")];
        private int version = 1;

        public Task<SocialContributionResponse[]> SocialContributions(Guid companyId, int? year) => Task.FromResult(items.ToArray());
        public Task<SocialContributionResponse> SaveSocialContribution(Guid companyId, int? id, SocialContributionRequest value)
        {
            Saved.Add(value);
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
