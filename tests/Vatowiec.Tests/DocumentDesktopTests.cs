using Vatowiec.Desktop.Services;
using Vatowiec.Desktop.ViewModels;
using Vatowiec.SharedContracts;

namespace Vatowiec.Tests;

// ADR-049: ekrany DOKUMENTY i słowników w kliencie Avalonia (model widoku, bez serwera).
public sealed class DocumentDesktopTests
{
    [Fact]
    public async Task Documents_ListNewLineIndexesPolishNumbersAndSave()
    {
        var api = new WorkspaceTestApi { AdditionalPermissions = ["ViewDocuments", "EditDocuments"] };
        var model = await TableViewTests.Open(api);
        Assert.True(model.CanViewDocuments); Assert.True(model.CanEditDocuments);
        await model.OpenDocuments();
        var screen = Assert.IsType<DocumentsViewModel>(model.Documents);
        Assert.True(model.IsDocumentsScreen); Assert.False(model.IsBrowsingWorkspace);
        Assert.Equal("Dane fikcyjne", Assert.Single(screen.Rows).CounterpartyName);

        screen.New();
        var editor = Assert.IsType<DocumentEditor>(screen.Editor);
        Assert.Equal(1, editor.Kind?.Id);
        editor.AddLine(); editor.AddLine();
        editor.Lines[1].Name = "Druga"; editor.Lines[1].NetAmount = "1 234,50";
        editor.Descriptions.Add(new DescriptionRow(editor.Choices) { Kind = editor.Choices.DescriptionKinds[0], Line = editor.Choices.LineChoices[2], Value = "Opis drugiej" });
        editor.TotalAmount = "1518,44";
        Assert.True(screen.IsDirty); Assert.True(model.HasUnsavedChanges);
        // Usunięcie pierwszej pozycji przesuwa wskazanie opisu z pozycji 2 na 1.
        editor.RemoveLine(editor.Lines[0]);
        Assert.Equal(0, editor.Descriptions[0].Line.Id);
        await screen.Save();
        var saved = Assert.Single(api.SavedDocuments);
        Assert.NotNull(saved.OperationId); Assert.Null(saved.RowVersion);
        Assert.Equal(1234.50m, Assert.Single(saved.Data.Lines!).NetAmount);
        Assert.Equal(0, Assert.Single(saved.Data.Descriptions!).LineIndex);
        Assert.Equal(1518.44m, saved.Data.Header.TotalAmount);
        Assert.False(screen.Editor!.IsNew); Assert.False(screen.IsDirty);

        screen.Editor.TotalAmount = "12x";
        await screen.Save();
        Assert.Contains("wpisz liczbę", model.Message);
        Assert.Single(api.SavedDocuments);

        await screen.OpenId(7);
        Assert.Equal("FV 1/2026", screen.Editor!.Number);
        screen.Editor.Notes = "zmiana";
        await screen.Save();
        Assert.Equal("AAAAAAAAAAE=", api.SavedDocuments[^1].RowVersion);
        Assert.Null(api.SavedDocuments[^1].OperationId);
    }

