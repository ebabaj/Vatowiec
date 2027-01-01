using System.Globalization;
using Vatowiec.Desktop.Services;
using Vatowiec.SharedContracts;

namespace Vatowiec.Desktop.ViewModels;

// ADR-085 §5: DOKUMENTY → Ryczałt. Rok i właściciel nad tabelą; okresy roku z obliczeniem krok po kroku, a w osobnych widokach
// obliczenie według stawek (ostatni okres roku — zestawienie do PIT-28), najem prywatny, korekty i odliczenia, wpłaty i zapisane
// wersje. Liczy serwer; ekran niczego nie zakłada.
public sealed class LumpSumViewModel : TaxYearViewModel
{
    public const string Rates = "Rates";
    public const string Rents = "Rents";

    public static readonly TaxCodeChoice[] AdjustmentKinds = [.. LumpSumAdjustmentKinds.All.Select(x => new TaxCodeChoice(x, LumpSumAdjustmentKinds.Label(x)))];
    // Sposób liczenia okresów (ADR-086 §6); pierwszy — domyślny.
    public static readonly TaxCodeChoice[] Methods = [.. LumpSumMethods.All.Select(x => new TaxCodeChoice(x == LumpSumMethods.YearToDate ? null : x, LumpSumMethods.Label(x)))];
    public static readonly TaxCodeChoice[] Modes = [new(null, "Jak w ustawieniach firmy albo właściciela"),
        .. new[] { AdvancePaymentModes.Monthly, AdvancePaymentModes.Quarterly }.Select(x => new TaxCodeChoice(x, AdvancePaymentModes.Label(x)))];

    // Odczytane rozliczenia: jednego właściciela albo wszystkich (§5.1); data — tego, którego dotyczą operacje i panel pod tabelą.
    private LumpSumYearResponse[] loaded = [];
    private LumpSumYearResponse? data => Of(contactId) ?? loaded.FirstOrDefault();
    private LumpSumYearResponse? Of(int? contact) => loaded.FirstOrDefault(x => x.ContactId == contact);
    private bool choosing, newRelated, newJoint;
    private TaxCodeChoice newKind = AdjustmentKinds[0], newMode = Modes[0], newMethod = Methods[0];
    private TaxCodeChoice? newRate;
    private int? ratesPeriod;
    private bool ratesAnnual; // zestawienie roczne osobno od okresów liczonych każdy z osobna

    public LumpSumViewModel(IVatowiecApiClient api, Guid companyId, bool canEdit, Func<Func<Task>, Task> run, Action<string> report,
        Func<string, TableSort[]>? sort = null, Func<string, TableFilter[]>? filters = null, int? year = null, int? contactId = null, DateOnly? today = null, bool everyone = false, bool company = false)
        : base(api, companyId, canEdit, run, report, sort, filters, TaxRuleBook.BuiltIn.Years(IncomeTaxForms.LumpSum), year, contactId, today) => (this.everyone, this.company) = (everyone, company);

    protected override bool OffersEveryone => true;
    public const string EveryoneTable = "LumpSumEveryone";
    public const string CompanyTable = "LumpSumCompany";
    protected override Task<CompanyTaxYearResponse> ReadCompany() => api.LumpSumCompany(companyId, year);

    private static string RateCode(decimal rate) => rate.ToString("0.##", CultureInfo.InvariantCulture);
    private static string? RateText(decimal? rate) => rate is { } x ? RevenueRecordRules.RateText(x) : null;

    // Stawki z ewidencją w regułach roku; ta sama lista, dopóki reguły się nie zmienią (ComboBox porównuje pozycje).
    public TaxCodeChoice[] RateChoices { get; private set; } = [];

    // --- Widok ---

    protected override void ResetChoice(bool keep)
    {
        choosing = false; choosingFor = null; ratesPeriod = null;
        if (view == Rates) view = Periods;
    }

