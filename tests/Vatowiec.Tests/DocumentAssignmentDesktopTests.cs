using Vatowiec.Desktop;
using Vatowiec.Desktop.ViewModels;
using Vatowiec.SharedContracts;

namespace Vatowiec.Tests;

// ADR-092 §4.7: hurtowe przypisywanie kategorii i rejestru — zaznaczone dokumenty i pozycje (dane fikcyjne).
public sealed class DocumentAssignmentDesktopTests
{
    static DocumentAssignmentDesktopTests() => DocumentDetailsViewModel.Delay = TimeSpan.FromMilliseconds(20);

    internal static WorkspaceTestApi Api(int documents = 4, bool sales = false)
    {
        var api = new WorkspaceTestApi
        {
            AdditionalPermissions = ["ViewDocuments", "EditDocuments"],
            AccountingCategoryList = [new(1, "TOWARY", "Sprzedaż towarów", true), new(2, "KOSZTY", "Pozostałe wydatki", true)],
            MoreRegisters = [new(2, new() { ["Code"] = "ZAKUP", ["Name"] = "Zakup (100%)", ["Kind"] = "Purchase", ["IsActive"] = "true" }, "AAAAAAAAAAE=")]
        };
        // Na przemian sprzedaż i zakup; dokument nr 3 ma już kategorię VAT i rejestr.
        api.DocumentList = [.. Enumerable.Range(1, documents).Select(i => new DocumentListItem(i, 1, "FS", sales || i % 2 == 1 ? "Sale" : "Purchase", $"FV {i}/2026", null, new(2026, 11, 2), null, "PLN", 123m, null, null, 1, "Dane fikcyjne", "AAAAAAAAAAE=")
        { VatCategoryIds = i == 3 ? "1" : null, VatRegisterIds = i == 3 ? "1" : null })];
        foreach (var row in api.DocumentList)
            api.DocumentContents[row.Id] = new(row.Id, WorkspaceTestApi.A, new DocumentData(new DocumentHeaderData(1, Number: row.Number, IssueDate: row.IssueDate, CurrencyCode: "PLN"),
                Lines: [new(1, Name: "Usługa A", NetAmount: 60m, VatAmount: 13.8m, VatRateId: 1, VatCategoryId: row.Id == 3 ? 1 : null), new(2, Name: "Usługa B", NetAmount: 40m, VatAmount: 9.2m, VatRateId: 1, VatCategoryId: row.Id == 3 ? 1 : null)],
                VatSummaries: row.Id == 3 ? [new(1, 1, 100m, 23m)] : null), null, DateTimeOffset.UtcNow, DateTimeOffset.UtcNow, "AAAAAAAAAAE=")
            { LineIds = [row.Id * 10, row.Id * 10 + 1] };
        return api;
    }

    private static async Task<(MainViewModel Model, DocumentsViewModel Screen, List<string> Asked)> Open(WorkspaceTestApi api, bool agree = true)
    {
        var model = await TableViewTests.Open(api);
        await model.OpenDocuments();
        var screen = model.Documents!;
        List<string> asked = [];
        screen.Confirm = text => { asked.Add(text); return Task.FromResult(agree); };
        return (model, screen, asked);
    }

