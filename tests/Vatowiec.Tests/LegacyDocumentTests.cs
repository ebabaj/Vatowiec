using Vatowiec.Core.Application;
using Vatowiec.Core.Application.Legacy;
using Vatowiec.Core.Domain;
using Vatowiec.SharedContracts;

namespace Vatowiec.Tests;

// ADR-080 krok 3: dokumenty starego programu z ewidencją VAT, plan ich przeniesienia i uzgodnienie VAT (bez bazy).
public sealed class LegacyDocumentTests
{
    private const int Sale = 1, Purchase = 2, Excluded = 4;
    private static readonly LegacyDocumentSetup Setup = new(
        new Dictionary<string, int> { ["FS|S"] = 1, ["FZ|Z"] = 8 },
        new Dictionary<int, string> { [1] = DocumentDirection.Sale, [8] = DocumentDirection.Purchase },
        new Dictionary<string, LegacyVatTarget> { ["S|N|23"] = new(1, 1, Sale), ["Z|A|23"] = new(1, 1, Purchase), ["Z|X|23"] = new(1, 1, Excluded), ["S|O|23"] = new(1, 1, null), ["S|R|23"] = new(11, 1, Sale) },
        new Dictionary<string, int> { ["0000"] = 0, ["0001"] = 11, ["0002"] = 12 },
        new HashSet<string> { "PLN", "EUR" },
        new Dictionary<int, VatRegisterSetup>
        {
            [Sale] = new(Sale, "Sprzedaż", VatRegisterKind.Sale, null, false, false, true, false),
            [Purchase] = new(Purchase, "Zakup", VatRegisterKind.Purchase, 100, false, false, true, false),
            [Excluded] = new(Excluded, "Bez odliczenia", VatRegisterKind.Purchase, 0, false, false, true, false)
        },
        [new(1, 1, "K_19", "K_20", null, null, null, null, false), new(11, null, "K_10", null, null, "K_31", "K_32", null, false)])
    { PaymentMethods = ImportedPaymentsTests.Book };

    private static LegacyPackage Package(LegacyFixture data) => LegacyPackage.Read(data.Zip());
    private static LegacyDocument[] Read(LegacyFixture data) => LegacyDocuments.Read(Package(data), Setup);
    private static LegacyFixture Add(string date, string side, string vat) => LegacyFixture.Company().Document("X00001", date, side == "S" ? "FS" : "FZ", "X/1", side == "S" ? "0001" : "0002", side, "S1", vat, 100m, 23m);
    private static LegacyDocument Added(LegacyFixture data) => Read(data).Single(x => x.Key == "X00001");

    // Uwaga właściciela 2026-12-20: pusty, porzucony dokument ma się dać znaleźć po numerze wewnętrznym i obejrzeć.
    [Fact]
    public void AbandonedDocument_IsFoundFromDictionary_AndItsEntryIsShown()
    {
        var package = Package(LegacyFixture.Company().Add("KD", ("NR_DOK", "00777"), ("DATA", "2022.07.28"), ("WALUTA", "PLN")).Add("KD", ("NR_DOK", "00777"), ("DATA", "2022.07")));
        var items = LegacyDictionaries.Used(package);
        var kind = Assert.Single(items, x => x.Kind == LegacyMappingKinds.DocumentKind && x.Code.Length == 0);
        Assert.Equal(["00777"], kind.Records);
        Assert.Equal([new LegacyRecordRef("00777", new(2022, 7, 28), "")], LegacyDictionaries.Examples(package)(kind));
        Assert.Equal(["Z00001"], Assert.Single(items, x => x.Kind == LegacyMappingKinds.Vat && x.Side == "Z").Records);
        Assert.Equal(["S00001"], Assert.Single(items, x => x.Kind == LegacyMappingKinds.Category && x.Code == "S1").Records);

        static string[] Lines(LegacySourceRecord x) => [.. x.Sections.Select(s => $"{s.Title}: {string.Join(" / ", s.Rows.Select(r => string.Join(", ", r.Select(f => $"{f.Label}={f.Value}"))))}".Replace('\u00a0', ' '))];
        Assert.Equal(["Księga dokumentów: Data=28.07.2022, Rodzaj=—, Strona=—, Numer dokumentu=—, Kontrahent=—, Opis=—, Kwota=—, Waluta=PLN",
            "Kwoty w księdze: ", "Rejestr VAT: ", "Kwoty VAT według stawek: "], Lines(LegacySource.Read(package, "00777")!));
        var sale = Lines(LegacySource.Read(package, "S00001")!);
        Assert.Contains("Strona=sprzedaż, Numer dokumentu=FS/1/2023, Kontrahent=0001 Żółta Łódź spółka z o.o.", sale[0], StringComparison.Ordinal);
        Assert.Equal("Kwoty w księdze: Kategoria=S1 Sprzedaż, Kwota=1 000,00, Miesiąc=05.2023", sale[1]);
        Assert.Contains("Kategoria=N Sprzedaż krajowa, Stawka=23", sale[3], StringComparison.Ordinal);
        Assert.Null(LegacySource.Read(package, "brak"));
    }

