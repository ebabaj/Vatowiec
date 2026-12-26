using Vatowiec.SharedContracts;

namespace Vatowiec.Core.Application;

public static partial class TaxReturnCalculator
{
    // PIT-36 (32) — skala podatkowa. Pozycje małżonka obok pozycji podatnika; działalność małżonka jest poza programem.
    private static TaxReturnResult Scale(TaxReturnSheet s, TaxReturnLedger x)
    {
        const string B = TaxReturnSchema.Business + ":", O = TaxReturnSchema.Reliefs + ":";
        Correction(s, 11);
        s.Book(52, x.IsQuarterly ? 1 : null);
        s.Book(54, x.IsSimplified ? 1 : null);
        Business(s, x);
        if (s.Value(B + "P_30") is not null) Copy(s, "Podmiot1", B);

        var joint = s.Value("P_6") == "2";
        if (!joint && s.HasEntered("Podmiot2.")) s.Error("Dane małżonka podaje się tylko przy wspólnym rozliczeniu (pozycja 6, wartość 2).");
        if (joint && !s.HasEntered("Podmiot2.OsobaFizyczna.")) s.Error("Przy wspólnym rozliczeniu podaj dane małżonka: NIP albo PESEL, imię, nazwisko i datę urodzenia.");

        // Dochody podatnika i małżonka według źródeł.
        s.Set(87, s[B + "P_30"], x.HasLedger);
        s.Set(88, s[B + "P_31"], x.HasLedger);
        s.Set(89, s[B + "P_32"]);
        s.Set(90, s[B + "P_33"]);
        foreach (var first in new[] { 77, 98, 105, 112, 116, 120, 124, 139, 160, 167, 174, 178, 182, 186 }) Income(s, "", first, first + 1, first + 2, first + 3);
        s.Set(85, s[84]);
        s.Set(147, s[146]);
        Months(s, x.Due, (310, 334), "zaliczka należna");
        s.Set(340, MonthSum(s, (310, 334)));
        s.Set(91, s[340]);
        s.Set(135, Sum(s, 77, 84, 87, 93, 98, 105, 112, 116, 120, 124));
        s.Set(136, Sum(s, 78, 88, 94, 99, 106, 113, 117, 121, 125));
        s.Set(137, Sum(s, 79, 85, 89, 95, 100, 107, 114, 118, 122, 126));
        s.Set(138, Sum(s, 81, 86, 91, 97, 102, 109, 128));
        s.Set(197, Sum(s, 139, 146, 149, 155, 160, 167, 174, 178, 182, 186));
        s.Set(198, Sum(s, 140, 150, 156, 161, 168, 175, 179, 183, 187));
        s.Set(199, Sum(s, 141, 147, 151, 157, 162, 169, 176, 180, 184, 188));
        s.Set(200, Sum(s, 143, 148, 153, 159, 164, 171, 190));
        if (!joint && Range(139, 196).Any(n => s[n] != 0)) s.Error("Dochody małżonka podaje się tylko przy wspólnym rozliczeniu (pozycja 6, wartość 2).");

        // Straty i składki: najwyżej do wysokości dochodu.
        var income = s[137] + s[201];
        // Stratę z działalności odlicza się tylko od dochodu z działalności (art. 9 ust. 3 ustawy).
        s.Book(206, Math.Min(x.Loss, s[89]), LossNote(x.Loss, s[89], "dochodu z działalności"));
        if (s[206] > 0) s.Suggest("P_205_1", "pozarolnicza działalność gospodarcza");
        s.Book(208, Math.Min(x.Social, Over(income - s[206])), x.Social > income - s[206] ? $"Zapłacone składki to {Money(x.Social)}; odlicza się je najwyżej do wysokości dochodu." : null);
        After(s, 210, income - s[206] - s[208], "Straty i składki podatnika");
        After(s, 211, s[199] + s[202] - s[207] - s[209], "Straty i składki małżonka");

        // Ulgi z PIT/O; ulgę na dzieci odlicza się do wysokości podatku, więc załącznik domyka się po obliczeniu podatku.
        var children = (Own: s.Rows(O + "P_E").Sum(n => s[$"{O}P_E[{n}].P_E7"]), Spouse: s.Rows(O + "P_E").Sum(n => s[$"{O}P_E[{n}].P_E8"]));
        Reliefs(s, true);
        s.Set(212, s[O + "P_42"]);
        s.Set(213, s[O + "P_43"]);
        After(s, 232, s[210] - Range(212, 231).Where(n => n % 2 == 0).Sum(n => s[n]), "Odliczenia podatnika");
        After(s, 233, s[211] - Range(212, 231).Where(n => n % 2 == 1).Sum(n => s[n]), "Odliczenia małżonka");
        for (var n = 0; n <= 1; n++) if (s[238 + n] > 0) s.Suggest(240 + n, s[238 + n]);

        // Niezapłacone faktury: przy stracie zmieniają stratę, bez niej — podstawę.
        s.Set(246, s[90] > 0 ? s[90] - s[242] : null);
        var loss = s[246] > 0;
        if (loss)
        {
            s.Book(250, x.UnpaidDecrease);
            s.Book(254, x.UnpaidIncrease);
        }
        else
        {
            s.Book(282, x.UnpaidIncrease);
            s.Set(250, (decimal?)null, note: "Tylko gdy jest strata z działalności.");
            s.Set(254, (decimal?)null, note: "Tylko gdy jest strata z działalności.");
        }
        Corrected(s, loss ? s[246] : 0, 250, 252, 254, 256, 258);
        Corrected(s, s[270] + s[274] > 0 ? s[123] : 0, 270, 272, 274, 276, 278);
        Corrected(s, s[271] + s[275] > 0 ? s[185] : 0, 271, 273, 275, 277, 279);
        s.Set(280, Over(s[232] - s[234] - s[236] + s[240] + s[258] + s[268] + s[278]), true);
        s.Set(281, joint ? Over(s[233] - s[235] - s[237] + s[241] + s[259] + s[269] + s[279]) : null);
        if (!loss) Decrease(s, 284, x.UnpaidDecrease, s[280] + s[282]);
        s.Set(286, Over(s[280] + s[282] - s[284]), true);
        s.Set(287, joint ? s[281] : null);
        if (s[288] > s[286]) s.Error($"Pozycja {s.Label("P_288")}: najwyżej {Money(s[286])}.");
        s.Set(290, Over(s[286] - s[288]), true);
        s.Set(291, joint ? s[287] : null);
        s.Set(292, s[290] + s[291], true);

        // Podatek: przy wspólnym i preferencyjnym rozliczeniu od połowy dochodu, razy dwa (art. 6 ust. 2 i 4c–4d ustawy).
        var half = s.Value("P_6") is "2" or "3" or "4";
        s.Set(295, Zloty(half ? s[292] / 2 : s[292]), true);
        s.Set(296, AnnualTax(s, x, s[295]) * (half ? 2 : 1), true);
        s.Set(301, Over(s[296] + s[298] - s[299] - s[300]), true);
        Children(s, children);
        s.Set(302, Relief(s, O + "P_57", s[301]));
        s.Set(303, Relief(s, O + "P_58", s[301] - s[302]));
        s.Set(304, s[301] - s[302] - s[303], true);
        s.Set(306, Zloty(Over(s[304] - s[305])), true);
        s.Set(307, Sum(s, 138, 200, 203, 204));
        Choice(s, 308, 309, s[306] - s[307]);

        // Wpłaty i wynik.
        Months(s, x.Paid?.Select(v => (decimal?)v).ToArray(), (328, 355), "zaliczka zapłacona");
        s.Set(361, MonthSum(s, (328, 355)));
        Opening(s, x);
        s.Suggest(419, Sum(s, 361, 81, 86, 102, 109, 128, 143, 148, 164, 171, 190, 203, 204), "Zaliczki zapłacone i pobrane przez płatników (z części z dochodami).");
        for (var n = 0; n <= 1; n++) s.Set(427 + n, Zloty(Over(s[423 + n] - s[425 + n])));
        var result = Sum(s, 306, 421, 422, 427, 428) - s[419];
        Choice(s, 433, 435, result);
        s.Set(434, s[418] > 0 && result >= 0 ? Over(result - s[418]) : null, true);
        s.Set(436, s[418] > 0 && s[418] > result ? s[418] - result : null, true);

        Charity(s, 510, 511, s[306]);
        Contact(s, x, 514, 515);
        s.Set(516, s.Value(B + "P_30") is null ? null : 1);
        s.Set(525, s.HasEntered(O) ? 1 : null);
        Account(s, "P_539_1", "P_538");
        if (!half) Compare(s, x, s[306]);
        return new(s, s[306], Over(result - s[418]), Over(s[418] - result));
    }

