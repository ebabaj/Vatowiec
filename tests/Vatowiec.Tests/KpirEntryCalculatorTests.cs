using Vatowiec.Core.Application;
using Vatowiec.Core.Domain;
using Vatowiec.SharedContracts;

namespace Vatowiec.Tests;

// ADR-082 §4: „Do księgi” na danych fikcyjnych — kolumny z kategorii, koszt z nieodliczonym VAT, daty i miesiąc,
// uwagi wstrzymujące (brak kategorii, waluta, brak ewidencji VAT, forma bez księgi), B+R i kolejność Lp.
public sealed class KpirEntryCalculatorTests
{
    private static readonly Dictionary<int, KpirCategory> Categories = new()
    {
        [1] = new(1, "KPIR-SPRZEDAZ", "Sprzedaż", IncomeTaxRules.SalesRevenue, false),
        [2] = new(2, "KPIR-WYDATKI", "Pozostałe wydatki", IncomeTaxRules.OtherExpenses, false),
        [3] = new(3, "KPIR-TOWARY", "Towary", IncomeTaxRules.PurchaseGoods, false),
        [4] = new(4, "KPIR-BR", "B+R", IncomeTaxRules.OtherExpenses, true),
        [5] = new(5, "NKUP", "Nie jest kosztem", null, false),
        [6] = new(6, "AUTO-75", "Samochód", IncomeTaxRules.OtherExpenses, false, CostPercent: 75m),
        [7] = new(7, "AUTO-20", "Samochód prywatny", IncomeTaxRules.OtherExpenses, false, CostPercent: 20m),
    };

    private static KpirSourceLine L(string name, decimal net, decimal vat, decimal gross, int? category, bool before) =>
        new(name, net, vat, gross, category, before);

    private static KpirContext Context(string? vatStatus = VatStatuses.Active, string? form = IncomeTaxForms.Scale) =>
        new(Categories, _ => vatStatus, _ => form);

    private static readonly KpirCounterparty Party = new("PL", "1111111111", null, "Fikcyjna Sp. z o.o.", "ul. Przykładowa 1, 00-001 Miasto, PL");

    private static KpirSource Sale(params KpirSourceLine[] lines) => new(1, DocumentDirection.Sale, false, "FS 1/2026", "1111111111-20261204-ABCDEF-01",
        new(2026, 12, 4), new(2026, 11, 30), null, "PLN", null, lines, Party, null);

    private static KpirSource Purchase(decimal? deducted, params KpirSourceLine[] lines) => new(2, DocumentDirection.Purchase, false, "FZ/7", null,
        new(2026, 11, 28), null, new(2026, 12, 2), null, "Zakup materiałów", lines, Party, deducted);

    [Fact]
    public void DocumentNeedingAttention_BlocksBatchButKeepsProposal()
    {
        var source = Sale(L("Usługa", 1000m, 230m, 1230m, 1, false));
        Assert.Empty(KpirEntryCalculator.Propose(source, Context()).Blocking);
        var result = KpirEntryCalculator.Propose(source with { Attention = "Sprawdź stawkę." }, Context());
        Assert.Contains("Sprawdź stawkę", Assert.Single(result.Blocking));
        Assert.Single(result.Entries);
    }

    [Fact]
    public void SaleRevenueIsNetWithEarlierDateAndCounterpartySnapshot()
    {
        var result = KpirEntryCalculator.Propose(Sale(L("Usługa", 1000m, 230m, 1230m, 1, false), L("Opłata", 50m, 0m, 50m, 5, false)), Context());
        Assert.Empty(result.Blocking);
        var entry = Assert.Single(result.Entries);
        Assert.Equal((202611, new DateOnly(2026, 11, 30), 1000m, (decimal?)null), (entry.Period, entry.EventDate!.Value, entry.SalesRevenue!.Value, entry.OtherExpenses));
        Assert.Equal(("FS 1/2026", "1111111111", "Fikcyjna Sp. z o.o.", "Usługa"), (entry.ProofNumber, entry.CounterpartyTaxId, entry.CounterpartyName, entry.Description));
        Assert.Equal("PL", entry.CounterpartyCountryCode);
        Assert.Contains(result.Info, x => x.Contains("NKUP"));
        Assert.Equal(1000m, entry.TotalRevenue);
    }

