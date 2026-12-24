using Vatowiec.Core.Application.Legacy;
using Vatowiec.SharedContracts;

namespace Vatowiec.Tests;

// ADR-080 krok 2: propozycje odpowiedników słowników i plan przeniesienia kontrahentów (bez bazy).
public sealed class LegacyContractorTests
{
    private static readonly LegacyTargets Targets = new(
        [new(1, "FS", "Sale", true), new(8, "FZ", "Purchase", true), new(15, "RS", "Sale", true), new(18, "DW", "Internal", true), new(24, "PK", "Internal", true)],
        [new(1, "KPIR-SPRZEDAZ", "SalesRevenue", false, null, true), new(2, "KPIR-WYDATKI", "OtherExpenses", false, null, true), new(3, "KPIR-BR", "OtherExpenses", true, null, true),
            new(4, "KPIR-WYNAGR", "Salaries", false, null, true), new(5, "RYC-5,5", null, false, 5.5m, true), new(6, "KPIR-TOWARY", "PurchaseGoods", false, null, false)],
        [new(1, "KR", true), new(2, "WDT", true), new(4, "EX", true), new(11, "RC", true)],
        [new(1, "23", true), new(7, "0", true), new(8, "ZW", true), new(9, "NP", true), new(10, "OO", true)],
        [new(1, "Sale", null, false, true, true), new(2, "Purchase", 100, false, true, true), new(3, "Purchase", 50, false, true, true), new(4, "Purchase", 0, false, true, true)]);

    private static (LegacyTarget? Target, string? Remark) Propose(LegacyFixture data, string kind, string key)
    {
        var item = Assert.Single(LegacyDictionaries.Used(LegacyPackage.Read(data.Zip())), x => x.Kind == kind && x.Key == key);
        return LegacyDictionaries.Propose(item, Targets);
    }

    private static LegacyFixture Vat(string side, string category, string text, string rate)
    {
        var x = LegacyFixture.Company().Document("X00001", "2023.06.01", "FS", "1", "0001", side, "S1", category, 10, 0);
        return x.Add("RVK", ("ZRV", side), ("KAT_RV", category), ("OPIS", text)).Set("RVV", 2, "SV", rate);
    }

    [Theory]
    [InlineData("FA", "S", 1, null)]
    [InlineData("FV", "Z", 8, null)]
    [InlineData("FS", "S", 1, null)]
    [InlineData("RA", "S", 15, null)]
    [InlineData("PK", "", 24, null)]
    [InlineData("FD", "S", null, "FD")]   // nieznany skrót — nowy rodzaj
    [InlineData("FS", "Z", null, null)]   // symbol zajęty przez inną stronę — decyzja
    [InlineData("", "P", null, null)]
    public void DocumentKinds_AreProposedBySymbolAndSide(string kind, string side, int? id, string? symbol)
    {
        var data = LegacyFixture.Company().Document("X00001", "2023.06.01", kind, "1", "0001", side, "S1", "N", 10, 0);
        var (target, _) = Propose(data, LegacyMappingKinds.DocumentKind, LegacyDictionaries.KindKey(kind, side));
        Assert.Equal((id, symbol), (target?.DocumentKindId, target?.NewSymbol));
    }

    [Theory]
    [InlineData("FP", "S", "", 1, null, true)]
    [InlineData("FV", "S", "Faktura VAT do paragonu", 1, null, true)]
    [InlineData("FD", "S", "Faktury do paragonów", 1, null, true)]
    [InlineData("FP", "Z", "", null, "FP", false)]      // zakup — zwykły nowy rodzaj
    [InlineData("PF", "S", "Paragon fiskalny", null, "PF", false)]
    public void ReceiptInvoiceKinds_AreProposedWithMarker(string kind, string side, string text, int? id, string? symbol, bool marked)
    {
        var data = LegacyFixture.Company().Document("X00001", "2023.06.01", kind, "1", "0001", side, "S1", "N", 10, 0).Add("RD", ("RD", kind), ("ZN", side), ("OPIS", text));
        var (target, remark) = Propose(data, LegacyMappingKinds.DocumentKind, LegacyDictionaries.KindKey(kind, side));
        Assert.Equal((id, symbol, marked), (target!.DocumentKindId, target.NewSymbol, target.IsReceiptInvoice));
        Assert.Equal(marked, remark?.Contains("oznaczenie FP", StringComparison.Ordinal) == true);
    }

