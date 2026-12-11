using System.Globalization;
using Vatowiec.Core.Domain;
using Vatowiec.SharedContracts;

namespace Vatowiec.Core.Application;

// ADR-075 §6: dane wpisywane przez użytkownika w oknie generatora. Kwoty w pełnych złotych.
// RefundTerm: P_540, P_55, P_56, P_560 albo P_58. Flags: zaznaczenia P_63, P_64, P_65, P_66, P_660, P_67.
public sealed record JpkV7DeclarationInput(long? PreviousSurplus = null, long? CashRegisterRelief = null, long? Abandoned = null,
    long? Refund = null, string? RefundTerm = null, long? RefundOffset = null, string? RefundOffsetTaxKind = null,
    IReadOnlyCollection<string>? Flags = null, string? Justification = null);

public sealed record JpkV7DeclarationResult(JpkV7Declaration Declaration, IReadOnlyList<string> Errors);

// Część deklaracyjna z wierszy pliku okresu (V7M — miesiąc, V7K — trzy miesiące kwartału). Pola P_10–P_36, P_360,
// P_40–P_47 — suma pola K o tym samym numerze bez wierszy FP (art. 109 ust. 3d), każde zaokrąglone do pełnych złotych
// (art. 63 § 1 Ordynacji, broszura s. 6; ujemne symetrycznie — od zera). Wzory P_37, P_38, P_48–P_53, P_62 z adnotacji
// XSD, liczone z pól już zaokrąglonych.
public static class JpkV7DeclarationCalculator
{
    public static readonly IReadOnlyList<string> RefundTerms = ["P_540", "P_55", "P_56", "P_560", "P_58"];
    public static readonly IReadOnlyList<string> Activities = ["P_63", "P_64", "P_65", "P_66", "P_660", "P_67"];

    // Kolejność elementów PozycjeSzczegolowe w XSD.
    public static readonly IReadOnlyList<string> Order =
        ["P_10", "P_11", "P_12", "P_13", "P_14", "P_15", "P_16", "P_17", "P_18", "P_19", "P_20", "P_21", "P_22", "P_23", "P_24", "P_25",
         "P_26", "P_27", "P_28", "P_29", "P_30", "P_31", "P_32", "P_33", "P_34", "P_35", "P_36", "P_360", "P_37", "P_38", "P_39", "P_40",
         "P_41", "P_42", "P_43", "P_44", "P_45", "P_46", "P_47", "P_48", "P_49", "P_50", "P_51", "P_52", "P_53", "P_54", "P_540", "P_55",
         "P_56", "P_560", "P_58", "P_59", "P_60", "P_61", "P_62", "P_63", "P_64", "P_65", "P_66", "P_660", "P_67", "P_68", "P_69", "P_ORDZU"];

    private static readonly string[] FromRecords =
        ["K_10", "K_11", "K_12", "K_13", "K_14", "K_15", "K_16", "K_17", "K_18", "K_19", "K_20", "K_21", "K_22", "K_23", "K_24", "K_25",
         "K_26", "K_27", "K_28", "K_29", "K_30", "K_31", "K_32", "K_33", "K_34", "K_35", "K_36", "K_360", "K_40", "K_41", "K_42", "K_43",
         "K_44", "K_45", "K_46", "K_47"];
    // Pary pól deklaracji (sekwencje w XSD): obie albo żadna; P_12 i P_14 tylko razem z P_11 i P_13.
    private static readonly (string, string)[] Pairs =
        [("P_15", "P_16"), ("P_17", "P_18"), ("P_19", "P_20"), ("P_23", "P_24"), ("P_25", "P_26"), ("P_27", "P_28"), ("P_29", "P_30"),
         ("P_31", "P_32"), ("P_40", "P_41"), ("P_42", "P_43"), ("P_68", "P_69")];
    private static readonly string[] BaseSum = ["P_10", "P_11", "P_13", "P_15", "P_17", "P_19", "P_21", "P_22", "P_23", "P_25", "P_27", "P_29", "P_31"];
    private static readonly string[] OutputPlus = ["P_16", "P_18", "P_20", "P_24", "P_26", "P_28", "P_30", "P_32", "P_33", "P_34"];
    private static readonly string[] OutputMinus = ["P_35", "P_36", "P_360"];
    private static readonly string[] InputSum = ["P_39", "P_41", "P_43", "P_44", "P_45", "P_46", "P_47"];

    public static long Round(decimal amount) => (long)Math.Round(amount, 0, MidpointRounding.AwayFromZero);

    // Podpowiedzi zaznaczeń z oznaczeń wierszy (ADR-075 §6 pkt 6): P_63 — MR_UZ, P_64 — MR_T, P_66 — TT_D.
    public static IReadOnlySet<string> SuggestedFlags(IEnumerable<JpkV7Row> sales)
    {
        var markers = sales.SelectMany(x => x.Markers).ToHashSet(StringComparer.Ordinal);
        var flags = new HashSet<string>(StringComparer.Ordinal);
        if (markers.Contains("MR_UZ")) flags.Add("P_63");
        if (markers.Contains("MR_T")) flags.Add("P_64");
        if (markers.Contains("TT_D")) flags.Add("P_66");
        return flags;
    }

