using Vatowiec.Core.Application;
using Vatowiec.SharedContracts;

namespace Vatowiec.Tests;

// ADR-102: reguły kontroli „Księga a VAT” (dane fikcyjne). Wyjaśnione jest tylko to, co zgadza się co do kwoty.
public sealed class LedgerVatComparisonTests
{
    private const int Nov = 202611, Dec = 202612;

    private static LedgerVatEntry Vat(int period, decimal net, string field = "K_19", DateOnly? sale = null, string kind = "Regular", decimal? margin = null, string[]? markers = null, bool export = true, params (string Field, decimal Amount)[] more) =>
        new(period, sale, kind, export, export ? null : "Manual", new[] { (field, net) }.Concat(more).ToDictionary(x => x.Item1, x => x.Item2), (markers ?? []).ToHashSet(), margin);

    private static LedgerVatDocument Doc(LedgerVatIncome[] income, LedgerVatEntry[] entries, string? kind = "VAT") =>
        new(1, "FV 1/11/2026", new(2026, 11, 20), new(2026, 11, 20), null, "Nabywca Fikcyjny", kind, false, 1, "PLN", null, null, 0, null, income, entries);

    private static (string State, string Reason) At(LedgerVatDocument document, int period = Nov)
    {
        var row = LedgerVatComparison.Compare(document, period)!;
        return (row.State, row.Reason);
    }

    private static LedgerVatIncome In(int period, decimal amount) => new(period, amount);

    [Fact]
    public void SameAmount_IsConsistent_SubsetFieldsAreNotAddedTwice()
    {
        var row = LedgerVatComparison.Compare(Doc([In(Nov, 1500m)], [Vat(Nov, 1000m, more: [("K_20", 230m), ("K_11", 500m), ("K_12", 500m)])]), Nov)!;
        Assert.Equal((1500m, 1500m, 0m, LedgerVatStates.Consistent, ""), (row.Ledger, row.Vat, row.Difference, row.State, row.Reason));
        Assert.Null(LedgerVatComparison.Compare(Doc([In(Nov, 1500m)], []), Dec)); // dokument nie dotyczy miesiąca
        Assert.Equal(LedgerVatStates.Consistent, At(Doc([In(Nov, 100.03m)], [Vat(Nov, 100m)])).State); // zaokrąglenie
        Assert.Equal(LedgerVatStates.Check, At(Doc([In(Nov, 100.10m)], [Vat(Nov, 100m)])).State);
    }

    [Fact]
    public void MissingEntries_AreToCheck()
    {
        Assert.Contains("nie ma jej w przychodach", At(Doc([], [Vat(Nov, 100m)])).Reason);
        Assert.Contains("nie ma w ewidencji VAT", At(Doc([In(Nov, 100m)], [])).Reason);
        Assert.Contains("nieodpłatnym przekazaniu", At(Doc([], [Vat(Nov, 100m, markers: ["WEW"])])).Reason);
        Assert.Contains("wyłączono z JPK", At(Doc([In(Nov, 100m)], [Vat(Nov, 100m, export: false)])).Reason);
        Assert.All([At(Doc([], [Vat(Nov, 100m)])), At(Doc([In(Nov, 100m)], [])), At(Doc([], [Vat(Nov, 100m, markers: ["WEW"])]))], x => Assert.Equal(LedgerVatStates.Check, x.State));
    }

    [Fact]
    public void TypicalMistakes_AreNamed()
    {
        var gross = At(Doc([In(Nov, 123m)], [Vat(Nov, 100m, more: ("K_20", 23m))]));
        Assert.Equal(LedgerVatStates.Check, gross.State); Assert.Contains("razem z VAT", gross.Reason);
        var twice = At(Doc([In(Nov, 100m), In(Nov, 100m)], [Vat(Nov, 100m)]));
        Assert.Equal(LedgerVatStates.Check, twice.State); Assert.Contains("podwójny", twice.Reason);
        var other = At(Doc([In(Nov, 90m)], [Vat(Nov, 100m)]));
        Assert.Equal(LedgerVatStates.Check, other.State); Assert.Contains("różnica -10,00 zł", other.Reason.Replace('−', '-'));
        var receipt = At(Doc([In(Nov, 100m)], [Vat(Nov, 100m, markers: ["FP"])]));
        Assert.Equal(LedgerVatStates.Check, receipt.State); Assert.Contains("raporcie kasy", receipt.Reason);
        Assert.Null(LedgerVatComparison.Compare(Doc([], [Vat(Nov, 100m, markers: ["FP"])]), Nov));
    }

    [Fact]
    public void Advance_AndFinalInvoice_AreExplainedOnlyWithMatchingAmount()
    {
        Assert.Equal(LedgerVatStates.Explained, At(Doc([], [Vat(Nov, 300m)], "ZAL")).State);
        Assert.Equal(LedgerVatStates.Check, At(Doc([In(Nov, 200m)], [Vat(Nov, 300m)], "ZAL")).State);
        var final = Doc([In(Dec, 1000m)], [Vat(Dec, 700m)], "ROZ") with { SaleDate = new(2026, 12, 5), IssueDate = new(2026, 12, 5) };
        var linked = At(final with { AdvanceBase = 300m }, Dec);
        Assert.Equal(LedgerVatStates.Explained, linked.State); Assert.Contains("300,00", linked.Reason);
        Assert.Equal(LedgerVatStates.Check, At(final with { AdvanceBase = 250m }, Dec).State);
        var loose = At(final, Dec);
        Assert.Equal(LedgerVatStates.Check, loose.State); Assert.Contains("bez powiązanej faktury zaliczkowej", loose.Reason);
        // Zaliczki objęły całą fakturę — w VAT nie ma już wiersza, a przychód powstaje.
        Assert.Equal(LedgerVatStates.Explained, At(final with { AdvanceBase = 1000m, Entries = [] }, Dec).State);
    }