    [Fact]
    public void NewKindUsedOnBothSides_WaitsForUser_SoProposalsCanBeApprovedTogether()
    {
        var data = LegacyFixture.Company().Document("X00001", "2023.06.01", "RE", "1", "0001", "S", "S1", "N", 10, 0).Document("X00002", "2023.06.01", "re", "2", "0001", "Z", "S1", "N", 10, 0)
            .Document("X00003", "2023.06.01", "FD", "3", "0001", "S", "S1", "N", 10, 0);
        var kinds = LegacyDictionaries.ProposeAll(LegacyDictionaries.Used(LegacyPackage.Read(data.Zip())), Targets).Where(x => x.Item.Kind == LegacyMappingKinds.DocumentKind).ToArray();
        Assert.Equal("FD", Assert.Single(kinds, x => x.Target?.NewSymbol is not null).Target!.NewSymbol);
        Assert.Equal(2, kinds.Count(x => x.Target is null && x.Remark!.Contains("po różnych stronach", StringComparison.Ordinal)));
    }

    [Theory]
    [InlineData("P", "7", "0", "2023.01", 1)]
    [InlineData("K", "13", "0", "2007.01", 2)]  // od 2007 r. pozostałe wydatki, bez kategorii B+R
    [InlineData("K", "13", "0", "2005.01", 4)]  // do 2006 r. wynagrodzenia
    [InlineData("", "0", "5.5", "", 5)]
    [InlineData("K", "10", "0", "2007.01", null)] // kategoria wyłączona — brak propozycji
    public void LedgerCategories_FollowColumnAndPeriod(string nature, string column, string rate, string from, int? id)
    {
        var date = from.StartsWith("2005", StringComparison.Ordinal) ? "2006.06.01" : "2023.06.01";
        var data = LegacyFixture.Company().Add("KPK", ("KAT_KP", "Q"), ("RM", from), ("OPIS", "Opis"), ("KP", nature), ("RE", rate), ("KPIR", column))
            .Document("X00001", date, "FS", "1", "0001", "S", "Q", "N", 10, 0);
        var key = LegacyDictionaries.CategoryKey(LegacyPackage.Read(data.Zip()), "Q", date == "2006.06.01" ? 200606 : 202306);
        var (target, remark) = Propose(data, LegacyMappingKinds.Category, key);
        Assert.Equal(id, target?.AccountingCategoryId);
        Assert.Equal(id is null, remark is not null);
    }

    [Fact]
    public void LedgerCategory_OutsideRevenueAndCosts_IsProposedWithoutEntry_AndChangesWithPeriod()
    {
        var data = LegacyFixture.Company().Add("KPK", ("KAT_KP", "O"), ("OPIS", "Od podatku"), ("KP", "O")).Add("KPK", ("KAT_KP", "O"), ("RM", "2023.06"), ("OPIS", "Inne"), ("KP", "K"), ("KPIR", "13"))
            .Document("X00001", "2023.05.01", "PK", "1", "0001", "", "O", "N", 10, 0).Document("X00002", "2023.06.01", "PK", "2", "0001", "", "O", "N", 10, 0);
        Assert.Equal(new LegacyTarget(), Propose(data, LegacyMappingKinds.Category, "O|0").Target);
        Assert.Equal(2, Propose(data, LegacyMappingKinds.Category, "O|202306").Target!.AccountingCategoryId);
    }

