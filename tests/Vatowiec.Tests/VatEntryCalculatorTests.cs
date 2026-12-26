using Vatowiec.Core.Application;
using Vatowiec.Core.Domain;
using Vatowiec.SharedContracts;

namespace Vatowiec.Tests;

// ADR-069 krok 2: silnik „Do ewidencji” na fikcyjnych dokumentach (przykłady z §3.1, §4, §6.3, §7.2, §7.3, §7.3a).
public sealed class VatEntryCalculatorTests
{
    private const int Kr = 1, Wnt = 3, Oss = 9, MarginUsed = 13, Rate23 = 1, Rate8 = 3, RateZw = 8;
    private static readonly DateOnly Today = new(2026, 12, 11);

    private static readonly VatMapRow[] Map =
    [
        new(Kr, Rate23, "K_19", "K_20", null, null, null, null, false),
        new(Kr, Rate8, "K_17", "K_18", null, null, null, null, false),
        new(Kr, RateZw, "K_10", null, null, null, null, null, false),
        new(Wnt, null, null, null, null, "K_23", "K_24", null, false),
        new(Oss, null, null, null, null, null, null, null, true),
        new(MarginUsed, null, "SprzedazVAT_Marza", null, null, null, null, "MR_UZ", false)
    ];

    private static readonly Dictionary<int, VatRegisterSetup> Registers = new()
    {
        [1] = new(1, "Sprzedaż", "Sale", null, false, false, true, false),
        [2] = new(2, "Zakup", "Purchase", 100, false, false, true, false),
        [3] = new(3, "Samochód", "Purchase", 50, false, false, true, false),
        [4] = new(4, "Bez prawa do odliczenia", "Purchase", 0, false, false, true, false),
        [5] = new(5, "Samochód — pełne netto", "Purchase", 50, false, false, false, false),
        [6] = new(6, "Samochód mieszany", "Purchase", 50, false, true, true, false),
        [7] = new(7, "Środki trwałe", "Purchase", 100, true, false, true, false)
    };

    private static VatEntryContext Context(IReadOnlyDictionary<string, IReadOnlySet<int>>? registered = null, string? form = JpkVatForms.Monthly) =>
        new(Map, Registers, new Dictionary<int, decimal?> { [Rate23] = 23, [Rate8] = 8, [RateZw] = null },
            new Dictionary<int, string> { [Kr] = "KR", [Wnt] = "WNT", [Oss] = "OSS", [MarginUsed] = "MARGIN_USED" }, new Dictionary<int, decimal?> { [2026] = 60 }, form, Today,
            registered ?? new Dictionary<string, IReadOnlySet<int>> { ["Sale"] = new HashSet<int>(), ["Purchase"] = new HashSet<int>() },
            registered is null ? new HashSet<string>() : registered.Where(x => x.Value.Count > 0).Select(x => x.Key).ToHashSet());

    private static VatSourceLine Line(int ordinal, decimal net, decimal? vat, DateOnly? date, string? gtu = null, decimal? rate = null, int category = Kr, int? vatRate = Rate23) =>
        new(ordinal, ordinal, null, $"Pozycja {ordinal}", category, vatRate, net, vat, date, false, rate, gtu, null);

    private static VatEntrySource Sale(VatSourceLine[] lines, VatSourceSummary[] summaries, DateOnly issue, DateOnly? sale = null, string? currency = null,
        decimal? rate = null, params string[] descriptions) =>
        new(1, DocumentDirection.Sale, issue, sale, null, null, currency, rate, null, 1, null, lines, summaries, descriptions.ToHashSet());

    private static VatEntrySource Purchase(VatSourceSummary[] summaries, DateOnly issue, DateOnly? received, string? currency = null, decimal? rate = null) =>
        new(2, DocumentDirection.Purchase, issue, null, received, null, currency, rate, null, 1, 2, [], summaries, new HashSet<string>());

    private static decimal Amount(VatEntryDraft entry, string field) => entry.Amounts.Single(x => x.Field == field).Amount;

    [Fact]
    public void Sale_SplitsByLineDates_PutsRoundingInLastPart_AndKeepsGtuPerPart()
    {
        // VAT tylko w stopce: 3 × 0,07 netto → VAT części po 0,02, stopka 0,05 → różnica −0,01 trafia do ostatniej części.
        var doc = Sale([Line(1, 0.07m, null, new(2026, 11, 5), "GTU_12"), Line(2, 0.07m, null, new(2026, 11, 18)), Line(3, 0.07m, null, new(2026, 12, 1))],
            [new(Kr, Rate23, 0.21m, 0.05m, null)], new(2026, 12, 10), descriptions: "TP");
        var result = VatEntryCalculator.Propose(doc, Context(), null);
        Assert.Equal(new[] { 202611, 202611, 202612 }, result.Entries.Select(x => x.Period));
        Assert.Equal(new DateOnly?[] { new(2026, 11, 5), new(2026, 11, 18), new(2026, 12, 1) }, result.Entries.Select(x => x.SaleDate));
        Assert.Equal(new[] { 0.02m, 0.02m, 0.01m }, result.Entries.Select(x => Amount(x, "K_20")));
        Assert.All(result.Entries, x => Assert.Equal(0.07m, Amount(x, "K_19")));
        Assert.All(result.Entries, x => Assert.Contains("TP", x.Markers));
        Assert.Contains("GTU_12", result.Entries[0].Markers);
        Assert.DoesNotContain("GTU_12", result.Entries[1].Markers);
        Assert.Equal(new[] { 1, 2, 3 }, result.Entries.Select(x => Assert.Single(x.Lines).Ordinal));
        Assert.All(result.Entries, x => Assert.Equal(1, x.VatRegisterId));
        Assert.Contains(result.Warnings, x => x.Contains("zasad ogólnych"));
        Assert.DoesNotContain(result.Blocking, x => x.Contains("zasad ogólnych"));
        Assert.All(result.Blocking, x => Assert.Contains(x, result.Warnings));
    }

    [Fact]
    public void Sale_LinesWithoutDates_UseHeaderDateOrDatesChosenInWindow()
    {
        // §7.2 przykład właściciela: pozycje bez P_6A dostają datę z nagłówka; „Data do ewidencji” zmienia tylko ewidencję.
        var doc = Sale([Line(1, 100, 23, null), Line(2, 200, 46, null), Line(3, 300, 69, null)], [new(Kr, Rate23, 600, 138, null)],
            new(2026, 12, 7), new(2026, 12, 1));
        var whole = Assert.Single(VatEntryCalculator.Propose(doc, Context(), null).Entries);
        Assert.Equal((202612, 600m, 138m), (whole.Period, Amount(whole, "K_19"), Amount(whole, "K_20")));
        var split = VatEntryCalculator.Propose(doc, Context(), new(LineDates: [new(1, new(2026, 11, 19)), new(2, new(2026, 11, 19))])).Entries;
        Assert.Equal(new[] { (202611, 300m, 69m), (202612, 300m, 69m) }, split.Select(x => (x.Period, Amount(x, "K_19"), Amount(x, "K_20"))));
        Assert.Equal(new[] { 1, 2 }, split[0].Lines.Select(x => x.Ordinal));
        Assert.Equal(new[] { new VatEntryBaseItem(Kr, Rate23, 300, 69) }, split[0].Bases);
    }

    [Fact]
    public void Sale_InCurrency_ConvertsEachPartWithItsOwnRate()
    {
        // §7.2 „Waluta”: 100 EUR po 4,30 i 100 EUR po 4,40 → 430 + 440 zł; VAT każdej części jej kursem (98,90 i 101,20).
        var doc = Sale([Line(1, 100, 23, new(2026, 11, 20), rate: 4.30m), Line(2, 100, 23, new(2026, 12, 3), rate: 4.40m)],
            [new(Kr, Rate23, 200, 46, 200.10m)], new(2026, 12, 5), currency: "EUR", rate: 4.35m);
        var entries = VatEntryCalculator.Propose(doc, Context(), null).Entries;
        Assert.Equal(new[] { (430m, 98.90m, (decimal?)4.30m), (440m, 101.20m, (decimal?)4.40m) },
            entries.Select(x => (Amount(x, "K_19"), Amount(x, "K_20"), x.ExchangeRate)));
        Assert.Equal(VatEntryRateSource.Line, entries[0].Lines[0].ExchangeRateSource);
    }

