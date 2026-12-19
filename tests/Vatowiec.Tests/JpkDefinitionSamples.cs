using Vatowiec.Core.Application;
using Vatowiec.Core.Domain;
using Vatowiec.SharedContracts;

namespace Vatowiec.Tests;

// Dane fikcyjne do porównania plików z definicji (ADR-089) z plikami dawnych generatorów zapisanymi w Golden/Jpk. Losowość ma stałe ziarno —
// zmiana tych danych unieważnia pliki wzorcowe.
internal static class JpkDefinitionSamples
{
    public const string Ksef = "1111111111-20260115-0123456789AB-CD";
    public static readonly DateTimeOffset Now = new(2027, 2, 1, 10, 0, 0, TimeSpan.Zero);
    public static readonly JpkV7Subject Person = new("1111111111", true, "Firma Testowa Jan Testowy", "Jan Adam", "Testowy", new(1980, 5, 1), "jpk@example.pl", "123456789");
    public static readonly JpkV7Subject Company = new("1111111111", false, "Testowi s.c.", null, null, null, "biuro@example.pl", null);

    public static Dictionary<string, object?> Head(JpkV7Subject subject, byte purpose = 1, bool cash = false, bool accept = false, bool lumpSum = false) =>
        JpkLedgerData.Common(subject, purpose, new(2026, 1, 1), new(2026, 12, 31), Now, "1210", lumpSum: lumpSum, cashMethod: cash, acceptPlaceholders: accept);

    private static decimal? Money(Random random, int chance = 2) => random.Next(chance) == 0 ? (random.Next(-50_000, 900_000) / 100m) : null;
    private static readonly (string? Country, string? TaxId)[] Parties =
        [("PL", "PL 111-111-11-11"), ("DE", "DE123456789"), ("GR", "EL123456789"), ("US", "US12-3456789"), (null, null), ("PL", "1111111111")];

    public static JpkKpirRow[] Kpir(int count)
    {
        var random = new Random(89);
        return [.. Enumerable.Range(1, count).Select(lp =>
        {
            var (country, taxId) = Parties[random.Next(Parties.Length)];
            var empty = taxId is null && random.Next(2) == 0;
            var research = Money(random, 5);
            return new JpkKpirRow(lp, random.Next(2) == 0 ? lp + 100 : null, lp, new DateOnly(2026, 1, 1).AddDays(random.Next(360)), $"FV {lp}/2026 „a” & <b>", random.Next(3) == 0 ? Ksef : null,
                country, taxId, empty ? null : $"Kontrahent  {lp} Sp. z o.o.", empty ? null : "ul. Długa 1, 00-001 Warszawa", random.Next(8) == 0 ? new string('ż', 300) : "Towary", Money(random), Money(random, 4),
                Money(random), Money(random, 4), Money(random, 4), Money(random), Money(random, 5), research is null ? null : "badania", research, random.Next(3) == 0 ? "uwaga" : null);
        })];
    }

    public static (DateOnly Date, decimal Value)[] Inventories => [(new(2026, 6, 30), 75.5m), (new(2026, 3, 31), 0m)];

    public static JpkRevenueRow[] Revenue(int count)
    {
        var random = new Random(90);
        decimal[] rates = [17, 15, 14, 12.5m, 12, 10, 8.5m, 5.5m, 3];
        return [.. Enumerable.Range(1, count).Select(lp =>
        {
            var (country, taxId) = Parties[random.Next(Parties.Length)];
            var day = new DateOnly(2026, 1, 1).AddDays(random.Next(360));
            return new JpkRevenueRow(lp, lp + 100, lp, day.AddDays(1), day, $"R {lp}", random.Next(3) == 0 ? Ksef : null, country, taxId,
                [.. Enumerable.Range(0, random.Next(1, 4)).Select(_ => new LumpSumAmount(rates[random.Next(rates.Length)], random.Next(-5_000, 90_000) / 100m))], random.Next(3) == 0 ? "uwaga  do wpisu" : null);
        })];
    }

    public static JpkAssetRow[] Assets(int count)
    {
        var random = new Random(91);
        return [.. Enumerable.Range(1, count).Select(lp =>
        {
            var intangible = random.Next(4) == 0;
            var changed = random.Next(3) == 0;
            var day = new DateOnly(2020, 1, 1).AddDays(random.Next(2500));
            var end = random.Next(3) == 0 ? new JpkAssetEnd(new(2026, 5, 1), "SXKDNI"[random.Next(6)].ToString(), $"LT {lp}", random.Next(2) == 0 ? [Ksef, Ksef] : []) : null;
            return new JpkAssetRow(lp, lp, $"ST/{lp}", intangible, day, day.AddDays(1), day.Year >= 2026 || random.Next(2) == 0 ? $"OT {lp}" : null, "SDNWFI"[random.Next(6)].ToString(), $"FV {lp}", $"Środek {lp}",
                intangible || random.Next(5) == 0 ? null : "411", "LDJIX"[random.Next(5)].ToString(), random.Next(3) switch { 0 => 14, 1 => 0, _ => 2.5m }, random.Next(3) == 0 ? 28 : null, random.Next(1, 900_000) / 100m,
                changed ? 12_000 : null, random.Next(0, 90_000) / 100m, random.Next(0, 90_000) / 100m, random.Next(4) == 0 ? 5_000 : null, changed ? -20.5m : null, end, random.Next(4) == 0);
        })];
    }