    // ADR-095 §3.9: „Uzupełnij kurs” — sprawdzenie bez zapisu, tylko dokumenty w walucie; kurs dobiera serwer.
    [Fact]
    public async Task FillRates_ChecksThenSavesOnlyForeignDocuments()
    {
        var api = Api();
        api.DocumentList = [.. api.DocumentList.Select(x => x.Id <= 2 ? x with { CurrencyCode = "EUR" } : x)];
        api.BatchAnswer = item => new(item.DocumentId, new DocumentFieldsResponse(api.DocumentList.Single(x => x.Id == item.DocumentId) with { RateVat = 4.25m, RateIncome = 4.25m },
            item.DocumentId == 1 ? ["Kurs VAT i Kurs PIT: 4,2500 (tabela 1/A).", "Inny komunikat"] : ["Kurs VAT i Kurs PIT: zostaje wpisany wcześniej."],
            item.DocumentId == 1 ? new(Guid.NewGuid(), []) : null));
        var (model, screen, _) = await Open(api);
        using var _m = model;
        // W złotych kursu nie ma; w walucie można go wpisać w komórce, także przy numerze KSeF.
        Assert.Equal(DocumentCellWriter.NoRateMessage, screen.CellLock(screen.Rows[3], DocumentFields.RateVat));
        Assert.Null(screen.CellLock(screen.Rows[0] with { KsefNumber = "0000000000-20261102-AAAAAA-01" }, DocumentFields.RateIncome));
        screen.Marked = [.. screen.Rows];
        await screen.FillRates();
        Assert.True(screen.IsRates); Assert.False(screen.ShowsAssignment); Assert.False(screen.ShowsDetails);
        Assert.Equal([1, 2], Assert.Single(api.DocumentBatches).Items.Select(x => x.DocumentId));
        Assert.True(api.DocumentBatches[0].Preview);
        Assert.Equal($"{screen.Rows.First(x => x.Id == 1).Number} — Kurs VAT i Kurs PIT: 4,2500 (tabela 1/A).", Assert.Single(screen.Rates.Notes));
        Assert.Contains(screen.Rates.Reasons, x => x.EndsWith("zostaje wpisany wcześniej."));
        Assert.Equal(2, screen.Rates.Reasons.Count(x => x.EndsWith("nie jest w walucie obcej")));
        await screen.Rates.Save();
        Assert.Equal(1, Assert.Single(api.DocumentBatches[1].Items).DocumentId);
        Assert.Equal(4.25m, screen.Rows.Single(x => x.Id == 1).RateVat);
        screen.ClosePanel();
        Assert.True(screen.ShowsAssignment);
    }

    private static CellChoice Pick(CellChoice[] list, string value) => list.Single(x => x.Value == value);

    [Fact]
    public async Task ManyMarked_ShowAssignment_AndTurnOffSingleDocumentOperations()
    {
        var (model, screen, _) = await Open(Api());
        using var _m = model;
        screen.Marked = [screen.Rows[0]];
        Assert.Equal(1, screen.Selected!.Id);
        Assert.False(screen.IsMany); Assert.False(screen.CanAssign);

        screen.Marked = [.. screen.Rows];
        Assert.True(screen.IsMany); Assert.True(screen.CanAssign);
        Assert.Null(screen.Selected); Assert.False(screen.CanOpen); Assert.False(screen.CanShowPdf);
        Assert.Equal("Zaznaczono: 4 dokumenty (sprzedaż: 2, zakup: 2)", screen.Assignment.Title);
        Assert.Equal([null, "1"], screen.Assignment.SaleRegisters.Select(x => x.Value));
        Assert.Equal([null, "2"], screen.Assignment.PurchaseRegisters.Select(x => x.Value));
        Assert.False(screen.Assignment.CanCheck); // nic nie wybrano

        // Odświeżenie listy zostawia zaznaczenie.
        await screen.Search();
        Assert.Equal([1, 2, 3, 4], screen.Marked.Cast<DocumentListItem>().Select(x => x.Id));
        Assert.All(screen.Marked, x => Assert.Contains(screen.Rows, r => ReferenceEquals(r, x)));

        screen.Marked = [screen.Rows[1]];
        Assert.Equal(2, screen.Selected!.Id);
        Assert.False(screen.IsMany);
    }

