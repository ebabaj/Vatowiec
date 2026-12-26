using Vatowiec.SharedContracts;

namespace Vatowiec.Core.Application;

public static partial class TaxReturnCalculator
{
    // PIT-36L (21) — podatek liniowy.
    private static TaxReturnResult Linear(TaxReturnSheet s, TaxReturnLedger x)
    {
        const string B = TaxReturnSchema.Business + ":", O = TaxReturnSchema.Reliefs + ":";
        Correction(s, 7);
        s.Book(17, x.IsQuarterly ? 1 : null);
        s.Book(18, x.IsSimplified ? 1 : null);
        Business(s, x);
        Reliefs(s, false);

        // Dochód i strata.
        s.Set(28, s[B + "P_30"], x.HasLedger);
        s.Set(29, s[B + "P_31"], x.HasLedger);
        s.Set(30, s[B + "P_32"]);
        s.Set(31, s[B + "P_33"]);
        var income = s[30] + s[35];

        // Odliczenia od dochodu: razem najwyżej tyle, ile dochodu.
        s.Book(39, Math.Min(x.Loss, income), LossNote(x.Loss, income, "dochodu"));
        if (s[39] > 0) s.Suggest("P_38", "pozarolnicza działalność gospodarcza");
        s.Book(40, Math.Min(x.Social, Over(income - s[39])), x.Social > income - s[39] ? $"Zapłacone składki to {Money(x.Social)}; odlicza się je najwyżej do wysokości dochodu." : null);
        s.Book(41, Math.Min(x.Health, Over(income - s[39] - s[40])));
        s.Set(42, s[O + "P_42"]);
        var deductions = Range(39, 49).Sum(n => s[n]);
        if (deductions > income) s.Error($"Odliczenia ({Money(deductions)}) są większe niż dochód ({Money(income)}). Zmniejsz je — niewykorzystaną część niektórych ulg odlicza się w kolejnych latach.");
        s.Set(50, Over(income - deductions), true);
        if (s[51] > 0) s.Suggest(52, s[51]);

        // Strata po zmniejszeniach i niezapłacone faktury: przy stracie zmieniają stratę, bez niej — podstawę.
        s.Set(55, s[31] > 0 ? s[31] - s[53] : null);
        var loss = s[55] > 0;
        if (loss)
        {
            s.Book(57, x.UnpaidDecrease);
            s.Book(59, x.UnpaidIncrease);
        }
        else
        {
            s.Book(68, x.UnpaidIncrease);
            s.Set(57, (decimal?)null, note: "Tylko gdy jest strata.");
            s.Set(59, (decimal?)null, note: "Tylko gdy jest strata.");
        }
        s.Set(58, loss ? s[55] + s[57] : null);
        s.Set(60, loss ? Over(s[58] - s[59]) : null);
        s.Set(61, loss ? Over(s[59] - s[58]) : null);
        s.Set(67, s[50] + s[52] + s[61] + s[66], true);
        if (!loss) Decrease(s, 69, x.UnpaidDecrease, s[67] + s[68]);
        s.Set(70, Over(s[67] + s[68] - s[69]), true);
        if (s[71] > s[70]) s.Error($"Pozycja {s.Label("P_71")}: najwyżej {Money(s[70])}.");
        s.Set(72, Over(s[70] - s[71]), true);
        s.Set(73, Zloty(s[72]), true);

        // Podatek.
        s.Set(74, AnnualTax(s, x, s[73]), true);
        s.Set(78, Over(s[74] + s[76] - s[77]), true);
        s.Set(79, Relief(s, O + "P_57", s[78]));
        s.Set(80, s[78] - s[79], true);
        s.Set(81, Zloty(s[80]), true);

        // Zaliczki i wynik.
        Months(s, x.Due, (85, 109), "zaliczka należna");
        s.Set(115, MonthSum(s, (85, 109)));
        s.Set(32, s[115]);
        s.Set(82, s[32] + s[37]);
        Months(s, x.Paid?.Select(v => (decimal?)v).ToArray(), (103, 130), "zaliczka zapłacona");
        s.Set(136, MonthSum(s, (103, 130)));
        Opening(s, x);
        s.Set(137, s[136]);
        Choice(s, 83, 84, s[81] - s[82]);
        s.Set(142, Zloty(Over(s[140] - s[141])));
        var result = s[81] + s[139] + s[142] - s[137];
        Choice(s, 145, 146, result);

        Charity(s, 172, 173, s[81]);
        Contact(s, x, 176, 177);
        s.Set(178, s.Value(B + "P_30") is null ? null : 1);
        s.Set(185, s.HasEntered(O) ? 1 : null);
        Account(s, "P_192_1", "P_191");
        Compare(s, x, s[81]);
        return new(s, s[81], Over(result), Over(-result));
    }

    private static string LossNote(decimal loss, decimal most, string what) => "Z odliczeń strat wpisanych w programie."
        + (loss > most ? $" Wpisano {Money(loss)}; odlicza się najwyżej do wysokości {what}, a resztę w kolejnych latach." : "");

    private static decimal AnnualTax(TaxReturnSheet s, TaxReturnLedger x, decimal taxBase)
    {
        if (x.Rules is not { } rules) { s.Error($"Nie ma reguł podatkowych na {x.Year} r. — dodaj zestaw (Ustawienia instalacji → Reguły podatkowe)."); return 0; }
        var problems = new List<string>();
        var tax = Cents(IncomeTaxCalculator.AnnualTax(rules, taxBase, problems));
        foreach (var problem in problems) s.Error(problem);
        return tax;
    }

    // Zmniejszenie za niezapłacone faktury najwyżej do wysokości podstawy; reszta przechodzi na następne lata (art. 26i ust. 9 ustawy o PIT, art. 11 ust. 5 ustawy o ryczałcie).
    private static void Decrease(TaxReturnSheet s, int position, decimal requested, decimal most)
    {
        s.Book(position, Math.Min(requested, Over(most)));
        if (requested > most) s.Warn($"Niezapłacone faktury zmniejszają podstawę najwyżej do zera. {Money(requested - Over(most))} przechodzi na następne lata — wpiszesz tę kwotę w zeznaniu za kolejny rok.");
        if (s[position] > Over(most)) s.Error($"Pozycja {s.Label("P_" + position)}: najwyżej {Money(Over(most))}.");
    }

    // Odliczenie od podatku z PIT/O najwyżej do wysokości podatku.
    private static decimal Relief(TaxReturnSheet s, string key, decimal most)
    {
        if (s[key] > most) s.Warn($"Odliczenia od podatku w PIT/O ({Money(s[key])}) są większe niż podatek ({Money(most)}) — w zeznaniu odliczono tyle, ile podatku.");
        return Math.Min(s[key], most);
    }

    // Do zapłaty albo nadpłata: wzór wymaga dokładnie jednej z pozycji.
    private static void Choice(TaxReturnSheet s, int positive, int negative, decimal value)
    {
        s.Set(positive, value >= 0 ? value : null, true);
        s.Set(negative, value < 0 ? -value : null, true);
    }

    private static void Opening(TaxReturnSheet s, TaxReturnLedger x)
    {
        if (x.OpeningAdvance != 0) s.Warn($"Zaliczki należne sprzed pracy w programie to razem {Money(x.OpeningAdvance)}. Program nie zna ich podziału na miesiące — dopisz w zeznaniu kwoty należne i zapłacone w tych miesiącach.");
    }
}