    public string ViewTitle => view switch
    {
        Rates => ratesPeriod is { } x ? (IsSeparate && !ratesAnnual ? $"Obliczenie według stawek — {PeriodName(x, data?.Mode)}" : x % 100 == 12 ? $"Zestawienie roczne {x / 100} — obliczenie według stawek do PIT-28" : $"Obliczenie według stawek — 01–{ClosedPeriodAreas.Month(x)}") : "",
        Rents => "Najem prywatny",
        Adjustments => "Korekty i odliczenia",
        OwnData => "Własne dane do reguł podatkowych",
        Payments => "Wpłaty ryczałtu",
        History => historyPeriod is { } x ? $"Zapisane wersje rozliczenia za {ClosedPeriodAreas.Month(x)}" : "Zapisane wersje",
        _ => ""
    };
    public override string TableId => IsCompany ? CompanyTable : IsEveryone ? EveryoneTable : TableOf(view);
    public static string TableOf(string view) => view switch
    {
        Rates => "LumpSumRates",
        Rents => "LumpSumRents",
        Adjustments => "LumpSumAdjustments",
        Payments => "LumpSumPayments",
        History => "LumpSumHistory",
        OwnData => "LumpSumOwn",
        _ => "LumpSumPeriods"
    };
    public static readonly string[] Tables = [.. new[] { Periods, Rates, Rents, Adjustments, Payments, History, OwnData }.Select(TableOf), EveryoneTable, CompanyTable];

    public override bool CanEditView => canEdit && view is Rents or Adjustments or Payments or OwnData && data?.ContactId is not null;
    public bool CanChoose => canEdit && IsPeriods && HasTaxpayer && data?.ContactId is not null;
    public bool CanPrint => HasYearSummary && string.IsNullOrEmpty(data?.Problem);
    public string TermsText => data?.Mode is { } mode && HasTaxpayer ? (IsEveryone ? OwnerName + ": " : "") + $"Wpłaty: {AdvancePaymentModes.Label(mode).ToLowerInvariant()}" + (JointRent ? " · najem całego małżeństwa" : "")
        + (IsSeparate ? " · każdy okres osobno" + (data.Method == LumpSumMethods.Separate ? ", bez przenoszenia odliczeń od przychodu" : "") : "") : "";
    private bool IsSeparate => data?.Method is not (null or LumpSumMethods.YearToDate);
    public string TermsHint => data?.RulesSource is { } source ? $"Reguły {data.RulesVersion}: {source}" : "";
    // W widoku wszystkich — przy każdej przyczynie, kogo dotyczy (a gdy dotyczy wszystkich, bez wyliczania). Osoby bez wierszy nie da się zaznaczyć,
    // więc program mówi, gdzie uzupełnić jej dane.
    public string Problem
    {
        get
        {
            if (IsCompany) return CompanyProblem;
            if (!IsEveryone) return data?.Problem ?? "";
            var problems = loaded.Where(x => !string.IsNullOrEmpty(x.Problem)).GroupBy(x => x.Problem!).ToArray();
            IEnumerable<string> lines = problems.Select(g => g.Count() == loaded.Length || g.All(x => NameOf(x.ContactId) is { Length: > 0 } name && g.Key.Contains(name, StringComparison.Ordinal))
                ? g.Key : string.Join(", ", g.Select(x => NameOf(x.ContactId))) + ": " + g.Key);
            return string.Join("\n", problems.Any(g => g.Count() < loaded.Length) ? lines.Append("Najem prywatny i ustawienia roku takiej osoby wpiszesz po wybraniu jej z listy „Właściciel”.") : lines);
        }
    }
    private bool JointRent => data?.Choice?.Value.JointRent == true;

    protected override string CountName => view switch { Rates => "Stawki", Rents => "Wpływy z najmu", Adjustments => "Korekty", Payments => "Wpłaty", History => "Wersje", OwnData => "Wartości", _ => "Okresy" };

    public string ListStatus => data is null || Problem.Length > 0 && IsPeriods ? "" : view switch
    {
        Rents => RentStatus(),
        _ when all.Length > 0 => "",
        Rates => "Brak przychodów w tym okresie.",
        OwnData => $"Reguły na {year} r. nie wymagają własnych danych.",
        Adjustments => $"Brak korekt i odliczeń w {year} r.",
        Payments => $"Brak wpisanych wpłat ryczałtu za {year} r.",
        History => "Tego okresu jeszcze nie zapisano.",
        _ => $"Nie ma jeszcze okresów do rozliczenia w {year} r."
    };

