using Vatowiec.SharedContracts;

namespace Vatowiec.Core.Application;

public static partial class TaxReturnCalculator
{
    // Stawki działalności w kolejności formularza (pozycje 26–34, 36–44 i kolumny załącznika PIT-28/B).
    private static readonly decimal[] BusinessRates = [3, 5.5m, 8.5m, 10, 12, 12.5m, 14, 15, 17];
    // Pozycje „razem” 51–62 i stawki podatku; 54 i 58 to najem prywatny.
    private static readonly decimal[] AllRates = [2, 3, 5.5m, 8.5m, 8.5m, 10, 12, 12.5m, 12.5m, 14, 15, 17];
    private static readonly int[] RentRows = [3, 7];
    // Wiersze z pozycji 51–62, które mają swoje pozycje w zwiększeniach, zmniejszeniach i dalszych częściach (bez najmu).
    private static readonly int[] FirmRows = [0, 1, 2, 4, 5, 6, 8, 9, 10, 11];

    // PIT-28 (28) — ryczałt od przychodów ewidencjonowanych.
    private static TaxReturnResult LumpSum(TaxReturnSheet s, TaxReturnLedger x)
    {
        const string P = TaxReturnSchema.Partnerships + ":", O = TaxReturnSchema.Reliefs + ":";
        Correction(s, 7);
        s.Book(267, x.IsQuarterly ? 1 : null);
        Partnerships(s, x);
        Reliefs(s, false);

        // Przychody według stawek.
        foreach (var rate in x.Rates.Where(r => r.Own != 0 || r.Firm != 0))
        {
            if (rate.Own < 0) s.Error($"Przychód roku według stawki {RevenueRecordRules.RateText(rate.Rate)} jest ujemny ({Money(rate.Own)}). Zeznanie nie przyjmuje kwot ujemnych — popraw ewidencję albo wpisz przychody samodzielnie.");
            if (rate.Rate != 2 && !BusinessRates.Contains(rate.Rate)) s.Error($"Stawki {RevenueRecordRules.RateText(rate.Rate)} nie ma w zeznaniu. Popraw wpisy ewidencji przychodów.");
        }
        for (var i = 0; i < BusinessRates.Length; i++)
        {
            if (x.Firm.IsSole) s.Book(26 + i, Over(Own(x, BusinessRates[i])));
            s.Set(36 + i, s[$"{P}P_{48 + i}"]);
        }
        s.Book(49, Over(Own(x, 2)));
        s.Set(50, s[49]);
        foreach (var rent in x.Rents.Where(r => r.Rate is not (8.5m or 12.5m))) s.Error($"Najem prywatny ma stawkę {RevenueRecordRules.RateText(rent.Rate)}, której nie ma w zeznaniu.");
        s.Book(46, x.Rents.Where(r => r.Rate == 8.5m).Sum(r => r.Amount));
        s.Book(47, x.Rents.Where(r => r.Rate == 12.5m).Sum(r => r.Amount));
        s.Set(35, Range(26, 34).Sum(n => s[n]));
        s.Set(45, Range(36, 44).Sum(n => s[n]));
        s.Set(48, s[46] + s[47]);
        decimal[] all = [s[50], s[26] + s[36], s[27] + s[37], s[46], s[28] + s[38], s[29] + s[39], s[30] + s[40], s[47], s[31] + s[41], s[32] + s[42], s[33] + s[43], s[34] + s[44]];
        for (var i = 0; i < all.Length; i++) s.Set(51 + i, all[i]);
        var total = all.Sum();
        s.Set(63, total);
        for (var i = 0; i < all.Length; i++) s.Set(75 + i, total == 0 ? null : Cents(all[i] * 100 / total));
        CheckRevenue(s, x);

        // Odliczenia od przychodu i ich podział na stawki proporcjonalnie do przychodu (art. 11 ust. 3 ustawy).
        s.Book(97, Math.Min(x.Loss, total), LossNote(x.Loss, total, "przychodu"));
        s.Book(98, Math.Min(x.Social, Over(total - s[97])), x.Social > total - s[97] ? $"Zapłacone składki to {Money(x.Social)}; odlicza się je najwyżej do wysokości przychodu." : null);
        s.Set(99, s[O + "P_42"]);
        var deductions = s[97] + s[98] + s[99];
        if (deductions > total) s.Error($"Odliczenia ({Money(deductions)}) są większe niż przychód ({Money(total)}). Zmniejsz je.");
        deductions = Math.Min(deductions, total);
        s.Set(100, total - deductions, true);
        s.Set(104, deductions);
        var first = Split(deductions, all, all);
        for (var i = 0; i < all.Length; i++) s.Set(108 + i, first[i]);
        // Składka zdrowotna i terminal — tylko od przychodów z działalności (pozycje 121–129), bez najmu i przetworzonych produktów.
        int[] firm = [.. FirmRows.Skip(1)];
        decimal[] weights = [.. all.Select((v, i) => firm.Contains(i) ? v : 0)];
        decimal[] left = [.. all.Select((v, i) => v - first[i])];
        var room = firm.Sum(i => left[i]);
        s.Book(105, Math.Min(x.Health, room), "Połowa zapłaconych składek zdrowotnych, najwyżej do wysokości przychodu z działalności.");
        s.Set(107, s[105] + s[106]);
        if (s[107] > room) s.Error($"Składka zdrowotna i wydatki na terminal ({Money(s[107])}) są większe niż przychód z działalności po odliczeniach ({Money(room)}).");
        var second = Split(Math.Min(s[107], room), weights, left);
        for (var i = 0; i < firm.Length; i++) s.Set(121 + i, second[firm[i]]);
        for (var i = 0; i < all.Length; i++)
        {
            left[i] -= second[i];
            s.Set(131 + i, left[i]);
        }
        s.Set(144, left.Sum(), true);

        // Niezapłacone faktury: zwiększenia i zmniejszenia podzielone na stawki działalności.
        decimal[] base10 = [.. FirmRows.Select(i => left[i])], weights10 = [.. FirmRows.Select(i => all[i])];
        s.Book(145, x.UnpaidIncrease);
        if (s[145] > 0 && weights10.Sum() == 0) s.Error("Niezapłacone faktury zwiększają przychód, ale nie ma przychodów z działalności, według których można je podzielić na stawki.");
        var more = Split(s[145], weights10, null);
        for (var i = 0; i < more.Length; i++) s.Set(146 + i, more[i]);
        s.Set(157, s[145]);
        for (var i = 0; i < more.Length; i++) base10[i] += more[i];
        Decrease(s, 158, x.UnpaidDecrease, base10.Sum());
        var less = Split(Math.Min(s[158], base10.Sum()), weights10, base10);
        for (var i = 0; i < less.Length; i++) s.Set(159 + i, less[i]);
        s.Set(170, less.Sum());
        for (var i = 0; i < less.Length; i++)
        {
            base10[i] -= less[i];
            s.Set(172 + i, base10[i]);
        }
        s.Set(183, base10.Sum());
        if (s[184] > s[183]) s.Error($"Pozycja {s.Label("P_184")}: najwyżej {Money(s[183])}.");
        var earlier = Split(Math.Min(s[184], s[183]), base10, base10);
        for (var i = 0; i < earlier.Length; i++) s.Set(185 + i, earlier[i]);

        // Podstawy w pełnych złotych i ryczałt według stawek.
        decimal lumpSum = 0;
        for (var i = 0; i < all.Length; i++)
        {
            var at = Array.IndexOf(FirmRows, i);
            s.Set(196 + i, Zloty(at < 0 ? left[i] : base10[at] - earlier[at]));
            s.Set(211 + i, Cents(s[196 + i] * AllRates[i] / 100));
            lumpSum += s[211 + i];
        }
        s.Set(224, lumpSum, true);
        s.Set(228, Over(s[224] + s[225] - s[227]), true);
        s.Set(229, Relief(s, O + "P_57", s[228]));
        s.Set(230, s[228] - s[229], true);
        s.Set(232, Zloty(s[230]), true);

        // Wpłaty i wynik; miesiące to ryczałt obliczony (kwartał w jego ostatnim miesiącu).
        s.Book(236, x.Paid?.Sum());
        for (var month = 1; month <= 12; month++)
            s.Book(238 + month, x.Due?[month - 1], x.Due is not null && x.Due[month - 1] is null ? "Program nie ustalił ryczałtu tego okresu — sprawdź uwagi w rozliczeniu ryczałtu albo wpisz kwotę." : null);
        Opening(s, x);
        var result = s[232] - s[236];
        Choice(s, 237, 238, result);

        Charity(s, 253, 254, s[232]);
        Contact(s, x, 257, 258);
        s.Set(259, s.HasEntered(O) ? 1 : null);
        s.Set(262, s.Rows(P + "P_C").Length > 0 ? 1 : null);
        Account(s, "P_271_1", "P_270");
        Compare(s, x, s[232]);
        return new(s, s[232], Over(result), Over(-result));
    }