    // Dochód po odliczeniach; ujemny oznacza za duże odliczenia.
    private static void After(TaxReturnSheet s, int position, decimal value, string what)
    {
        if (value < 0) s.Error($"{what} są większe niż dochód o {Money(-value)}. Zmniejsz odliczenia.");
        s.Set(position, Over(value));
    }

    // Strata po zwiększeniach i zmniejszeniach (art. 26i ust. 2); nadwyżkę zmniejszeń dolicza się do podstawy.
    private static void Corrected(TaxReturnSheet s, decimal loss, int more, int increased, int less, int left, int added)
    {
        var total = loss + s[more];
        s.Set(increased, total > 0 || s[less] > 0 ? total : null);
        s.Set(left, Over(total - s[less]));
        s.Set(added, Over(s[less] - total));
    }

    // Ulga na dzieci: odliczenie do wysokości podatku po pozostałych ulgach, a reszta jako zwrot do sumy składek (art. 27f ust. 8–10 ustawy).
    private static void Children(TaxReturnSheet s, (decimal Own, decimal Spouse) children)
    {
        const string O = TaxReturnSchema.Reliefs + ":";
        s.Set(O + "P_48A", children.Own);
        s.Set(O + "P_48B", children.Spouse);
        var other = Enumerable.Range(0, 2).Select(n => new[] { 44, 46, 52, 55 }.Sum(x => s[$"{O}P_{x + n}"])).ToArray();
        var left = Over(s[301] - other[0] - other[1]);
        s.Suggest(O + "P_50", Math.Min(children.Own, left), "Najwyżej tyle, ile podatku zostaje po pozostałych ulgach.");
        s.Suggest(O + "P_51", Math.Min(children.Spouse, Over(left - s[O + "P_50"])), "Najwyżej tyle, ile podatku zostaje po pozostałych ulgach.");
        s.Set(O + "P_57", s.HasEntered(O) ? other[0] + s[O + "P_50"] : null, true);
        s.Set(O + "P_58", other[1] + s[O + "P_51"]);
        if (children.Own + children.Spouse > 0 && s.Value(O + "P_48") is null) s.Suggest(O + "P_48", s.Rows(O + "P_E").Length);
        s.Set(416, Over(children.Own - s[O + "P_50"]));
        s.Set(417, Over(children.Spouse - s[O + "P_51"]));
        var refund = Math.Min(s[416] + s[417], s[414] + s[415]);
        s.Set(418, refund);
        if (s[416] + s[417] > 0 && s[414] + s[415] == 0)
            s.Warn("Ulga na dzieci jest większa niż podatek. Żeby dostać zwrot reszty, wpisz zapłacone składki społeczne i zdrowotne (pozycje 414 i 415).");
    }
}