    [Fact]
    public void ForeignCurrency_IsExplainedByBothRates()
    {
        var document = Doc([In(Nov, 4300m)], [Vat(Nov, 4250m, "K_21")]) with { CurrencyCode = "EUR", VatRate = 4.25m, IncomeRate = 4.30m };
        var (state, reason) = At(document);
        Assert.Equal(LedgerVatStates.Explained, state); Assert.Contains("4,2500", reason); Assert.Contains("4,3000", reason);
        Assert.Equal(LedgerVatStates.Check, At(document with { Income = [In(Nov, 4310m)] }).State);
        var unknown = At(document with { IncomeRate = null });
        Assert.Equal(LedgerVatStates.Check, unknown.State); Assert.Contains("kursów", unknown.Reason);
    }

    [Fact]
    public void Margin_BadDebtRelief_AndSaleOutsideJpk_AreExplained()
    {
        // Sprzedaż 1230, zakup 1000: marża brutto 230 = podstawa 186,99 + VAT 43,01; przychód 1186,99.
        var margin = Vat(Nov, 186.99m, margin: 1000m, markers: ["MR_UZ"], more: [("K_20", 43.01m), ("SprzedazVAT_Marza", 1230m)]);
        Assert.Equal(LedgerVatStates.Explained, At(Doc([In(Nov, 1186.99m)], [margin])).State);
        Assert.Equal(LedgerVatStates.Explained, At(Doc([In(Nov, 1186.99m)], [margin with { MarginPurchaseValue = null }])).State);
        Assert.Equal(LedgerVatStates.Check, At(Doc([In(Nov, 1230m)], [margin])).State);

        var relief = Doc([In(Nov, 100m)], [Vat(Nov, 100m), Vat(202703, -100m, kind: "BadDebt", more: ("K_20", -23m))]);
        Assert.Equal(LedgerVatStates.Consistent, At(relief).State);
        var later = At(relief, 202703);
        Assert.Equal(LedgerVatStates.Explained, later.State); Assert.Contains("złe długi", later.Reason);

        var oss = Doc([In(Nov, 500m)], []) with { OutsideNet = 500m };
        Assert.Equal(LedgerVatStates.Explained, At(oss).State);
        Assert.Equal(LedgerVatStates.Check, At(oss with { OutsideNet = 450m }).State);
        // Część zwykła i część OSS na jednej fakturze.
        Assert.Equal(LedgerVatStates.Explained, At(oss with { Income = [In(Nov, 600m)], Entries = [Vat(Nov, 100m)] }).State);
    }

    [Fact]
    public void MonthShift_IsExplainedOnlyByRuleOrDocumentDates()
    {
        // Sprzedaż 30.11, faktura 10.12: przychód w listopadzie, VAT z najmu w grudniu.
        var rent = Doc([In(Nov, 100m)], [Vat(Dec, 100m, sale: new(2026, 11, 30))]) with { SaleDate = new(2026, 11, 30), IssueDate = new(2026, 12, 10) };
        Assert.Equal(LedgerVatStates.Explained, At(rent).State);
        Assert.Equal(LedgerVatStates.Explained, At(rent, Dec).State);
        Assert.Contains("najmu", At(rent).Reason);
        // Przychód wpisany w miesiącu faktury zamiast sprzedaży.
        var late = At(rent with { Income = [In(Dec, 100m)], Entries = [Vat(Nov, 100m, sale: new(2026, 11, 30))] }, Dec);
        Assert.Equal(LedgerVatStates.Check, late.State); Assert.Contains("Miesiąc przychodu nie wynika", late.Reason);
        // Miesiąc VAT spoza dat dokumentu.
        Assert.Equal(LedgerVatStates.Check, At(Doc([In(Nov, 100m)], [Vat(Dec, 100m, sale: new(2026, 11, 20))])).State);
        // Faktura zbiorcza: jeden wpis w księdze, w VAT dwie daty sprzedaży.
        var parts = Doc([In(Nov, 300m)], [Vat(Nov, 200m, sale: new(2026, 11, 28)), Vat(Dec, 100m, sale: new(2026, 12, 3))]) with { SaleDate = new(2026, 11, 28), IssueDate = new(2026, 12, 10) };
        Assert.Equal(LedgerVatStates.Explained, At(parts).State);
        Assert.Equal(LedgerVatStates.Explained, At(parts, Dec).State);
        // Korekta zmniejszająca: przychód przy wystawieniu, VAT po uzgodnieniu.
        Assert.Equal(LedgerVatStates.Explained, At(Doc([In(Nov, -50m)], [Vat(Dec, -50m)], "KOR")).State);
        // Usługa ciągła: przychód ostatniego dnia okresu rozliczeniowego.
        Assert.Equal(LedgerVatStates.Explained, At(Doc([In(Dec, 100m)], [Vat(Nov, 100m, sale: new(2026, 11, 20))]) with { PeriodTo = new(2026, 12, 31) }, Dec).State);
    }

    [Fact]
    public void CashMethod_ExplainsUnpaidPart_ButNotExcess()
    {
        var document = Doc([In(Nov, 1000m)], [Vat(Nov, 400m)]) with { IsCashMethod = true };
        var (state, reason) = At(document);
        Assert.Equal(LedgerVatStates.Explained, state); Assert.Contains("600,00", reason);
        Assert.Equal(LedgerVatStates.Check, At(document with { Entries = [Vat(Nov, 1100m)] }).State);
        Assert.Equal(LedgerVatStates.Explained, At(document with { Entries = [Vat(202702, 1000m)] }).State);
    }
}
