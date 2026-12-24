using System.Collections.ObjectModel;
using System.ComponentModel;
using System.Globalization;
using System.Runtime.CompilerServices;
using Vatowiec.Desktop.Services;
using Vatowiec.SharedContracts;

namespace Vatowiec.Desktop.ViewModels;

// ADR-069 §7.1, §8: zakładka „Rejestr VAT” dokumentu — wiersze ewidencji z działaniami (zmiana miesiąca, wycofanie),
// kompletność stron z decyzją „rozpatrzono w całości” i okno „Do ewidencji” (propozycja, daty pozycji, rejestry, zapis).
// Operacje wykonuje przekazany run (zajętość, błędy, komunikat) — jak DocumentsViewModel.
public sealed class DocumentVatRegisterViewModel(IVatowiecApiClient api, Guid companyId, int documentId, bool canEdit,
    Func<Func<Task>, Task> run, Action<string> report, Action<VatDocumentRegister>? changed = null) : INotifyPropertyChanged
{
    private static readonly CultureInfo Polish = CultureInfo.GetCultureInfo("pl-PL");
    private static readonly Choice DefaultRegister = new(null, "według rodzaju dokumentu");
    private VatEntryProposal? proposal;
    private Guid operationId;
    private string warnings = "", salePeriod = "", purchasePeriod = "";
    private Choice saleRegister = DefaultRegister, purchaseRegister = DefaultRegister;
    private Dictionary<int, string> registerNames = [];

    public event PropertyChangedEventHandler? PropertyChanged;
    public bool CanEdit { get; } = canEdit;
    // Pytanie serwera o zmianę miesiąca z wysłanym JPK (ADR-092 §4.4).
    public Func<string, Task<bool>>? Confirm { get; init; }
    public ObservableCollection<VatEntryRow> Entries { get; } = [];
    public ObservableCollection<VatCoverageRow> Coverage { get; } = [];
    public ObservableCollection<VatProposalEntryRow> ProposalEntries { get; } = [];
    public ObservableCollection<VatProposalLineRow> ProposalLines { get; } = [];
    public Choice[] SaleRegisters { get; private set; } = [DefaultRegister];
    public Choice[] PurchaseRegisters { get; private set; } = [DefaultRegister];
    public Choice SaleRegister { get => saleRegister; set { saleRegister = value ?? DefaultRegister; Changed(); } }
    public Choice PurchaseRegister { get => purchaseRegister; set { purchaseRegister = value ?? DefaultRegister; Changed(); } }
    public string SalePeriod { get => salePeriod; set { salePeriod = value ?? ""; Changed(); } }
    public string PurchasePeriod { get => purchasePeriod; set { purchasePeriod = value ?? ""; Changed(); } }
    // §7.7: marża — pola widoczne, gdy propozycja ma kwotę brutto marży (SprzedazVAT_Marza).
    private static readonly Choice DefaultMarginRate = new(null, "Wybierz stawkę");
    private string marginValue = "", marginNote = "";
    private Choice marginRate = DefaultMarginRate, buyerRate = DefaultMarginRate;
    private VatEntryProposalRequest? calculated;
    public Choice BuyerRate { get => buyerRate; set { buyerRate = value ?? DefaultMarginRate; Changed(); } }
    public bool HasBuyerRate => proposal?.Entries.Any(x => x.BuyerSide) == true || proposal?.HasBuyerRate == true;
    public Choice[] MarginRates { get; private set; } = [DefaultMarginRate];
    public string MarginValue { get => marginValue; set { marginValue = value ?? ""; Changed(); } }
    public Choice MarginRate { get => marginRate; set { marginRate = value ?? DefaultMarginRate; Changed(); } }
    public string MarginNote { get => marginNote; set { marginNote = value ?? ""; Changed(); } }
    public bool HasMargin => proposal?.HasMargin == true || proposal?.Entries.Any(x => x.Amounts.Any(a => a.Field == JpkV7Fields.SaleMargin)) == true;
    // §7.11: ulga na złe długi (sprzedaż, art. 89a) i korekta niezapłaconego zakupu (art. 89b) — wiersz korekty tej samej
    // faktury. Rodzaje zależą od wierszy dokumentu: zapłata tylko po wcześniejszym zmniejszeniu.
    private bool badDebtMode;
    private TextChoice? badDebtKind;
    private Choice? badDebtRelated;
    private string badDebtPeriod = "", badDebtDue = "", badDebtPaid = "", badDebtAmount = "";
    public TextChoice[] BadDebtKinds { get; private set; } = [];
    public Choice[] BadDebtReductions { get; private set; } = [];
    public TextChoice? BadDebtKind
    {
        get => badDebtKind;
        set { badDebtKind = value; Changed(); Changed(nameof(BadDebtIsPayment)); RefreshReductions(); }
    }
    public Choice? BadDebtRelated { get => badDebtRelated; set { badDebtRelated = value; Changed(); } }
    public bool BadDebtIsPayment => badDebtKind?.Code is VatEntryEventKinds.BadDebtPaid or VatEntryEventKinds.DebtorPaid;
    public bool HasBadDebt => CanEdit && BadDebtKinds.Length > 0;
    public string BadDebtPeriod { get => badDebtPeriod; set { badDebtPeriod = value ?? ""; Changed(); } }
    public string BadDebtDue { get => badDebtDue; set { badDebtDue = value ?? ""; Changed(); } }
    public string BadDebtPaid { get => badDebtPaid; set { badDebtPaid = value ?? ""; Changed(); } }
    public string BadDebtAmount { get => badDebtAmount; set { badDebtAmount = value ?? ""; Changed(); } }
    public string Warnings { get => warnings; private set { warnings = value; Changed(); Changed(nameof(HasWarnings)); } }
    public bool HasWarnings => warnings.Length > 0;
    public bool HasEntries => Entries.Count > 0;
    public bool HasProposal => proposal is not null;
    public bool CanSaveProposal => CanEdit && proposal is { Entries.Length: > 0 };
    public string CoverageText => Coverage.Count == 0 ? "" : string.Join("   ", Coverage.Select(x => x.Text));

    public Task Load() => run(async () => Apply(await api.VatEntryState(companyId, documentId)));

    public async Task LoadRegisters()
    {
        try
        {
            var rows = await api.DocumentDictionaryRows(companyId, "VatRegisters");
            registerNames = rows.ToDictionary(x => x.Id, x => x.Values.GetValueOrDefault("Name") ?? x.Values.GetValueOrDefault("Code") ?? $"#{x.Id}");
            Choice[] Of(string kind) => [DefaultRegister, .. rows.Where(x => x.Values.GetValueOrDefault("Kind") == kind && x.Values.GetValueOrDefault("IsActive") != "false")
                .Select(x => new Choice(x.Id, registerNames[x.Id]))];
            SaleRegisters = Of(VatRegisterSides.Sale); PurchaseRegisters = Of(VatRegisterSides.Purchase);
            Changed(nameof(SaleRegisters)); Changed(nameof(PurchaseRegisters));
            var rates = await api.DocumentDictionaryRows(companyId, "VatRates");
            MarginRates = [DefaultMarginRate, .. rates.Where(x => x.Values.GetValueOrDefault("IsActive") != "false" &&
                decimal.TryParse(x.Values.GetValueOrDefault("Rate")?.Replace(",", "."), NumberStyles.Number, CultureInfo.InvariantCulture, out var r) && r > 0)
                .Select(x => new Choice(x.Id, x.Values.GetValueOrDefault("Name") ?? x.Values.GetValueOrDefault("Code") ?? $"#{x.Id}"))];
            Changed(nameof(MarginRates));
        }
        // Stabilizacja 2 (przegląd §3.1 A17): bez słowników listy wyboru są niepełne — użytkownik musi o tym wiedzieć.
        catch (ApiException ex) { report("Nie wczytano słowników rejestrów VAT i stawek do zakładki „Rejestr VAT”: " + ex.Message); }
        catch (NotSupportedException) { }
    }

    public void Apply(VatDocumentRegister state)
    {
        Entries.Clear();
        foreach (var entry in state.Entries) Entries.Add(new VatEntryRow(entry));
        Coverage.Clear();
        foreach (var side in state.Coverage) Coverage.Add(new VatCoverageRow(side));
        Changed(nameof(HasEntries)); Changed(nameof(CoverageText));
        RefreshBadDebtKinds(state.Entries);
        changed?.Invoke(state);
    }

    private static readonly string[] BasisKinds = [VatEntryEventKinds.Regular, VatEntryEventKinds.Correction, VatEntryEventKinds.Imported];

    private void RefreshBadDebtKinds(VatRegisterEntryItem[] entries)
    {
        bool Has(string register) => entries.Any(x => x.Register == register && BasisKinds.Contains(x.EventKind));
        var kinds = new List<TextChoice>();
        if (Has(VatRegisterSides.Sale))
        {
            kinds.Add(new(VatEntryEventKinds.BadDebt, "Ulga na złe długi (niezapłacona sprzedaż)"));
            if (entries.Any(x => x.EventKind == VatEntryEventKinds.BadDebt)) kinds.Add(new(VatEntryEventKinds.BadDebtPaid, "Zapłata po uldze na złe długi"));
        }
        if (Has(VatRegisterSides.Purchase))
        {
            kinds.Add(new(VatEntryEventKinds.DebtorCorr, "Korekta niezapłaconego zakupu"));
            if (entries.Any(x => x.EventKind == VatEntryEventKinds.DebtorCorr)) kinds.Add(new(VatEntryEventKinds.DebtorPaid, "Zapłata po korekcie zakupu"));
        }
        BadDebtKinds = [.. kinds];
        Changed(nameof(BadDebtKinds)); Changed(nameof(HasBadDebt));
        BadDebtKind = BadDebtKinds.FirstOrDefault(x => x.Code == badDebtKind?.Code) ?? BadDebtKinds.FirstOrDefault();
    }

    private void RefreshReductions()
    {
        var reduction = badDebtKind?.Code switch
        {
            VatEntryEventKinds.BadDebtPaid => VatEntryEventKinds.BadDebt,
            VatEntryEventKinds.DebtorPaid => VatEntryEventKinds.DebtorCorr,
            _ => null
        };
        BadDebtReductions = [.. Entries.Select(x => x.Item).Where(x => reduction is not null && x.EventKind == reduction)
            .Select(x => new Choice(x.Id, $"{VatRegisterText.Period(x.Period)} · {DocumentText.Amount(x.Amounts.Sum(a => a.Amount))}" +
                (x.PaymentDueDate is { } due ? $" · termin {DocumentText.Date(due, "")}" : "")))];
        Changed(nameof(BadDebtReductions));
        BadDebtRelated = BadDebtReductions.FirstOrDefault(x => x.Id == badDebtRelated?.Id) ?? BadDebtReductions.FirstOrDefault();
    }

    // „Przygotuj korektę”: propozycja wiersza złych długów (nic nie zapisuje); zapis — wspólne „Zapisz w ewidencji”.
    public Task ProposeBadDebt() => run(async () =>
    {
        if (badDebtKind?.Code is not { } kind) return;
        if (registerNames.Count == 0) await LoadRegisters();
        VatBadDebtRequest request;
        try
        {
            int? period = string.IsNullOrWhiteSpace(BadDebtPeriod) ? null
                : ParsePeriod(BadDebtPeriod) ?? throw new FormatException("Miesiąc: podaj jako RRRR-MM.");
            DateOnly? Date(string text, string label) => string.IsNullOrWhiteSpace(text) ? null
                : ParseDate(text) ?? throw new FormatException($"{label}: podaj jako dd.mm.rrrr.");
            var payment = BadDebtIsPayment;
            request = new VatBadDebtRequest(kind, period, payment ? null : Date(BadDebtDue, "Termin płatności"),
                payment ? Date(BadDebtPaid, "Data zapłaty") : null,
                string.IsNullOrWhiteSpace(BadDebtAmount) ? null : DocumentText.Decimal(BadDebtAmount, "Kwota brutto"),
                payment ? BadDebtRelated?.Id : null);
        }
        catch (Exception error) when (error is FormatException or ArgumentException) { report(error.Message); return; }
        proposal = await api.VatBadDebtPropose(companyId, documentId, request);
        badDebtMode = true;
        operationId = Guid.NewGuid();
        ProposalEntries.Clear();
        foreach (var entry in proposal.Entries) ProposalEntries.Add(new VatProposalEntryRow(entry, registerNames));
        ProposalLines.Clear();
        Warnings = string.Join(Environment.NewLine, proposal.Warnings);
        report(proposal.Entries.Length == 0 ? "Program nie proponuje korekty — szczegóły w uwagach."
            : (proposal.Blocking?.Length ?? 0) > 0 ? "Propozycja korekty ma zastrzeżenia (uwagi na pomarańczowo). Sprawdź, zanim zapiszesz."
            : "Propozycja korekty gotowa. Sprawdź i zapisz.");
        ChangedProposal();
    });

    // „Przelicz” — ponownie ta sama propozycja (zwykła albo korekta złych długów).
    public Task Recalculate() => badDebtMode ? ProposeBadDebt() : Propose();

    public static int? ParsePeriod(string? text)
    {
        var value = (text ?? "").Trim().Replace("-", "").Replace(".", "").Replace("/", "");
        return value.Length == 6 && int.TryParse(value, NumberStyles.None, CultureInfo.InvariantCulture, out var period) && period % 100 is >= 1 and <= 12 ? period : null;
    }

    public static DateOnly? ParseDate(string? text) =>
        DateOnly.TryParseExact((text ?? "").Trim(), ["dd.MM.yyyy", "yyyy-MM-dd", "d.M.yyyy"], Polish, DateTimeStyles.None, out var date) ? date : null;

    private VatEntryProposalRequest Request()
    {
        int? Period(string text, string label) => string.IsNullOrWhiteSpace(text) ? null
            : ParsePeriod(text) ?? throw new FormatException($"{label}: podaj miesiąc jako RRRR-MM.");
        var dates = new List<VatEntryLineDate>();
        foreach (var line in ProposalLines.Where(x => x.DateText != x.OriginalDateText))
            dates.Add(new(line.Ordinal, ParseDate(line.DateText) ?? throw new FormatException($"Pozycja {line.Ordinal}: data do ewidencji jako dd.mm.rrrr.")));
        decimal? bought = string.IsNullOrWhiteSpace(MarginValue) ? null : DocumentText.Decimal(MarginValue, "Wartość nabycia");
        return new(SaleRegister.Id, PurchaseRegister.Id, [.. dates], Period(SalePeriod, "Miesiąc sprzedaży"), Period(PurchasePeriod, "Miesiąc zakupu"),
            BuyerRateId: BuyerRate.Id, MarginPurchaseValue: bought, MarginRateId: MarginRate.Id, MarginNote: string.IsNullOrWhiteSpace(MarginNote) ? null : MarginNote.Trim());
    }

    // „Do ewidencji” / „Przelicz”: propozycja programu z bieżącymi wyborami (daty pozycji, rejestry, miesiące).
    public Task Propose() => run(async () =>
    {
        if (registerNames.Count == 0) await LoadRegisters();
        VatEntryProposalRequest request;
        try { request = Request(); }
        catch (Exception error) when (error is FormatException or ArgumentException) { report(error.Message); return; }
        var edited = ProposalLines.ToDictionary(x => x.Ordinal);
        proposal = await api.VatEntryPropose(companyId, documentId, request);
        calculated = request;
        badDebtMode = false;
        operationId = Guid.NewGuid();
        ProposalEntries.Clear();
        foreach (var entry in proposal.Entries) ProposalEntries.Add(new VatProposalEntryRow(entry, registerNames));
        ProposalLines.Clear();
        foreach (var line in proposal.Lines)
        {
            var previous = edited.GetValueOrDefault(line.Ordinal);
            ProposalLines.Add(new VatProposalLineRow(line, previous?.DateText, previous?.OriginalDateText));
        }
        Warnings = string.Join(Environment.NewLine, proposal.Warnings);
        report(proposal.Entries.Length == 0 ? "Program nie proponuje wierszy — szczegóły w uwagach." : $"Propozycja: {proposal.Entries.Length} wierszy ewidencji. Sprawdź i zapisz.");
        ChangedProposal();
    });

    public Task SaveProposal() => run(async () =>
    {
        if (proposal is not { Entries.Length: > 0 } current || !CanEdit) return;
        if (!badDebtMode && calculated is { } old)
        {
            VatEntryProposalRequest now;
            try { now = Request(); }
            catch (Exception error) when (error is FormatException or ArgumentException) { report(error.Message); return; }
            if (old with { LineDates = null } != now with { LineDates = null } || !(old.LineDates ?? []).SequenceEqual(now.LineDates ?? []))
            {
                report("Zmieniono dane propozycji. Użyj „Przelicz” przed zapisem.");
                return;
            }
        }
        if (await DocumentQuestions.Ask(x => api.VatEntrySave(companyId, documentId,
            new VatEntrySaveRequest(operationId, current.DocumentRowVersion, current.Entries, current.RegisterState, x)), Confirm) is not { } saved) { report(DocumentQuestions.Declined); return; }
        Apply(saved);
        report($"Zapisano w ewidencji: {current.Entries.Length} wierszy.");
        CancelProposal();
    });

    public void CancelProposal()
    {
        proposal = null;
        badDebtMode = false;
        ProposalEntries.Clear(); ProposalLines.Clear(); Warnings = "";
        ChangedProposal();
    }

    public Task ChangePeriod(VatEntryRow row) => run(async () =>
    {
        if (!CanEdit) return;
        if (ParsePeriod(row.PeriodText) is not { } period) { report("Podaj miesiąc jako RRRR-MM."); return; }
        var e = row.Item;
        if (await DocumentQuestions.Ask(x => api.VatEntryUpdate(companyId, e.Id, new VatEntryUpdateRequest(e.RowVersion, period, e.VatRegisterId, e.SaleDate, e.Amounts,
            e.Markers, e.ExportToJpk, e.ExclusionReason, e.Notes, Agreement: x)), Confirm) is not { } saved) { report(DocumentQuestions.Declined); return; }
        Apply(saved);
        report($"Wiersz przeniesiony do miesiąca {VatRegisterText.Period(period)}.");
    });

    public Task Withdraw(VatEntryRow row) => run(async () =>
    {
        if (!CanEdit) return;
        if (await DocumentQuestions.Ask(x => api.VatEntryWithdraw(companyId, row.Item.Id, row.Item.RowVersion, x), Confirm) is not { } saved) { report(DocumentQuestions.Declined); return; }
        Apply(saved);
        report("Wiersz wycofano z ewidencji. Dokument zostaje; zmiana jest w historii.");
    });

    public Task Review(VatCoverageRow row) => run(async () =>
    {
        if (!CanEdit) return;
        Apply(await api.VatCoverageReview(companyId, documentId, row.Item.Register, new VatCoverageRequest(DocumentText.Text(row.Note), row.Item.ReviewRowVersion)));
        report("Zapisano decyzję „rozpatrzono w całości”.");
    });

    public Task Unreview(VatCoverageRow row) => run(async () =>
    {
        if (!CanEdit || row.Item.ReviewRowVersion is not { } version) return;
        Apply(await api.VatCoverageUnreview(companyId, documentId, row.Item.Register, version));
        report("Wycofano decyzję „rozpatrzono w całości”.");
    });

    private void ChangedProposal()
    {
        Changed(nameof(HasProposal)); Changed(nameof(CanSaveProposal)); Changed(nameof(HasMargin)); Changed(nameof(HasBuyerRate));
    }

    private void Changed([CallerMemberName] string? name = null) => PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(name));
}