    // Próg najmu prywatnego: ile otrzymano i ile zostało do wyższej stawki.
    private string RentStatus()
    {
        var sum = (data?.Rents ?? []).Sum(x => x.Value.Amount ?? 0);
        decimal? Value(string name) => rules.LastOrDefault()?.Constant(name);
        if (Value(JointRent ? TaxRuleNames.JointRentThreshold : TaxRuleNames.RentThreshold) is not { } threshold || Value(TaxRuleNames.RentRate) is not { } rate
            || Value(TaxRuleNames.RentHighRate) is not { } high || Value(TaxRuleNames.RentRelatedHighRate) is not { } related)
            return all.Length == 0 ? $"Brak wpływów z najmu prywatnego w {year} r." : $"Najem prywatny {year}: otrzymano {Zloty(sum)}.";
        // Parametry reguł są ułamkami (8,5% = 0,085).
        return $"Najem prywatny {year}: otrzymano {Zloty(sum)}. Do {Zloty(threshold)} stawka {RateText(rate * 100)}, od nadwyżki {RateText(high * 100)}"
            + (related != high ? $" ({RateText(related * 100)} od podmiotu powiązanego)" : "")
            + (sum > threshold ? $" — próg przekroczono o {Zloty(sum - threshold)}." : $" — do progu zostało {Zloty(threshold - sum)}.");
    }

    protected override async Task ReadYear()
    {
        if (IsCompany && await ReadCompanyYear()) return;
        var all = IsEveryone;
        LumpSumYearResponse[] responses = all ? await api.LumpSumEveryone(companyId, year) : [await api.LumpSumYear(companyId, year, contactId)];
        // Wybór zmienił się w trakcie odczytu (inny właściciel, wejście w widok albo powrót) — odczyt powtarza się dla nowego.
        if (IsOutdated || all != IsEveryone || IsCompany || responses.Length == 0) return;
        var response = responses.FirstOrDefault(x => x.ContactId == contactId) ?? responses[0];
        var saved = view == History && historyPeriod is { } period && response.ContactId is { } id ? await api.LumpSumHistory(companyId, id, period) : [];
        if (IsOutdated || all != IsEveryone || IsCompany) return;
        loaded = responses;
        AcceptRules([.. responses.SelectMany(x => x.Rules)], [.. responses.SelectMany(x => x.Years)], [.. responses.SelectMany(x => x.Own)]);
        TaxCodeChoice[] rates = [.. rules.SelectMany(x => x.Rates).Where(x => x.Evidence).Select(x => x.Rate).Distinct().OrderDescending().Select(x => new TaxCodeChoice(RateCode(x), RevenueRecordRules.RateText(x)))];
        if (!rates.SequenceEqual(RateChoices)) RateChoices = rates;
        Accept(response.Owners, response.ContactId, view switch
        {
            Rates => [.. (RatesOf(response)?.Rows ?? []).Select(RateRow)],
            Rents => [.. response.Rents.Select(RentRow)],
            Adjustments => [.. response.Adjustments.Select(AdjustmentRow)],
            Payments => [.. response.Payments.Select(PaymentRow)],
            History => [.. saved.Select(HistoryRow)],
            OwnData => OwnRows(),
            _ => [.. responses.SelectMany(x => x.Periods.Select(period => PeriodRow(x, period, all)))]
        });
    }

    private LumpSumPeriod? RatesOf(LumpSumYearResponse? response) =>
        ratesAnnual && response?.Annual is { } annual ? annual : response?.Periods.FirstOrDefault(x => x.Values.Period == ratesPeriod)?.Values;

    protected override bool IsSaved(IncomeTaxTableRow period) => period.Item is LumpSumPeriodRow { Saved: not null };

    private static IncomeTaxPaymentItem[] PaymentsOf(LumpSumYearResponse? taxpayer, int period) => PaymentsOf(taxpayer?.Payments ?? [], period, taxpayer?.Mode);

    // Obok siebie stoją osoby wpłacające miesięcznie i kwartalnie, dlatego w widoku wszystkich kwartał ma nazwę i kolejność po swoich miesiącach.
    private IncomeTaxTableRow PeriodRow(LumpSumYearResponse taxpayer, LumpSumPeriodRow item, bool everyone)
    {
        var period = item.Values.Period;
        var quarter = taxpayer.Mode == AdvancePaymentModes.Quarterly;
        var payment = PaymentCells(taxpayer.ContactId, period, PaymentsOf(taxpayer, period));
        return new(Periods, item, column => column switch
        {
            "Period" when everyone => new PeriodCell(period * 10 + (quarter ? 1 : 0), PeriodName(period, taxpayer.Mode)),
            "Taxpayer" => taxpayer.Owners.FirstOrDefault(x => x.ContactId == taxpayer.ContactId)?.Name,
            "Share" => item.PeriodRevenue?.Shares is { Length: > 0 } shares ? string.Join(", ", shares.Select(x => OwnerTaxRules.ShareText(x.Numerator, x.Denominator))) : null,
            "Mode" => taxpayer.Mode is { } mode ? AdvancePaymentModes.Label(mode) : null,
            "Method" => LumpSumMethods.Label(taxpayer.Method),
            "PeriodRevenue" => item.PeriodRevenue?.Business,
            "PeriodRent" => item.PeriodRevenue?.Rent,
            "Paid" or "PaidOn" or "PaymentNotes" => payment(column),
            "Remaining" => item.Values.Remaining,
            "State" => StateText(item.Saved is not null, item.ChangedAfterSave, item.Values.Blocking.Length > 0),
            "IsClosed" => item.IsClosed,
            "Version" => item.Saved?.Version,
            "SavedAt" => item.Saved?.SavedAtUtc,
            _ => Amount(item.Values, column)
        })
        { ContactId = taxpayer.ContactId };
    }