    // Decyzja właściciela 2026-12-13: pola K_10–K_47 znaczą to samo we wzorach JPK_V7(1) (od 10.2020), (2) i (3) — XSD MF —
    // więc ewidencja liczy kwoty od października 2020 (wcześniej JPK_VAT z inną numeracją pól). Faktura ze stycznia 2026
    // (wzór 2) i z grudnia 2021 (wzór 1) dostaje kwoty jak dziś; wrzesień 2020 — bez kwot, z uwagą.
    [Fact]
    public void Sale_FromOctober2020_ComputesAmounts_EarlierOnlyByHand()
    {
        foreach (var issued in new[] { new DateOnly(2026, 1, 28), new DateOnly(2021, 12, 15), new DateOnly(2020, 10, 1) })
        {
            var entry = Assert.Single(VatEntryCalculator.Propose(Sale([], [new(Kr, Rate23, 4500, 1035, null)], issued), Context(), null).Entries);
            Assert.Equal((4500m, 1035m), (Amount(entry, "K_19"), Amount(entry, "K_20")));
        }
        var old = VatEntryCalculator.Propose(Sale([], [new(Kr, Rate23, 100, 23, null)], new(2020, 9, 30)), Context(), null);
        Assert.Empty(Assert.Single(old.Entries).Amounts);
        Assert.Contains(old.Warnings, x => x.Contains("przed październikiem 2020"));
        Assert.Contains(old.Blocking, x => x.Contains("przed październikiem 2020"));
        var oss = VatEntryCalculator.Propose(Sale([], [new(Oss, null, 100, 21, null)], new(2026, 12, 5)), Context(), null);
        Assert.Empty(oss.Entries);
        Assert.Contains(oss.Warnings, x => x.Contains("nie trafiają do JPK_V7"));
    }

    // Różnice wzorów: oznaczenia IED/WSTO_EE dopiero od JPK_V7(2) (01.2022), pole K_360 i oznaczenia KSeF dopiero od (3).
    // Kalkulator ich nie wpisuje w miesiącu wcześniejszego wzoru (uwaga wstrzymuje zapis), a ręczny wpis jest odrzucany.
    [Fact]
    public void SchemaDifferences_ByPeriod_MarkersAndK360()
    {
        Assert.Equal(("JPK_V7(3)", "JPK_V7(2)", "JPK_V7(2)", "JPK_V7(1)", "JPK_VAT"),
            (JpkV7Fields.SchemaFor(202602), JpkV7Fields.SchemaFor(202601), JpkV7Fields.SchemaFor(202201), JpkV7Fields.SchemaFor(202112), JpkV7Fields.SchemaFor(202009)));
        Assert.NotNull(JpkV7Fields.MissingMarker("IED", 202112));
        Assert.Null(JpkV7Fields.MissingMarker("IED", 202201));
        Assert.NotNull(JpkV7Fields.MissingMarker("BFK", 202601));
        Assert.Null(JpkV7Fields.MissingMarker("TP", 202010));
        Assert.NotNull(JpkV7Fields.MissingField("K_360", 202601));
        Assert.Null(JpkV7Fields.MissingField("K_360", 202602));
        Assert.Null(JpkV7Fields.MissingField("K_19", 202010));

        var line = Line(1, 100, 23, null) with { Procedure = "IED" };
        var result = VatEntryCalculator.Propose(Sale([line], [new(Kr, Rate23, 100, 23, null)], new(2021, 12, 10)), Context(), null);
        var entry = Assert.Single(result.Entries);
        Assert.DoesNotContain("IED", entry.Markers);
        Assert.Equal(100m, Amount(entry, "K_19"));
        Assert.Contains(result.Blocking, x => x.Contains("Oznaczenia IED nie ma we wzorze JPK_V7(1)"));
        Assert.Contains("IED", Assert.Single(VatEntryCalculator.Propose(Sale([line], [new(Kr, Rate23, 100, 23, null)], new(2022, 1, 10)), Context(), null).Entries).Markers);

        var draft = new VatEntryDraft("Sale", 1, 202601, null, null, null, false, [new("K_360", 10)], ["IED"], [], []);
        Assert.Contains("Amounts", VatEntryRules.Validate(draft, Registers[1]).Keys);
        Assert.Empty(VatEntryRules.Validate(draft with { Period = 202602 }, Registers[1]));
        Assert.Contains("Markers", VatEntryRules.Validate(draft with { Amounts = [], Period = 202112 }, Registers[1]).Keys);
    }

    [Theory]
    [InlineData(3, 200, 46)]     // 50%, netto pomniejszone (domyślnie, jak FakturaXL)
    [InlineData(5, 400, 46)]     // 50%, pełne netto
    [InlineData(6, 120, 27.60)]  // 50% × współczynnik 60% (KIS 0114-KDIP4-1.4012.666.2025.2.SK): 92 × 0,5 × 0,6
    [InlineData(2, 400, 92)]
    public void Purchase_DeductsByRegister(int register, decimal net, decimal vat)
    {
        var doc = Purchase([new(Kr, Rate23, 400, 92, null)], new(2026, 11, 20), new(2026, 12, 2));
        var entry = Assert.Single(VatEntryCalculator.Propose(doc, Context(), new(PurchaseRegisterId: register)).Entries);
        Assert.Equal((202612, net, vat), (entry.Period, Amount(entry, "K_42"), Amount(entry, "K_43")));
        Assert.Equal(new[] { new VatEntryBaseItem(Kr, Rate23, 400, 92) }, entry.Bases);
        if (register == 6) Assert.Equal(((short?)2026, (decimal?)60m), (entry.ProportionYear, entry.ProportionPercent));
    }

    [Fact]
    public void Purchase_FixedAssets_NoDeduction_AndMissingProportion()
    {
        var doc = Purchase([new(Kr, Rate23, 1000, 230, null)], new(2026, 12, 1), new(2026, 12, 1));
        var assets = Assert.Single(VatEntryCalculator.Propose(doc, Context(), new(PurchaseRegisterId: 7)).Entries);
        Assert.Equal((1000m, 230m), (Amount(assets, "K_40"), Amount(assets, "K_41")));
        var none = Assert.Single(VatEntryCalculator.Propose(doc, Context(), new(PurchaseRegisterId: 4)).Entries);
        Assert.Equal((false, VatEntryExclusion.NoDeduction), (none.ExportToJpk, none.ExclusionReason));
        Assert.Empty(none.Amounts);
        var missing = VatEntryCalculator.Propose(doc, Context(), new(PurchaseRegisterId: 6, ProportionYear: 2025));
        Assert.Empty(Assert.Single(missing.Entries).Amounts);
        Assert.Contains(missing.Warnings, x => x.Contains("Brak współczynnika z art. 90 na rok 2025"));
    }

    [Fact]
    public void Purchase_Wnt_CreatesBuyerSaleEntryAndPurchaseEntry()
    {
        // §7.3a: faktura zagraniczna bez polskiego VAT — należny 23% od podstawy w złotych, odliczenie według rejestru.
        var doc = Purchase([new(Wnt, null, 1000, 0, null)], new(2026, 12, 3), new(2026, 12, 8), "EUR", 4.30m);
        var result = VatEntryCalculator.Propose(doc, Context(), new(BuyerRateId: Rate23));
        var buyer = result.Entries.Single(x => x.Register == "Sale");
        Assert.True(buyer.BuyerSide);
        Assert.Equal((4300m, 989m), (Amount(buyer, "K_23"), Amount(buyer, "K_24")));
        Assert.Empty(buyer.Markers);
        var purchase = result.Entries.Single(x => x.Register == "Purchase");
        Assert.Equal((buyer.Period, 4300m, 989m), (purchase.Period, Amount(purchase, "K_42"), Amount(purchase, "K_43")));
        Assert.Empty(result.Blocking);
    }

