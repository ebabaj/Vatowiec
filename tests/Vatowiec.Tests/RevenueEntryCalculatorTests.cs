using Vatowiec.Core.Application;
using Vatowiec.Core.Domain;
using Vatowiec.SharedContracts;

namespace Vatowiec.Tests;

// ADR-085 §3.2: „Do ewidencji” na danych fikcyjnych — stawka z kategorii albo podstawowa, kilka stawek i dat, korekty, uwagi wstrzymujące.
public sealed class RevenueEntryCalculatorTests
{
    private static readonly Dictionary<int, KpirCategory> Categories = new()
    {
        [1] = new(1, "KPIR-SPRZEDAZ", "Sprzedaż", IncomeTaxRules.SalesRevenue, false),
        [2] = new(2, "RYC-12", "Usługi IT", null, false, 12m),
        [3] = new(3, "RYC-3", "Handel", null, false, 3m),
        [4] = new(4, "RYC-2", "Produkty rolne", null, false, 2m),
        [5] = new(5, "NKUP", "Nie jest kosztem", null, false),
    };

    private static RevenueContext Context(decimal? rate = null, string? form = IncomeTaxForms.LumpSum, string? vat = VatStatuses.Active) =>
        new(Categories, _ => vat, _ => form, _ => rate, TaxRuleBook.BuiltIn);

    private static readonly KpirCounterparty Party = new("DE", null, "DE123456789", "Fikcyjna GmbH", null);

    private static KpirSourceLine L(string name, decimal? net, int? category, bool before = false, DateOnly? date = null) =>
        new(name, net, net * 0.23m, net * 1.23m, category, before, date);

    private static KpirSource Sale(params KpirSourceLine[] lines) => new(1, DocumentDirection.Sale, false, "FS 1/2026", "0000000000-20261204-ABCDEF-01",
        new(2026, 12, 4), new(2026, 11, 30), null, "PLN", null, lines, Party, null);

    private static (decimal, decimal)[] Amounts(RevenueEntryDraft x) => [.. x.Amounts!.Select(a => (a.Rate, a.Amount))];

    [Fact]
    public void OneInvoiceManyRates_NetAmountsEarlierDate()
    {
        var x = RevenueEntryCalculator.Propose(Sale(L("Program", 1_000, 2), L("Komputer", 500, 3), L("Mysz", 50, 3), L("Kaucja", 10, 5)), Context());
        Assert.Empty(x.Blocking);
        var entry = Assert.Single(x.Entries);
        Assert.Equal((202611, new DateOnly(2026, 11, 30), "FS 1/2026", KpirEntryCalculator.TaxId(Party)),
            (entry.Period, entry.RevenueDate!.Value, entry.ProofNumber, entry.CounterpartyTaxId));
        Assert.Equal(Party.CountryCode, entry.CounterpartyCountryCode);
        Assert.Equal([(12m, 1_000m), (3m, 550m)], Amounts(entry));
        Assert.Contains(x.Info, t => t.Contains("NKUP"));
        Assert.Null(x.DefaultRate);
    }

    [Fact]
    public void MissingRateUsesCompanyDefaultWithNotice_OrWaits()
    {
        var lines = new[] { L("Usługa", 100, null), L("Towar", 200, 1) };
        var x = RevenueEntryCalculator.Propose(Sale(lines), Context(8.5m));
        Assert.Empty(x.Blocking);
        Assert.Equal([(8.5m, 300m)], Amounts(x.Entries.Single()));
        Assert.Equal(8.5m, x.DefaultRate);
        Assert.Equal([(0, 8.5m), (1, 8.5m)], x.Defaulted);
        Assert.Equal([(1, 8.5m)], RevenueEntryCalculator.Propose(Sale(L("Program", 1_000, 2), L("Towar", 200, 1)), Context(8.5m)).Defaulted);
        Assert.Contains(x.Info, t => t.Contains("8,5%") && t.Contains("Usługa, Towar"));
        Assert.Contains(RevenueEntryCalculator.Propose(Sale(lines), Context()).Blocking, t => t.Contains("stawkę podstawową"));
    }

    [Fact]
    public void LineSaleDatesGiveSeparateRows()
    {
        var x = RevenueEntryCalculator.Propose(Sale(L("Listopad", 100, 2, date: new(2026, 11, 10)), L("Grudzień", 200, 2, date: new(2026, 12, 2)),
            L("Później", 50, 2, date: new(2026, 12, 20))), Context());
        Assert.Equal([(202611, 100m), (202612, 200m), (202612, 50m)], x.Entries.Select(e => (e.Period, e.Total)));
        Assert.Equal(new DateOnly(2026, 12, 4), x.Entries[2].RevenueDate); // nie później niż wystawienie
    }

    [Fact]
    public void CorrectionIsDifferenceInMonthOfCorrection()
    {
        var x = RevenueEntryCalculator.Propose(Sale(L("Usługa", 1_000, 2, before: true), L("Usługa", 700, 2)) with { IsCorrection = true, InvoiceKind = "KOR" }, Context());
        Assert.Empty(x.Blocking);
        var entry = Assert.Single(x.Entries);
        Assert.Equal((202612, -300m, KpirEntryKinds.Correction), (entry.Period, entry.Total, entry.EntryKind));
        Assert.Contains(x.Info, t => t.Contains("art. 14 ust. 1m"));
    }

