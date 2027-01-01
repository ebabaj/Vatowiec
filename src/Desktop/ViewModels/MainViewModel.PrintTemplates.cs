namespace Vatowiec.Desktop.ViewModels;

// ADR-083: nawigacja i operacje ekranu Ustawienia instalacji → Wydruki (logika w PrintTemplatesViewModel).
public sealed partial class MainViewModel
{
    private PrintTemplatesViewModel? printTemplates;
    public PrintTemplatesViewModel? PrintTemplates => printTemplates;
    public bool IsPrintTemplatesScreen => session != null && screen == ActiveScreen.PrintTemplates;

    public Task OpenPrintTemplates()
    {
        if (!IsInstallationAdministrator || busy || IsOwnPasswordChange || api == null) return Task.CompletedTask;
        var model = new PrintTemplatesViewModel(api);
        return Run(async () =>
        {
            Show(ActiveScreen.PrintTemplates); printTemplates = model;
            WatchScreen(model, () => printTemplates == model, nameof(PrintTemplateOperations));
            model.PropertyChanged += (_, _) => Changed(nameof(HasUnsavedChanges));
            await model.Load();
        });
    }

    // Wybór innego wydruku z listy — przy niezapisanych zmianach najpierw pytanie o porzucenie.
    public void SelectPrintTemplate(string? code)
    {
        if (printTemplates is not { } model || code == null || code == model.Current?.Code || busy) return;
        void Open() => _ = Run(() => model.Open(code));
        if (model.IsDirty) { RequestDiscard(Open); Changed(nameof(PrintTemplates)); } else Open();
    }

    public Task SetPrintFooter(bool? program = null, bool? date = null) => printTemplates is not { } model || busy ? Task.CompletedTask
        : Run(async () => Report(await model.SetFooter(program, date)));

    public void ClosePrintTemplates()
    {
        if (busy) return;
        void Close() { printTemplates = null; Show(ActiveScreen.InstallationSettings); ChangedAll(); }
        if (printTemplates?.IsDirty == true) RequestDiscard(Close); else Close();
    }

    public WorkspaceOperation[] PrintTemplateOperations => printTemplates is not { } p ? [] : [
        DocumentOperation("Podgląd (dane przykładowe)", "PrintTemplatePreview", () => Fire(() => PreviewPrintTemplate(p)), () => p.IsLoaded && FileOpener != null,
            hint: "Wypełnia treść z pola (także niezapisaną) fikcyjnymi danymi i otwiera wynik w PDF. Szablonu nie zapisuje."),
        DocumentOperation("Zapisz szablon", "PrintTemplateSave", () => Fire(() => Run(async () => Report(await p.Save()))), () => p.IsDirty,
            hint: "Serwer sprawdza składnię i próbne wypełnienie danymi przykładowymi — szablon z błędem nie zostanie zapisany. Zmiana obowiązuje w całej instalacji."),
        DocumentOperation("Przywróć domyślny…", "PrintTemplateReset", () => Fire(() => ResetPrintTemplate(p)), () => p.CanReset && AdministrationPrompts != null,
            hint: "Wraca do szablonu dostarczonego z programem. Treść zmienionego szablonu zostaje w historii zmian."),
        DocumentOperation("Zapisz do pliku", "PrintTemplateExport", () => Fire(() => ExportPrintTemplate(p)), () => p.IsLoaded, gap: true,
            hint: $"Zapisuje treść z pola i opis zmiennych w Dokumenty\\VATowiec\\{PrintTemplatesViewModel.FolderName} — do pracy w dowolnym edytorze tekstu."),
        DocumentOperation("Wczytaj z pliku…", "PrintTemplateImport", () => Fire(() => ImportPrintTemplate(p)), () => p.IsLoaded && FilePicker != null,
            hint: "Wczytuje szablon z pliku do pola (bez zapisu) — potem podgląd i „Zapisz szablon”."),
        DocumentOperation("Odśwież", "PrintTemplateRefresh", () => Fire(() => RefreshPrintTemplates(p)), () => true, gap: true),
        CloseOperation("PrintTemplatesClose", ClosePrintTemplates)
    ];

    private Task PreviewPrintTemplate(PrintTemplatesViewModel p) => Run(async () =>
    {
        if (FileOpener is not { } open || await p.Preview() is not { } file) return;
        ReportPrinted("Podgląd na danych przykładowych zapisano w " + file.Path + (p.IsDirty ? " (treść niezapisana)." : "."), file);
        await open(file.Path);
    });

    private async Task ResetPrintTemplate(PrintTemplatesViewModel p)
    {
        if (AdministrationPrompts is not { } prompts || p.Current is not { } t) return;
        if (!await prompts.Confirm($"Przywrócić domyślny szablon wydruku „{t.Name}”? Zmiany wprowadzone w tej instalacji przestaną obowiązywać (zostaną w historii zmian)."))
            return;
        await Run(async () => Report(await p.Reset()));
    }

    private Task ExportPrintTemplate(PrintTemplatesViewModel p) => Run(async () =>
    {
        if (await p.Export() is { } path) Report("Zapisano szablon w " + path + " (obok opis zmiennych). Po zmianach w edytorze użyj „Wczytaj z pliku…”.");
    });

    private async Task ImportPrintTemplate(PrintTemplatesViewModel p)
    {
        if (FilePicker is not { } pick) return;
        var result = await pick(new FilePickRequest("Wczytaj szablon wydruku", "Szablon wydruku", ["*.liquid", "*.html", "*.htm", "*.txt"],
            PrintTemplatesViewModel.MaxFileBytes, "Plik szablonu jest za duży (najwyżej 1 MB)."));
        if (result.Rejected is { } rejected) { Report(rejected); return; }
        if (result.File is not { } file) return;
        Report(p.Import(file));
    }

    private Task RefreshPrintTemplates(PrintTemplatesViewModel p)
    {
        void Refresh() => _ = Run(() => p.Load());
        if (p.IsDirty) RequestDiscard(Refresh); else Refresh();
        return Task.CompletedTask;
    }
}
