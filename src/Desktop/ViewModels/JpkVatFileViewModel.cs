using System.ComponentModel;
using System.Globalization;
using System.Runtime.CompilerServices;
using Vatowiec.Desktop.Services;
using Vatowiec.SharedContracts;

namespace Vatowiec.Desktop.ViewModels;

public sealed record JpkVatAmountRow(string Field, string Label, string Amount);

public sealed class JpkVatFlagOption(string code, bool isChecked) : INotifyPropertyChanged
{
    private bool isChecked = isChecked;
    public event PropertyChangedEventHandler? PropertyChanged;
    public string Code { get; } = code;
    public string Label => $"{JpkVatDeclarationFields.FlagLabel(Code)} ({Code})";
    public bool IsChecked { get => isChecked; set { isChecked = value; PropertyChanged?.Invoke(this, new(nameof(IsChecked))); } }
}

public sealed record JpkVatRefundTerm(string? Code, string Label)
{
    public override string ToString() => Label;
}

// ADR-075 §8: RAPORTY → „Plik JPK_VAT”. Plik buduje i sprawdza API; program zapisuje go w Dokumenty\[Firma]\Raporty\JPK,
// tworzy podgląd HTML programem JpkViewer i wpisuje ścieżkę do tabeli deklaracji.
public sealed class JpkVatFileViewModel : INotifyPropertyChanged
{
    public static readonly string[] FlagCodes = ["P_63", "P_64", "P_65", "P_66", "P_660", "P_67"];
    public static readonly JpkVatRefundTerm[] RefundTerms =
        [new(null, "—"), .. new[] { "P_540", "P_55", "P_56", "P_560", "P_58" }.Select(x => new JpkVatRefundTerm(x, JpkVatDeclarationFields.FlagLabel(x)))];

    private readonly IVatowiecApiClient api;
    private readonly Guid companyId;
    private readonly string companyName;
    private readonly bool canEdit;
    private readonly Func<Func<Task>, Task> run;
    private readonly Action<string> report;
    private JpkVatPreviewResponse? preview;
    private string month;
    private bool includeRecords = true, includeDeclaration = true, instructionsAccepted, confirmReplace;
    private Guid? operation;
    private string? resultText, htmlPath;
    public event PropertyChangedEventHandler? PropertyChanged;

    public JpkVatFileViewModel(IVatowiecApiClient api, Guid companyId, string companyName, bool canEdit, Func<Func<Task>, Task> run,
        Action<string> report, DateOnly? today = null)
    {
        (this.api, this.companyId, this.companyName, this.canEdit, this.run, this.report) = (api, companyId, companyName, canEdit, run, report);
        var previous = (today ?? DateOnly.FromDateTime(DateTime.Today)).AddMonths(-1);
        month = $"{previous.Year:0000}-{previous.Month:00}";
        Suppliers = new VatSupplierCheckViewModel(api, companyId, report);
    }

    // Miesiąc pliku (RRRR-MM); zmiana czyści podgląd — „Przelicz” liczy go od nowa z podpowiedziami.
    public string Month { get => month; set { month = value; preview = null; Suppliers.Hide(); ChangedAll(); } }

    // Uwaga właściciela 2026-12-13: status VAT dostawców miesiąca pliku — przed wytworzeniem JPK albo w trakcie.
    public VatSupplierCheckViewModel Suppliers { get; }
    public Task ShowSuppliers() => run(async () =>
    {
        if (Period() is not { } period) return;
        await Suppliers.Load(period, period);
    });
    public Task CheckSuppliers() => Suppliers.CheckAll();
    public void StopSuppliers() => Suppliers.Stop();
    public string PreviousSurplus { get; set; } = "";
    public string CashRegisterRelief { get; set; } = "";
    public string Abandoned { get; set; } = "";
    public string Refund { get; set; } = "";
    public JpkVatRefundTerm RefundTerm { get; set; } = RefundTerms[0];
    public string RefundOffset { get; set; } = "";
    public string RefundOffsetTaxKind { get; set; } = "";
    public string Justification { get; set; } = "";
    public JpkVatFlagOption[] Flags { get; private set; } = [.. FlagCodes.Select(x => new JpkVatFlagOption(x, false))];
    public bool IncludeRecords { get => includeRecords; set { includeRecords = value; ChangedAll(); } }
    public bool IncludeDeclaration { get => includeDeclaration; set { includeDeclaration = value; ChangedAll(); } }
    public bool InstructionsAccepted { get => instructionsAccepted; set { instructionsAccepted = value; ChangedAll(); } }

