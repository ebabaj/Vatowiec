using System.Windows.Input;
using Vatowiec.Desktop;
using Vatowiec.Desktop.Services;
using Vatowiec.Desktop.ViewModels;
using Vatowiec.SharedContracts;

namespace Vatowiec.Tests;

// ADR-079: wspólny standard edycji komórek, okna kolumn i kolumny operacji — testy bez okna (atrapy API).
public sealed class CellEditingStandardTests
{
    [Theory]
    [InlineData("Date", "05.12.2026", "2026-12-05", false)]
    [InlineData("Date", "5.12.2026", "2026-12-05", false)]
    [InlineData("Date", "05122026", "2026-12-05", false)]
    [InlineData("Date", "2026-12-05", "2026-12-05", false)]
    [InlineData("Date", "31.02.2026", "31.02.2026", true)]
    [InlineData("Decimal", "1 234,56", "1234.56", false)]
    [InlineData("Decimal", "-0.5", "-0.5", false)]
    [InlineData("Decimal", "1.234,56", "1.234,56", true)]
    [InlineData("Integer", "12", "12", false)]
    [InlineData("Integer", "12,5", "12,5", true)]
    [InlineData("Text", "  tekst ", "tekst", false)]
    [InlineData("Text", "   ", null, false)]
    public void CellValues_NormalizeToCanonical_OrKeepTextWithError(string kind, string text, string? expected, bool error)
    {
        var (value, message) = CellValues.Normalize(kind, text);
        Assert.Equal(expected, value);
        Assert.Equal(error, message != null);
    }

    [Fact]
    public void CellValues_EditText_ShowsValueLikeTheCell()
    {
        Assert.Equal("05.12.2026", CellValues.EditText(CellEditorKinds.Date, "2026-12-05"));
        Assert.Equal("1234,5", CellValues.EditText(CellEditorKinds.Decimal, "1234.5"));
        Assert.Equal("", CellValues.EditText(CellEditorKinds.Text, null));
        Assert.Equal(CellEditorKinds.Boolean, CellEditorSpec.For(new TableColumn("IsActive", "Aktywny", "Boolean", 0)).Kind);
        Assert.Equal(CellEditorKinds.Date, CellEditorSpec.For(new TableColumn("IssueDate", "Data", "Date", 0)).Kind);
        Assert.Equal(CellEditorKinds.Text, CellEditorSpec.For(new TableColumn("Name", "Nazwa", "Text", 0)).Kind);
    }

    [Fact]
    public async Task CellWriteQueue_SameRecordWaitsForPreviousWrite_OtherRecordsDoNot()
    {
        var queue = new CellWriteQueue();
        var first = new TaskCompletionSource();
        var order = new List<string>();
        var a1 = queue.Enqueue("1", async () => { order.Add("1a-start"); await first.Task; order.Add("1a-end"); });
        var a2 = queue.Enqueue("1", () => { order.Add("1b"); return Task.CompletedTask; });
        var b = queue.Enqueue("2", () => { order.Add("2"); return Task.CompletedTask; });
        await b;
        Assert.Equal(["1a-start", "2"], order);
        first.SetResult();
        await Task.WhenAll(a1, a2);
        Assert.Equal(["1a-start", "2", "1a-end", "1b"], order);
        // Po zmianie firmy zapis czekający w kolejce nie zostaje wysłany.
        var hold = new TaskCompletionSource();
        var c1 = queue.Enqueue("3", () => hold.Task);
        var c2 = queue.Enqueue("3", () => { order.Add("po zmianie firmy"); return Task.CompletedTask; });
        queue.Reset(); hold.SetResult(); await Task.WhenAll(c1, c2);
        Assert.DoesNotContain("po zmianie firmy", order);
        Assert.True(CellWriteQueue.IsUnknownOutcome(new TaskCanceledException()));
        Assert.False(CellWriteQueue.IsUnknownOutcome(new ApiException(409, "konflikt")));
    }

    private static readonly Guid Company = Guid.Parse("cccccccc-0000-4000-8000-0000000000aa");

    private static DocumentListItem Row(string? ksef = null) => new(11, 1, "FS", "Sale", "FV/1/2026", "S/1", new DateOnly(2026, 12, 1),
        null, "PLN", 123m, ksef, "Opis", 5, "Kontrahent testowy", "AAAAAAAAAAE=", new DateOnly(2026, 12, 1));

