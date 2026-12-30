using Vatowiec.Desktop.Services;
using Vatowiec.Desktop.ViewModels;
using Vatowiec.SharedContracts;

namespace Vatowiec.Tests;

// ADR-082 §5: ekran DOKUMENTY → Księga przychodów i rozchodów — okres, sumy i uwaga o formie, zmiana w komórce (cały wpis
// z wersją, jedno pole), wycofanie, „Dokumenty do ujęcia” z wpisem zbiorczym i powodem pominięcia, brak zapisów bez prawa.
// Atrapa API, bez sieci; dane fikcyjne.
public sealed class KpirDesktopTests
{
    private static readonly Guid Company = Guid.NewGuid();

    [Fact]
    public async Task EntriesTotalsCellEditAndWithdraw()
    {
        var api = new FakeApi();
        var messages = new List<string>();
        var model = new KpirViewModel(api, Company, true, action => action(), messages.Add, today: new DateOnly(2026, 12, 14));
        await model.Load();
        Assert.Equal((202611, 202611), api.Months[^1]);
        var row = Assert.Single(model.Rows);
        Assert.Equal((1, "11.2026", 1000m, 1000m), (row.Cell("Lp"), row.Cell("Period"), row.Cell("SalesRevenue"), row.Cell("TotalRevenue")));
        Assert.Equal("Wpisy: 1", model.CountText);
        Assert.Equal([1000m, 1000m], model.Totals!.Groups[0].Single(x => x.IsTotal).Values);
        Assert.True(model.HasNotice);

        await model.WriteCell(row, "OtherExpenses", "123,45");
        var (id, update) = api.Updated[^1];
        Assert.Equal((1, "AAE=", 123.45m, 1000m), (id, update.RowVersion, update.Entry.OtherExpenses!.Value, update.Entry.SalesRevenue!.Value));
        Assert.Equal("Zapisano zmianę wpisu księgi.", messages[^1]);
        await model.WriteCell(model.Rows[0], "EventDate", "3.11.2026");
        Assert.Equal(new DateOnly(2026, 11, 3), api.Updated[^1].Value.Entry.EventDate);
        await model.WriteCell(model.Rows[0], "Period", "12.2026");
        Assert.Equal(202612, api.Updated[^1].Value.Entry.Period);
        Assert.Contains("przeniesiony", messages[^1]);
        Assert.Throws<ArgumentException>(() => KpirViewModel.Changed(row.Item.Entry, "TotalRevenue", "1"));
        Assert.DoesNotContain("TotalRevenue", model.EditableColumns);

        await model.Period.Previous();
        Assert.Equal((202610, 202610), api.Months[^1]);
        await model.Period.Next();
        Assert.Empty(model.Rows);
        await model.Period.Next();
        Assert.Equal((202612, 202612), api.Months[^1]);
        model.Current = model.Rows[0];
        await model.Withdraw();
        Assert.Equal(1, api.Withdrawn!.Value.Id);
        Assert.Empty(model.Rows);
    }

    [Fact]
    public async Task PendingBatchShowsSkippedReason()
    {
        var api = new FakeApi();
        var messages = new List<string>();
        var model = new KpirViewModel(api, Company, true, action => action(), messages.Add, today: new DateOnly(2026, 12, 14));
        await model.Load();
        model.View = KpirViewModel.Views.Single(x => x.Code == "Pending");
        Assert.True(model.ShowPending);
        Assert.Equal(2, model.PendingRows.Length);
        Assert.False(model.CanBook);
        model.SelectAllPending(true);
        Assert.True(model.CanBook);
        Assert.Contains("zaznaczone: 2", model.CountText);
        await model.BookSelected();
        Assert.Equal([10, 11], api.Batches.Single());
        var left = Assert.Single(model.PendingRows);
        Assert.Equal("pominięty — Przypisz kategorię księgową pozycjom: Usługa.", left.Cell("State"));
        Assert.Contains("pominięto 1", messages[^1]);
        model.CurrentPending = left;
        Assert.Equal(11, model.DocumentToOpen);
        Assert.Equal("Zakup", left.Cell("Direction"));
    }

    // Przegląd 98c977d, R28: „Odznacz” odznacza też wiersze ukryte przez filtr; R27: zapis podaje wersję dokumentu z listy.
    [Fact]
    public async Task Pending_UnselectCoversHiddenRows_AndSendsSeenVersions()
    {
        var api = new FakeApi();
        TableFilter[] filter = [];
        var model = new KpirViewModel(api, Company, true, action => action(), _ => { }, filters: id => id == KpirViewModel.PendingTableId ? filter : [], today: new DateOnly(2026, 12, 14));
        await model.Load();
        model.View = KpirViewModel.Views.Single(x => x.Code == "Pending");
        model.SelectAllPending(true);
        filter = [new("Number", Values: ["FZ/9"])];
        await model.ArrangePending();
        Assert.Single(model.PendingRows);
        model.SelectAllPending(false);
        Assert.False(model.CanBook);
        model.SelectAllPending(true);
        await model.BookSelected();
        Assert.Equal([11], api.Batches.Single());
        Assert.Equal([(11, "v11")], api.Seen.Select(x => (x.DocumentId, x.RowVersion)));
    }

