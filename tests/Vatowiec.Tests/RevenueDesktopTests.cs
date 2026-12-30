using Vatowiec.Desktop.Services;
using Vatowiec.Desktop.ViewModels;
using Vatowiec.SharedContracts;

namespace Vatowiec.Tests;

// ADR-085 §5: ekran DOKUMENTY → Ewidencja przychodów (sumy według stawek, zmiana w komórce, wpis bez dokumentu, wpis zbiorczy)
// i zakładka „Ewidencja przychodów” dokumentu. Atrapa API, bez sieci; dane fikcyjne.
public sealed class RevenueDesktopTests
{
    private static readonly Guid Company = Guid.NewGuid();
    private static readonly DateOnly Today = new(2026, 12, 14);

    private static (RevenueViewModel Model, RevenueFakeApi Api, List<string> Messages) Create(bool canEdit = true)
    {
        var api = new RevenueFakeApi();
        var messages = new List<string>();
        return (new RevenueViewModel(api, Company, canEdit, action => action(), messages.Add, today: Today), api, messages);
    }

    private static string Plain(string text) => text.Replace('\u00a0', ' ').Replace('\u202f', ' ');

    [Fact]
    public async Task EntriesShowTotalsByRate_AndCellEditSendsWholeEntry()
    {
        var (model, api, messages) = Create();
        await model.Load();
        Assert.Equal((202611, 202611), api.Months[^1]);
        var row = Assert.Single(model.Rows);
        Assert.Equal((1, "11.2026", 1_000m, 1_200m), (row.Cell("Lp"), row.Cell("Period"), row.Cell("Rate85"), row.Cell("Total")));
        Assert.Equal((200m, null), (row.Cell("Rate30"), row.Cell("Rate120")));
        Assert.Contains("przychód 1 200,00 zł · 8,5% 1 000,00 · 3% 200,00", Plain(model.TotalsText));
        Assert.Equal("Wpisy: 1", model.CountText);

        await model.WriteCell(row, "Rate120", "50,5");
        var (id, update) = api.Updated[^1];
        Assert.Equal((1, "v1", 1_250.5m, 50.5m), (id, update.RowVersion, update.Entry.Total, update.Entry.Amount(12m)!.Value));
        await model.WriteCell(model.Rows[0], "Rate30", "");
        Assert.Null(api.Updated[^1].Value.Entry.Amount(3m));
        await model.WriteCell(model.Rows[0], "RevenueDate", "3.11.2026");
        Assert.Equal(new DateOnly(2026, 11, 3), api.Updated[^1].Value.Entry.RevenueDate);
        await model.WriteCell(model.Rows[0], "Period", "12.2026");
        Assert.Contains("przeniesiony", messages[^1]);
        Assert.Empty(model.Rows);
        Assert.DoesNotContain("Total", model.EditableColumns);
        Assert.Throws<ArgumentException>(() => RevenueViewModel.Changed(row.Item.Entry, "Total", "1"));

        await model.Period.Next();
        model.Current = Assert.Single(model.Rows);
        await model.Withdraw();
        Assert.Equal(1, api.Withdrawn);
        Assert.Empty(model.Rows);
    }

    [Fact]
    public async Task EntryWithoutDocument_IsCheckedBeforeSending()
    {
        var (model, api, _) = Create();
        await model.Load();
        model.StartAdding();
        Assert.True(model.IsAdding);
        Assert.False(model.HasDraft);
        LedgerFieldEdit Field(string column) => model.NewEntry!.Fields.Single(x => x.Column == column);
        Assert.Equal("30.11.2026", Field("RevenueDate").Text); // ostatni dzień pokazanego miesiąca
        Field("Rate55").Text = "4 321,09";
        Assert.True(model.HasDraft);
        await Assert.ThrowsAsync<ArgumentException>(model.Add); // brak numeru dowodu
        Assert.Empty(api.Created);
        Field("ProofNumber").Text = "RF 11/2026";
        await model.Add();
        var created = Assert.Single(api.Created);
        Assert.Equal((202611, "RF 11/2026", 4_321.09m, KpirEntryKinds.Manual), (created.Entry.Period, created.Entry.ProofNumber, created.Entry.Amount(5.5m)!.Value, created.Entry.EntryKind));
        Assert.NotEqual(Guid.Empty, created.OperationId);
        Assert.False(model.IsAdding);
    }