    private static DocumentResponse Document(string rowVersion = "AAAAAAAAAAE=", string? number = "FV/1/2026", string? description = "Opis") =>
        new(11, Company, new DocumentData(new DocumentHeaderData(1, IssueDate: new DateOnly(2026, 12, 1), Number: number, SaleDate: new DateOnly(2026, 12, 1),
            Description: description, InternalNumber: "S/1", TotalAmount: 123m, CurrencyCode: "PLN"),
            Lines: [new DocumentLineData(1, Name: "Usługa testowa", NetAmount: 100m)],
            Parties: [new DocumentPartyData(1, 0), new DocumentPartyData(2, 5)]), null, DateTimeOffset.UtcNow, DateTimeOffset.UtcNow, rowVersion)
        { PartyViews = [new(0, "Firma testowa", null, null), new(5, "Kontrahent testowy", null, null), new(7, "Nowy kontrahent", null, null)] };

    [Fact]
    public async Task DocumentCell_SendsOneFieldWithSeenValue_AndReplacesRow()
    {
        var api = new DocumentCellApi();
        var writer = new DocumentCellWriter(api, Company, canEdit: true, canSearchContractors: true, _ => { });
        DocumentListItem? replaced = null;
        writer.RowReplaced += (_, fresh) => replaced = fresh;
        var undo = new List<DocumentUndoEntry>();
        writer.Undoable += undo.Add;
        await writer.Write(Row(), "Number", " FV/1/2026/K ", null, () => null);
        Assert.Equal(new DocumentFieldChange("Number", "FV/1/2026/K", "FV/1/2026"), Assert.Single(Assert.Single(api.Patches).Changes));
        Assert.Null(api.Patches[0].RowVersion); // pole dokumentu: o konflikcie decyduje widziana wartość, nie wersja
        Assert.Equal("FV/1/2026/K", replaced!.Number);
        Assert.Equal("Saved", writer.States[DocumentCellWriter.Key(Row(), "Number")].Kind);

        // Ta sama wartość co na liście, także nazwa kontrahenta bez wyboru z listy — bez żądań.
        await writer.Write(Row(), "Description", "Opis", null, () => null);
        await writer.Write(Row(), DocumentCellWriter.Counterparty, "Kontrahent testowy", null, () => null);
        Assert.Single(api.Patches);

        // Data: wpisana po polsku, wysłana w postaci kanonicznej.
        await writer.Write(Row(), "IssueDate", "07.12.2026", null, () => null);
        Assert.Equal(new DocumentFieldChange("IssueDate", "2026-12-07", "2026-12-01"), api.Patches[^1].Changes[0]);

        // Kontrahent: tylko pozycja z listy podpowiedzi.
        await writer.Write(Row(), DocumentCellWriter.Counterparty, "7", new CellChoice("7", "Nowy kontrahent"), () => null);
        Assert.Equal((7, "Nowy kontrahent"), (replaced.CounterpartyId, replaced.CounterpartyName));
        await writer.Write(Row(), DocumentCellWriter.Counterparty, "Ktoś wpisany ręcznie", null, () => null);
        Assert.Equal("Validation", writer.States[DocumentCellWriter.Key(Row(), DocumentCellWriter.Counterparty)].Kind);

        // Miesiąc VAT wpisuje się jak data miesiąca; dokument poza ewidencją nie ma miesiąca.
        await writer.Write(Row() with { VatRegisterIds = "1", VatPeriods = "202612" }, DocumentFields.VatPeriod, "11.2026", null, () => null);
        Assert.Equal(new DocumentFieldChange(DocumentFields.VatPeriod, "202611", "202612"), api.Patches[^1].Changes[0]);
        Assert.Equal(DocumentCellWriter.NoRegisterMessage, writer.CellLock(Row(), DocumentFields.VatPeriod));

        // „Cofnij” wysyła gotowe żądanie z odpowiedzi serwera.
        Assert.True(await writer.Undo(undo[0], () => replaced));
        Assert.Equal(undo[0].Undo.RestoreChangeId, api.Patches[^1].RestoreChangeId);
        Assert.Empty(api.Patches[^1].Changes); // treść cofa serwer według historii
        Assert.Equal("FV/1/2026", replaced.Number);
    }

