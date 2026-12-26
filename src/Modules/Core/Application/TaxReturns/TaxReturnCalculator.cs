using Vatowiec.SharedContracts;

namespace Vatowiec.Core.Application;

public sealed record TaxReturnResult(TaxReturnSheet Sheet, decimal? Tax, decimal? ToPay, decimal? Overpaid);

// ADR-103 §4: zeznanie roczne z danych ksiąg i wpisów użytkownika. Jedyne miejsce obliczenia; bez bazy i daty bieżącej. Kolejność działań i numery pozycji
// według formularzy MF PIT-36L (21), PIT-28 (28), PIT-36 (32) i załączników PIT/B (23), PIT/O (31), PIT-28/B (20).
public static partial class TaxReturnCalculator
{
    public static TaxReturnResult Calculate(string form, TaxReturnLedger ledger, IReadOnlyDictionary<string, string> entered, bool isCorrection = false)
    {
        var sheet = new TaxReturnSheet(TaxReturnSchema.For(form), entered);
        foreach (var x in ledger.Problems) sheet.Error(x);
        foreach (var x in ledger.Notes) sheet.Warn(x);
        Person(sheet, ledger, isCorrection);
        return form switch
        {
            TaxReturnForms.Linear => Linear(sheet, ledger),
            TaxReturnForms.LumpSum => LumpSum(sheet, ledger),
            _ => Scale(sheet, ledger)
        };
    }

    private static decimal Cents(decimal x) => TaxStepRunner.Cents(x);
    private static decimal Zloty(decimal x) => IncomeTaxRules.RoundZloty(x);
    private static decimal Over(decimal x) => Math.Max(0, x);
    private static string Money(decimal x) => TaxStepRunner.Money(x);
    private static decimal Sum(TaxReturnSheet s, params int[] positions) => positions.Sum(x => s[x]);
    private static int[] Range(int from, int to) => [.. Enumerable.Range(from, to - from + 1)];

    // --- Podatnik i kontakt ---

    private static void Person(TaxReturnSheet s, TaxReturnLedger ledger, bool isCorrection)
    {
        const string Self = "Podmiot1.OsobaFizyczna.", Home = "Podmiot1.AdresZamieszkania.AdresPol.";
        var x = ledger.Person;
        s.Set("Naglowek.CelZlozenia", isCorrection ? "2" : "1");
        s.Book("Naglowek.KodUrzedu", x.TaxOfficeCode, x.TaxOfficeCode is null ? "Wybierz urząd w kontakcie „Właściciel” na karcie Twojej firmy albo wpisz jego kod tutaj." : null);
        s.Book(Self + "NIP", x.TaxId, x.TaxId is null ? "Wpisz NIP w kontakcie „Właściciel” na karcie Twojej firmy. Zeznanie przedsiębiorcy podpisuje się numerem NIP." : null);
        s.Book(Self + "ImiePierwsze", x.FirstName);
        s.Book(Self + "Nazwisko", x.LastName);
        s.Book(Self + "DataUrodzenia", x.BirthDate is { } day ? JpkSubject.Date(day) : null);
        if (s.Has(Self + "PESEL")) s.Set(Self + "PESEL", (string?)null, "Przedsiębiorca podaje NIP.");
        if (!s.Has(Home + "Miejscowosc")) return;
        var home = x.Address;
        if (home.CountryCode is null or "" or "PL")
        {
            s.Book(Home + "Ulica", home.Street);
            s.Book(Home + "NrDomu", home.BuildingNo);
            s.Book(Home + "NrLokalu", home.ApartmentNo);
            s.Book(Home + "Miejscowosc", home.City);
            s.Book(Home + "KodPocztowy", home.PostalCode);
        }
    }

    private static void Contact(TaxReturnSheet s, TaxReturnLedger ledger, int phone, int email)
    {
        s.Book($"P_{phone}", ledger.Person.Phone is { Length: <= 16 } number ? number : null);
        s.Book($"P_{email}", ledger.Person.Email);
    }

    private static void Correction(TaxReturnSheet s, int kind)
    {
        if (s.Value("Naglowek.CelZlozenia") == "2")
        {
            if (s.Value($"P_{kind}") is null) s.Require($"P_{kind}");
            return;
        }
        s.Set($"P_{kind}", (string?)null, "Tylko w korekcie zeznania.");
        s.Set($"{TaxReturnSchema.Reasons}:P_13", (string?)null, "Tylko w korekcie zeznania.");
    }

    // 1,5% podatku dla organizacji pożytku: kwota w dół do pełnych dziesiątek groszy, najwyżej 1,5% podatku należnego.
    private static void Charity(TaxReturnSheet s, int krs, int amount, decimal tax)
    {
        var most = Math.Floor(tax * 0.015m * 10) / 10;
        if (s.Value($"P_{krs}") is null)
        {
            if (s.IsEntered($"P_{amount}")) s.Require($"P_{krs}", " albo usuń kwotę dla organizacji");
            return;
        }
        s.Suggest(amount, most, "1,5% podatku należnego, zaokrąglone w dół do pełnych dziesiątek groszy.");
        if (s[amount] > most) s.Error($"Pozycja {s.Label($"P_{amount}")}: najwyżej {Money(most)}.");
    }

