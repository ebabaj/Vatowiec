using System.Xml.Linq;
using Vatowiec.Core.Application;
using Vatowiec.Core.Domain;
using Vatowiec.SharedContracts;

namespace Vatowiec.Tests;

// ADR-108: reguły zestawienia rocznego VAT — ewidencja osobno od deklaracji, kwartały poza sumą, brak danych nigdy nie jest zerem.
public sealed class VatYearSummaryTests
{
    private const string Sale = VatRegisterKind.Sale, Purchase = VatRegisterKind.Purchase;
    private static readonly VatYearSum[] November = [
        new(202611, Sale, "K_19", 1000.40m), new(202611, Sale, "K_20", 230.09m),
        new(202611, Sale, "K_11", 500m), new(202611, Sale, "K_12", 500m), // „w tym” — nie drugi raz
        new(202611, Sale, "K_13", 300m), new(202611, Sale, "K_14", 100m),
        new(202611, Sale, "SprzedazVAT_Marza", 9999m), // brutto marży nie jest podstawą
        new(202611, Sale, "K_23", 200m), new(202611, Sale, "K_24", 46m), new(202611, Sale, "K_29", 50m), new(202611, Sale, "K_30", 11.50m),
        new(202611, Sale, "K_35", 10m),
        new(202611, Purchase, "K_40", 100m), new(202611, Purchase, "K_41", 23m), new(202611, Purchase, "K_42", 300m), new(202611, Purchase, "K_43", 69m),
        new(202611, Purchase, "K_46", -5m), new(202611, Purchase, "ZakupVAT_Marza", 777m)];

    private static VatYearCount[] Counts(IEnumerable<VatYearSum> sums) => [.. sums.GroupBy(x => x.Period).Select(x => new VatYearCount(x.Key, x.Count(), 1, 2))];

    private static VatYearSource Source(string? form = JpkV7Forms.Monthly, IEnumerable<VatYearSum>? sums = null, VatYearFile[]? files = null, int thisMonth = 202612,
        Dictionary<int, IReadOnlyDictionary<string, decimal>>? declared = null, int[]? changed = null, int[]? exempt = null, VatYearLegacy[]? legacy = null, int year = 2026)
    {
        VatYearSum[] all = [.. sums ?? November];
        return new(year, thisMonth, form, (exempt ?? []).ToHashSet(), all, Counts(all), files ?? [], declared ?? [], (changed ?? []).ToHashSet(), legacy ?? []);
    }

    private static VatYearFile File(int id, int period, string status = DeclarationStatus.Sent, string form = JpkV7Forms.Monthly, decimal? due = 191m, decimal? surplus = null, decimal? carry = null, bool external = false) =>
        new(id, form, period, status, $"{form}/{period}/{id}", external, due, surplus, carry, null);
    private static Dictionary<string, decimal> Fields(decimal output, decimal input, decimal previous = 0) => new() { ["P_38"] = output, ["P_48"] = input + previous, ["P_39"] = previous };
    private static VatYearRow Month(VatYearResponse x, int period) => x.Rows.Single(r => r.Period == period && !r.IsQuarter);
    private static VatYearRow QuarterOf(VatYearResponse x, int period) => x.Rows.Single(r => r.Period == period && r.IsQuarter);

    [Fact]
    public void Amounts_SplitSalesFromAcquisitions_AndUseJpkTaxRules()
    {
        var result = VatYearSummary.Build(Source(), [2026]);
        Assert.Equal(12, result.Rows.Length);
        var row = Month(result, 202611);
        Assert.Equal(new VatYearAmounts(1800.40m, 250m, 277.59m, 400m, 87m), row.Current);
        Assert.Equal(190.59m, row.Current!.Difference);
        Assert.Equal((VatYearStates.NoFile, null, 1, 2), (row.State, row.Declaration, row.Receipts, row.Outside));
        // Podstawa razem z nabyciami jest tą samą kwotą, którą deklaracja ma w P_37 (tam w pełnych złotych).
        JpkV7Row Side(string side) => new(side, 1, null, "", "", "", default, null, "", new HashSet<string>(), November.Where(x => x.Register == side).ToDictionary(x => x.Field, x => x.Amount), null, null, []);
        var declaration = JpkV7DeclarationCalculator.Calculate([Side(Sale)], [Side(Purchase)], new()).Declaration.Amounts;
        Assert.Equal((2050L, 278L, 87L), (declaration["P_37"], declaration["P_38"], declaration["P_48"]));
        Assert.Equal(row.Current, result.Total.Current);
    }