    [Fact]
    public void Proposal_SkipsLinesAlreadyRegistered()
    {
        var doc = Sale([Line(1, 100, 23, new(2026, 11, 5)), Line(2, 100, 23, new(2026, 12, 5))], [new(Kr, Rate23, 200, 46, null)], new(2026, 12, 6));
        var registered = new Dictionary<string, IReadOnlySet<int>> { ["Sale"] = new HashSet<int> { 1 }, ["Purchase"] = new HashSet<int>() };
        var result = VatEntryCalculator.Propose(doc, Context(registered), null);
        var entry = Assert.Single(result.Entries);
        Assert.Equal((202612, 2), (entry.Period, Assert.Single(entry.Lines).Ordinal));
        Assert.Equal(new[] { "Sale" }, result.Lines[0].RegisteredIn);
    }

    [Fact]
    public void DeductionWindow_Warns()
    {
        var warnings = new List<string>();
        VatEntryCalculator.DeductionWindow(202601, 202604, JpkVatForms.Monthly, warnings.Add);
        Assert.Empty(warnings);
        VatEntryCalculator.DeductionWindow(202601, 202605, JpkVatForms.Monthly, warnings.Add);
        Assert.Contains("termin bieżącego odliczenia minął (2026-04)", warnings.Single(), StringComparison.OrdinalIgnoreCase);
        warnings.Clear();
        VatEntryCalculator.DeductionWindow(202601, 202609, JpkVatForms.Quarterly, warnings.Add); // kwartał prawa + dwa następne
        Assert.Empty(warnings);
        VatEntryCalculator.DeductionWindow(202601, 202610, JpkVatForms.Quarterly, warnings.Add);
        Assert.Single(warnings);
    }

    // Wpis zbiorczy (ekran Rejestry VAT) wstrzymują tylko uwagi wymagające decyzji (zgłoszenie właściciela 2026-12-11,
    // Madline, październik). Program nie uznaje sam okresu za rozliczony — decyduje użytkownik. Pozycje bez kategorii,
    // gdy kwoty pochodzą w całości ze stopki, są informacją.
    [Fact]
    public void Blocking_NoSettledPeriodGuess_FooterFallbackInformational_KeepsDroppedLine()
    {
        var october = Sale([Line(1, 100, 23, null)], [new(Kr, Rate23, 100, 23, null)], new(2026, 10, 30));
        var result = VatEntryCalculator.Propose(october, Context(), null);
        Assert.Equal(202610, Assert.Single(result.Entries).Period);
        Assert.DoesNotContain(result.Warnings, x => x.Contains("rozliczony"));
        Assert.Empty(result.Blocking);

        var footer = Sale([Line(1, 9500, null, null) with { CategoryId = null }], [new(Kr, Rate23, 9500, 2185, null)], new(2026, 11, 20));
        var fromFooter = VatEntryCalculator.Propose(footer, Context(), null);
        Assert.Equal(2185m, Amount(Assert.Single(fromFooter.Entries), "K_20"));
        Assert.Contains(fromFooter.Warnings, x => x.Contains("ze stopki"));
        Assert.Empty(fromFooter.Blocking);

        var mixed = Sale([Line(1, 100, 23, null), Line(2, 50, null, null) with { CategoryId = null }], [new(Kr, Rate23, 100, 23, null)], new(2026, 11, 20));
        Assert.Contains(VatEntryCalculator.Propose(mixed, Context(), null).Blocking, x => x.Contains("pominięta"));
    }

    // §7.13 (zgłoszenie właściciela 2026-12-23): źródłem kwot jest stopka VAT, a pozycje tylko dzielą ją na daty.
    private static VatSourceLine Gross(int ordinal, decimal gross, DateOnly? date = null, int? rate = Rate23) =>
        Line(ordinal, 0, null, date, vatRate: rate) with { Net = null, Gross = gross };

    [Fact]
    public void Footer_IsTheSource_WhenLinesHaveOnlyGrossAmount()
    {
        var purchase = Purchase([new(Kr, Rate23, 194.31m, 44.69m, null)], Today, Today) with { Lines = [Gross(1, 239)] };
        var result = VatEntryCalculator.Propose(purchase, Context(), null);
        Assert.Empty(result.Blocking);
        var entry = Assert.Single(result.Entries);
        Assert.Equal((194.31m, 44.69m), (Amount(entry, "K_42"), Amount(entry, "K_43")));
        Assert.Equal([new VatEntryBaseItem(Kr, Rate23, 194.31m, 44.69m)], entry.Bases);
        Assert.Equal((194.31m, 44.69m), (result.Lines[0].NetAmount, result.Lines[0].VatAmount));

        // Podział na daty: części liczone od brutto, a razem dokładnie stopka.
        var sale = Sale([Gross(1, 10, new(2026, 11, 5)), Gross(2, 10, new(2026, 11, 18)), Gross(3, 10, new(2026, 12, 1))],
            [new(Kr, Rate23, 24.39m, 5.61m, null)], new(2026, 12, 10));
        var split = VatEntryCalculator.Propose(sale, Context(), null);
        Assert.Empty(split.Blocking);
        Assert.Equal(3, split.Entries.Length);
        Assert.Equal((24.39m, 5.61m), (split.Entries.Sum(x => Amount(x, "K_19")), split.Entries.Sum(x => Amount(x, "K_20"))));
    }

    [Fact]
    public void Footer_IsTheSource_WhenLinesDifferOrMissAGroup()
    {
        // Pozycje zaokrąglone inaczej albo z błędem wystawcy — jeden wpis bierze stopkę, a większa różnica jest informacją.
        var different = Purchase([new(Kr, Rate23, 100, 23, null)], Today, Today) with { Lines = [Line(1, 90, 20.70m, null)] };
        var result = VatEntryCalculator.Propose(different, Context(), null);
        Assert.Empty(result.Blocking);
        Assert.Equal((100m, 23m), (Amount(result.Entries[0], "K_42"), Amount(result.Entries[0], "K_43")));
        Assert.Contains(result.Warnings, x => x.Contains("przyjęto kwoty ze stopki"));
        // Podział na daty nie wie, czyja jest różnica — decyduje użytkownik.
        var dated = Sale([Line(1, 50, 11.50m, new(2026, 11, 5)), Line(2, 40, 9.20m, Today)], [new(Kr, Rate23, 100, 23, null)], Today);
        Assert.Contains(VatEntryCalculator.Propose(dated, Context(), null).Blocking, x => x.Contains("różni się od stopki"));

        // Grupa stopki bez pozycji: przy jednym wpisie wchodzi ze stopki, przy kilku datach nie wiadomo dokąd.
        VatSourceSummary[] footer = [new(Kr, Rate23, 100, 23, null), new(Kr, Rate8, 50, 4, null)];
        var whole = VatEntryCalculator.Propose(Sale([Line(1, 100, 23, null)], footer, Today), Context(), null);
        Assert.Empty(whole.Blocking);
        Assert.Equal((100m, 50m), (Amount(whole.Entries[0], "K_19"), Amount(whole.Entries[0], "K_17")));
        var parts = VatEntryCalculator.Propose(Sale([Line(1, 60, 13.80m, new(2026, 11, 5)), Line(2, 40, 9.20m, Today)], footer, Today), Context(), null);
        Assert.Contains(parts.Blocking, x => x.Contains("nie wiadomo, do której daty"));
        // Pozycja i stopka w różnych stawkach — sprzeczność, bez zgadywania.
        var conflict = VatEntryCalculator.Propose(Sale([Line(1, 100, 23, null)], [new(Kr, Rate8, 100, 8, null)], Today), Context(), null);
        Assert.Contains(conflict.Blocking, x => x.Contains("popraw pozycje albo stopkę"));
    }

