using Vatowiec.SharedContracts;

namespace Vatowiec.Core.Application;

// Zmiana wartości początkowej od miesiąca (ulepszenie, odłączenie części, korekta) i miesiące bez odpisów (To puste — do odwołania).
public sealed record DepreciationChange(int FromPeriod, decimal Amount);
public sealed record DepreciationPause(int FromPeriod, int? ToPeriod);

// Zapisany odpis: Period — miesiąc (przy stanie początkowym ostatni miesiąc okresu, którego dotyczy suma).
public sealed record DepreciationBooked(int Period, string Kind, decimal Amount, decimal Cost);

public sealed record DepreciationEnd(int Period, string Kind, bool ResidualExcluded = false);

// NotCost — miesiące, w których odpis nie jest kosztem (ryczałt). CarLimit — najwyższa wartość samochodu, od której odpis jest kosztem; Subsidy — część wartości sfinansowana dotacją (odpis od niej nie jest kosztem).
public sealed record DepreciationInput(int EntryPeriod, decimal InitialValue, AssetTerms[] Terms, DepreciationChange[]? Changes = null, DepreciationPause[]? Pauses = null,
    DepreciationBooked[]? Booked = null, DepreciationEnd? End = null, decimal? CarLimit = null, decimal Subsidy = 0, Func<int, bool>? NotCost = null);

// ADR-087 §4: plan odpisów amortyzacyjnych — jedno miejsce obliczeń dla karty, odpisów miesiąca, wydruków i JPK_ST. Zatwierdzone odpisy są
// przyjmowane takie, jak zapisano; program liczy dalej od ich sumy, a różnicę do zasad z karty podaje osobno.
public static class DepreciationCalculator
{
    private const int MaxMonths = 1200;
    private static decimal Round(decimal x) => decimal.Round(x, 2, MidpointRounding.AwayFromZero);
    private static int Next(int period) => TablePeriods.Shift(period, 1);

    public static AssetPlan Calculate(DepreciationInput input)
    {
        var booked = input.Booked ?? [];
        // Zasady sprawdza się raz: bez nich nie ma kwot, program niczego nie przyjmuje za użytkownika.
        if (Problems(input) is { Length: > 0 } problems) return new(BookedRows(input, booked), problems, []);
        var actual = Run(input, booked);
        var regular = booked.Where(x => x.Kind is not AssetWriteOffKinds.Residual).ToArray();
        if (regular.Length == 0) return actual;
        // Ile należało odpisać według zasad do ostatniego zapisanego miesiąca. Stan początkowy przyjmuje się bez sprawdzania (§3.1).
        var opening = booked.Where(x => x.Kind == AssetWriteOffKinds.Opening).ToArray();
        // Korekta nie jest ratą: nie przesuwa granicy, do której odpisy powinny być zrobione.
        var last = LastInstallment(regular);
        var expected = Run(input, opening).Rows.Where(x => x.Period <= last && x.Kind != AssetWriteOffKinds.Residual).ToArray();
        return actual with { Difference = expected.Sum(x => x.Amount) - regular.Sum(x => x.Amount), CostDifference = expected.Sum(x => x.Cost) - regular.Sum(x => x.Cost) };
    }

    private static int LastInstallment(DepreciationBooked[] booked) => booked.Where(x => x.Kind != AssetWriteOffKinds.Correction).Select(x => x.Period).DefaultIfEmpty(0).Max();

    private static string[] Problems(DepreciationInput input)
    {
        var problems = new List<string>();
        if (input.InitialValue <= 0) problems.Add("Uzupełnij wartość początkową.");
        if (input.Terms.Length == 0) problems.Add("Wybierz metodę amortyzacji.");
        foreach (var x in input.Terms)
        {
            var method = x.Method == DepreciationMethods.OneOff && Rest(input, x) > 0 ? x.RestMethod : x.Method;
            if (x.Method == DepreciationMethods.OneOff && method is null) problems.Add("Wybierz metodę dla reszty wartości po odpisie jednorazowym.");
            if (method is DepreciationMethods.Linear or DepreciationMethods.Declining && x.Rate is not > 0) problems.Add("Podaj stawkę amortyzacji.");
            if (method == DepreciationMethods.Individual && x.Months is not > 0) problems.Add("Podaj liczbę miesięcy amortyzacji.");
        }
        return [.. problems.Distinct()];
    }

