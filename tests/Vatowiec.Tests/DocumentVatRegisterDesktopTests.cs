using Vatowiec.Desktop.Services;
using Vatowiec.Desktop.ViewModels;
using Vatowiec.SharedContracts;

namespace Vatowiec.Tests;

// ADR-069 krok 3: zakładka „Rejestr VAT” dokumentu — propozycja z datami pozycji, zapis z tym samym kluczem operacji
// przy ponowieniu, zmiana miesiąca i wycofanie, decyzja „rozpatrzono w całości”. Atrapa API, bez serwera.
public sealed class DocumentVatRegisterDesktopTests
{
    private sealed class FakeApi : IVatowiecApiClient
    {
        public readonly List<VatEntryProposalRequest> Proposals = [];
        public readonly List<VatEntrySaveRequest> Saves = [];
        public readonly List<(int Id, VatEntryUpdateRequest Value)> Updates = [];
        public readonly List<int> Withdrawn = [];
        public VatCoverageRequest? Reviewed;
        public bool Batch { get; init; }
        public bool Sent { get; init; }
        private static ApiException Question(string token) => new(409, "Pytanie") { Confirmation = new(token, [new("vat_sent", "Ewidencja za 11.2026 została wysłana.")]) };
        public Task<VatPendingDocument[]> VatPending(Guid companyId, VatPendingRequest value) =>
            Task.FromResult(Enumerable.Range(1, 5).Select(id => new VatPendingDocument(id, "FS", $"FV{id}", null, null, null, null, null, "None", 0, 0)).ToArray());
        public void Dispose() { }
        public Task<SessionResponse> Login(string userName, string password) => throw new NotSupportedException();
        public Task<CompanyResponse[]> Companies() => throw new NotSupportedException();
        public Task<CompanyProfileResponse> Profile(Guid companyId) => throw new NotSupportedException();
        public Task<ContractorResponse> Contractor(Guid companyId, int id) => throw new NotSupportedException();
        public Task<ContractorResponse> SaveContractor(Guid companyId, ContractorWriteRequest value, bool isNew) => throw new NotSupportedException();
        public Task Logout() => throw new NotSupportedException();
        public Task<ContractorResponse[]> Contractors(Guid companyId, string? search = null, string? country = null, bool? active = null, int offset = 0, int limit = 50) => throw new NotSupportedException();

        private static VatRegisterEntryItem Entry(int id, int period) =>
            new(id, "Sale", period, null, null, null, null, [new("K_19", 100), new("K_20", 23)], ["TP"]) { VatRegisterId = 1, VatRegisterName = "Sprzedaż", RowVersion = "AAAAAAAAAAE=" };

        private static VatDocumentRegister State(params VatRegisterEntryItem[] entries) =>
            new(entries, [new("Sale", entries.Length == 0 ? VatCoverageStates.None : VatCoverageStates.Partial, [], null, null)]);