    // ADR-065: przycisk wizualizacji według sprawdzenia na serwerze; dymek z brakami; komunikat o oryginale z KSeF.
    [Fact]
    public async Task Documents_PdfFollowsServerCheckAndTellsWhenKsefOriginalIsShown()
    {
        var temp = DocumentTempFiles.RootForTests.Value = Path.Combine(Path.GetTempPath(), "VatowiecTempFilesTest", Guid.NewGuid().ToString("N"));
        DocumentsViewModel.PdfCheckDelay = TimeSpan.Zero;
        const string ksef = "5555555555-20261102-0123456789AB-01";
        var api = new WorkspaceTestApi { AdditionalPermissions = ["ViewDocuments", "EditDocuments"] };
        api.DocumentList = [api.DocumentList[0], api.DocumentList[0] with { Id = 9, Number = "FV 9/2026" }];
        api.DocumentPdfChecks[7] = new(7, true, DocumentPdfSources.Ksef, ksef, []);
        var model = await TableViewTests.Open(api);
        await model.OpenDocuments();
        var screen = model.Documents!;
        var opened = new List<string>();
        Task Open(string path) { opened.Add(path); return Task.CompletedTask; }
        try
        {
            Assert.Equal((false, "Wskaż dokument na liście."), (screen.CanShowPdf, screen.PdfHint));

            // Dokument bez danych FA(3): przycisk nieaktywny, dymek z brakami, nic nie generujemy.
            screen.Selected = screen.Rows[1];
            await screen.PdfChecking;
            Assert.False(screen.CanShowPdf);
            Assert.Contains("• Brak numeru faktury (P_2).", screen.PdfHint);
            await screen.ShowPdf(Open);
            Assert.Empty(api.DocumentPdfs);

            // Dokument pobrany z KSeF: oryginał, plik nazwany numerem KSeF, dyskretna informacja w komunikacie.
            screen.Selected = screen.Rows[0];
            await screen.PdfChecking;
            Assert.Equal((true, "Wizualizacja oryginału faktury z KSeF."), (screen.CanShowPdf, screen.PdfHint));
            await screen.ShowPdf(Open);
            Assert.Equal([7], api.DocumentPdfs);
            Assert.EndsWith(ksef + ".pdf", Assert.Single(opened));
            Assert.Equal($"Wizualizacja oryginału faktury z KSeF ({ksef}).", model.Message);

            // Formularz: zapisany dokument; po zapisie ponowne sprawdzenie; niezapisane zmiany — wersja zapisana z uwagą.
            api.DocumentPdfChecks[7] = new(7, true, DocumentPdfSources.Document, null, []);
            await screen.OpenId(7);
            await screen.PdfChecking;
            Assert.Equal((true, "Wizualizacja z danych dokumentu (wzór FA(3)), znak wodny „WERSJA ROBOCZA”."), (screen.CanShowPdf, screen.PdfHint));
            screen.Editor!.Notes = "zmiana";
            opened.Clear();
            await screen.ShowPdf(Open);
            Assert.EndsWith("FV_1_2026.pdf", Assert.Single(opened));
            Assert.Equal("Wersja robocza z danych dokumentu (wzór FA(3), bez numeru KSeF i kodu QR). Niezapisane zmiany formularza nie są w niej uwzględnione.",
                model.Message);

            // Numer KSeF w dokumencie bez oryginału w skrzynce — kopia (znak wodny), bez kodu QR.
            api.DocumentPdfChecks[7] = new(7, true, DocumentPdfSources.Document, "1111111111-20261102-0123456789AB-01", []);
            await screen.OpenId(7);
            await screen.PdfChecking;
            Assert.Contains("„KOPIA — NIE ORYGINAŁ Z KSeF”", screen.PdfHint);
            await screen.ShowPdf(Open);
            Assert.Equal("Kopia z danych dokumentu (wzór FA(3), numer KSeF 1111111111-20261102-0123456789AB-01, bez kodu QR) — nie oryginał z KSeF, którego nie ma w skrzynce.",
                model.Message);

            screen.New();
            Assert.Equal((false, "Zapisz dokument, żeby zobaczyć wizualizację."), (screen.CanShowPdf, screen.PdfHint));
        }
        finally { if (Directory.Exists(temp)) Directory.Delete(temp, true); }
    }