    [Fact]
    public void SaleAndPurchase_KeepAmountsPartiesAndRegisterRow()
    {
        var all = Read(LegacyFixture.Company().Set("KD", 0, "DO_ZAPLATY", "-1230.00").Set("RV", 0, "LP", "7").Set("KD", 0, "D_TERMIN", "2023.05.24"));
        Assert.All(all, x => Assert.Empty(x.Waits));
        var sale = all[0];
        Assert.Equal(("S00001", 1230m, 202305, 1000m, 230m), (sale.Key, sale.Amount!.Value, sale.VatPeriod!.Value, sale.Net, sale.Vat));
        Assert.Equal((1, 0, 1230m, "PLN"), (sale.Data!.Header.DocumentKindId, sale.Data.Header.AuthorContractorId!.Value, sale.Data.Header.TotalAmount!.Value, sale.Data.Header.CurrencyCode));
        Assert.Equal([0, 11], sale.Data.Parties!.Select(x => x.ContractorId));
        Assert.Equal(new DateOnly(2023, 5, 24), Assert.Single(sale.Data.Payments!).Date);
        var entry = Assert.Single(sale.Entries);
        Assert.Equal((202305, 7, (string?)null, "S00001|S|1"), (entry.Period, entry.LineNumber!.Value, entry.ExclusionReason, entry.Key(sale.Key)));
        Assert.Equal([new("K_19", 1000m), new("K_20", 230m)], entry.Amounts);
        var purchase = all[1];
        Assert.Equal([12, 0], purchase.Data!.Parties!.Select(x => x.ContractorId));
        Assert.Equal((12, 100m), (purchase.Data.Header.AuthorContractorId!.Value, purchase.Entries[0].DeductionPercent!.Value));
        Assert.Equal([new("K_42", 200m), new("K_43", 46m)], purchase.Entries[0].Amounts);
    }

    [Theory]
    [InlineData("2020.09.30", "S", "N", "Archive", 0)]        // sprzed JPK_V7 — tylko kwoty według stawek
    [InlineData("2020.10.01", "S", "N", null, 2)]
    [InlineData("2023.01.10", "Z", "X", "NoDeduction", 0)]
    public void RegisterRow_OutsideJpk_KeepsOnlyAmountsByRate(string date, string side, string vat, string? reason, int amounts)
    {
        var entry = Assert.Single(Added(Add(date, side, vat)).Entries);
        Assert.Equal((reason, amounts), (entry.ExclusionReason, entry.Amounts.Length));
        Assert.Equal((100m, 23m), (Assert.Single(entry.Bases).NetAmount, entry.Bases[0].VatAmount));
    }

    [Fact]
    public void BuyerTaxedSale_UsesBuyerFields_AndAmountsOutsideRegisterAreNoted()
    {
        Assert.Equal([new("K_31", 100m), new("K_32", 23m)], Assert.Single(Added(Add("2023.06.01", "S", "R")).Entries).Amounts);
        var outside = Added(Add("2023.06.01", "S", "O"));
        Assert.Empty(outside.Entries);
        Assert.Contains("poza ewidencją", Assert.Single(outside.Remarks), StringComparison.Ordinal);
    }