    private static decimal Rest(DepreciationInput input, AssetTerms x) => input.InitialValue - (x.OneOffAmount ?? input.InitialValue);

    private static AssetPlanRow[] BookedRows(DepreciationInput input, DepreciationBooked[] booked)
    {
        var total = 0m;
        return [.. booked.OrderBy(x => x.Period).Select(x => new AssetPlanRow(x.Period, x.Kind, x.Amount, x.Cost, true, Value(input, x.Period), total += x.Amount))];
    }

    private static decimal Value(DepreciationInput input, int period) => input.InitialValue + (input.Changes ?? []).Where(x => x.FromPeriod <= period).Sum(x => x.Amount);

    // Część odpisu, która jest kosztem: limit samochodu, dotacja i udział używania w działalności.
    private static decimal CostShare(DepreciationInput input, AssetTerms terms, decimal value)
    {
        var share = terms.BusinessShare / 100;
        if (input.CarLimit is { } limit && value > limit) share *= limit / value;
        if (input.Subsidy > 0 && value > 0) share *= Math.Max(0, value - input.Subsidy) / value;
        return share;
    }

    private static AssetPlan Run(DepreciationInput input, DepreciationBooked[] booked)
    {
        var rows = new List<AssetPlanRow>();
        var info = new List<string>();
        var terms = input.Terms.OrderBy(x => x.FromPeriod).ToArray();
        var byPeriod = booked.GroupBy(x => x.Period).ToDictionary(x => x.Key, x => x.ToArray());
        var lastBooked = booked.Length == 0 ? 0 : booked.Max(x => x.Period);
        var lastInstallment = LastInstallment(booked);
        var first = terms[0];
        var oneOff = first.Method == DepreciationMethods.OneOff ? first.OneOffPeriod ?? input.EntryPeriod : 0;
        decimal total = 0, exactCost = 0, cost = 0, accrued = 0, accruedCost = 0;
        var installments = 0;
        decimal yearStart = 0; // umorzenie na początku roku — podstawa metody degresywnej
        var linear = false; // degresywna przeszła na liniową i już tak zostaje
        var start = Math.Min(input.EntryPeriod, booked.Length == 0 ? input.EntryPeriod : booked.Min(x => x.Period));

        for (var (period, n) = (start, 0); n < MaxMonths; period = Next(period), n++)
        {
            var month = period % 100;
            if (month == 1) yearStart = total;
            var value = Value(input, period);
            var current = terms.LastOrDefault(x => x.FromPeriod <= period) ?? first;
            var share = input.NotCost?.Invoke(period) == true ? 0 : CostShare(input, current, value);

            // Odpis jednorazowy — poza kolejnością rat; reszta wartości od stycznia następnego roku.
            if (period == oneOff && !booked.Any(x => x.Period >= period && x.Kind == AssetWriteOffKinds.Regular) && lastInstallment < period)
                Post(period, AssetWriteOffKinds.Regular, Math.Min(first.OneOffAmount ?? value, value - total), share, value, "odpis jednorazowy");

            // Należny odpis miesiąca.
            var method = current.Method == DepreciationMethods.OneOff ? current.RestMethod : current.Method;
            var starts = first.Method == DepreciationMethods.OneOff ? (oneOff / 100 + 1) * 100 + 1 : Next(input.EntryPeriod);
            var due = 0m;
            if (period >= starts && method is not (null or DepreciationMethods.None) && period <= (input.End?.Period ?? int.MaxValue)
                && current.InSeason(month) && !(input.Pauses ?? []).Any(x => x.FromPeriod <= period && period <= (x.ToPeriod ?? int.MaxValue)))
            {
                var yearly = method == DepreciationMethods.Individual ? value * 12 / current.Months!.Value : value * current.Rate!.Value * current.Factor / 100;
                if (method == DepreciationMethods.Declining)
                {
                    var plain = value * current.Rate!.Value / 100;
                    var firstYear = period / 100 == input.EntryPeriod / 100;
                    var declining = (firstYear ? value : value - yearStart) * current.Rate.Value * current.Factor / 100;
                    if (!firstYear && declining < plain) linear = true;
                    yearly = linear ? plain : declining;
                }
                due = yearly / (current.SeasonFullRate ? current.SeasonMonths : 12);
            }

            if (byPeriod.TryGetValue(period, out var saved))
            {
                foreach (var x in saved)
                {
                    total += x.Amount; cost += x.Cost; exactCost += x.Amount * share;
                    // Zapisany koszt inny niż z zasad (np. ryczałt — odpis bez kosztu) przyjmujemy; wyrównujemy tylko zaokrąglenia.
                    if (Math.Abs(exactCost - cost) > 0.02m) exactCost = cost;
                    if (x.Kind == AssetWriteOffKinds.Regular) installments++;
                    rows.Add(new(period, x.Kind, x.Amount, x.Cost, true, value, total));
                }
            }
            if (period <= lastInstallment)
            {
                // Raty kwartalne i roczne: miesiące bez własnego odpisu czekają na ratę, która już jest zapisana.
                accrued = accruedCost = 0;
                if (period < lastInstallment) continue;
            }
            else
            {
                accrued += due; accruedCost += due * share;
                if (accrued > 0 && (period == input.End?.Period || DepreciationFrequencies.Posts(current.Frequency, month)))
                {
                    installments++;
                    var amount = Math.Min(Round(accrued), value - total);
                    // Grosze z zaokrągleń dołącza się do ostatniej raty zamiast tworzyć dodatkową.
                    if (value - total - amount <= 0.01m * installments) amount = value - total;
                    var ratio = accrued == 0 ? share : accruedCost / accrued;
                    accrued = accruedCost = 0;
                    Post(period, AssetWriteOffKinds.Regular, amount, ratio, value, null);
                }
            }

            if (input.End is { } end && period >= end.Period)
            {
                if (period == end.Period && value - total > 0 && !booked.Any(x => x.Kind == AssetWriteOffKinds.Residual))
                {
                    var left = value - total;
                    var allowed = !AssetEventKinds.ResidualIsCost(end.Kind) || end.ResidualExcluded ? 0
                        // Samochód: wartość do limitu minus odpisy zaliczone do kosztów (art. 24 ust. 2a).
                        : input.CarLimit is { } limit && value > limit ? Math.Clamp(Round(value * share) - cost, 0, left)
                        : Round(left * share);
                    rows.Add(new(period, AssetWriteOffKinds.Residual, left, allowed, false, value, value, AssetEventKinds.Label(end.Kind).ToLowerInvariant()));
                }
                if (period >= lastBooked) break;
            }
            if (value - total <= 0 && period >= lastBooked && period >= (oneOff == 0 ? 0 : oneOff) && !(input.Changes ?? []).Any(x => x.FromPeriod > period)) break;
            if (method is null or DepreciationMethods.None && period >= lastBooked && period > oneOff && input.End is null && !terms.Any(x => x.FromPeriod > period)) break;
            if ((input.Pauses ?? []).Any(x => x.ToPeriod is null && x.FromPeriod <= period) && period >= lastBooked && input.End is null)
            {
                info.Add("Odpisy są wstrzymane do odwołania — wpisz miesiąc wznowienia.");
                break;
            }
        }
        if (input.CarLimit is { } car && Value(input, int.MaxValue) > car && input.Subsidy > 0)
            info.Add("Samochód ponad limit i z dotacją — sprawdź, jaka część odpisu jest kosztem.");
        return new([.. rows], [], [.. info]);

        void Post(int period, string kind, decimal amount, decimal share, decimal value, string? notes)
        {
            if (amount <= 0) return;
            exactCost += amount * share;
            var part = Math.Clamp(Round(exactCost) - cost, 0, amount);
            total += amount; cost += part;
            rows.Add(new(period, kind, amount, part, false, value, total, notes));
        }
    }
}