    // ADR-066: przelew — domyślny rachunek sprzedawcy w walucie dokumentu wstawia się sam i zmienia z walutą;
    // rachunek wybrany przez użytkownika jest ważniejszy.
    [Fact]
    public async Task Documents_TransferTakesSellerDefaultAccountForCurrency_UserChoiceWins()
    {
        var api = new WorkspaceTestApi { AdditionalPermissions = ["ViewDocuments", "EditDocuments"] };
        var company = Guid.Empty;
        DetailResponse Account(int id, string number, string? currency, bool isDefault, bool active = true) =>
            new(id, company, 0, "bank-accounts", new() { AccountNumber = number, CurrencyCode = currency, IsDefault = isDefault, IsActive = active }, "AAAAAAAAAAE=");
        api.BankAccountsByContractor[0] =
        [
            Account(20, "PL00 0000 0000 0000 0000 0000 0000", null, true),
            Account(21, "PL11 1111 1111 1111 1111 1111 1111", "PLN", true),
            Account(22, "DE22 2222 2222 2222 2222 22", "EUR", true),
            Account(24, "PL44 4444 4444 4444 4444 4444 4444", "PLN", false),
        ];
        var model = await TableViewTests.Open(api);
        await model.OpenDocuments();
        var screen = model.Documents!;
        screen.New();
        var editor = screen.Editor!;
        var c = editor.Choices;
        editor.Parties.Add(new PartyRow(c) { Role = c.PartyRoles[0], Contractor = c.Contractor(0) });
        editor.AddPayment();
        Assert.Empty(editor.BankAccounts);

        // Wybranie przelewu: waluta pusta = PLN, domyślny rachunek PLN (pierwszeństwo przed rachunkiem bez waluty).
        editor.Payments[0].Method = c.PaymentMethods.Single(x => x.Code == "TRANSFER");
        await editor.BankAccountFilling;
        Assert.Equal(21, Assert.Single(editor.BankAccounts).Account!.Id);
        Assert.Equal(21, Assert.Single(editor.Data().BankAccounts!).ContractorBankAccountId);

        // Zmiana waluty wymienia rachunek wstawiony przez program.
        editor.Currency = c.Currencies.Single(x => x.Code == "EUR");
        await editor.BankAccountFilling;
        Assert.Equal(22, Assert.Single(editor.BankAccounts).Account!.Id);

        // Bez domyślnego rachunku PLN — domyślny rachunek bez waluty.
        api.BankAccountsByContractor[0] = [.. api.BankAccountsByContractor[0].Where(x => x.Id != 21)];
        screen.New();
        editor = screen.Editor!;
        editor.Parties.Add(new PartyRow(c) { Role = c.PartyRoles[0], Contractor = c.Contractor(0) });
        editor.AddPayment();
        editor.Payments[0].Method = c.PaymentMethods.Single(x => x.Code == "TRANSFER");
        await editor.BankAccountFilling;
        Assert.Equal(20, Assert.Single(editor.BankAccounts).Account!.Id);

        // Rachunek wybrany przez użytkownika zostaje przy zmianie waluty.
        var own = new Choice(24, "PL44 · własny wybór");
        editor.BankAccounts[0].Accounts = [own];
        editor.BankAccounts[0].Account = own;
        editor.Currency = c.Currencies.Single(x => x.Code == "EUR");
        await editor.BankAccountFilling;
        Assert.Equal(24, Assert.Single(editor.BankAccounts).Account!.Id);

        // Otwarcie zapisanego dokumentu niczego nie dopisuje.
        await screen.OpenId(7);
        Assert.Empty(screen.Editor!.BankAccounts);
        Assert.False(screen.IsDirty);
    }

    [Fact]
    public async Task Documents_ReadOnlyWithoutEditPermission()
    {
        var api = new WorkspaceTestApi { AdditionalPermissions = ["ViewDocuments"] };
        var model = await TableViewTests.Open(api);
        Assert.False(model.CanEditDocuments);
        await model.OpenDocuments();
        model.Documents!.New();
        Assert.Null(model.Documents.Editor);
        var noAccess = await TableViewTests.Open(new WorkspaceTestApi());
        Assert.False(noAccess.CanViewDocuments);
        await noAccess.OpenDocuments();
        Assert.Null(noAccess.Documents);
    }

    [Fact]
    public async Task Dictionaries_BuildFieldsFromDefinitionsAndSaveInvariantDecimal()
    {
        var api = new WorkspaceTestApi { AdditionalPermissions = ["ViewDocuments", "EditDocuments"] };
        var model = await TableViewTests.Open(api);
        await model.OpenDocumentDictionaries("VatRates");
        var screen = Assert.IsType<DocumentDictionariesViewModel>(model.DocumentDictionaries);
        Assert.Equal("VatRates", screen.Definition?.Name);
        screen.Selected = Assert.Single(screen.Rows);
        screen.Open();
        var rate = screen.Fields!.Single(x => x.Column.Name == "Rate");
        Assert.Equal("23,00", rate.Text);
        rate.Text = "12,5";
        Assert.True(screen.IsDirty);
        await screen.Save();
        var saved = Assert.Single(api.SavedDictionaryRows);
        Assert.Equal("12.5", saved.Values["Rate"]); Assert.Equal("true", saved.Values["IsActive"]);
        Assert.Equal("AAAAAAAAAAE=", saved.RowVersion);
    }