    private static decimal Own(TaxReturnLedger x, decimal rate) => x.Rates.Where(r => r.Rate == rate).Sum(r => r.Own);

    // Załącznik PIT-28/B: spółki, w których podatnik ma udział.
    private static void Partnerships(TaxReturnSheet s, TaxReturnLedger x)
    {
        const string P = TaxReturnSchema.Partnerships + ":", List = P + "P_C";
        if (!x.Firm.IsSole && x.HasLedger)
        {
            s.Book(List + "[1].P_C7", x.Firm.Name);
            s.Book(List + "[1].P_C8", x.Firm.TaxId);
            s.Book(List + "[1].P_C9", x.Firm.SharePercent, x.Firm.SharePercent is null ? "Udział zmienił się w ciągu roku — wpisz go według umowy spółki." : null);
            for (var i = 0; i < BusinessRates.Length; i++)
            {
                s.Book($"{List}[1].P_C{11 + i}", Over(x.Rates.Where(r => r.Rate == BusinessRates[i]).Sum(r => r.Firm)));
                s.Book($"{List}[1].P_C{30 + i}", Over(Own(x, BusinessRates[i])));
            }
        }
        var rows = s.Rows(List);
        foreach (var row in rows)
        {
            s.Set($"{List}[{row}].P_C10", Range(11, 19).Sum(n => s[$"{List}[{row}].P_C{n}"]), true);
            s.Set($"{List}[{row}].P_C29", Range(30, 38).Sum(n => s[$"{List}[{row}].P_C{n}"]), true);
        }
        for (var i = 0; i < BusinessRates.Length; i++) s.Set($"{P}P_{48 + i}", rows.Sum(row => s[$"{List}[{row}].P_C{30 + i}"]));
    }