    public bool HasPreview => preview is not null;
    public bool IsCorrection => preview?.Purpose == 2;
    public bool DeclarationAllowed => preview?.DeclarationAllowed == true;
    public bool ShowDeclaration => DeclarationAllowed && IncludeDeclaration;
    public bool CanChooseParts => IsCorrection;
    public bool CanGenerate => GenerateHint is null && preview is not null;
    // Powód nieaktywnego „Wytwórz plik” — widoczny pod przyciskiem (pouczenia są na dole okna i łatwo ich nie zauważyć).
    public string? GenerateHint => !canEdit ? "Wytworzenie pliku wymaga prawa do edycji dokumentów."
        : preview is null ? null
        : preview.Errors.Length > 0 ? "Plik nie powstanie — popraw błędy wypisane w oknie."
        : !IncludeRecords && !(IncludeDeclaration && DeclarationAllowed) ? "Zaznacz część pliku: ewidencję albo deklarację."
        : IncludeDeclaration && DeclarationAllowed && !InstructionsAccepted ? "Zaznacz „Zapoznałem się z pouczeniami” — na dole okna, pod polami deklaracji."
        : null;
    public bool HasGenerateHint => GenerateHint is not null;
    public bool ConfirmReplace => confirmReplace;
    public string Header => preview is not { } x ? "Wybierz miesiąc i kliknij „Przelicz”." :
        $"{x.Form ?? "Forma JPK nie ustawiona"} · {VatRegisterText.Period(x.Period)} · " +
        (x.Purpose == 1 ? "złożenie (cel 1)" : $"korekta (cel 2) pliku {x.CorrectsDocumentNumber}");
    public string Summary => preview is not { } x ? "" :
        $"Wiersze sprzedaży: {x.SaleRows}, podatek należny {Money(x.OutputTax)} · wiersze zakupu: {x.PurchaseRows}, podatek naliczony {Money(x.InputTax)}" +
        (x.UnsentDeclarations > 0 ? $" · niewysłane pliki za ten okres w tabeli deklaracji: {x.UnsentDeclarations}" : "");
    public string SuggestionSource => preview?.SuggestedInputSource is { } source ? $"Podpowiedź pól: {source}." : "";
    public JpkVatAmountRow[] Amounts => preview is not { } x ? [] :
        [.. x.Declaration.Select(a => new JpkVatAmountRow(a.Field, JpkVatDeclarationFields.Label(a.Field), a.Amount.ToString("N0", Pl)))];
    public string[] Errors => preview?.Errors ?? [];
    public string[] Warnings => preview?.Warnings ?? [];
    public bool HasErrors => Errors.Length > 0;
    public bool HasWarnings => Warnings.Length > 0;
    public string? ResultText => resultText;
    public bool HasHtml => htmlPath is not null && File.Exists(htmlPath);
    public string Folder => ReportFolders.Jpk(companyName);

    private static readonly CultureInfo Pl = CultureInfo.GetCultureInfo("pl-PL");
    private static string Money(decimal value) => value.ToString("N2", Pl) + " zł";

    private int? Period()
    {
        var text = (month ?? "").Trim();
        if (DateTime.TryParseExact(text, ["yyyy-MM", "yyyyMM", "MM.yyyy", "MM/yyyy"], CultureInfo.InvariantCulture, DateTimeStyles.None, out var at))
            return at.Year * 100 + at.Month;
        report("Miesiąc w postaci RRRR-MM, np. 2026-10.");
        return null;
    }