    [Fact]
    public void PurchaseCostAddsNotDeductedVatSplitByVatAndMonthByReceipt()
    {
        // VAT 230 + 46 = 276, odliczono 50% (138): koszt = netto + nieodliczony VAT, podział proporcjonalnie do VAT.
        var result = KpirEntryCalculator.Propose(Purchase(138m, L("Paliwo", 1000m, 230m, 1230m, 2, false), L("Towar", 200m, 46m, 246m, 3, false)), Context());
        Assert.Empty(result.Blocking);
        var entry = Assert.Single(result.Entries);
        Assert.Equal((202612, new DateOnly(2026, 11, 28)), (entry.Period, entry.EventDate!.Value));
        Assert.Equal((1115m, 223m), (entry.OtherExpenses!.Value, entry.PurchaseGoods!.Value));
        Assert.Equal(1115m, entry.TotalExpenses);
        Assert.Equal("Zakup materiałów", entry.Description);

        // Zwolniony z VAT — koszt brutto, bez ewidencji VAT.
        var exempt = KpirEntryCalculator.Propose(Purchase(null, L("Paliwo", 1000m, 230m, 1230m, 2, false)), Context(VatStatuses.Exempt));
        Assert.Empty(exempt.Blocking);
        Assert.Equal(1230m, exempt.Entries[0].OtherExpenses);
    }

    // ADR-082 §9: procent liczy się od netto razem z nieodliczonym VAT (art. 23 ust. 5a ustawy o PIT).
    [Fact]
    public void PartialCost_TakesPercentOfNetAndNotDeductedVat()
    {
        // Paliwo do samochodu osobowego: 200,00 + VAT 46,00, odliczono 50% (23,00) → 223,00 × 75% = 167,25.
        // Komunikaty mają polski zapis kwot także na komputerze z angielskim Windows (jak serwer CI).
        var fuel = EnglishSystem.Run(() => KpirEntryCalculator.Propose(Purchase(23m, L("Paliwo", 200m, 46m, 246m, 6, false)), Context()));
        Assert.Empty(fuel.Blocking);
        Assert.Equal(167.25m, fuel.Entries[0].OtherExpenses);
        Assert.Contains(fuel.Info, x => x.Contains("75%") && x.Contains("55,75"));

        // Zwolniony z VAT — od brutto; samochód prywatny 20%; pozostałe pozycje w całości. Zaokrąglenie raz dla kategorii: 2 × 0,33 × 75% = 0,50.
        Assert.Equal(184.5m, KpirEntryCalculator.Propose(Purchase(null, L("Paliwo", 200m, 46m, 246m, 6, false)), Context(VatStatuses.Exempt)).Entries[0].OtherExpenses);
        var mixed = KpirEntryCalculator.Propose(Purchase(null, L("Paliwo", 100m, 0m, 100m, 7, false), L("Papier", 10m, 0m, 10m, 2, false)), Context(VatStatuses.Exempt)).Entries[0];
        Assert.Equal(30m, mixed.OtherExpenses);
        Assert.Equal(0.5m, KpirEntryCalculator.Propose(Purchase(null, L("a", 0.33m, 0m, 0.33m, 6, false), L("b", 0.33m, 0m, 0.33m, 6, false)), Context(VatStatuses.Exempt)).Entries[0].OtherExpenses);

        // Korekta zmniejszająca — ten sam procent różnicy.
        var correction = KpirEntryCalculator.Propose(Purchase(null, L("Paliwo", 200m, 0m, 200m, 6, true), L("Paliwo", 100m, 0m, 100m, 6, false)) with { IsCorrection = true }, Context(VatStatuses.Exempt)).Entries[0];
        Assert.Equal(-75m, correction.OtherExpenses);
    }

