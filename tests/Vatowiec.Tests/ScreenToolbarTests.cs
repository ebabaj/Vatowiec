using Vatowiec.Desktop.Services;
using Vatowiec.Desktop.ViewModels;
using Vatowiec.SharedContracts;

namespace Vatowiec.Tests;

// ADR-079 (uwagi właściciela 2026-12-12 do ekranu Dokumenty): filtry kierunku i rodzaju działają od razu, okres na pasku
// jest zwarty („11.2026”, zakres symbolicznie) i ustawia się dwoma kalendarzami, komunikaty mają kolor według rodzaju.
public sealed class ScreenToolbarTests
{
    [Theory]
    [InlineData(202611, 202611, "11.2026")]
    [InlineData(202601, 202612, "2026")]
    [InlineData(202501, 202612, "2025–2026")]
    [InlineData(202601, 202603, "01–03.2026")]
    [InlineData(202511, 202602, "11.2025–02.2026")]
    public void ShortLabel_IsCompact(int from, int to, string expected) => Assert.Equal(expected, TablePeriods.ShortLabel(from, to));

    [Fact]
    public async Task PeriodState_SetsRangeFromTwoCalendars_AndArrowsMoveWholeRange()
    {
        var reads = 0;
        var state = new TablePeriodState(TablePeriods.DateKinds, null, () => { reads++; return Task.CompletedTask; }, _ => { }, new DateOnly(2026, 11, 15));
        Assert.Equal("11.2026", state.ShortLabel);
        await state.SetRange(202606, 202604); // odwrócona kolejność — zamieniona
        Assert.Equal((202604, 202606, true, "04–06.2026"), (state.Value.From, state.Value.To, state.IsRange, state.ShortLabel));
        await state.Next(); // kwartał → następny kwartał
        Assert.Equal((202607, 202609), (state.Value.From, state.Value.To));
        await state.SetRange(202601, 202612);
        await state.Previous(); // rok → poprzedni rok
        Assert.Equal("2025", state.ShortLabel);
        await state.SetRange(202503, 202503); // ten sam miesiąc — jeden miesiąc
        Assert.False(state.IsRange); Assert.Equal("03.2025", state.ShortLabel);
        await state.Next();
        Assert.Equal("04.2025", state.ShortLabel);
        var before = reads;
        await state.SetRange(202504, 202504); // bez zmiany — lista nie jest czytana ponownie
        Assert.Equal(before, reads);
    }

    [Fact]
    public async Task Documents_DirectionAndKindFilterReloadListImmediately()
    {
        var api = new WorkspaceTestApi { AdditionalPermissions = ["ViewDocuments", "EditDocuments"] };
        var model = await TableViewTests.Open(api);
        await model.OpenDocuments();
        var screen = model.Documents!;
        var searches = api.DocumentSearches.Count;
        screen.Direction = DocumentsViewModel.Directions.Single(x => x.Code == "Purchase");
        Assert.Equal(searches + 1, api.DocumentSearches.Count);
        Assert.Equal(("Purchase", 0), (api.DocumentSearches[^1].Direction, api.DocumentSearches[^1].Offset));
        screen.KindFilter = screen.KindFilters[1];
        Assert.Equal(searches + 2, api.DocumentSearches.Count);
        Assert.Equal(screen.KindFilters[1].Id, api.DocumentSearches[^1].DocumentKindId);
        // Chwilowy pusty wybór (odświeżenie listy w polu) i ta sama wartość niczego nie zmieniają.
        screen.KindFilter = null!; screen.Direction = DocumentsViewModel.Directions.Single(x => x.Code == "Purchase");
        Assert.Equal(searches + 2, api.DocumentSearches.Count);
        Assert.Equal(screen.KindFilters[1], screen.KindFilter);
    }

    [Theory]
    [InlineData("Zapisano widok tabeli.", MessageTone.Info)]
    [InlineData("Usunięto firmę domyślną.", MessageTone.Info)]
    [InlineData("Wybierz co najmniej jedną kolumnę.", MessageTone.Warning)]
    [InlineData("Hasło wymaga zmiany. Ustaw własne hasło przed dalszą pracą.", MessageTone.Warning)]
    [InlineData("Zamknięto okno kolumn bez zastosowania zmian — tabela ma poprzedni układ.", MessageTone.Warning)]
    [InlineData("Nie można połączyć się z API. Sprawdź adres HTTPS serwera.", MessageTone.Error)]
    [InlineData("Odmowa zapisu układu. Odśwież dostęp do firmy lub zmień wymagane hasło.", MessageTone.Error)]
    [InlineData("Brak uprawnień do kartoteki kontrahentów.", MessageTone.Error)]
    public void MessageTone_IsRecognizedFromText(string text, MessageTone expected) => Assert.Equal(expected, MessageTones.Infer(text));