    // „Razem” w arkuszu: tylko przychody samego okresu. Kwot od początku roku, ryczałtu i wpłat się nie sumuje. Każda osoba ma wyłącznie własne okresy
    // rozliczenia (miesiące albo kwartały), więc nic nie liczy się drugi raz.
    public static (IReadOnlyDictionary<string, decimal>? Totals, string Label) SheetTotals(TableColumn[] columns, object[] rows)
    {
        var shown = columns.Where(x => x.Id is "PeriodRevenue" or "PeriodRent").ToArray();
        return shown.Length == 0 ? (null, "") : (TableSheets.Sum(shown, rows), "Razem (przychody okresów)");
    }

    private static object? Amount(LumpSumPeriod x, string column) => column switch
    {
        "Period" => ClosedPeriodAreas.Month(x.Period),
        "BusinessRevenue" => x.BusinessRevenue,
        "RentRevenue" => x.RentRevenue,
        "LossDeduction" => x.LossDeduction,
        "SocialDeduction" => x.SocialDeduction,
        "HealthDeduction" => x.HealthDeduction,
        "OtherDeduction" => x.OtherDeduction,
        "UnpaidIncrease" => x.UnpaidIncrease,
        "UnpaidDecrease" => x.UnpaidDecrease,
        "TaxBase" => x.TaxBase,
        "TaxDeduction" => x.TaxDeduction,
        "Tax" => x.Tax,
        "DueEarlier" => x.DueEarlier,
        "Due" => x.Due,
        "PaidEarlier" => x.PaidEarlier,
        "ToPay" => x.ToPay,
        "DueDate" => x.DueDate,
        _ => null
    };

    private static IncomeTaxTableRow RateRow(LumpSumRow x) => new(Rates, x, column => column switch
    {
        "Source" => LumpSumSources.Label(x.Source),
        "Rate" => RateText(x.Rate),
        "Revenue" => x.Revenue,
        "Percent" => x.Percent,
        "Loss" => x.Loss,
        "Social" => x.Social,
        "Other" => x.Other,
        "Health" => x.Health,
        "Unpaid" => x.Unpaid,
        "TaxBase" => x.TaxBase,
        "Tax" => x.Tax,
        _ => null
    });

    private static IncomeTaxTableRow RentRow(PrivateRentItem x) => new(Rents, x, column => column switch
    {
        "ReceivedOn" => x.Value.ReceivedOn,
        "Amount" => x.Value.Amount,
        "Description" => x.Value.Description,
        "RelatedParty" => x.Value.RelatedParty,
        "Notes" => x.Value.Notes,
        _ => null
    }, x.RowVersion);

    private static IncomeTaxTableRow AdjustmentRow(LumpSumAdjustmentItem x) => new(Adjustments, x, column => column switch
    {
        "Period" => ClosedPeriodAreas.Month(x.Value.Period),
        "Kind" => LumpSumAdjustmentKinds.Label(x.Value.Kind),
        "Rate" => RateText(x.Value.Rate),
        "Amount" => x.Value.Amount,
        "Description" => x.Value.Description,
        "DocumentNumber" => x.DocumentNumber ?? (x.Value.DocumentId is { } id ? $"dokument {id}" : null),
        "Notes" => x.Value.Notes,
        _ => null
    }, x.RowVersion);

    private static IncomeTaxTableRow PaymentRow(IncomeTaxPaymentItem x) => new(Payments, x, column => column switch
    {
        "Period" => ClosedPeriodAreas.Month(x.Value.Period),
        "PaidOn" => x.Value.PaidOn,
        "Amount" => x.Value.Amount,
        "Notes" => x.Value.Notes,
        _ => null
    }, x.RowVersion);

