using Vatowiec.Desktop;
using Vatowiec.Desktop.Services;
using Vatowiec.Desktop.ViewModels;
using Vatowiec.SharedContracts;

namespace Vatowiec.Tests;

// ADR-092 §3.2–3.4, §4: szczegóły dokumentu pod listą, „Cofnij”, miesiące z liczbą do uzupełnienia (dane fikcyjne).
public sealed class DocumentDetailsDesktopTests
{
    static DocumentDetailsDesktopTests() => DocumentDetailsViewModel.Delay = TimeSpan.FromMilliseconds(20);

    private static DocumentListItem Item(int id, string number, string? ksef = null) => new(id, 1, "FS", "Sale", number, null, new(2026, 11, 2), null, "PLN", 123m, ksef, null, 1, "Dane fikcyjne", "AAAAAAAAAAE=");
    private static DocumentResponse Content(string? ksef = null, decimal summary = 100m) => new(7, WorkspaceTestApi.A,
        new DocumentData(new DocumentHeaderData(1, Number: "FV 1/2026", IssueDate: new(2026, 11, 2), CurrencyCode: "PLN", KsefNumber: ksef),
            Lines: [new(1, Name: "Usługa A", NetAmount: 60m, VatAmount: 13.8m, VatRateId: 1), new(2, Name: "Usługa B", NetAmount: 40m, VatAmount: 9.2m, VatCategoryId: 1, VatRateId: 1)],
            VatSummaries: [new(1, 1, summary, 23m)]), null, DateTimeOffset.UtcNow, DateTimeOffset.UtcNow, "AAAAAAAAAAE=")
    { LineIds = [71, 72] };

    private static async Task<(MainViewModel Model, WorkspaceTestApi Api, DocumentsViewModel Screen)> Open(DocumentResponse? content = null)
    {
        var api = new WorkspaceTestApi { AdditionalPermissions = ["ViewDocuments", "EditDocuments"], DocumentList = [Item(7, "FV 1/2026"), Item(9, "FV 2/2026")], OpenedDocument = content ?? Content() };
        var model = await TableViewTests.Open(api);
        await model.OpenDocuments();
        var screen = model.Documents!;
        screen.Selected = screen.Rows[0];
        await screen.Details.Loading;
        return (model, api, screen);
    }

    [Fact]
    public async Task Details_ShowSelectedDocument_WithTotals_AndEmptyLastRow()
    {
        var (model, _, screen) = await Open();
        using var _m = model;
        var details = screen.Details;
        Assert.Equal(["Usługa A", "Usługa B", null], details.Lines.Select(x => x.Cell("Name")));
        Assert.Equal((71, 1), (details.Lines[0].Id!.Value, details.Lines[0].Place));
        Assert.True(details.Lines[^1].IsNew);
        Assert.Equal(2, details.Summaries.Count);
        Assert.Contains("netto 100,00", details.TotalsText);
        Assert.False(details.HasDifference);
        Assert.NotNull(details.Lines[^1].Lock("VatCategory")); Assert.Null(details.Lines[^1].Lock("Name"));
        Assert.NotNull(details.Summaries[^1].Lock("NetAmount")); Assert.Null(details.Summaries[^1].Lock("VatCategory"));
    }

    // ADR-049 §7.4: zakładka „Zaliczki” jest tylko przy fakturze, która je rozlicza; czego program nie wie, zostaje puste.
    [Fact]
    public async Task Advances_AreShownOnlyForFinalInvoice_WithoutGuessing()
    {
        var final = Content() with
        {
            Advances = [new(DocumentAdvanceSources.Document, "ZAL/1", new(2026, 10, 5), "KSEF-1", 246m, "PLN", 5),
                new(DocumentAdvanceSources.Missing, null, null, "KSEF-2", null, null, null)]
        };
        var (model, api, screen) = await Open(final);
        using var _m = model;
        var details = screen.Details;
        Assert.True(details.HasAdvances);
        Assert.Equal(["ZAL/1", new DateOnly(2026, 10, 5), "KSEF-1", 246m, "PLN", DocumentAdvanceRow.InDocuments], TableCatalog.DocumentAdvances.Columns.Select(x => details.Advances[0].Cell(x.Id)));
        Assert.Equal([null, null, "KSEF-2", null, null, DocumentAdvanceRow.Missing], TableCatalog.DocumentAdvances.Columns.Select(x => details.Advances[1].Cell(x.Id)));
        Assert.Equal("ID dokumentu: 5", MainViewModel.RecordIdText(details.Advances[0]));
        details.Tab = DocumentDetailsViewModel.AdvancesTab;
        Assert.Equal("Zaliczki", details.TabLabel);

        api.OpenedDocument = Content() with { Id = 9 };
        screen.Selected = screen.Rows[1];
        await details.Loading;
        Assert.False(details.HasAdvances);
        Assert.Equal(DocumentDetailsViewModel.LinesTab, details.Tab);
    }

