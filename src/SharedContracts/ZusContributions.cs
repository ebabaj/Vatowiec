namespace Vatowiec.SharedContracts;

// Kwota składki właściciela do podpowiedzi: rodzaj (SocialContributionKinds), nazwa dla użytkownika i kwota za miesiąc.
public sealed record ZusContribution(string Code, string Kind, string Label, decimal Amount);

// ADR-081 §2.3a: ryczałtowe kwoty składek ZUS właściciela — jedyne miejsce w programie. Program je tylko podpowiada, zatwierdza użytkownik.
// Podstawy: 60% prognozowanego przeciętnego wynagrodzenia (art. 18 ust. 8 ustawy o systemie ubezpieczeń społecznych, Dz.U. 2026 poz. 1474), 30% minimalnego
// wynagrodzenia (art. 18a), składka zdrowotna 9% — ryczałt według progów przychodu (art. 81 ust. 2f ustawy o świadczeniach opieki zdrowotnej, Dz.U. 2025
// poz. 1461), skala i podatek liniowy co najmniej od minimalnego wynagrodzenia z 1 lutego (ust. 2d; w roku składkowym 2025 od 75%).
// Miesiąc bez ogłoszonych kwot nie ma podpowiedzi — nigdy kwoty z innego roku. Funduszu Pracy tu nie ma: nie odlicza się go jak składek (ADR-081 §2.3).
public static class ZusContributions
{
    public const int DueDay = 20; // art. 47 ust. 1 pkt 4: do 20. dnia następnego miesiąca

    public const string FullSick = "FullSick", Full = "Full", ReducedSick = "ReducedSick", Reduced = "Reduced";
    public const string LumpSumLow = "LumpSumLow", LumpSumMiddle = "LumpSumMiddle", LumpSumHigh = "LumpSumHigh", IncomeMinimum = "IncomeMinimum";

    // Forecast — prognozowane przeciętne wynagrodzenie, Minimum — minimalne wynagrodzenie od 1 stycznia, Enterprise — przeciętne wynagrodzenie
    // w sektorze przedsiębiorstw z zyskiem w IV kwartale poprzedniego roku (ogłaszane w styczniu).
    private sealed record Rates(int Year, decimal Forecast, decimal Minimum, decimal? Enterprise, decimal IncomeShare = 1m);
    private static readonly Rates[] All = [
        new(2025, 8673m, 4666m, 8549.18m, 0.75m), // M.P. 2024 poz. 1051; Dz.U. 2024 poz. 1362; M.P. 2025 poz. 84
        new(2026, 9420m, 4806m, 9228.64m),        // M.P. 2025 poz. 1206; Dz.U. 2025 poz. 1242; M.P. 2026 poz. 117
        new(2027, 10033m, 4950m, null)];          // M.P. 2026 poz. 1098; Dz.U. 2026 poz. 1213; IV kwartał 2026 r. — ogłoszenie w styczniu 2027 r.

    private static decimal Round(decimal value) => decimal.Round(value, 2, MidpointRounding.AwayFromZero);

    // Emerytalna 19,52%, rentowe 8%, wypadkowa 1,67% (do 9 ubezpieczonych), chorobowa 2,45% — każda zaokrąglona osobno, jak w deklaracji ZUS.
    private static decimal Social(decimal basis, bool sick) =>
        Round(basis * 0.1952m) + Round(basis * 0.08m) + Round(basis * 0.0167m) + (sick ? Round(basis * 0.0245m) : 0m);

    private static decimal Health(decimal basis) => Round(Round(basis) * 0.09m);

    public static ZusContribution[] For(int period, string? kind)
    {
        if (!ClosedPeriodAreas.IsPeriod(period)) return [];
        var year = All.FirstOrDefault(x => x.Year == period / 100);
        if (kind == SocialContributionKinds.Social)
        {
            if (year is null) return [];
            decimal full = Round(year.Forecast * 0.6m), reduced = Round(year.Minimum * 0.3m);
            return [
                new(FullSick, kind, "Pełne, z chorobowym", Social(full, true)), new(Full, kind, "Pełne, bez chorobowego", Social(full, false)),
                new(ReducedSick, kind, "Preferencyjne, z chorobowym", Social(reduced, true)), new(Reduced, kind, "Preferencyjne, bez chorobowego", Social(reduced, false))];
        }
        if (kind != SocialContributionKinds.Health) return [];
        var result = new List<ZusContribution>();
        if (year?.Enterprise is { } average)
            result.AddRange([
                new(LumpSumLow, kind, "Ryczałt, przychód do 60 000 zł", Health(average * 0.6m)),
                new(LumpSumMiddle, kind, "Ryczałt, przychód 60 000–300 000 zł", Health(average)),
                new(LumpSumHigh, kind, "Ryczałt, przychód ponad 300 000 zł", Health(average * 1.8m))]);
        // Rok składkowy skali i podatku liniowego: od 1 lutego do 31 stycznia.
        var contributionYear = period % 100 == 1 ? period / 100 - 1 : period / 100;
        if (All.FirstOrDefault(x => x.Year == contributionYear) is { } income)
            result.Add(new(IncomeMinimum, kind, "Skala albo liniowy, najniższa", Health(income.Minimum * income.IncomeShare)));
        return [.. result];
    }

    public static ZusContribution? Find(int period, string? kind, decimal amount) => For(period, kind).FirstOrDefault(x => x.Amount == amount);

    public static int Next(int period) => period % 100 == 12 ? period + 89 : period + 1;

    // Termin zapłaty składki za miesiąc, przesunięty z dnia wolnego na roboczy.
    public static DateOnly Due(int period) => PolishHolidays.NextWorkingDay(new(Next(period) / 100, Next(period) % 100, DueDay));

    // Data zapłaty tej samej składki za inny miesiąc: zapłacona w terminie — termin nowego miesiąca, inaczej ten sam dzień miesiąca.
    public static DateOnly MovePayment(int period, DateOnly paidOn, int target) => paidOn == Due(period) ? Due(target)
        : paidOn.AddMonths((target / 100 - period / 100) * 12 + target % 100 - period % 100);
}