    [Fact]
    public async Task DocumentCell_SecondChangeOfSameCell_SeesFirstOne()
    {
        var api = new DocumentCellApi { Gate = new TaskCompletionSource() };
        var writer = new DocumentCellWriter(api, Company, true, true, _ => { });
        var first = writer.Write(Row(), "Description", "pierwszy", null, () => null);
        var second = writer.Write(Row(), "Description", "drugi", null, () => null);
        api.Gate.SetResult();
        await Task.WhenAll(first, second);
        Assert.Equal(["Opis", "pierwszy"], api.Patches.Select(x => x.Changes[0].Seen));
        Assert.Equal("drugi", api.Current.Data.Header.Description);
        Assert.Equal("Saved", writer.States[DocumentCellWriter.Key(Row(), "Description")].Kind);
    }

    [Fact]
    public async Task DocumentCell_QuestionNeedsAgreement_RefusalLeavesOldValue()
    {
        var api = new DocumentCellApi { Question = new("zgoda-1", [new("vat_sent", "JPK za 12.2026 jest wysłany. Zmienić ewidencję?")]) };
        var asked = new List<string>();
        var agree = false;
        var messages = new List<string>();
        var writer = new DocumentCellWriter(api, Company, true, true, messages.Add, confirm: text => { asked.Add(text); return Task.FromResult(agree); });
        await writer.Write(Row(), "IssueDate", "07.12.2026", null, () => null);
        Assert.Equal("JPK za 12.2026 jest wysłany. Zmienić ewidencję?", Assert.Single(asked));
        Assert.Empty(api.Patches); Assert.Empty(writer.States);
        Assert.Equal(DocumentCellWriter.NotAgreed, messages[^1]);
        agree = true;
        await writer.Write(Row(), "IssueDate", "07.12.2026", null, () => null);
        Assert.Equal("zgoda-1", Assert.Single(api.Patches).Agreement);
    }

    [Fact]
    public async Task DocumentCell_ConflictKsefRegisterTimeoutAndDenied_KeepValueWithState()
    {
        var api = new DocumentCellApi { Current = Document(number: "FV/INNY") };
        var messages = new List<string>();
        var writer = new DocumentCellWriter(api, Company, canEdit: true, canSearchContractors: false, messages.Add);
        DocumentListItem? replaced = null;
        writer.RowReplaced += (_, fresh) => replaced = fresh;
        string Key(string column) => DocumentCellWriter.Key(Row(), column);

        // Inna osoba zmieniła to pole — nic nie nadpisujemy, a lista pokazuje obecną wartość.
        await writer.Write(Row(), "Number", "FV/MOJ", null, () => null);
        Assert.Empty(api.Patches);
        Assert.Equal(("Conflict", "FV/MOJ"), (writer.States[Key("Number")].Kind, writer.States[Key("Number")].Text));
        Assert.Contains("FV/INNY", writer.States[Key("Number")].Message);
        Assert.Equal("FV/INNY", replaced!.Number);

        // Numer KSeF: treść faktury zablokowana (komunikat), klasyfikacja i opis — można.
        var ksef = Row("1234563218-20261201-0102030405-0A");
        foreach (var field in DocumentFields.Content) Assert.Equal(DocumentCellWriter.KsefLockMessage, writer.CellLock(ksef, field));
        foreach (var field in new[] { "Description", DocumentFields.VatCategory, DocumentFields.VatRegister, DocumentFields.AccountingCategory }) Assert.Null(writer.CellLock(ksef, field));

        // ADR-055 §10: znak ⚠ przy numerze dokumentu, który wymaga uwagi. ADR-092 §4.5: braki na żółto.
        Assert.Null(writer.CellWarning(Row(), "Number"));
        Assert.Equal("Wymaga uwagi: Sprawdź stawkę.", writer.CellWarning(Row() with { Attention = "Sprawdź stawkę." }, "Number"));
        Assert.Null(writer.CellWarning(Row() with { Attention = "Sprawdź stawkę." }, "Description"));
        Assert.NotNull(writer.CellMissing(Row() with { Gaps = [DocumentGaps.VatRegister] }, DocumentFields.VatRegister));
        Assert.Null(writer.CellMissing(Row() with { Gaps = [DocumentGaps.VatRegister] }, DocumentFields.VatCategory));

        // Brak odpowiedzi — wynik nieustalony, wartość zostaje w komórce.
        api.Throw = new TaskCanceledException();
        await writer.Write(Row(), "ReceivedDate", "03.12.2026", null, () => null);
        Assert.Equal(("Unknown", "2026-12-03"), (writer.States[Key("ReceivedDate")].Kind, writer.States[Key("ReceivedDate")].Text));

        // Odmowa serwera (np. brak prawa) — komunikat serwera.
        api.Throw = new ApiException(403, "Brak uprawnień do edycji dokumentów.");
        await writer.Write(Row(), "Number", "FV/2", null, () => null);
        Assert.Equal(("Error", "Brak uprawnień do edycji dokumentów."), (writer.States[Key("Number")].Kind, writer.States[Key("Number")].Message));
        Assert.Contains("Brak uprawnień do edycji dokumentów.", messages);

        // Niepoprawna data — błąd walidacji bez żądania; odświeżenie listy zostawia wartości odrzucone.
        api.Throw = null;
        await writer.Write(Row(), "IssueDate", "32.12.2026", null, () => null);
        Assert.Empty(api.Patches);
        writer.KeepFailed();
        Assert.Equal("Validation", writer.States[Key("IssueDate")].Kind);
        Assert.Equal("Unknown", writer.States[Key("ReceivedDate")].Kind);
    }

