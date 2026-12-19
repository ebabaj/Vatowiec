using Vatowiec.Desktop.Services;
using Vatowiec.SharedContracts;

namespace Vatowiec.Desktop.ViewModels;

// ADR-087: nawigacja i operacje ekranu DOKUMENTY → Środki trwałe (logika w AssetsViewModel i AssetEditor). Prawa jak dokumenty: odczyt
// ViewDocuments, zapis EditDocuments. Jedna tabela, jej układ zależy od widoku.
public sealed partial class MainViewModel
{
    private AssetsViewModel? assets;
    private AssetsViewModel? parkedAssets; // ekran, do którego wraca dokument otwarty ze środków
    public AssetsViewModel? Assets => assets;
    public bool IsAssetsScreen => IsWorkspace && assets != null;
    public bool IsDocumentFromAssets => parkedAssets != null;
    public string AssetTableId => assets?.TableId ?? AssetsViewModel.Tables[0];
    public TableViewResponse AssetTableView => View(AssetTableId);
    public TableColumn[] AssetColumns => Visible(AssetTableView);
    public TableSort[] AssetSort => SortOf(AssetTableId);
    public TableFilter[] AssetFilters => FiltersOf(AssetTableId);
    private static bool IsAssetTable(string tableId) => AssetsViewModel.Tables.Contains(tableId);

    public Task OpenAssets() => OpenAssets(screen => screen.Load());

    private async Task OpenAssets(Func<AssetsViewModel, Task> load)
    {
        if (!CanViewDocuments || busy || api == null || selectedCompany == null) return;
        if (HasUnsavedChanges) { RequestDiscard(() => { ClearNavigationDrafts(); _ = OpenAssets(load); }); return; }
        CancelContractorLoading(); ClearNavigationDrafts();
        Show(ActiveScreen.DocumentArea);
        var opened = assets = new AssetsViewModel(api, selectedCompany.CompanyId, CanEditDocuments, Run, Report, SortOf, FiltersOf)
        { Confirm = text => AdministrationPrompts?.Confirm(text) ?? Task.FromResult(false) };
        var table = opened.TableId;
        opened.PropertyChanged += (_, _) =>
        {
            if (assets != opened || opened.TableId == table) return;
            table = opened.TableId;
            foreach (var name in new[] { nameof(AssetTableId), nameof(AssetTableView), nameof(AssetColumns), nameof(AssetSort), nameof(AssetFilters) }) Changed(name);
        };
        WatchScreen(opened, () => assets == opened, nameof(AssetOperations));
        ChangedAll();
        foreach (var id in AssetsViewModel.Tables) await ReadTableView(id);
        ChangedAll();
        if (assets == opened) await load(opened);
    }

    // „Załóż środek trwały” przy pozycji zapisanego dokumentu: karta z danymi faktury, a po jej zamknięciu powrót do dokumentu.
    public Task CreateAssetFromLine(LineRow line)
    {
        if (documents is not { Editor: { } editor } open || !CanEditDocuments) return Task.CompletedTask;
        if (open.IsDirty || editor.Response is not { Id: var document } || line.Id is not { } lineId)
        {
            Report("Najpierw zapisz dokument — karta środka powstaje z zapisanej pozycji.");
            return Task.CompletedTask;
        }
        return OpenAssets(async screen => { await screen.Load(); await screen.NewCard(document, lineId); });
    }