    // §10.13: faktura do paragonu — według zatwierdzonego rodzaju dokumentu albo oznaczenia ze starego programu; oznaczenie ma dokument i wiersz ewidencji.
    [Fact]
    public void ReceiptInvoice_IsMarkedByDocumentKind_OrByOldMarker()
    {
        LegacyDocument Read(LegacyFixture data, bool byKind = false, int? description = 20) => LegacyDocuments.Read(Package(data), Setup with
        { ReceiptInvoices = byKind ? new HashSet<string> { "FS|S" } : new HashSet<string>(), ReceiptInvoiceDescription = description }).Single(x => x.Key == "X00001");
        var plain = Read(Add("2023.06.01", "S", "N"));
        Assert.Equal((0, 0), (plain.Data!.Descriptions!.Length, Assert.Single(plain.Entries).Markers.Length));
        foreach (var marked in new[] { Read(Add("2023.06.01", "S", "N"), true), Read(Add("2023.06.01", "S", "N").Add("RVJ", ("NR_DOK", "X00001"), ("KOD", "FP"), ("STAN", "T"))) })
        {
            Assert.Equal(new DocumentDescriptionData(20), Assert.Single(marked.Data!.Descriptions!));
            Assert.Equal(["FP"], Assert.Single(marked.Entries).Markers);
            Assert.Equal([new("K_19", 100m), new("K_20", 23m)], marked.Entries[0].Amounts); // kwoty bez zmian — z sum wyłącza je oznaczenie
        }
        Assert.Empty(Read(Add("2023.06.01", "Z", "A"), true).Data!.Descriptions!);
        Assert.Contains("brakuje kodu FP", Assert.Single(Read(Add("2023.06.01", "S", "N"), true, null).Waits), StringComparison.Ordinal);
    }

    [Fact]
    public void MissingDecisionsAndDoubtfulData_HoldOnlyThatDocument()
    {
        static string Why(LegacyFixture data) => string.Join(" ", Added(data).Waits);
        Assert.Contains("kwoty VAT tego dokumentu", Why(Add("2023.06.01", "S", "ZZ")), StringComparison.Ordinal);
        Assert.Contains("rodzaj dokumentu", Why(Add("2023.06.01", "S", "N").Set("KD", 2, "RD", "??")), StringComparison.Ordinal);
        Assert.Contains("ten sam numer wewnętrzny", Why(Add("2023.06.01", "S", "N").Document("X00001", "2023.06.02", "FS", "X/2", "0001", "S", "S1", "N", 1m, 0m)), StringComparison.Ordinal);
        Assert.Contains("marży", Why(Add("2023.06.01", "S", "N").Set("RV", 2, "MARZA", "T")), StringComparison.Ordinal);
        Assert.Contains("przenieś kontrahenta 0003", Why(Add("2023.06.01", "S", "N").Set("KD", 2, "DST_KLI", "0003").Add("DK", ("DST_KLI", "0003"), ("NAZWA", "Trzecia"))), StringComparison.Ordinal);
        Assert.All(Read(Add("2023.06.01", "S", "ZZ")).Where(x => x.Key != "X00001"), x => Assert.Empty(x.Waits));
        var unknown = Added(Add("2023.06.01", "S", "N").Set("KD", 2, "DST_KLI", "0099"));
        Assert.Equal((0, true), (unknown.Waits.Length, unknown.Remarks.Any(x => x.Contains("będzie bez kontrahenta", StringComparison.Ordinal))));
    }

    [Fact]
    public void Hash_ChangesOnlyWithTransferredFields()
    {
        static string Hash(LegacyFixture data) => Convert.ToHexString(Added(data).Hash);
        var start = Hash(Add("2023.06.01", "S", "N"));
        Assert.Equal(start, Hash(Add("2023.06.01", "S", "N").Add("RD", ("RD", "ZZ"), ("ZN", "S"), ("OPIS", "Nowy rodzaj"))));
        Assert.NotEqual(start, Hash(Add("2023.06.01", "S", "N").Set("RVV", 2, "VAT", "24.00")));
        Assert.NotEqual(start, Hash(Add("2023.06.01", "S", "N").Set("KD", 2, "UWAGI", "dopisek")));
    }