    [Fact]
    public void DocumentCell_WithoutEditRight_NothingEditable_CounterpartyOnlyWithContractorSearch()
    {
        Assert.Empty(new DocumentCellWriter(new DocumentCellApi(), Company, false, true, _ => { }).EditableColumns);
        Assert.DoesNotContain(DocumentCellWriter.Counterparty, new DocumentCellWriter(new DocumentCellApi(), Company, true, false, _ => { }).EditableColumns);
        var columns = new DocumentCellWriter(new DocumentCellApi(), Company, true, true, _ => { }).EditableColumns;
        // ADR-092 §4.1: wszystko, co da się zmienić w formularzu i jest jedną wartością; także kwoty dokumentu z jedną pozycją (§11.19) i numer ewidencyjny (§11.24); numer z KSeF — nie.
        Assert.Equal(DocumentFields.All, columns);
        Assert.DoesNotContain("KsefNumber", columns);
    }

    [Fact]
    public void OperationColumn_PutsCloseLast()
    {
        ICommand none = new WorkspaceCommand(() => { }, () => true);
        WorkspaceOperation[] operations = [new("Zamknij", none, "Close", IsClose: true), new("Nowy", none, "New"), new("Kolumny…", none, "Columns", Gap: true)];
        Assert.Equal(["New", "Columns", "Close"], OperationColumn.Ordered(operations).Select(o => o.AutomationId));
    }

    // ADR-092 §11.24: luka w numeracji — trzy odpowiedzi, a przy przenumerowaniu najpierw lista zmian.
    [Fact]
    public async Task NumberGap_AsksWithThreeAnswers_AndShowsListOfChanges()
    {
        var question = new DocumentConfirmation("zgoda", [new("vat_period", "Miesiąc wysłany."),
            new(DocumentQuestion.NumberGap, "Zwolni się numer 2/2026.") { Field = DocumentFields.Number, Renumber = [new(3, "3/2026", "2/2026"), new(4, "4/2026", "3/2026")] }]);
        List<string> confirmed = []; List<string[]> chosen = [];
        async Task<DocumentAgreement?> Ask(DocumentConfirmation asked, int? answer, bool agree = true, bool simple = false)
        {
            confirmed.Clear(); chosen.Clear();
            return await DocumentNumberQuestions.Ask(x => x is null ? throw new ApiException(409, "Pytanie") { Code = DocumentConfirmation.Code, Confirmation = asked } : Task.FromResult(x),
                text => { confirmed.Add(text); return Task.FromResult(agree); }, simple ? null : (text, answers) => { chosen.Add(answers); return Task.FromResult(answer); });
        }
        var left = await Ask(question, 0);
        Assert.Equal("zgoda", left!.Token); Assert.Empty(left.Renumber);
        Assert.Equal(["Miesiąc wysłany."], confirmed); Assert.Equal(["Zostaw lukę", "Przenumeruj następne"], Assert.Single(chosen));
        Assert.Equal([DocumentFields.Number], (await Ask(question, 1))!.Renumber);
        Assert.Contains("3/2026 → 2/2026", confirmed[1]); Assert.Contains("4/2026 → 3/2026", confirmed[1]); Assert.Contains("wydano już klientom", confirmed[1]);
        Assert.Null(await Ask(question, null)); Assert.Null(await Ask(question, 1, agree: false));
        // Gdy przenumerować się nie da, zostaje zwykłe pytanie o pozostawienie luki.
        Assert.Empty((await Ask(new("t", [new(DocumentQuestion.NumberGap, "Nie da się przenumerować.") { Field = DocumentFields.Number }]), 1))!.Renumber);
        Assert.Contains("Zostawić lukę?", Assert.Single(confirmed)); Assert.Empty(chosen);
    }