    [Fact]
    public void BlockingNotesStopTheProposalWithoutGuessing()
    {
        Assert.Contains(KpirEntryCalculator.Propose(Purchase(null, L("Paliwo", 1000m, 230m, 1230m, 2, false)), Context()).Blocking,
            x => x.Contains("ewidencji VAT"));
        Assert.Contains(KpirEntryCalculator.Propose(Purchase(null, L("Paliwo", 1000m, 230m, 1230m, 2, false)), Context(vatStatus: null)).Blocking,
            x => x.Contains("statusu VAT"));
        Assert.Contains(KpirEntryCalculator.Propose(Sale(L("Bez kategorii", 10m, 0m, 10m, null, false)), Context()).Blocking, x => x.Contains("Przypisz kategorię"));
        Assert.Contains(KpirEntryCalculator.Propose(Sale(L("Usługa", 10m, 0m, 10m, 1, false)) with { CurrencyCode = "EUR" }, Context()).Blocking,
            x => x.Contains("art. 11a"));
        Assert.Contains(KpirEntryCalculator.Propose(Sale(L("Usługa", 10m, 0m, 10m, 1, false)), Context(form: IncomeTaxForms.LumpSum)).Blocking,
            x => x.Contains("nie prowadzi"));
        var noForm = KpirEntryCalculator.Propose(Sale(L("Usługa", 10m, 0m, 10m, 1, false)), Context(form: null));
        Assert.Empty(noForm.Blocking);
        Assert.Contains(noForm.Info, x => x.Contains("formy opodatkowania"));
        Assert.Contains(KpirEntryCalculator.Propose(Sale(L("Opłata", 10m, 0m, 10m, 5, false)), Context()).Blocking, x => x.Contains("nie trafia do księgi"));
    }

    // Przegląd 98c977d, R03: brak kwoty nie jest zerem, a samo brutto bez znanego VAT nie jest netto.
    [Fact]
    public void LineWithoutKnownNet_WaitsForUser()
    {
        KpirSourceLine Line(string name, decimal? net, decimal? vat, decimal? gross) => new(name, net, vat, gross, 2, false);
        string[] Blocking(KpirSource source, string? status = VatStatuses.Active) => KpirEntryCalculator.Propose(source, Context(status)).Blocking;
        Assert.Contains("Papier", Assert.Single(Blocking(Purchase(null, Line("Papier", null, null, 123m)))));
        Assert.Contains("Toner", Assert.Single(Blocking(Purchase(null, Line("Papier", 100m, 0m, 100m), Line("Toner", null, null, null)))));
        Assert.Contains("Usługa", Assert.Single(Blocking(Sale(Line("Usługa", null, null, 123m) with { CategoryId = 1 }))));
        // Kwoty jednoznaczne: brutto z VAT, jawne zero i brutto w firmie zwolnionej z VAT.
        Assert.Empty(Blocking(Purchase(23m, Line("Papier", null, 23m, 123m), Line("Rabat", 0m, 0m, 0m))));
        var exempt = KpirEntryCalculator.Propose(Purchase(null, Line("Papier", null, null, 123m)), Context(VatStatuses.Exempt));
        Assert.Empty(exempt.Blocking); Assert.Equal(123m, exempt.Entries[0].OtherExpenses);
        // Pozycja bez VAT na dokumencie, którego stopka ma VAT: prawo do odliczenia rozstrzyga ewidencja VAT.
        Assert.Contains(Blocking(Purchase(null, Line("Papier", 100m, null, null)) with { SummaryVat = 23m }), x => x.Contains("ewidencji VAT"));
    }

    [Fact]
    public void ResearchCostCorrectionsAndInternalDocuments()
    {
        var research = KpirEntryCalculator.Propose(Purchase(23m, L("Badania", 100m, 23m, 123m, 4, false)), Context()).Entries[0];
        Assert.Equal((100m, 100m, "Badania"), (research.OtherExpenses!.Value, research.ResearchAmount!.Value, research.ResearchDescription));

        // Korekta: „stan przed” ze znakiem minus.
        var correction = KpirEntryCalculator.Propose(Sale(L("Usługa", 1000m, 230m, 1230m, 1, true), L("Usługa", 800m, 184m, 984m, 1, false))
            with
        { IsCorrection = true }, Context()).Entries[0];
        Assert.Equal((KpirEntryKinds.Correction, -200m), (correction.EntryKind, correction.SalesRevenue!.Value));

        // Dowód wewnętrzny — bez kontrahenta.
        var internalProof = new KpirSource(3, DocumentDirection.Internal, false, "DW 1/2026", null, new(2026, 12, 1), null, null, null, "Wynagrodzenie",
            [new("Wynagrodzenie", 3000m, 0m, 3000m, 2, false)], Party, null);
        var entry = KpirEntryCalculator.Propose(internalProof, Context()).Entries[0];
        Assert.Null(entry.CounterpartyCountryCode);
        Assert.Equal((null, null, 3000m), (entry.CounterpartyName, entry.CounterpartyTaxId, entry.OtherExpenses!.Value));

        Assert.Equal("DE123456789", KpirEntryCalculator.TaxId(new("DE", "12/345", "DE123456789", null, null)));
        Assert.Equal("US12-345", KpirEntryCalculator.TaxId(new("US", "12-345", null, null, null)));
        // ADR-088 §4.2: kraj tylko razem z numerem; Grecja w wykazie MF to GR, choć numer VAT zaczyna się od EL.
        Assert.Equal(("DE", "GR", null), (KpirEntryCalculator.Country(new("DE", null, "DE123456789", null, null)), KpirEntryCalculator.Country(new("EL", null, "EL123456789", null, null)),
            KpirEntryCalculator.Country(new("PL", null, null, "Bez numeru", null))));
        Assert.Equal(("GR", true, false, false), (CounterpartyCountries.Normalize(" el "), CounterpartyCountries.IsValid(null), CounterpartyCountries.IsValid("POL"), CounterpartyCountries.IsValid("P1")));
    }