public sealed class VatEntryRow(VatRegisterEntryItem item) : EditorRow
{
    private string periodText = VatRegisterText.Period(item.Period);
    public VatRegisterEntryItem Item { get; } = item;
    public string Text { get; } = DocumentEditor.Describe(item);
    public string PeriodText { get => periodText; set => Set(ref periodText, value ?? ""); }
}

public sealed class VatCoverageRow(VatDocumentCoverage item) : EditorRow
{
    private string note = item.ReviewNote ?? "";
    public VatDocumentCoverage Item { get; } = item;
    public string Text { get; } = $"{VatRegisterText.Register(item.Register)}: {VatEntryText.Coverage(item.State)}";
    public bool IsReviewed => Item.State == VatCoverageStates.Reviewed;
    public bool CanReview => Item.State is VatCoverageStates.Partial or VatCoverageStates.Unknown or VatCoverageStates.Check or VatCoverageStates.None;
    public string Note { get => note; set => Set(ref note, value ?? ""); }
}

public sealed class VatProposalEntryRow(VatEntryDraft item, IReadOnlyDictionary<int, string> registers)
{
    public VatEntryDraft Item { get; } = item;
    public string Text { get; } =
        $"{(item.BuyerSide ? "Sprzedaż (VAT należny nabywcy)" : VatRegisterText.Register(item.Register))} · {(registers.TryGetValue(item.VatRegisterId, out var name) ? name : $"rejestr {item.VatRegisterId}")}" +
        (item.EventKind is { } kind && kind != VatEntryEventKinds.Regular ? $" · {VatEntryEventKinds.Label(kind)}" : "") +
        $" · miesiąc {VatRegisterText.Period(item.Period)}" + (item.SaleDate is { } date ? $" · data {DocumentText.Date(date, "")}" : "") +
        (item.Lines.Length > 0 ? $" · pozycje {string.Join(", ", item.Lines.Select(x => x.Ordinal))}" : "") +
        Environment.NewLine + (item.Amounts.Length == 0 ? "bez kwot — wpisz je po zapisie" : string.Join("   ", item.Amounts.Select(a => $"{VatEntryTable.Label(a.Field)}: {DocumentText.Amount(a.Amount)}"))) +
        (item.Markers.Length == 0 ? "" : Environment.NewLine + "Oznaczenia: " + string.Join(", ", item.Markers)) +
        (item.ExportToJpk ? "" : Environment.NewLine + "Nie trafi do JPK (" + VatEntryText.Exclusion(item.ExclusionReason) + ")") +
        (item.PaymentDueDate is { } due ? $"{Environment.NewLine}Termin płatności: {DocumentText.Date(due, "")}" : "") +
        (item.PaidDate is { } paid ? $"{Environment.NewLine}Data zapłaty: {DocumentText.Date(paid, "")}" : "") +
        (item.Notes is { Length: > 0 } notes ? Environment.NewLine + notes : "");
}