    public WorkspaceOperation[] AssetOperations => assets is not { } t ? [] : t.Card is { } card ? AssetCardOperations(t, card) : t.IsProposal ? [
        DocumentOperation("Zatwierdź odpisy", "AssetsApprove", () => Fire(t.Approve), () => t.CanApprove, hint: t.ApproveHint),
        DocumentOperation("Pokaż kartę (Enter)", "AssetsOpen", () => Fire(t.OpenCard), () => t.CanOpenCard, gap: true),
        DocumentOperation("Zestawienia odpisów", "AssetsStatements", () => Fire(t.OpenStatements), () => true),
        .. AssetTableOperations(t), CloseOperation("AssetsBack", () => Fire(t.Back), "Wróć do listy środków (Esc)")
    ] : !t.IsList ? [
        .. t.IsStatements ? new[] { DocumentOperation("Pokaż pozycje (Enter)", "AssetsStatementRows", t.OpenStatement, () => t.CurrentStatement is not null) }
            : new[] { DocumentOperation("Pokaż kartę (Enter)", "AssetsOpen", () => Fire(t.OpenCard), () => t.CanOpenCard) },
        DocumentOperation("Wycofaj…", "AssetsWithdraw", () => Fire(t.Withdraw), () => t.CanEdit && t.CurrentStatement is not null && AdministrationPrompts != null,
            hint: "Usuwa odpisy zestawienia, jego dokument i wpis w księdze. Wycofuje się od ostatniego miesiąca."),
        DocumentOperation("Pokaż dokument", "AssetsStatementDocument", () => OpenAssetDocument(t), () => t.DocumentToOpen is not null),
        DocumentOperation("Drukuj zestawienie", "AssetsStatementPrint", () => Fire(() => PrintAssets($"statement?id={t.CurrentStatement!.Id}", $"Odpisy_{t.CurrentStatement.Number}")),
            () => FileOpener != null && t.CurrentStatement is not null, gap: true),
        .. AssetTableOperations(t), CloseOperation("AssetsBack", () => Fire(t.Back), t.IsStatements ? "Wróć do listy środków (Esc)" : "Wróć do zestawień (Esc)")
    ] : [
        DocumentOperation("Pokaż kartę (Enter)", "AssetsOpen", () => Fire(t.OpenCard), () => t.CanOpenCard),
        DocumentOperation("Nowa karta", "AssetsNew", () => Fire(() => t.NewCard()), () => t.CanEdit, hint: "Środek trwały, wartość niematerialna albo wyposażenie."),
        DocumentOperation("Odpisy miesiąca", "AssetsProposal", () => Fire(t.OpenProposal), () => true, gap: true,
            hint: "Lista odpisów do sprawdzenia i zatwierdzenia — od najwcześniejszego niezatwierdzonego miesiąca."),
        DocumentOperation("Zestawienia odpisów", "AssetsStatements", () => Fire(t.OpenStatements), () => true, hint: "Zatwierdzone odpisy — podgląd, wydruk i wycofanie."),
        DocumentOperation("Pokaż dokument", "AssetsDocument", () => OpenAssetDocument(t), () => t.DocumentToOpen is not null, hint: "Dokument nabycia."),
        DocumentOperation("Drukuj ewidencję", "AssetsPrint", () => Fire(() => PrintAssets($"register?year={t.PrintYear}", $"Ewidencja_srodkow_trwalych_{t.PrintYear}")),
            () => FileOpener != null && t.PrintYear is not null, gap: true, hint: "Ewidencja środków trwałych i wartości niematerialnych z odpisami roku podanego nad tabelą."),
        DocumentOperation("Drukuj tabelę odpisów", "AssetsPrintYear", () => Fire(() => PrintAssets($"year?year={t.PrintYear}", $"Tabela_amortyzacji_{t.PrintYear}")),
            () => FileOpener != null && t.PrintYear is not null, hint: "Odpisy roku podanego nad tabelą, miesiąc po miesiącu."),
        DocumentOperation("Drukuj wyposażenie", "AssetsPrintEquipment", () => Fire(() => PrintAssets("equipment", "Ewidencja_wyposazenia")), () => FileOpener != null),
        .. AssetTableOperations(t), CloseOperation("AssetsClose", CloseDocumentArea)
    ];

    private WorkspaceOperation[] AssetTableOperations(AssetsViewModel t) => [
        DocumentOperation("Odśwież", "AssetsRefresh", () => Fire(t.Refresh), () => true, gap: true),
        ColumnsOperation(t.TableId, "AssetColumnsOperation", () => true)
    ];

