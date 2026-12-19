using System.Globalization;
using Vatowiec.SharedContracts;

namespace Vatowiec.Core.Application;

// Otoczenie karty: reguły, forma opodatkowania miesiąca i odpisy jednorazowe pozostałych środków firmy (podstawa, rok → suma).
public sealed record AssetContext(TaxRuleBook Book, Func<int, string?> FormFor, Func<string, int, decimal> OneOffUsed)
{
    // Ryczałt i pozostałe formy bez księgi: odpis nie jest kosztem (§7). Nieustalona forma — plan jak dla księgi, zestawienie czeka.
    public bool NotCost(int period) => FormFor(period) is { } form && !IncomeTaxForms.KeepsKpir(form);
}

// ADR-087 §9: jedna kolejność środków na wydruku ewidencji i w pliku JPK_ST — data wprowadzenia do ewidencji, potem kolejność kart.
public static class AssetOrder
{
    public static IOrderedEnumerable<AssetDetails> Sort(IEnumerable<AssetDetails> assets) =>
        assets.OrderBy(x => x.Data.EnteredOn ?? x.Data.AcceptedOn ?? x.Data.AcquiredOn ?? DateOnly.MaxValue).ThenBy(x => x.Id);
}

// ADR-087 §3–§6: karta środka → dane wejściowe kalkulatora, stan i uwagi. Uwaga (warning) to przekroczenie granicy z ustawy — zapis po
// świadomym potwierdzeniu; informacja niczego nie wstrzymuje. Granice wyłącznie z zestawu reguł „Środki trwałe”.
public static class AssetCard
{
    private static readonly CultureInfo Polish = CultureInfo.GetCultureInfo("pl-PL");
    public static string Zl(decimal x) => x.ToString(x == decimal.Truncate(x) ? "N0" : "N2", Polish) + " zł";
    private static string Number(decimal x) => x.ToString("0.####", Polish);
    private const string Cars = "741";

    // Zdarzenia, które obowiązują: bez cofniętych i bez samych cofnięć.
    public static AssetEventDraft[] Active(IEnumerable<AssetEventItem> events) =>
        [.. events.Where(x => x.ReversedBy is null && x.Reverses is null).Select(x => x.Event).OrderBy(x => x.Effective).ThenBy(x => x.Date)];

    public static AssetEventDraft? End(IEnumerable<AssetEventDraft> events) => events.LastOrDefault(x => AssetEventKinds.IsEnd(x.Kind));

    // Wartość początkowa ze zmianami działającymi do końca miesiąca.
    public static decimal Value(AssetData data, IEnumerable<AssetEventDraft> events, int period) => data.InitialValue + events
        .Where(x => AssetEventKinds.Values.Contains(x.Kind) && x.Effective <= period).Sum(x => x.Kind == AssetEventKinds.Detachment ? -x.Amount!.Value : x.Amount!.Value);

    // Zasady odpisów obowiązujące w miesiącu; przed pierwszymi — pierwsze.
    public static AssetTerms? TermsAt(AssetData data, int period) => data.Terms?.LastOrDefault(x => x.FromPeriod <= period) ?? data.Terms?.FirstOrDefault();

    public static bool IsCar(AssetData data) => data.CarKind is not null || (data.Status == AssetStatuses.FixedAsset && data.Symbol?.Trim() == Cars);

    // Najwyższa wartość samochodu zaliczana do kosztów: wpisana na karcie albo z zestawu miesiąca wprowadzenia do ewidencji.
    public static (decimal? Limit, string? Problem) CarLimit(AssetData data, TaxRuleBook book)
    {
        if (!IsCar(data) || data.CarKind == AssetCarKinds.Rented) return (null, null);
        if (data.CarLimit is { } own) return (own, null);
        if (data.CarKind is null) return (null, "Samochód osobowy — wybierz jego rodzaj (od niego zależy limit kosztu).");
        if (data.EntryPeriod is not { } entry) return (null, null);
        return book.For(AssetRules.Form, entry)?.Constant(AssetCarKinds.Parameter(data.CarKind)!) is { } limit ? (limit, null)
            : (null, $"Nie ma reguł „Środki trwałe” na {ClosedPeriodAreas.Month(entry)} — wpisz na karcie limit kosztu samochodu albo dodaj zestaw (Ustawienia instalacji → Reguły podatkowe).");
    }