    private static IncomeTaxTableRow HistoryRow(LumpSumSaved x) => new(History, x, column => column switch
    {
        "Version" => x.Version,
        "SavedAt" => x.SavedAtUtc,
        "ActorName" => x.ActorName,
        "Mode" => AdvancePaymentModes.Label(x.Mode),
        "Method" => LumpSumMethods.Label(x.Method),
        "RulesVersion" => x.RulesVersion,
        _ => Amount(x.Values, column)
    });

    // --- Obliczenie okresu krok po kroku ---

    private LumpSumPeriodRow? Row => IsPeriods ? current?.Item as LumpSumPeriodRow : null;
    protected override int? CurrentPeriod => Row?.Values.Period;
    private LumpSumPeriod? Shown => Row?.Values ?? (view == History ? (current?.Item as LumpSumSaved)?.Values : null)
        ?? (view == Rates ? RatesOf(data) : null);
    public bool HasDetails => (Shown is not null || SelectedCompanyRow is not null) && !IsAdding && !choosing;
    public bool ShowsPanel => HasDetails || IsAdding || IsChoosing;
    public bool HasPeriod => Row is not null;
    // Ewidencja, z której wynika wiersz: okres rozliczenia — od początku roku, w widoku firmy — sam okres.
    public (int From, int To)? RecordsRange => IsCompany ? CompanyRange : Row?.Values.Period is { } period ? (period / 100 * 100 + 1, period) : null;
    public string DetailsTitle => Shown is { } x
        ? $"Obliczenie za {PeriodName(x.Period, data?.Mode)}{Whom(contactId)}" + (view == History ? $" — wersja {((LumpSumSaved)current!.Item).Version}" : ShownSeparate ? " — kwoty tego okresu" : " — kwoty od początku roku") : CompanyTitle;
    private bool ShownSeparate => view == History ? ((current?.Item as LumpSumSaved)?.Method ?? LumpSumMethods.YearToDate) != LumpSumMethods.YearToDate : IsSeparate && !(view == Rates && ratesAnnual);
    public IncomeTaxStep[] Steps => Shown is { } x ? StepsOf(x, ShownSeparate) : CompanySteps("Ryczałt należny");
    public string BlockingText => Shown is { } x && view != History ? string.Join("\n", x.Blocking) : CompanyBlocking;
    public string InfoText => Shown is { } x && view != History ? string.Join("\n", x.Info) : CompanyInfo;
    public string SavedText => Row is not { } x ? "" : x.Saved is { } saved
        ? $"Zapisano wersję {saved.Version}: {Zloty(saved.Values.ToPay)} do wpłaty, {saved.SavedAtUtc.ToLocalTime():dd.MM.yyyy HH:mm}, {saved.ActorName}."
            + (x.ChangedAfterSave ? $" Od tego czasu dane się zmieniły — teraz wychodzi {Zloty(x.Values.ToPay)}. Zapisana wersja zostaje bez zmian." : "")
        : "Rozliczenia tego okresu jeszcze nie zapisano.";

    public static IncomeTaxStep[] StepsOf(LumpSumPeriod x, bool separate = false)
    {
        var steps = new List<IncomeTaxStep>();
        void Optional(string label, decimal value, string sign = "")
        {
            if (value != 0) steps.Add(new(label, sign + Zloty(value)));
        }
        steps.Add(new("Przychody z działalności (udział właściciela)", Zloty(x.BusinessRevenue)));
        Optional("Najem prywatny", x.RentRevenue);
        if (x.Steps is { Length: > 0 }) steps.AddRange(RuleSteps(x.Steps, TaxRulePlaces.Base));
        else
        {
            Optional("Strata z lat ubiegłych", x.LossDeduction, "− ");
            Optional("Składki społeczne", x.SocialDeduction, "− ");
            Optional("Inne odliczenia", x.OtherDeduction, "− ");
            Optional("Składka zdrowotna", x.HealthDeduction, "− ");
        }
        Optional("Niezapłacone zobowiązania (zwiększenie)", x.UnpaidIncrease);
        Optional("Nieotrzymane należności (zmniejszenie)", x.UnpaidDecrease, "− ");
        foreach (var row in x.Rows)
            steps.Add(new($"{RateText(row.Rate)} od {Zloty(row.TaxBase)}" + (row.Source == LumpSumSources.Rent ? " (najem prywatny)" : ""), Zloty(row.Tax)));
        steps.AddRange(RuleSteps(x.Steps, TaxRulePlaces.Tax).Select(s => s with { Label = "Od ryczałtu: " + s.Label }));
        steps.Add(new(separate ? "Ryczałt za okres (pełne złote)" : "Ryczałt od początku roku (pełne złote)", Zloty(x.Tax), true));
        Optional("Ryczałt należny za wcześniejsze okresy", x.DueEarlier, "− ");
        steps.Add(new("Ryczałt należny za okres", Zloty(x.Due), true));
        Optional("Wpłacono za wcześniejsze okresy", x.PaidEarlier, "− ");
        steps.Add(new($"Do wpłaty do {x.DueDate:dd.MM.yyyy}", Zloty(x.ToPay), true));
        if (x.Paid != 0) { steps.Add(new("Wpłacono za ten okres", "− " + Zloty(x.Paid))); steps.Add(new("Pozostaje do wpłaty", Zloty(x.Remaining), true)); }
        return [.. steps];
    }

