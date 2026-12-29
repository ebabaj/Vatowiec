using System.Globalization;
using Vatowiec.Core.Domain;
using Vatowiec.SharedContracts;

namespace Vatowiec.Core.Application;

// Suma pola ewidencji miesiąca: tylko wiersze do JPK_V7, bez faktur do paragonów (FP).
public sealed record VatYearSum(int Period, string Register, string Field, decimal Amount);
// Wszystkie wiersze ewidencji miesiąca, a w nich faktury do paragonów i wiersze poza JPK.
public sealed record VatYearCount(int Period, int Entries, int Receipts, int Outside);
public sealed record VatYearFile(int Id, string Form, int Period, string Status, string? Number, bool IsExternal, decimal? TaxDue, decimal? Surplus, decimal? CarryForward, decimal? PreviousSurplus)
{
    public bool IsSubmitted => Status is DeclarationStatus.Sent or DeclarationStatus.Processing or DeclarationStatus.Accepted;
}
public sealed record VatYearLegacy(int Period, bool IsQuarterly, decimal OutputTax, decimal InputTax, decimal CarryForward);

// Declared — pola P_ deklaracji odczytane z plików (klucz: Id deklaracji); brak wpisu — pliku nie da się odczytać. Changed — miesiące, których ewidencja
// różni się od wysłanego pliku (JpkVatFileService.ChangedSinceSent). ThisMonth — bieżący miesiąc RRRRMM.
public sealed record VatYearSource(int Year, int ThisMonth, string? Form, IReadOnlySet<int> Exempt, IReadOnlyList<VatYearSum> Sums, IReadOnlyList<VatYearCount> Counts,
    IReadOnlyList<VatYearFile> Files, IReadOnlyDictionary<int, IReadOnlyDictionary<string, decimal>> Declared, IReadOnlySet<int> Changed, IReadOnlyList<VatYearLegacy> Legacy);

/// <summary>ADR-108: dwanaście miesięcy VAT jednego roku i podsumowania kwartałów. Podatek i pola deklaracji liczą istniejące reguły JPK_V7
/// (JpkV7Writer, JpkV7DeclarationCalculator); tutaj jest tylko zestawienie ich z zapisanymi deklaracjami.</summary>
public static class VatYearSummary
{
    private static readonly CultureInfo Pl = CultureInfo.GetCultureInfo("pl-PL");
    private static readonly string[] PurchaseNet = [JpkV7Fields.FixedAssetsPurchase.Net, JpkV7Fields.OtherPurchase.Net];

    // Plik, z którego jest kwota deklaracji: ostatni złożony, który ją zawiera (korekta samej ewidencji jej nie zmienia), a bez złożonych — ostatni wytworzony.
    public static VatYearFile? WithDeclaration(IEnumerable<VatYearFile> files)
    {
        var all = files.OrderByDescending(x => x.Id).ToArray();
        return (all.Any(x => x.IsSubmitted) ? all.Where(x => x.IsSubmitted) : all.Where(x => x.Status == DeclarationStatus.Created)).FirstOrDefault(x => x.TaxDue is not null);
    }

    // Plik, który mówi o stanie okresu: złożony ma pierwszeństwo przed nowszym, ale tylko wytworzonym, a odrzucony jest ostatni.
    private static VatYearFile? Latest(VatYearFile[] files) => files.OrderByDescending(x => x.IsSubmitted).ThenByDescending(x => x.Status == DeclarationStatus.Created).ThenByDescending(x => x.Id).FirstOrDefault();

    public static VatYearResponse Build(VatYearSource source, int[] years)
    {
        List<VatYearRow> rows = [];
        List<string> remarks = [];
        for (var last = source.Year * 100 + 3; last <= source.Year * 100 + 12; last += 3)
        {
            int[] months = [last - 2, last - 1, last];
            var form = Form(source, months, remarks);
            foreach (var month in months) rows.Add(Row(source, [month], form, form != JpkV7Forms.Quarterly));
            if (form == JpkV7Forms.Quarterly) rows.Add(Row(source, months, form, true));
        }
        if (source.Form is null && rows.All(x => x.State != VatYearStates.Exempt) && source.Files.Count == 0)
            remarks.Add("Firma nie ma ustawionej formy JPK_VAT (Ustawienia firmy → Podatki), więc zestawienie zakłada rozliczenie miesięczne.");
        return new(source.Year, years, [.. rows], Total(rows), [.. remarks]);
    }