    [Fact]
    public async Task Check_WritesNothing_ThenSave_FillsOnlyEmpty_AndUndoRevertsWholeOperation()
    {
        var api = Api();
        var (model, screen, asked) = await Open(api);
        using var _m = model;
        screen.Marked = [.. screen.Rows];
        var panel = screen.Assignment;
        panel.VatCategory = Pick(panel.VatCategories, "1");
        panel.SaleRegister = Pick(panel.SaleRegisters, "1");
        panel.PurchaseRegister = Pick(panel.PurchaseRegisters, "2");
        Assert.True(panel.CanCheck); Assert.False(panel.CanSave);
        await panel.Check();
        Assert.True(Assert.Single(api.DocumentBatches).Preview);
        Assert.All(api.DocumentList.Where(x => x.Id != 3), x => Assert.Null(x.VatRegisterIds));
        Assert.Contains("3 dokumenty", panel.Status);
        Assert.Contains("FV 3/2026", Assert.Single(panel.Reasons));

        await panel.Save();
        Assert.Equal(["1", "2", "1", "2"], screen.Rows.Select(x => x.VatRegisterIds));
        Assert.All(screen.Rows, x => Assert.Equal("1", x.VatCategoryIds));
        Assert.Empty(asked);
        // Pominięty zostaje zaznaczony, a powód jest w komunikacie i w panelu.
        Assert.Equal(3, Assert.IsType<DocumentListItem>(Assert.Single(screen.Marked)).Id);
        Assert.Contains("Zapisano: 3 dokumenty. Pominięte: 1", model.Message);

        Assert.Contains("3 dokumenty", screen.UndoHint);
        await screen.Undo();
        Assert.Equal([null, null, "1", null], screen.Rows.Select(x => x.VatRegisterIds));
        Assert.Equal([null, null, "1", null], screen.Rows.Select(x => x.VatCategoryIds));
        Assert.False(screen.CanUndo);
        Assert.Contains("Cofnięto: 3 dokumenty", model.Message);
    }

    [Fact]
    public async Task ChangingChoiceAfterCheck_RequiresNewCheck_AndReplaceSendsSeenValue()
    {
        var api = Api(sales: true);
        var (model, screen, _) = await Open(api);
        using var _m = model;
        screen.Marked = [.. screen.Rows];
        var panel = screen.Assignment;
        panel.SaleAccounting = Pick(panel.AccountingCategories, "1");
        await panel.Check();
        Assert.True(panel.CanSave);
        panel.SaleAccounting = Pick(panel.AccountingCategories, "2");
        Assert.False(panel.CanSave);
        panel.SaleRegister = Pick(panel.SaleRegisters, "1");
        panel.Replace = true;
        await panel.Check();
        var item = api.DocumentBatches[^1].Items.Single(x => x.DocumentId == 3).Request;
        Assert.False(item.OnlyEmpty);
        Assert.Equal(new DocumentFieldChange(DocumentFields.VatRegister, "1", "1"), item.Changes.Single(x => x.Field == DocumentFields.VatRegister));
    }

    // §11.15: opis dla wszystkich zaznaczonych; pusty niczego nie zmienia.
    [Fact]
    public async Task Description_GoesToAllMarked_EmptyMeansNoChange()
    {
        var api = Api(sales: true);
        var (model, screen, _) = await Open(api);
        using var _m = model;
        screen.Marked = [.. screen.Rows];
        var panel = screen.Assignment;
        panel.Description = "   ";
        Assert.False(panel.CanCheck);
        panel.Description = " Usługi księgowe ";
        await panel.Check();
        var item = api.DocumentBatches[^1].Items[0].Request;
        Assert.True(item.OnlyEmpty);
        Assert.Equal(new DocumentFieldChange(DocumentFields.Description, "Usługi księgowe", null), Assert.Single(item.Changes));
        // Ctrl+Enter w kolumnie opisu: wpisany tekst dla wszystkich zaznaczonych, wcześniejszy wybór kategorii znika.
        panel.VatCategory = Pick(panel.VatCategories, "1");
        await screen.WriteCell(screen.Rows[0], DocumentFields.Description, "Najem", null, toMarked: true);
        Assert.Equal(("Najem", (string?)null), (panel.Description, panel.VatCategory.Value));
    }