    [Fact]
    public async Task MessageTone_ErrorFromRun_AndWarningForLockedCell()
    {
        var api = new WorkspaceTestApi { AdditionalPermissions = ["ViewDocuments", "EditDocuments"] };
        var model = await TableViewTests.Open(api);
        model.ReportLockedCell(DocumentCellWriter.KsefLockMessage);
        Assert.Equal(MessageTone.Warning, model.MessageTone);
        model.ReportUnexpectedError(new InvalidOperationException());
        Assert.Equal(MessageTone.Error, model.MessageTone);
        Assert.Same(MessageTones.ErrorBrush, model.MessageBrush);
        // Błąd serwera z treścią biznesową bez „oznak błędu” w tekście — nadal czerwony, bo pochodzi z obsługi wyjątku.
        api.SearchError = new ApiException(409, "Kod jest już używany przez innego kontrahenta.");
        await model.LoadContractors();
        Assert.Equal("Kod jest już używany przez innego kontrahenta.", model.Message);
        Assert.Equal(MessageTone.Error, model.MessageTone);
    }

    // --- Uwagi właściciela 2026-12-12 (druga tura, ADR-079 §9) --------------------------------------------------------

    [Fact]
    public async Task ColumnTicks_SaveAtOnce_ConfirmationDisappears_AndLastColumnStays()
    {
        var previous = MainViewModel.LayoutConfirmationVisibleFor;
        MainViewModel.LayoutConfirmationVisibleFor = TimeSpan.FromMilliseconds(50);
        try
        {
            var api = new WorkspaceTestApi();
            using var model = await TableViewTests.Open(api);
            var writes = api.LayoutWrites.Count;
            await model.ChangeColumnVisibility("Contractors", "Regon", true);
            Assert.Contains(model.ContractorColumns, c => c.Id == "Regon");
            Assert.Equal(writes + 1, api.LayoutWrites.Count);
            // Potwierdzenie zielone i znika po chwili (nie „świeci się cały czas”).
            Assert.Equal("Zapisano układ tabeli.", model.TableLayoutStatus);
            Assert.Same(MessageTones.InfoBrush, model.TableLayoutStatusBrush);
            for (var i = 0; i < 100 && model.TableLayoutStatus.Length > 0; i++) await Task.Delay(20);
            Assert.Equal("", model.TableLayoutStatus);
            // „Przywróć domyślny układ” — widok fabryczny, bez Regon.
            await model.SaveTableLayoutAs("Contractors", installation: false, reset: true);
            Assert.DoesNotContain(model.ContractorColumns, c => c.Id == "Regon");
            Assert.True(api.LayoutWrites[^1].Reset);
        }
        finally { MainViewModel.LayoutConfirmationVisibleFor = previous; }
    }

    [Fact]
    public async Task AutoFilter_TurnedOffPerTable_ClearsItsFilters_AndIsRemembered()
    {
        var api = new WorkspaceTestApi { AdditionalPermissions = ["ViewDocuments", "EditDocuments"] };
        var preferences = new MemoryLoginPreferencesStore();
        using var model = await TableViewTests.Open(api, preferences);
        await model.OpenDocuments();
        await model.ApplyFilter("Documents", "KindSymbol", new TableFilter("KindSymbol", ["FS"]));
        Assert.NotEmpty(model.FiltersOf("Documents"));
        await model.SetAutoFilter("Documents", false);
        Assert.Equal(["Documents"], model.AutoFilterOffTables);
        Assert.Empty(model.FiltersOf("Documents"));
        Assert.Null(api.DocumentSearches[^1].Filters);
        // Zapamiętane lokalnie dla API/loginu — po ponownym otwarciu programu autofiltr dokumentów nadal wyłączony.
        using var restarted = await TableViewTests.Open(api, preferences);
        Assert.Equal(["Documents"], restarted.AutoFilterOffTables);
        await restarted.SetAutoFilter("Documents", true);
        Assert.Empty(restarted.AutoFilterOffTables);
    }