public sealed class VatProposalLineRow(VatEntryProposalLine line, string? edited, string? original = null) : EditorRow
{
    private string dateText = edited ?? DocumentText.Date(line.Date, "");
    public int Ordinal => line.Ordinal;
    public string OriginalDateText { get; } = original ?? DocumentText.Date(line.Date, "");
    public string Text { get; } = $"{line.Ordinal}. {line.Name ?? "(bez nazwy)"} · netto {DocumentText.Amount(line.NetAmount)}" +
        (line.LineSaleDate is { } own ? $" · data pozycji {DocumentText.Date(own, "")}" : " · bez daty pozycji") +
        (line.RegisteredIn.Length > 0 ? " · już ujęta: " + string.Join(", ", line.RegisteredIn.Select(VatRegisterText.Register)) : "");
    public string DateText { get => dateText; set => Set(ref dateText, value ?? ""); }
}

public static class VatEntryText
{
    public static string Coverage(string state) => state switch
    {
        VatCoverageStates.None => "poza ewidencją",
        VatCoverageStates.Partial => "ujęty częściowo",
        VatCoverageStates.Full => "ujęty w całości",
        VatCoverageStates.Unknown => "nie ustalono (wiersze z importu)",
        VatCoverageStates.Check => "do sprawdzenia (kwoty zmienione ręcznie)",
        VatCoverageStates.Reviewed => "rozpatrzono w całości",
        _ => "nie wymaga ewidencji"
    };

    public static string Exclusion(string? reason) => reason switch
    {
        "NoDeduction" => "brak prawa do odliczenia",
        "OutsideJpk" => "procedura poza JPK",
        "Manual" => "wyłączony ręcznie",
        "Archive" => "okres sprzed JPK_V7 — tylko do wglądu",
        _ => ""
    };
}
