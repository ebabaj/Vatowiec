using System.Collections.ObjectModel;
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
    private static readonly JpkVatRefundTerm NoTerm = new(null, "—");
    private static JpkVatRefundTerm[] Terms(int period) =>
        [NoTerm, .. JpkVatDeclarationFields.RefundTermsFor(period).Select(x => new JpkVatRefundTerm(x, JpkVatDeclarationFields.FlagLabel(x)))];

    private readonly IVatowiecApiClient api;
    private readonly Guid companyId;
    private readonly string companyName;
    private readonly bool canEdit;
    private readonly Func<Func<Task>, Task> run;
    private readonly Action<string> report;
    private JpkVatPreviewResponse? preview;
    private string month;
    private JpkVatRefundTerm refundTerm = NoTerm;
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
    public string Month { get => month; set { month = value; preview = null; Suppliers.Hide(); ShowRefundTerms(); ChangedAll(); } }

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
    // Terminy według wzoru miesiąca pliku (60 dni tylko do stycznia 2026). Lista jest jedna, a zmieniają się jej pozycje: podmieniona gubiłaby na ekranie
    // zaznaczenie. Usunięcie wybranej pozycji podaje na chwilę brak wyboru — pomijamy go.
    public ObservableCollection<JpkVatRefundTerm> RefundTerms { get; } = [.. Terms(JpkV7Fields.FirstPeriod)];
    private void ShowRefundTerms()
    {
        var wanted = Terms(TryPeriod() ?? JpkV7Fields.FirstPeriod);
        if (!wanted.Contains(refundTerm)) { refundTerm = NoTerm; Changed(nameof(RefundTerm)); }
        foreach (var gone in RefundTerms.Except(wanted).ToArray()) RefundTerms.Remove(gone);
        for (var i = 0; i < wanted.Length; i++) if (!RefundTerms.Contains(wanted[i])) RefundTerms.Insert(i, wanted[i]);
    }
    public JpkVatRefundTerm RefundTerm { get => refundTerm; set { if (value is not null) refundTerm = value; } }
    public string RefundOffset { get; set; } = "";
    public string RefundOffsetTaxKind { get; set; } = "";
    public string Justification { get; set; } = "";
    public JpkVatFlagOption[] Flags { get; private set; } = [.. FlagCodes.Select(x => new JpkVatFlagOption(x, false))];
    public bool IncludeRecords { get => includeRecords; set { includeRecords = value; ChangedAll(); } }
    public bool IncludeDeclaration { get => includeDeclaration; set { includeDeclaration = value; ChangedAll(); } }
    public bool InstructionsAccepted { get => instructionsAccepted; set { instructionsAccepted = value; ChangedAll(); } }

    // ADR-089 §5: pola własne pliku i definicja, według której powstaje.
    public OwnValueInput[] OwnInputs { get; private set; } = [];
    public string OriginText => preview?.Origin is { Length: > 0 } origin ? $"Definicja pliku: {origin}." : "";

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

    private int? TryPeriod() =>
        DateTime.TryParseExact((month ?? "").Trim(), ["yyyy-MM", "yyyyMM", "MM.yyyy", "MM/yyyy"], CultureInfo.InvariantCulture, DateTimeStyles.None, out var at)
            ? at.Year * 100 + at.Month : null;

    private int? Period()
    {
        if (TryPeriod() is { } period) return period;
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

    private void ShowOwn() => OwnInputs = OwnValueInput.Create(preview?.OwnFields, own, () => { });
    private OwnValue[]? own;

    private JpkVatDeclarationInput? Input()
    {
        var errors = new List<string>();
        Amount(PreviousSurplus, "Nadwyżka z poprzedniej deklaracji (P_39)", errors, out var surplus);
        Amount(CashRegisterRelief, "Ulga na kasy rejestrujące", errors, out var relief);
        Amount(Abandoned, "Zaniechanie poboru (P_50)", errors, out var abandoned);
        Amount(Refund, "Zwrot (P_54)", errors, out var refund);
        Amount(RefundOffset, "Zwrot zaliczony na poczet zobowiązań (P_60)", errors, out var offset);
        own = OwnValueInput.ReadAll(OwnInputs, errors) is { Length: > 0 } values ? values : null;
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
        own = null;
        (includeRecords, includeDeclaration) = (result.SuggestRecords, result.SuggestDeclaration);
        if (!includeRecords && !includeDeclaration) includeRecords = true;
        (preview, resultText, htmlPath, confirmReplace) = (result, null, null, false);
        ShowOwn();
        ChangedAll();
    });

    // Przeliczenie z wpisanymi polami i wybranym zakresem.
    public Task Recalculate() => preview is null ? Load() : run(async () =>
    {
        if (Period() is not { } period || Input() is not { } input) return;
        await Refresh(period, input);
    });

    private async Task Refresh(int period, JpkVatDeclarationInput input)
    {
        preview = await api.JpkVatPreview(companyId, new JpkVatFileRequest(period, IncludeRecords, IncludeDeclaration && DeclarationAllowed, input, InstructionsAccepted, Own: own));
        ShowOwn();
        ChangedAll();
    }

    private void Fill(JpkVatDeclarationInput input)
    {
        PreviousSurplus = Text(input.PreviousSurplus);
        CashRegisterRelief = Text(input.CashRegisterRelief);
        Abandoned = Text(input.Abandoned);
        Refund = Text(input.Refund);
        RefundTerm = RefundTerms.FirstOrDefault(x => x.Code == input.RefundTerm) ?? NoTerm;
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
            operation, Environment.MachineName, replace, own, preview?.Fingerprint);
        // Zastępowane niewysłane pliki tej formy za okres — po zapisie ich pliki XML i podglądy HTML znikają z dysku (jak przy usuwaniu).
        var replaced = replace
            ? (await api.Declarations(companyId)).Where(x => x.Status == DeclarationStatuses.Created && x.Period == period && x.FormCode == preview?.Form).ToArray()
            : [];
        JpkVatGenerateResponse result;
        try { result = await GeneratedJpk.Pending(() => api.GenerateJpkVat(companyId, request), report); }
        catch (ApiException error) when (error.Code == "jpk_vat_unsent_exists")
        {
            confirmReplace = true;
            ChangedAll();
            report(error.Message);
            return;
        }
        catch (ApiException error) when (error.Code == "jpk_vat_changed")
        {
            // Ewidencja albo pola zmieniły się po podglądzie: pokazujemy aktualny podgląd, a plik powstaje dopiero po kolejnym kliknięciu.
            (operation, confirmReplace) = (null, false);
            await Refresh(period, input);
            report("Dane pliku zmieniły się od ostatniego podglądu. Podgląd jest już przeliczony — sprawdź go i wytwórz plik jeszcze raz.");
            return;
        }
        catch (ApiException) { operation = null; throw; }
        operation = null;
        confirmReplace = false;
        var removedFiles = await GeneratedJpk.RemoveReplaced(api, companyId, companyName, replaced);
        var path = await GeneratedJpk.Save(companyName, result.FileName, result.ContentBase64);
        htmlPath = await JpkViewerRunner.Render(companyName, path);
        await GeneratedJpk.WritePath(api, companyId, result.Declaration, path, report);
        resultText = $"Wytworzono {result.Declaration.DocumentNumber}: {path}" + (htmlPath is null
            ? JpkViewerRunner.Executable() is null ? " (podglądu HTML nie utworzono: brak programu JpkViewer)." : " (podglądu HTML nie udało się utworzyć)."
            : $" i podgląd {Path.GetFileName(htmlPath)}.") + " Plik jest w tabeli RAPORTY → Deklaracje ze statusem „Wytworzony”.";
        resultText += removedFiles;
        report(resultText);
        await Refresh(period, input);
    });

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