    // ADR-049 §7.3: forma zapłaty (KD.ZAPLATA) przenosi się także bez terminu; nieznana nazwa zostaje w uwagach, a brak formy niczego nie dopisuje.
    [Fact]
    public void PaymentMethod_IsKeptWithoutTerm_AndNeverGuessed()
    {
        LegacyDocument Read(string? method, string? due = null, string? paid = null)
        {
            var data = Add("2023.06.01", "S", "N");
            foreach (var (field, value) in new[] { ("ZAPLATA", method), ("D_TERMIN", due), ("D_ZAPLATY", paid) })
                if (value is not null) data.Set("KD", 2, field, value);
            return Added(data);
        }
        Assert.Equal([new(DocumentPaymentKind.Method, PaymentMethodCode: "TRANSFER")], Read("przelew").Data!.Payments!);
        Assert.Equal([new(DocumentPaymentKind.Due, new(2023, 6, 15), PaymentMethodCode: "CASH")], Read("gotówka", "2023.06.15").Data!.Payments!);
        Assert.Equal([new(DocumentPaymentKind.Paid, new(2023, 6, 2)), new(DocumentPaymentKind.Method, PaymentMethodCode: "TRANSFER")], Read("przelew", paid: "2023.06.02").Data!.Payments!);
        Assert.Empty(Read(null).Data!.Payments!);
        var unknown = Read("przedpłata");
        Assert.Empty(unknown.Data!.Payments!);
        Assert.Contains("Forma zapłaty w starym programie: przedpłata", unknown.Data.Header.Notes);
        Assert.Contains(unknown.Remarks, x => x.Contains("„przedpłata”", StringComparison.Ordinal));
    }

    // Dokument przeniesiony, zanim import czytał formę zapłaty, nie jest z tego powodu „zmieniony w starym programie” i nie zastępuje się sam.
    [Fact]
    public void PaymentMethod_DoesNotMarkEarlierImportAsChanged()
    {
        var without = Added(Add("2023.06.01", "S", "N"));
        var data = Add("2023.06.01", "S", "N").Set("KD", 2, "ZAPLATA", "przelew");
        var with = Added(data);
        var earlier = Convert.ToHexString(with.EarlierHashes[1]);
        Assert.Equal(Convert.ToHexString(without.EarlierHashes[1]), earlier);
        Assert.NotEqual(earlier, Convert.ToHexString(with.Hash));
        LegacyDocumentPlan One(string hash) => Plan(data, [Known(5)], [new("X00001", 5, hash, true, false, [202306])]).Single(x => x.Key == "X00001");
        Assert.Equal((LegacyDocumentStates.Moved, LegacyDocumentStates.Moved), (One(earlier).State, One(Convert.ToHexString(with.Hash)).State));
        Assert.Equal(LegacyDocumentActions.Replace, One(Convert.ToHexString(without.Hash)).Choice!.Action);
    }

    // --- Plan ---

    private static readonly Dictionary<string, LegacyDocumentChoice> NoDecisions = [];
    private static readonly HashSet<int> Open = [];
    private static LegacyKnownDocument Known(int id, string number = "FS/1/2023", int contractor = 11, DateOnly? date = null, string direction = DocumentDirection.Sale) =>
        new(id, direction, number, date ?? new(2023, 5, 10), null, new HashSet<int> { 0, contractor }, new HashSet<string>());
    private static LegacyDocumentPlan[] Plan(LegacyFixture data, LegacyKnownDocument[]? known = null, LegacyMovedDocument[]? moved = null, Dictionary<string, LegacyDocumentChoice>? decisions = null,
        HashSet<int>? closed = null, int? startYear = null) => LegacyDocumentPlanner.Plan(Read(data), known ?? [], moved ?? [], decisions ?? NoDecisions, closed ?? Open, startYear);