        public Task<DocumentDictionaryRow[]> DocumentDictionaryRows(Guid companyId, string name, string? text = null, int offset = 0, int limit = 1000) =>
            Task.FromResult<DocumentDictionaryRow[]>([new(1, new() { ["Code"] = "SPRZEDAZ", ["Name"] = "Sprzedaż", ["Kind"] = "Sale" }, "AA=="),
                new(2, new() { ["Code"] = "ZAKUP", ["Name"] = "Zakup", ["Kind"] = "Purchase" }, "AA==")]);
        public Task<VatDocumentRegister> VatEntryState(Guid companyId, int documentId) => Task.FromResult(State());
        public Task<VatEntryProposal> VatEntryPropose(Guid companyId, int documentId, VatEntryProposalRequest value)
        {
            Proposals.Add(value);
            return Task.FromResult(new VatEntryProposal(documentId, "DOC=", [new("Sale", 1, 202611, new(2026, 11, 19), null, null, false, [new("K_19", 100)], [], [], [])],
                [new(1, 1, "Usługa", 100, 23, 1, 1, null, new(2026, 12, 1), false, [])], ["Miesiąc według zasad ogólnych."], Batch && documentId == 2 ? ["Brak stawki"] : []));
        }
        public Task<VatDocumentRegister> VatEntrySave(Guid companyId, int documentId, VatEntrySaveRequest value)
        {
            if (Sent && value.Agreement != "zgoda" + documentId) throw Question("zgoda" + documentId);
            Saves.Add(value);
            if (Sent) return Task.FromResult(State(Entry(5, 202611)));
            if (Batch && documentId == 3) throw new ApiException(409, "Konflikt");
            if (Batch && documentId == 4) throw new TaskCanceledException();
            if (!Batch && Saves.Count == 1) throw new ApiException(503, "Utracono połączenie.");
            return Task.FromResult(State(Entry(5, 202611)));
        }
        public Task<VatDocumentRegister> VatEntryUpdate(Guid companyId, int entryId, VatEntryUpdateRequest value)
        {
            if (Sent && value.Agreement != "zgoda") throw Question("zgoda");
            Updates.Add((entryId, value));
            return Task.FromResult(State(Entry(entryId, value.Period)));
        }
        public Task<VatEntryTotals> VatEntryTotals(Guid companyId, VatEntrySearchRequest value) => Task.FromResult(new VatEntryTotals(0, 0, [], 0));
        public Task<VatDocumentRegister> VatEntryWithdraw(Guid companyId, int entryId, string rowVersion, string? agreement = null) { Withdrawn.Add(entryId); return Task.FromResult(State()); }
        public Task<VatDocumentRegister> VatCoverageReview(Guid companyId, int documentId, string register, VatCoverageRequest value)
        {
            Reviewed = value;
            return Task.FromResult(new VatDocumentRegister([], [new("Sale", VatCoverageStates.Reviewed, [], value.Note, "REV=")]));
        }
    }

    private static async Task Run(Func<Task> action, List<string> errors)
    {
        try { await action(); }
        catch (ApiException error) { errors.Add(error.Message); }
    }

    [Fact]
    public async Task Panel_ProposesWithChosenLineDates_RetriesSaveWithSameOperation_ChangesAndWithdraws()
    {
        var api = new FakeApi();
        var messages = new List<string>(); var errors = new List<string>();
        var panel = new DocumentVatRegisterViewModel(api, Guid.NewGuid(), 7, true, action => Run(action, errors), messages.Add);
        await panel.Load();
        Assert.Equal("Sprzedaż: poza ewidencją", panel.CoverageText);
        await panel.LoadRegisters();
        Assert.Equal(new[] { "według rodzaju dokumentu", "Sprzedaż" }, panel.SaleRegisters.Select(x => x.Label));

        await panel.Propose();
        Assert.True(panel.HasProposal);
        Assert.Contains("miesiąc 2026-11", Assert.Single(panel.ProposalEntries).Text);
        Assert.Equal("01.12.2026", Assert.Single(panel.ProposalLines).DateText);
        Assert.True(panel.HasWarnings);
        // Zmiana „Daty do ewidencji” i rejestru trafia do ponownej propozycji; dokument się nie zmienia.
        panel.ProposalLines[0].DateText = "19.11.2026";
        panel.SaleRegister = panel.SaleRegisters[1];
        panel.SalePeriod = "2026-11";
        await panel.Propose();
        var request = api.Proposals[^1];
        Assert.Equal((1, new DateOnly(2026, 11, 19)), (Assert.Single(request.LineDates!).Ordinal, request.LineDates![0].Date));
        Assert.Equal((1, 202611), (request.SaleRegisterId!.Value, request.SalePeriod!.Value));
        Assert.Equal("19.11.2026", panel.ProposalLines[0].DateText);

        // Utrata odpowiedzi: ponowienie wysyła ten sam klucz operacji (serwer zwróci zapisany wynik zamiast drugiego wpisu).
        await panel.SaveProposal();
        Assert.Single(errors);
        await panel.SaveProposal();
        Assert.Equal(api.Saves[0].OperationId, api.Saves[1].OperationId);
        Assert.False(panel.HasProposal);
        var row = Assert.Single(panel.Entries);
        Assert.Contains("rejestr Sprzedaż", row.Text);

        row.PeriodText = "2026-13";
        await panel.ChangePeriod(row);
        Assert.Empty(api.Updates);
        row.PeriodText = "2027-01";
        await panel.ChangePeriod(row);
        Assert.Equal((5, 202701), (api.Updates.Single().Id, api.Updates.Single().Value.Period));
        await panel.Withdraw(panel.Entries[0]);
        Assert.Equal(new[] { 5 }, api.Withdrawn);
        Assert.False(panel.HasEntries);

        var side = Assert.Single(panel.Coverage);
        Assert.True(side.CanReview);
        side.Note = " Fikcyjna uwaga ";
        await panel.Review(side);
        Assert.Equal("Fikcyjna uwaga", api.Reviewed!.Note);
        Assert.Equal("Sprzedaż: rozpatrzono w całości", panel.CoverageText);
    }