    // Kwartał jest rozliczany tak, jak złożono (albo wytworzono) jego pliki; bez plików — jak w starym programie, a na końcu według ustawienia firmy.
    private static string? Form(VatYearSource source, int[] months, List<string> remarks)
    {
        var files = source.Files.Where(x => months.Contains(x.Period)).ToArray();
        if (Latest(files) is { } file)
        {
            if (files.Select(x => x.Form).Distinct().Count() > 1)
                remarks.Add($"{Quarter(months[^1])}: są pliki JPK_V7M i JPK_V7K. Zestawienie pokazuje {file.Form} — sprawdź Deklaracje.");
            return file.Form;
        }
        var legacy = source.Legacy.Where(x => months.Contains(x.Period)).ToArray();
        return legacy.Length > 0 ? legacy.Any(x => x.IsQuarterly) ? JpkV7Forms.Quarterly : JpkV7Forms.Monthly : source.Form;
    }

    private static VatYearRow Row(VatYearSource source, int[] months, string? form, bool isSettled)
    {
        var (period, isQuarter) = (months[^1], months.Length > 1);
        var files = source.Files.Where(x => x.Period == period && x.Form == form).ToArray();
        var latest = Latest(files);
        var filed = isSettled ? WithDeclaration(files) : null;
        // Miesiąc kwartału rozliczonego w starym programie ma tylko stan — kwoty są przy kwartale.
        var settledPeriod = isSettled ? period : period + 2 - (period - 1) % 100 % 3;
        var legacy = latest is null ? source.Legacy.FirstOrDefault(x => x.Period == settledPeriod && x.IsQuarterly == (isQuarter || !isSettled)) : null;
        var counts = source.Counts.Where(x => months.Contains(x.Period)).ToArray();
        var hasEntries = counts.Any(x => x.Entries > 0);
        var isBeforeJpk = months[0] < JpkV7Fields.FirstEntryPeriod;
        var isExempt = months.All(source.Exempt.Contains);

        var sides = Sides(source, months);
        // Pusta ewidencja to zero tylko wtedy, gdy program ją prowadzi: nie w przyszłości, nie przy zwolnieniu i nie przy okresie rozliczonym poza programem.
        var isOutside = !hasEntries && (legacy is not null || latest is { IsExternal: true });
        VatYearAmounts? current = isBeforeJpk || !hasEntries && (isOutside || isExempt || months[0] > source.ThisMonth) ? null : Amounts(sides);

        var state = latest?.Status ?? (legacy is not null ? VatYearStates.Legacy : isExempt ? VatYearStates.Exempt
            : period > source.ThisMonth && months[0] > source.ThisMonth ? VatYearStates.Later : period >= source.ThisMonth ? VatYearStates.Open
            : isBeforeJpk ? VatYearStates.BeforeJpk : VatYearStates.NoFile);
        var declaration = filed is not null ? Declaration(filed, source.Declared.GetValueOrDefault(filed.Id))
            : legacy is not null && isSettled ? new(null, legacy.OutputTax, legacy.InputTax, null, null, null, legacy.CarryForward) : null;

        List<string> notes = [];
        var needsReview = false;
        if (latest is not null && isOutside) notes.Add("Ewidencji tego okresu nie ma w programie — kwoty są tylko z pliku.");
        else if (latest is not null && latest.Status != DeclarationStatus.Rejected)
        {
            var changed = latest.IsSubmitted ? months.Where(source.Changed.Contains).ToArray() : [];
            var difference = filed is not null && !isBeforeJpk && declaration is { OutputTax: { } output, InputTax: { } input } ? Difference(sides, output, input) : null;
            needsReview = changed.Length > 0 || difference is not null;
            if (changed.Length > 0) notes.Add($"Ewidencja zmieniła się po wysłaniu pliku{(isQuarter ? " (" + string.Join(", ", changed.Select(ClosedPeriodAreas.Month)) + ")" : "")}.");
            if (difference is not null) notes.Add(difference);
            if (needsReview) notes.Add(latest.IsSubmitted ? "Sprawdź, czy potrzebna jest korekta." : "Wytwórz plik ponownie przed wysłaniem.");
        }
        if (latest is { IsSubmitted: true } && files.Any(x => x.Status == DeclarationStatus.Created && x.Id > latest.Id)) notes.Add("Jest nowszy plik, którego jeszcze nie wysłano.");
        if (isSettled && latest is not null && latest.Status != DeclarationStatus.Rejected && filed is null) notes.Add("Plik nie ma części deklaracyjnej.");
        if (filed is not null && !source.Declared.ContainsKey(filed.Id)) notes.Add("Pliku nie udało się odczytać, więc nie widać VAT należnego i naliczonego z deklaracji.");
        if (!isSettled && latest is null && period < source.ThisMonth && !isExempt && legacy is null) notes.Add("Deklaracja jest za cały kwartał.");
        if (isBeforeJpk && hasEntries) notes.Add("Ewidencja sprzed października 2020 nie ma pól JPK_V7. Kwoty według stawek są w rejestrach VAT.");
        if (current is not null && !hasEntries && period <= source.ThisMonth) notes.Add("Brak wpisów w ewidencji VAT.");
        return new(period, isQuarter, isSettled, current, state, latest?.IsSubmitted == true, needsReview, declaration, counts.Sum(x => x.Receipts), counts.Sum(x => x.Outside), string.Join(" ", notes));
    }