    [Fact]
    public async Task DeclinedNumberGap_IsNotWrittenAgainWithoutDefaults_AndFreeNumberIsOffered()
    {
        var api = new DocumentCellApi { Question = new("zgoda", [new(DocumentQuestion.NumberGap, "Luka.") { Field = DocumentFields.Number }]) };
        var asked = 0; var agree = false; DocumentFreeNumber[]? offered = null; var row = DocumentPatchFake.Row(api.Current, Row());
        var writer = new DocumentCellWriter(api, Company, true, true, _ => { }, confirm: _ => { asked++; return Task.FromResult(agree); }) { UsesDefaults = (_, _) => true };
        writer.NumberOffered += (_, free) => offered = free;
        await writer.Write(row, DocumentFields.Number, "9/2026", null, () => row);
        Assert.Equal((1, 0), (asked, api.Patches.Count));
        agree = true; api.Free = [new(DocumentFields.Number, "9/2026", "2/2026", null)];
        await writer.Write(row, DocumentFields.Number, "9/2026", null, () => row);
        Assert.Equal("zgoda", Assert.Single(api.Patches).Agreement);
        Assert.Equal("Wolny jest numer 2/2026. Użyć go zamiast 9/2026?", DocumentNumberQuestions.Offer(Assert.Single(offered!)));
        api.Question = null; row = await api.DocumentRow(Company, row.Id);
        await writer.TakeNumber(row, offered![0], () => row);
        Assert.Equal("2/2026", api.Current.Data.Header.Number);
    }

    private sealed class DocumentCellApi : IVatowiecApiClient
    {
        public DocumentResponse Current = CellEditingStandardTests.Document();
        public List<DocumentFieldsRequest> Patches = [];
        public Exception? Throw;
        public DocumentConfirmation? Question;
        public DocumentFreeNumber[]? Free;
        public TaskCompletionSource? Gate;

        public async Task<DocumentFieldsResponse> PatchDocument(Guid companyId, int documentId, DocumentFieldsRequest value)
        {
            if (Gate is { } gate) await gate.Task;
            if (Throw != null) throw Throw;
            if (Question is { } question && value.Agreement != question.Token) throw new ApiException(409, "Potwierdź zmianę.") { Code = DocumentConfirmation.Code, Confirmation = question };
            var (saved, response) = DocumentPatchFake.Apply(Current, Row(), value);
            Patches.Add(value); Current = saved;
            return response with { FreeNumbers = value.Defaults ? Free : null };
        }
        public Task<DocumentListItem> DocumentRow(Guid companyId, int documentId) => Task.FromResult(DocumentPatchFake.Row(Current, Row()));

        public Task<SessionResponse> Login(string userName, string password) => throw new NotSupportedException();
        public Task<CompanyResponse[]> Companies() => throw new NotSupportedException();
        public Task<CompanyProfileResponse> Profile(Guid companyId) => throw new NotSupportedException();
        public Task<ContractorResponse[]> Contractors(Guid companyId, string? search = null, string? country = null, bool? active = null, int offset = 0, int limit = 50) => throw new NotSupportedException();
        public Task<ContractorResponse> Contractor(Guid companyId, int id) => throw new NotSupportedException();
        public Task<ContractorResponse> SaveContractor(Guid companyId, ContractorWriteRequest value, bool isNew) => throw new NotSupportedException();
        public Task Logout() => Task.CompletedTask;
        public void Dispose() { }
    }
}