    [Fact]
    public async Task Questions_AreAskedOnce_AndRefusalOfOneDocument_DoesNotStopOthers()
    {
        var api = Api(sales: true);
        DocumentQuestion sent = new("vat_sent", "Ewidencja za listopad 2026 została wysłana. Zmiana będzie wymagała korekty JPK. Zmienić?");
        api.BatchAnswer = item => item.DocumentId == 4 ? new(4, Code: "period_closed", Message: "Miesiąc listopad 2026 jest zamknięty.")
            : item.DocumentId <= 2 && item.Request.Agreement != $"zgoda-{item.DocumentId}" ? new(item.DocumentId, Questions: new($"zgoda-{item.DocumentId}", [sent])) : null;
        var (model, screen, asked) = await Open(api);
        using var _m = model;
        screen.Marked = [screen.Rows[0], screen.Rows[1], screen.Rows[3]];
        var panel = screen.Assignment;
        panel.VatCategory = Pick(panel.VatCategories, "1");
        await panel.Check();
        Assert.Equal([sent.Message + " (2 dokumenty)"], panel.Notes);
        Assert.Equal(["FV 4/2026 — Miesiąc listopad 2026 jest zamknięty."], panel.Reasons);

        await panel.Save();
        Assert.Contains("2 dokumenty", Assert.Single(asked));
        Assert.Equal(["1", "1", "1", null], screen.Rows.Select(x => x.VatCategoryIds));
        Assert.Equal(4, screen.Selected!.Id);
        // Inne dokumenty: wybór zaczyna się od nowa.
        screen.Marked = [screen.Rows[0], screen.Rows[1]];
        Assert.Equal("1", panel.VatCategory.Value);
        screen.Marked = [screen.Rows[2], screen.Rows[3]];
        Assert.Null(panel.VatCategory.Value);
    }

    [Fact]
    public async Task NoAgreement_SavesNothing()
    {
        var api = Api(sales: true);
        api.BatchAnswer = item => new(item.DocumentId, Questions: new("zgoda", [new("vat_sent", "Wysłano.")]));
        var (model, screen, asked) = await Open(api, agree: false);
        using var _m = model;
        screen.Marked = [screen.Rows[0], screen.Rows[1]];
        screen.Assignment.VatCategory = Pick(screen.Assignment.VatCategories, "1");
        await screen.Assignment.Check();
        await screen.Assignment.Save();
        Assert.Single(asked);
        Assert.All(api.DocumentBatches, x => Assert.True(x.Preview));
        Assert.False(screen.CanUndo);
    }

    [Fact]
    public async Task LostResponse_CanBeFinished_WithTheSameOperationKeys()
    {
        var api = Api(120, sales: true);
        var (model, screen, _) = await Open(api);
        using var _m = model;
        await screen.MarkAll();
        Assert.Equal(120, screen.Marked.Count); // doczytano drugą porcję
        var panel = screen.Assignment;
        panel.VatCategory = Pick(panel.VatCategories, "1");
        await panel.Check();
        Assert.Equal([50, 50, 19 + 1], api.DocumentBatches.Select(x => x.Items.Length));
        api.DocumentBatches.Clear();
        api.LoseBatchResponse = true;
        await panel.Save();
        Assert.Contains("Naciśnij „Zapisz”", panel.Status);
        Assert.True(panel.CanSave); Assert.False(panel.CanCheck);
        await panel.Save();
        Assert.Equal(api.DocumentBatches[0].Items.Select(x => x.Request.OperationId), api.DocumentBatches[1].Items.Select(x => x.Request.OperationId));
        Assert.All(screen.Rows, x => Assert.Equal("1", x.VatCategoryIds));
        Assert.Contains("Zapisano: 119 dokumentów", model.Message);
        await screen.Undo();
        Assert.Equal(1, screen.Rows.Count(x => x.VatCategoryIds == "1")); // tylko ten, który miał kategorię wcześniej
    }