    // --- Kwoty ewidencji ---

    // Sumy pól jednej strony jako wiersz pliku — podatek i deklarację liczą te same funkcje, co przy wytwarzaniu JPK_V7.
    private static (JpkV7Row Sales, JpkV7Row Purchases) Sides(VatYearSource source, int[] months)
    {
        JpkV7Row Side(string register) => new(register, 1, null, "", "", "", DateOnly.MinValue, null, "", new HashSet<string>(),
            source.Sums.Where(x => x.Register == register && months.Contains(x.Period)).GroupBy(x => x.Field, StringComparer.Ordinal)
                .ToDictionary(x => x.Key, x => x.Sum(s => s.Amount), StringComparer.Ordinal), null, null, []);
        return (Side(VatRegisterKind.Sale), Side(VatRegisterKind.Purchase));
    }

    private static VatYearAmounts Amounts((JpkV7Row Sales, JpkV7Row Purchases) x) => new(Sum(x.Sales, LedgerVatComparison.SaleBase), Sum(x.Sales, JpkV7Fields.BuyerNet),
        JpkV7Writer.OutputTax([x.Sales]), Sum(x.Purchases, PurchaseNet), JpkV7Writer.InputTax([x.Purchases]));

    private static decimal Sum(JpkV7Row row, IEnumerable<string> fields) => fields.Sum(x => row.Amounts.GetValueOrDefault(x));

    // --- Kwoty deklaracji ---

    private static VatYearDeclaration Declaration(VatYearFile file, IReadOnlyDictionary<string, decimal>? fields) => new(file.Number, fields?.GetValueOrDefault("P_38"),
        fields is null ? null : fields.GetValueOrDefault("P_48") - fields.GetValueOrDefault("P_39"), file.PreviousSurplus ?? 0, file.TaxDue,
        (file.Surplus ?? 0) - (file.CarryForward ?? 0), file.CarryForward ?? 0);

    // Deklaracja, jaką program policzyłby teraz, a kwoty w pliku.
    private static string? Difference((JpkV7Row Sales, JpkV7Row Purchases) sides, decimal output, decimal input)
    {
        var now = JpkV7DeclarationCalculator.Calculate([sides.Sales], [sides.Purchases], new()).Declaration.Amounts;
        var (nowOutput, nowInput) = (now.GetValueOrDefault("P_38"), now.GetValueOrDefault("P_48"));
        List<string> parts = [];
        if (nowOutput != output) parts.Add($"VAT należny w pliku {Zloty(output)}, z ewidencji {Zloty(nowOutput)}");
        if (nowInput != input) parts.Add($"VAT naliczony w pliku {Zloty(input)}, z ewidencji {Zloty(nowInput)}");
        return parts.Count == 0 ? null : string.Join("; ", parts) + ".";
    }

    private static string Zloty(decimal value) => value.ToString("#,##0.##", Pl) + " zł";
    private static string Quarter(int period) => $"{period % 100 / 3}. kwartał {period / 100}";

    // --- Rok ---

    private static VatYearTotal Total(List<VatYearRow> rows)
    {
        var months = rows.Where(x => !x.IsQuarter).Select(x => x.Current).OfType<VatYearAmounts>().ToArray();
        var settled = rows.Where(x => x.IsSettled).ToArray();
        var declared = settled.Where(x => x.Declaration is not null).ToArray();
        decimal? Of(Func<VatYearDeclaration, decimal?> value) => declared.Select(x => value(x.Declaration!)).OfType<decimal>().ToArray() is { Length: > 0 } known ? known.Sum() : null;
        var unsent = declared.Count(x => x.State == DeclarationStatus.Created);
        return new(months.Length == 0 ? null : months.Aggregate((a, b) => a + b), Of(x => x.OutputTax), Of(x => x.InputTax), Of(x => x.TaxDue), Of(x => x.Refund),
            declared.Length == 0 ? "Nie ma jeszcze deklaracji za ten rok." : $"Kwoty z deklaracji: {declared.Length} z {settled.Length} okresów{(unsent > 0 ? $", w tym niewysłane: {unsent}" : "")}.");
    }
}