    public static JpkV7File Vat(string form, int month, JpkV7Subject subject, bool declaration, bool records, byte purpose = 1)
    {
        var random = new Random(92 + month);
        Dictionary<string, decimal> Amounts(IReadOnlyList<string> fields)
        {
            var amounts = new Dictionary<string, decimal>(StringComparer.Ordinal);
            foreach (var field in fields.Where(_ => random.Next(6) == 0)) amounts[field] = (field == "K_46" ? -1 : 1) * random.Next(0, 900_000) / 100m;
            return amounts;
        }
        string Marker() => random.Next(5) switch { 0 => "OFF", 1 => "BFK", 2 => "DI", _ => "1111111111-20260115-0123456789AB-CD" };
        var issued = new DateOnly(2026, month, 10);
        var sales = Enumerable.Range(1, 60).Select(lp =>
        {
            var relief = random.Next(8) == 0;
            var paid = relief && random.Next(2) == 0;
            var markers = new HashSet<string>(StringComparer.Ordinal);
            if (relief) markers.Add(JpkV7Fields.BasisCorrection);
            else
            {
                if (random.Next(3) == 0) markers.Add(JpkV7Fields.SaleDocumentTypes[random.Next(3)]);
                foreach (var x in JpkV7Fields.Gtu.Concat(JpkV7Fields.SaleProcedures).Where(_ => random.Next(9) == 0)) markers.Add(x);
            }
            var amounts = relief ? new Dictionary<string, decimal>(StringComparer.Ordinal) { ["K_19"] = paid ? 100 : -100, ["K_20"] = paid ? 23 : -23 } : Amounts(JpkV7Fields.SaleAmounts);
            return new JpkV7Row(VatRegisterKind.Sale, lp, random.Next(3) == 0 ? "DE" : null, random.Next(6) == 0 ? "" : "123456789", random.Next(6) == 0 ? " " : $"Kontrahent {lp}", $"FV {lp}", issued,
                random.Next(3) switch { 0 => null, 1 => issued, _ => issued.AddDays(-3) }, Marker(), markers, amounts, relief && !paid ? issued.AddDays(-90) : null, paid ? issued : null, [lp]);
        }).ToArray();
        var purchases = Enumerable.Range(1, 40).Select(lp =>
        {
            var markers = new HashSet<string>(StringComparer.Ordinal);
            if (random.Next(4) == 0) markers.Add(JpkV7Fields.PurchaseDocumentTypes[random.Next(3)]);
            if (random.Next(6) == 0) markers.Add(JpkV7Fields.Import);
            return new JpkV7Row(VatRegisterKind.Purchase, lp, null, "6666666666", $"Dostawca {lp}", $"FZ {lp}", issued, random.Next(2) == 0 ? issued.AddDays(2) : null, Marker(), markers,
                Amounts(JpkV7Fields.PurchaseAmounts), null, null, [lp]);
        }).ToArray();
        var result = JpkV7DeclarationCalculator.Calculate(sales, purchases, new(PreviousSurplus: 100_000, CashRegisterRelief: 0, Refund: 500, RefundTerm: "P_55", RefundOffset: 100, RefundOffsetTaxKind: "PIT",
            Flags: ["P_63", "P_67"], Justification: purpose == 2 ? "Korekta  kwot" : null)).Declaration;
        return new(form, purpose, "1210", 2026, month, Now, "VATowiec 1.0", subject, declaration ? result : null, records ? sales : null, records ? purchases : null);
    }

    // Nazwa pliku wzorcowego i dane do jego zbudowania z definicji.
    public static IEnumerable<(string Name, JpkReadyDefinition Definition, JpkFileData Data)> FromDefinitions()
    {
        JpkReadyDefinition Of(string system) => JpkDefinitionDefaults.All.Single(x => x.Definition.SystemCode == system);
        foreach (var (who, subject) in new[] { ("osoba", Person), ("spolka", Company) })
        {
            var rows = Kpir(80);
            yield return ($"pkpir-{who}", Of("JPK_PKPIR (3)"), JpkLedgerData.Create(Head(subject, (byte)(subject.IsNaturalPerson ? 1 : 0), subject.IsNaturalPerson, accept: true), JpkLedgerData.Year(KpirYearIncome.Calculate(rows, 100, 50, 0)))
                .With("ksiega", JpkLedgerData.Kpir(rows)).With("spisy", JpkLedgerData.Inventories(Inventories)));
            yield return ($"ewp-{who}", Of("JPK_EWP (4)"), JpkLedgerData.Create(Head(subject, 2, true)).With("przychody", JpkLedgerData.Revenue(Revenue(80))));
            foreach (var lumpSum in new[] { true, false })
                yield return ($"st-{(lumpSum ? "wykaz" : "ewidencja")}-{who}", Of("JPK_ST (1)"),
                    JpkLedgerData.Create(Head(subject, lumpSum: lumpSum)).With("srodki", JpkLedgerData.Assets(Assets(60))));
        }
        yield return ("st-pusty", Of("JPK_ST (1)"), JpkLedgerData.Create(Head(Company)).With("srodki", []));
        foreach (var (name, file) in VatFiles()) yield return (name, Of(file.Form == JpkV7Forms.Monthly ? "JPK_V7M (3)" : "JPK_V7K (3)"), JpkVatData.Create(file));
    }

    public static IEnumerable<(string Name, JpkV7File File)> VatFiles() =>
    [
        ("v7m-pelny", Vat(JpkV7Forms.Monthly, 3, Person, true, true)), ("v7m-korekta-deklaracji", Vat(JpkV7Forms.Monthly, 4, Company, true, false, 2)),
        ("v7m-ewidencja", Vat(JpkV7Forms.Monthly, 5, Company, false, true, 2)), ("v7k-kwartal", Vat(JpkV7Forms.Quarterly, 6, Company, true, true)), ("v7k-miesiac", Vat(JpkV7Forms.Quarterly, 7, Person, false, true))
    ];
}