    [Fact]
    public async Task CtrlEnterInCell_FillsMarked_AfterCheck_AndOnlyCategoriesRegisterAndDescription()
    {
        var api = Api();
        var (model, screen, _) = await Open(api);
        using var _m = model;
        screen.Marked = [.. screen.Rows];
        var focused = 0;
        screen.Assignment.SaveFocusRequested += () => focused++;
        await screen.WriteCell(screen.Rows[1], DocumentFields.VatRegister, "2", new("2", "Zakup (100%)"), true);
        Assert.Equal("2", screen.Assignment.PurchaseRegister.Value);
        Assert.Null(screen.Assignment.SaleRegister.Value);
        Assert.Equal([2, 4], Assert.Single(api.DocumentBatches).Items.Select(x => x.DocumentId));
        Assert.Equal(1, focused);
        Assert.Empty(api.DocumentPatches);

        await screen.WriteCell(screen.Rows[0], DocumentFields.Notes, "uwaga", null, true);
        Assert.Contains("pojedynczo", model.Message);
        Assert.Empty(api.DocumentPatches);
        // Zwykły Enter zmienia tylko swój wiersz.
        await screen.WriteCell(screen.Rows[0], DocumentFields.VatCategory, "1", new("1", "KR"));
        Assert.Single(api.DocumentPatches);
    }

    [Fact]
    public async Task CtrlEnterInLines_IsOneSave_AndAsksBeforeReplacing()
    {
        var api = Api(sales: true);
        var (model, screen, asked) = await Open(api);
        using var _m = model;
        screen.Selected = screen.Rows[0];
        await screen.Details.Loading;
        var lines = screen.Details.Lines;
        screen.Details.MarkedLines = [.. lines]; // razem z pustym wierszem, który się nie liczy
        await screen.WriteDetail(lines[0], DocumentFields.AccountingCategory, "1", new("1", "TOWARY"), true);
        Assert.Equal([1, 2], Assert.Single(api.DocumentPatches).Changes.Select(x => x.Line!.Value));
        Assert.Empty(asked);

        await screen.WriteDetail(lines[0], DocumentFields.AccountingCategory, "2", new("2", "KOSZTY"), true);
        Assert.Single(asked);
        Assert.Equal("2", screen.Rows[0].AccountingCategoryIds);
        await screen.Undo();
        Assert.Equal("1", screen.Rows[0].AccountingCategoryIds);
    }

    [Fact]
    public async Task DetailsDraft_AsksBeforeMarkingMany()
    {
        var (model, screen, _) = await Open(Api());
        using var _m = model;
        screen.Selected = screen.Rows[0];
        await screen.Details.Loading;
        await screen.WriteDetail(screen.Details.Lines[0], "NetAmount", "abc", null);
        screen.Marked = [screen.Rows[0], screen.Rows[1]];
        Assert.True(model.DiscardPrompt);
        Assert.False(screen.IsMany);
        model.ConfirmDiscard();
        Assert.True(screen.IsMany);
    }

    // Błąd CI 2026-12-23: przywrócenie poprzedniego zaznaczenia po pytaniu o niezapisaną wartość odczytywało stare zaznaczenie przed
    // „Porzuć”, a zapisywało je po nim — zaznaczenie wielu dokumentów znikało. Wyścig rzadki, więc wiele powtórzeń
    // (bez poprawki ok. 4% przebiegów kończyło się błędem).
    [Fact]
    public async Task DetailsDraft_RestoreNeverUndoesConfirmedMarking()
    {
        var failures = 0;
        for (var n = 0; n < 150; n++)
        {
            var (model, screen, _) = await Open(Api());
            using var _m = model;
            screen.Selected = screen.Rows[0];
            await screen.Details.Loading;
            await screen.WriteDetail(screen.Details.Lines[0], "NetAmount", "abc", null);
            screen.Marked = [screen.Rows[0], screen.Rows[1]];
            model.ConfirmDiscard();
            await Task.Delay(1);
            if (!screen.IsMany) failures++;
        }
        Assert.Equal(0, failures);
    }
}