    [Fact]
    public async Task SortOnDoubleClick_IsOffByDefault_AndIsRememberedForUser()
    {
        var api = new WorkspaceTestApi();
        var preferences = new MemoryLoginPreferencesStore();
        using var model = await TableViewTests.Open(api, preferences);
        Assert.False(model.SortsOnDoubleClick);
        model.TableZoom = 120;
        await model.SetSortOnDoubleClick(true);
        // Po ponownym otwarciu programu wybór zostaje, razem z pozostałymi ustawieniami.
        using var restarted = await TableViewTests.Open(api, preferences);
        Assert.Equal((true, 120d), (restarted.SortsOnDoubleClick, restarted.TableZoom));
        await restarted.SetSortOnDoubleClick(false);
        using var again = await TableViewTests.Open(api, preferences);
        Assert.False(again.SortsOnDoubleClick);
    }

    [Fact]
    public async Task DocumentCount_GoesToStatusBar_MatchingOfAllInPeriod()
    {
        var api = new WorkspaceTestApi { AdditionalPermissions = ["ViewDocuments", "EditDocuments"], DocumentCount = new(1, 5) };
        using var model = await TableViewTests.Open(api);
        await model.OpenDocuments();
        Assert.Equal("Dokumenty: 1 z 5", model.StatusCountText);
        Assert.Equal("", model.Documents!.Status); // pod tabelą tylko brak wyników
        api.DocumentCount = new(5, 5); await model.Documents.Search();
        Assert.Equal("Dokumenty: 5", model.StatusCountText);
        api.DocumentCount = null; await model.Documents.Search(); // starsze API — liczba wczytanych wierszy
        Assert.Equal("Dokumenty: 1", model.StatusCountText);
        // Po zamknięciu — liczba ekranu, na który program wrócił (kartoteka kontrahentów, ADR-079 §10).
        model.CloseDocumentArea();
        Assert.Equal("Kontrahenci: 1", model.StatusCountText);
    }

    [Fact]
    public void NarrowColumns_AreAllowed_AndAllDocumentFieldsAreColumns()
    {
        Assert.True(TableLayouts.ValidWidth(40)); // „Rodzaj” zwężony do kodu (FS, FZ)
        Assert.False(TableLayouts.ValidWidth(10));
        var ids = TableCatalog.Documents.Columns.Select(c => c.Id).ToArray();
        foreach (var id in new[] { "IssuePlace", "Notes", "PeriodFrom", "NetTotal", "VatTotal", "CounterpartyTaxId", "CounterpartyApartmentNo",
            "CounterpartyCity", DocumentFields.ItemName, "FirstLineQuantity", "FirstLineUnitPriceNet", "LineCount", "InVatRegister", "InLedger" })
            Assert.Contains(id, ids);
        // „Wymaga uwagi” (ADR-055 §10) widać od razu, tak jak kategorie i ewidencja VAT (ADR-092 §4.1). Pozostałe kolumny są ukryte do czasu wyboru, a każda ma pole w wierszu listy (komórka czyta je po nazwie).
        // „W księdze” (ADR-092 §11.14) — też od razu.
        Assert.All(TableCatalog.Documents.Columns.Where(c => c.Order > 18 && c.Id is not ("Attention" or "InLedger")), c => Assert.False(c.DefaultVisible));
        Assert.All(TableCatalog.Documents.Columns, c => Assert.NotNull(typeof(DocumentListItem).GetProperty(c.Id)));
    }