    [Fact]
    public void ExistingDocument_IsProposed_AndTwoCandidatesWaitForUser()
    {
        var data = LegacyFixture.Company();
        Assert.All(Plan(data), x => Assert.Equal((LegacyDocumentStates.Ready, LegacyDocumentActions.Create), (x.State, x.Choice!.Action)));
        // Inny kontrahent, data albo strona to inny dokument.
        Assert.All(Plan(data, [Known(1, contractor: 99), Known(2, date: new(2023, 5, 11)), Known(3, direction: DocumentDirection.Purchase)]), x => Assert.Equal(LegacyDocumentStates.Ready, x.State));
        var one = Plan(data, [Known(5)])[0];
        Assert.Equal((LegacyDocumentStates.Decision, new LegacyDocumentChoice(LegacyDocumentActions.Link, 5)), (one.State, one.Proposal));
        var two = Plan(data, [Known(5), Known(6)])[0];
        Assert.Equal((LegacyDocumentStates.Decision, (LegacyDocumentChoice?)null, 4), (two.State, two.Proposal, two.Options.Length));
        var decided = Plan(data, [Known(5), Known(6)], decisions: new() { ["S00001"] = new(LegacyDocumentActions.Link, 6) })[0];
        Assert.Equal((LegacyDocumentStates.Ready, 6, true), (decided.State, decided.Choice!.DocumentId!.Value, decided.IsDecided));
        var stale = Plan(data, [Known(5)], decisions: new() { ["S00001"] = new(LegacyDocumentActions.Link, 6) })[0];
        Assert.Equal((LegacyDocumentStates.Decision, true), (stale.State, stale.Remark!.Contains("nieaktualna", StringComparison.Ordinal)));
    }

    [Fact]
    public void SkippedDocument_StaysInOldProgram_AndEveryEffectIsExplained()
    {
        var skip = new LegacyDocumentChoice(LegacyDocumentActions.Skip);
        var data = LegacyFixture.Company();
        var skipped = Plan(data, decisions: new() { ["S00001"] = skip })[0];
        Assert.Equal((LegacyDocumentStates.Skipped, skip, true), (skipped.State, skipped.Choice!, skipped.IsDecided));
        Assert.Equal(["Z00001"], LegacyDocumentPlanner.Portion(Plan(data, decisions: new() { ["S00001"] = skip }), 10).Select(x => x.Key));
        // Uzgodnienie VAT dalej pokazuje różnicę i jej powód.
        var sale = LegacyVatComparison.Compare(Package(data), Plan(data, decisions: new() { ["S00001"] = skip }), [], null)[0];
        Assert.Equal((-1000m, "Dokumenty z decyzją „nie przenoś”: 1."), (sale.NetDifference, sale.Remark));
        // Dokument, który na coś czeka, też można pominąć; przeniesionego — już nie, ale usunięty w Vatowcu tak.
        var waiting = Plan(Add("2023.06.01", "S", "ZZ")).Single(x => x.Key == "X00001");
        Assert.Equal((LegacyDocumentStates.Waiting, skip), (waiting.State, Assert.Single(waiting.Options)));
        Assert.Equal(LegacyDocumentStates.Skipped, Plan(Add("2023.06.01", "S", "ZZ"), decisions: new() { ["X00001"] = skip }).Single(x => x.Key == "X00001").State);
        LegacyMovedDocument Moved(bool deleted) => new("S00001", 5, Convert.ToHexString(Read(data)[0].Hash), true, false, [202305], deleted);
        Assert.Equal(LegacyDocumentStates.Moved, Plan(data, [Known(5)], [Moved(false)], new() { ["S00001"] = skip })[0].State);
        Assert.Equal(LegacyDocumentStates.Skipped, Plan(data, [], [Moved(true)], new() { ["S00001"] = skip })[0].State);
        // Korekta pominiętego dokumentu przechodzi bez powiązania, z uwagą.
        var correction = Plan(LegacyFixture.Company().Document("A00001", "2023.05.02", "FS", "FK/1", "0001", "S", "S1", "N", -10m, -2.3m).Set("KD", 2, "NR_DOKZ", "S00001"), decisions: new() { ["S00001"] = skip }).Single(x => x.Key == "A00001");
        Assert.Equal((LegacyDocumentStates.Ready, true), (correction.State, correction.Remark!.Contains("Dokumentu S00001, którego dotyczy, nie przenosimy", StringComparison.Ordinal)));
    }