    [Fact]
    public async Task WithoutPermissionNothingIsSent()
    {
        var api = new FakeApi();
        var model = new KpirViewModel(api, Company, false, action => action(), _ => { }, today: new DateOnly(2026, 12, 14));
        await model.Load();
        Assert.Empty(model.EditableColumns);
        await model.WriteCell(model.Rows[0], "Notes", "x");
        model.Current = model.Rows[0];
        Assert.False(model.CanWithdraw);
        await model.Withdraw();
        model.View = KpirViewModel.Views[1];
        model.SelectAllPending(true);
        await model.BookSelected();
        Assert.Empty(api.Updated);
        Assert.Null(api.Withdrawn);
        Assert.Empty(api.Batches);
    }

    // ADR-089 §5: pole własne w komórce nie zmienia wpisu księgi (bez nowej wersji).
    [Fact]
    public async Task OwnFieldCell_IsSavedSeparately()
    {
        var api = new FakeApi();
        api.Own.Fields = [JpkSchemaFixture.Bonus];
        var messages = new List<string>();
        var model = new KpirViewModel(api, Company, true, action => action(), messages.Add, today: new DateOnly(2026, 12, 14));
        await model.Load();
        Assert.Contains("Own:premia", model.EditableColumns);
        await model.WriteCell(model.Rows[0], "Own:premia", "12,5");
        Assert.Equal((12.5m, 0, "Zapisano pole własne wpisu księgi."), (model.Rows[0].Cell("Own:premia"), api.Updated.Count, messages[^1]));
        await Assert.ThrowsAsync<ArgumentException>(() => model.WriteCell(model.Rows[0], "Own:premia", "dużo"));
        Assert.Single(api.Own.Saves);
    }

    private sealed class FakeApi : IVatowiecApiClient
    {
        public readonly OwnFieldFake Own = new();
        public Task<OwnFieldsResponse> OwnFields(Guid companyId, string place, int? recordId = null, int? contractorId = null) => Own.Read(place, recordId);
        public Task<OwnFieldsResponse> SaveOwnFields(Guid companyId, string place, int recordId, OwnValuesRequest value) => Own.Save(place, recordId, value);
        public readonly List<(int From, int To)> Months = [];
        public readonly List<(int Id, KpirUpdateRequest Value)> Updated = [];
        public readonly List<int[]> Batches = [];
        public PendingDocumentSeen[] Seen = [];
        public (int Id, string RowVersion)? Withdrawn;
        private readonly List<KpirEntryItem> entries = [new(1, 10, new KpirEntryDraft(202611, new DateOnly(2026, 11, 28), ProofNumber: "FS 1/2026",
            CounterpartyName: "Fikcyjna Sp. z o.o.", Description: "Usługa", SalesRevenue: 1000m), "AAE=", 1, "FS")];
        private readonly List<KpirPendingDocument> pending =
        [
            new(10, "FS", "FS 2/2026", new DateOnly(2026, 11, 20), new DateOnly(2026, 11, 20), "Sale", "Fikcyjna Sp. z o.o.", 100m, 123m),
            new(11, "FZ", "FZ/9", new DateOnly(2026, 11, 2), new DateOnly(2026, 11, 4), "Purchase", "Dostawca fikcyjny", 50m, 61.5m, "v11")
        ];
        private int version = 1;

        public Task<KpirMonthResponse> KpirMonth(Guid companyId, int from, int to)
        {
            Months.Add((from, to));
            var list = entries.Where(x => x.Entry.Period >= from && x.Entry.Period <= to).ToArray();
            var totals = KpirTotals.Of(list.Select(x => x.Entry));
            return Task.FromResult(new KpirMonthResponse(from, list, totals, totals, null, "Nie ustalono formy opodatkowania na: 11.2026 (Ustawienia firmy → Podatki).", to));
        }

        public Task<KpirEntryItem> UpdateKpirEntry(Guid companyId, int id, KpirUpdateRequest value)
        {
            Updated.Add((id, value));
            var saved = new KpirEntryItem(id, 10, value.Entry, Convert.ToBase64String([0, (byte)++version]), 1, "FS");
            entries.RemoveAll(x => x.Id == id);
            entries.Add(saved);
            return Task.FromResult(saved);
        }

        public Task<KpirDocumentEntries> WithdrawKpirEntry(Guid companyId, int id, string rowVersion)
        {
            Withdrawn = (id, rowVersion);
            entries.RemoveAll(x => x.Id == id);
            return Task.FromResult(new KpirDocumentEntries(10, []));
        }

        public Task<KpirPendingDocument[]> KpirPending(Guid companyId, int from, int to) => Task.FromResult(pending.ToArray());

        public Task<KpirBatchResponse> KpirBatch(Guid companyId, KpirBatchRequest value)
        {
            Batches.Add(value.DocumentIds);
            Seen = value.Seen ?? [];
            pending.RemoveAll(x => x.DocumentId == 10);
            return Task.FromResult(new KpirBatchResponse(1, [new(11, "FZ/9", "Przypisz kategorię księgową pozycjom: Usługa.")]));
        }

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