    // ADR-057 krok 5: lista dokumentów na wspólnej tabeli — porcje przy przewijaniu, miesiąc i zapamiętana data podziału.
    [Fact]
    public async Task Documents_LoadInChunksByMonthAndRememberDateKind()
    {
        var api = new WorkspaceTestApi { AdditionalPermissions = ["ViewDocuments"] };
        api.DocumentList = [.. Enumerable.Range(1, 150).Select(i => api.DocumentList[0] with { Id = i, Number = $"FV {i}/2026" })];
        var preferences = new MemoryLoginPreferencesStore();
        using (var model = await TableViewTests.Open(api, preferences))
        {
            await model.OpenDocuments();
            var screen = model.Documents!;
            var request = api.DocumentSearches[^1];
            Assert.Equal((0, 101, TablePeriods.Issue, TablePeriods.Of(DateOnly.FromDateTime(DateTime.Today))),
                (request.Offset, request.Limit, request.Period!.DateKind, request.Period.From));
            Assert.Equal(100, screen.Rows.Count); Assert.True(screen.HasMore);
            Assert.Contains("kolejne po przewinięciu", screen.Status);
            await screen.LoadMore();
            Assert.Equal((100, 150, false), (api.DocumentSearches[^1].Offset, screen.Rows.Count, screen.HasMore));
            Assert.Equal("FV 150/2026", screen.Rows[^1].Number);

            // Zakres miesięcy i data operacji; zmiana czyta listę od początku.
            screen.Period.IsRange = true;
            await screen.Period.NextTo();
            Assert.Equal(TablePeriods.Shift(request.Period.From, 1), api.DocumentSearches[^1].Period!.To);
            screen.Period.Kind = screen.Period.Kinds.Single(x => x.Code == TablePeriods.Operation);
            Assert.Equal((TablePeriods.Operation, 0), (api.DocumentSearches[^1].Period!.DateKind, api.DocumentSearches[^1].Offset));
            Assert.Equal(100, screen.Rows.Count);

            await model.ChangeSort("Documents", "Number", false);
            Assert.Equal("Number", Assert.Single(api.DocumentSearches[^1].Sort!).Column);
            await model.ApplyFilter("Documents", "KindSymbol", new TableFilter("KindSymbol", ["FS"]));
            Assert.Equal("FS", Assert.Single((await model.ColumnValues("Documents", "KindSymbol", null)).Values).Value);
            Assert.Equal("KindSymbol", Assert.Single(api.DocumentSearches[^1].Filters!).Column);
            Assert.Null(api.DocumentValueRequests[^1].Table.Filters); // lista wartości bez filtra własnej kolumny
        }
        using var reopened = await TableViewTests.Open(api, preferences);
        await reopened.OpenDocuments();
        Assert.Equal(TablePeriods.Operation, reopened.Documents!.Period.Kind.Code);
        Assert.Equal(TablePeriods.Operation, api.DocumentSearches[^1].Period!.DateKind);
    }

    // ADR-057 krok 6: słownik na wspólnej tabeli — etykiety „ref” i „choice”, porcje, sortowanie i filtr nagłówka.
    [Fact]
    public async Task Dictionaries_TableShowsLabelsLoadsChunksAndUsesHeaderSortAndFilter()
    {
        var api = new WorkspaceTestApi { AdditionalPermissions = ["ViewDocuments", "EditDocuments"], ProductCount = 130 };
        var model = await TableViewTests.Open(api);
        await model.OpenDocumentDictionaries("Products");
        var screen = model.DocumentDictionaries!;
        Assert.Equal("Dictionary.Products", screen.TableId);
        Assert.Equal(screen.TableId, model.DictionaryTableId);
        Assert.Equal(DocumentDictionaries.Find("Products")!.Columns.Select(c => c.Label), model.DictionaryColumns.Select(c => c.Label));
        Assert.Equal((100, true), (screen.Rows.Count, screen.HasMore));
        Assert.Equal(("Usługa", "USL · Usługi", true), (Cell(0, "ProductType"), Cell(0, "ProductGroupId"), Cell(0, "IsActive")));
        Assert.Null(Cell(1, "ProductGroupId"));
        await screen.LoadMore();
        Assert.Equal((130, false), (screen.Rows.Count, screen.HasMore));

        await model.ChangeSort(screen.TableId!, "Name", false); await model.ChangeSort(screen.TableId!, "Name", false); // drugie kliknięcie — malejąco
        var (name, request) = api.DictionarySearches[^1];
        Assert.Equal(("Products", 0, true), (name, request.Offset, Assert.Single(request.Sort!).Descending));
        await model.ApplyFilter(screen.TableId!, "IsActive", new TableFilter("IsActive", ["true"]));
        Assert.Equal("IsActive", Assert.Single(api.DictionarySearches[^1].Request.Filters!).Column);
        Assert.Equal("Aktywny", Assert.Single((await model.ColumnValues(screen.TableId!, "IsActive", null)).Values).Value);

        // Inny słownik — własny widok, sortowanie i filtry.
        screen.Definition = DocumentDictionaries.Find("VatRates");
        Assert.Equal("Dictionary.VatRates", model.DictionaryTableId);
        Assert.Empty(model.DictionarySort); Assert.Empty(model.DictionaryFilters);
        Assert.Equal(23m, Cell(0, "Rate"));

        object? Cell(int row, string column) => Vatowiec.Desktop.TableCells.Cell(screen.Rows[row], column);
    }