    [Fact]
    public async Task PendingBatch_ShowsProposedRatesAndSkippedReason()
    {
        var (model, api, messages) = Create();
        await model.Load();
        model.View = RevenueViewModel.Views[1];
        Assert.Equal(3, model.PendingRows.Length);
        Assert.Equal("8,5% (stawka podstawowa)", model.PendingRows[0].Cell("Rates"));
        model.SelectAllPending(true);
        Assert.Equal([true, true, false], model.PendingRows.Select(x => x.Selected)); // wstrzymany dokument zostaje bez zaznaczenia
        await model.BookSelected();
        Assert.Equal([10, 11], api.Batches.Single());
        Assert.Contains("zapisano 1 dok. (w tym 1 ze stawką podstawową firmy), pominięto 1", messages[^1]);
        Assert.Equal("pominięty — Dokument zmieniono.", model.PendingRows.Single(x => x.Item.DocumentId == 11).Cell("State"));
        model.CurrentPending = model.PendingRows[^1];
        Assert.Equal(12, model.DocumentToOpen);
    }

    [Fact]
    public async Task WithoutPermissionNothingIsSent()
    {
        var (model, api, _) = Create(canEdit: false);
        await model.Load();
        Assert.Empty(model.EditableColumns);
        await model.WriteCell(model.Rows[0], "Notes", "x");
        model.Current = model.Rows[0];
        await model.Withdraw();
        model.StartAdding();
        Assert.False(model.IsAdding);
        Assert.Equal((0, 0, 0), (api.Updated.Count, api.Created.Count, api.Withdrawn));
    }

    [Fact]
    public async Task DocumentTab_ProposalWithCorrectedRate_IsSaved()
    {
        var api = new RevenueFakeApi();
        var messages = new List<string>();
        var model = new DocumentRevenueViewModel(api, Company, 10, true, action => action(), messages.Add, new DateOnly(2026, 11, 20));
        await model.Apply(new RevenueDocumentEntries(10, [], true));
        Assert.True(model.KeepsRecords);
        await model.Propose();
        var draft = Assert.Single(model.ProposalEntries);
        Assert.Equal("1 000,00", Plain(draft.Fields.Single(x => x.Column == "Rate85").Text));
        draft.Fields.Single(x => x.Column == "Rate85").Text = "";
        draft.Fields.Single(x => x.Column == "Rate150").Text = "1000";
        Assert.Contains("1 000,00", Plain(draft.Totals));
        await model.SaveProposal();
        var entry = Assert.Single(api.Saved!.Entries);
        Assert.Equal(("DV", 15m, 1_000m), (api.Saved.DocumentRowVersion, Assert.Single(entry.Amounts!).Rate, entry.Total));
        Assert.Single(model.Entries);
        Assert.Contains("Zapisano wpis w ewidencji przychodów", messages[^1]);
    }

    [Fact]
    public void RateColumns_MatchTableDefinition()
    {
        var columns = TableCatalog.RevenueEntries.Columns.Select(x => x.Id).ToHashSet();
        Assert.All(RevenueRecordRules.RateColumns.Keys, x => Assert.Contains(x, columns));
        Assert.Equal(columns.Count(x => x.StartsWith("Rate", StringComparison.Ordinal)), RevenueRecordRules.Rates.Length);
        foreach (var id in new[] { RevenueViewModel.TableId, RevenueViewModel.PendingTableId })
        {
            var definition = TableCatalog.Find(id)!;
            Assert.Equal(definition.Columns.Length, definition.Columns.Select(x => x.Id).Distinct().Count());
            Assert.Equal(definition.Columns.Length, definition.Columns.Select(x => x.Order).Distinct().Count());
        }
    }
}