    [Fact]
    public void GrossOnlyLineWaitsUnlessCompanyIsVatExempt()
    {
        var source = Sale(new KpirSourceLine("Usługa", null, null, 123, 2, false));
        Assert.Contains(RevenueEntryCalculator.Propose(source, Context()).Blocking, t => t.Contains("bez VAT"));
        Assert.Equal(123m, RevenueEntryCalculator.Propose(source, Context(vat: VatStatuses.Exempt)).Entries.Single().Total);
    }

    [Fact]
    public void BlockingReasons()
    {
        var sale = Sale(L("Usługa", 100, 2));
        static void Blocked(KpirSource source, RevenueContext context, string text) =>
            Assert.Contains(RevenueEntryCalculator.Propose(source, context).Blocking, t => t.Contains(text));
        Blocked(sale with { InvoiceKind = "ZAL" }, Context(), "zaliczkowa");
        Blocked(sale with { IsInvoiceToReceipt = true }, Context(), "paragonu");
        Blocked(sale with { CurrencyCode = "EUR" }, Context(), "EUR");
        Blocked(sale with { Direction = DocumentDirection.Purchase }, Context(), "zakupu");
        Blocked(sale, Context(form: IncomeTaxForms.Scale), "nie prowadzi");
        Blocked(sale with { IssueDate = new(2017, 12, 31), SaleDate = null }, Context(), "01.2018");
        Blocked(sale with { IssueDate = null, SaleDate = null }, Context(), "datę");
        Blocked(sale with { Number = null }, Context(), "numeru");
        Blocked(Sale(L("Jajka", 100, 4)), Context(), "2%");
        Blocked(Sale(L("Kaucja", 100, 5)), Context(), "kategorii przychodu");
        Blocked(Sale(), Context(), "nie ma pozycji");
        Blocked(sale with { Direction = DocumentDirection.Internal, Lines = [L("Utarg", 100, null)] }, Context(8.5m), "kategorię");
        Assert.Contains(RevenueEntryCalculator.Propose(sale, Context(form: null)).Info, t => t.Contains("Nie ustalono formy"));
    }

    [Fact]
    public void DraftValidation()
    {
        var draft = new RevenueEntryDraft(202601, new(2026, 1, 5), [new(12, 100)], ProofNumber: "FS 1");
        Assert.Empty(draft.Validate());
        Assert.Contains("Period", (draft with { Period = 201712 }).Validate().Keys);
        Assert.Contains("ProofNumber", (draft with { ProofNumber = " " }).Validate().Keys);
        Assert.Contains("Amounts", (draft with { Amounts = [new(100, 100)] }).Validate().Keys);
        Assert.Contains("Amounts", (draft with { Amounts = [new(12, 1), new(12, 2)] }).Validate().Keys);
        Assert.Contains("Amounts", (draft with { Amounts = [] }).Validate().Keys);
        Assert.Contains("Amounts", (draft with { Amounts = [new(12, 1.001m)] }).Validate().Keys);
        Assert.Equal((150m, (decimal?)null), (draft.WithAmount(3, 50).Total, draft.WithAmount(12, null).Amount(12)));
    }

    // Weryfikacja 98c977d, R25: zgoda na stawkę podstawową należy do pozycji, nie do jej miejsca na liście.
    [Fact]
    public void DefaultRateConsent_FollowsLine_NotItsPlace()
    {
        static KpirSourceLine X(string? name, decimal net, int? category = 1) => new(name, net, null, null, category, false);
        static (int, decimal)[] Missing(KpirSourceLine[] before, int[] approved, KpirSourceLine[] after, int[] defaulted) =>
            DefaultRateConsent.Missing(before, approved.Select(x => (x, 8.5m)), after, defaulted.Select(x => (x, 8.5m)));
        // Usunięta zatwierdzona pozycja, a następna straciła swoją stawkę — także przy tej samej nazwie obu pozycji.
        Assert.Equal([(0, 8.5m)], Missing([X("A", 100), X("B", 200, 2)], [0], [X("B", 200)], [0]));
        Assert.Equal([(0, 8.5m)], Missing([X("Usługa", 100), X("Usługa", 200, 2)], [0], [X("Usługa", 200)], [0]));
        // Ta sama pozycja po przesunięciu, zmianie kwoty albo kategorii jest już zatwierdzona.
        Assert.Empty(Missing([X("A", 100, 2), X("B", 200)], [1], [X("B", 200)], [0]));
        Assert.Empty(Missing([X("A", 100)], [0], [X("A", 150, 3)], [0]));
        Assert.Empty(Missing([X(null, 100)], [0], [X(null, 150)], [0]));
        // Dwie jednakowe pozycje potrzebują dwóch zgód, a inna stawka — nowej.
        Assert.Equal([(1, 8.5m)], Missing([X("A", 100)], [0], [X("A", 100), X("A", 100)], [0, 1]));
        Assert.Single(DefaultRateConsent.Missing([X("A", 100)], [(0, 8.5m)], [X("A", 100)], [(0, 12m)]));
    }
}