    // --- Zapis rozliczenia ---

    public bool CanSave => canEdit && Row is { Values.Blocking.Length: 0, IsClosed: false } x && (x.Saved is null || x.ChangedAfterSave || x.Saved.Values.ToPay != x.Values.ToPay);
    public string SaveHint => !canEdit ? "Zapis wymaga prawa do edycji dokumentów."
        : Row is { IsClosed: true } ? "Okres podatku dochodowego jest zamknięty — otwiera się go w Ustawieniach firmy → Podatki."
        : Row is { Values.Blocking.Length: > 0 } ? "Najpierw wyjaśnij uwagi pokazane pod tabelą."
        : "Zapisuje wynik jako kolejną, niezmienną wersję rozliczenia. Późniejsza zmiana ewidencji jej nie nadpisze.";

    public Task Save() => !CanSave || Row is not { } row || contactId is not { } contact ? Task.CompletedTask : run(async () =>
    {
        LumpSumSaved saved;
        try { saved = await api.SaveLumpSum(companyId, new(Guid.NewGuid(), contact, row.Values.Period, row.Token)); }
        catch (ApiException error) when (error.Code == "lump_sum_stale")
        {
            await Read(); // od razu świeże obliczenie do obejrzenia
            throw;
        }
        await Read();
        report($"Zapisano rozliczenie za {PeriodName(saved.Values.Period, saved.Mode)}{Whom(contact)} (wersja {saved.Version}): do wpłaty {Zloty(saved.Values.ToPay)}.");
    });

    // --- Obliczenie według stawek i zestawienie roczne ---

    public bool HasYearSummary => IsPeriods && HasTaxpayer && data?.Periods.Length > 0;

    public Task OpenRates()
    {
        if (CurrentPeriod is not { } period) return Task.CompletedTask;
        ratesPeriod = period; ratesAnnual = false;
        return Open(Rates);
    }

    // Zestawienie do PIT-28 — ostatni okres roku; przed końcem roku pokazuje stan do ostatniego okresu.
    public Task OpenYearSummary()
    {
        if (data?.Periods is not { Length: > 0 } periods) return Task.CompletedTask;
        ratesPeriod = periods[^1].Values.Period; ratesAnnual = true;
        return Open(Rates);
    }

    // --- Dodawanie i ustawienia roku ---

    public bool AddsAdjustment => view == Adjustments;
    public bool AddsPayment => view == Payments;
    public bool AddsRent => view == Rents;
    public bool IsChoosing => choosing;
    public bool NeedsRate => AddsAdjustment && LumpSumAdjustmentKinds.NeedsRate(newKind.Code);
    public string AddTitle => view switch { Payments => "Nowa wpłata ryczałtu", Rents => "Wpływ z najmu prywatnego", _ => "Nowa korekta albo odliczenie" };
    public string AddHint => view switch
    {
        Payments => "Wpłatę można wpisać także do zamkniętego okresu.",
        Rents => "Wpisz dzień otrzymania pieniędzy. O tym, co mieści się w progu, decyduje kolejność otrzymania.",
        _ => "Kwotę wpisz bez znaku — zwiększenie albo zmniejszenie wynika z rodzaju. Składkę zdrowotną z danych otwarcia wpisz w całości — program odliczy tyle, ile pozwalają reguły roku."
    };
    public TaxCodeChoice NewKind { get => newKind; set { if (value is not null) { newKind = value; Changed(); Changed(nameof(NeedsRate)); } } }
    public TaxCodeChoice? NewRate { get => newRate; set { newRate = value; Changed(); } }
    public TaxCodeChoice NewMode { get => newMode; set { if (value is not null) { newMode = value; Changed(); } } }
    public TaxCodeChoice NewMethod { get => newMethod; set { if (value is not null) { newMethod = value; Changed(); } } }
    // Próg najmu małżeństwa z reguł roku.
    public string JointText => "Najem całego małżeństwa u tego właściciela" + (rules.LastOrDefault()?.Constant(TaxRuleNames.JointRentThreshold) is { } x ? $" (próg {Zloty(x)})" : "");
    public bool NewRelated { get => newRelated; set { newRelated = value; Changed(); } }
    public bool NewJoint { get => newJoint; set { newJoint = value; Changed(); } }

