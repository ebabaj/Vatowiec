using Vatowiec.Desktop.Services;
using Vatowiec.Desktop.ViewModels;
using Vatowiec.SharedContracts;

namespace Vatowiec.Tests;

// ADR-082 §4: zakładka „Księga” formularza dokumentu — propozycja z uwagą wstrzymującą nie zapisuje się bez poprawki
// użytkownika, poprawiona propozycja i wpis ręczny idą jednym zapisem z kluczem operacji i wersją dokumentu, poprawa
// zapisanego wpisu wysyła cały wpis z wersją wiersza, bez prawa nic nie jest wysyłane. Atrapa API, dane fikcyjne.
public sealed class DocumentKpirDesktopTests
{
    private static readonly Guid Company = Guid.NewGuid();

    [Fact]
    public async Task BlockedProposalNeedsUserCorrectionBeforeSave()
    {
        var api = new FakeApi
        {
            Proposal = new KpirProposal(7, "DOC=", [new KpirEntryDraft(202611, new DateOnly(2026, 11, 5), ProofNumber: "FS 5/2026", SalesRevenue: 100m)],
                ["Dokument w walucie EUR: kwoty w złotych według kursu z art. 11a ustawy o PIT (dzień poprzedzający) wpisz w księdze ręcznie."], [])
        };
        var messages = new List<string>();
        var model = new DocumentKpirViewModel(api, Company, 7, true, action => action(), messages.Add);
        await model.Load();
        Assert.False(model.HasEntries);
        Assert.True(model.CanPropose);

        await model.Propose();
        Assert.True(model.HasBlocking);
        Assert.False(model.CanWriteManually);
        var draft = Assert.Single(model.ProposalEntries);
        await model.SaveProposal();
        Assert.Empty(api.Saved);
        Assert.Contains("uwagi wstrzymujące", messages[^1]);

        draft.Fields.Single(x => x.Column == "SalesRevenue").Text = "431,20";
        Assert.True(draft.IsChanged);
        Assert.Contains("431,20", draft.Totals);
        await model.SaveProposal();
        var (document, request) = Assert.Single(api.Saved);
        Assert.Equal((7, "DOC=", 431.20m, "FS 5/2026"), (document, request.DocumentRowVersion, request.Entries.Single().SalesRevenue!.Value, request.Entries[0].ProofNumber));
        Assert.NotEqual(Guid.Empty, request.OperationId);
        Assert.Equal("Zapisano wpis w księdze.", messages[^1]);
        Assert.False(model.HasProposal);
        Assert.True(model.HasEntries);
        Assert.False(model.CanPropose);
    }

    [Fact]
    public async Task SavedEntryIsCorrectedWithRowVersionAndWithdrawn()
    {
        var api = new FakeApi();
        api.Entries.Add(new KpirEntryItem(3, 7, new KpirEntryDraft(202611, new DateOnly(2026, 11, 5), ProofNumber: "FZ 1", OtherExpenses: 50m), "AAE=", 4));
        var messages = new List<string>();
        var model = new DocumentKpirViewModel(api, Company, 7, true, action => action(), messages.Add);
        await model.Load();
        var row = Assert.Single(model.Entries);
        Assert.StartsWith("Lp. 4", row.Title);
        await model.SaveEntry(row);
        Assert.Empty(api.Updated);

        row.Fields.Single(x => x.Column == "Notes").Text = "zapłacono gotówką";
        row.Fields.Single(x => x.Column == "Period").Text = "12.2026";
        await model.SaveEntry(row);
        var (id, update) = Assert.Single(api.Updated);
        Assert.Equal((3, "AAE=", "zapłacono gotówką", 202612, 50m), (id, update.RowVersion, update.Entry.Notes, update.Entry.Period, update.Entry.OtherExpenses!.Value));
        Assert.Contains("12.2026", messages[^1]);
        Assert.False(model.Entries.Single().IsChanged);

        model.Entries[0].Fields.Single(x => x.Column == "EventDate").Text = "";
        await model.SaveEntry(model.Entries[0]);
        Assert.Single(api.Updated);
        Assert.Contains("Data zdarzenia", messages[^1]);
        model.Undo(model.Entries[0]);
        Assert.False(model.Entries[0].IsChanged);

        await model.Withdraw(model.Entries[0]);
        Assert.Equal(3, api.Withdrawn);
        Assert.False(model.HasEntries);
    }

