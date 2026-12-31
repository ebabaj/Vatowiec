using System.Collections.ObjectModel;
using System.ComponentModel;
using System.Globalization;
using System.Runtime.CompilerServices;
using System.Text;
using Vatowiec.Desktop.Services;
using Vatowiec.SharedContracts;

namespace Vatowiec.Desktop.ViewModels;

public sealed record JpkVatFormChoice(string? Code)
{
    public override string ToString() => JpkVatForms.Label(Code);
}

// ADR-069 §6.2: wiersz tabeli współczynników z art. 90 — rok, wstępny, ostateczny, uwagi. Nowy rok ma pustą wersję.
public sealed class VatDeductionProportionRow : SettingsRow
{
    private string year = "", preliminary = "", final = "", notes = "";
    public VatDeductionProportionRow(VatDeductionProportionResponse? value)
    {
        if (value is null) return;
        year = value.Year.ToString(CultureInfo.InvariantCulture);
        preliminary = DocumentText.Format(value.PreliminaryPercent);
        final = DocumentText.Format(value.FinalPercent);
        notes = value.Notes ?? "";
        RowVersion = value.RowVersion;
        Saved();
    }
    public string? RowVersion { get; }
    public override bool IsNew => RowVersion is null;
    protected override string?[] Values() => [preliminary, final, notes];
    internal override bool IsSameAs(SettingsRow other) => other is VatDeductionProportionRow x && (x.Year, x.RowVersion) == (Year, RowVersion);
    public string Year { get => year; set => Set(ref year, value ?? ""); }
    public string Preliminary { get => preliminary; set => Set(ref preliminary, value ?? ""); }
    public string Final { get => final; set => Set(ref final, value ?? ""); }
    public string Notes { get => notes; set => Set(ref notes, value ?? ""); }
}

// ADR-081: wybór z listy kodów (forma opodatkowania, zaliczki, status VAT, obszar okresu) — kod do API, nazwa na ekranie.
public sealed record TaxCodeChoice(string? Code, string Label)
{
    public override string ToString() => Label;
}

// ADR-081 §2.1: wiersz „forma opodatkowania od miesiąca” — rok i miesiąc od, forma, zaliczki, status VAT, uwagi.
public sealed class TaxYearRow : SettingsRow
{
    public static readonly TaxCodeChoice[] Forms = [.. IncomeTaxForms.All.Select(x => new TaxCodeChoice(x, IncomeTaxForms.Label(x)))];
    public static readonly TaxCodeChoice[] Advances = [new(null, "(nie ustalono)"), .. AdvancePaymentModes.All.Select(x => new TaxCodeChoice(x, AdvancePaymentModes.Label(x)))];
    public static readonly TaxCodeChoice[] Statuses = [new(null, "(nie ustalono)"), .. VatStatuses.All.Select(x => new TaxCodeChoice(x, VatStatuses.Label(x)))];
    // ADR-085 §1: stawka podstawowa ryczałtu — dostają ją pozycje bez stawki w kategorii księgowej, po zatwierdzeniu przez użytkownika.
    // Stawki podają reguły podatkowe instalacji; czy stawka obowiązuje od tego miesiąca, sprawdza serwer.
    public TaxCodeChoice[] LumpSumRates { get; }
    private string year = "", fromMonth = "1", notes = "";
    private TaxCodeChoice form = Forms[0], advance = Advances[0], status = Statuses[0], lumpSumRate;
    public TaxYearRow(TaxYearSettingResponse? value, decimal[]? rates = null)
    {
        var all = (rates is { Length: > 0 } ? rates : RevenueRecordRules.Rates).Concat(value?.LumpSumRate is { } own ? [own] : []).Distinct().OrderDescending();
        LumpSumRates = [new(null, "(brak)"), .. all.Select(x => new TaxCodeChoice(x.ToString("0.##", CultureInfo.InvariantCulture), RevenueRecordRules.RateText(x)))];
        lumpSumRate = LumpSumRates[0];
        if (value is null) return;
        year = value.Year.ToString(CultureInfo.InvariantCulture);
        fromMonth = value.FromMonth.ToString(CultureInfo.InvariantCulture);
        form = Forms.FirstOrDefault(x => x.Code == value.IncomeTaxForm) ?? new TaxCodeChoice(value.IncomeTaxForm, value.IncomeTaxForm);
        advance = Advances.FirstOrDefault(x => x.Code == value.AdvancePayments) ?? Advances[0];
        status = Statuses.FirstOrDefault(x => x.Code == value.VatStatus) ?? Statuses[0];
        lumpSumRate = LumpSumRates.FirstOrDefault(x => x.Code is { } code && decimal.Parse(code, CultureInfo.InvariantCulture) == value.LumpSumRate) ?? LumpSumRates[0];
        notes = value.Notes ?? "";
        RowVersion = value.RowVersion;
        Saved();
    }
    public string? RowVersion { get; }
    public override bool IsNew => RowVersion is null;
    protected override string?[] Values() => [form.Code, advance.Code, status.Code, lumpSumRate.Code, notes];
    internal override bool IsSameAs(SettingsRow other) => other is TaxYearRow x && (x.Year, x.FromMonth, x.RowVersion) == (Year, FromMonth, RowVersion);
    public string Year { get => year; set => Set(ref year, value ?? ""); }
    public string FromMonth { get => fromMonth; set => Set(ref fromMonth, value ?? ""); }
    public TaxCodeChoice Form { get => form; set { if (value is not null) { Set(ref form, value); Notify(nameof(IsLumpSum)); } } }
    public bool IsLumpSum => form.Code == IncomeTaxForms.LumpSum;
    public TaxCodeChoice LumpSumRate { get => lumpSumRate; set { if (value is not null) Set(ref lumpSumRate, value); } }
    // Przy innej formie stawki się nie zapisuje.
    public decimal? LumpSumRateValue => IsLumpSum && lumpSumRate.Code is { } code ? decimal.Parse(code, CultureInfo.InvariantCulture) : null;
    public TaxCodeChoice Advance { get => advance; set { if (value is not null) Set(ref advance, value); } }
    public TaxCodeChoice Status { get => status; set { if (value is not null) Set(ref status, value); } }
    public string Notes { get => notes; set => Set(ref notes, value ?? ""); }
}