    public void StartAdding()
    {
        if (!CanEditView || view == OwnData) return;
        BeginAdding();
        newKind = AdjustmentKinds[0]; newRate = null; newRelated = false;
        ChangedAll();
    }

    // „Dodaj wpłatę” przy okresie: widok wpłat z panelem wypełnionym kwotą do zapłaty (do sprawdzenia przez użytkownika).
    public async Task PayCurrent()
    {
        if (!canEdit || Row?.Values is not { } x) return;
        await Open(Payments);
        StartAdding();
        if (x.Remaining is > 0 and var rest) NewAmount = DocumentText.Amount(rest);
    }

    public Task Add() => !CanEditView || !adding || contactId is not { } contact ? Task.CompletedTask : run(async () =>
    {
        var operation = operationId ??= Guid.NewGuid();
        var (amount, notes) = (Number(newAmount, "Kwota"), DocumentText.Text(newNotes));
        await (view switch
        {
            Payments => Create(LumpSumItems.Payments, new IncomeTaxPaymentDraft(contact, Month(newPeriod), Date(newDate), amount, notes)),
            Rents => Create(LumpSumItems.Rents, new PrivateRentDraft(contact, Date(newDate, "Data otrzymania"), amount, DocumentText.Text(newText), newRelated, notes)),
            _ => Create(LumpSumItems.Adjustments, new LumpSumAdjustmentDraft(contact, Month(newPeriod), newKind.Code, amount,
                NeedsRate ? Rate(newRate?.Code) : null, DocumentText.Text(newText), Notes: notes))
        });
        adding = false; operationId = null;
        await Read();
        report("Zapisano: " + AddTitle.ToLowerInvariant() + ".");

        Task Create<T>(string path, T draft) where T : class => api.SaveLumpSumItem(companyId, path, null, new IncomeTaxWriteRequest<T>(draft, OperationId: operation));
    });

    // Wybór właściciela na rok: wpłaty i najem całego małżeństwa. Panel należy do osoby, dla której go otwarto, także gdy zaznaczy się wiersz innej.
    private int? choosingFor;
    public string ChoiceTitle => "Ustawienia roku" + Whom(choosingFor);

    public void StartChoosing()
    {
        if (!CanChoose) return;
        choosingFor = contactId;
        newMode = Modes.FirstOrDefault(x => x.Code == data?.Choice?.Value.Mode) ?? Modes[0];
        newMethod = Methods.FirstOrDefault(x => x.Code == data?.Choice?.Value.Method) ?? Methods[0];
        newJoint = JointRent;
        newNotes = data?.Choice?.Value.Notes ?? "";
        operationId = Guid.NewGuid();
        choosing = true;
        ChangedAll();
    }

    public void CancelChoosing() { choosing = false; choosingFor = null; operationId = null; ChangedAll(); }

    public Task SaveChoice() => !choosing || !canEdit || choosingFor is not { } contact ? Task.CompletedTask : run(async () =>
    {
        var draft = new LumpSumYearDraft(contact, year, newMode.Code, newJoint, DocumentText.Text(newNotes), newMethod.Code);
        var saved = Of(contact)?.Choice;
        await api.SaveLumpSumItem(companyId, LumpSumItems.Years, saved?.Id, saved is null
            ? new IncomeTaxWriteRequest<LumpSumYearDraft>(draft, OperationId: operationId) : new IncomeTaxWriteRequest<LumpSumYearDraft>(draft, saved.RowVersion));
        choosing = false; choosingFor = null; operationId = null;
        await Read();
        report($"Zapisano ustawienia ryczałtu na {year} r. ({NameOf(contact)}).");
    });

    public bool CanDelete => CanEditView && current?.Id is not null;

    public Task Delete() => !CanDelete || current is not { Id: { } id, RowVersion: { } version } ? Task.CompletedTask : run(async () =>
    {
        await api.DeleteLumpSumItem(companyId, view switch { Payments => LumpSumItems.Payments, Rents => LumpSumItems.Rents, OwnData => LumpSumItems.Own, _ => LumpSumItems.Adjustments }, id, version);
        current = null;
        await Read();
        report("Usunięto wpis. Poprzednie dane zostają w historii zmian.");
    });