    // §11.22: niedokończoną sprzedaż (bez wartości brutto i rejestru) program uzupełnia także po ponownym uruchomieniu; w gotowej — tylko nową pozycję.
    [Fact]
    public async Task UnfinishedSale_AsksServerForDefaults_FinishedOnlyForNewLine()
    {
        DocumentListItem[] list = [Item(7, "FV 1/2026") with { TotalAmount = null }, Item(9, "FV 2/2026")];
        var api = new WorkspaceTestApi { AdditionalPermissions = ["ViewDocuments", "EditDocuments"], DocumentInvoiceKind = "VAT", DocumentList = list };
        foreach (var x in list) api.DocumentContents[x.Id] = Content() with { Id = x.Id };
        using var model = await TableViewTests.Open(api);
        await model.OpenDocuments();
        var screen = model.Documents!;
        async Task Write(int row, int line, string column, string value)
        {
            screen.Selected = screen.Rows[row];
            await screen.Details.Loading;
            await screen.WriteDetail(screen.Details.Lines[line], column, value, null);
        }
        await Write(0, 0, "Name", "Odlew"); await Write(1, 0, "Name", "Inny"); await Write(1, 2, "Name", "Transport");
        Assert.Equal([true, false, true], api.DocumentPatches.Select(x => x.Defaults));
    }

    // §11.26: ⚠ przy miesiącu VAT innym niż miesiąc dokumentu — według daty, która dzieli listę na miesiące.
    [Theory]
    [InlineData("Purchase", "Received", "202608", true)]  // wpływ w lipcu
    [InlineData("Purchase", "Operation", "202608", false)] // operacja w sierpniu
    [InlineData("Purchase", "Issue", "202607", true)]
    [InlineData("Purchase", "Received", "202607", false)]
    [InlineData("Purchase", "Received", "202607,202608", true)]
    [InlineData("Purchase", "Received", null, false)] // poza ewidencją
    [InlineData("Sale", "Received", "202606", false)] // sprzedaż zawsze według wystawienia
    [InlineData("Sale", "Received", "202608", true)]
    public void OtherVatMonth_IsMarked(string direction, string dateKind, string? periods, bool marked)
    {
        // Numer KSeF nadany 30 czerwca o 22:30 UTC, czyli 1 lipca czasu polskiego.
        var row = Item(7, "FV 1/2026", "0000000000-20260701-010203040506-0A") with
        { Direction = direction, IssueDate = new(2026, 6, 30), SaleDate = new(2026, 8, 9), KsefAssignedAt = new(2026, 6, 30, 22, 30, 0, TimeSpan.Zero), VatPeriods = periods };
        var cells = new DocumentCellWriter(new WorkspaceTestApi(), WorkspaceTestApi.A, true, true, _ => { }) { DateKind = () => dateKind };
        var warning = cells.CellWarning(row, DocumentFields.VatPeriod);
        Assert.Equal(marked, warning is not null);
        if (marked && direction == "Purchase" && dateKind == "Received") Assert.Equal("Miesiąc VAT (sierpień 2026) jest inny niż miesiąc dokumentu (lipiec 2026, data wpływu). Sprawdź, czy tak ma być.", warning);
        Assert.Null(cells.CellWarning(row, DocumentFields.IssueDate));
        Assert.Null(cells.CellWarning(row with { IssueDate = null, SaleDate = null, KsefAssignedAt = null }, DocumentFields.VatPeriod));
    }

