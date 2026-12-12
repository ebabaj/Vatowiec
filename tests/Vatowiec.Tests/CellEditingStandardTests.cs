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
    public async Task DocumentCell_ReadsFreshDocument_ChangesOneField_SavesWithItsVersion()
    {
        var api = new DocumentCellApi { Current = Document("AAAAAAAAAAI=") };
        var writer = new DocumentCellWriter(api, Company, canEdit: true, canSearchContractors: true, _ => { });
        DocumentListItem? replaced = null;
        writer.RowReplaced += (_, fresh) => replaced = fresh;
        await writer.Write(Row(), "Number", " FV/1/2026/K ", null, () => null);
        var sent = Assert.Single(api.Saves);
        Assert.Equal("AAAAAAAAAAI=", sent.RowVersion); // wersja odczytana z serwera w chwili zapisu
        Assert.Equal("FV/1/2026/K", sent.Data.Header.Number);
        // Reszta dokumentu dokładnie taka, jak na serwerze — bez pól zbudowanych w kliencie.
        Assert.Equal(api.Current.Data with { Header = api.Current.Data.Header with { Number = "FV/1/2026/K" } }, sent.Data with { Lines = api.Current.Data.Lines, Parties = api.Current.Data.Parties });
        Assert.Same(api.Current.Data.Lines, sent.Data.Lines);
        Assert.Equal("FV/1/2026/K", replaced!.Number);
        Assert.Equal("Saved", writer.States[DocumentCellWriter.Key(Row(), "Number")].Kind);

        // Ta sama wartość co na liście — bez żądań.
        api.Reads = 0;
        await writer.Write(Row(), "Description", "Opis", null, () => null);
        Assert.Equal(0, api.Reads);

        // Data: wpisana po polsku, zapisana jako data.
        await writer.Write(Row(), "IssueDate", "07.12.2026", null, () => null);
        Assert.Equal(new DateOnly(2026, 12, 7), api.Saves[^1].Data.Header.IssueDate);

        // Kontrahent: tylko pozycja z listy podpowiedzi; strona dokumentu dostaje innego kontrahenta, rola zostaje.
        await writer.Write(Row(), DocumentCellWriter.Counterparty, "7", new CellChoice("7", "Nowy kontrahent · 1234563218"), () => null);
        Assert.Equal([new DocumentPartyData(1, 0), new DocumentPartyData(2, 7)], api.Saves[^1].Data.Parties!);
        Assert.Equal((7, "Nowy kontrahent"), (replaced.CounterpartyId, replaced.CounterpartyName));
        await writer.Write(Row(), DocumentCellWriter.Counterparty, "Ktoś wpisany ręcznie", null, () => null);
        Assert.Equal("Validation", writer.States[DocumentCellWriter.Key(Row(), DocumentCellWriter.Counterparty)].Kind);
    }

    [Fact]
    public async Task DocumentCell_ConflictKsefRegisterTimeoutAndDenied_KeepValueWithState()
    {
        var api = new DocumentCellApi { Current = Document(number: "FV/INNY") };
        var messages = new List<string>();
        var writer = new DocumentCellWriter(api, Company, canEdit: true, canSearchContractors: false, messages.Add);
        string Key(string column) => DocumentCellWriter.Key(Row(), column);

        // Inna osoba zmieniła to pole — nic nie nadpisujemy.
        await writer.Write(Row(), "Number", "FV/MOJ", null, () => null);
        Assert.Empty(api.Saves);
        Assert.Equal(("Conflict", "FV/MOJ"), (writer.States[Key("Number")].Kind, writer.States[Key("Number")].Text));
        Assert.Contains("FV/INNY", writer.States[Key("Number")].Message);

        // 409: ktoś zapisał dokument (inne pole) — jedno ponowienie na świeżej wersji.
        api.Current = Document();
        api.FailFirstSave = new ApiException(409, "Dokument zmienił się.");
        await writer.Write(Row(), "Description", "Nowy opis", null, () => null);
        Assert.Equal(2, api.SaveAttempts);
        Assert.Equal("Nowy opis", Assert.Single(api.Saves).Data.Header.Description);

        // Numer KSeF: daty, numer i kontrahent zablokowane (komunikat), opis — można.
        Assert.Equal(DocumentCellWriter.KsefLockMessage, writer.CellLock(Row("1234563218-20261201-0102030405-0A"), "IssueDate"));
        Assert.Null(writer.CellLock(Row("1234563218-20261201-0102030405-0A"), "Description"));

        // Dokument w ewidencji VAT: zmiana daty wstrzymana z wyjaśnieniem.
        api.InRegister = true;
        await writer.Write(Row(), "SaleDate", "02.12.2026", null, () => null);
        Assert.Equal(DocumentCellWriter.RegisterMessage, writer.States[Key("SaleDate")].Message);
        api.InRegister = false;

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
        api.Throw = null; var reads = api.Reads;
        await writer.Write(Row(), "IssueDate", "32.12.2026", null, () => null);
        Assert.Equal(reads, api.Reads);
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
        Assert.Equal(["Number", "IssueDate", "SaleDate", "ReceivedDate", DocumentCellWriter.Counterparty, "Description"], columns);
        // Pola o skutkach do decyzji właściciela — tylko w formularzu.
        Assert.DoesNotContain("TotalAmount", columns); Assert.DoesNotContain("CurrencyCode", columns);
        Assert.DoesNotContain("KindSymbol", columns); Assert.DoesNotContain("InternalNumber", columns); Assert.DoesNotContain("KsefNumber", columns);
    }

    [Fact]
    public void OperationColumn_PutsCloseLast()
    {
        ICommand none = new WorkspaceCommand(() => { }, () => true);
        WorkspaceOperation[] operations = [new("Zamknij", none, "Close", IsClose: true), new("Nowy", none, "New"), new("Kolumny…", none, "Columns", Gap: true)];
        Assert.Equal(["New", "Columns", "Close"], OperationColumn.Ordered(operations).Select(o => o.AutomationId));
    }

    [Fact]
    public async Task ColumnDialog_StaysOpen_SelectAllKeepsMandatory_DefaultsAndDiscardOnClose()
    {
        var api = new WorkspaceTestApi();
        using var model = await TableViewTests.Open(api);
        await model.OpenColumnSettings("Contractors");
        Assert.True(model.IsColumnSettingsOpen);
        Assert.False(model.HasUnappliedColumns);

        model.SelectAllColumns(false);
        Assert.All(model.ColumnChoices, c => Assert.Equal(!c.Column.CanHide, c.IsSelected));
        Assert.True(model.HasUnappliedColumns);
        model.SelectAllColumns(true);
        Assert.All(model.ColumnChoices, c => Assert.True(c.IsSelected));

        // Wyszukiwanie ogranicza listę okna, „Zaznacz/Odznacz wszystkie” działa na widocznych.
        model.ColumnSearch = "nazwa";
        Assert.Contains(model.ColumnChoices, c => !c.IsShown);
        Assert.All(model.ColumnChoices.Where(c => c.IsShown), c => Assert.Contains("nazwa", c.Label, StringComparison.CurrentCultureIgnoreCase));
        model.ColumnSearch = "";

        model.DefaultColumnChoices();
        var factory = TableCatalog.Find("Contractors")!.Columns;
        Assert.Equal(factory.OrderBy(c => c.Order).Select(c => c.Id).Where(id => model.ColumnChoices.Any(x => x.Column.Id == id)), model.ColumnChoices.Select(c => c.Column.Id));

        // „Zastosuj” zapisuje mój widok i zostawia okno otwarte.
        model.ColumnChoices.First(c => c.Column.CanHide && c.IsSelected).IsSelected = false;
        await model.SaveColumns();
        Assert.True(model.IsColumnSettingsOpen);
        Assert.False(model.HasUnappliedColumns);

        // Zamknięcie bez „Zastosuj” odrzuca zmiany z komunikatem.
        model.ColumnChoices.First(c => c.Column.CanHide).IsSelected ^= true;
        Assert.True(model.HasUnappliedColumns);
        model.CloseColumnSettings();
        Assert.False(model.IsColumnSettingsOpen);
        Assert.Contains("bez zastosowania", model.Message);
    }

    private sealed class DocumentCellApi : IVatowiecApiClient
    {
        public DocumentResponse Current = CellEditingStandardTests.Document();
        public List<DocumentWriteRequest> Saves = [];
        public int Reads, SaveAttempts;
        public bool InRegister;
        public Exception? Throw, FailFirstSave;

        public Task<DocumentResponse> Document(Guid companyId, int documentId)
        {
            Reads++;
            if (Throw != null) throw Throw;
            return Task.FromResult(Current);
        }

        public Task<DocumentResponse> SaveDocument(Guid companyId, int? documentId, DocumentWriteRequest value)
        {
            SaveAttempts++;
            if (FailFirstSave is { } fail) { FailFirstSave = null; throw fail; }
            Saves.Add(value);
            Current = Current with { Data = value.Data, RowVersion = "AAAAAAAAAA" + (char)('A' + Saves.Count) + "=" };
            return Task.FromResult(Current);
        }

        public Task<VatDocumentRegister> VatEntryState(Guid companyId, int documentId) =>
            Task.FromResult(new VatDocumentRegister(InRegister ? [null!] : [], []));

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