    public static AssetPlan Plan(AssetData data, AssetEventDraft[] events, DepreciationBooked[] booked, AssetContext context)
    {
        if (!data.IsDepreciated) return new([], [], []);
        var problems = new List<string>();
        if (data.EntryPeriod is null) problems.Add("Podaj datę wprowadzenia do ewidencji.");
        var (limit, problem) = CarLimit(data, context.Book);
        if (problem is not null) problems.Add(problem);
        if (data.InitialValue <= 0) problems.Add("Uzupełnij wartość początkową.");
        if (data.Terms is not { Length: > 0 }) problems.Add("Wybierz metodę amortyzacji.");
        if (problems.Count > 0)
        {
            var total = 0m;
            return new([.. booked.OrderBy(x => x.Period).Select(x => new AssetPlanRow(x.Period, x.Kind, x.Amount, x.Cost, true, data.InitialValue, total += x.Amount))], [.. problems], []);
        }
        var end = End(events);
        return DepreciationCalculator.Calculate(new(data.EntryPeriod!.Value, data.InitialValue, data.Terms!,
            [.. events.Where(x => AssetEventKinds.Values.Contains(x.Kind)).Select(x => new DepreciationChange(x.Effective, x.Kind == AssetEventKinds.Detachment ? -x.Amount!.Value : x.Amount!.Value))],
            [.. events.Where(x => x.Kind == AssetEventKinds.Suspension).Select(x => new DepreciationPause(x.Effective, x.ToPeriod))],
            booked, end is null ? null : new(end.Effective, end.Kind, end.ResidualExcluded), limit, data.Subsidy, context.NotCost));
    }

    public static string State(AssetEventDraft[] events, AssetPlan plan) => End(events) is not null ? AssetStates.Ended
        : plan is { Blocking.Length: 0, Rows.Length: > 0 } && plan.Rows.All(x => x.Booked) && plan.Rows[^1].Net <= 0 ? AssetStates.Depreciated : AssetStates.Used;

