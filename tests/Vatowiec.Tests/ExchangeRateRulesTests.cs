using Vatowiec.Core.Application;
using Vatowiec.Core.Domain;
using Vatowiec.SharedContracts;

namespace Vatowiec.Tests;

// ADR-095: dzień i tabela kursu (przykłady §6 — numery i daty tabel według API NBP) oraz przeliczenie księgi na złote. Dane fikcyjne.
public sealed class ExchangeRateRulesTests
{
    private const string Sale = DocumentDirection.Sale, Purchase = DocumentDirection.Purchase;

    private static RateSource Source(string direction, string category, DateOnly? issued, DateOnly? sale = null, string? kind = "VAT", bool vatPln = false, bool hasVat = false,
        params RateLine[] lines) =>
        new(direction, kind, "EUR", issued, sale, null, false, false, lines, [new(category, hasVat, vatPln)], []);

    private static async Task<(string? Table, string? Problem)> Table(RateDays days, string currency = "EUR", DateOnly? checkedThrough = null)
    {
        if (days.Problem is { } reason) return (null, reason);
        var rates = new FakeRates(checkedThrough);
        var day = Assert.Single(days.Days);
        var (a, b) = await rates.CheckedThrough();
        var (rate, problem) = ExchangeRateRules.Choose(currency, day, await rates.Before(currency, "A", day), await rates.Before(currency, "B", day), a, b);
        return (rate?.TableNumber, problem);
    }

    [Theory]
    [InlineData("2026-05-04", "083/A/NBP/2026")]
    [InlineData("2026-11-12", "219/A/NBP/2026")]
    [InlineData("2026-01-02", "251/A/NBP/2025")]
    [InlineData("2025-12-29", "248/A/NBP/2025")]
    public async Task DomesticSaleAndCost_LastTableBeforeInvoice(string date, string table)
    {
        var day = DateOnly.Parse(date, System.Globalization.CultureInfo.InvariantCulture);
        Assert.Equal((table, null), await Table(ExchangeRateRules.Vat(Source(Sale, "KR", day))));
        Assert.Equal((table, null), await Table(ExchangeRateRules.Income(Source(Sale, "KR", day))));
        Assert.Equal((table, null), await Table(ExchangeRateRules.Income(Source(Purchase, "KR", day))));
    }

    [Fact]
    public async Task IntraCommunitySupply_VatFromTaxPoint_IncomeFromDelivery()
    {
        // Dostawa w październiku, faktura po 15. dniu następnego miesiąca: obowiązek powstał 15 listopada (niedziela).
        var source = Source(Sale, "WDT", new(2026, 11, 18), new(2026, 10, 20));
        Assert.Equal("221/A/NBP/2026", (await Table(ExchangeRateRules.Vat(source))).Table);
        Assert.Equal([new DateOnly(2026, 10, 20)], ExchangeRateRules.Income(source).Days);
        // Faktura przed 15.: decyduje jej data.
        Assert.Equal([new DateOnly(2026, 11, 12)], ExchangeRateRules.Vat(Source(Purchase, "WNT", new(2026, 11, 12), new(2026, 10, 20))).Days);
        Assert.Contains("dostawy", ExchangeRateRules.Vat(Source(Purchase, "WNT", new(2026, 11, 12))).Problem);
    }

    [Fact]
    public async Task ImportOfServices_DifferentRatesForVatAndCost()
    {
        var source = Source(Purchase, "IM_SERV_EU", new(2026, 4, 29), new(2026, 5, 4));
        Assert.Equal("083/A/NBP/2026", (await Table(ExchangeRateRules.Vat(source))).Table);
        Assert.Equal("081/A/NBP/2026", (await Table(ExchangeRateRules.Income(source))).Table);
        Assert.Contains("wykonania", ExchangeRateRules.Vat(source with { SaleDate = null }).Problem);
        Assert.Contains("zapłata", ExchangeRateRules.Vat(source with { PaidDate = new(2026, 4, 30) }).Problem);
    }

    [Fact]
    public async Task TableB_AndMissingOrOldRates()
    {
        Assert.Equal(("050/B/NBP/2026", null), await Table(new([new(2026, 12, 23)]), "VND"));
        // Dzień jeszcze niesprawdzony przez usługę: kurs czeka, program nie cofa się do starszej tabeli.
        var (table, problem) = await Table(new([new(2026, 11, 13)]), checkedThrough: new(2026, 11, 10));
        Assert.Null(table); Assert.Contains("12.11.2026 nie są jeszcze pobrane", problem);
        Assert.Contains("wpisz kurs ręcznie", (await Table(new([new(2026, 12, 24)]))).Problem);
        Assert.Contains("nie ma kursu USD", (await Table(new([new(2026, 5, 4)]), "USD")).Problem);
    }

    [Fact]
    public void ProgramAsksInsteadOfGuessing()
    {
        DateOnly day = new(2026, 5, 4);
        Assert.Contains("celnego", ExchangeRateRules.Vat(Source(Purchase, "IM", day, day)).Problem);
        Assert.Contains("Banku Centralnego", ExchangeRateRules.Vat(Source(Sale, "OSS", day)).Problem);
        Assert.Contains("metoda kasowa", ExchangeRateRules.Vat(Source(Sale, "KR", day) with { CashMethod = true }).Problem);
        Assert.Contains("datę wystawienia", ExchangeRateRules.Vat(Source(Sale, "KR", null)).Problem);
        Assert.Contains("datę wystawienia", ExchangeRateRules.Income(Source(Purchase, "KR", null, day)).Problem);
        Assert.Contains("kategorię VAT", ExchangeRateRules.Vat(Source(Sale, "KR", day) with { Summaries = [] }).Problem);
        // VAT polskiego sprzedawcy: kwotę w złotych podaje faktura.
        Assert.Contains("podaje sprzedawca", ExchangeRateRules.Vat(Source(Purchase, "KR", day, hasVat: true)).Problem);
        Assert.Null(ExchangeRateRules.Vat(Source(Purchase, "KR", day, hasVat: true, vatPln: true)).Problem);
        Assert.NotNull(ExchangeRateRules.Vat(Source(DocumentDirection.Internal, "KR", day)).Problem);
    }