    [Fact]
    public void DocumentOfSkippedContractor_WaitsInsteadOfLosingHim()
    {
        var contractors = Setup.Contractors.Where(x => x.Key != "0001").ToDictionary(x => x.Key, x => x.Value);
        var sale = LegacyDocuments.Read(Package(LegacyFixture.Company()), Setup with { Contractors = contractors, SkippedContractors = new HashSet<string> { "0001" } })[0];
        Assert.Equal("Kontrahent 0001 ma decyzję „nie przenoś”. Cofnij ją w zakładce „Kontrahenci” albo nie przenoś też tego dokumentu.", Assert.Single(sale.Waits));
        Assert.Equal(new() { ["0001"] = 1, ["0002"] = 1 }, LegacyDocuments.CountByContractor(Package(LegacyFixture.Company())));
    }

    // ADR-080 §10.10: przy imporcie od wybranego roku słowniki i kontrahenci obejmują tylko to, czego potrzebują jego dokumenty.
    [Fact]
    public void StartYear_LimitsDictionariesAndContractors()
    {
        var package = Package(LegacyFixture.Company().Add("DK", ("DST_KLI", "0003"), ("NAZWA", "Dawny fikcyjny"), ("KRAJ", "NIGDZIE")).Add("DK", ("DST_KLI", "0004"), ("NAZWA", "Bez dokumentów"))
            .Document("A00001", "2019.03.10", "FD", "1/2019", "0003", "S", "S9", "Q", 10m, 2.30m)
            .Document("B00001", "2022.12.30", "FG", "9/2022", "0002", "Z", "K8", "A", 10m, 2.30m).Set("KP", 3, "RMD", "2023.01"));
        string[] Codes(int? year, params string[] moved) =>
            [.. LegacyDictionaries.Used(package, year, LegacyScope.Documents(package, year, moved)).Where(x => x.Kind is LegacyMappingKinds.DocumentKind or LegacyMappingKinds.Category).Select(x => x.Code).Order(StringComparer.Ordinal)];
        string[] Contractors(int? year, params string[] moved) => [.. (LegacyScope.Contractors(package, LegacyScope.Documents(package, year, moved)) ?? new HashSet<string> { "wszyscy" }).Order(StringComparer.Ordinal)];
        bool HasCountry(int? year) => LegacyDictionaries.Used(package, year, LegacyScope.Documents(package, year, [])).Any(x => x.Kind == LegacyMappingKinds.Country && x.Side == "NIGDZIE");

        Assert.Equal(["FD", "FG", "FS", "FZ", "K1", "K8", "S1", "S9"], Codes(null));
        Assert.Equal(["FS", "FZ", "K1", "K8", "S1"], Codes(2023)); // K8 — wpis księgi ze stycznia 2023 do dokumentu z grudnia
        Assert.Equal(["FD", "FS", "FZ", "K1", "K8", "S1", "S9"], Codes(2023, "A00001")); // przeniesiony wcześniej nadal potrzebuje odpowiedników
        Assert.Equal((true, false), (HasCountry(null), HasCountry(2023)));
        Assert.Equal(["wszyscy"], Contractors(null));
        Assert.Equal(["0000", "0001", "0002"], Contractors(2023));
        Assert.Equal(["0000", "0001", "0002", "0003"], Contractors(2023, "A00001"));
        Assert.Equal(["0000"], Contractors(2024));
        Assert.Equal(new() { ["0001"] = 1, ["0002"] = 1 }, LegacyDocuments.CountByContractor(package, LegacyScope.Documents(package, 2023, [])));
    }