    public static (string[] Warnings, string[] Info) Check(AssetData data, AssetEventDraft[] events, AssetContext context)
    {
        var warnings = new List<string>();
        var info = new List<string>();
        var value = data.InitialValue;
        var entry = data.EntryPeriod;
        var set = entry is { } from ? context.Book.For(AssetRules.Form, from) : null;

        if (!data.IsDepreciated)
        {
            if (set?.Constant(AssetRules.LowValue) is { } low && value > low)
                info.Add($"Wartość powyżej {Zl(low)}: gdy wyposażenie ma służyć dłużej niż rok, jest środkiem trwałym i amortyzuje się je (art. 22a, 22d ustawy o PIT).");
            return ([], [.. info]);
        }

        string?[] missing = [data.Status == AssetStatuses.FixedAsset && string.IsNullOrWhiteSpace(data.Symbol) ? "symbol KŚT" : null, data.AcquiredOn is null ? "data nabycia" : null,
            data.AcceptedOn is null ? "data przyjęcia do używania" : null, data.AcquisitionKind is null ? "rodzaj dokumentu nabycia" : null,
            string.IsNullOrWhiteSpace(data.DocumentNumber) ? "numer dokumentu nabycia" : null];
        if (missing.OfType<string>().ToArray() is { Length: > 0 } empty) info.Add($"Do uzupełnienia przed plikiem JPK_ST: {string.Join(", ", empty)}.");
        if (data.AcceptedOn is { } accepted && data.EnteredOn is { } entered && TablePeriods.Of(accepted) < TablePeriods.Of(entered))
            info.Add("Wprowadzenie do ewidencji później niż w miesiącu przyjęcia do używania to ujawnienie środka — odpisy liczą się od następnego miesiąca po wprowadzeniu (art. 22d ust. 2, art. 22h ust. 1 pkt 4).");
        if (data.Subsidy > value) warnings.Add("Dotacja jest większa od wartości początkowej.");
        if (entry is not null && set is null) info.Add($"Program nie ma reguł „Środki trwałe” na {ClosedPeriodAreas.Month(entry.Value)} — stawkę i limity sprawdź samodzielnie.");

        foreach (var terms in data.Terms ?? []) CheckTerms(terms);
        if (set is not null) CheckImprovements();
        return ([.. warnings.Distinct()], [.. info.Distinct()]);

        void CheckTerms(AssetTerms terms)
        {
            var first = ReferenceEquals(terms, data.Terms![0]);
            var rules = context.Book.For(AssetRules.Form, Math.Max(terms.FromPeriod, entry ?? 0)) ?? set;
            var group = data.Status == AssetStatuses.FixedAsset ? FixedAssetClasses.Group(data.Symbol) : -1;
            var lumpSum = context.NotCost(terms.FromPeriod);
            var rates = data.Status == AssetStatuses.FixedAsset ? FixedAssetClasses.Rates(rules, data.Symbol) : [];
            var method = terms.Method == DepreciationMethods.OneOff ? terms.RestMethod : terms.Method;

            if (data.Status == AssetStatuses.FixedAsset && terms.Method != DepreciationMethods.None)
            {
                if (group == 0 && rates.Length == 0) warnings.Add("Grunty i prawo użytkowania wieczystego nie podlegają amortyzacji (art. 22c pkt 1) — wybierz „Bez amortyzacji”.");
                if (data.Symbol?.Trim() is "110" or "122") warnings.Add("Budynki i lokale mieszkalne nie podlegają amortyzacji (art. 22c pkt 2).");
            }
            if (!first && terms.FromPeriod % 100 != 1 && terms.Rate != Previous(terms)?.Rate)
                warnings.Add($"Stawkę zmienia się od miesiąca wprowadzenia do ewidencji albo od stycznia (art. 22i ust. 5), nie od: {ClosedPeriodAreas.Month(terms.FromPeriod)}.");

            if (terms.Method == DepreciationMethods.OneOff) CheckOneOff(terms, rules, group);
            if (data.Status == AssetStatuses.Intangible)
            {
                CheckIntangible(terms, rules);
                return;
            }
            if (method is DepreciationMethods.Linear or DepreciationMethods.Declining)
            {
                if (terms.Rate is { } rate)
                {
                    if (rates.Length == 0)
                    {
                        if (data.Symbol is not null && rules is { Rates.Length: 0 }) info.Add("Reguły tego okresu nie mają Wykazu stawek — stawkę sprawdź samodzielnie.");
                    }
                    else if (rate > rates.Max(x => x.Rate)) warnings.Add($"Stawka {Number(rate)}% jest wyższa niż w Wykazie ({string.Join(" albo ", rates.Select(x => Number(x.Rate) + "%").Distinct())}). Podwyższenie wpisuje się jako współczynnik.");
                    else if (lumpSum && rate < rates.Min(x => x.Rate)) warnings.Add("Na ryczałcie nie można obniżać stawki z Wykazu (art. 22i ust. 8 pkt 2).");
                }
                if (method == DepreciationMethods.Declining) CheckDeclining(terms, rules, group);
                else CheckFactor(terms, rules, group, lumpSum);
            }
            if (method == DepreciationMethods.Individual) CheckIndividual(terms, rules, group, rates);
        }

        AssetTerms? Previous(AssetTerms terms) => data.Terms!.TakeWhile(x => !ReferenceEquals(x, terms)).LastOrDefault();

        void CheckFactor(AssetTerms terms, TaxRuleSet? rules, int group, bool lumpSum)
        {
            if (terms.Factor < 1 && lumpSum) warnings.Add("Na ryczałcie nie można obniżać stawki z Wykazu (art. 22i ust. 8 pkt 2).");
            if (terms.Factor <= 1 || rules is null) return;
            var machine = rules.Constant(AssetRules.MachineFactor) ?? 0;
            var highest = group switch { 1 or 2 => rules.Constant(AssetRules.BuildingFactor), 4 or 5 or 6 or 8 => rules.Constant(AssetRules.ProgressFactor), 3 or 7 => machine, _ => null };
            if (highest is null) info.Add("Współczynnik podwyższający zależy od grupy KŚT — uzupełnij symbol.");
            else if (terms.Factor > highest) warnings.Add($"Współczynnik {Number(terms.Factor)} jest wyższy niż dozwolony dla tej grupy ({Number(highest.Value)}, art. 22i ust. 2).");
            else if (lumpSum && terms.Factor > machine && group is 4 or 5 or 6 or 8) warnings.Add("Na ryczałcie nie stosuje się współczynnika szybkiego postępu technicznego (art. 22i ust. 8 pkt 2).");
        }

        void CheckDeclining(AssetTerms terms, TaxRuleSet? rules, int group)
        {
            if (group is >= 0 and not (3 or 4 or 5 or 6 or 7 or 8) || IsCar(data))
                warnings.Add("Metoda degresywna jest dla maszyn i urządzeń z grup 3–6 i 8 oraz środków transportu bez samochodów osobowych (art. 22k ust. 1).");
            if (rules?.Constant(AssetRules.DecliningFactor) is { } usual && terms.Factor > usual)
            {
                var region = rules.Constant(AssetRules.DecliningRegionFactor) ?? usual;
                warnings.Add(terms.Factor > region ? $"Współczynnik metody degresywnej może wynieść najwyżej {Number(usual)}, a w gminie zagrożonej bezrobociem {Number(region)} (art. 22k ust. 1 i 2)."
                    : $"Współczynnik powyżej {Number(usual)} jest tylko dla zakładu w gminie zagrożonej bezrobociem strukturalnym (art. 22k ust. 2).");
            }
        }

        void CheckIndividual(AssetTerms terms, TaxRuleSet? rules, int group, TaxRuleRate[] rates)
        {
            if (!data.IsUsed) warnings.Add("Stawka indywidualna jest dla środków używanych albo ulepszonych, po raz pierwszy wprowadzonych do ewidencji (art. 22j ust. 1) — zaznacz „używany albo ulepszony”.");
            if (rules is null || terms.Months is not { } months) return;
            decimal? least = group switch
            {
                3 or 4 or 5 or 6 or 8 => rules.Constant(value <= rules.Constant(AssetRules.SmallAsset) ? AssetRules.SmallMonths : value <= rules.Constant(AssetRules.MediumAsset) ? AssetRules.MediumMonths : AssetRules.LargeMonths),
                7 => rules.Constant(AssetRules.VehicleMonths),
                1 or 2 => rules.Constant(data.Symbol?.Trim() is "103" or "109" ? AssetRules.KioskMonths : AssetRules.BuildingMonths),
                _ => null
            };
            if (least is { } min && months < min) warnings.Add($"Najkrótszy okres amortyzacji tego środka to {Number(min)} miesięcy (art. 22j ust. 1).");
            if (group == 1 && rates.Any(x => x.Rate == 2.5m) && months < 480)
                info.Add("Budynek niemieszkalny ze stawką 2,5%: 40 lat pomniejszone o pełne lata od pierwszego oddania do używania, nie mniej niż 10 lat (art. 22j ust. 1 pkt 4).");
        }

        void CheckIntangible(AssetTerms terms, TaxRuleSet? rules)
        {
            if (terms.Method is DepreciationMethods.Declining || terms.RestMethod is DepreciationMethods.Declining) warnings.Add("Wartości niematerialnych nie amortyzuje się metodą degresywną (art. 22m).");
            if (terms.Factor != 1) warnings.Add("Dla wartości niematerialnych nie stosuje się współczynników (art. 22m).");
            if (terms.Method is DepreciationMethods.None or DepreciationMethods.OneOff || terms.YearlyRate is not > 0) return;
            if (data.IntangibleKind is null)
            {
                info.Add("Wybierz rodzaj wartości niematerialnej — od niego zależy najkrótszy okres amortyzacji.");
                return;
            }
            var least = rules?.Constant(data.IntangibleKind switch { IntangibleKinds.Licence => AssetRules.LicenceMonths, IntangibleKinds.Development => AssetRules.DevelopmentMonths, _ => AssetRules.OtherIntangibleMonths });
            if (least is { } min && terms.YearlyRate > 1200m / min) warnings.Add($"Najkrótszy okres amortyzacji tej wartości to {Number(min)} miesięcy (art. 22m ust. 1).");
            if (!ReferenceEquals(terms, data.Terms![0]) && terms.YearlyRate != data.Terms[0].YearlyRate) warnings.Add("Stawkę wartości niematerialnej ustala się na cały okres amortyzacji (art. 22m ust. 3).");
        }

        void CheckOneOff(AssetTerms terms, TaxRuleSet? rules, int group)
        {
            var amount = terms.OneOffAmount ?? value;
            var period = terms.OneOffPeriod ?? entry ?? 0;
            if (amount > value) warnings.Add("Odpis jednorazowy jest większy od wartości początkowej.");
            if (period < entry) warnings.Add("Odpis jednorazowy jest przed wprowadzeniem do ewidencji.");
            if (terms.OneOffLimit is not { } kind)
            {
                warnings.Add("Wybierz podstawę odpisu jednorazowego — od niej zależy limit.");
                return;
            }
            if (kind == OneOffLimits.LowValue)
            {
                if (rules?.Constant(AssetRules.LowValue) is { } low && value > low) warnings.Add($"Wartość początkowa jest większa niż {Zl(low)} — odpis jednorazowy z art. 22f ust. 3 nie przysługuje.");
                if (entry is { } e && period > TablePeriods.Shift(e, 1)) warnings.Add("Odpis z art. 22f ust. 3 robi się w miesiącu oddania do używania albo w następnym.");
                return;
            }
            if (entry is { } x && period / 100 != x / 100) warnings.Add("Odpis jednorazowy jest możliwy tylko w roku wprowadzenia środka do ewidencji (art. 22k ust. 7 i 14).");
            if (kind == OneOffLimits.DeMinimis)
            {
                if (data.Status != AssetStatuses.FixedAsset || group is >= 0 and < 3 || IsCar(data)) warnings.Add("Odpis z art. 22k ust. 7 jest dla środków z grup 3–8 bez samochodów osobowych.");
                info.Add("Odpis z art. 22k ust. 7 to pomoc de minimis — dla małego podatnika albo w roku rozpoczęcia działalności; sprawdź limit pomocy i zaświadczenie.");
            }
            else
            {
                if (data.Status != AssetStatuses.FixedAsset || group is >= 0 and not (3 or 4 or 5 or 6 or 8)) warnings.Add("Odpis z art. 22k ust. 14 jest dla środków z grup 3–6 i 8.");
                if (!data.IsNew) warnings.Add("Odpis z art. 22k ust. 14 jest dla środków fabrycznie nowych — zaznacz to na karcie.");
                if (rules?.Constant(AssetRules.NewAssetsMinimum) is { } minimum && value < minimum)
                {
                    if (rules.Constant(AssetRules.NewAssetsSingleMinimum) is { } single && value <= single) warnings.Add($"Wartość nowego środka musi być większa niż {Zl(single)} (art. 22k ust. 15 pkt 2).");
                    else info.Add($"Wartość poniżej {Zl(minimum)}: potrzebne są co najmniej dwa nowe środki nabyte w tym roku, razem za {Zl(minimum)} lub więcej (art. 22k ust. 15 pkt 2).");
                }
            }
            var yearRules = context.Book.For(AssetRules.Form, period);
            if (yearRules?.Constant(OneOffLimits.Parameter(kind)!) is not { } limit)
            {
                warnings.Add($"Reguły na {period / 100} r. nie mają limitu: {OneOffLimits.Label(kind)} — sprawdź go samodzielnie albo dodaj zestaw.");
                return;
            }
            var used = context.OneOffUsed(kind, period / 100);
            if (used + amount > limit) warnings.Add($"Odpisy jednorazowe {period / 100} r. przekroczą limit {Zl(limit)}: inne środki {Zl(used)}, ten {Zl(amount)}. Zmniejsz kwotę odpisu.");
            else info.Add($"Limit odpisów jednorazowych {period / 100} r.: {Zl(limit)}, po tym odpisie zostanie {Zl(limit - used - amount)}. Limit wykorzystany w innej firmie odejmij samodzielnie.");
        }

        // Ulepszenie podnosi wartość, gdy wydatki roku przekraczają próg (art. 22g ust. 17).
        void CheckImprovements()
        {
            foreach (var year in events.Where(x => x.Kind == AssetEventKinds.Improvement && x.Date is not null).GroupBy(x => x.Date!.Value.Year))
                if ((context.Book.For(AssetRules.Form, year.Key * 100 + 12) ?? set)?.Constant(AssetRules.Improvement) is { } threshold && year.Sum(x => x.Amount ?? 0) is var sum && sum <= threshold)
                    warnings.Add($"Ulepszenia w {year.Key} r. to {Zl(sum)}. Do {Zl(threshold)} rocznie są kosztem od razu i nie zwiększają wartości początkowej (art. 22g ust. 17).");
        }
    }
}