    [Fact]
    public void LpIsCountedPerYearByMonthDateAndId()
    {
        var positions = KpirOrder.Positions([
            new(5, 202602, new(2026, 2, 1)), new(3, 202601, new(2026, 1, 20)), new(4, 202601, new(2026, 1, 20)),
            new(1, 202601, new(2026, 1, 31)), new(2, 202512, new(2025, 12, 1))]);
        Assert.Equal(new Dictionary<int, int> { [3] = 1, [4] = 2, [1] = 3, [5] = 4, [2] = 1 }, positions.ToDictionary(x => x.Key, x => x.Value.Number));
    }

    // ADR-080 §9 pkt 5: przeniesione wpisy zostają przy dawnych Lp. (od nowa w każdym miesiącu), za nimi wpisy bez Lp. i wpisy Vatowca.
    [Fact]
    public void LegacyNumbersStayInOldMonthsAndNewOnesContinueTheYear()
    {
        var positions = KpirOrder.Positions([
            new(1, 202601, new(2026, 1, 5), 2), new(2, 202601, new(2026, 1, 9), 1), new(3, 202601, new(2026, 1, 1), 0), new(4, 202601, new(2026, 1, 1)),
            new(5, 202602, new(2026, 2, 1), 1), new(6, 202603, new(2026, 3, 1))]);
        Assert.Equal([2, 1, 3, 4, 5, 6], positions.OrderBy(x => x.Value.Order).Select(x => x.Key));
        Assert.Equal([1, 2, 0, 4, 1, 6], positions.OrderBy(x => x.Value.Order).Select(x => x.Value.Number));
    }

    [Fact]
    public void DraftValidationAndTotals()
    {
        var draft = new KpirEntryDraft(202612, new(2026, 12, 1), SalesRevenue: 100m, OtherExpenses: 40m, Salaries: 10m);
        Assert.Empty(draft.Validate());
        Assert.Contains("Amounts", (draft with { SalesRevenue = null, OtherExpenses = null, Salaries = null }).Validate().Keys);
        Assert.Contains("SalesRevenue", (draft with { SalesRevenue = 1.005m }).Validate().Keys);
        Assert.Contains("EntryKind", (draft with { EntryKind = "Other" }).Validate().Keys);
        var totals = KpirTotals.Of([draft, draft with { PurchaseGoods = 5m }]);
        Assert.Equal((200m, 100m, 5m), (totals.TotalRevenue, totals.TotalExpenses, totals.PurchaseGoods));
        Assert.Equal(40m, draft.Amount(IncomeTaxRules.OtherExpenses));
        Assert.Equal(7m, draft.WithAmount(IncomeTaxRules.FreeColumn, 7m).FreeAmount);
    }