    private static void CheckRevenue(TaxReturnSheet s, TaxReturnLedger x)
    {
        if (!x.HasLedger) return;
        var (firm, expected) = (s[35] + s[45] + s[50], x.Rates.Sum(r => r.Own) + x.OtherRevenue);
        if (firm == expected) return;
        if (Range(26, 34).Append(49).Any(n => s.IsEntered("P_" + n)) || s.HasEntered(TaxReturnSchema.Partnerships + ":") && x.OtherRevenue == 0)
            s.Warn($"Przychody z działalności w zeznaniu ({Money(firm)}) są inne niż w rozliczeniu ryczałtu ({Money(expected)}).");
        else if (x.OtherRevenue != 0)
            s.Error($"Rozliczenie ryczałtu obejmuje też przychody poza tą firmą: {Money(x.OtherRevenue)}. Dopisz je według stawek — z własnej działalności w pozycjach 26–34 (razem z tą firmą), ze spółki w załączniku PIT-28/B.");
    }

    // Podział kwoty według wag; ostatnia stawka z przychodem dostaje resztę z zaokrągleń, a część nie przekracza limitu stawki.
    private static decimal[] Split(decimal amount, decimal[] weights, decimal[]? limits)
    {
        var parts = new decimal[weights.Length];
        var total = weights.Sum();
        if (total <= 0 || amount <= 0) return parts;
        var last = Array.FindLastIndex(weights, w => w > 0);
        var left = amount;
        for (var i = 0; i <= last; i++)
        {
            var part = i == last ? left : Math.Min(Cents(amount * weights[i] / total), left);
            parts[i] = limits is null ? part : Math.Min(part, limits[i]);
            left -= parts[i];
        }
        // Nadwyżkę ponad limit przejmują stawki, w których coś zostało.
        for (var i = 0; i <= last && left > 0 && limits is not null; i++)
        {
            if (weights[i] <= 0) continue;
            var more = Math.Min(left, limits[i] - parts[i]);
            parts[i] += more;
            left -= more;
        }
        return parts;
    }
}