    public static JpkV7DeclarationResult Calculate(IEnumerable<JpkV7Row> sales, IEnumerable<JpkV7Row> purchases, JpkV7DeclarationInput input)
    {
        var errors = new List<string>();
        var rows = sales.Concat(purchases).Where(x => !x.IsInvoiceToReceipt).ToList();
        var p = new Dictionary<string, long>(StringComparer.Ordinal);
        foreach (var field in FromRecords)
        {
            var present = rows.Where(x => x.Amounts.ContainsKey(field)).ToList();
            if (present.Count > 0) p["P_" + field[2..]] = Round(present.Sum(x => x.Amounts[field]));
        }
        // P_68/P_69 — korekta wierzyciela z art. 89a ust. 1 (wiersze z KorektaPodstawyOpodt i terminem płatności),
        // ujęta w K_15/K_17/K_19 i K_16/K_18/K_20 (broszura s. 66–67).
        var badDebt = rows.Where(x => x.Register == VatRegisterKind.Sale && x.Markers.Contains("KorektaPodstawyOpodt") && x.PaidDate is null).ToList();
        if (badDebt.Count > 0)
        {
            p["P_68"] = Round(badDebt.Sum(x => Sum(x, "K_15", "K_17", "K_19")));
            p["P_69"] = Round(badDebt.Sum(x => Sum(x, "K_16", "K_18", "K_20")));
            if (p["P_68"] > 0 || p["P_69"] > 0) errors.Add("Korekta z art. 89a ust. 1 (P_68/P_69) musi być ujemna albo zerowa.");
        }
        foreach (var (first, second) in Pairs)
            if (p.ContainsKey(first) || p.ContainsKey(second)) { p.TryAdd(first, 0); p.TryAdd(second, 0); }
        if (p.ContainsKey("P_12")) p.TryAdd("P_11", 0);
        if (p.ContainsKey("P_14")) p.TryAdd("P_13", 0);

        long V(string field) => p.TryGetValue(field, out var value) ? value : 0;
        if (BaseSum.Any(p.ContainsKey)) p["P_37"] = BaseSum.Sum(V);
        p["P_38"] = OutputPlus.Sum(V) - OutputMinus.Sum(V);

        if (input.PreviousSurplus is { } previous)
        {
            if (previous < 0) errors.Add("Nadwyżka z poprzedniej deklaracji (P_39) nie może być ujemna.");
            p["P_39"] = previous;
        }
        if (InputSum.Any(p.ContainsKey)) p["P_48"] = InputSum.Sum(V);

        // Ulga na kasy rejestrujące: P_49 — do wysokości nadwyżki należnego nad naliczonym, reszta w P_52 (adnotacje XSD).
        var difference = V("P_38") - V("P_48");
        var relief = input.CashRegisterRelief ?? 0;
        if (relief < 0) errors.Add("Ulga na kasy rejestrujące nie może być ujemna.");
        if (relief > 0)
        {
            p["P_49"] = Math.Min(relief, Math.Max(difference, 0));
            p["P_52"] = relief - p["P_49"];
        }
        if (input.Abandoned is { } abandoned)
        {
            var limit = Math.Max(difference - V("P_49"), 0);
            if (abandoned < 0 || abandoned > limit)
                errors.Add($"Podatek objęty zaniechaniem poboru (P_50) może wynosić od 0 do {limit.ToString(CultureInfo.InvariantCulture)} zł (P_38 − P_48 − P_49).");
            p["P_50"] = abandoned;
        }
        p["P_51"] = difference > 0 ? Math.Max(V("P_38") - V("P_48") - V("P_49") - V("P_50"), 0) : 0;
        var surplus = p["P_51"] > 0 ? 0 : Math.Max(V("P_48") + V("P_49") + V("P_50") + V("P_52") - V("P_38"), 0);
        if (surplus > 0) p["P_53"] = surplus;

        var flags = new HashSet<string>(StringComparer.Ordinal);
        string? offsetKind = null;
        if (input.Refund is { } refund && refund != 0)
        {
            if (refund < 0 || refund > surplus) errors.Add($"Zwrot (P_54) może wynosić najwyżej {surplus.ToString(CultureInfo.InvariantCulture)} zł nadwyżki (P_53).");
            if (input.RefundTerm is not { } term || !RefundTerms.Contains(term)) errors.Add("Przy zwrocie wybierz termin zwrotu.");
            else flags.Add(term);
            p["P_54"] = refund;
            if (input.RefundOffset is { } offset && offset != 0)
            {
                if (offset < 0 || offset > refund) errors.Add("Kwota zaliczenia zwrotu (P_60) może wynosić najwyżej kwotę zwrotu (P_54).");
                if (string.IsNullOrWhiteSpace(input.RefundOffsetTaxKind)) errors.Add("Przy zaliczeniu zwrotu podaj rodzaj przyszłego zobowiązania (P_61).");
                else if (input.RefundOffsetTaxKind.Trim().Length > 240) errors.Add("Rodzaj przyszłego zobowiązania (P_61): najwyżej 240 znaków.");
                flags.Add("P_59");
                p["P_60"] = offset;
                offsetKind = input.RefundOffsetTaxKind?.Trim();
            }
        }
        else if (input.RefundTerm is not null || input.RefundOffset is not (null or 0)) errors.Add("Termin zwrotu i zaliczenie zwrotu wymagają kwoty zwrotu (P_54).");
        if (surplus > 0) p["P_62"] = surplus - V("P_54");

        foreach (var flag in input.Flags ?? [])
        {
            if (Activities.Contains(flag)) flags.Add(flag);
            else errors.Add($"Nieznane zaznaczenie deklaracji: {flag}.");
        }
        var justification = string.IsNullOrWhiteSpace(input.Justification) ? null : input.Justification.Trim();
        if (justification is { Length: > 3500 }) errors.Add("Uzasadnienie korekty (P_ORDZU): najwyżej 3500 znaków.");
        return new(new JpkV7Declaration(p, flags, offsetKind, justification), errors);
    }

    private static decimal Sum(JpkV7Row row, params string[] fields) => fields.Sum(f => row.Amounts.TryGetValue(f, out var value) ? value : 0m);
}