    [Theory]
    [InlineData("S", "A", "Sprzedaż opodatkowana podatkiem VAT", "23", 1, 1, 1)]
    [InlineData("S", "A", "Sprzedaż opodatkowana podatkiem VAT", "ZW", 1, 8, 1)]
    [InlineData("S", "W", "Wewnatrzwspólnotowa dostawa (eksport)", "0", 2, 7, 1)]
    [InlineData("S", "W", "Wewnatrzwspólnotowa dostawa (eksport)", "23", null, null, null)]
    [InlineData("S", "V", "Dostawa towarów, dla której podatnikiem jest nabywca", "OO", null, null, null)]
    [InlineData("Z", "U", "Import usług", "23", null, null, null)]
    [InlineData("Z", "Z", "Odwrotne obciążenie (zakup złomu)", "23", null, null, null)]
    [InlineData("Z", "B", "Zakupy opodatkowane służące sprzedaży opodatkowanej i zw", "23", 1, 1, 2)]
    [InlineData("Z", "N", "Zakupy za które nie przysługuje odliczenie podatku.", "23", 1, 1, 4)]
    [InlineData("Z", "N", "Zakupy za które nie przysługuje odliczenie podatku.", "-", null, null, null)]
    [InlineData("Z", "C", "Zakupy zalicz.do środ.trwałych związ.wyłącznie ze sprz.opodatkowaną", "23", null, null, null)] // nie ma rejestru środków trwałych
    [InlineData("Z", "O", "Zakupy,leasing,najem samochodów osobowych bez prawa naliczenia podatku", "23", null, null, null)]
    public void VatAmounts_AreProposedOnlyWhenDescriptionSettlesThem(string side, string category, string text, string rate, int? vatCategory, int? vatRate, int? register)
    {
        var (target, remark) = Propose(Vat(side, category, text, rate), LegacyMappingKinds.Vat, LegacyDictionaries.VatKey(side, category, rate));
        Assert.Equal((vatCategory, vatRate, register), (target?.VatCategoryId, target?.VatRateId, target?.VatRegisterId));
        Assert.Equal(target is null, remark is not null);
    }

    // --- Kontrahenci ---

    private static (string? Value, string? Warning) Check(string field, string? value, string country) =>
        (LegacyContractors.Compact(value), field == "TaxId" && country == "PL" && LegacyContractors.Compact(value).Length != 10 ? "Numer podatkowy: nieprawidłowy." : null);

    private static LegacyContractor[] Read(LegacyFixture data, bool canPesel = true) =>
        LegacyContractors.Read(LegacyPackage.Read(data.Zip()), new Dictionary<string, string> { ["|"] = "PL", ["|POLSKA"] = "PL" }, Check, x => x.Length == 26, canPesel,
            new Dictionary<string, string> { ["1234"] = "Fikcyjny Urząd Skarbowy" });

    private static LegacyContractor Single(params (string Field, string Value)[] values) =>
        Read(LegacyFixture.Company().Add("DK", [("DST_KLI", "0009"), ("NAZWA", "Firma fikcyjna"), .. values])).Single(x => x.Key == "0009");

    private static LegacyContractorPlan[] Plan(LegacyFixture data, LegacyKnownContractor[]? known = null, LegacyKnownLink[]? links = null, params (string Key, LegacyContractorChoice Choice)[] decisions) =>
        LegacyContractorPlanner.Plan(Read(data), [new(0, null, "Firma własna", "1234563218", null, null), .. known ?? []], links ?? [], decisions.ToDictionary(x => x.Key, x => x.Choice));

    private static LegacyFixture With(params (string Key, string Name, string Short, string TaxId)[] rows)
    {
        var data = LegacyFixture.Company();
        foreach (var x in rows) data.Add("DK", ("DST_KLI", x.Key), ("NAZWA", x.Name), ("NAZWA_SKR", x.Short), ("NIPBK", x.TaxId), ("KK", "PL"));
        return data;
    }