    [Fact]
    public void LineAmounts_AreCompletedToTheFooter_OnlyWhereTheInvoiceGivesNone()
    {
        var rates = new Dictionary<int, decimal?> { [Rate23] = 23, [RateZw] = null };
        DocumentLineAmounts.Line L(int? rate, decimal? net, decimal? vat, decimal? gross) => new(Kr, rate, net, vat, gross, false);
        var amounts = DocumentLineAmounts.Complete([L(Rate23, null, null, 10), L(Rate23, null, null, 10), L(Rate23, null, null, 10.01m), L(RateZw, null, null, 50)],
            [new(Kr, Rate23, 24.40m, 5.61m, null), new(Kr, RateZw, 50, null, null)], rates);
        Assert.Equal((24.40m, 5.61m), (amounts.Take(3).Sum(x => x.Net), amounts.Take(3).Sum(x => x.Vat)));
        Assert.Equal((50m, 0m), amounts[3]);
        // Kwoty podane na fakturze zostają, a bez stawki program nie zgaduje podatku.
        Assert.Equal((90m, 20m), DocumentLineAmounts.Complete([L(Rate23, 90, 20, null)], [new(Kr, Rate23, 90.01m, 20.01m, null)], rates)[0]);
        Assert.Equal(((decimal?)null, (decimal?)null), DocumentLineAmounts.Complete([L(null, null, null, 100)], [], rates)[0]);
    }

    [Fact]
    public void LineMatching_UsesOnlyUnambiguousKeysAndConfirmsCopy()
    {
        VatSourceLine Current(int ordinal, int? number, string? uid, decimal net) => new(ordinal, number, uid, null, Kr, Rate23, net, 23, null, false, null, null, null);
        var stored = new VatStoredLine[] { new(1, 10, "A", 100, 23, Kr, Rate23), new(2, null, null, 200, 23, Kr, Rate23), new(3, 5, null, 300, 23, Kr, Rate23) };
        // Pozycje przestawione i ponumerowane od nowa: A po LineUid, druga po Ordinal (bez numeru), trzecia — numer 5 dwa razy.
        var current = new[] { Current(1, 5, null, 300), Current(2, null, null, 200), Current(3, 10, "A", 100), Current(4, 5, null, 400) };
        Assert.Equal(new int?[] { 3, 2, null }, VatEntryRules.Match(stored, current));
        // Zgodny klucz, ale inna kwota — „nie dopasowano”.
        Assert.Equal(new int?[] { null }, VatEntryRules.Match([stored[0]], [Current(1, 10, "A", 101)]));
    }

    // ADR-055 §10: dokument, który wymaga uwagi, nie znika z listy do ujęcia i nie trafia do ewidencji zbiorczo.
    [Fact]
    public void Attention_KeepsDocumentOnPendingListAndBlocksOnlyBatch()
    {
        var empty = Sale([], [], new(2026, 12, 1));
        Assert.Equal(VatCoverageStates.NotApplicable, VatEntryRules.Coverage("Sale", empty, Map, [], null, null).State);
        Assert.Equal(VatCoverageStates.None, VatEntryRules.Coverage("Sale", empty with { Attention = "Brak pliku." }, Map, [], null, null).State);
        Assert.Equal(VatCoverageStates.NotApplicable, VatEntryRules.Coverage("Purchase", empty with { Attention = "Brak pliku." }, Map, [], null, null).State);

        var doc = Sale([], [new(Kr, Rate23, 100, 23, null)], new(2026, 12, 1)) with { Attention = "Sprawdź stawkę." };
        var full = new VatCoverageEntry("Sale", "Regular", false, [new(Kr, Rate23, 100, 23)]);
        Assert.Equal(VatCoverageStates.Check, VatEntryRules.Coverage("Sale", doc, Map, [full], null, null).State);
        Assert.Equal(VatCoverageStates.Full, VatEntryRules.Coverage("Sale", doc with { Attention = null }, Map, [full], null, null).State);

        var proposal = VatEntryCalculator.Propose(doc, Context(), null);
        Assert.Single(proposal.Entries); // pojedynczy wpis nadal możliwy
        Assert.Contains("Sprawdź stawkę", Assert.Single(proposal.Blocking));
        Assert.Empty(VatEntryCalculator.Propose(doc with { Attention = null }, Context(), null).Blocking);
    }

    [Fact]
    public void Coverage_ByGroupsOfTheSummary()
    {
        var doc = Sale([], [new(Kr, Rate23, 100, 23, null), new(Kr, Rate8, 100, 8, null)], new(2026, 12, 1));
        VatDocumentCoverage State(params VatCoverageEntry[] entries) => VatEntryRules.Coverage("Sale", doc, Map, entries, null, null);
        Assert.Equal(VatCoverageStates.None, State().State);
        // Jeden wiersz z podstawą 231 zł, ale obejmujący tylko grupę 23% — dokument ujęty częściowo (N-06).
        Assert.Equal(VatCoverageStates.Partial, State(new VatCoverageEntry("Sale", "Regular", false, [new(Kr, Rate23, 100, 23)])).State);
        Assert.Equal(VatCoverageStates.Full, State(new VatCoverageEntry("Sale", "Regular", false, [new(Kr, Rate23, 100, 23), new(Kr, Rate8, 100, 8)])).State);
        Assert.Equal(VatCoverageStates.Unknown, State(new VatCoverageEntry("Sale", "Regular", false, [])).State);
        Assert.Equal(VatCoverageStates.Check, State(new VatCoverageEntry("Sale", "Regular", true, [new(Kr, Rate23, 100, 23)])).State);
        Assert.Equal(VatCoverageStates.Reviewed, VatEntryRules.Coverage("Sale", doc, Map, [], "Rozpatrzono", "AAAA").State);
        // Ulga na złe długi nie liczy się do kompletności.
        Assert.Equal(VatCoverageStates.Partial, State(new VatCoverageEntry("Sale", "Regular", false, [new(Kr, Rate23, 100, 23)]),
            new VatCoverageEntry("Sale", "BadDebt", false, [new(Kr, Rate8, 100, 8)])).State);
    }

    [Fact]
    public void Validation_ChecksSideFieldsMarkersAndExclusion()
    {
        var draft = new VatEntryDraft("Sale", 1, 202612, null, null, null, false, [new("K_19", 100), new("K_20", 23)], ["GTU_12", "TP"], [], []);
        Assert.Empty(VatEntryRules.Validate(draft, Registers[1]));
        Assert.Contains("VatRegisterId", VatEntryRules.Validate(draft, Registers[2]).Keys);
        Assert.Contains("Amounts", VatEntryRules.Validate(draft with { Amounts = [new("K_42", 1)] }, Registers[1]).Keys);
        Assert.Contains("Amounts", VatEntryRules.Validate(draft with { Amounts = [new("K_19", 1.005m)] }, Registers[1]).Keys);
        Assert.Contains("Markers", VatEntryRules.Validate(draft with { Markers = ["MK"] }, Registers[1]).Keys);
        Assert.Contains("Markers", VatEntryRules.Validate(draft with { Markers = ["RO", "FP"] }, Registers[1]).Keys);
        Assert.Contains("Period", VatEntryRules.Validate(draft with { Period = 202613 }, Registers[1]).Keys);
        Assert.Contains("ExclusionReason", VatEntryRules.Validate(draft with { ExportToJpk = false }, Registers[1]).Keys);
        Assert.Empty(VatEntryRules.Validate(draft with { ExportToJpk = false, ExclusionReason = "Manual" }, Registers[1]));
        Assert.Empty(VatEntryRules.Validate(draft with { EventKind = "Correction" }, Registers[1]));
        Assert.Contains("EventKind", VatEntryRules.Validate(draft with { EventKind = "Unknown" }, Registers[1]).Keys);
        Assert.Contains("PaymentDueDate", VatEntryRules.Validate(draft with { EventKind = "BadDebt" }, Registers[1]).Keys);
        var relief = draft with { EventKind = "BadDebt", PaymentDueDate = new(2026, 7, 1) };
        Assert.Contains("Markers", VatEntryRules.Validate(relief, Registers[1]).Keys);
        Assert.Empty(VatEntryRules.Validate(relief with { Amounts = [new("K_19", -100), new("K_20", -23)], Markers = ["KorektaPodstawyOpodt"] }, Registers[1]));
        var paid = VatEntryRules.Validate(draft with { EventKind = "BadDebtPaid" }, Registers[1]).Keys;
        Assert.Contains("PaidDate", paid);
        Assert.Contains("RelatedEntryId", paid);
        Assert.Contains("Register", VatEntryRules.Validate(draft with { EventKind = "DebtorCorr" }, Registers[1]).Keys);
        Assert.Contains("RelatedEntryId", VatEntryRules.Validate(draft with { PaidDate = new(2026, 7, 1) }, Registers[1]).Keys);
    }