// ADR-081 §2.2: zamknięty miesiąc na liście (otwiera się przyciskiem przy wierszu).
public sealed record ClosedPeriodRow(string Area, int Period, string Text);
// ADR-067 §3.3: Ustawienia firmy → Podatki. Urzędy skarbowe (VAT, PIT/CIT) wybierane ze słownika MF po nazwie
// albo kodzie, rodzaj pliku JPK_VAT. Zmienia osoba z prawem „Parametry podatkowe firmy” albo administrator
// instalacji; historia zmian tylko w audycie (bez okresów obowiązywania).
// Stabilizacja 3 (przegląd §4.1): wydzielone z MainViewModel. Zależności jawne: wykonanie operacji (zajętość,
// błędy i komunikat — wspólne z oknem), komunikat, widoczność ekranu ustawień firmy i zajętość okna.
public sealed class CompanyTaxSettingsViewModel(Func<Func<Task>, Task> run, Action<string> report, Func<bool> isScreenOpen, Func<bool> isBusy)
    : INotifyPropertyChanged
{
    private const int TaxOfficeChoicesLimit = 60;
    public static readonly JpkVatFormChoice[] JpkVatFormChoices = [new(null), .. JpkVatForms.All.Select(x => new JpkVatFormChoice(x))];
    private IVatowiecApiClient? api;
    private Guid? companyId;
    private TaxOfficeResponse[] taxOffices = [];
    private CompanyTaxSettingsResponse? settings;
    private TaxOfficeResponse? vatTaxOffice, incomeTaxOffice;
    private JpkVatFormChoice jpkVatForm = JpkVatFormChoices[0];
    private string vatTaxOfficeSearch = "", incomeTaxOfficeSearch = "";
    private bool confirmInactiveTaxOffice;
    private bool jpkMergeEntryParts = true;
    private SettingsSnapshot? saved;

    public event PropertyChangedEventHandler? PropertyChanged;

    // ADR-110: niezapisane zmiany — urzędy i JPK osobno, bo mają własny zapis; wiersze zapisuje się pojedynczo.
    public bool IsOfficesDirty => saved?.IsDirty == true;
    public bool HasPeriodsToClose => !string.IsNullOrWhiteSpace(closeFrom);
    public bool IsDirty => IsOfficesDirty || TaxYears.Any(x => x.IsDirty) || VatDeductionProportions.Any(x => x.IsDirty) || closeFrom.Length + closeTo.Length + closeNotes.Length > 0;
    internal CompanyTaxSettingsResponse? Settings => settings;
    public void Discard()
    {
        if (settings is { } value) Accept(value);
        closeFrom = closeTo = closeNotes = "";
        Refresh();
    }

    // ADR-069 §7.6: łączenie zwykłych wierszy ewidencji jednego dokumentu w miesiącu w jeden wiersz pliku JPK.
    public bool JpkMergeEntryParts
    {
        get => jpkMergeEntryParts;
        set { jpkMergeEntryParts = value; Changed(); }
    }

    // ADR-069 §6.2: współczynniki z art. 90 — wpis ręczny, każdy rok zapisywany osobno (wersja wiersza, historia zmian).
    public ObservableCollection<VatDeductionProportionRow> VatDeductionProportions { get; } = [];

    // ADR-081 §2.1: forma opodatkowania w czasie (rok, miesiąc od) — wpis ręczny, program formy nie zgaduje.
    public ObservableCollection<TaxYearRow> TaxYears { get; } = [];
    // ADR-081 §2.2: zamknięte okresy VAT i PIT — decyzja użytkownika.
    public ObservableCollection<ClosedPeriodRow> ClosedPeriods { get; } = [];
    public static readonly TaxCodeChoice[] ClosedAreas = [.. ClosedPeriodAreas.All.Select(x => new TaxCodeChoice(x, ClosedPeriodAreas.Label(x)))];
    private TaxCodeChoice closeArea = ClosedAreas[0];
    private string closeFrom = "", closeTo = "", closeNotes = "";
    public TaxCodeChoice CloseArea { get => closeArea; set { if (value is not null) { closeArea = value; Changed(); } } }
    public string CloseFrom { get => closeFrom; set { closeFrom = value ?? ""; Changed(); } }
    public string CloseTo { get => closeTo; set { closeTo = value ?? ""; Changed(); } }
    public string CloseNotes { get => closeNotes; set { closeNotes = value ?? ""; Changed(); } }
    public bool HasClosedPeriods => ClosedPeriods.Count != 0;
    public bool HasSettings => isScreenOpen() && settings is not null;
    public bool CanEdit => HasSettings && !isBusy() && settings!.CanEdit;
    public bool ConfirmInactiveTaxOffice => confirmInactiveTaxOffice;
    // Z prawem do zmian dopisek nic nie wnosi.
    public bool ShowsPermission => settings is not { CanEdit: true };
    public string Permission => settings is null ? "Parametrów nie pobrano." : settings.CanEdit
        ? "Możesz zmienić urzędy i rodzaj pliku JPK tej firmy. Każda zmiana trafia do historii zmian."
        : "Zmiana wymaga prawa „Parametry podatkowe firmy” albo roli administratora instalacji.";

    public string VatTaxOfficeSearch
    {
        get => vatTaxOfficeSearch;
        set { vatTaxOfficeSearch = value ?? ""; Changed(); Changed(nameof(VatTaxOfficeChoices)); }
    }
    public string IncomeTaxOfficeSearch
    {
        get => incomeTaxOfficeSearch;
        set { incomeTaxOfficeSearch = value ?? ""; Changed(); Changed(nameof(IncomeTaxOfficeChoices)); }
    }
    public TaxOfficeResponse[] VatTaxOfficeChoices => TaxOfficeChoices(vatTaxOfficeSearch, vatTaxOffice);
    public TaxOfficeResponse[] IncomeTaxOfficeChoices => TaxOfficeChoices(incomeTaxOfficeSearch, incomeTaxOffice);
    public TaxOfficeResponse? VatTaxOffice
    {
        get => vatTaxOffice;
        set { if (value is not null) { vatTaxOffice = value; confirmInactiveTaxOffice = false; Changed(); Changed(nameof(ConfirmInactiveTaxOffice)); } }
    }
    public TaxOfficeResponse? IncomeTaxOffice
    {
        get => incomeTaxOffice;
        set { if (value is not null) { incomeTaxOffice = value; confirmInactiveTaxOffice = false; Changed(); Changed(nameof(ConfirmInactiveTaxOffice)); } }
    }
    public JpkVatFormChoice JpkVatForm
    {
        get => jpkVatForm;
        set { if (value is not null) { jpkVatForm = value; Changed(); } }
    }

    public void AddVatDeductionProportionYear()
    {
        if (!CanEdit) return;
        var next = VatDeductionProportions.Select(x => int.TryParse(x.Year, out var y) ? y : 0).DefaultIfEmpty(DateTime.Today.Year - 1).Max() + 1;
        VatDeductionProportions.Insert(0, new VatDeductionProportionRow(null) { Year = next.ToString(CultureInfo.InvariantCulture) });
        Changed(nameof(IsDirty));
    }

    public Task SaveVatDeductionProportion(VatDeductionProportionRow row)
    {
        if (!CanEdit) return Task.CompletedTask;
        return run(async () =>
        {
            if (!int.TryParse(row.Year.Trim(), NumberStyles.None, CultureInfo.InvariantCulture, out var year) || year is < 2000 or > 9999)
                throw new ArgumentException("Rok: wpisz rok, np. 2026.");
            var request = new VatDeductionProportionRequest(DocumentText.Decimal(row.Preliminary, "Współczynnik wstępny"),
                DocumentText.Decimal(row.Final, "Współczynnik ostateczny"), DocumentText.Text(row.Notes), row.RowVersion);
            Accept(await api!.SaveVatDeductionProportion(companyId!.Value, year, request), savedProportion: row);
            report($"Zapisano współczynnik z art. 90 na rok {year}.");
        });
    }

    public void AddTaxYear()
    {
        if (!CanEdit) return;
        TaxYears.Insert(0, new TaxYearRow(null, settings?.LumpSumRates) { Year = DateTime.Today.Year.ToString(CultureInfo.InvariantCulture) });
        Changed(nameof(IsDirty));
    }

    public Task SaveTaxYear(TaxYearRow row)
    {
        if (!CanEdit) return Task.CompletedTask;
        return run(async () =>
        {
            var (year, month) = YearMonth(row);
            var request = new TaxYearSettingRequest(row.Form.Code, row.Advance.Code, row.Status.Code, DocumentText.Text(row.Notes), row.RowVersion, row.LumpSumRateValue);
            Accept(await api!.SaveTaxYear(companyId!.Value, year, month, request), savedYear: row);
            report($"Zapisano formę opodatkowania od {month:00}.{year}.");
        });
    }

    public Task DeleteTaxYear(TaxYearRow row)
    {
        if (!CanEdit) return Task.CompletedTask;
        if (row.IsNew) { TaxYears.Remove(row); Changed(nameof(IsDirty)); return Task.CompletedTask; }
        return run(async () =>
        {
            var (year, month) = YearMonth(row);
            Accept(await api!.DeleteTaxYear(companyId!.Value, year, month, row.RowVersion!), savedYear: row);
            report($"Usunięto wpis formy opodatkowania od {month:00}.{year}.");
        });
    }

    private static (int Year, int Month) YearMonth(TaxYearRow row)
    {
        if (!int.TryParse(row.Year.Trim(), NumberStyles.None, CultureInfo.InvariantCulture, out var year) || year is < 2000 or > 9999)
            throw new ArgumentException("Rok: wpisz rok, np. 2026.");
        if (!int.TryParse(row.FromMonth.Trim(), NumberStyles.None, CultureInfo.InvariantCulture, out var month) || month is < 1 or > 12)
            throw new ArgumentException("Od miesiąca: wpisz 1–12.");
        return (year, month);
    }

    // Miesiąc „MM.RRRR” albo „RRRR-MM” → RRRRMM; puste „do” = ten sam miesiąc co „od”.
    public static int? ParseMonth(string? text)
    {
        var value = (text ?? "").Trim();
        var parts = value.Split('.', '-', '/');
        if (parts.Length != 2) return null;
        var (m, y) = parts[0].Length == 4 ? (parts[1], parts[0]) : (parts[0], parts[1]);
        if (!int.TryParse(m, NumberStyles.None, CultureInfo.InvariantCulture, out var month) || !int.TryParse(y, NumberStyles.None, CultureInfo.InvariantCulture, out var year))
            return null;
        var period = year * 100 + month;
        return ClosedPeriodAreas.IsPeriod(period) ? period : null;
    }

    public static int[] MonthRange(int from, int to)
    {
        var result = new List<int>();
        for (var p = from; p <= to && result.Count <= 120; p = p % 100 == 12 ? (p / 100 + 1) * 100 + 1 : p + 1) result.Add(p);
        return [.. result];
    }

    public Task ClosePeriods()
    {
        if (!CanEdit) return Task.CompletedTask;
        return run(async () =>
        {
            var from = ParseMonth(closeFrom) ?? throw new ArgumentException("Od miesiąca: wpisz miesiąc, np. 01.2026.");
            var to = string.IsNullOrWhiteSpace(closeTo) ? from : ParseMonth(closeTo) ?? throw new ArgumentException("Do miesiąca: wpisz miesiąc, np. 12.2026.");
            if (to < from) throw new ArgumentException("Miesiąc „do” jest wcześniejszy niż „od”.");
            var months = MonthRange(from, to);
            if (months.Length > 120) throw new ArgumentException("Najwyżej 120 miesięcy naraz.");
            Accept(await api!.ClosePeriods(companyId!.Value, new ClosedPeriodsRequest(closeArea.Code!, months, DocumentText.Text(closeNotes))));
            closeFrom = closeTo = closeNotes = "";
            report($"Zamknięto okres {ClosedPeriodAreas.Month(from)}" + (to == from ? "" : $"–{ClosedPeriodAreas.Month(to)}") + $" ({closeArea.Label}).");
        });
    }

    public Task OpenPeriod(ClosedPeriodRow row)
    {
        if (!CanEdit) return Task.CompletedTask;
        return run(async () =>
        {
            Accept(await api!.OpenPeriod(companyId!.Value, row.Area, row.Period));
            report($"Otwarto okres {ClosedPeriodAreas.Month(row.Period)} ({ClosedPeriodAreas.Label(row.Area)}).");
        });
    }
    private TaxOfficeResponse[] TaxOfficeChoices(string search, TaxOfficeResponse? selected) => TaxOfficeChoices(taxOffices, search, selected, TaxOfficeChoicesLimit);

    // Wspólna lista wyboru urzędu (parametry firmy i kontakt „Właściciel”, ADR-084).
    internal static TaxOfficeResponse[] TaxOfficeChoices(TaxOfficeResponse[] offices, string search, TaxOfficeResponse? selected, int limit)
    {
        var key = TaxOfficeSearchKey(search);
        var found = offices.Where(x => (x.IsActive || x.Code == selected?.Code)
                && (key.Length == 0 || x.Code.StartsWith(search.Trim(), StringComparison.Ordinal) || TaxOfficeSearchKey(x.Name).Contains(key, StringComparison.Ordinal)))
            .Take(limit);
        // Wybrana pozycja zawsze na liście, żeby ComboBox jej nie zgubił przy zawężaniu wyszukiwania.
        return [TaxOfficeResponse.None, .. selected is { Code.Length: > 0 } s ? [s] : Array.Empty<TaxOfficeResponse>(),
            .. found.Where(x => x.Code != selected?.Code)];
    }

    // Wyszukiwanie bez polskich znaków i wielkości liter („podgorze” znajduje „KRAKÓW-PODGÓRZE”).
    public static string TaxOfficeSearchKey(string? text)
    {
        if (string.IsNullOrWhiteSpace(text)) return "";
        var decomposed = text.Trim().Replace('ł', 'l').Replace('Ł', 'L').Normalize(NormalizationForm.FormD);
        var result = new StringBuilder(decomposed.Length);
        foreach (var c in decomposed)
            if (CharUnicodeInfo.GetUnicodeCategory(c) != UnicodeCategory.NonSpacingMark) result.Append(char.ToUpperInvariant(c));
        return result.ToString();
    }

    /// <summary>Odczyt parametrów wybranej firmy (wywołuje okno przy otwarciu ustawień firmy, wewnątrz swojej operacji).</summary>
    public async Task Read(IVatowiecApiClient client, Guid company)
    {
        api = client; companyId = company;
        settings = null; saved?.Forget(); confirmInactiveTaxOffice = false;
        try
        {
            if (taxOffices.Length == 0) taxOffices = await client.TaxOffices();
            Accept(await client.TaxSettings(company));
        }
        catch (NotSupportedException) { }
        catch (ApiException ex) when (ex.StatusCode == 403) { settings = null; }
    }

    private void Accept(CompanyTaxSettingsResponse value, TaxYearRow? savedYear = null, VatDeductionProportionRow? savedProportion = null)
    {
        if (companyId is null || value.CompanyId != companyId) throw new ApiException(502, "API zwróciło parametry innej firmy. Odmowa wyświetlenia.");
        settings = value; confirmInactiveTaxOffice = false;
        TaxOfficeResponse Office(string? code, string? name) => code is null ? TaxOfficeResponse.None
            : taxOffices.FirstOrDefault(x => x.Code == code) ?? new TaxOfficeResponse(code, name ?? "(spoza słownika)", false);
        vatTaxOffice = Office(value.VatTaxOfficeCode, value.VatTaxOfficeName);
        incomeTaxOffice = Office(value.IncomeTaxOfficeCode, value.IncomeTaxOfficeName);
        jpkVatForm = JpkVatFormChoices.FirstOrDefault(x => x.Code == value.JpkVatForm) ?? JpkVatFormChoices[0];
        jpkMergeEntryParts = value.JpkMergeEntryParts;
        SettingsRow.Replace(VatDeductionProportions, value.Proportions.Select(x => new VatDeductionProportionRow(x)), savedProportion, () => Changed(nameof(IsDirty)));
        SettingsRow.Replace(TaxYears, value.TaxYears.OrderByDescending(x => x.Period).Select(x => new TaxYearRow(x, value.LumpSumRates)), savedYear, () => Changed(nameof(IsDirty)));
        ClosedPeriods.Clear();
        foreach (var row in value.ClosedPeriods.OrderBy(x => x.Area).ThenByDescending(x => x.Period))
            ClosedPeriods.Add(new ClosedPeriodRow(row.Area, row.Period, $"{ClosedPeriodAreas.Month(row.Period)} — {ClosedPeriodAreas.Label(row.Area)} — zamknął(a) {row.ActorName}"
                + (row.Notes is null ? "" : $" — {row.Notes}")));
        vatTaxOfficeSearch = incomeTaxOfficeSearch = "";
        (saved ??= new(() => [vatTaxOffice?.Code, incomeTaxOffice?.Code, jpkVatForm.Code, jpkMergeEntryParts.ToString()])).Accept();
    }

    public Task Save() => Save(false);
    public Task Confirm() => Save(true);

    private Task Save(bool acceptWarning)
    {
        if (!CanEdit) return Task.CompletedTask;
        return run(async () =>
        {
            var request = new CompanyTaxSettingsRequest(Blank(vatTaxOffice?.Code), Blank(incomeTaxOffice?.Code), jpkVatForm.Code,
                settings!.RowVersion, acceptWarning, jpkMergeEntryParts);
            try
            {
                Accept(await api!.SaveTaxSettings(companyId!.Value, request));
                report("Zapisano parametry podatkowe firmy.");
            }
            catch (ApiException ex) when (ex.Code == "tax_office_inactive")
            {
                confirmInactiveTaxOffice = true;
                report(ex.Message);
            }
        });
        static string? Blank(string? value) => string.IsNullOrWhiteSpace(value) ? null : value;
    }

    public void CancelInactiveTaxOffice() { confirmInactiveTaxOffice = false; Refresh(); }

    /// <summary>Czyści parametry przy zamknięciu ustawień, zmianie firmy albo końcu sesji (słownik urzędów zostaje).</summary>
    public void Reset()
    {
        api = null; companyId = null;
        settings = null; saved?.Forget(); confirmInactiveTaxOffice = false; vatTaxOfficeSearch = incomeTaxOfficeSearch = "";
        jpkMergeEntryParts = true; VatDeductionProportions.Clear(); TaxYears.Clear(); ClosedPeriods.Clear(); closeFrom = closeTo = closeNotes = "";
    }

    /// <summary>Odświeża wszystkie wiązania (okno woła przy każdej zmianie swojego stanu — zajętość, ekran).</summary>
    public void Refresh() => Changed(string.Empty);

    private void Changed([CallerMemberName] string? name = null) => PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(name));
}
