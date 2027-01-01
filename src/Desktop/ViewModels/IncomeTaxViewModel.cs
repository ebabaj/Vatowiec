using System.Runtime.ExceptionServices;
using Vatowiec.Desktop.Services;
using Vatowiec.SharedContracts;

namespace Vatowiec.Desktop.ViewModels;

// ADR-084 §7: DOKUMENTY → Zaliczki na podatek dochodowy. Rok i podatnik nad tabelą; okresy roku z obliczeniem krok po kroku,
// a w osobnych widokach korekty, wpłaty, straty, podstawa uproszczona i zapisane wersje. Liczy serwer; ekran niczego nie zakłada.
public sealed partial class IncomeTaxViewModel : TaxYearViewModel
{
    public const string Bases = "Bases";
    public const string Losses = "Losses";
    public const string Unpaid = "Unpaid";

    public static readonly TaxCodeChoice[] AdjustmentKinds = [.. TaxAdjustmentKinds.All.Select(x => new TaxCodeChoice(x, TaxAdjustmentKinds.Label(x)))];
    public static readonly TaxCodeChoice[] LossKinds = [.. TaxLossDeductionKinds.All.Select(x => new TaxCodeChoice(x, TaxLossDeductionKinds.Label(x)))];

    // Odczytane rozliczenia: jednego podatnika albo wszystkich (§11.8); data — tego, którego dotyczą operacje i panel pod tabelą.
    private IncomeTaxYearResponse[] loaded = [];
    private IncomeTaxYearResponse? data => Of(contactId) ?? loaded.FirstOrDefault();
    private IncomeTaxYearResponse? Of(int? contact) => loaded.FirstOrDefault(x => x.ContactId == contact);
    private readonly Dictionary<int, bool> yearEndInventory = []; // wybór spisu na 31 grudnia — osobny dla każdego podatnika
    private bool oneTimeUsed;
    private string newSecond = "", newThird = "";
    private TaxCodeChoice newKind = AdjustmentKinds[0], newLossKind = LossKinds[0];

    public IncomeTaxViewModel(IVatowiecApiClient api, Guid companyId, bool canEdit, Func<Func<Task>, Task> run, Action<string> report,
        Func<string, TableSort[]>? sort = null, Func<string, TableFilter[]>? filters = null, int? year = null, int? contactId = null, DateOnly? today = null, bool everyone = false, bool company = false)
        : base(api, companyId, canEdit, run, report, sort, filters, [.. TaxRuleBook.BuiltIn.Years(IncomeTaxForms.Scale)], year, contactId, today) => (this.everyone, this.company) = (everyone, company);

    protected override bool OffersEveryone => true;
    public const string EveryoneTable = "IncomeTaxEveryone";
    public const string CompanyTable = "IncomeTaxCompany";
    protected override Task<CompanyTaxYearResponse> ReadCompany() => api.IncomeTaxCompany(companyId, year, new Dictionary<int, bool>(yearEndInventory));

    // --- Podatnik i widok ---

    protected override void ResetChoice(bool keep)
    {
        if (!keep) yearEndInventory.Clear();
        // Zaznaczenia dotyczą podatnika i roku, dla których je zrobiono (ta sama faktura jest u każdego wspólnika).
        foreach (var row in all) row.Selected = false;
    }
    public bool? YearEndInventory => contactId is { } id && yearEndInventory.TryGetValue(id, out var chosen) ? chosen : null; // wybór na ekranie; null — jak w zapisanym rozliczeniu grudnia
    public string ViewTitle => view switch
    {
        Adjustments => "Korekty i odliczenia",
        Payments => "Wpłaty zaliczek",
        Bases => "Podstawa zaliczek uproszczonych — dochód z zeznania",
        Losses => "Straty z lat ubiegłych",
        Unpaid => "Niezapłacone faktury — 90 dni po terminie płatności",
        OwnData => "Własne dane do reguł podatkowych",
        History => historyPeriod is { } x ? $"Zapisane wersje rozliczenia za {ClosedPeriodAreas.Month(x)}" : "Zapisane wersje",
        _ => ""
    };
    public override string TableId => IsCompany ? CompanyTable : IsEveryone ? EveryoneTable : TableOf(view);
    public static string TableOf(string view) => view switch
    {
        Adjustments => "IncomeTaxAdjustments",
        Payments => "IncomeTaxPayments",
        Bases => "IncomeTaxBases",
        Losses => "IncomeTaxLosses",
        History => "IncomeTaxHistory",
        Unpaid => "IncomeTaxUnpaid",
        OwnData => "IncomeTaxOwn",
        _ => "IncomeTaxPeriods"
    };
    public static readonly string[] Tables = [.. new[] { Periods, Adjustments, Payments, Bases, Losses, History, Unpaid, OwnData }.Select(TableOf), EveryoneTable, CompanyTable];