    // §7.12: faktura korygująca — skutek korekty („stan przed” ze znakiem przeciwnym), jeden wiersz „Korekta”, miesiąc
    // według kierunku i miejsca wystawienia (KSeF), przy zwiększeniu — według skutku wskazanego przez wystawcę.
    private static VatEntrySource SaleCorrection(DateTimeOffset? ksef, byte? effect = null, params int[] originalPeriods) =>
        Sale([Line(1, 100, 23, new(2026, 9, 10)) with { IsBeforeCorrection = true }, Line(2, 80, 18.40m, new(2026, 9, 10))],
            [new(Kr, Rate23, -20, -4.60m, null)], new(2026, 11, 2)) with
        {
            InvoiceKind = "KOR",
            KsefAssignedAt = ksef,
            Correction = new(effect, null, new Dictionary<string, int[]> { ["Sale"] = originalPeriods })
        };

    [Fact]
    public void SaleCorrection_Decrease_KsefMonth_OutsideKsefNeedsDecision()
    {
        var result = VatEntryCalculator.Propose(SaleCorrection(new DateTimeOffset(2026, 11, 30, 23, 30, 0, TimeSpan.Zero)), Context(), null);
        var entry = Assert.Single(result.Entries);
        Assert.Equal(("Correction", 202612), (entry.EventKind, entry.Period)); // 30.11 23:30 UTC = 1.12 czasu polskiego
        Assert.Equal((-20m, -4.60m), (Amount(entry, "K_19"), Amount(entry, "K_20")));
        Assert.Empty(result.Blocking);

        var outside = VatEntryCalculator.Propose(SaleCorrection(null), Context(), null);
        Assert.Equal(202611, Assert.Single(outside.Entries).Period);
        Assert.Contains(outside.Blocking, x => x.Contains("poza KSeF"));
        Assert.Empty(VatEntryCalculator.Propose(SaleCorrection(null), Context(), new(SalePeriod: 202612)).Blocking);
    }

    [Fact]
    public void SaleCorrection_Increase_UsesOriginalPeriodOnlyWithIssuerEffect()
    {
        VatEntrySource Increase(byte? effect, params int[] periods)
        {
            var doc = SaleCorrection(null, effect, periods);
            return doc with { Lines = [.. doc.Lines.Select(x => x with { IsBeforeCorrection = !x.IsBeforeCorrection })], Summaries = [new(Kr, Rate23, 20, 4.60m, null)] };
        }
        var pierwotna = VatEntryCalculator.Propose(Increase(1, 202609), Context(), null);
        Assert.Equal(202609, Assert.Single(pierwotna.Entries).Period);
        Assert.Equal(20m, Amount(pierwotna.Entries[0], "K_19"));
        Assert.Empty(pierwotna.Blocking);
        Assert.Contains(VatEntryCalculator.Propose(Increase(1), Context(), null).Blocking, x => x.Contains("nie ma w ewidencji"));
        Assert.Contains(VatEntryCalculator.Propose(Increase(1, 202608, 202609), Context(), null).Blocking, x => x.Contains("kilku miesiącach"));
        Assert.Empty(VatEntryCalculator.Propose(Increase(2), Context(), null).Blocking);
        Assert.Equal(202611, VatEntryCalculator.Propose(Increase(2), Context(), null).Entries[0].Period);
        Assert.Contains(VatEntryCalculator.Propose(Increase(null), Context(), null).Blocking, x => x.Contains("według przyczyny"));
    }

    [Fact]
    public void PurchaseCorrection_Decrease_MonthOfReceiptOrLaterDeduction_NoDeductionWindow()
    {
        var doc = Purchase([new(Kr, Rate23, -100, -23, null)], new(2026, 5, 4), new(2026, 11, 5)) with
        {
            InvoiceKind = "KOR",
            Correction = new(null, null, new Dictionary<string, int[]> { ["Purchase"] = [202605] })
        };
        var result = VatEntryCalculator.Propose(doc, Context(), null);
        var entry = Assert.Single(result.Entries);
        Assert.Equal(("Correction", 202611), (entry.EventKind, entry.Period));
        Assert.Equal((-100m, -23m), (Amount(entry, "K_42"), Amount(entry, "K_43")));
        Assert.DoesNotContain(result.Warnings, x => x.Contains("Termin bieżącego odliczenia"));
        Assert.Empty(result.Blocking);

        var laterDeduction = doc with { Correction = new(null, null, new Dictionary<string, int[]> { ["Purchase"] = [202612] }) };
        Assert.Equal(202612, Assert.Single(VatEntryCalculator.Propose(laterDeduction, Context(), null).Entries).Period);

        // Inny miesiąc przy zmniejszeniu — informacja, bez okna odliczenia; zwiększenie — jak zwykłe odliczenie (§7.3).
        var late = VatEntryCalculator.Propose(doc, Context(), new(PurchasePeriod: 202704));
        Assert.Contains(late.Warnings, x => x.Contains("wybrano inny"));
        Assert.DoesNotContain(late.Warnings, x => x.Contains("Termin bieżącego odliczenia"));
        var increase = doc with { Summaries = [new(Kr, Rate23, 100, 23, null)] };
        Assert.Contains(VatEntryCalculator.Propose(increase, Context(), new(PurchasePeriod: 202704)).Warnings, x => x.Contains("Termin bieżącego odliczenia"));
    }

    [Fact]
    public void CorrectionEntry_CountsTowardOwnDocumentCoverage()
    {
        var doc = SaleCorrection(null);
        var entry = new VatCoverageEntry("Sale", "Correction", false, [new(Kr, Rate23, -20, -4.60m)]);
        Assert.Equal(VatCoverageStates.Full, VatEntryRules.Coverage("Sale", doc, Map, [entry], null, null).State);
        var badDebt = entry with { EventKind = "BadDebt" };
        Assert.Equal(VatCoverageStates.Partial, VatEntryRules.Coverage("Sale", doc, Map, [badDebt], null, null).State);
    }

    // §7.7, przykład z ADR: rower kupiony za 1 000 zł, sprzedany za 1 230 zł → marża 230 zł, VAT 43,01 zł, podstawa 186,99 zł.
    [Fact]
    public void Margin_FromPurchaseValue_NegativeMarginZeroVat_EmptyValueNeedsDecision()
    {
        var doc = Sale([Line(1, 1230, null, null, category: MarginUsed, vatRate: null)], [new(MarginUsed, null, 1230, null, null)], new(2026, 12, 5));

        var unit = VatEntryCalculator.Propose(doc, Context(), new(MarginPurchaseValue: 1000, MarginRateId: Rate23, MarginNote: "rower — umowa kupna 12/2026"));
        var entry = Assert.Single(unit.Entries);
        Assert.Equal((1230m, 186.99m, 43.01m), (Amount(entry, "SprzedazVAT_Marza"), Amount(entry, "K_19"), Amount(entry, "K_20")));
        Assert.Equal((1000m, "rower — umowa kupna 12/2026"), (entry.MarginPurchaseValue, entry.MarginNote));
        Assert.Contains("MR_UZ", entry.Markers);
        Assert.Empty(unit.Blocking);

        var loss = Assert.Single(VatEntryCalculator.Propose(doc, Context(), new(MarginPurchaseValue: 1500, MarginRateId: Rate23)).Entries);
        Assert.Equal((-270m, 0m), (Amount(loss, "K_19"), Amount(loss, "K_20")));

        var eight = Assert.Single(VatEntryCalculator.Propose(doc, Context(), new(MarginPurchaseValue: 1000, MarginRateId: Rate8)).Entries);
        Assert.Equal((212.96m, 17.04m), (Amount(eight, "K_17"), Amount(eight, "K_18")));

        var empty = VatEntryCalculator.Propose(doc, Context(), null);
        Assert.Equal(new[] { "SprzedazVAT_Marza" }, Assert.Single(empty.Entries).Amounts.Select(x => x.Field));
        Assert.Null(empty.Entries[0].MarginPurchaseValue);
        Assert.Contains(empty.Blocking, x => x.Contains("wartość nabycia"));
    }