    // Kwota w pełnych złotych (pusta — brak); spacje i separatory tysięcy dozwolone.
    private static bool Amount(string text, string label, List<string> errors, out long? value)
    {
        value = null;
        var clean = new string([.. (text ?? "").Where(c => !char.IsWhiteSpace(c) && c != ' ')]);
        if (clean.Length == 0) return true;
        if (long.TryParse(clean, NumberStyles.AllowLeadingSign, CultureInfo.InvariantCulture, out var parsed)) { value = parsed; return true; }
        errors.Add($"{label}: wpisz kwotę w pełnych złotych.");
        return false;
    }

    private JpkVatDeclarationInput? Input()
    {
        var errors = new List<string>();
        Amount(PreviousSurplus, "Nadwyżka z poprzedniej deklaracji (P_39)", errors, out var surplus);
        Amount(CashRegisterRelief, "Ulga na kasy rejestrujące", errors, out var relief);
        Amount(Abandoned, "Zaniechanie poboru (P_50)", errors, out var abandoned);
        Amount(Refund, "Zwrot (P_54)", errors, out var refund);
        Amount(RefundOffset, "Zwrot zaliczony na poczet zobowiązań (P_60)", errors, out var offset);
        if (errors.Count > 0) { report(string.Join(" ", errors)); return null; }
        return new JpkVatDeclarationInput(surplus, relief, abandoned, refund, RefundTerm.Code, offset, Text(RefundOffsetTaxKind),
            [.. Flags.Where(x => x.IsChecked).Select(x => x.Code)], Text(Justification));
    }

    private static string? Text(string? value) => string.IsNullOrWhiteSpace(value) ? null : value.Trim();
    private static string Text(long? value) => value?.ToString(CultureInfo.InvariantCulture) ?? "";

    // Przeliczenie od nowa: cel, zakres korekty i pola deklaracji według podpowiedzi programu.
    public Task Load() => run(async () =>
    {
        if (Period() is not { } period) return;
        var result = await api.JpkVatPreview(companyId, new JpkVatFileRequest(period, true, true, null, false));
        Fill(result.SuggestedInput);
        (includeRecords, includeDeclaration) = (result.SuggestRecords, result.SuggestDeclaration);
        if (!includeRecords && !includeDeclaration) includeRecords = true;
        (preview, resultText, htmlPath, confirmReplace) = (result, null, null, false);
        ChangedAll();
    });

    // Przeliczenie z wpisanymi polami i wybranym zakresem.
    public Task Recalculate() => preview is null ? Load() : run(async () =>
    {
        if (Period() is not { } period || Input() is not { } input) return;
        preview = await api.JpkVatPreview(companyId, new JpkVatFileRequest(period, IncludeRecords, IncludeDeclaration && DeclarationAllowed, input, InstructionsAccepted));
        ChangedAll();
    });

    private void Fill(JpkVatDeclarationInput input)
    {
        PreviousSurplus = Text(input.PreviousSurplus);
        CashRegisterRelief = Text(input.CashRegisterRelief);
        Abandoned = Text(input.Abandoned);
        Refund = Text(input.Refund);
        RefundTerm = RefundTerms.FirstOrDefault(x => x.Code == input.RefundTerm) ?? RefundTerms[0];
        RefundOffset = Text(input.RefundOffset);
        RefundOffsetTaxKind = input.RefundOffsetTaxKind ?? "";
        Justification = input.Justification ?? "";
        Flags = [.. FlagCodes.Select(x => new JpkVatFlagOption(x, input.Flags?.Contains(x) == true))];
    }

    public Task Generate() => Send(false);
    public Task Replace() => Send(true);
    public void CancelReplace() { confirmReplace = false; operation = null; ChangedAll(); }