    [Fact]
    public async Task ManualEntryWhenProgramHasNoProposal()
    {
        var api = new FakeApi { Proposal = new KpirProposal(7, "DOC=", [], ["Dokument nie ma pozycji — dodaj pozycje z kategorią księgową (kolumną księgi)."], []) };
        var messages = new List<string>();
        var model = new DocumentKpirViewModel(api, Company, 7, true, action => action(), messages.Add, new DateOnly(2026, 10, 30));
        await model.Load();
        await model.Propose();
        Assert.True(model.CanWriteManually);
        Assert.False(model.CanSaveProposal);
        model.WriteManually();
        var draft = Assert.Single(model.ProposalEntries);
        Assert.Equal(("10.2026", "30.10.2026"), (draft.Fields[0].Text, draft.Fields[1].Text));
        await model.SaveProposal();
        Assert.Empty(api.Saved);
        Assert.Contains("bez żadnej kwoty", messages[^1]);

        draft.Fields.Single(x => x.Column == "OtherExpenses").Text = "12,5";
        draft.Fields.Single(x => x.Column == "Description").Text = "Opłata pocztowa";
        await model.SaveProposal();
        var entry = Assert.Single(api.Saved).Value.Entries.Single();
        Assert.Equal((KpirEntryKinds.Manual, 202610, 12.5m, "Opłata pocztowa"), (entry.EntryKind, entry.Period, entry.OtherExpenses!.Value, entry.Description));
    }

    [Fact]
    public async Task WithoutPermissionNothingIsSent()
    {
        var api = new FakeApi { Proposal = new KpirProposal(7, "DOC=", [new KpirEntryDraft(202611, new DateOnly(2026, 11, 5), SalesRevenue: 1m)], [], []) };
        api.Entries.Add(new KpirEntryItem(3, 7, new KpirEntryDraft(202611, new DateOnly(2026, 11, 5), SalesRevenue: 1m), "AAE=", 1));
        var model = new DocumentKpirViewModel(api, Company, 7, false, action => action(), _ => { });
        await model.Load();
        Assert.False(model.CanPropose);
        Assert.False(model.Entries[0].IsEditable);
        await model.Propose();
        model.Entries[0].Fields.Single(x => x.Column == "Notes").Text = "x";
        await model.SaveEntry(model.Entries[0]);
        await model.Withdraw(model.Entries[0]);
        Assert.Equal(0, api.Proposed);
        Assert.Empty(api.Updated);
        Assert.Null(api.Withdrawn);
    }

    private sealed class FakeApi : IVatowiecApiClient
    {
        public readonly List<KpirEntryItem> Entries = [];
        public readonly List<(int Document, KpirSaveRequest Value)> Saved = [];
        public readonly List<(int Id, KpirUpdateRequest Value)> Updated = [];
        public KpirProposal? Proposal;
        public int Proposed;
        public int? Withdrawn;
        private int next = 10;

        public Task<KpirDocumentEntries> KpirState(Guid companyId, int documentId) => Task.FromResult(new KpirDocumentEntries(documentId, [.. Entries]));

        public Task<KpirProposal> KpirPropose(Guid companyId, int documentId)
        {
            Proposed++;
            return Task.FromResult(Proposal!);
        }

        public Task<KpirDocumentEntries> KpirSave(Guid companyId, int documentId, KpirSaveRequest value)
        {
            Saved.Add((documentId, value));
            foreach (var entry in value.Entries) Entries.Add(new KpirEntryItem(next++, documentId, entry, "AAI=", Entries.Count + 1));
            return KpirState(companyId, documentId);
        }

        public Task<KpirEntryItem> UpdateKpirEntry(Guid companyId, int id, KpirUpdateRequest value)
        {
            Updated.Add((id, value));
            var index = Entries.FindIndex(x => x.Id == id);
            Entries[index] = Entries[index] with { Entry = value.Entry, RowVersion = "AAM=" };
            return Task.FromResult(Entries[index]);
        }

        public Task<KpirDocumentEntries> WithdrawKpirEntry(Guid companyId, int id, string rowVersion)
        {
            Withdrawn = id;
            Entries.RemoveAll(x => x.Id == id);
            return KpirState(companyId, 7);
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