// Atrapa API ewidencji: jeden wpis w listopadzie 2026 i trzy dokumenty do ujęcia, w pamięci.
internal sealed class RevenueFakeApi : IVatowiecApiClient
{
    public readonly OwnFieldFake Own = new();
    public Task<OwnFieldsResponse> OwnFields(Guid companyId, string place, int? recordId = null, int? contractorId = null) => Own.Read(place, recordId);
    public Task<OwnFieldsResponse> SaveOwnFields(Guid companyId, string place, int recordId, OwnValuesRequest value) => Own.Save(place, recordId, value);
    public RevenueEntryItem[] DocumentEntries = [];
    public readonly List<(int From, int To)> Months = [];
    public readonly List<(int Id, RevenueUpdateRequest Value)> Updated = [];
    public readonly List<RevenueCreateRequest> Created = [];
    public readonly List<int[]> Batches = [];
    public RevenueSaveRequest? Saved;
    public int Withdrawn;
    private readonly List<RevenueEntryItem> entries = [new(1, 10, new RevenueEntryDraft(202611, new DateOnly(2026, 11, 28), [new(8.5m, 1_000), new(3, 200)],
        new DateOnly(2026, 12, 1), ProofNumber: "FS 1/2026", CounterpartyTaxId: "NIP-FIKCYJNY"), "v1", 1, "FS")];
    private readonly List<RevenuePendingDocument> pending =
    [
        new(10, "FS", "FS 2/2026", new(2026, 11, 20), new(2026, 11, 20), "Fikcyjna Sp. z o.o.", 100, 123, [8.5m], true, null),
        new(11, "FS", "FS 3/2026", new(2026, 11, 21), new(2026, 11, 21), "Fikcyjna Sp. z o.o.", 200, 246, [3m], false, null),
        new(12, "FS", "FS 4/2026", new(2026, 11, 22), new(2026, 11, 22), "Fikcyjna Sp. z o.o.", 300, 369, [], false, "Brak stawki ryczałtu.")
    ];

    public Task<RevenueMonthResponse> RevenueMonth(Guid companyId, int from, int to)
    {
        Months.Add((from, to));
        RevenueEntryItem[] shown = [.. entries.Where(x => x.Entry.Period >= from && x.Entry.Period <= to)];
        return Task.FromResult(new RevenueMonthResponse(from, shown, LumpSumAmount.Sum(shown.SelectMany(x => x.Entry.Amounts!)),
            LumpSumAmount.Sum(entries.Where(x => x.Entry.Period <= to).SelectMany(x => x.Entry.Amounts!)), IncomeTaxForms.LumpSum, null, to, 8.5m));
    }

    public Task<RevenuePendingDocument[]> RevenuePending(Guid companyId, int from, int to) => Task.FromResult(pending.ToArray());

    public Task<RevenueBatchResponse> RevenueBatch(Guid companyId, RevenueBatchRequest value)
    {
        Batches.Add(value.DocumentIds);
        pending.RemoveAll(x => x.DocumentId == 10);
        return Task.FromResult(new RevenueBatchResponse(1, 1, [new(11, "FS 3/2026", "Dokument zmieniono.")]));
    }

    public Task CreateRevenueEntry(Guid companyId, RevenueCreateRequest value) { Created.Add(value); entries.Add(new(2, null, value.Entry, "v1", 2)); return Task.CompletedTask; }

    public Task UpdateRevenueEntry(Guid companyId, int id, RevenueUpdateRequest value)
    {
        Updated.Add((id, value));
        var index = entries.FindIndex(x => x.Id == id);
        entries[index] = entries[index] with { Entry = value.Entry };
        return Task.CompletedTask;
    }

    public Task WithdrawRevenueEntry(Guid companyId, int id, string rowVersion) { Withdrawn = id; entries.RemoveAll(x => x.Id == id); return Task.CompletedTask; }

    public Task<RevenueDocumentEntries> RevenueState(Guid companyId, int documentId) => Task.FromResult(new RevenueDocumentEntries(documentId, DocumentEntries, true));

    public Task<RevenueProposal> RevenuePropose(Guid companyId, int documentId) => Task.FromResult(new RevenueProposal(documentId, "DV",
        [new(202611, new DateOnly(2026, 11, 20), [new(8.5m, 1_000)], new DateOnly(2026, 12, 14), ProofNumber: "FS 2/2026")], [], ["Użyto stawki podstawowej."], 8.5m));

    public Task<RevenueDocumentEntries> RevenueSave(Guid companyId, int documentId, RevenueSaveRequest value)
    {
        Saved = value;
        return Task.FromResult(new RevenueDocumentEntries(documentId, [.. value.Entries.Select((x, i) => new RevenueEntryItem(20 + i, documentId, x, "v1", i + 1, "FS"))], true));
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