    private static void Account(TaxReturnSheet s, string number, string currency)
    {
        if (s.Value(number) is null && s.Value(currency) is not null) s.Require(number, " albo usuń walutę rachunku");
    }

    // Porównanie z zaliczkami: te same dane powinny dać ten sam podatek; różnicę wyjaśniają zwykle ulgi wpisane tylko w zeznaniu.
    private static void Compare(TaxReturnSheet s, TaxReturnLedger ledger, decimal tax)
    {
        if (ledger.AdvanceTax is { } advance && advance != tax)
            s.Warn($"Podatek w zeznaniu to {Money(tax)}, a w rozliczeniu grudnia {Money(advance)}. Różnica jest w porządku, gdy w zeznaniu są ulgi, dochody albo korekty, których nie było w zaliczkach.");
        if (ledger.OtherDeduction > 0 && !s.HasEntered(TaxReturnSchema.Reliefs + ":") && ledger.HasLedger)
            s.Warn($"W zaliczkach jest „inne odliczenie” {Money(ledger.OtherDeduction)}. Zeznanie wymaga wskazania ulgi — wpisz ją w załączniku PIT/O albo w odliczeniach.");
    }

    // --- Miesiące zaliczek ---

    // First — pozycje stycznia i lipca (formularz łamie rok na dwie części po sześć miesięcy).
    private static void Months(TaxReturnSheet s, decimal?[]? amounts, (int January, int July) first, string what)
    {
        for (var month = 1; month <= 12; month++)
        {
            var position = month <= 6 ? first.January + month - 1 : first.July + month - 7;
            var amount = amounts?[month - 1];
            s.Book(position, amount, amounts is not null && amount is null ? $"Program nie ustalił kwoty ({what}) — sprawdź uwagi do tego okresu w zaliczkach albo wpisz ją tutaj." : null);
        }
    }

    private static decimal MonthSum(TaxReturnSheet s, (int January, int July) first) => Range(first.January, first.January + 5).Concat(Range(first.July, first.July + 5)).Sum(x => s[x]);

    // --- Załącznik PIT/B: przychody i koszty z działalności ---

    private static void Business(TaxReturnSheet s, TaxReturnLedger x)
    {
        const string B = TaxReturnSchema.Business + ":", List = B + "P_C";
        var (revenue, costs) = (x.OwnRevenue + x.OpeningRevenue, x.OwnCosts + x.OpeningCosts);
        string[] firm = x.Firm.IsSole ? [B + "P_7", B + "P_8"] : [List + "[1].P_C15", List + "[1].P_C17"];
        if (x.HasLedger)
        {
            if ((costs < 0 || x.FirmCosts < 0) && !firm.All(s.IsEntered))
                s.Error("Różnica remanentów jest większa niż koszty roku. Wpisz przychód i koszty w załączniku PIT/B samodzielnie.");
            var opening = x.OpeningRevenue + x.OpeningCosts != 0 ? $"W tym dane sprzed pracy w programie: przychód {Money(x.OpeningRevenue)}, koszty {Money(x.OpeningCosts)}." : null;
            if (x.Firm.IsSole)
            {
                s.Book(firm[0], revenue, opening);
                s.Book(firm[1], Over(costs), opening);
            }
            else
            {
                s.Book(List + "[1].P_C11", x.Firm.Name);
                s.Book(List + "[1].P_C12", x.Firm.SharePercent, x.Firm.SharePercent is null ? "Udział zmienił się w ciągu roku — wpisz go według umowy spółki." : null);
                s.Book(List + "[1].P_C13", x.Firm.TaxId);
                // Kwoty sprzed pracy w programie są zapisane tylko dla wspólnika, więc sumy spółki program nie zna.
                s.Book(List + "[1].P_C14", opening is null ? x.FirmRevenue : null, opening is null ? null : "Dopisz przychód spółki sprzed pracy w programie.");
                s.Book(List + "[1].P_C16", opening is null ? Over(x.FirmCosts) : null, opening is null ? null : "Dopisz koszty spółki sprzed pracy w programie.");
                s.Book(firm[0], revenue, opening);
                s.Book(firm[1], Over(costs), opening);
            }
        }
        var rows = s.Rows(List);
        foreach (var row in rows)
        {
            decimal C(int n) => s[$"{List}[{row}].P_C{n}"];
            void Result(int n, decimal value) => s.Set($"{List}[{row}].P_C{n}", Over(value));
            Result(18, C(14) - C(16));
            Result(20, C(16) - C(14));
            Result(19, C(15) - C(17));
            Result(21, C(17) - C(15));
        }
        Income(s, B, 7, 8, 9, 10);
        s.Set(B + "P_22", rows.Sum(x => s[$"{List}[{x}].P_C15"]));
        s.Set(B + "P_23", rows.Sum(x => s[$"{List}[{x}].P_C17"]));
        Income(s, B, 22, 23, 24, 25);
        s.Set(B + "P_30", s[B + "P_7"] + s[B + "P_22"], x.HasLedger);
        s.Set(B + "P_31", s[B + "P_8"] + s[B + "P_23"], x.HasLedger);
        Income(s, B, 30, 31, 32, 33);

        var (all, spent) = (revenue + x.OtherRevenue, Over(costs) + x.OtherCosts);
        if (!x.HasLedger || (s[B + "P_30"] == all && s[B + "P_31"] == spent)) return;
        if (firm.Any(s.IsEntered))
            s.Warn($"Przychody i koszty w PIT/B ({Money(s[B + "P_30"])} i {Money(s[B + "P_31"])}) są inne niż w zaliczkach ({Money(all)} i {Money(spent)}).");
        else if (x.OtherRevenue != 0 || x.OtherCosts != 0)
            s.Error($"Zaliczki obejmują też działalność poza tą firmą: przychód {Money(x.OtherRevenue)}, koszty {Money(x.OtherCosts)}. Dopisz ją w załączniku PIT/B — własną działalność w pozycjach 7 i 8 (razem z tą firmą), a spółkę w kolejnym wierszu części ze spółkami.");
        else s.Warn($"W PIT/B dopisano działalność, której nie ma w zaliczkach: przychód razem {Money(s[B + "P_30"])}, w zaliczkach {Money(all)}.");
    }