    // Pytanie właściciela 2026-12-20: „A jak oznaczyć kontrahenta «nie przenoś»?”
    [Fact]
    public void SkippedContractor_StaysInOldProgram_AndNobodyDependsOnIt()
    {
        var skip = new LegacyContractorChoice(LegacyContractorActions.Skip);
        var data = With(("0011", "Pierwsza", "KOD", "5555555555"), ("0012", "Pierwsza", "KOD", "5555555555"));
        LegacyContractorPlan One(string key, params (string, LegacyContractorChoice)[] decisions) => Plan(data, decisions: decisions).Single(x => x.Source.Key == key);
        Assert.Equal((LegacyContractorActions.SameAs, "0011"), (One("0012").Choice!.Action, One("0012").Choice!.SameAsKey));
        Assert.Equal(skip, One("0012").Options[^1]);
        var skipped = One("0011", ("0011", skip));
        Assert.Equal((LegacyContractorStates.Skipped, skip, true, true), (skipped.State, skipped.Choice!, skipped.IsDecided, skipped.Remark!.Contains("Cofnij decyzję", StringComparison.Ordinal)));
        // Drugi z tym samym numerem nie wskazuje już pominiętego, a kod jest wolny.
        Assert.Equal((LegacyContractorStates.Ready, new LegacyContractorChoice(LegacyContractorActions.Create, Code: "KOD")), (One("0012", ("0011", skip)).State, One("0012", ("0011", skip)).Choice!));
        var stale = One("0012", ("0011", skip), ("0012", new(LegacyContractorActions.SameAs, SameAsKey: "0011")));
        Assert.Equal((false, true), (stale.IsDecided, stale.Remark!.Contains("nieaktualna", StringComparison.Ordinal)));
        // Także przed zatwierdzeniem kraju; własnej firmy i przeniesionego pominąć się nie da.
        var abroad = LegacyFixture.Company().Add("DK", ("DST_KLI", "0020"), ("NAZWA", "Zagraniczna"), ("KRAJ", "NIGDZIE"));
        Assert.Equal([skip], Plan(abroad).Single(x => x.Source.Key == "0020").Options);
        Assert.Equal(LegacyContractorStates.Skipped, Plan(abroad, decisions: ("0020", skip)).Single(x => x.Source.Key == "0020").State);
        Assert.Equal(LegacyContractorStates.Ready, One(LegacyRows.OwnCompany, (LegacyRows.OwnCompany, skip)).State);
        Assert.Equal(LegacyContractorStates.Changed, Plan(data, [new(7, null, "Pierwsza", "5555555555", null, null)], [new("0011", 7, "00")], ("0011", skip)).Single(x => x.Source.Key == "0011").State);
    }

    [Fact]
    public void Contractor_KeepsDataAndReportsWhatCannotBeMoved()
    {
        var x = Single(("NAZWA_CD", "druga linia"), ("NIPBK", "3333333333,44"), ("ULICA", "Zmyślona"), ("NR_DOM", "5"), ("KOD", "99-\r\n999"), ("MIASTO", "Nigdzie"), ("KONTO", "11 2222 3333 4444 5555 6666 7777"),
            ("TEL", "600 100 200"), ("TELD", "wew. 5"), ("E_MAIL", "a@b.example;c@d.example"), ("J", "N"), ("KK", "PL"));
        Assert.Equal(("Firma fikcyjna druga linia", "3333333333,44", "PL", false), (x.Name, x.TaxId, x.CountryCode, x.IsActive));
        Assert.Single(x.Warnings);
        Assert.Equal(new LegacyAddress(false, null, "Zmyślona", "5", null, "99-999", "Nigdzie", null), Assert.Single(x.Addresses));
        Assert.Equal("11222233334444555566667777", Assert.Single(x.Accounts).Number);
        Assert.Equal(("Kontakt", "+48600100200", (string?)null), (x.Contact!.Name, x.Contact.Phone, x.Contact.Email));
        Assert.Contains("wew. 5", x.Contact.Notes, StringComparison.Ordinal);
        Assert.Contains("a@b.example;c@d.example", x.Contact.Notes, StringComparison.Ordinal);
        Assert.Contains(Single(("KONTO", "123"), ("KK", "PL")).Remarks, r => r.Contains("Rachunek", StringComparison.Ordinal));
    }