    // §11.26: prawy przycisk na pozycji zakłada towar z jej danych i wiąże z nim pozycję — także na fakturze z KSeF.
    [Fact]
    public async Task Line_IsSavedAsProduct_AndLinked()
    {
        var content = Content("0000000000-20261102-010203040506-0A");
        var (model, api, screen) = await Open(content with { Data = content.Data with { Lines = [content.Data.Lines![0], content.Data.Lines[1] with { Unit = "szt." }] } });
        using var _m = model;
        api.CatalogProducts = [new(2, null, "Usługa B")];
        var row = screen.Details.Lines[1];
        Assert.True(screen.Details.CanSaveAsProduct(row));
        await screen.Details.SaveAsProduct(row);
        var values = Assert.Single(api.SavedDictionaryRows).Values;
        Assert.Equal(("Usługa B", "szt.", "1", "1", "true"), (values["Name"], values["Unit"], values["VatRateId"], values["VatCategoryId"], values["IsActive"]));
        Assert.Equal(new DocumentFieldChange(DocumentFields.Product, "2", null, 2), Assert.Single(Assert.Single(api.DocumentPatches).Changes));
        Assert.Equal("2", row.Seen("ProductId"));
        Assert.Contains("Zapisano „Usługa B” w kartotece", model.Message);
        // Pozycja już powiązana nie trafia do kartoteki drugi raz.
        Assert.False(screen.Details.CanSaveAsProduct(row));
        await screen.Details.SaveAsProduct(row);
        Assert.Single(api.SavedDictionaryRows);
    }

    // Towar o tej samej nazwie: program pyta o powiązanie i nigdy nie zakłada drugiego.
    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task LineWithKnownName_IsLinkedOnlyAfterConsent(bool agree)
    {
        var content = Content();
        var (model, api, screen) = await Open(content with { Data = content.Data with { Lines = [new(1, Name: "towar 1 ", NetAmount: 60m)] } });
        using var _m = model;
        api.CatalogProducts = [new(1, "T1", "Towar 1")];
        string? asked = null;
        screen.Confirm = text => { asked = text; return Task.FromResult(agree); };
        await screen.Details.SaveAsProduct(screen.Details.Lines[0]);
        Assert.Contains("T1 · Towar 1", asked);
        Assert.Empty(api.SavedDictionaryRows);
        Assert.Equal(agree ? 1 : 0, api.DocumentPatches.Count);
        // Pusty wiersz dopisujący nie jest pozycją.
        Assert.False(screen.Details.CanSaveAsProduct(screen.Details.Lines[^1]));
    }

    // Powód odrzucenia jest od razu na pasku komunikatów, nie tylko w dymku komórki.
    [Fact]
    public async Task RejectedValue_IsExplainedInMessage()
    {
        var (model, api, screen) = await Open();
        using var _m = model;
        await screen.WriteDetail(screen.Details.Lines[0], "Quantity", "dwa", null);
        Assert.Empty(api.DocumentPatches);
        Assert.Contains(screen.CellStates.Values, x => x.Kind == "Validation" && x.Message == model.Message);
    }

    [Fact]
    public async Task Details_DifferentSummary_IsReported_AndKsefContentLocked()
    {
        var (model, _, screen) = await Open(Content("1234563218-20261102-0102030405-0A", 90m));
        using var _m = model;
        Assert.True(screen.Details.HasDifference);
        Assert.Equal(2, screen.Details.Lines.Count); // faktura z KSeF: bez wiersza dopisującego
        Assert.Equal(DocumentCellWriter.KsefLockMessage, screen.Details.Lines[0].Lock("Name"));
        Assert.Null(screen.Details.Lines[0].Lock("VatCategory"));
    }