    [Fact]
    public void Periods_AcceptPolishForms()
    {
        Assert.Equal(202611, DocumentVatRegisterViewModel.ParsePeriod("2026-11"));
        Assert.Equal(202611, DocumentVatRegisterViewModel.ParsePeriod("202611"));
        Assert.Null(DocumentVatRegisterViewModel.ParsePeriod("2026-13"));
        Assert.Equal(new DateOnly(2026, 11, 5), DocumentVatRegisterViewModel.ParseDate("05.11.2026"));
        Assert.Null(DocumentVatRegisterViewModel.ParseDate("31.02.2026"));
    }

    // ADR-079 §10: widok rejestru (ewidencja / dokumenty do ujęcia / złe długi) wybiera lista w pasku, a liczba wierszy
    // z zaznaczonymi trafia na pasek stanu okna, nie pod tabelę.
    [Fact]
    public async Task ViewChoice_AndStatusBarCount_WithSelection()
    {
        var api = new FakeApi();
        var screen = new VatRegistersViewModel(api, Guid.Empty, true, f => f(), _ => { });
        Assert.Equal("Entries", screen.View.Code);
        screen.View = VatRegistersViewModel.Views[1];
        Assert.True(screen.ShowPending);
        await screen.LoadPending();
        Assert.Equal("Dokumenty do ujęcia: 5", screen.CountText);
        Assert.Equal("", screen.PendingStatus);
        screen.PendingRows[0].Selected = true; screen.PendingRows[1].Selected = true;
        Assert.Equal("Dokumenty do ujęcia: 5 · zaznaczone: 2", screen.CountText);
        screen.View = VatRegistersViewModel.Views[0];
        Assert.False(screen.ShowPending);
        Assert.StartsWith("Wiersze ewidencji: ", screen.CountText);
    }

    // Uwaga właściciela 2026-12-13 („K_19 — co to znaczy?”): nagłówek kwoty po polsku, kod pola i opis z XSD MF w dymku.
    [Fact]
    public void AmountColumns_PlainPolishLabels_WithJpkFieldHint()
    {
        var sale = VatEntryTable.Definition(VatEntryTable.SaleTableId, true).Columns;
        var k19 = sale.Single(c => c.Id == "K_19");
        Assert.Equal("Netto 23%", k19.Label);
        Assert.StartsWith("Pole K_19 JPK_V7. Wysokość podstawy opodatkowania", k19.Hint);
        var amounts = sale.Concat(VatEntryTable.Definition(VatEntryTable.PurchaseTableId, false).Columns)
            .Where(c => JpkV7Fields.SaleAmounts.Contains(c.Id) || JpkV7Fields.PurchaseAmounts.Contains(c.Id)).ToArray();
        Assert.Equal(JpkV7Fields.SaleAmounts.Count + JpkV7Fields.PurchaseAmounts.Count, amounts.Length);
        Assert.All(amounts, c => { Assert.DoesNotContain("K_", c.Label); Assert.False(string.IsNullOrWhiteSpace(c.Hint)); });
    }

