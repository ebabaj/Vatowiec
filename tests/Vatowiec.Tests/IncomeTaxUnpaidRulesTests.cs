using Vatowiec.Core.Application;
using Vatowiec.SharedContracts;

namespace Vatowiec.Tests;

// ADR-084 §9 krok 5: podpowiedzi korekt za niezapłacone faktury — 90 dni liczone od dnia po terminie (art. 26i ust. 11), kwota
// z księgi w udziale podatnika, wyłączenia z art. 26i ust. 10 i 18.
public sealed class IncomeTaxUnpaidRulesTests
{
    private static readonly IncomeTaxOwner Owner = new(1, "Jan Fikcyjny", []);

    private static IncomeTaxUnpaidSource Source(bool sale = false, DateOnly[]? dues = null, IncomeTaxLedgerAmount[]? ledger = null, int[]? adjusted = null,
        string? taxId = "0000000000", string? country = "PL", bool related = false, decimal paid = 0, DateOnly? issued = null) =>
        new(5, sale, sale ? "FS" : "FZ", "F 1/2027", issued ?? new(2027, 1, 5), "Kontrahent Fikcyjny", taxId, country, related, 1_230m, "PLN",
            dues ?? [new(2027, 1, 20)], ledger ?? [new(202701, 1_000m)], adjusted ?? [], paid);

    private static IncomeTaxUnpaidCandidate[] Find(IncomeTaxUnpaidSource source, int year = 2027, IncomeTaxOwner? owner = null, int owners = 1) =>
        [.. IncomeTaxUnpaidRules.Candidates(year, owner ?? Owner, owners, source)];

    [Fact]
    public void AmountAndPeriod_ComeFromLedgerAndDueDate()
    {
        var purchase = Assert.Single(Find(Source()));
        Assert.Equal((TaxAdjustmentKinds.UnpaidLiability, new DateOnly(2027, 4, 20), 202704, 1_000m, 1_000m, (string?)null, (string?)null),
            (purchase.Kind, purchase.Day90, purchase.Period, purchase.LedgerAmount, purchase.Amount!.Value, purchase.Exclusion, purchase.Note));
        Assert.Equal(TaxAdjustmentKinds.UnpaidReceivable, Assert.Single(Find(Source(sale: true))).Kind);
        // Koszt ujęty dopiero w czerwcu — zwiększenie nie może wyprzedzić kosztu.
        Assert.Equal(202706, Assert.Single(Find(Source(ledger: [new(202706, 1_000m)]))).Period);
        Assert.Empty(Find(Source(ledger: [new(202701, 0)])));
        Assert.Empty(Find(Source(), 2026));
        Assert.Equal(202702, Assert.Single(Find(Source(dues: [new(2026, 11, 20)], issued: new(2026, 11, 6), ledger: [new(202611, 1_000m)]))).Period);
    }

    [Fact]
    public void Partner_GetsOwnShare_OfEachLedgerMonth()
    {
        var partner = Owner with { Terms = [new(202701, 1, 3), new(202703, 1, 2)] };
        Assert.Equal(333.33m, Assert.Single(Find(Source(), owner: partner, owners: 2)).Amount);
        Assert.Equal(833.33m, Assert.Single(Find(Source(ledger: [new(202701, 1_000m), new(202703, 1_000m)]), owner: partner, owners: 2)).Amount);
        Assert.Empty(Find(Source(), owner: Owner, owners: 2)); // bez udziału nie ma czego korygować
    }

    [Fact]
    public void AlreadyAdjusted_AndInstallments()
    {
        Assert.Empty(Find(Source(adjusted: [202705]))); // jeden termin — korekta w dowolnym miesiącu
        DateOnly[] dues = [new(2027, 1, 20), new(2027, 2, 20)];
        var terms = Find(Source(dues: dues));
        Assert.Equal([202704, 202705], terms.Select(x => x.Period));
        Assert.All(terms, x => { Assert.Null(x.Amount); Assert.Contains("kilka terminów", x.Note); }); // program nie dzieli kwoty na raty
        Assert.Equal(202705, Assert.Single(Find(Source(dues: dues, adjusted: [202704]))).Period);
    }

    [Fact]
    public void Exclusions_AreExplained()
    {
        string Reason(IncomeTaxUnpaidSource source) => Assert.Single(Find(source)).Exclusion ?? "";
        Assert.Contains("ust. 18", Reason(Source(related: true)));
        Assert.Contains("zagraniczny", Reason(Source(country: "DE")));
        Assert.Contains("bez NIP", Reason(Source(taxId: null)));
        Assert.Contains("2 lata", Reason(Source(issued: new(2024, 12, 30))));
        Assert.Equal("", Reason(Source(issued: new(2025, 1, 2))));
        Assert.Contains("zapłacona", Reason(Source(paid: 1_230m)));
        var part = Assert.Single(Find(Source(paid: 200m)));
        Assert.Equal((null, null), (part.Exclusion, part.Amount));
        Assert.Contains("częściowo", part.Note);
    }
}
