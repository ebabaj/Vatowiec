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

    // ADR-055 §10: opis „Wymaga uwagi” zostaje przy zapisie, a znika tylko na polecenie użytkownika (po zapisie dokumentu).
    [Fact]
    public async Task Documents_AttentionStaysUntilUserClearsIt()
    {
        var api = new WorkspaceTestApi { AdditionalPermissions = ["ViewDocuments", "EditDocuments"] };
        var model = await TableViewTests.Open(api);
        await model.OpenDocuments();
        var screen = model.Documents!;
        await screen.OpenId(7);
        var response = screen.Editor!.Response!;
        Assert.False(screen.Editor.HasAttention);
        Assert.DoesNotContain(model.DocumentOperations, x => x.AutomationId == "ClearDocumentAttention");

        var marked = response with { Data = response.Data with { Header = response.Data.Header with { Attention = "Wybierz stawkę w stopce VAT." } } };
        var editor = new DocumentEditor(screen.Choices!, marked);
        Assert.Equal("⚠ Wymaga uwagi: Wybierz stawkę w stopce VAT.", editor.AttentionNotice);
        Assert.False(editor.IsDirty);
        Assert.Equal("Wybierz stawkę w stopce VAT.", editor.Data().Header.Attention);
        editor.ClearAttention();
        Assert.True(editor.IsDirty); Assert.False(editor.HasAttention);
        Assert.Null(editor.Data().Header.Attention);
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
    // Stabilizacja 2, A14 (decyzja właściciela 2026-12-12): zapisany dokument pokazuje aktualny numer rachunku z kartoteki
    // i jego kontrahenta, a nie „ID”; samo otwarcie nie jest zmianą dokumentu.
    [Fact]
    public async Task Documents_SavedBankAccountShowsCurrentNumberFromContractorFile()
    {
        var api = new WorkspaceTestApi { AdditionalPermissions = ["ViewDocuments", "EditDocuments"] };
        api.OpenedDocument = new DocumentResponse(7, Guid.Empty,
            new DocumentData(new DocumentHeaderData(1, Number: "FV 1/2026"), BankAccounts: [new(31), new(32, IsFactorAccount: true)]),
            "FV1/2026", DateTimeOffset.UtcNow, DateTimeOffset.UtcNow, "AAAAAAAAAAE=")
        {
            BankAccountViews = [new(31, 5, "Dostawca X", "PL22 2222 2222 2222 2222 2222 2222", "Bank Testowy", null, "PLN")]
        };
        var model = await TableViewTests.Open(api);
        await model.OpenDocuments();
        var screen = model.Documents!;
        await screen.OpenId(7);
        var editor = screen.Editor!;
        Assert.Equal("PL22 2222 2222 2222 2222 2222 2222 · Bank Testowy", editor.BankAccounts[0].Account!.Label);
        Assert.Equal((5, "Dostawca X"), (editor.BankAccounts[0].Contractor!.Id, editor.BankAccounts[0].Contractor!.Label));
        Assert.Equal("Zapisany rachunek (ID 32)", editor.BankAccounts[1].Account!.Label); // brak w kartotece — tylko numer porządkowy
        Assert.Equal([31, 32], editor.Data().BankAccounts!.Select(x => x.ContractorBankAccountId));
        Assert.False(screen.IsDirty);
    }

    // ADR-066, zmiana decyzji właściciela 2026-12-12: program nie wpisuje rachunku do dokumentu. Bez wybranego rachunku
    // formularz pokazuje domyślny rachunek sprzedawcy z kartoteki w walucie dokumentu — tylko jako informację; rachunek
    // wybrany przez użytkownika trafia do dokumentu.
    [Fact]
    public async Task Documents_NoAccountChosen_ShowsSellerDefaultAccountWithoutWritingIt()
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
        editor.Parties.Clear(); // strony dodaje sam test
        var c = editor.Choices;
        Assert.Contains("po wskazaniu jednego sprzedawcy", editor.DefaultAccountText, StringComparison.Ordinal);

        // Sprzedawca wskazany: domyślny rachunek PLN (pierwszeństwo przed rachunkiem bez waluty) — tylko napis.
        editor.Parties.Add(new PartyRow(c) { Role = c.PartyRoles[0], Contractor = c.Contractor(0) });
        await editor.DefaultAccountLoading;
        Assert.Contains("PL11 1111 1111 1111 1111 1111 1111", editor.DefaultAccountText, StringComparison.Ordinal);
        Assert.Contains("Nie jest zapisany w dokumencie", editor.DefaultAccountText, StringComparison.Ordinal);
        Assert.Contains("PL11 1111 1111 1111 1111 1111 1111", editor.Seller.AccountText, StringComparison.Ordinal); // okienko sprzedawcy
        editor.AddPayment();
        editor.Payments[0].Method = c.PaymentMethods.Single(x => x.Code == "TRANSFER"); // przelew niczego nie wpisuje
        Assert.Empty(editor.BankAccounts);
        Assert.Empty(editor.Data().BankAccounts ?? []);
        // Polecenie właściciela 2026-12-13: w okienku nabywcy rachunek z kartoteki — tylko przy przelewie.
        api.BankAccountsByContractor[5] = [new(30, company, 5, "bank-accounts", new() { AccountNumber = "PL55 5555 5555 5555 5555 5555 5555", CurrencyCode = "PLN", IsDefault = true, IsActive = true }, "AAAAAAAAAAE=")];
        editor.Payments[0].Method = c.PaymentMethods[0];
        editor.Parties.Add(new PartyRow(c) { Role = c.PartyRoles[1], Contractor = c.Contractor(5) });
        await editor.DefaultAccountLoading;
        Assert.Null(editor.Buyer.AccountText);
        editor.Payments[0].Method = c.PaymentMethods.Single(x => x.Code == "TRANSFER");
        Assert.True(editor.IsTransfer);
        await editor.DefaultAccountLoading;
        Assert.Contains("PL55 5555", editor.Buyer.AccountText, StringComparison.Ordinal);
        Assert.Empty(editor.Data().BankAccounts ?? []);

        // Zmiana waluty zmienia tylko pokazany rachunek.
        editor.Currency = c.Currencies.Single(x => x.Code == "EUR");
        await editor.DefaultAccountLoading;
        Assert.Contains("DE22 2222", editor.DefaultAccountText, StringComparison.Ordinal);
        Assert.Empty(editor.BankAccounts);

        // Rachunek wybrany przez użytkownika trafia do dokumentu, a napis o domyślnym znika.
        var own = new Choice(24, "PL44 · własny wybór");
        editor.BankAccounts.Add(new BankAccountRow(c) { Contractor = c.Contractor(0), Accounts = [own], Account = own });
        Assert.False(editor.HasDefaultAccountText);
        Assert.Equal("Rachunek: PL44 · własny wybór", editor.Seller.AccountText);
        editor.Currency = c.Currencies.Single(x => x.Code == "PLN");
        await editor.DefaultAccountLoading;
        Assert.False(editor.HasDefaultAccountText);
        Assert.Equal(24, Assert.Single(editor.Data().BankAccounts!).ContractorBankAccountId);

        // Bez domyślnego rachunku PLN — pokazany domyślny rachunek bez waluty.
        api.BankAccountsByContractor[0] = [.. api.BankAccountsByContractor[0].Where(x => x.Id != 21)];
        screen.New();
        editor = screen.Editor!;
        await editor.DefaultAccountLoading;
        Assert.Contains("PL00 0000", editor.DefaultAccountText, StringComparison.Ordinal);
        Assert.Empty(editor.BankAccounts);

        // Otwarcie zapisanego dokumentu niczego nie dopisuje.
        await screen.OpenId(7);
        Assert.Empty(screen.Editor!.BankAccounts);
        Assert.False(screen.IsDirty);
    }

    // Polecenie właściciela 2026-12-14: nowy dokument informuje o niepełnych danych własnej firmy (brak NIP), bez blokady zapisu.
    [Fact]
    public async Task Documents_NewWarnsWhenOwnCompanyHasNoTaxId()
    {
        var api = new WorkspaceTestApi { AdditionalPermissions = ["ViewDocuments", "EditDocuments"] };
        api.OwnCompanyView = new DocumentPartyView(0, "Firma fikcyjna", null, null) { CountryCode = "PL" };
        var model = await TableViewTests.Open(api);
        await model.OpenDocuments();
        var screen = model.Documents!;
        screen.New();
        await screen.OwnCompanyChecking;
        var editor = screen.Editor!;
        Assert.True(editor.HasCompanyDataNotice);
        Assert.Contains("brak NIP, adresu rejestrowego", editor.CompanyDataNotice);
        Assert.Contains("NIP firmy nie da się już wpisać", editor.CompanyDataNotice);
        Assert.Equal(editor.CompanyDataNotice, model.Message);
        Assert.Equal(MessageTone.Warning, model.MessageTone);
        Assert.Contains(api.PartyViewRequests, x => x.ContractorIds.SequenceEqual([0]) && x.IssueDate is null);
        Assert.True(screen.CanSave);
    }

    [Fact]
    public async Task Documents_NewWithoutNoticeWhenOwnCompanyComplete()
    {
        var api = new WorkspaceTestApi { AdditionalPermissions = ["ViewDocuments", "EditDocuments"] };
        var model = await TableViewTests.Open(api);
        await model.OpenDocuments();
        model.Documents!.New();
        await model.Documents.OwnCompanyChecking;
        Assert.False(model.Documents.Editor!.HasCompanyDataNotice);
    }

    [Fact]
    public void OwnCompanyData_ListsMissingFields()
    {
        Assert.Empty(OwnCompanyData.Missing(new DocumentPartyView(0, "Firma", "ul. Fikcyjna 1", null) { TaxId = "1234563218" }));
        Assert.Equal(["NIP"], OwnCompanyData.Missing(new DocumentPartyView(0, "Firma", "ul. Fikcyjna 1", null) { TaxId = " " }));
        Assert.Equal(["NIP", "nazwy", "adresu rejestrowego"], OwnCompanyData.Missing(new DocumentPartyView(0, null, null, null)));
        Assert.Single(OwnCompanyData.Missing(null));
        Assert.Equal("", OwnCompanyData.Notice([]));
        Assert.DoesNotContain("NIP firmy", OwnCompanyData.Notice(["adresu rejestrowego"]));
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

    // ADR-092 §11.24: z pola serii w rodzaju dokumentu prosto do wzoru, a przy serii z kontrolą — brakujące numery.
    [Fact]
    public async Task DocumentKind_OpensItsSeries_WithMissingNumbers()
    {
        var api = new WorkspaceTestApi { AdditionalPermissions = ["ViewDocuments", "EditDocuments"] };
        var model = await TableViewTests.Open(api);
        await model.OpenDocumentDictionaries("DocumentKinds");
        var screen = model.DocumentDictionaries!;
        screen.Selected = Assert.Single(screen.Rows); screen.Open();
        var series = screen.Fields!.Where(x => x.OpensSeries).ToArray();
        Assert.Equal(["Załóż serię…", "Otwórz serię…"], series.Select(x => x.SeriesText).Order(StringComparer.Ordinal).Reverse());
        // Niezapisany wpis nie znika.
        var name = screen.Fields!.Single(x => x.Column.Name == "Name"); name.Text = "Zmiana";
        await screen.OpenSeries(series[0]);
        Assert.Equal("DocumentKinds", screen.Definition?.Name);
        name.Text = "Faktura sprzedaży";
        await screen.OpenSeries(series.Single(x => x.Column.Name == "DocumentNumberSeriesId")); await screen.GapsReading;
        Assert.Equal(("NumberingSeries", "Wpis nr 5"), (screen.Definition?.Name, screen.EditorTitle));
        Assert.Equal("Brakuje numerów dokumentów: 15/2026, 17/2026.", screen.GapsText);
        screen.Cancel(); await screen.Show("DocumentKinds");
        screen.Selected = Assert.Single(screen.Rows); screen.Open();
        await screen.OpenSeries(screen.Fields!.Single(x => x.Column.Name == "NumberingSeriesId"));
        Assert.Equal(("NumberingSeries", "Nowy wpis"), (screen.Definition?.Name, screen.EditorTitle));
        Assert.Null(screen.GapsText);
    }

    // ADR-092 §11.33: kopia rodzaju dokumentu — wszystkie wartości oprócz symbolu; zapisuje dopiero użytkownik, jako nowy wpis.
    [Fact]
    public async Task DocumentKind_IsDuplicatedIntoForm_AndSavedAsNewEntry()
    {
        var api = new WorkspaceTestApi { AdditionalPermissions = ["ViewDocuments", "EditDocuments"] };
        var model = await TableViewTests.Open(api);
        await model.OpenDocumentDictionaries("DocumentKinds");
        var screen = model.DocumentDictionaries!;
        Assert.False(screen.CanDuplicate);
        screen.Selected = Assert.Single(screen.Rows);
        model.DictionaryOperations.Single(x => x.AutomationId == "DuplicateDictionaryEntry").Command.Execute(null);
        Assert.Equal("Nowy wpis — kopia „FS · Faktura sprzedaży”", screen.EditorTitle);
        Assert.Contains("wspólne numery", model.Message);
        Assert.True(screen.IsDirty); Assert.Empty(api.SavedDictionaryRows);
        DictionaryField Field(string name) => screen.Fields!.Single(x => x.Column.Name == name);
        Assert.Equal(("", "Faktura sprzedaży", "Sale", 5, true), (Field("Symbol").Text, Field("Name").Text, Field("Direction").Option?.Code, Field("DocumentNumberSeriesId").Reference?.Id, Field("IsActive").Flag));
        // Niezapisana kopia nie ginie przy drugim „Powiel”.
        Field("Symbol").Text = "FVS";
        Assert.False(screen.CanDuplicate);
        await screen.Save();
        var saved = Assert.Single(api.SavedDictionaryRows);
        Assert.Null(saved.RowVersion); Assert.NotNull(saved.OperationId);
        Assert.Equal(("FVS", "Faktura sprzedaży", "Sale", "5", "true"), (saved.Values["Symbol"], saved.Values["Name"], saved.Values["Direction"], saved.Values["DocumentNumberSeriesId"], saved.Values["IsActive"]));
        Assert.False(screen.IsEditing);

        // Ten sam mechanizm w każdym słowniku; wyłączony wpis daje aktywną kopię, a mapa pól nie ma symbolu do zmiany.
        api.InactiveDictionaryRows.Add(("VatRates", 1));
        screen.Definition = screen.Definitions.Single(x => x.Name == "VatRates"); screen.ShowInactive = true;
        screen.Selected = Assert.Single(screen.Rows); screen.Open(); screen.Duplicate();
        Assert.Equal(("", "23,00", true), (Field("Code").Text, Field("Rate").Text, Field("IsActive").Flag));
        screen.Cancel();
        Assert.Equal("Nowy wpis", screen.EditorTitle);
    }

    // §11.24: jedno pytanie serwera o dokument i jego wpisy; odmowa niczego nie usuwa.
    [Fact]
    public async Task RemovingDocument_AsksOnceAndSendsConsent()
    {
        var api = new WorkspaceTestApi { AdditionalPermissions = ["ViewDocuments", "EditDocuments"], RemovalQuestion = new("zgoda", [new("document_removal", "FV 1/2026 jest w rejestrze VAT. Usunąć?")]) };
        var model = await TableViewTests.Open(api);
        await model.OpenDocuments();
        var screen = model.Documents!;
        List<string> asked = []; var agree = false;
        screen.Confirm = text => { asked.Add(text); return Task.FromResult(agree); };
        screen.Selected = Assert.Single(screen.Rows);
        await screen.Remove();
        Assert.Equal(["FV 1/2026 jest w rejestrze VAT. Usunąć?"], asked); Assert.Single(api.DocumentList);
        agree = true;
        await screen.Remove();
        Assert.Empty(api.DocumentList); Assert.Equal((7, "zgoda", true), (api.Removals[^1].Id, api.Removals[^1].Agreement!.Token, api.Removals[^1].Ask));
    }

    // §11.29: „Usuń dokument” dla wszystkich zaznaczonych — jedno pytanie, a czego usunąć się nie da, zostaje zaznaczone z powodem.
    [Fact]
    public async Task RemovingMarkedDocuments_AsksOnce_AndKeepsRefusedMarked()
    {
        var api = new WorkspaceTestApi { AdditionalPermissions = ["ViewDocuments", "EditDocuments"] };
        api.DocumentList = [.. Enumerable.Range(1, 60).Select(i => api.DocumentList[0] with { Id = i, Number = $"FV {i}/2026" })];
        var corrected = false;
        api.RemovalAnswer = (item, preview) => item.DocumentId switch
        {
            // Wysłana sprzedaż: odmowa już przy sprawdzeniu.
            60 => new(60, Code: "document_in_sent_jpk", Message: "Jest w wysłanym pliku JPK_V7M za 12.2026. Wystaw korektę do zera."),
            // Dokument wskazany przez zaznaczoną korektę: serwer przyjmuje go dopiero za drugim razem.
            1 when !preview && !corrected => Referenced(),
            2 when preview => new(2, Questions: new("zgoda-2", [new(DocumentQuestion.Sent, "Dokument jest w wysłanym pliku JPK_V7K za 02.2026."), new("document_removal", "Usunąć?")])),
            _ => null
        };
        DocumentRemovalResult Referenced() { corrected = true; return new(1, Code: "document_referenced", Message: "Wskazuje go korekta."); }
        var model = await TableViewTests.Open(api);
        await model.OpenDocuments();
        var screen = model.Documents!;
        List<string> asked = []; var agree = false;
        screen.Confirm = text => { asked.Add(text); return Task.FromResult(agree); };
        await screen.MarkAll();
        Assert.True(screen.CanRemove); Assert.Contains("60 dokumentów", screen.RemoveHint);
        await screen.Remove();
        var text = Assert.Single(asked);
        Assert.StartsWith("Usunąć 59 dokumentów?", text);
        Assert.Contains("ich wpisy w rejestrze VAT, księdze albo ewidencji przychodów (dotyczy: 58 dokumentów)", text);
        Assert.Contains("JPK_V7K za 02.2026. (dotyczy: 1 dokument)", text); Assert.Contains("Nie da się usunąć: 1.", text); Assert.Contains("FV 60/2026: Jest w wysłanym", text);
        Assert.Equal(60, api.DocumentList.Length); Assert.All(api.RemovalBatches, x => Assert.True(x.Preview)); Assert.All(api.RemovalBatches, x => Assert.Equal(60, x.Together!.Length));

        agree = true;
        await screen.Remove();
        Assert.Equal(60, Assert.Single(api.DocumentList).Id);
        Assert.Equal(60, screen.Selected?.Id);
        Assert.Contains("Usunięto: 59 dokumentów.", model.Message); Assert.Contains("Nie usunięto: 1. FV 60/2026: Jest w wysłanym pliku", model.Message);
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
            Assert.Equal("Dokumenty: 100+", screen.CountText); Assert.Contains("kolejne wczytują się przy przewijaniu", screen.CountHint);
            await screen.LoadMore();
            Assert.Equal((99, 150, false), (api.DocumentSearches[^1].Offset, screen.Rows.Count, screen.HasMore));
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

    // ADR-092 §11.25: „Usuń wpis” — jedno pytanie; używany wpis program proponuje wyłączyć; lista pokazuje tylko aktywne.
    [Fact]
    public async Task Dictionaries_DeleteUnusedEntry_OfferToDisableUsed_AndHideInactive()
    {
        var api = new WorkspaceTestApi { AdditionalPermissions = ["ViewDocuments", "EditDocuments"] };
        List<string> asked = []; var agree = false;
        var screen = new DocumentDictionariesViewModel(api, WorkspaceTestApi.A, true, x => x(), _ => { }, confirm: text => { asked.Add(text); return Task.FromResult(agree); });
        await screen.Load("NumberingSeries");
        Assert.True(api.DictionarySearches[^1].Request.OnlyActive); Assert.False(screen.CanDelete);
        screen.Selected = Assert.Single(screen.Rows); Assert.True(screen.CanDelete);
        await screen.Delete(); // odmowa — wpis zostaje
        Assert.Equal("Usunąć wpis?", Assert.Single(asked)); Assert.Empty(api.DeletedDictionaryRows);

        // Używany: zamiast usunięcia wyłączenie, pozostałe wartości bez zmian; wpis znika z listy, a pokazuje go ptaszek.
        api.DictionaryUsed = "Wpisu „FS” nie można usunąć, bo jest używany — rodzaje dokumentów: FS."; agree = true;
        await screen.Delete();
        Assert.Contains("rodzaje dokumentów: FS", asked[^1]); Assert.Contains("Wyłączyć", asked[^1]);
        var saved = Assert.Single(api.SavedDictionaryRows);
        Assert.Equal(("false", "{NR}/{RRRR}"), (saved.Values["IsActive"], saved.Values["Pattern"]));
        api.InactiveDictionaryRows.Add(("NumberingSeries", 5));
        await screen.Search(); Assert.Empty(screen.Rows);
        screen.ShowInactive = true;
        Assert.False(api.DictionarySearches[^1].Request.OnlyActive); Assert.Equal(false, Assert.Single(screen.Rows).Cell("IsActive"));

        // Nowy, niezapisany wpis nie ma czego usuwać; otwarty zapisany — ma.
        api.DictionaryUsed = null; screen.New(); Assert.False(screen.CanDelete); screen.Cancel();
        screen.Selected = screen.Rows[0]; screen.Open(); Assert.True(screen.CanDelete);
        await screen.Delete();
        Assert.Contains(("NumberingSeries", 5), api.DeletedDictionaryRows); Assert.False(screen.IsEditing); Assert.Empty(screen.Rows);
        // Mapa pól nie ma pola „Aktywny” — nic nie jest ukrywane.
        screen.ShowInactive = false; screen.Definition = screen.Definitions.Single(x => x.Name == "VatFaMappings");
        Assert.False(screen.HasInactive); Assert.False(api.DictionarySearches[^1].Request.OnlyActive);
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
    public async Task Stability_DefaultAccountLookupFailuresAndLateResponseIgnored()
    {
        var api = new WorkspaceTestApi { AdditionalPermissions = ["ViewDocuments", "EditDocuments"] };
        var model = await TableViewTests.Open(api);
        await model.OpenDocuments();
        model.Documents!.New();
        var editor = model.Documents.Editor!;
        editor.Parties.Clear(); // strony dodaje sam test
        var c = editor.Choices;
        var pending = new TaskCompletionSource<DetailResponse[]>();
        DetailResponse Account(int id) => new(10 + id, Guid.Empty, id, "bank-accounts",
            new() { AccountNumber = "PL0" + id, CurrencyCode = "PLN", IsDefault = true, IsActive = true }, "AAAAAAAAAAE=");
        editor.UseBankAccountLoader(id => id switch
        {
            1 => pending.Task,
            2 => Task.FromException<DetailResponse[]>(new TaskCanceledException()),
            3 => Task.FromException<DetailResponse[]>(new System.Text.Json.JsonException()),
            4 => Task.FromResult(new[] { Account(0) }), // rachunek innego kontrahenta — odpowiedź odrzucona
            _ => Task.FromResult(new[] { Account(id) })
        });
        var seller = new PartyRow(c) { Role = c.PartyRoles[0], Contractor = c.Contractor(0) };
        editor.Parties.Add(seller);
        await editor.DefaultAccountLoading;
        Assert.Contains("PL00 · rachunek", editor.DefaultAccountText, StringComparison.Ordinal);
        seller.Contractor = new Choice(1, "B");
        var late = editor.DefaultAccountLoading;
        Assert.False(editor.HasDefaultAccountText);
        foreach (var id in new[] { 2, 3, 4 })
        {
            seller.Contractor = new Choice(id, "C");
            await editor.DefaultAccountLoading;
            Assert.Contains("Nie udało się odczytać", editor.DefaultAccountText, StringComparison.Ordinal);
        }
        pending.SetResult([Account(1)]);
        await late;
        Assert.DoesNotContain("PL01", editor.DefaultAccountText, StringComparison.Ordinal); // spóźniona odpowiedź pominięta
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