    [Fact]
    public async Task Stability_BatchReportsAllOutcomes()
    {
        var api = new FakeApi { Batch = true };
        var messages = new List<string>();
        var screen = new VatRegistersViewModel(api, Guid.Empty, true, f => f(), messages.Add);
        await screen.LoadPending();
        screen.SelectAllPending(true);
        await screen.RegisterSelected();
        Assert.Equal(3, api.Saves.Count);
        Assert.All(screen.PendingRows, row => Assert.NotNull(row.Result));
        foreach (var phrase in new[] { "zapisano 1", "pominięto 1", "błędy 1", "nieustalony 1", "niewykonane 1" })
            Assert.Contains(phrase, messages.Last());
    }

    // Przegląd 2026-12-24, B1: miesiąc z wysłanym JPK — wpis zbiorczy pyta raz na miesiąc, a odmowa niczego nie zapisuje.
    [Theory, InlineData(true), InlineData(false)]
    public async Task SentMonth_AsksOnceForBatch_AndRefusalWritesNothing(bool agree)
    {
        var api = new FakeApi { Sent = true };
        var questions = new List<string>();
        var messages = new List<string>();
        var screen = new VatRegistersViewModel(api, Guid.Empty, true, f => f(), messages.Add) { Confirm = text => { questions.Add(text); return Task.FromResult(agree); } };
        await screen.LoadPending();
        screen.SelectAllPending(true);
        await screen.RegisterSelected();
        Assert.Single(questions);
        Assert.Equal(agree ? 5 : 0, api.Saves.Count);
        Assert.Contains(agree ? "zapisano 5" : "pominięto 5", messages.Last());
        var row = new VatEntryTableRowView(new(1, 1, "Sale", 1, null, 202611, null, null, "FS", "1", null, null, null,
            null, null, "Regular", true, null, false, null, "AA==", [new("K_19", 1m)], [], 0));
        await screen.WriteCell(row, "K_19", "2,00");
        Assert.Equal(2, questions.Count);
        Assert.Equal(agree ? 1 : 0, api.Updates.Count);
    }

    [Fact]
    public async Task Stability_EqualAmountDoesNotWrite()
    {
        var api = new FakeApi();
        var screen = new VatRegistersViewModel(api, Guid.Empty, true, f => f(), _ => { });
        var row = new VatEntryTableRowView(new(1, 1, "Sale", 1, null, 202612, null, null, "FS", "1", null, null, null,
            null, null, "Regular", true, null, false, null, "AA==", [new("K_19", 1234.56m)], [], 0));
        await screen.WriteCell(row, "K_19", "1234,56");
        Assert.Empty(api.Updates);
    }

    [Fact]
    public async Task Stability_BusyAndInvalidVatCellRetainText()
    {
        var api = new FakeApi();
        var busy = true;
        var messages = new List<string>();
        var screen = new VatRegistersViewModel(api, Guid.Empty, true, f => busy ? Task.CompletedTask : f(), messages.Add, refuseChange: () => busy);
        var row = new VatEntryTableRowView(new(1, 1, "Sale", 1, null, 202612, null, null, "FS", "1", null, null, null,
            null, null, "Regular", true, null, false, null, "AA==", [new("K_19", 1m)], [], 0));
        screen.Register = screen.Registers.Last();
        screen.ShowPending = true;
        Assert.False(screen.ShowPending);
        Assert.True(screen.IsSale);
        await screen.WriteCell(row, "K_19", "1234,56");
        Assert.Equal("1234,56", Assert.Single(screen.CellStates).Value.Text);
        Assert.Contains("Nie rozpoczęto", messages.Last());
        busy = false;
        await Assert.ThrowsAsync<ArgumentException>(() => screen.WriteCell(row, "K_19", "abc"));
        Assert.Equal("abc", Assert.Single(screen.CellStates).Value.Text);
        Assert.Empty(api.Updates);
    }
}
