using System.Globalization;
using Vatowiec.Desktop.Services;
using Vatowiec.SharedContracts;

namespace Vatowiec.Desktop.ViewModels;

// ADR-055: ekran DOKUMENTY → Faktury z KSeF (KsefViewModel); ustawienia KSeF firmy — CompanyIntegrationsViewModel.
public sealed partial class MainViewModel
{
    private KsefViewModel? ksef;

    public KsefViewModel? Ksef => ksef;
    public bool IsKsefScreen => IsWorkspace && ksef != null;

    public Task OpenKsef()
    {
        if (!CanViewDocuments || busy || api == null || selectedCompany == null) return Task.CompletedTask;
        if (HasUnsavedChanges) { RequestDiscard(() => { ClearNavigationDrafts(); _ = OpenKsef(); }); return Task.CompletedTask; }
        CancelContractorLoading(); ClearNavigationDrafts();
        Show(ActiveScreen.DocumentArea);
        ksef = new KsefViewModel(api, selectedCompany.CompanyId, CanEditDocuments && CanEditContractors, Run, Report,
            DateKindPreference("KsefInvoices"), kind => SaveDateKind("KsefInvoices", kind), () => KsefSort, () => KsefFilters, RefuseBusyChange, BackgroundSessionLost)
        {
            Abandoned = ListAbandoned(),
            Linked = NewLinkedDocument(nameof(KsefOperations)),
            Confirm = text => AdministrationPrompts?.Confirm(text) ?? Task.FromResult(false),
            Choose = (text, answers) => AdministrationPrompts?.Choose(text, answers) ?? Task.FromResult<int?>(null),
            PendingRead = SetKsefPending
        };
        SharePeriod(ksef.Period);
        var opened = ksef;
        WatchScreen(opened, () => ksef == opened, nameof(KsefOperations));
        ChangedAll();
        return ksef.Load();
    }

    // ADR-079 §10: operacje skrzynki KSeF w kolumnie po prawej (jak na ekranie Dokumenty); „Zamknij” ostatni.
    public WorkspaceOperation[] KsefOperations => ksef is not { } k ? [] : [
        DocumentOperation("Pobierz teraz z KSeF", "KsefDownload", () => Fire(k.RequestDownload), () => k.CanDownload,
            hint: k.CanImport ? "Skrzynkę wypełnia automatycznie usługa VATowiec Operations co ustawioną liczbę minut (Ustawienia firmy → KSeF). Tu można pobrać nowe faktury od razu."
                : "Pobieranie i dodawanie do dokumentów wymaga praw do edycji dokumentów i kontrahentów."),
        .. k.CanImport ? new[] {
            DocumentOperation("Zaznacz brakujące w dokumentach", "KsefSelectMissing", k.SelectMissing, () => k.Rows.Count > 0, gap: true),
            DocumentOperation("Sprawdź (podgląd)", "KsefPreview", () => Fire(k.Preview), () => k.CanAdd,
                hint: "Co się stanie po „Dodaj do dokumentów” — bez zapisu"),
            DocumentOperation("Dodaj do dokumentów", "KsefAdd", () => Fire(k.Add), () => k.CanAdd,
                hint: "Zaznaczone faktury trafiają do dokumentów . Dokument, który już jest i ma własną treść, program zastąpi treścią z KSeF tylko po zgodzie") } : [],
        .. k.CanImport ? new[] { DocumentOperation("Powiąż z dokumentami", "KsefLink", () => Fire(k.Link), () => k.CanLink,
                hint: "Faktury, które są już w dokumentach, ale bez powiązania albo bez numeru KSeF: program pokaże listę i po zgodzie dopisze numer KSeF. Treść dokumentów i ewidencja się nie zmieniają.") } : [],
        DocumentOperation("Pokaż dokument (Ctrl+O)", "KsefOpenDocument", () => OpenKsefDocument(k), () => k.DocumentToOpen is not null, gap: true,
            hint: "Formularz dokumentu utworzonego z tej faktury."),
        .. UndoOperation(k.Linked, "KsefUndoDocument"),
        DocumentOperation(k.PdfLabel, "KsefPdfShow", () => Fire(() => FileOpener is { } open ? k.ShowPdf(open) : Task.CompletedTask), () => k.CanShowPdf && FileOpener != null,
            gap: true, hint: "Zaznaczone faktury (najwyżej 20 naraz), a bez zaznaczenia — wskazany wiersz"),
        DocumentOperation("Oryginał XML", "KsefXmlShow", () => Fire(() => k.ShowXml()), () => k.CanShowXml),
        DocumentOperation("Odśwież", "KsefShow", () => Fire(k.Show), () => true, gap: true),
        CloseOperation("KsefClose", CloseDocumentArea)
    ];

    private void OpenKsefDocument(KsefViewModel screen)
    {
        if (screen.DocumentToOpen is { } id) Fire(() => OpenDocumentFromKsef(id));
    }

    // Jak z Rejestrów VAT: skrzynka zostaje w pamięci, a zamknięcie dokumentu wraca do niej w tym samym stanie.
    private KsefViewModel? parkedKsef;
    public bool IsDocumentFromKsef => parkedKsef != null;

    public async Task OpenDocumentFromKsef(int documentId)
    {
        if (busy) { Report("Trwa inna operacja — otwórz dokument po jej zakończeniu."); return; }
        if (HasUnsavedChanges) { RequestDiscard(() => { ClearNavigationDrafts(); _ = OpenDocumentFromKsef(documentId); }); return; }
        var screen = ksef;
        await OpenDocuments();
        if (documents == null) { Report("Nie otwarto dokumentu — ekran dokumentów wymaga prawa do odczytu dokumentów w tej firmie."); return; }
        parkedKsef = screen;
        await documents.OpenId(documentId, screen?.DocumentList);
        if (documents?.IsEditing != true) ReturnToKsef();
        else ChangedAll();
    }

    private bool ReturnToKsef()
    {
        if (parkedKsef is not { } screen) return false;
        parkedKsef = null;
        documents?.StopCellWrites(); documents = null;
        ksef = screen;
        while (returns.Count > 0 && returns[^1].Key == "Ksef") returns.RemoveAt(returns.Count - 1);
        Show(ActiveScreen.DocumentArea);
        ChangedAll();
        Fire(screen.Refresh);
        return true;
    }
}