    [Fact]
    public async Task Stability_AccountRemovedBeforeLookupAndLateResponseIgnored()
    {
        var api = new WorkspaceTestApi { AdditionalPermissions = ["ViewDocuments", "EditDocuments"] };
        var model = await TableViewTests.Open(api);
        await model.OpenDocuments();
        model.Documents!.New();
        var editor = model.Documents.Editor!;
        var c = editor.Choices;
        var pending = new TaskCompletionSource<DetailResponse[]>();
        DetailResponse Account(int id) => new(10 + id, Guid.Empty, id, "bank-accounts",
            new() { AccountNumber = "PL00", CurrencyCode = "PLN", IsDefault = true, IsActive = true }, "AAAAAAAAAAE=");
        editor.UseBankAccountLoader(id => id switch
        {
            1 => pending.Task,
            2 => Task.FromException<DetailResponse[]>(new TaskCanceledException()),
            3 => Task.FromException<DetailResponse[]>(new System.Text.Json.JsonException()),
            4 => Task.FromResult(new[] { Account(0) }),
            _ => Task.FromResult(new[] { Account(id) })
        });
        var seller = new PartyRow(c) { Role = c.PartyRoles[0], Contractor = c.Contractor(0) };
        editor.Parties.Add(seller);
        editor.AddPayment();
        editor.Payments[0].Method = c.PaymentMethods.Single(x => x.Code == "TRANSFER");
        Assert.Equal(10, Assert.Single(editor.BankAccounts).Account!.Id);
        seller.Contractor = new Choice(1, "B");
        var late = editor.BankAccountFilling;
        Assert.Empty(editor.BankAccounts);
        foreach (var id in new[] { 2, 3, 4 })
        {
            seller.Contractor = new Choice(id, "C");
            await editor.BankAccountFilling;
            Assert.Empty(editor.BankAccounts);
        }
        pending.SetResult([Account(1)]);
        await late;
        Assert.Empty(editor.BankAccounts);
        seller.Contractor = c.Contractor(0);
        editor.Payments.Clear();
        Assert.Empty(editor.BankAccounts);
    }

    [Fact]
    public async Task Stability_DirtyDictionarySurvivesNavigation()
    {
        var api = new WorkspaceTestApi { AdditionalPermissions = ["ViewDocuments", "EditDocuments"] };
        var model = await TableViewTests.Open(api);
        await model.OpenDocumentDictionaries("VatRates");
        var screen = model.DocumentDictionaries!;
        screen.Selected = Assert.Single(screen.Rows);
        screen.Open();
        var fields = screen.Fields!;
        fields.Single(x => x.Column.Name == "Rate").Text = "12,5";
        screen.Open();
        screen.New();
        screen.Definition = DocumentDictionaries.Find("Products");
        Assert.Same(fields, screen.Fields);
        Assert.True(screen.IsDirty);
        Assert.Equal("VatRates", screen.Definition!.Name);
        Assert.NotEmpty(model.Message);
    }

    [Fact]
    public async Task Stability_KsefTimestampWarsawAndDst()
    {
        var model = await TableViewTests.Open(new WorkspaceTestApi { AdditionalPermissions = ["ViewDocuments", "EditDocuments"] });
        await model.OpenDocuments();
        model.Documents!.New();
        var editor = model.Documents.Editor!;
        foreach (var time in new[] { "2026-03-29 02:15:00", "2026-10-25 02:15:00" })
        {
            editor.KsefAssignedAt = time;
            Assert.Throws<ArgumentException>(() => editor.Data());
        }
        editor.KsefAssignedAt = "2026-10-25T02:15:00.1234567+02:00";
        var first = editor.Data().Header.KsefAssignedAt!.Value;
        editor.KsefAssignedAt = "2026-10-25T02:15:00.1234567+01:00";
        Assert.Equal(TimeSpan.FromHours(1), editor.Data().Header.KsefAssignedAt!.Value - first);
        editor.KsefAssignedAt = "2026-07-01 01:15:00";
        Assert.Equal(TimeSpan.FromHours(2), editor.Data().Header.KsefAssignedAt!.Value.Offset);
    }
}