    private WorkspaceOperation[] AssetCardOperations(AssetsViewModel t, AssetEditor card) => [
        DocumentOperation("Zapisz (Ctrl+S)", "AssetSave", () => Fire(card.Save), () => card.CanSave),
        .. card.HasDraftRows ? new[] {
            DocumentOperation("Dodaj wiersz", "AssetAddRow", card.AddRow, () => card.CanAddRow,
                hint: card.CanAddRow ? "Wartości zmienia się w komórkach (F2); zapisuje „Zapisz”." : card.LockedText),
            DocumentOperation("Usuń wiersz", "AssetRemoveRow", card.RemoveRow, () => card.CanRemoveRow) } : [],
        DocumentOperation("Dodaj zdarzenie", "AssetAddEvent", card.StartEvent, () => card.CanAddEvent && !card.IsAddingEvent, gap: true, hint: card.AddEventHint),
        .. card.ShowsEvents ? new[] { DocumentOperation("Cofnij zdarzenie…", "AssetReverseEvent", () => Fire(card.Reverse), () => card.CanReverse && AdministrationPrompts != null,
            hint: "Zdarzeń się nie usuwa — cofnięte zostaje w historii.") } : [],
        .. card.CanCorrect ? new[] { DocumentOperation("Koryguj odpisy", "AssetCorrect", card.StartCorrection, () => !card.IsCorrecting, hint: card.CorrectionText) } : [],
        DocumentOperation("Pokaż dokument", "AssetDocument", () => OpenAssetDocument(t), () => card.DocumentToOpen is not null && !card.IsUnsaved && !card.IsDirty, hint: "Dokument nabycia."),
        DocumentOperation("Drukuj OT", "AssetPrintAcceptance", () => Fire(() => PrintAssets($"acceptance?id={card.Id}", $"OT_{card.InventoryNumber}")), () => CanPrintCard(card), gap: true,
            hint: "Dokument przyjęcia środka do używania."),
        DocumentOperation("Drukuj LT", "AssetPrintDisposal", () => Fire(() => PrintAssets($"disposal?id={card.Id}", $"LT_{card.InventoryNumber}")), () => CanPrintCard(card) && card.IsEnded,
            hint: "Dokument likwidacji albo innego zakończenia używania — po zapisaniu zdarzenia."),
        .. card.IsDepreciated ? new[] { DocumentOperation("Drukuj plan odpisów", "AssetPrintPlan", () => Fire(() => PrintAssets($"plan?id={card.Id}", $"Plan_odpisow_{card.InventoryNumber}")),
            () => CanPrintCard(card)) } : [],
        DocumentOperation("Usuń kartę…", "AssetDelete", () => Fire(t.DeleteCard), () => card.CanDelete && AdministrationPrompts != null, gap: true,
            hint: card.IsLocked ? "Karta ma zatwierdzone odpisy — zakończenie używania zapisuje się zdarzeniem." : null),
        DocumentOperation("Odśwież", "AssetsRefresh", () => Fire(t.Refresh), () => !card.IsUnsaved && !card.IsDirty),
        .. card.IsTable ? new[] { ColumnsOperation(t.TableId, "AssetColumnsOperation", () => true) } : [],
        CloseOperation("AssetBack", CloseAssetCard, t.SourceDocument is not null ? "Wróć do dokumentu (Esc)" : "Wróć do listy (Esc)")
    ];

    private bool CanPrintCard(AssetEditor card) => FileOpener != null && card is { IsUnsaved: false, IsDirty: false };

    public void CloseAssetCard()
    {
        if (busy || assets is not { } screen) return;
        async Task Close()
        {
            if (screen.SourceDocument is not { } document) { await screen.CloseCard(); return; }
            assets = null;
            await OpenDocuments();
            if (documents is { } opened) await opened.OpenId(document);
        }
        if (screen.Card?.IsDirty == true) RequestDiscard(() => Fire(Close)); else Fire(Close);
    }

    // Esc: karta i widoki wracają o krok, lista się zamyka.
    public void EscapeAssets()
    {
        if (busy || assets is not { } screen) return;
        if (screen.IsCard) CloseAssetCard(); else if (!screen.IsList) Fire(screen.Back); else CloseDocumentArea();
    }

    private Task PrintAssets(string query, string name) => Run(async () =>
    {
        if (FileOpener is not { } open || selectedCompany is not { } company || api is null) return;
        var html = await api.AssetPrint(company.CompanyId, query);
        var path = await PrintFiles.Save(company.Name, PrintFiles.AssetFolder, PrintFiles.NamePart(name) + ".html", html);
        await open(path);
        Report("Wydruk zapisano w " + path + ".");
    });

    private void OpenAssetDocument(AssetsViewModel screen)
    {
        if (screen.DocumentToOpen is { } id) Fire(() => OpenDocumentFromAssets(id));
    }

    // Jak z księgi: formularz dokumentu, a po jego zamknięciu powrót do środków w tym samym stanie.
    public async Task OpenDocumentFromAssets(int documentId)
    {
        if (busy) { Report("Trwa inna operacja — otwórz dokument po jej zakończeniu."); return; }
        if (HasUnsavedChanges) { RequestDiscard(() => { ClearNavigationDrafts(); _ = OpenDocumentFromAssets(documentId); }); return; }
        var screen = assets;
        await OpenDocuments();
        if (documents == null) { Report("Nie otwarto dokumentu — ekran dokumentów wymaga prawa do odczytu dokumentów w tej firmie."); return; }
        parkedAssets = screen;
        await documents.OpenId(documentId);
        if (documents?.IsEditing != true) ReturnToAssets();
        else ChangedAll();
    }

    private bool ReturnToAssets()
    {
        if (parkedAssets is not { } screen) return false;
        parkedAssets = null;
        documents?.StopCellWrites(); documents = null;
        assets = screen;
        while (returns.Count > 0 && returns[^1].Key == "Assets") returns.RemoveAt(returns.Count - 1);
        Show(ActiveScreen.DocumentArea);
        ChangedAll();
        Fire(screen.Refresh);
        return true;
    }
}