    [Fact]
    public void EmptyMonths_AreZeroOnlyWhenRegisterIsKept()
    {
        var result = VatYearSummary.Build(Source(thisMonth: 202611, exempt: [202601]), [2026]);
        Assert.Equal((VatYearStates.Exempt, null), (Month(result, 202601).State, Month(result, 202601).Current));
        Assert.Equal(0m, Month(result, 202602).Current!.OutputTax);
        Assert.Contains("Brak wpisów", Month(result, 202602).Note);
        Assert.Equal(VatYearStates.Open, Month(result, 202611).State);
        Assert.Equal((VatYearStates.Later, null, ""), (Month(result, 202612).State, Month(result, 202612).Current, Month(result, 202612).Note));
        Assert.Equal((null, null, "Nie ma jeszcze deklaracji za ten rok."), (result.Total.TaxDue, result.Total.OutputTax, result.Total.Note));

        // Przed JPK_V7 wiersze nie mają pól K — kwoty zostają nieznane.
        var old = VatYearSummary.Build(Source(sums: [new(202009, Sale, "K_19", 5m), new(202010, Sale, "K_19", 7m)], year: 2020), [2020]);
        Assert.Equal((VatYearStates.BeforeJpk, null), (Month(old, 202009).State, Month(old, 202009).Current));
        Assert.Contains("przed października 2020", Month(old, 202009).Note);
        Assert.Equal(7m, old.Total.Current!.SalesNet);
    }

    [Fact]
    public void Declaration_StaysSeparate_AndDifferenceAsksForCorrection()
    {
        // Zgodna: deklaracja ma nadwyżkę z poprzedniego okresu, więc wpłata jest mniejsza niż różnica VAT.
        var same = Month(VatYearSummary.Build(Source(files: [File(1, 202611, due: 91m) with { PreviousSurplus = 100m }], declared: new() { [1] = Fields(278, 87, 100) }), [2026]), 202611);
        Assert.Equal(new VatYearDeclaration("JPK_V7M/202611/1", 278, 87, 100, 91, 0, 0), same.Declaration);
        Assert.Equal((190.59m, false, true, ""), (same.Current!.Difference, same.NeedsReview, same.IsSubmitted, same.Note));

        // Inne kwoty: złożona — korekta, tylko wytworzona — nowy plik.
        var sent = Month(VatYearSummary.Build(Source(files: [File(1, 202611)], declared: new() { [1] = Fields(200, 87) }), [2026]), 202611);
        Assert.True(sent.NeedsReview);
        Assert.Contains("VAT należny w pliku 200 zł, z ewidencji 278 zł", sent.Note.Replace('\u00a0', ' '));
        Assert.DoesNotContain("naliczony", sent.Note);
        Assert.Contains("korekta", sent.Note);
        var created = Month(VatYearSummary.Build(Source(files: [File(1, 202611, DeclarationStatus.Created)], declared: new() { [1] = Fields(200, 87) }), [2026]), 202611);
        Assert.Equal((true, false), (created.NeedsReview, created.IsSubmitted));
        Assert.Contains("Wytwórz plik ponownie", created.Note);

        // Te same sumy, ale inne wiersze niż w wysłanym pliku.
        var moved = Month(VatYearSummary.Build(Source(files: [File(1, 202611)], declared: new() { [1] = Fields(278, 87) }, changed: [202611]), [2026]), 202611);
        Assert.Contains("zmieniła się po wysłaniu", moved.Note);

        // Nieczytelny plik: kwoty z tabeli deklaracji zostają, a podatku program nie wylicza.
        var unreadable = Month(VatYearSummary.Build(Source(files: [File(1, 202611)]), [2026]), 202611);
        Assert.Equal((null, null, 191m, false), (unreadable.Declaration!.OutputTax, unreadable.Declaration.InputTax, unreadable.Declaration.TaxDue, unreadable.NeedsReview));
        Assert.Contains("nie udało się odczytać", unreadable.Note);
    }

    [Fact]
    public void File_SubmittedWins_AndRecordsOnlyCorrectionKeepsDeclaration()
    {
        VatYearFile[] files = [File(1, 202611, DeclarationStatus.Accepted), File(2, 202611, due: null), File(3, 202611, DeclarationStatus.Created, due: 5m), File(4, 202611, DeclarationStatus.Rejected, due: 6m)];
        Assert.Equal(1, VatYearSummary.WithDeclaration(files)!.Id);
        var row = Month(VatYearSummary.Build(Source(files: files, declared: new() { [1] = Fields(278, 87) }), [2026]), 202611);
        Assert.Equal((DeclarationStatus.Sent, 191m), (row.State, row.Declaration!.TaxDue));
        Assert.Contains("nowszy plik", row.Note);

        var rejected = Month(VatYearSummary.Build(Source(files: [files[3]]), [2026]), 202611);
        Assert.Equal((DeclarationStatus.Rejected, null, false), (rejected.State, rejected.Declaration, rejected.NeedsReview));
        Assert.Contains("części deklaracyjnej", Month(VatYearSummary.Build(Source(files: [files[1]]), [2026]), 202611).Note);

        // Deklaracja dopisana spoza programu, bez ewidencji: nie jest „do korekty”, a ewidencja nie jest zerem.
        var external = Month(VatYearSummary.Build(Source(sums: [], files: [File(9, 202611, external: true)], declared: new() { [9] = Fields(278, 87) }, changed: [202611]), [2026]), 202611);
        Assert.Equal((null, false), (external.Current, external.NeedsReview));
        Assert.Contains("nie ma w programie", external.Note);
    }