    [Fact]
    public void StartYearAndClosedMonth_StopDocument()
    {
        Assert.All(Plan(LegacyFixture.Company(), startYear: 2024), x => Assert.Equal(LegacyDocumentStates.Outside, x.State));
        Assert.All(Plan(LegacyFixture.Company(), closed: [202305]), x => Assert.Equal((LegacyDocumentStates.Waiting, true), (x.State, x.Remark!.Contains("05.2023 jest zamknięty", StringComparison.Ordinal))));
    }

    [Fact]
    public void MovedDocument_FollowsChangesInBothPrograms()
    {
        var data = LegacyFixture.Company();
        var hash = Convert.ToHexString(Read(data)[0].Hash);
        LegacyDocumentPlan One(LegacyMovedDocument moved, Dictionary<string, LegacyDocumentChoice>? decisions = null) => Plan(data, [Known(5)], [moved], decisions)[0];
        Assert.Equal((LegacyDocumentStates.Moved, 5), (One(new("S00001", 5, hash, true, false, [202305])).State, One(new("S00001", 5, hash, true, false, [202305])).DocumentId!.Value));
        Assert.Equal(LegacyDocumentActions.Replace, One(new("S00001", 5, "00", true, false, [202305])).Choice!.Action);
        var both = One(new("S00001", 5, "00", true, true, [202305]));
        Assert.Equal((LegacyDocumentStates.Changed, (LegacyDocumentChoice?)null, 2), (both.State, both.Proposal, both.Options.Length));
        var linked = One(new("S00001", 5, "00", false, false, []));
        Assert.Equal((LegacyDocumentStates.Changed, LegacyDocumentActions.Keep), (linked.State, linked.Proposal!.Action));
        // Usunięty w Vatowcu nie wraca sam.
        var deleted = new LegacyMovedDocument("S00001", 5, hash, true, false, [], true);
        Assert.Equal((LegacyDocumentStates.Decision, (LegacyDocumentChoice?)null), (One(deleted).State, One(deleted).Proposal));
        Assert.Equal(LegacyDocumentStates.Ready, One(deleted, new() { ["S00001"] = new(LegacyDocumentActions.Create) }).State);
        var missing = Plan(data, moved: [new("DAWNY", 9, "00", true, false, [])])[^1];
        Assert.Equal(("DAWNY", LegacyDocumentStates.Missing, 9), (missing.Key, missing.State, missing.DocumentId!.Value));
    }

    [Fact]
    public void Correction_GoesAfterItsOriginal_OrWaitsWithIt()
    {
        LegacyFixture Data(string vat) => LegacyFixture.Company().Document("A00001", "2023.05.02", "FS", "FK/1", "0001", "S", "S1", "N", -10m, -2.3m).Set("KD", 2, "NR_DOKZ", "B00001")
            .Document("B00001", "2023.05.03", "FS", "FS/9", "0001", "S", "S1", vat, 10m, 2.3m);
        var plans = Plan(Data("N"));
        var correction = plans.Single(x => x.Key == "A00001");
        Assert.Equal(("B00001", "FS/9"), (correction.Source!.CorrectedKey, Assert.Single(correction.Source.Data!.Relations!).RelatedNumber));
        Assert.Equal(["B00001", "A00001"], LegacyDocumentPlanner.Portion(plans, 1).Select(x => x.Key));
        correction = Plan(Data("ZZ")).Single(x => x.Key == "A00001");
        Assert.Equal((LegacyDocumentStates.Waiting, true), (correction.State, correction.Remark!.Contains("Czeka na dokument B00001", StringComparison.Ordinal)));
    }

    // --- Uzgodnienie VAT ---