    [Theory]
    [InlineData("DE", "", "DE123456789", "DE", null, "DE123456789")]
    [InlineData("DE", "", "123456789", "DE", "123456789", null)]  // bez prefiksu nie wiadomo, czy to numer VAT UE
    [InlineData("GR", "", "EL123456789", "GR", null, "EL123456789")]
    [InlineData("", "", "EL123456789", "GR", null, "EL123456789")] // sam prefiks numeru wskazuje kraj
    [InlineData("NO", "NORWEGIA", "999", "NO", "999", null)]
    [InlineData("", "Polska", "1111111111", "PL", "1111111111", null)]
    [InlineData("", "NORWEGIA", "999", null, "999", null)]          // kraj do zatwierdzenia
    public void Contractor_CountryAndNumber(string code, string country, string number, string? expected, string? taxId, string? vatEuId)
    {
        var x = Single(("KK", code), ("KRAJ", country), ("NIPBK", number));
        Assert.Equal((expected, taxId, vatEuId), (x.CountryCode, x.TaxId, x.VatEuId));
    }

    [Fact]
    public void Contractor_HistoryIsMovedOnlyWithDates()
    {
        LegacyContractor History(params (string From, string Name, string City)[] rows)
        {
            var data = LegacyFixture.Company().Add("DK", ("DST_KLI", "0009"), ("NAZWA", "Nowa nazwa"), ("MIASTO", "Nowe Miasto"), ("KK", "PL"));
            foreach (var r in rows) data.Add("DKA", ("DST_KLI", "0009"), ("DATAOD", r.From), ("NAZWA", r.Name), ("MIASTO", r.City));
            return Read(data).Single(x => x.Key == "0009");
        }
        var dated = History(("", "Stara nazwa", "Stare Miasto"), ("2022.03.01", "Nowa nazwa", "Nowe Miasto"));
        Assert.Equal([new(null, "Stara nazwa"), new(new(2022, 3, 1), "Nowa nazwa")], dated.Names);
        Assert.Equal([(null, "Stare Miasto"), (new DateOnly(2022, 3, 1), "Nowe Miasto")], dated.Addresses.Select(x => (x.ValidFrom, x.City)));
        // Bez daty, z nieczytelną datą albo gdy ostatni wpis nie zgadza się z kartą — tylko bieżące dane i uwaga.
        foreach (var unknown in new[] { History(("", "Stara nazwa", "Stare Miasto")), History(("2022.03", "Nowa nazwa", "Nowe Miasto"), ("", "Stara nazwa", "")), History(("2022.03.01", "Inna", "Inne")) })
        {
            Assert.Equal([new LegacyName(null, "Nowa nazwa")], unknown.Names);
            Assert.Single(unknown.Remarks);
        }
        Assert.Empty(History(("", "Nowa nazwa", "Nowe Miasto")).Remarks);
    }