    [Fact]
    public void CorrectionsAdvancesAndLineDates()
    {
        DateOnly day = new(2026, 5, 4);
        var correction = Source(Sale, "KR", day, kind: "KOR");
        Assert.True(ExchangeRateRules.Vat(correction).FromOriginal); Assert.True(ExchangeRateRules.Income(correction).FromOriginal);
        // Zaliczka: VAT liczy się od niej, przychodem nie jest.
        Assert.True(ExchangeRateRules.Income(Source(Sale, "KR", day, kind: "ZAL")).Skipped);
        Assert.True(ExchangeRateRules.Vat(Source(Sale, "KR", day, kind: "ZAL") with { HasAdvanceRate = true }).Skipped);
        // Każda data pozycji osobno; pozycje z kursem z faktury kursu dokumentu nie potrzebują.
        RateLine a = new("KR", new(2026, 4, 10), false), b = new("KR", new(2026, 4, 20), false);
        Assert.Equal([new(2026, 4, 10), new DateOnly(2026, 4, 20)], ExchangeRateRules.Vat(Source(Sale, "KR", day, lines: [a, b])).Days);
        Assert.True(ExchangeRateRules.Vat(Source(Sale, "KR", day, lines: [a with { HasOwnRate = true }, b with { HasOwnRate = true }])).Skipped);
    }

    private static KpirSourceLine L(decimal? net, decimal? vat, bool before = false, decimal? gross = null) => new("Pozycja", net, vat, gross, 1, before);
    private static KpirSource Ledger(LedgerRate? rate, decimal? deducted, params KpirSourceLine[] lines) => new(1, Purchase, false, "F/1", null, new(2026, 5, 4), null, null, "EUR",
        null, lines, null, deducted, SummaryVat: lines.Sum(x => (x.IsBeforeCorrection ? -1 : 1) * x.Vat), Currency: rate);
    private static KpirSource Convert(KpirSource source, out List<string> blocking) => LedgerCurrency.InZloty(source, blocking = [], []);

    [Fact]
    public void LedgerAmounts_AreRoundedPerLine_LargestLineTakesTheDifference()
    {
        // 3 × 0,33 × 4,25 = 1,4025 każda; suma 0,99 + 100 → 429,2075.
        var result = Convert(Ledger(new(4.25m), null, L(0.33m, 0), L(0.33m, 0), L(0.33m, 0), L(100m, 0)), out var blocking);
        Assert.Empty(blocking);
        Assert.Equal([1.40m, 1.40m, 1.40m, 425.01m], result.Lines.Select(x => x.Net!.Value));
        // Korekta: suma „po − przed” też zgadza się co do grosza.
        var correction = Convert(Ledger(new(4.2537m), null, L(100.01m, 0, true), L(33.34m, 0)), out _);
        Assert.Equal(decimal.Round((33.34m - 100.01m) * 4.2537m, 2, MidpointRounding.AwayFromZero), correction.Lines.Sum(x => (x.IsBeforeCorrection ? -1 : 1) * x.Net!.Value));
    }

    [Fact]
    public void LedgerVat_ComesFromVatRegister_AndMissingRateWaits()
    {
        // VAT w złotych przyjęła ewidencja (inny kurs niż koszt) — do kosztu wchodzi ta sama kwota.
        var result = Convert(Ledger(new(4m, VatPln: 98.90m), 49.45m, L(100m, 23m)), out var blocking);
        Assert.Empty(blocking);
        Assert.Equal((400m, 98.90m, 98.90m), (result.Lines[0].Net!.Value, result.Lines[0].Vat!.Value, result.SummaryVat!.Value));
        Convert(Ledger(new(4m), 49.45m, L(100m, 23m)), out blocking);
        Assert.Contains("VAT dokumentu w złotych", Assert.Single(blocking));
        // Import usług: stopka bez VAT, VAT policzony z pozycji — też w złotych z ewidencji, więc kosztem jest samo netto.
        Assert.Equal(98.90m, Convert(Ledger(new(4m, VatPln: 98.90m), 98.90m, L(100m, 23m)) with { SummaryVat = null }, out blocking).Lines[0].Vat);
        Assert.Empty(blocking);
        Convert(Ledger(new(null), null, L(100m, 0m)), out blocking);
        Assert.Contains("Kurs PIT", Assert.Single(blocking));
        // Złotych nie przelicza się wcale.
        var zloty = Ledger(null, null, L(100m, 23m)) with { CurrencyCode = "PLN" };
        Assert.Same(zloty, Convert(zloty, out blocking)); Assert.Empty(blocking);
    }

    [Fact]
    public void SelfAssessedVat_PartlyDeducted_WaitsForUser()
    {
        var context = new KpirContext(new Dictionary<int, KpirCategory> { [1] = new(1, "KOSZTY", null, IncomeTaxRules.OtherExpenses, false) }, _ => VatStatuses.Active, _ => IncomeTaxForms.Scale);
        string[] Blocking(decimal due, decimal input) => KpirEntryCalculator.Propose(Ledger(new(4m), input, L(100m, 0m, gross: 100m)) with { DueVat = due }, context).Blocking;
        Assert.Contains(Blocking(92m, 46m), x => x.Contains("nieodliczona część"));
        Assert.DoesNotContain(Blocking(92m, 92m), x => x.Contains("nieodliczona część"));
    }
}