    private Task Send(bool replace) => !CanGenerate ? Task.CompletedTask : run(async () =>
    {
        if (Period() is not { } period || Input() is not { } input) return;
        operation ??= Guid.NewGuid();
        var request = new JpkVatFileRequest(period, IncludeRecords, IncludeDeclaration && DeclarationAllowed, input, InstructionsAccepted,
            operation, Environment.MachineName, replace);
        // Zastępowane niewysłane pliki tej formy za okres — po zapisie ich pliki XML i HTML znikają z dysku (jak przy usuwaniu).
        var replaced = replace
            ? (await api.Declarations(companyId)).Where(x => x.Status == DeclarationStatuses.Created && x.Period == period && x.FormCode == preview?.Form).ToArray()
            : [];
        JpkVatGenerateResponse result;
        try { result = await Pending(() => api.GenerateJpkVat(companyId, request)); }
        catch (ApiException error) when (error.Code == "jpk_vat_unsent_exists")
        {
            confirmReplace = true;
            ChangedAll();
            report(error.Message);
            return;
        }
        catch (ApiException) { operation = null; throw; }
        operation = null;
        confirmReplace = false;
        var removedFiles = "";
        if (replaced.Length > 0)
        {
            // Pliki usuwamy tylko dla deklaracji, których po zapisie już nie ma w tabeli.
            var remaining = (await api.Declarations(companyId)).Select(x => x.Id).ToHashSet();
            removedFiles = string.Concat(replaced.Where(x => !remaining.Contains(x.Id))
                .Select(x => DeclarationsViewModel.FilesText(DeclarationsViewModel.RemoveLocalFiles(x, companyName))));
        }
        var folder = ReportFolders.EnsureJpk(companyName);
        var path = Path.Combine(folder, result.FileName);
        var content = Convert.FromBase64String(result.ContentBase64);
        if (!File.Exists(path) || !File.ReadAllBytes(path).AsSpan().SequenceEqual(content)) await File.WriteAllBytesAsync(path, content);
        htmlPath = await JpkViewerRunner.Render(path);
        try { await api.WriteDeclarationField(companyId, result.Declaration.Id, new DeclarationFieldRequest(DeclarationFields.FilePath, path, result.Declaration.FilePath)); }
        catch (ApiException error) { report($"Plik zapisano, ale nie wpisano ścieżki do tabeli deklaracji: {error.Message}"); }
        resultText = $"Wytworzono {result.Declaration.DocumentNumber}: {path}" + (htmlPath is null
            ? JpkViewerRunner.Executable() is null ? " (podglądu HTML nie utworzono: brak programu JpkViewer)." : " (podglądu HTML nie udało się utworzyć)."
            : $" i podgląd {Path.GetFileName(htmlPath)}.") + " Plik jest w tabeli RAPORTY → Deklaracje ze statusem „Wytworzony”.";
        resultText += removedFiles;
        report(resultText);
        preview = await api.JpkVatPreview(companyId, new JpkVatFileRequest(period, IncludeRecords, IncludeDeclaration && DeclarationAllowed, input, InstructionsAccepted));
        ChangedAll();
    });

    private async Task<T> Pending<T>(Func<Task<T>> call)
    {
        for (var attempt = 1; ; attempt++)
        {
            try { return await call(); }
            catch (ApiException error) when (error.Code == "file_store_pending" && attempt < DeclarationsViewModel.PendingAttempts)
            {
                report(error.Message);
                await Task.Delay(DeclarationsViewModel.PendingDelay);
            }
        }
    }

    public void OpenHtml() { if (htmlPath is not null) Shell(htmlPath); }
    public void OpenFolder() => Shell(ReportFolders.EnsureJpk(companyName));

    private static void Shell(string path)
    {
        if (DeclarationsViewModel.LauncherForTests.Value is { } launch) { launch(path); return; }
        try { System.Diagnostics.Process.Start(new System.Diagnostics.ProcessStartInfo(path) { UseShellExecute = true }); }
        catch (Win32Exception) { }
    }

    private void Changed([CallerMemberName] string? name = null) => PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(name));
    private void ChangedAll() => Changed(string.Empty);
}