    // --- Edycja w komórkach: zapis całego wpisu z jednym zmienionym polem i wersją wiersza ---

    public override string[] EditableColumns => view switch
    {
        Periods => canEdit && !IsCompany ? ["Paid", "PaidOn", "PaymentNotes"] : [],
        _ when !CanEditView => [],
        Rents => ["ReceivedOn", "Amount", "Description", "RelatedParty", "Notes"],
        Adjustments => ["Period", "Kind", "Rate", "Amount", "Description", "Notes"],
        Payments => ["Period", "PaidOn", "Amount", "Notes"],
        OwnData => OwnColumns,
        _ => []
    };

    private Func<object, TableColumn, CellEditorSpec?>? cellEditor;
    public Func<object, TableColumn, CellEditorSpec?> CellEditor => cellEditor ??= (_, column) => column.Id switch
    {
        "Kind" => new(CellEditorKinds.Choice, [.. AdjustmentKinds.Select(x => new CellChoice(x.Code, x.Label))]),
        "Rate" => new(CellEditorKinds.Choice, [new CellChoice(null, "(brak)"), .. RateChoices.Select(x => new CellChoice(x.Code, x.Label))]),
        _ => null
    };

    public Task WriteCell(IncomeTaxTableRow row, string column, string? text) => EditCell(row, column, text, async value =>
    {
        switch (row.Item)
        {
            case LumpSumPeriodRow period:
                var taxpayer = Of(row.ContactId);
                await WritePayment(row.ContactId, period.Values.Period, taxpayer?.Mode, PaymentsOf(taxpayer, period.Values.Period), column, value, (id, request) => api.SaveLumpSumItem(companyId, LumpSumItems.Payments, id, request));
                return;
            case TaxOwnCell cell:
                await WriteOwn(cell, column, value, (id, request) => api.SaveLumpSumItem(companyId, LumpSumItems.Own, id, request), (id, version) => api.DeleteLumpSumItem(companyId, LumpSumItems.Own, id, version));
                break;
            case PrivateRentItem x: await Update(LumpSumItems.Rents, x.Id, x.RowVersion, Changed(x.Value, column, value)); break;
            case LumpSumAdjustmentItem x: await Update(LumpSumItems.Adjustments, x.Id, x.RowVersion, Changed(x.Value, column, value)); break;
            case IncomeTaxPaymentItem x: await Update(LumpSumItems.Payments, x.Id, x.RowVersion, Changed(x.Value, column, value)); break;
        }
        await Read();
        report("Zapisano zmianę.");

        Task Update<T>(string path, int id, string version, T draft) where T : class =>
            api.SaveLumpSumItem(companyId, path, id, new IncomeTaxWriteRequest<T>(draft, version));
    });

    public static PrivateRentDraft Changed(PrivateRentDraft x, string column, string? value) => column switch
    {
        "ReceivedOn" => x with { ReceivedOn = Date(value, "Data otrzymania") },
        "Amount" => x with { Amount = Number(value, "Kwota") },
        "Description" => x with { Description = value },
        "RelatedParty" => x with { RelatedParty = value == "true" },
        "Notes" => x with { Notes = value },
        _ => throw ReadOnly()
    };

    // Zmiana rodzaju na taki, który nie ma stawki, usuwa stawkę; w drugą stronę stawkę wybiera użytkownik (sprawdza serwer).
    public static LumpSumAdjustmentDraft Changed(LumpSumAdjustmentDraft x, string column, string? value) => column switch
    {
        "Period" => x with { Period = Month(value) },
        "Kind" => (x with { Kind = Code(AdjustmentKinds, value) ?? throw new ArgumentException("Rodzaj: wybierz z listy.") }) is var changed && LumpSumAdjustmentKinds.NeedsRate(changed.Kind)
            ? changed : changed with { Rate = null },
        "Rate" => x with { Rate = value is null ? null : Rate(value) },
        "Amount" => x with { Amount = Number(value, "Kwota") },
        "Description" => x with { Description = value },
        "Notes" => x with { Notes = value },
        _ => throw ReadOnly()
    };

    // Czy stawka obowiązuje w okresie korekty, sprawdza serwer.
    private static decimal Rate(string? text) => RevenueRecordRules.ParseRate(text) ?? throw new ArgumentException("Stawka: wybierz stawkę ryczałtu z listy.");
}