    // Przy urzędzie skarbowym pole PESEL starego programu ma kod urzędu: nie jest PESEL i nie łączy dwóch kart tego samego urzędu.
    [Theory, InlineData(true), InlineData(false)]
    public void TaxOfficeCode_InPeselField_IsNotPesel(bool canPesel)
    {
        var data = LegacyFixture.Company().Add("DK", ("DST_KLI", "0008"), ("NAZWA", "Naczelnik US dla VAT"), ("PESEL", "1234"), ("KK", "PL"))
            .Add("DK", ("DST_KLI", "0009"), ("NAZWA", "Naczelnik US właściciela"), ("PESEL", "1234"), ("KK", "PL"), ("TEL", "nieznany"))
            .Add("DK", ("DST_KLI", "0010"), ("NAZWA", "Inny"), ("PESEL", "4321"), ("KK", "PL"));
        var sources = Read(data, canPesel);
        var offices = sources.Where(x => x.Key is "0008" or "0009").ToArray();
        Assert.All(offices, x => Assert.Equal((null, "Kontakt"), (x.Pesel, x.Contact!.Name)));
        Assert.Equal("Kod urzędu skarbowego: 1234 (Fikcyjny Urząd Skarbowy)", offices[0].Contact!.Notes);
        Assert.Contains("Telefon: nieznany", offices[1].Contact!.Notes, StringComparison.Ordinal);
        Assert.All(offices, x => Assert.Empty(x.Warnings));
        Assert.All(offices, x => Assert.Contains(x.Remarks, r => r.Contains("kod urzędu skarbowego 1234", StringComparison.Ordinal)));
        Assert.Equal(canPesel ? "4321" : null, sources.Single(x => x.Key == "0010").Pesel); // kodu nie ma w słowniku — program nie zgaduje
        Assert.All(LegacyContractorPlanner.Plan(offices, [], [], new Dictionary<string, LegacyContractorChoice>()), x => Assert.Equal((LegacyContractorStates.Ready, LegacyContractorActions.Create), (x.State, x.Choice!.Action)));
    }

    [Fact]
    public void Pesel_IsSkippedWithoutPermission()
    {
        var data = LegacyFixture.Company().Add("DK", ("DST_KLI", "0009"), ("NAZWA", "Osoba"), ("PESEL", "00000000000"), ("KK", "PL"));
        Assert.Equal("00000000000", Read(data).Single(x => x.Key == "0009").Pesel);
        var hidden = Read(data, false).Single(x => x.Key == "0009");
        Assert.Null(hidden.Pesel);
        Assert.DoesNotContain("00000000000", Assert.Single(hidden.Remarks), StringComparison.Ordinal);
    }

    [Fact]
    public void Plan_CreatesLinksAndTakesShortNameAsCode()
    {
        var plan = Plan(LegacyFixture.Company(), [new(7, null, "Inna nazwa", null, "PL2222222222", null)]);
        Assert.Equal(["Own", "Create", "Link"], plan.Select(x => x.Choice!.Action));
        Assert.Equal([null, "ŁÓDŹ", "DOSTAWCA"], plan.Select(x => x.Choice!.Code));
        Assert.All(plan, x => Assert.Equal(LegacyContractorStates.Ready, x.State));
        // Kod nadany w Vatowcu zostaje.
        Assert.Null(Plan(LegacyFixture.Company(), [new(7, "MÓJ", "Inna nazwa", "222-222-22-22", null, null)])[2].Choice!.Code);
    }

    [Fact]
    public void Plan_RepeatedOrTakenCode_WaitsForDecision()
    {
        var data = With(("0010", "Pierwszy", "KOD", "3333333333"), ("0011", "Drugi", "kod", "4444444444"));
        var plan = Plan(data)[3..];
        Assert.All(plan, x => Assert.Equal((LegacyContractorStates.Decision, (LegacyContractorChoice?)null), (x.State, x.Choice)));
        Assert.Equal(["KOD", null], plan.Select(x => x.Proposal!.Code));
        // Zatwierdzona decyzja o jednym z nich rozstrzyga tylko o nim; kod zajęty w Vatowcu wraca do użytkownika mimo decyzji.
        plan = Plan(data, decisions: [("0011", new("Create", Code: "KOD"))])[3..];
        Assert.Equal([LegacyContractorStates.Decision, LegacyContractorStates.Ready], plan.Select(x => x.State));
        Assert.Null(plan[0].Proposal!.Code);
        plan = Plan(data, [new(7, "KOD", "Trzeci", null, null, null)], decisions: [("0011", new("Create", Code: "KOD"))])[3..];
        Assert.All(plan, x => Assert.Contains("zajęty", x.Remark, StringComparison.Ordinal));
        Assert.All(Plan(data, decisions: [("0010", new("Create", Code: "KOD")), ("0011", new("Create"))]), x => Assert.Equal(LegacyContractorStates.Ready, x.State));
    }