    // §7.11: ulga na złe długi — wiersz korekty tej samej faktury z wierszy ewidencji, kwota rozłożona na stawki.
    [Fact]
    public void Messages_HavePolishAmounts_OnEnglishSystem()
    {
        var bike = Sale([Line(1, 1230, null, null, category: MarginUsed, vatRate: null)], [new(MarginUsed, null, 1230, null, null)], new(2026, 12, 5));
        var margin = EnglishSystem.Run(() => VatEntryCalculator.Propose(bike, Context(), new(MarginPurchaseValue: 1000, MarginRateId: Rate23)));
        Assert.Contains(margin.Warnings, x => x.Contains("Marża 230,00 zł (brutto 1230,00 − nabycie 1000,00): podstawa 186,99, VAT 43,01 według stawki 23%."));

        var footer = Purchase([new(Kr, Rate23, 100, 23, null)], Today, Today) with { Lines = [Line(1, 90, 20.70m, null)] };
        Assert.Contains(EnglishSystem.Run(() => VatEntryCalculator.Propose(footer, Context(), null)).Warnings,
            x => x.Contains("netto 90,00 i VAT 20,70, a stopka VAT 100,00 i 23,00"));
        var dated = Sale([Line(1, 50, 11.50m, new(2026, 11, 5)), Line(2, 40, 9.20m, Today)], [new(Kr, Rate23, 100, 23, null)], Today);
        Assert.Contains(EnglishSystem.Run(() => VatEntryCalculator.Propose(dated, Context(), null)).Blocking, x => x.Contains("różni się od stopki o 10,00"));

        var doc = BadDebtSale();
        VatAdjustmentEntry[] rows = [SaleRow(1, "Regular", 202606, null, 50, 4, 100, 23)];
        var half = EnglishSystem.Run(() => VatBadDebtCalculator.Propose(doc, rows, BadDebt("BadDebt", amount: 88.50m, period: 202611), [new(2026, 7, 1)], Today));
        Assert.Equal("Kwota niezapłacona: 88,50 z 177,00 brutto.", Assert.Single(half.Entries).Notes);
        Assert.Contains(EnglishSystem.Run(() => VatBadDebtCalculator.Propose(doc, rows, BadDebt("BadDebt", amount: 200.50m), [new(2026, 7, 1)], Today)).Blocking,
            x => x.Contains("Kwota 200,50 przekracza brutto faktury 177,00."));
        rows = [.. rows, SaleRow(2, "BadDebt", 202609, null, -50, -4, -100, -23), SaleRow(3, "BadDebtPaid", 202612, 2, 25, 2, 50, 11.50m)];
        Assert.Contains(EnglishSystem.Run(() => VatBadDebtCalculator.Propose(doc, rows, BadDebt("BadDebtPaid", paid: new(2026, 12, 9), amount: 177), [], Today)).Blocking,
            x => x.Contains("zmniejszenia o 88,50"));
    }

    // §7.3: dostawca telefonu, prądu, najmu — liczy się wystawienie i otrzymanie faktury, nie koniec okresu rozliczeniowego.
    [Fact]
    public void Purchase_FromContractorMarkedByReceipt_TakesReceiptMonth()
    {
        var doc = Purchase([new(Kr, Rate23, 100, 23, null)], new(2026, 7, 15), new(2026, 7, 16)) with { SaleDate = new(2026, 8, 9) };
        Assert.Equal(202608, VatEntryCalculator.Propose(doc, Context(), null).Entries.Single().Period);
        var marked = VatEntryCalculator.Propose(doc with { ByReceipt = true }, Context(), null);
        Assert.Equal(202607, marked.Entries.Single().Period);
        Assert.Empty(marked.Blocking);
        Assert.Contains(marked.Warnings, x => x.Contains("ustawiono na karcie kontrahenta"));
        // Dzień nadania numeru KSeF w czasie polskim ma pierwszeństwo przed datą otrzymania.
        Assert.Equal(202608, VatEntryCalculator.Propose(doc with { ByReceipt = true, KsefAssignedAt = new(2026, 7, 31, 22, 30, 0, TimeSpan.Zero) }, Context(), null).Entries.Single().Period);
        // Data operacji w tym samym miesiącu — znacznik niczego nie zmienia i o niczym nie informuje.
        Assert.DoesNotContain(VatEntryCalculator.Propose(doc with { ByReceipt = true, SaleDate = null }, Context(), null).Warnings, x => x.Contains("karcie kontrahenta"));
    }

    // §7.3: metoda kasowa sprzedawcy — miesiąc zapłaty, nigdy wcześniej niż otrzymanie faktury; bez pewnej zapłaty program nie zgaduje.
    [Fact]
    public void Purchase_FromCashMethodSeller_WaitsForPayment()
    {
        var doc = Purchase([new(Kr, Rate23, 100, 23, null)], new(2026, 7, 15), new(2026, 7, 16)) with { Descriptions = new HashSet<string> { "CASH" }, Total = 123, ByReceipt = true };
        VatEntryCalculation Of(VatEntryProposalRequest? choice, params VatSourcePayment[] paid) => VatEntryCalculator.Propose(doc with { Paid = paid }, Context(), choice);

        var unpaid = Of(null);
        Assert.Empty(unpaid.Entries);
        Assert.Contains("Data zapłaty", Assert.Single(unpaid.Blocking));
        // Miesiąc wskazany przez użytkownika: wpis powstaje, a uwaga jest tylko informacją.
        var chosen = Of(new(PurchasePeriod: 202609));
        Assert.Equal(202609, chosen.Entries.Single().Period);
        Assert.Empty(chosen.Blocking);
        Assert.Contains(chosen.Warnings, x => x.Contains("metodą kasową"));

        var paid = Of(null, new VatSourcePayment(new(2026, 9, 3), null));
        Assert.Equal(202609, paid.Entries.Single().Period);
        Assert.Contains("MK", paid.Entries.Single().Markers);
        Assert.Empty(paid.Blocking);
        // Zapłata przed otrzymaniem faktury.
        Assert.Equal(202607, Of(null, new VatSourcePayment(new(2026, 6, 30), null)).Entries.Single().Period);
        // Wcześniejszy miesiąc niż zapłata — ostrzeżenie.
        Assert.Contains(Of(new(PurchasePeriod: 202607), new VatSourcePayment(new(2026, 9, 3), null)).Warnings, x => x.Contains("wcześniejszy niż powstanie prawa"));

        // Zapłaty częściowe: cała kwota w jednym miesiącu — jak zapłata jednorazowa; część albo różne miesiące — decyduje użytkownik.
        Assert.Equal(202609, Of(null, new VatSourcePayment(new(2026, 9, 3), 100), new VatSourcePayment(new(2026, 9, 20), 23)).Entries.Single().Period);
        Assert.Contains("tylko część", Assert.Single(Of(null, new VatSourcePayment(new(2026, 9, 3), 100)).Blocking));
        Assert.Contains("różnych miesięcy", Assert.Single(Of(null, new VatSourcePayment(new(2026, 9, 3), 100), new VatSourcePayment(new(2026, 10, 2), 23)).Blocking));

        // Rejestr bez prawa do odliczenia nie czeka na zapłatę.
        Assert.Equal(202607, Of(new(PurchaseRegisterId: 4)).Entries.Single().Period);
    }