    public override bool CanEditView => view switch { Periods or History => false, Losses => data?.CanEditLosses == true, _ => canEdit } && data?.ContactId is not null;
    // W widoku wszystkich operacja jest widoczna, gdy dotyczy któregokolwiek podatnika, a działa dla zaznaczonego.
    private IncomeTaxYearResponse[] Shared => IsEveryone ? loaded : data is { } one ? [one] : [];
    private static bool Simplified(IncomeTaxYearResponse x) => x.Mode == AdvancePaymentModes.Simplified || x.SimplifiedBases.Length > 0;
    public bool OffersBases => Shared.Any(Simplified);
    public bool OffersUnpaid => Shared.Length == 0 || Shared.Any(x => !Simplified(x));
    public bool OffersQuarter => Shared.Any(x => x.Mode == AdvancePaymentModes.Quarterly);
    public bool IsSimplified => data is { } x && Simplified(x);
    public bool CanPrint => rows.Length > 0 && HasTaxpayer && string.IsNullOrEmpty(data?.Problem);
    public string TermsText => data?.Form is { } form && data.Mode is { } mode && HasTaxpayer
        ? (IsEveryone ? OwnerName + ": " : "") + $"{IncomeTaxForms.Label(form)} · zaliczki: {AdvancePaymentModes.Label(mode).ToLowerInvariant()}" : "";
    public string TermsHint => data?.RulesSource is { } source ? $"Reguły {data.RulesVersion}: {source}" : "";
    // W widoku wszystkich — przy każdej przyczynie, kogo dotyczy (a gdy dotyczy wszystkich, bez wyliczania).
    public string Problem => IsCompany ? CompanyProblem : !IsEveryone ? data?.Problem ?? "" : string.Join("\n", loaded.Where(x => !string.IsNullOrEmpty(x.Problem)).GroupBy(x => x.Problem!)
        .Select(g => g.Count() == loaded.Length ? g.Key : string.Join(", ", g.Select(x => NameOf(x.ContactId))) + ": " + g.Key));

    // --- Tabela ---

    protected override string CountName => view switch { Adjustments => "Korekty", Payments => "Wpłaty", Bases => "Podstawy", Losses => "Straty", History => "Wersje", Unpaid => "Faktury", OwnData => "Wartości", _ => "Okresy" };
    public string ListStatus => data is null || Problem.Length > 0 && IsPeriods || all.Length > 0 ? "" : view switch
    {
        Adjustments => $"Brak korekt i odliczeń w {year} r.",
        Payments => $"Brak wpisanych wpłat zaliczek za {year} r.",
        Bases => $"Brak dochodu z zeznania dla zaliczek uproszczonych {year} r.",
        Losses => "Brak strat z lat ubiegłych.",
        History => "Tego okresu jeszcze nie zapisano.",
        OwnData => $"Reguły na {year} r. nie wymagają własnych danych.",
        Unpaid => data.Mode == AdvancePaymentModes.Simplified ? "Przy zaliczkach uproszczonych tych korekt nie stosuje się (art. 44 ust. 17 dotyczy zaliczek z ust. 3 i 3f–3h)."
            : $"Brak faktur z księgi, dla których 90 dni od terminu płatności przypada w {year} r.",
        _ => $"Nie ma jeszcze okresów do rozliczenia w {year} r."
    };

    protected override async Task ReadYear()
    {
        if (IsCompany && await ReadCompanyYear()) return;
        var all = IsEveryone;
        IncomeTaxYearResponse[] responses = all ? await api.IncomeTaxEveryone(companyId, year, new Dictionary<int, bool>(yearEndInventory))
            : [await api.IncomeTaxYear(companyId, year, contactId, YearEndInventory)];
        // Wybór zmienił się w trakcie odczytu (inny podatnik, wejście w widok albo powrót) — odczyt powtarza się dla nowego.
        if (IsOutdated || all != IsEveryone || IsCompany || responses.Length == 0) return;
        var response = responses.FirstOrDefault(x => x.ContactId == contactId) ?? responses[0];
        var saved = view == History && historyPeriod is { } period && response.ContactId is { } id ? await api.IncomeTaxHistory(companyId, id, period) : [];
        var unpaid = view == Unpaid && response.ContactId is { } taxpayer && response.Mode != AdvancePaymentModes.Simplified
            ? await api.IncomeTaxUnpaid(companyId, year, taxpayer) : [];
        if (IsOutdated || all != IsEveryone || IsCompany) return;
        loaded = responses;
        AcceptRules([.. responses.SelectMany(x => x.Rules)], [.. responses.SelectMany(x => x.Years)], [.. responses.SelectMany(x => x.Own)]);
        Accept(response.Owners, response.ContactId, view switch
        {
            Adjustments => [.. response.Adjustments.Select(AdjustmentRow)],
            Payments => [.. response.Payments.Select(PaymentRow)],
            Bases => [.. response.SimplifiedBases.Select(BaseRow)],
            Losses => [.. response.Losses.Select(LossRow)],
            History => [.. saved.Select(HistoryRow)],
            OwnData => OwnRows(),
            Unpaid => [.. unpaid.Select(x => UnpaidRow(x, base.all.Any(old => old.Selected && old.Key == UnpaidKey(x))))],
            _ => [.. responses.SelectMany(PeriodRows)]
        });
    }

    protected override bool IsSaved(IncomeTaxTableRow period) => period.Item is IncomeTaxRow { Saved: not null };
    protected override bool IsSettled(IncomeTaxTableRow period) => period.Item is IncomeTaxRow;