    [Fact]
    public void Quarterly_SummariesHoldDeclaration_AndAreNotCountedTwice()
    {
        VatYearSum[] sums = [.. November, new(202610, Sale, "K_19", 100.30m), new(202610, Sale, "K_20", 23.40m), new(202604, Purchase, "K_43", 50m)];
        VatYearFile[] files = [File(1, 202610, form: JpkV7Forms.Quarterly, due: null), File(2, 202606, form: JpkV7Forms.Quarterly, due: 0, surplus: 50, carry: 20)];
        var result = VatYearSummary.Build(Source(JpkV7Forms.Quarterly, sums, files, declared: new() { [2] = Fields(0, 50) }, thisMonth: 202701), [2026]);
        Assert.Equal((16, 4), (result.Rows.Length, result.Rows.Count(x => x.IsQuarter)));
        Assert.Equal([202610, 202611, 202612, 202612], result.Rows[^4..].Select(x => x.Period));
        var last = QuarterOf(result, 202612);
        Assert.Equal((1900.70m, 300.99m, 87m), (last.Current!.SalesNet, last.Current.OutputTax, last.Current.InputTax));
        Assert.Equal((DeclarationStatus.Sent, null, false), (Month(result, 202610).State, Month(result, 202610).Declaration, Month(result, 202610).IsSettled));
        Assert.Contains("cały kwartał", Month(result, 202611).Note);
        Assert.Equal((0m, 30m, 20m), (QuarterOf(result, 202606).Declaration!.TaxDue, QuarterOf(result, 202606).Declaration!.Refund, QuarterOf(result, 202606).Declaration!.CarryForward));
        // Rok: miesiące, bez kwartałów; z deklaracji — tylko okresy, które ją mają.
        Assert.Equal(new VatYearAmounts(1900.70m, 250m, 300.99m, 400m, 137m), result.Total.Current);
        Assert.Equal((0m, 30m, "Kwoty z deklaracji: 1 z 4 okresów."), (result.Total.TaxDue, result.Total.Refund, result.Total.Note));

        // Zmiana w pierwszym miesiącu kwartału dotyczy też deklaracji kwartału.
        var changed = VatYearSummary.Build(Source(JpkV7Forms.Quarterly, sums, files, declared: new() { [2] = Fields(0, 50) }, changed: [202604], thisMonth: 202701), [2026]);
        Assert.Contains("(04.2026)", QuarterOf(changed, 202606).Note);
    }

    [Fact]
    public void FormOfFiles_WinsOverSetting_AndLegacyIsNotDeclaration()
    {
        // Firma przeszła na rozliczenie miesięczne: pierwszy kwartał zostaje kwartalny.
        var mixed = VatYearSummary.Build(Source(files: [File(1, 202603, form: JpkV7Forms.Quarterly), File(2, 202604)]), [2026]);
        Assert.Equal([202603], mixed.Rows.Where(x => x.IsQuarter).Select(x => x.Period));
        var both = VatYearSummary.Build(Source(files: [File(1, 202603, form: JpkV7Forms.Quarterly), File(2, 202603)]), [2026]);
        Assert.Contains("JPK_V7M i JPK_V7K", Assert.Single(both.Remarks));
        Assert.Contains("nie ma ustawionej formy", Assert.Single(VatYearSummary.Build(Source(form: null), [2026]).Remarks));

        var legacy = VatYearSummary.Build(Source(sums: [], legacy: [new(202603, true, 500m, 300m, 0m), new(202604, false, 10m, 40m, 30m)]), [2026]);
        var quarter = QuarterOf(legacy, 202603);
        Assert.Equal((VatYearStates.Legacy, null, 500m, 300m, null), (quarter.State, quarter.Current, quarter.Declaration!.OutputTax, quarter.Declaration.InputTax, quarter.Declaration.TaxDue));
        Assert.All([202601, 202602, 202603], x => Assert.Equal((VatYearStates.Legacy, null, null), (Month(legacy, x).State, Month(legacy, x).Current, Month(legacy, x).Declaration)));
        Assert.Equal(30m, Month(legacy, 202604).Declaration!.CarryForward);
        Assert.Equal((510m, 340m, null), (legacy.Total.OutputTax, legacy.Total.InputTax, legacy.Total.TaxDue));
    }

    [Fact]
    public void DeclarationAmounts_ReadFields_AndMissingPartIsNull()
    {
        XNamespace ns = "urn:test";
        XDocument Jpk(params object[] parts) => new(new XElement(ns + "JPK", parts));
        var amounts = JpkDeclarationReader.DeclarationAmounts(Jpk(new XElement(ns + "Deklaracja", new XElement(ns + "PozycjeSzczegolowe", new XElement(ns + "P_38", "278"), new XElement(ns + "P_61", "15"), new XElement(ns + "P_ORDZU", "7")))));
        Assert.Equal([new KeyValuePair<string, decimal>("P_38", 278m)], amounts!);
        Assert.Null(JpkDeclarationReader.DeclarationAmounts(Jpk(new XElement(ns + "Ewidencja"))));
    }
}