    // Dochód albo strata: przychód minus koszty. Jedną z dwóch pozycji wzór każe podać, gdy są przychody lub koszty.
    private static void Income(TaxReturnSheet s, string prefix, int revenue, int costs, int income, int loss)
    {
        var difference = s[$"{prefix}P_{revenue}"] - s[$"{prefix}P_{costs}"];
        var any = s.Value($"{prefix}P_{revenue}") is not null || s.Value($"{prefix}P_{costs}") is not null;
        s.Set($"{prefix}P_{income}", difference >= 0 && any ? difference : null, true);
        s.Set($"{prefix}P_{loss}", difference < 0 ? -difference : null, true);
    }

    // --- Załącznik PIT/O: ulgi ---

    private static void Reliefs(TaxReturnSheet s, bool spouse)
    {
        const string O = TaxReturnSchema.Reliefs + ":";
        var used = s.HasEntered(O);
        decimal All(IEnumerable<int> positions) => positions.Sum(x => s[$"{O}P_{x}"]);
        for (var second = 0; second <= (spouse ? 1 : 0); second++)
        {
            s.Set($"{O}P_{42 + second}", All(Enumerable.Range(0, 14).Select(x => 11 + 2 * x + second)) + All([40 + second]));
            s.Set($"{O}P_{63 + second}", All([59 + second, 61 + second]));
        }
        if (!spouse) s.Set(O + "P_57", used ? All([44, 46, 52, 55]) : null, used);
        if (s.HasEntered(O + "P_D[") == false && All(Enumerable.Range(11, 12)) > 0) s.Error("Załącznik PIT/O: dopisz, komu przekazano darowizny (nazwa, numer, kwota).");
        if (All([63, 64]) > 0) s.Warn("PIT/O zawiera doliczenia do dochodu. Dopisz je także w zeznaniu, w zwiększeniach podstawy — program sam ich tam nie przenosi.");
        if (used) Copy(s, "Podmiot1", O);
        if (used && spouse && (SpouseReliefs.Any(x => s[$"{O}P_{x}"] != 0) || s.Rows(O + "P_D").Any(x => s[$"{O}P_D[{x}].P_D6"] != 0)
            || s.Rows(O + "P_E").Any(x => s[$"{O}P_E[{x}].P_E6"] + s[$"{O}P_E[{x}].P_E8"] + s[$"{O}P_E[{x}].P_E10"] != 0))) Copy(s, "Podmiot2", O);
    }

    private static readonly int[] SpouseReliefs = [12, 14, 16, 18, 20, 22, 24, 26, 28, 30, 32, 34, 36, 38, 41, 45, 47, 51, 53, 56, 60, 62];

    // Dane podatnika albo małżonka powtórzone w załączniku.
    private static void Copy(TaxReturnSheet s, string who, string attachment)
    {
        foreach (var name in new[] { "NIP", "PESEL", "ImiePierwsze", "Nazwisko", "DataUrodzenia" })
            if (s.Has($"{attachment}{who}.{name}")) s.Set($"{attachment}{who}.{name}", s.Has($"{who}.OsobaFizyczna.{name}") ? s.Value($"{who}.OsobaFizyczna.{name}") : null);
    }
}