    [Fact]
    public async Task DetailCells_SaveAtOnce_WithPlaceAndVersion_KeepRows_AndCanBeUndone()
    {
        var (model, api, screen) = await Open();
        using var _m = model;
        var row = screen.Details.Lines[0];
        await screen.WriteDetail(row, "Quantity", "2,5", null);
        var sent = Assert.Single(api.DocumentPatches);
        Assert.Equal(new DocumentFieldChange("Line.Quantity", "2.5", null, 1), Assert.Single(sent.Changes));
        Assert.Equal("AAAAAAAAAAE=", sent.RowVersion);
        Assert.Same(row, screen.Details.Lines[0]); // wiersz zmienia się w miejscu — kursor zostaje
        Assert.Equal(2.5m, row.Cell("Quantity"));
        Assert.Equal(7, screen.Selected!.Id);

        // Kategoria istniejącej pozycji idzie polem kategorii (zmienia też podsumowanie), z wersją po poprzednim zapisie.
        await screen.WriteDetail(row, "VatCategory", "1", new CellChoice("1", "KR"));
        Assert.Equal((DocumentFields.VatCategory, (int?)1), (api.DocumentPatches[^1].Changes[0].Field, api.DocumentPatches[^1].Changes[0].Line));
        Assert.Equal("AAAAAAAAAAI=", api.DocumentPatches[^1].RowVersion);

        // Ostatni wiersz dopisuje pozycję, a pod nim pojawia się nowy pusty.
        await screen.WriteDetail(screen.Details.Lines[^1], "Name", "Usługa C", null);
        Assert.Equal(["Usługa A", "Usługa B", "Usługa C", null], screen.Details.Lines.Select(x => x.Cell("Name")));
        // „Nie” w pustym wierszu niczego nie dopisuje.
        await screen.WriteDetail(screen.Details.Lines[^1], "Annex15", "false", null);
        Assert.Equal(3, api.DocumentPatches.Count);

        Assert.True(screen.CanUndo);
        await screen.WriteDetail(row, "Name", "Inna nazwa", null);
        await screen.Undo();
        Assert.Equal("Usługa A", row.Cell("Name"));
        Assert.Contains("Cofnięto", model.Message);
    }

    [Fact]
    public async Task RejectedDetail_StopsChangingDocument_UntilUserDecides()
    {
        var (model, _, screen) = await Open();
        using var _m = model;
        await screen.WriteDetail(screen.Details.Lines[0], "NetAmount", "abc", null);
        Assert.True(screen.HasDetailsDraft);
        screen.Selected = screen.Rows[1];
        Assert.True(model.DiscardPrompt);
        Assert.Equal(7, screen.Selected!.Id);
        model.KeepEditing();
        Assert.Equal(7, screen.Selected!.Id);
        screen.Selected = screen.Rows[1];
        model.ConfirmDiscard();
        Assert.Equal(9, screen.Selected!.Id);
        Assert.False(screen.HasDetailsDraft);
        Assert.Empty(screen.CellStates);
    }

    [Fact]
    public async Task Refresh_KeepsSelectedDocument_AndCountsMonths()
    {
        var (model, api, screen) = await Open();
        using var _m = model;
        api.MonthCounts = [new(202611, 5, 2)];
        await screen.Period.SetRange(202611, 202611);
        await screen.MonthCounting;
        Assert.Equal(7, screen.Selected!.Id);
        Assert.Equal((202601, 202612), (api.MonthRequests[^1].From, api.MonthRequests[^1].To));
        Assert.Equal(2, Assert.Single(screen.MonthCounts).Incomplete);
        screen.OnlyIncomplete = true;
        Assert.True(api.DocumentSearches[^1].OnlyIncomplete);
    }

    [Fact]
    public async Task Operations_HaveTwoGroups_AndCloseLast()
    {
        var (model, _, _) = await Open();
        using var _m = model;
        Assert.Equal(["NewDocument", "UndoDocumentChange", "SearchDocuments", "OpenDocument", "CopyDocument", "RemoveDocument", "DocumentPdfShow", "SettleDocumentVat", "ShowDocumentLedger", "ShowDocumentVat", "AssignDocumentCategories", "FillDocumentsFromCatalog", "FillDocumentRates", "NewDocumentForm", "DocumentsSheet", "CloseDocuments"],
            model.DocumentOperations.Select(x => x.AutomationId));
        Assert.True(model.DocumentOperations[3].Gap);
    }

    [Fact]
    public void DetailsShare_IsStoredPerScreen_AndChecked()
    {
        var path = Path.Combine(Path.GetTempPath(), $"vatowiec-share-{Guid.NewGuid():N}", "login.json");
        try
        {
            var store = new FileLoginPreferencesStore(path);
            var profile = new LoginProfilePreferences("https://localhost:7243/", "fikcyjny", DetailsShares: new() { ["Documents"] = 55 });
            store.Save(new LoginPreferences().WithProfile(profile));
            Assert.Equal(55, Assert.Single(store.Load().Profiles!).DetailsShares!["Documents"]);
            Assert.Throws<LocalLoginStorageException>(() => store.Save(new LoginPreferences().WithProfile(profile with { DetailsShares = new() { ["Documents"] = 99 } })));
        }
        finally { if (Directory.Exists(Path.GetDirectoryName(path))) Directory.Delete(Path.GetDirectoryName(path)!, true); }
    }
}