    private static VatEntrySource BadDebtSale() => Sale([], [new(Kr, Rate23, 100, 23, null), new(Kr, Rate8, 50, 4, null)], new(2026, 6, 1));

    private static VatAdjustmentEntry SaleRow(int id, string kind, int period, int? related, decimal k17, decimal k18, decimal k19, decimal k20) =>
        new(id, "Sale", kind, 1, period, related, [new("K_17", k17), new("K_18", k18), new("K_19", k19), new("K_20", k20)], false);

    private static VatBadDebtRequest BadDebt(string kind, DateOnly? due = null, DateOnly? paid = null, decimal? amount = null, int? period = null, int? related = null) =>
        new(kind, period, due, paid, amount, related);

    [Fact]
    public void BadDebt_Sale_ReducesInMonthOf90thDay_SplitsAmountByRates()
    {
        var doc = BadDebtSale();
        var rows = new[] { SaleRow(1, "Regular", 202606, null, 50, 4, 100, 23) };
        var whole = VatBadDebtCalculator.Propose(doc, rows, BadDebt("BadDebt"), [new(2026, 7, 1)], Today);
        Assert.Empty(whole.Blocking);
        var entry = Assert.Single(whole.Entries);
        Assert.Equal(202609, entry.Period); // 1 lipca + 90 dni = 29 września
        Assert.Equal(new DateOnly(2026, 7, 1), entry.PaymentDueDate);
        Assert.Equal("BadDebt", entry.EventKind);
        Assert.Equal(new[] { "KorektaPodstawyOpodt" }, entry.Markers);
        Assert.Equal(new[] { -50m, -4m, -100m, -23m }, entry.Amounts.Select(x => x.Amount));
        Assert.Null(VatEntryRules.Validate(entry, Registers[1]).Keys.FirstOrDefault());

        // Połowa brutto (88,50 zł) — połowa każdej stawki; inny miesiąc niż 90. dnia to tylko uwaga (decyduje użytkownik).
        var half = VatBadDebtCalculator.Propose(doc, rows, BadDebt("BadDebt", amount: 88.50m, period: 202611), [new(2026, 7, 1)], Today);
        Assert.Empty(half.Blocking);
        Assert.Contains(half.Warnings, x => x.Contains("90. dnia"));
        Assert.Equal(202611, half.Entries[0].Period);
        Assert.Equal(new[] { -25m, -2m, -50m, -11.50m }, half.Entries[0].Amounts.Select(x => x.Amount));

        // Bez terminu, kilka rat bez wyboru, 90. dzień w przyszłości — wstrzymane.
        Assert.Contains(VatBadDebtCalculator.Propose(doc, rows, BadDebt("BadDebt"), [], Today).Blocking, x => x.Contains("termin płatności"));
        Assert.Contains(VatBadDebtCalculator.Propose(doc, rows, BadDebt("BadDebt"), [new(2026, 6, 1), new(2026, 7, 1)], Today).Blocking, x => x.Contains("kilka terminów"));
        Assert.Contains(VatBadDebtCalculator.Propose(doc, rows, BadDebt("BadDebt"), [new(2026, 10, 1)], Today).Blocking, x => x.Contains("jeszcze nie przysługuje"));
        // Faktura bez wierszy ewidencji — najpierw ewidencja.
        Assert.Contains(VatBadDebtCalculator.Propose(doc, [], BadDebt("BadDebt"), [new(2026, 7, 1)], Today).Blocking, x => x.Contains("najpierw ujmij"));
    }

    // Przegląd 98c977d, R06: kolejna ulga obejmuje najwyżej to, czego nie objęły wcześniejsze.
    [Fact]
    public void BadDebt_NextReduction_IsLimitedByEarlierOnes()
    {
        var doc = BadDebtSale();
        var rows = new List<VatAdjustmentEntry> { SaleRow(1, "Regular", 202606, null, 50, 4, 100, 23) };
        VatEntryCalculation Next(decimal? amount = null) => VatBadDebtCalculator.Propose(doc, rows, BadDebt("BadDebt", new(2026, 7, 1), amount: amount), [new(2026, 6, 1), new(2026, 7, 1)], Today);
        rows.Add(new(2, "Sale", "BadDebt", 1, 202608, null, Next(100m).Entries.Single().Amounts, false));
        Assert.Contains(Next(100m).Blocking, x => x.Contains("zostało 77,00 brutto"));
        // Bez podanej kwoty — dokładnie reszta, co do grosza w każdym polu.
        var rest = Assert.Single(Next().Entries);
        rows.Add(new(3, "Sale", "BadDebt", 1, 202609, null, rest.Amounts, false));
        Assert.Equal([-50m, -4m, -100m, -23m], new[] { "K_17", "K_18", "K_19", "K_20" }.Select(f => rows.Skip(1).SelectMany(x => x.Amounts).Where(x => x.Field == f).Sum(x => x.Amount)));
        Assert.Null(VatBadDebtCalculator.Exceeded(rows));
        // Zapłata nie odnawia limitu: zapłaconej należności nie zalicza się drugi raz do ulgi.
        rows.Add(SaleRow(4, "BadDebtPaid", 202612, 3, 1, 0, 1, 0));
        Assert.Contains(Next(1m).Blocking, x => x.Contains("całą fakturę"));

        // Zapis sprawdza sumę wszystkich wierszy: dwie raty naraz i zapłatę większą niż zmniejszenie.
        VatAdjustmentEntry[] basis = [rows[0]];
        Assert.Contains("o 88,50", VatBadDebtCalculator.Exceeded([.. basis, SaleRow(0, "BadDebt", 202608, null, -50, -4, -100, -23), SaleRow(0, "BadDebt", 202609, null, -25, -2, -50, -11.50m)]));
        Assert.Null(VatBadDebtCalculator.Exceeded([.. basis, SaleRow(0, "BadDebt", 202608, null, -25, -2, -50, -11.50m), SaleRow(0, "BadDebt", 202609, null, -25, -2, -50, -11.50m)]));
        Assert.Contains("po zapłacie", VatBadDebtCalculator.Exceeded([.. basis, SaleRow(2, "BadDebt", 202608, null, 0, 0, -50, -11.50m), SaleRow(0, "BadDebtPaid", 202612, 2, 0, 0, 60, 13.80m)]));

        var purchase = Purchase([new(Kr, Rate23, 100, 23, null)], new(2026, 6, 1), new(2026, 6, 3));
        VatAdjustmentEntry[] bought = [new(1, "Purchase", "Regular", 3, 202606, null, [new("K_42", 50), new("K_43", 11.50m)], false), new(2, "Purchase", "DebtorCorr", 3, 202608, null, [new("K_46", -4m)], false)];
        Assert.Equal([new VatRegisterAmountItem("K_46", -7.50m)], VatBadDebtCalculator.Propose(purchase, bought, BadDebt("DebtorCorr", new(2026, 7, 1)), [], Today).Entries.Single().Amounts);
        Assert.NotNull(VatBadDebtCalculator.Exceeded([.. bought, new(0, "Purchase", "DebtorCorr", 3, 202609, null, [new("K_46", -11.50m)], false)]));
    }