    [Fact]
    public void Plan_SameNumber_MergesOnlyTheSameName()
    {
        var same = Plan(With(("0010", "Firma Ą", "A", "3333333333"), ("0011", "firma ą", "B", "3333333333")))[3..];
        Assert.Equal((LegacyContractorStates.Ready, "0010"), (same[1].State, same[1].Choice!.SameAsKey));
        var data = With(("0010", "Szkoła", "A", "3333333333"), ("0011", "Gmina", "B", "3333333333"));
        var other = Plan(data)[3..];
        Assert.Equal((LegacyContractorStates.Ready, LegacyContractorStates.Decision, "0010"), (other[0].State, other[1].State, other[1].Proposal!.SameAsKey));
        Assert.Equal("B", Plan(data, decisions: [("0011", new("Create", Code: "B"))])[4].Choice!.Code);
        // Po przeniesieniu pierwszego drugi nadal czeka na decyzję — nie łączy się sam.
        var moved = Plan(data, [new(7, "A", "Szkoła", "3333333333", null, null)], [new("0010", 7, Convert.ToHexString(other[0].Source.Hash))])[3..];
        Assert.Equal((LegacyContractorStates.Moved, LegacyContractorStates.Decision, 7), (moved[0].State, moved[1].State, moved[1].Proposal!.ContractorId));
    }

    [Fact]
    public void Plan_SameAs_WaitsForTheOther_AndOutdatedDecisionReturns()
    {
        var data = With(("0010", "Firma", "KOD", "3333333333"), ("0011", "Firma", "X", "3333333333"), ("0012", "Inna", "KOD", "4444444444"));
        var plan = Plan(data)[3..];
        Assert.Equal([LegacyContractorStates.Decision, LegacyContractorStates.Waiting, LegacyContractorStates.Decision], plan.Select(x => x.State));
        Assert.Contains("0010", plan[1].Remark, StringComparison.Ordinal);
        var outdated = Plan(data, decisions: [("0011", new("Link", 99))])[4];
        Assert.Contains("nieaktualna", outdated.Remark, StringComparison.Ordinal);
    }

    [Fact]
    public void Plan_NoNumberOrManyMatches_NeverGuesses()
    {
        var data = With(("0010", "Osoba fikcyjna", "", ""), ("0011", "Wielokrotna", "", "3333333333"));
        var plan = Plan(data, [new(7, null, "OSOBA FIKCYJNA", null, null, null), new(8, null, "A", "3333333333", null, null), new(9, null, "B", "3333333333", null, null)])[3..];
        Assert.Equal((LegacyContractorStates.Decision, 7), (plan[0].State, plan[0].Proposal!.ContractorId));
        Assert.Equal((LegacyContractorStates.Decision, (LegacyContractorChoice?)null), (plan[1].State, plan[1].Proposal));
        Assert.Equal([null, 8, 9], plan[1].Options[..^1].Select(x => x.ContractorId)); // ostatnie jest „Nie przenoś”
    }

    [Fact]
    public void Plan_UnknownCountryWaits_AndChangedSourceIsReported()
    {
        var data = LegacyFixture.Company().Add("DK", ("DST_KLI", "0009"), ("NAZWA", "Zagraniczna"), ("KRAJ", "NORWEGIA"));
        Assert.Equal(LegacyContractorStates.Waiting, Plan(data)[3].State);
        var changed = Plan(LegacyFixture.Company(), [new(7, null, "Żółta Łódź", "1111111111", null, null)], [new("0001", 7, "00")])[1];
        Assert.Equal((LegacyContractorStates.Changed, 7), (changed.State, changed.MovedTo));
    }
}