    private static IncomeTaxPaymentItem[] PaymentsOf(IncomeTaxYearResponse? taxpayer, int period) => PaymentsOf(taxpayer?.Payments ?? [], period, taxpayer?.Mode);

    public static string State(IncomeTaxRow x) => StateText(x.Saved is not null, x.ChangedAfterSave, x.Values.Blocking.Length > 0);

    private static string? NameIn(IncomeTaxYearResponse taxpayer) => taxpayer.Owners.FirstOrDefault(x => x.ContactId == taxpayer.ContactId)?.Name;

    private IncomeTaxTableRow PeriodRow(IncomeTaxYearResponse taxpayer, IncomeTaxRow item, IncomeTaxMonthSummary[] months, bool quarter)
    {
        var period = item.Values.Period;
        var payment = PaymentCells(taxpayer.ContactId, period, PaymentsOf(taxpayer, period));
        var name = new PeriodCell(period * 10 + (quarter ? 1 : 0), PeriodName(period, quarter ? AdvancePaymentModes.Quarterly : null));
        IncomeTaxMonthAmounts? sum = months.Any(x => x.Values is not null) ? Sum(months) : null;
        return new(Periods, item, column => column switch
        {
            "Period" => name,
            "Taxpayer" => NameIn(taxpayer),
            "Form" => taxpayer.Form is { } form ? IncomeTaxForms.Label(form) : null,
            "Mode" => taxpayer.Mode is { } mode ? AdvancePaymentModes.Label(mode) : null,
            "Share" => Shares(months),
            "Paid" or "PaidOn" or "PaymentNotes" => payment(column),
            "Remaining" => item.Values.Remaining,
            "State" => State(item),
            "IsClosed" => item.IsClosed,
            "Version" => item.Saved?.Version,
            "SavedAt" => item.Saved?.SavedAtUtc,
            _ => PeriodAmount(sum, column) ?? Amount(item.Values, column)
        })
        { IsSummary = quarter, ContactId = taxpayer.ContactId };
    }

    private static object? Amount(IncomeTaxPeriod x, string column) => column switch
    {
        "Period" => ClosedPeriodAreas.Month(x.Period),
        "Revenue" => x.Revenue,
        "Costs" => x.Costs,
        "OtherRevenue" => x.OtherRevenue,
        "OtherCosts" => x.OtherCosts,
        "InventoryDifference" => x.InventoryDifference,
        "Income" => x.Income,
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