    [Fact]
    public void BadDebt_SalePaid_IncreasesInPaymentMonth_LimitedByRemainingReduction()
    {
        var doc = BadDebtSale();
        var rows = new List<VatAdjustmentEntry> { SaleRow(1, "Regular", 202606, null, 50, 4, 100, 23), SaleRow(2, "BadDebt", 202609, null, -50, -4, -100, -23) };

        var first = VatBadDebtCalculator.Propose(doc, rows, BadDebt("BadDebtPaid", paid: new(2026, 12, 3), amount: 88.50m), [], Today);
        Assert.Empty(first.Blocking);
        var entry = Assert.Single(first.Entries);
        Assert.Equal((202612, 2, new DateOnly(2026, 12, 3)), (entry.Period, entry.RelatedEntryId!.Value, entry.PaidDate!.Value));
        Assert.Equal(new[] { 25m, 2m, 50m, 11.50m }, entry.Amounts.Select(x => x.Amount));
        Assert.Null(VatEntryRules.Validate(entry, Registers[1]).Keys.FirstOrDefault());

        // Po zapisaniu pierwszej zapłaty domyślna kwota = reszta; za dużo — wstrzymane.
        rows.Add(SaleRow(3, "BadDebtPaid", 202612, 2, 25, 2, 50, 11.50m));
        var rest = VatBadDebtCalculator.Propose(doc, rows, BadDebt("BadDebtPaid", paid: new(2026, 12, 9)), [], Today);
        Assert.Empty(rest.Blocking);
        Assert.Equal(new[] { 25m, 2m, 50m, 11.50m }, rest.Entries[0].Amounts.Select(x => x.Amount));
        Assert.Contains(VatBadDebtCalculator.Propose(doc, rows, BadDebt("BadDebtPaid", paid: new(2026, 12, 9), amount: 177), [], Today).Blocking,
            x => x.Contains("przekracza pozostałą"));
        // Zapłata bez wcześniejszej ulgi — nie ma czego zwiększyć.
        Assert.Contains(VatBadDebtCalculator.Propose(doc, rows.Take(1).ToList(), BadDebt("BadDebtPaid", paid: new(2026, 12, 9)), [], Today).Blocking,
            x => x.Contains("nie ma czego"));
    }

    [Fact]
    public void BadDebt_Debtor_CorrectsDeductedVat_K46ThenK47_NotForReverseCharge()
    {
        var doc = Purchase([new(Kr, Rate23, 100, 23, null)], new(2026, 6, 1), new(2026, 6, 3));
        var rows = new List<VatAdjustmentEntry> { new(1, "Purchase", "Regular", 3, 202606, null, [new("K_42", 50), new("K_43", 11.50m)], false) };

        var reduction = Assert.Single(VatBadDebtCalculator.Propose(doc, rows, BadDebt("DebtorCorr"), [new(2026, 7, 1)], Today).Entries);
        Assert.Equal(("Purchase", 202609, 3), (reduction.Register, reduction.Period, reduction.VatRegisterId));
        Assert.Equal(new[] { ("K_46", -11.50m) }, reduction.Amounts.Select(x => (x.Field, x.Amount))); // tyle, ile odliczono (rejestr 50%)
        Assert.Empty(reduction.Markers);
        Assert.Null(VatEntryRules.Validate(reduction, Registers[3]).Keys.FirstOrDefault());

        rows.Add(new(2, "Purchase", "DebtorCorr", 3, 202609, null, [new("K_46", -11.50m)], false));
        var paid = Assert.Single(VatBadDebtCalculator.Propose(doc, rows, BadDebt("DebtorPaid", paid: new(2026, 11, 20)), [], Today).Entries);
        Assert.Equal((202611, 2), (paid.Period, paid.RelatedEntryId!.Value));
        Assert.Equal(new[] { ("K_47", 11.50m) }, paid.Amounts.Select(x => (x.Field, x.Amount)));

        // Ulga wierzyciela na dokumencie zakupu i korekta dłużnika przy VAT należnym nabywcy (WNT, RC) — odmowa.
        Assert.Contains(VatBadDebtCalculator.Propose(doc, rows, BadDebt("BadDebt"), [new(2026, 7, 1)], Today).Blocking, x => x.Contains("sprzedaży"));
        var reverse = rows.Append(new(3, "Sale", "Regular", 1, 202606, null, [new("K_10", 100)], true)).ToList();
        Assert.Contains(VatBadDebtCalculator.Propose(doc, reverse, BadDebt("DebtorCorr"), [new(2026, 7, 1)], Today).Blocking, x => x.Contains("krajowych"));
    }

    [Fact]
    public void Stability_MissingInputCannotProduceDraft()
    {
        var purchase = Purchase([new(Wnt, null, 100, 0, null)], Today, Today);
        var margin = Sale([], [new(MarginUsed, null, 123, null, null)], Today);
        foreach (var result in new[]
        {
            VatEntryCalculator.Propose(purchase, Context(), null),
            VatEntryCalculator.Propose(purchase, Context(), new(BuyerRateId: 999)),
            VatEntryCalculator.Propose(margin, Context(), new(MarginPurchaseValue: 100)),
            VatEntryCalculator.Propose(margin with { IssueDate = null }, Context(), null),
            VatEntryCalculator.Propose(purchase with { IssueDate = null, ReceivedDate = null }, Context(), new(BuyerRateId: Rate8))
        })
        {
            Assert.NotEmpty(result.Blocking);
            Assert.Empty(result.Entries);
        }
    }

    [Fact]
    public void Stability_AnotherPassKeepsRoundingOnLatestDate()
    {
        var doc = Sale([Line(1, .07m, null, Today), Line(2, .07m, null, Today.AddDays(1)), Line(3, .07m, null, Today.AddDays(2))],
            [new(Kr, Rate23, .21m, .05m, null)], Today);
        var context = Context(new Dictionary<string, IReadOnlySet<int>> { ["Sale"] = new HashSet<int> { 1, 2 } });
        context = context with
        {
            PriorParts = [new("Sale", Today, [new(Kr, Rate23, .07m, .02m)], false),
            new("Sale", Today.AddDays(1), [new(Kr, Rate23, .07m, .02m)], false)]
        };
        var remaining = Assert.Single(VatEntryCalculator.Propose(doc, context, null).Entries);
        Assert.Equal(.01m, Amount(remaining, "K_20"));
        Assert.Equal(.01m, Assert.Single(remaining.Bases).VatAmount);
        var manual = context with { PriorParts = [context.PriorParts[0] with { Manual = true }, context.PriorParts[1]] };
        Assert.Empty(VatEntryCalculator.Propose(doc, manual, null).Entries);
        var wrong = doc with { Summaries = [new(Kr, Rate23, .21m, 1m, null)] };
        Assert.Empty(VatEntryCalculator.Propose(wrong, context, null).Entries);
    }

    [Fact]
    public void Stability_DatesAndCorrectionsAcrossYearEnd()
    {
        var december = new DateOnly(2026, 12, 31);
        var january = december.AddDays(1);
        var doc = Sale([Line(1, -.07m, null, december), Line(2, -.07m, null, january)], [new(Kr, Rate23, -.14m, -.03m, null)], december);
        var parts = VatEntryCalculator.Propose(doc, Context(), null).Entries;
        Assert.Equal(new[] { 202612, 202701 }, parts.Select(x => x.Period));
        Assert.Equal(-.03m, parts.Sum(x => Amount(x, "K_20")));
        var correction = SaleCorrection(null);
        var row = Assert.Single(VatEntryCalculator.Propose(correction, Context(), new(SalePeriod: 202612)).Entries);
        Assert.Equal("Correction", row.EventKind);
        Assert.Equal(correction.Summaries.Sum(x => x.Vat), row.Bases.Sum(x => x.VatAmount));
        var purchase = Purchase([new(Kr, Rate23, 400, 92, null)], december, january);
        var partial = Assert.Single(VatEntryCalculator.Propose(purchase, Context(), new(PurchaseRegisterId: 6, ProportionYear: 2026)).Entries);
        Assert.Equal((202701, 27.60m, 92m), (partial.Period, Amount(partial, "K_43"), partial.Bases.Single().VatAmount));
    }

    [Fact]
    public void Stability_NoReliefOrPaymentWithoutDate()
    {
        var doc = BadDebtSale();
        var original = SaleRow(1, "Regular", 202606, null, 50, 4, 100, 23);
        Assert.Empty(VatBadDebtCalculator.Propose(doc, [original], BadDebt("BadDebt"), [], Today).Entries);
        Assert.Empty(VatBadDebtCalculator.Propose(doc, [original, SaleRow(2, "BadDebt", 202609, null, -50, -4, -100, -23)],
            BadDebt("BadDebtPaid"), [], Today).Entries);
    }
}