    // Przegląd 98c977d, R04: tolerancja zaokrągleń nie robi z odliczenia połowy VAT odliczenia w całości, a suma kosztu zgadza się ze stopką.
    [Fact]
    public void SmallAmounts_KeepNotDeductedVatInCost()
    {
        decimal? Cost(KpirSource source)
        {
            var result = KpirEntryCalculator.Propose(source, Context());
            Assert.Empty(result.Blocking);
            return Assert.Single(result.Entries).OtherExpenses;
        }
        var one = L("Papier", 0.43m, 0.10m, 0.53m, 2, false);
        Assert.Equal(0.48m, Cost(Purchase(0.05m, one) with { SummaryVat = 0.10m }));
        Assert.Equal(0.43m, Cost(Purchase(0.10m, one) with { SummaryVat = 0.10m }));
        Assert.Equal(0.53m, Cost(Purchase(0m, one) with { SummaryVat = 0.10m }));
        Assert.Equal(-0.48m, Cost(Purchase(-0.05m, one with { IsBeforeCorrection = true }) with { SummaryVat = -0.10m, IsCorrection = true }));

        // Trzy pozycje po 0,33 VAT, stopka 1,00: grosz zaokrąglenia należy do nieodliczonego VAT.
        var three = Enumerable.Range(1, 3).Select(x => L("Pozycja " + x, 1.43m, 0.33m, 1.76m, 2, false)).ToArray();
        Assert.Equal(4.79m, Cost(Purchase(0.50m, three) with { SummaryVat = 1.00m }));
        Assert.Equal(4.29m, Cost(Purchase(1.00m, three) with { SummaryVat = 1.00m }));
        Assert.Equal(5.29m, Cost(Purchase(0m, three) with { SummaryVat = 1.00m }));

        // Bez stopki to samo wynika z sumy pozycji: połowa, całość, grosz ponad sumę i korekta.
        Assert.Equal(0.48m, Cost(Purchase(0.05m, one)));
        Assert.Equal(0.43m, Cost(Purchase(0.10m, one)));
        Assert.Equal(0.43m, Cost(Purchase(0.11m, one)));
        Assert.Equal(0.53m, Cost(Purchase(0m, one)));
        Assert.Equal(-0.48m, Cost(Purchase(-0.05m, one with { IsBeforeCorrection = true }) with { IsCorrection = true }));
        Assert.Equal(-0.43m, Cost(Purchase(-0.10m, one with { IsBeforeCorrection = true }) with { IsCorrection = true }));
        Assert.Equal(4.78m, Cost(Purchase(0.50m, three)));

        // Pozycja bez kwoty VAT i bez stopki: nie wiadomo, ile VAT ma dokument, więc program nie podaje kosztu — także gdy odliczenie
        // równa się sumie znanych kwot VAT.
        var unknown = new KpirSourceLine("Bez VAT", 1.00m, null, null, 2, false);
        Assert.Contains(KpirEntryCalculator.Propose(Purchase(0.05m, one, unknown), Context()).Blocking, x => x.Contains("nie mają kwoty VAT (Bez VAT)"));
        Assert.Contains(KpirEntryCalculator.Propose(Purchase(0.10m, one, unknown), Context()).Blocking, x => x.Contains("nie mają kwoty VAT (Bez VAT)"));
        // Brutto równe netto mówi, że pozycja nie ma VAT.
        Assert.Equal(1.43m, Cost(Purchase(0.10m, one, unknown with { Gross = 1.00m })));
    }

    // Domknięcie przeglądu 98c977d, R04: żadna pozycja nie ma kwoty VAT i nie ma stopki — odliczenie nie może zniknąć bez uwagi.
    [Theory]
    [InlineData(0.43, null, 0.05, false)]
    [InlineData(100, 123.0, 11.50, false)]
    [InlineData(100, null, 23, false)]
    [InlineData(0.43, null, -0.05, true)]
    [InlineData(100, 123.0, 0, false)]
    public void UnknownVatOfAllLines_StopsEntry(double net, double? gross, double deducted, bool correction)
    {
        var line = new KpirSourceLine("Usługa", (decimal)net, null, (decimal?)gross, 2, correction);
        var blocking = KpirEntryCalculator.Propose(Purchase((decimal)deducted, line) with { IsCorrection = correction }, Context()).Blocking;
        Assert.Contains("nie mają kwoty VAT (Usługa)", Assert.Single(blocking));
    }

    [Fact]
    public void LineWithoutVat_AndWithoutDeduction_IsBooked()
    {
        foreach (var gross in new decimal?[] { null, 100m })
        {
            var result = KpirEntryCalculator.Propose(Purchase(0m, new KpirSourceLine("Usługa", 100m, null, gross, 2, false)), Context());
            Assert.Empty(result.Blocking);
            Assert.Equal(100m, Assert.Single(result.Entries).OtherExpenses);
        }
    }
}