    [Fact]
    public void VatComparison_ExplainsDifferences()
    {
        var data = LegacyFixture.Company().Add("PVAT", ("ROK", "2023"), ("OKR", "M"), ("MSC", "05"), ("NALEZNY", "330.00"), ("ZAKUP_VAT", "46.00")).Add("PVAT", ("ROK", "2023"), ("OKR", "K"), ("MSC", "2"), ("PRZENIES", "5.00"));
        var plans = Plan(data, moved: [new("S00001", 5, Convert.ToHexString(Read(data)[0].Hash), true, false, [202305])]);
        LegacyVatCheckRow[] Compare(params LegacyVatNewEntry[] entries) => LegacyVatComparison.Compare(Package(data), plans, entries, null);
        var rows = Compare(new LegacyVatNewEntry(5, VatRegisterKind.Sale, 202305, 1000m, 230m));
        Assert.Equal([(VatRegisterKind.Sale, true, 330m), (VatRegisterKind.Purchase, false, 46m)], rows.Select(x => (x.Register, x.IsEqual, x.OldTax!.Value)));
        Assert.Contains("inny podatek niż jego rejestr", rows[0].Remark, StringComparison.Ordinal);
        Assert.Equal("Nieprzeniesione dokumenty: 1.", rows[1].Remark);
        rows = Compare(new(5, VatRegisterKind.Sale, 202305, 1000m, 231m), new(8, VatRegisterKind.Sale, 202305, 10m, 2m));
        Assert.Equal((10m, 3m), (rows[0].NetDifference, rows[0].VatDifference));
        Assert.Contains("Dokumenty tylko w Vatowcu: 1. Inna kwota albo inny miesiąc: FS/1/2023.", rows[0].Remark, StringComparison.Ordinal);
        Assert.Empty(LegacyVatComparison.Compare(Package(data), plans, [], 2024));
        Assert.Equal([new(202305, false, 330m, 46m, 0m), new(202306, true, 0m, 0m, 5m)], LegacyVatComparison.Settlements(Package(data)));
    }

    // Przegląd 98c977d, R10: strona albo miesiąc obecne tylko w Vatowcu też są różnicą — inaczej program proponowałby zamknięcie miesiąca.
    [Fact]
    public void VatComparison_IncludesSidesAndMonthsOnlyInVatowiec()
    {
        var data = LegacyFixture.Company().Document("S00002", "2023.07.03", "FS", "FS/2/2023", "0001", "S", "S1", "N", 100m, 23m);
        LegacyVatNewEntry[] entries = [new(8, VatRegisterKind.Purchase, 202307, 200m, 46m), new(9, VatRegisterKind.Sale, 202306, 10m, 2.3m),
            new(10, VatRegisterKind.Sale, 202304, 1m, 0.23m), new(11, VatRegisterKind.Sale, 202308, 1m, 0.23m)];
        LegacyVatCheckRow[] Compare(int? year) => LegacyVatComparison.Compare(Package(data), Plan(data), entries, year);
        var rows = Compare(null);
        Assert.Equal([(202305, VatRegisterKind.Sale), (202305, VatRegisterKind.Purchase), (202306, VatRegisterKind.Sale), (202307, VatRegisterKind.Sale), (202307, VatRegisterKind.Purchase)],
            rows.Select(x => (x.Period, x.Register)));
        Assert.Equal((0, 0m, 200m, 46m, "Dokumenty tylko w Vatowcu: 1."), (rows[4].OldDocuments, rows[4].OldNet, rows[4].NetDifference, rows[4].VatDifference, rows[4].Remark));
        Assert.Equal(LegacyClosingStates.Differs, LegacyClosing.Plan([.. rows.Where(x => x.Period == 202306)], [], [], 202612).Single().State);
        Assert.Equal(202304, Compare(2023)[0].Period); // rok wybrany w imporcie liczy się od stycznia
    }

    [Fact]
    public void RegisterAmounts_UseRatesWithExchangeRate_OrJpkFields()
    {
        Assert.Equal((430.5m, 0m), LegacyVatComparison.Amounts(VatRegisterKind.Sale, 4.305m, [(100m, 0m)], [new("K_21", 999m)]));
        Assert.Equal((110m, 22.5m), LegacyVatComparison.Amounts(VatRegisterKind.Sale, null, [], [new("K_11", 10m), new("K_12", 10m), new("K_19", 100m), new("K_20", 22.5m)]));
        Assert.Equal((200m, 46m), LegacyVatComparison.Amounts(VatRegisterKind.Purchase, null, [], [new("K_42", 200m), new("K_43", 46m)]));
    }
}