    private static IncomeTaxTableRow AdjustmentRow(TaxAdjustmentItem x) => new(Adjustments, x, column => column switch
    {
        "Period" => ClosedPeriodAreas.Month(x.Value.Period),
        "Kind" => TaxAdjustmentKinds.Label(x.Value.Kind!),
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

    private static IncomeTaxTableRow BaseRow(TaxSimplifiedBaseItem x) => new(Bases, x, column => column switch
    {
        "FromPeriod" => ClosedPeriodAreas.Month(x.Value.FromPeriod),
        "ReturnYear" => Text(x.Value.ReturnYear),
        "Income" => x.Value.Income,
        "Notes" => x.Value.Notes,
        _ => null
    }, x.RowVersion);

    // Strata z odliczeniem w wybranym roku; limit liczy ta sama reguła co serwer (TaxLossRules).
    private IncomeTaxTableRow LossRow(TaxLossItem x)
    {
        var deductions = x.Value.Deductions ?? [];
        var now = deductions.FirstOrDefault(d => d.Year == year);
        var amount = x.Value.Amount ?? 0;
        return new(Losses, x, column => column switch
        {
            "Year" => Text(x.Value.Year),
            "Amount" => amount,
            "DeductedBefore" => x.Value.DeductedBefore,
            "OneTimeUsed" => x.Value.OneTimeUsed,
            "OtherYears" => deductions.Where(d => d.Year != year).Sum(d => d.Amount),
            "Deduction" => now?.Amount,
            "DeductionKind" => now is null ? null : TaxLossDeductionKinds.Label(now.Kind),
            "Limit" => TaxLossRules.Limit(x.Value.Year, amount, x.Value.DeductedBefore, x.Value.OneTimeUsed, deductions, year, now?.Kind ?? TaxLossDeductionKinds.Half),
            "Left" => amount - x.Value.DeductedBefore - deductions.Sum(d => d.Amount),
            "LastYear" => Text(x.Value.Year + TaxLossRules.Years),
            "Notes" => x.Value.Notes,
            _ => null
        }, x.RowVersion);
    }

    private static IncomeTaxTableRow HistoryRow(IncomeTaxSaved x) => new(History, x, column => column switch
    {
        "Version" => x.Version,
        "SavedAt" => x.SavedAtUtc,
        "ActorName" => x.ActorName,
        "Form" => IncomeTaxForms.Label(x.Form),
        "Mode" => AdvancePaymentModes.Label(x.Mode),
        "RulesVersion" => x.RulesVersion,
        _ => Amount(x.Values, column)
    });

    // --- Niezapłacone faktury: podpowiedzi korekt (art. 44 ust. 17 ustawy o PIT) ---

    // Klucz obejmuje podatnika i rok (Own): kwota wpisana u jednego wspólnika nie przechodzi do drugiego.
    private readonly Dictionary<string, decimal> unpaidAmounts = []; // kwoty wpisane przez użytkownika przed zapisem korekty
    private readonly Dictionary<string, string> unpaidResults = [];
    private readonly Dictionary<string, (TaxAdjustmentDraft Draft, Guid Id)> unpaidOperations = []; // ponowienie po zerwaniu nie tworzy drugiej korekty
    public bool IsUnpaid => view == Unpaid;
    public double HeaderInset => IsUnpaid ? 28 : 0;

    private static string UnpaidKey(IncomeTaxUnpaidCandidate x) => $"{Unpaid}:{x.DocumentId}:{x.DueDate:yyyyMMdd}";
    private string Own(string key) => $"{contactId}:{year}:{key}";

    private static string? Waiting(IncomeTaxUnpaidCandidate x) => x.Day90 >= DateOnly.FromDateTime(DateTime.Today) ? "90 dni jeszcze nie minęło" : null;

    private IncomeTaxTableRow UnpaidRow(IncomeTaxUnpaidCandidate x, bool selected)
    {
        var row = new IncomeTaxTableRow(Unpaid, x, column => column switch
        {
            "KindSymbol" => x.KindSymbol,
            "Number" => x.Number,
            "IssueDate" => x.IssueDate,
            "CounterpartyName" => x.CounterpartyName,
            "Effect" => x.Kind == TaxAdjustmentKinds.UnpaidLiability ? "zwiększenie" : "zmniejszenie",
            "TotalAmount" => x.TotalAmount,
            "CurrencyCode" => x.CurrencyCode,
            "DueDate" => x.DueDate,
            "Day90" => x.Day90,
            "Period" => ClosedPeriodAreas.Month(x.Period),
            "LedgerAmount" => x.LedgerAmount,
            "Amount" => UnpaidAmount(x),
            "State" => unpaidResults.GetValueOrDefault(Own(UnpaidKey(x))) ?? x.Exclusion ?? Waiting(x) ?? (UnpaidAmount(x) is null ? x.Note : null) ?? "do decyzji: niezapłacona?",
            _ => null
        })
        { Selected = selected };
        row.PropertyChanged += (_, e) => { if (e.PropertyName == nameof(IncomeTaxTableRow.Selected)) { Changed(nameof(CanApplyUnpaid)); Changed(nameof(CountText)); } };
        return row;
    }

    private decimal? UnpaidAmount(IncomeTaxUnpaidCandidate x) => unpaidAmounts.TryGetValue(Own(UnpaidKey(x)), out var own) ? own : x.Amount;

    public bool CanApplyUnpaid => IsUnpaid && CanEditView && all.Any(x => x.Selected);

    public void SelectAllUnpaid(bool value)
    {
        if (!IsUnpaid) return;
        // „Zaznacz wszystkie” — wiersze widoczne po filtrach, poza wyłączonymi z przepisu; „Odznacz” — wszystkie.
        foreach (var row in value ? rows : all) row.Selected = value && row.Item is IncomeTaxUnpaidCandidate { Exclusion: null } x && Waiting(x) is null;
        ChangedAll();
    }

    // Każda zaznaczona faktura to osobna korekta z numerem dokumentu; wyłączone, przedwczesne i bez kwoty są pomijane z powodem.
    public Task ApplyUnpaid() => !CanApplyUnpaid || contactId is not { } contact ? Task.CompletedTask : run(async () =>
    {
        int saved = 0, skipped = 0, errors = 0;
        Exception? stopped = null;
        // Wybór innego podatnika w trakcie zapisu nie zmienia tego, co się zapisuje.
        var chosen = all.Where(x => x.Selected).Select(x => (Row: x, Key: Own(x.Key), Amount: UnpaidAmount((IncomeTaxUnpaidCandidate)x.Item))).ToArray();
        foreach (var (row, key, amount) in chosen)
        {
            var x = (IncomeTaxUnpaidCandidate)row.Item;
            if ((x.Exclusion ?? Waiting(x) ?? (amount is null ? "wpisz kwotę korekty" : null)) is { } reason)
            {
                unpaidResults[key] = "pominięta — " + reason; skipped++;
                continue;
            }
            var draft = new TaxAdjustmentDraft(contact, x.Period, x.Kind, amount, $"niezapłacona, termin {x.DueDate:dd.MM.yyyy}, 90. dzień {x.Day90:dd.MM.yyyy}", x.DocumentId);
            if (!unpaidOperations.TryGetValue(key, out var operation) || operation.Draft != draft) unpaidOperations[key] = operation = (draft, Guid.NewGuid());
            try
            {
                await api.SaveIncomeTaxItem(companyId, IncomeTaxItems.Adjustments, null, new IncomeTaxWriteRequest<TaxAdjustmentDraft>(draft, OperationId: operation.Id));
                unpaidOperations.Remove(key); unpaidAmounts.Remove(key); unpaidResults.Remove(key);
                row.Selected = false; saved++;
            }
            catch (ApiException error) when (error.StatusCode is >= 400 and < 500 and not (401 or 403 or 408))
            {
                unpaidResults[key] = "błąd — " + error.Message; errors++;
            }
            catch (Exception error)
            {
                unpaidResults[key] = "wynik nieustalony — ponów, korekta nie zapisze się drugi raz";
                stopped = error; break;
            }
        }
        if (stopped is not null) { ArrangeRows(); ExceptionDispatchInfo.Throw(stopped); }
        await Read();
        report($"Korekty za niezapłacone faktury — zapisano: {saved}, pominięto: {skipped}, błędy: {errors}." + (skipped + errors > 0 ? " Powody są w kolumnie „Stan”." : ""));
    });

    // --- Cofnięcie korekty po zapłacie (art. 44 ust. 21 i 22) ---

    private int? newDocumentId;

    private static string? PaidKind(string? kind) => kind switch
    {
        TaxAdjustmentKinds.UnpaidLiability => TaxAdjustmentKinds.LiabilityPaid,
        TaxAdjustmentKinds.UnpaidReceivable => TaxAdjustmentKinds.ReceivablePaid,
        _ => null
    };

    public bool CanSettle => CanEditView && !adding && current?.Item is TaxAdjustmentItem x && PaidKind(x.Value.Kind) is not null;

    // Panel dodawania wypełniony odwrotną korektą; miesiąc zapłaty i kwotę (przy zapłacie części) sprawdza użytkownik.
    public void StartSettlement()
    {
        if (!CanSettle || current?.Item is not TaxAdjustmentItem x) return;
        StartAdding();
        newKind = AdjustmentKinds.First(k => k.Code == PaidKind(x.Value.Kind));
        newAmount = x.Value.Amount is { } amount ? DocumentText.Amount(amount) : "";
        newText = "zapłata" + (x.DocumentNumber is { } number ? " " + number : "");
        newPeriod = ""; // miesiąc zapłaty zna tylko użytkownik
        newDocumentId = x.Value.DocumentId;
        ChangedAll();
    }

    // --- Obliczenie okresu krok po kroku ---

    protected override int? CurrentPeriod => Row?.Values.Period;
    public bool ShowsDetails => HasDetails || SelectedMonth is not null || SelectedCompanyRow is not null;
    private IncomeTaxRow? Row => IsPeriods ? current?.Item as IncomeTaxRow : null;
    private IncomeTaxPeriod? Shown => Row?.Values ?? (view == History ? (current?.Item as IncomeTaxSaved)?.Values : null);
    public bool HasDetails => Shown is not null;
    public bool ShowsPanel => ShowsDetails || IsAdding;
    public string DetailsTitle => Shown is { } x
        ? $"Obliczenie za {PeriodName(x.Period, data?.Mode)}{Whom(contactId)}" + (view == History ? $" — wersja {((IncomeTaxSaved)current!.Item).Version}" : " — kwoty od początku roku") : IsCompany ? CompanyTitle : MonthTitle;
    public IncomeTaxStep[] Steps => Shown is { } x ? StepsOf(x, data?.Form, data?.Mode) : IsCompany ? CompanySteps("Zaliczki należne") : MonthSteps;
    public string BlockingText => Row is { } x ? string.Join("\n", x.Values.Blocking) : CompanyBlocking;
    public string InfoText => Row is { } x ? string.Join("\n", x.Values.Info) : IsCompany ? CompanyInfo : MonthInfo;
    public string SavedText => Row is not { } x ? "" : x.Saved is { } saved
        ? $"Zapisano wersję {saved.Version}: {Zloty(saved.Values.ToPay)} do wpłaty, {saved.SavedAtUtc.ToLocalTime():dd.MM.yyyy HH:mm}, {saved.ActorName}."
            + (x.ChangedAfterSave ? $" Od tego czasu dane się zmieniły — teraz wychodzi {Zloty(x.Values.ToPay)}. Zapisana wersja zostaje bez zmian." : "")
        : "Rozliczenia tego okresu jeszcze nie zapisano.";

    public static IncomeTaxStep[] StepsOf(IncomeTaxPeriod x, string? form, string? mode)
    {
        var simplified = mode == AdvancePaymentModes.Simplified;
        var steps = new List<IncomeTaxStep> { new("Przychody z księgi (udział podatnika)", Zloty(x.Revenue)), new("Koszty z księgi (udział podatnika)", "− " + Zloty(x.Costs)) };
        void Optional(string label, decimal value, string sign = "")
        {
            if (value != 0) steps.Add(new(label, sign + Zloty(value)));
        }
        Optional("Inne przychody i dane otwarcia", x.OtherRevenue);
        Optional("Inne koszty i dane otwarcia", x.OtherCosts, "− ");
        Optional("Różnica spisów z natury", x.InventoryDifference);
        steps.Add(new(x.Income < 0 ? "Strata" : "Dochód", Zloty(x.Income), true));
        if (x.Steps is { Length: > 0 }) steps.AddRange(RuleSteps(x.Steps, TaxRulePlaces.Base));
        else
        {
            Optional("Strata z lat ubiegłych", x.LossDeduction, "− ");
            Optional("Składki społeczne", x.SocialDeduction, "− ");
            Optional("Składka zdrowotna", x.HealthDeduction, "− ");
            Optional("Inne odliczenia", x.OtherDeduction, "− ");
        }
        Optional("Niezapłacone zobowiązania (zwiększenie)", x.UnpaidIncrease);
        Optional("Nieotrzymane należności (zmniejszenie)", x.UnpaidDecrease, "− ");
        steps.Add(new("Podstawa opodatkowania (pełne złote)", Zloty(x.TaxBase), true));
        steps.AddRange(RuleSteps(x.Steps, TaxRulePlaces.Tax).Select(s => s with { Label = "Od podatku: " + s.Label }));
        steps.Add(new(form == IncomeTaxForms.Linear ? "Podatek liniowy od początku roku" : "Podatek według skali od początku roku", Zloty(x.Tax)));
        if (simplified && x.SimplifiedIncome is { } income) steps.Add(new($"Dochód z zeznania za {x.SimplifiedReturnYear} r.", Zloty(income)));
        Optional("Zaliczki należne za wcześniejsze okresy", x.DueEarlier, simplified ? "" : "− ");
        steps.Add(new(simplified ? "Zaliczka uproszczona za okres" : "Zaliczka należna za okres", Zloty(x.Due), true));
        Optional("Wpłacono za wcześniejsze okresy", x.PaidEarlier, "− ");
        steps.Add(new($"Do wpłaty do {x.DueDate:dd.MM.yyyy}", Zloty(x.ToPay), true));
        if (x.Paid != 0) { steps.Add(new("Wpłacono za ten okres", "− " + Zloty(x.Paid))); steps.Add(new("Pozostaje do wpłaty", Zloty(x.Remaining), true)); }
        return [.. steps];
    }

    // --- Zapis rozliczenia i wybór spisu na 31 grudnia ---

    public bool CanSave => canEdit && Row is { Values.Blocking.Length: 0, IsClosed: false } x && (x.Saved is null || x.ChangedAfterSave || x.Saved.Values.ToPay != x.Values.ToPay);
    public string? SaveHint => !canEdit ? "Zapis wymaga prawa do edycji dokumentów."
        : Row is { IsClosed: true } ? "Okres podatku dochodowego jest zamknięty — otwiera się go w Ustawieniach firmy → Podatki."
        : Row is { Values.Blocking.Length: > 0 } ? "Najpierw wyjaśnij uwagi pokazane pod tabelą."
        : "Zapisuje wynik jako kolejną, niezmienną wersję rozliczenia. Późniejsza zmiana księgi jej nie nadpisze.";

    public Task Save() => !CanSave || Row is not { } row || contactId is not { } contact ? Task.CompletedTask : run(async () =>
    {
        IncomeTaxSaved saved;
        try
        {
            saved = await api.SaveIncomeTax(companyId, new(Guid.NewGuid(), contact, row.Values.Period, row.Token, row.Values.YearEndInventory));
        }
        catch (ApiException error) when (error.Code == "income_tax_stale")
        {
            await Read(); // od razu świeże obliczenie do obejrzenia
            throw;
        }
        await Read();
        report($"Zapisano rozliczenie za {PeriodName(saved.Values.Period, saved.Mode)} (wersja {saved.Version}){Whom(contact)}: do wpłaty {Zloty(saved.Values.ToPay)}.");
    });

    public bool HasVariant => Row?.Values.Variant is not null;
    public string VariantText => Row?.Values is { Variant: { } other } x
        ? $"Spis z natury na 31 grudnia: pokazano zaliczkę {(x.YearEndInventory ? "ze spisem" : "bez spisu")} — {Zloty(x.ToPay)}; {(other.YearEndInventory ? "ze spisem" : "bez spisu")} byłoby {Zloty(other.ToPay)}. Wybierasz Ty (operacja po prawej)."
        : "";
    public string VariantOperation => Row?.Values.YearEndInventory == true ? "Licz bez spisu na 31 grudnia" : "Licz ze spisem na 31 grudnia";

    public Task SwitchVariant()
    {
        if (Row?.Values is not { Variant: not null } x || contactId is not { } contact) return Task.CompletedTask;
        yearEndInventory[contact] = !x.YearEndInventory;
        return Reload();
    }

    // --- Dodawanie (panel jednego wpisu pod tabelą) ---

    public bool AddsAdjustment => view == Adjustments;
    public bool AddsPayment => view == Payments;
    public bool AddsBase => view == Bases;
    public bool AddsLoss => view == Losses;
    public string AddTitle => view switch { Payments => "Nowa wpłata zaliczki", Bases => "Dochód z zeznania", Losses => "Strata z lat ubiegłych", _ => "Nowa korekta albo odliczenie" };
    public string AddHint => view switch
    {
        Payments => "Wpłatę można wpisać także do zamkniętego okresu.",
        Bases => $"Dochód z działalności z zeznania złożonego w poprzednim roku, czyli za {year - 2} r. Gdy nie przekraczał {(rules.LastOrDefault()?.Constant(TaxRuleNames.FreeIncome) is { } free ? Zloty(free) : "kwoty z reguł")} — za {year - 3} r. Przy korekcie zeznania dodaj kolejny wpis od miesiąca po jej złożeniu.",
        Losses => $"Odliczenie wpisane tu dotyczy {year} r. Najwyższą kwotę pokaże kolumna „Najwyżej w tym roku”.",
        _ => "Kwotę wpisz bez znaku — zwiększenie albo zmniejszenie wynika z rodzaju."
    };
    // Podstawa: rok zeznania; strata: rok straty.
    public string NewSecond { get => newSecond; set { newSecond = value ?? ""; Changed(); } }
    // Strata: odliczenie w wybranym roku (NewText — odliczono wcześniej).
    public string NewThird { get => newThird; set { newThird = value ?? ""; Changed(); } }
    public bool NewOneTimeUsed { get => oneTimeUsed; set { oneTimeUsed = value; Changed(); } }
    public TaxCodeChoice NewKind { get => newKind; set { if (value is not null) { newKind = value; Changed(); } } }
    public TaxCodeChoice NewLossKind { get => newLossKind; set { if (value is not null) { newLossKind = value; Changed(); } } }

    public void StartAdding()
    {
        if (!CanEditView || IsUnpaid || view == OwnData) return;
        BeginAdding();
        if (view == Bases) newPeriod = $"01.{year}";
        newThird = "";
        newSecond = view switch { Bases => Text(year - 2)!, Losses => Text(year - 1)!, _ => "" };
        newDocumentId = null;
        newKind = AdjustmentKinds[0]; newLossKind = LossKinds[0]; oneTimeUsed = false;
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
        switch (view)
        {
            case Adjustments:
                await Create(IncomeTaxItems.Adjustments, new TaxAdjustmentDraft(contact, Month(newPeriod), newKind.Code, Number(newAmount, "Kwota"), DocumentText.Text(newText), newDocumentId, DocumentText.Text(newNotes)));
                break;
            case Payments:
                await Create(IncomeTaxItems.Payments, new IncomeTaxPaymentDraft(contact, Month(newPeriod), Date(newDate), Number(newAmount, "Kwota"), DocumentText.Text(newNotes)));
                break;
            case Bases:
                await Create(IncomeTaxItems.SimplifiedBases, new TaxSimplifiedBaseDraft(contact, Month(newPeriod), FullYear(newSecond, "Zeznanie za rok"), Number(newAmount, "Dochód"), DocumentText.Text(newNotes)));
                break;
            case Losses:
                await Create(IncomeTaxItems.Losses, new TaxLossDraft(contact, FullYear(newSecond, "Rok straty"), Number(newAmount, "Kwota straty"),
                    DocumentText.Decimal(newText, "Odliczono wcześniej") ?? 0, oneTimeUsed,
                    DocumentText.Decimal(newThird, $"Odliczenie w {year} r.") is { } deduction && deduction != 0 ? [new(year, deduction, newLossKind.Code!)] : null, DocumentText.Text(newNotes)));
                break;
        }

        async Task Create<T>(string path, T draft) where T : class
        {
            await api.SaveIncomeTaxItem(companyId, path, null, new IncomeTaxWriteRequest<T>(draft, OperationId: operation));
            adding = false; operationId = null;
            await Read();
            report("Zapisano: " + AddTitle.ToLowerInvariant() + ".");
        }
    });

    public bool CanDelete => CanEditView && !IsUnpaid && current?.Id is not null; // własne dane: usuwa wartość

    public Task Delete() => !CanDelete || current is not { Id: { } id, RowVersion: { } version } ? Task.CompletedTask : run(async () =>
    {
        await api.DeleteIncomeTaxItem(companyId, PathOf(view), id, version);
        current = null;
        await Read();
        report("Usunięto wpis. Poprzednie dane zostają w historii zmian.");
    });

    private static string PathOf(string view) => view switch
    {
        Payments => IncomeTaxItems.Payments,
        Bases => IncomeTaxItems.SimplifiedBases,
        Losses => IncomeTaxItems.Losses,
        OwnData => IncomeTaxItems.Own,
        _ => IncomeTaxItems.Adjustments
    };

    // --- Edycja w komórkach: zapis całego wpisu z jednym zmienionym polem i wersją wiersza ---

    public override string[] EditableColumns => view switch
    {
        Periods => canEdit && !IsCompany ? ["Paid", "PaidOn", "PaymentNotes"] : [],
        _ when !CanEditView => [],
        Adjustments => ["Period", "Kind", "Amount", "Description", "Notes"],
        Payments => ["Period", "PaidOn", "Amount", "Notes"],
        Bases => ["FromPeriod", "ReturnYear", "Income", "Notes"],
        Unpaid => ["Amount"],
        OwnData => OwnColumns,
        Losses => ["Year", "Amount", "DeductedBefore", "OneTimeUsed", "Deduction", "DeductionKind", "Notes"],
        _ => []
    };

    private Func<object, TableColumn, CellEditorSpec?>? cellEditor;
    public Func<object, TableColumn, CellEditorSpec?> CellEditor => cellEditor ??= (_, column) => column.Id switch
    {
        "Kind" => new(CellEditorKinds.Choice, [.. AdjustmentKinds.Select(x => new CellChoice(x.Code, x.Label))]),
        "DeductionKind" => new(CellEditorKinds.Choice, [.. LossKinds.Select(x => new CellChoice(x.Code, x.Label))]),
        _ => null
    };

    public Task WriteCell(IncomeTaxTableRow row, string column, string? text) => EditCell(row, column, text, async value =>
    {
        switch (row.Item)
        {
            // Kwota podpowiedzi zostaje na ekranie do „Dodaj korekty”; puste pole przywraca kwotę programu.
            case TaxOwnCell cell:
                await WriteOwn(cell, column, value, (id, request) => api.SaveIncomeTaxItem(companyId, IncomeTaxItems.Own, id, request),
                    (id, version) => api.DeleteIncomeTaxItem(companyId, IncomeTaxItems.Own, id, version));
                break;
            case IncomeTaxUnpaidCandidate:
                if (DocumentText.Decimal(value, "Kwota korekty") is { } own) unpaidAmounts[Own(row.Key)] = own; else unpaidAmounts.Remove(Own(row.Key));
                unpaidResults.Remove(Own(row.Key));
                ArrangeRows();
                return;
            case IncomeTaxMonthSummary:
                throw new ArgumentException(PaymentLock(row, column) ?? "Tej kolumny nie można zmienić.");
            case IncomeTaxRow period:
                var taxpayer = Of(row.ContactId);
                await WritePayment(row.ContactId, period.Values.Period, taxpayer?.Mode, PaymentsOf(taxpayer, period.Values.Period), column, value, (id, request) => api.SaveIncomeTaxItem(companyId, IncomeTaxItems.Payments, id, request));
                return;
            case TaxAdjustmentItem x: await Update(IncomeTaxItems.Adjustments, x.Id, x.RowVersion, Changed(x.Value, column, value)); break;
            case IncomeTaxPaymentItem x: await Update(IncomeTaxItems.Payments, x.Id, x.RowVersion, Changed(x.Value, column, value)); break;
            case TaxSimplifiedBaseItem x: await Update(IncomeTaxItems.SimplifiedBases, x.Id, x.RowVersion, Changed(x.Value, column, value)); break;
            case TaxLossItem x: await Update(IncomeTaxItems.Losses, x.Id, x.RowVersion, Changed(x.Value, year, column, value)); break;
        }
        await Read();
        report("Zapisano zmianę.");

        Task Update<T>(string path, int id, string version, T draft) where T : class =>
            api.SaveIncomeTaxItem(companyId, path, id, new IncomeTaxWriteRequest<T>(draft, version));
    });

    public static TaxAdjustmentDraft Changed(TaxAdjustmentDraft x, string column, string? value) => column switch
    {
        "Period" => x with { Period = Month(value) },
        "Kind" => x with { Kind = Code(AdjustmentKinds, value) ?? throw new ArgumentException("Rodzaj: wybierz z listy.") },
        "Amount" => x with { Amount = Number(value, "Kwota") },
        "Description" => x with { Description = value },
        "Notes" => x with { Notes = value },
        _ => throw ReadOnly()
    };

    public static TaxSimplifiedBaseDraft Changed(TaxSimplifiedBaseDraft x, string column, string? value) => column switch
    {
        "FromPeriod" => x with { FromPeriod = Month(value) },
        "ReturnYear" => x with { ReturnYear = FullYear(value, "Zeznanie za rok") },
        "Income" => x with { Income = Number(value, "Dochód") },
        "Notes" => x with { Notes = value },
        _ => throw ReadOnly()
    };

    // Odliczenie w wybranym roku: pusta kwota albo zero usuwa je; sposób bez kwoty nie ma sensu.
    public static TaxLossDraft Changed(TaxLossDraft x, int year, string column, string? value)
    {
        var items = x.Deductions ?? [];
        var now = items.FirstOrDefault(d => d.Year == year);
        TaxLossDraft With(TaxLossDeductionItem? item) => x with { Deductions = [.. items.Where(d => d.Year != year).Concat(item is null ? [] : new[] { item }).OrderBy(d => d.Year)] };
        return column switch
        {
            "Year" => x with { Year = FullYear(value, "Rok straty") },
            "Amount" => x with { Amount = Number(value, "Kwota straty") },
            "DeductedBefore" => x with { DeductedBefore = DocumentText.Decimal(value, "Odliczono wcześniej") ?? 0 },
            "OneTimeUsed" => x with { OneTimeUsed = value == "true" },
            "Deduction" => DocumentText.Decimal(value, $"Odliczenie w {year} r.") is { } amount && amount != 0
                ? With(now is null ? new(year, amount, TaxLossDeductionKinds.Half) : now with { Amount = amount }) : With(null),
            "DeductionKind" => now is null ? throw new ArgumentException($"Najpierw wpisz kwotę odliczenia w {year} r.")
                : With(now with { Kind = Code(LossKinds, value) ?? throw new ArgumentException("Sposób odliczenia: wybierz z listy.") }),
            "Notes" => x with { Notes = value },
            _ => throw ReadOnly()
        };
    }


}