    // ADR-079 §10 (polecenie właściciela 2026-12-12: „Tabela Dokumenty jest referencyjna — wszystkie w tym samym stylu”):
    // każdy ekran z tabelą ma operacje w swojej kolumnie po prawej („Kolumny…”, „Zamknij” na końcu), okno nie dubluje jej
    // własną kolumną, a liczba wierszy jest na pasku stanu.
    [Fact]
    public async Task TableScreens_FollowDocumentsTemplate_OperationsAndStatusBarCount()
    {
        var api = new WorkspaceTestApi { AdditionalPermissions = ["ViewDocuments", "EditDocuments", "ViewExchangeRates"] };
        using var model = await TableViewTests.Open(api);
        static void Check(WorkspaceOperation[] operations)
        {
            Assert.True(operations[^1].IsClose, "„Zamknij” nie jest ostatni");
            Assert.Single(operations, x => x.IsClose);
            Assert.DoesNotContain(operations, x => x.Label.StartsWith("Kolumny", StringComparison.Ordinal)); // ADR-092: tylko prawy przycisk nagłówka
            Assert.Equal(operations.Length, operations.Select(x => x.AutomationId).Distinct().Count());
        }

        await model.OpenKsef();
        Check(model.KsefOperations);
        Assert.Empty(model.WindowOperations);
        Assert.StartsWith("Faktury: ", model.StatusCountText);
        model.CloseDocumentArea();

        await model.OpenVatImport();
        Check(model.VatImportOperations);
        Assert.Empty(model.WindowOperations);
        Assert.Equal($"Importy: {api.VatImportList.Count}", model.StatusCountText);
        Assert.False(model.VatImportOperations.Single(x => x.AutomationId == "VatImportRun").Command.CanExecute(null)); // bez pliku
        model.CloseDocumentArea();

        await model.OpenDocumentDictionaries();
        Check(model.DictionaryOperations);
        Assert.Empty(model.WindowOperations);
        Assert.StartsWith("Wpisy: ", model.StatusCountText);
        Assert.DoesNotContain(model.DictionaryOperations, x => x.AutomationId == "SaveDictionaryEntry");
        model.DocumentDictionaries!.New(); // formularz wpisu — zapis i anulowanie na górze kolumny
        Assert.Equal(["SaveDictionaryEntry", "CancelDictionaryEntry"], model.DictionaryOperations.Take(2).Select(x => x.AutomationId));
        model.CancelDictionaryEntry();
        model.CloseDocumentArea();

        await model.OpenVatRegisters();
        Check(model.VatRegisterOperations);
        Assert.Empty(model.WindowOperations);
        Assert.Equal("Wiersze ewidencji: 0", model.StatusCountText);
        model.CloseDocumentArea();

        await model.OpenDeclarations();
        Check(model.DeclarationOperations);
        Assert.Empty(model.WindowOperations);
        Assert.Equal(("Deklaracje: 0", "Brak deklaracji."), (model.StatusCountText, model.Declarations!.Status));
        Assert.False(model.DeclarationOperations.Single(x => x.AutomationId == "DeclarationAdd").Command.CanExecute(null)); // bez okna — brak wyboru pliku
        model.CloseDocumentArea();

        await model.OpenCurrencies();
        Assert.StartsWith("Kursy: ", model.StatusCountText);
        model.Currencies!.ShowCurrencySettings(true);
        Assert.StartsWith("Waluty: ", model.StatusCountText);
    }

    // Uwaga właściciela 2026-12-13: dokument otwarty z rejestru VAT wraca do tego samego ekranu rejestru (okres, wskazany
    // wiersz), a okres wybrany na jednym ekranie z miesiącami jest okresem kolejnego (nie wraca do domyślnego).
    [Fact]
    public async Task DocumentFromVatRegister_ReturnsToSameRegister_AndWorkingPeriodIsShared()
    {
        var api = new WorkspaceTestApi { AdditionalPermissions = ["ViewDocuments", "EditDocuments"] };
        api.VatEntryRows = [new(7, 42, "Sale", 1, "Sprzedaż", 202601, 1, null, "FS", "FS/1/2026", null, null, null, "Kontrahent Testowy", null,
            "Regular", true, null, false, null, "AA==", [new("K_19", 100m), new("K_20", 23m)], [], 23m)];
        using var model = await TableViewTests.Open(api);
        await model.OpenVatRegisters();
        var register = model.VatRegisters!;
        await register.Period.SetRange(202601, 202601);
        register.Current = register.Rows.Single();

        await model.OpenDocumentFromVatRegisters(42);
        Assert.True(model.Documents!.IsEditing);
        Assert.Equal("Wróć do rejestru VAT (Esc)", model.DocumentOperations[^1].Label);
        model.CloseDocumentEditor();
        Assert.True(model.IsVatRegistersScreen);
        Assert.Same(register, model.VatRegisters);
        Assert.Null(model.Documents);
        Assert.False(model.IsDocumentFromVatRegisters);
        Assert.Equal(202601, register.Period.From);
        Assert.Equal(7, register.Current?.Item.Id);
        Assert.Equal(202601, api.VatEntrySearches[^1].Period.From); // odświeżony po powrocie, w tym samym miesiącu

        model.CloseDocumentArea();
        await model.OpenDocuments();
        Assert.Equal(202601, model.Documents!.Period.From);
        await model.Documents.Period.Next();
        model.CloseDocumentArea();
        await model.OpenVatRegisters();
        Assert.Equal((202602, 202602), (model.VatRegisters!.Period.From, model.VatRegisters.Period.To));
        model.CloseDocumentArea();
        await model.OpenKsef();
        Assert.Equal(202602, model.Ksef!.Period.From);
    }
}
