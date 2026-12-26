using Vatowiec.Core.Application;
using Vatowiec.Core.Infrastructure;
using Vatowiec.Desktop.Services;
using Vatowiec.SharedContracts;

namespace Vatowiec.Tests;

// ADR-100: dni wolne, terminy firmy z jej ustawień i danych, plik ICS. Dane fikcyjne.
public sealed class TaxCalendarTests
{
    private static readonly DateOnly Today = new(2026, 11, 10);
    private static readonly TaxCalendarOwner Owner = new(5, "Jan Fikcyjny", []);

    private static TaxCalendarSource Source(string form = IncomeTaxForms.Scale, string? mode = AdvancePaymentModes.Monthly, string? jpk = JpkVatForms.Monthly, string vat = VatStatuses.Active) =>
        new(Today, [new(202601, form, mode, vat)], jpk, [Owner], [], [], [], [], [], []);

    private static TaxDeadline[] Year(TaxCalendarSource source, int year = 2026) => TaxCalendar.Build(source, TaxRuleBook.BuiltIn, new(year, 1, 1), new(year, 12, 31)).Deadlines;

    private static TaxDeadline One(TaxDeadline[] items, string kind, int period) => Assert.Single(items, x => x.Kind == kind && x.Period == period);

    [Theory]
    [InlineData("2024-04-01", true)] // Poniedziałek Wielkanocny
    [InlineData("2026-04-06", true)]
    [InlineData("2026-06-04", true)] // Boże Ciało
    [InlineData("2027-05-27", true)]
    [InlineData("2024-12-24", false)] // Wigilia jest wolna dopiero od 2025 r.
    [InlineData("2025-12-24", true)]
    [InlineData("2010-01-06", false)] // Trzech Króli od 2011 r.
    [InlineData("2011-01-06", true)]
    [InlineData("2026-11-11", true)]
    [InlineData("2026-11-12", false)]
    public void Holidays_FollowTheActAndEaster(string date, bool holiday) => Assert.Equal(holiday, PolishHolidays.IsHoliday(DateOnly.Parse(date)));

    [Theory]
    [InlineData("2026-12-25", "2026-12-28")] // piątek, święto; potem sobota i niedziela
    [InlineData("2027-04-30", "2027-04-30")]
    [InlineData("2022-04-30", "2022-05-02")]
    [InlineData("2026-11-10", "2026-11-10")]
    public void NextWorkingDay_SkipsWeekendsAndHolidays(string date, string expected) => Assert.Equal(DateOnly.Parse(expected), PolishHolidays.NextWorkingDay(DateOnly.Parse(date)));

    [Fact]
    public void ScaleFirmWithMonthlyVat_HasAllDeadlinesOfMonth()
    {
        var items = Year(Source());
        Assert.Equal((new DateOnly(2026, 11, 20), TaxDeadlineStates.Open), (One(items, TaxDeadlineKinds.Social, 202610).Date, One(items, TaxDeadlineKinds.Social, 202610).State));
        var advance = One(items, TaxDeadlineKinds.IncomeTax, 202610);
        Assert.Equal((new DateOnly(2026, 11, 20), (int?)5, "Jan Fikcyjny", (decimal?)null), (advance.Date, advance.ContactId, advance.Person, advance.Amount));
        Assert.Equal((new DateOnly(2026, 11, 25), TaxDeadlineStates.Open), (One(items, TaxDeadlineKinds.JpkVat, 202610).Date, One(items, TaxDeadlineKinds.VatPayment, 202610).State));
        // 25 grudnia 2026 — święto w piątek, więc poniedziałek 28 grudnia; ustawowy dzień zostaje.
        var november = One(items, TaxDeadlineKinds.JpkVat, 202611);
        Assert.Equal((new DateOnly(2026, 12, 28), new DateOnly(2026, 12, 25)), (november.Date, november.StatutoryDate));
        Assert.Equal(TaxDeadlineStates.Overdue, One(items, TaxDeadlineKinds.JpkVat, 202609).State);
        // Spis z natury jest na 31 grudnia, nawet gdy to dzień wolny; przed pierwszym ustawieniem firmy terminów nie ma.
        Assert.Equal(new DateOnly(2026, 12, 31), One(items, TaxDeadlineKinds.Inventory, 202612).Date);
        Assert.DoesNotContain(items, x => x.Period < 202601);
        Assert.DoesNotContain(items, x => x.Kind is TaxDeadlineKinds.EuSummary or TaxDeadlineKinds.LumpSum);
        Assert.Equal([.. items.Select(x => x.Date).Order()], items.Select(x => x.Date));

        var next = Year(Source(), 2027);
        Assert.Equal(new DateOnly(2027, 4, 30), One(next, TaxDeadlineKinds.ReturnScale, 202612).Date);
        Assert.Equal(new DateOnly(2027, 4, 30), One(next, TaxDeadlineKinds.JpkKpir, 202612).Date);
        Assert.Equal(new DateOnly(2027, 5, 20), One(next, TaxDeadlineKinds.SocialAnnual, 202612).Date);
        Assert.DoesNotContain(next, x => x.Kind == TaxDeadlineKinds.JpkAssets); // JPK_ST składa się co roku dopiero za 2029 r.
        Assert.Single(Year(Source(), 2030), x => x.Kind == TaxDeadlineKinds.JpkAssets);
    }

    [Fact]
    public void QuarterlyFirm_SettlesVatAndTaxOnlyAfterQuarter()
    {
        var items = Year(Source(IncomeTaxForms.LumpSum, AdvancePaymentModes.Quarterly, JpkVatForms.Quarterly));
        Assert.Equal([202603, 202606, 202609], items.Where(x => x.Kind == TaxDeadlineKinds.LumpSum).Select(x => x.Period));
        Assert.Equal("3. kwartał 2026", One(items, TaxDeadlineKinds.LumpSum, 202609).PeriodName);
        Assert.Equal([202603, 202606, 202609], items.Where(x => x.Kind == TaxDeadlineKinds.VatPayment).Select(x => x.Period));
        Assert.Equal(11, items.Count(x => x.Kind == TaxDeadlineKinds.JpkVat)); // ewidencja co miesiąc
        Assert.Contains("sama ewidencja", One(items, TaxDeadlineKinds.JpkVat, 202608).Title);
        // Za 2026 r. plik roczny składają tylko firmy z JPK_V7M, za 2027 r. — wszystkie.
        Assert.DoesNotContain(Year(Source(IncomeTaxForms.LumpSum, AdvancePaymentModes.Quarterly, JpkVatForms.Quarterly), 2027), x => x.Kind == TaxDeadlineKinds.JpkRevenue);
        var later = Year(Source(IncomeTaxForms.LumpSum, AdvancePaymentModes.Quarterly, JpkVatForms.Quarterly), 2028);
        One(later, TaxDeadlineKinds.JpkRevenue, 202712); One(later, TaxDeadlineKinds.ReturnLumpSum, 202712);
        // Sposób wpłat ryczałtu wybrany przez właściciela na rok jest ważniejszy od ustawienia firmy.
        var monthly = Source(IncomeTaxForms.LumpSum, AdvancePaymentModes.Quarterly) with { Owners = [Owner with { LumpSumModes = new Dictionary<int, string?> { [2026] = AdvancePaymentModes.Monthly } }] };
        Assert.Equal(11, Year(monthly).Count(x => x.Kind == TaxDeadlineKinds.LumpSum));
    }

    [Fact]
    public void States_ComeFromProgramData_AndMarks()
    {
        var source = Source() with
        {
            Advances = [new(5, 202608, false, 900, 0, false, null), new(5, 202609, false, 700, 200, false, null), new(5, 202610, false, 0, 0, false, null), new(5, 202611, false, 300, 0, false, null),
                new(5, 202607, false, 500, 500, false, null), new(5, 202606, false, null, 0, false, "Brak remanentu.")],
            Files = [new(JpkV7Forms.Monthly, 202608, true, 0), new(JpkV7Forms.Monthly, 202609, true, 450, true), new(JpkV7Forms.Monthly, 202610, false, 120)],
            EuMonths = [202609],
            Contributions = [new(202609, null, 1800), new(202609, null, 500)],
            Inventories = [new(2027, 1, 1)],
            Marks = [new(TaxDeadlineKinds.VatPayment, 202609, null, "Tester"), new(TaxDeadlineKinds.JpkVat, 202608, null, "Tester")]
        };
        var items = Year(source);
        var open = One(items, TaxDeadlineKinds.IncomeTax, 202608);
        Assert.Equal((TaxDeadlineStates.Overdue, 900m), (open.State, open.Amount));
        Assert.Equal((500m, true), (One(items, TaxDeadlineKinds.IncomeTax, 202609).Amount, One(items, TaxDeadlineKinds.IncomeTax, 202609).Note!.Contains("reszta")));
        Assert.Equal((TaxDeadlineStates.Done, 0m), (One(items, TaxDeadlineKinds.IncomeTax, 202610).State, One(items, TaxDeadlineKinds.IncomeTax, 202610).Amount));
        Assert.Equal(TaxDeadlineStates.Done, One(items, TaxDeadlineKinds.IncomeTax, 202607).State);
        Assert.Null(One(items, TaxDeadlineKinds.IncomeTax, 202611).Amount); // miesiąc jeszcze trwa
        Assert.Contains("Brak remanentu", One(items, TaxDeadlineKinds.IncomeTax, 202606).Note);

        Assert.Equal(TaxDeadlineStates.Done, One(items, TaxDeadlineKinds.JpkVat, 202608).State); // dane programu przed oznaczeniem
        Assert.Equal(TaxDeadlineStates.Done, One(items, TaxDeadlineKinds.VatPayment, 202608).State); // z deklaracji nie wynika wpłata
        Assert.Equal(TaxDeadlineStates.Correction, One(items, TaxDeadlineKinds.JpkVat, 202609).State);
        Assert.Equal((TaxDeadlineStates.Marked, 450m, "Tester"), (One(items, TaxDeadlineKinds.VatPayment, 202609).State, One(items, TaxDeadlineKinds.VatPayment, 202609).Amount, One(items, TaxDeadlineKinds.VatPayment, 202609).MarkedBy));
        Assert.Contains("nie ma informacji o wysłaniu", One(items, TaxDeadlineKinds.JpkVat, 202610).Note);
        Assert.Equal((TaxDeadlineStates.Done, 2300m), (One(items, TaxDeadlineKinds.Social, 202609).State, One(items, TaxDeadlineKinds.Social, 202609).Amount));
        Assert.Equal(TaxDeadlineStates.Done, One(items, TaxDeadlineKinds.Inventory, 202612).State);
        Assert.Equal(new DateOnly(2026, 10, 26), One(items, TaxDeadlineKinds.EuSummary, 202609).Date); // 25 października 2026 — niedziela
    }

    // ADR-103: zeznanie wspólnika rozpoznaje NIP; po wysłaniu zostaje wpłata, o której program nie wie.
    [Fact]
    public void FiledReturn_IsMatchedByTaxId_AndLeavesPayment()
    {
        TaxCalendarOwner Known(int id, string taxId) => Owner with { ContactId = id, Terms = [new(202601, 1, 2, null, null)], Payer = new(taxId, "x", null) };
        TaxDeadline Of(int contact, params TaxCalendarFile[] files) => Assert.Single(Year(Source() with { Owners = [Known(5, "1111111111"), Known(6, "1234563218")], Files = files }, 2027),
            x => x.Kind == TaxDeadlineKinds.ReturnScale && x.Period == 202612 && x.ContactId == contact);
        TaxCalendarFile File(bool sent, decimal? due) => new(TaxReturnForms.Scale, 202612, sent, due, TaxId: "1111111111");
        Assert.Equal((TaxDeadlineStates.Open, 500m), (Of(5, File(true, 500)).State, Of(5, File(true, 500)).Amount));
        Assert.Contains("Zostaje wpłata", Of(5, File(true, 500)).Note);
        Assert.Equal(TaxDeadlineStates.Done, Of(5, File(true, null)).State);
        Assert.Contains("nie ma informacji o wysłaniu", Of(5, File(false, null)).Note);
        Assert.Equal((TaxDeadlineStates.Open, (decimal?)null), (Of(6, File(true, null)).State, Of(6, File(true, null)).Amount));
    }

    [Fact]
    public void TwoOwners_HaveOwnDeadlinesAndForms_AndContributionsOfBoth()
    {
        var other = new TaxCalendarOwner(6, "Anna Fikcyjna", [new(202601, 1, 2, IncomeTaxForms.Linear, AdvancePaymentModes.Quarterly)]);
        var source = Source() with { Owners = [Owner with { Terms = [new(202601, 1, 2, null, null)] }, other], Contributions = [new(202610, 5, 1000)] };
        var items = Year(source);
        Assert.Equal([202601, 202602, 202603], items.Where(x => x.Kind == TaxDeadlineKinds.IncomeTax && x.ContactId == 5).Select(x => x.Period).Take(3));
        Assert.Equal([202603, 202606, 202609], items.Where(x => x.Kind == TaxDeadlineKinds.IncomeTax && x.ContactId == 6).Select(x => x.Period));
        Assert.Equal((TaxDeadlineStates.Open, true), (One(items, TaxDeadlineKinds.Social, 202610).State, One(items, TaxDeadlineKinds.Social, 202610).Note!.Contains("1 z 2")));
        var next = Year(source, 2027);
        Assert.Equal(5, One(next, TaxDeadlineKinds.ReturnScale, 202612).ContactId); Assert.Equal(6, One(next, TaxDeadlineKinds.ReturnLinear, 202612).ContactId);
        Assert.Equal(items.Length, items.Select(x => x.Key).Distinct().Count());
    }

    // Dwa wzorce sprawdzone w generatorze Ministerstwa Finansów (z testów eLiczydła) — NIP wymyślone.
    [Theory]
    [InlineData("1111111111", "74101000712222111111111100")]
    [InlineData("213-456-78-90", "77101000712222213456789000")]
    [InlineData("2134567891", null)] // zła cyfra kontrolna
    [InlineData("PL 111 111 11 11", "74101000712222111111111100")]
    [InlineData("", null)]
    [InlineData(null, null)]
    public void Account_FollowsMinistryFormula(string? taxId, string? expected) =>
        Assert.Equal(expected, TaxPayments.Account(PolishNip.Digits(taxId), new IbanNetBankAccountValidator()));

    [Fact]
    public void Owner_UsesCompanyTaxIdOnlyWhenFirmIsOnePerson()
    {
        var accounts = new IbanNetBankAccountValidator();
        Assert.Equal("1111111111", TaxPayments.Owner(null, "111-111-11-11", true, 1, null, accounts).TaxId);
        Assert.Equal("1111111111", TaxPayments.Owner("1111111111", "1234563218", false, 2, null, accounts).TaxId);
        foreach (var missing in new[] { TaxPayments.Owner(null, "1111111111", false, 1, null, accounts), TaxPayments.Owner(null, "1111111111", true, 2, null, accounts) })
            Assert.Equal((null, true), (missing.Account, missing.Problem!.Contains("kontakcie „Właściciel”")));
        Assert.Contains("karcie Twojej firmy", TaxPayments.Owner(null, null, true, 1, null, accounts).Problem);
    }

    [Fact]
    public void Payments_HaveSymbolAndPeriodOfDeadline()
    {
        var payer = new TaxPayer("1111111111", "74101000712222111111111100", "Urząd");
        TaxCalendarSource With(TaxCalendarSource x) => x with { Company = payer, Owners = [Owner with { Payer = payer }] };
        string? Title(TaxCalendarSource source, string kind, int period, int year = 2026) => One(Year(With(source), year), kind, period).Payment?.Title;
        Assert.Equal("PIT 26M10 / NIP 1111111111", Title(Source(), TaxDeadlineKinds.IncomeTax, 202610));
        Assert.Equal("PPL 26K03 / NIP 1111111111", Title(Source(IncomeTaxForms.Linear, AdvancePaymentModes.Quarterly), TaxDeadlineKinds.IncomeTax, 202609));
        Assert.Equal("PPE 26M10 / NIP 1111111111", Title(Source(IncomeTaxForms.LumpSum), TaxDeadlineKinds.LumpSum, 202610));
        Assert.Equal("JPK-V7M 26M10 / NIP 1111111111", Title(Source(), TaxDeadlineKinds.VatPayment, 202610));
        Assert.Equal("JPK-V7K 26K03 / NIP 1111111111", Title(Source(jpk: JpkVatForms.Quarterly), TaxDeadlineKinds.VatPayment, 202609));
        Assert.Equal("PIT-36 26R / NIP 1111111111", Title(Source(), TaxDeadlineKinds.ReturnScale, 202612, 2027));
        Assert.Equal("PIT-28 26R / NIP 1111111111", Title(Source(IncomeTaxForms.LumpSum), TaxDeadlineKinds.ReturnLumpSum, 202612, 2027));
        Assert.Null(Title(Source(), TaxDeadlineKinds.Social, 202610)); // ZUS ma własne rachunki
        Assert.Null(One(Year(With(Source())), TaxDeadlineKinds.IncomeTax, 202610).Payment!.Note);
        Assert.Contains("PESEL", One(Year(With(Source(vat: VatStatuses.Exempt, jpk: null))), TaxDeadlineKinds.IncomeTax, 202610).Payment!.Note);
        // Bez wpłaty nie ma przelewu.
        Assert.Null(One(Year(With(Source()) with { Files = [new(JpkV7Forms.Monthly, 202610, true, 0)] }), TaxDeadlineKinds.VatPayment, 202610).Payment);
        Assert.Null(One(Year(With(Source()) with { Advances = [new(5, 202610, false, 300, 300, false, null)] }), TaxDeadlineKinds.IncomeTax, 202610).Payment);
    }

    [Fact]
    public void MissingSettings_AreNamed_NotGuessed()
    {
        static (TaxDeadline[], string[]) Build(TaxCalendarSource x) => TaxCalendar.Build(x, TaxRuleBook.BuiltIn, new(2026, 1, 1), new(2026, 12, 31));
        var (none, remarks) = Build(Source() with { Settings = [] });
        Assert.Empty(none);
        Assert.Contains("formy opodatkowania", Assert.Single(remarks));
        var (items, missing) = Build(Source(mode: null, jpk: null));
        Assert.DoesNotContain(items, x => x.Kind is TaxDeadlineKinds.JpkVat or TaxDeadlineKinds.IncomeTax);
        Assert.Equal(2, missing.Length);
        var (exempt, exemptRemarks) = Build(Source(jpk: null, vat: VatStatuses.Exempt));
        Assert.DoesNotContain(exempt, x => x.Kind is TaxDeadlineKinds.JpkVat or TaxDeadlineKinds.VatPayment);
        Assert.Empty(exemptRemarks);
        var (company, note) = Build(Source(IncomeTaxForms.Accounts, null));
        Assert.All(company, x => Assert.Contains(x.Kind, new[] { TaxDeadlineKinds.JpkVat, TaxDeadlineKinds.VatPayment }));
        Assert.Contains("CIT", Assert.Single(note));
    }

    [Fact]
    public void Ics_IsValidForCalendars()
    {
        var text = IcsCalendar.Build("Terminy — Żółw, sp. z o.o.", [new("a-1@vatowiec", new(2026, 12, 31), "Zaliczka na podatek dochodowy (skala) — październik 2026 (Żółta Łódź; próba)", "Kwota: 1 234,56 zł\nUwaga")],
            new(2026, 11, 10, 12, 0, 0, TimeSpan.FromHours(1)));
        Assert.StartsWith("BEGIN:VCALENDAR\r\nVERSION:2.0\r\n", text); Assert.EndsWith("END:VCALENDAR\r\n", text);
        Assert.All(text.Split("\r\n"), x => { Assert.DoesNotContain('\n', x); Assert.True(System.Text.Encoding.UTF8.GetByteCount(x) <= 75, x); });
        var unfolded = text.Replace("\r\n ", "");
        Assert.Contains("DTSTART;VALUE=DATE:20261231\r\nDTEND;VALUE=DATE:20270101\r\n", unfolded);
        Assert.Contains("DTSTAMP:20261110T110000Z", unfolded);
        Assert.Contains("SUMMARY:Zaliczka na podatek dochodowy (skala) — październik 2026 (Żółta Łódź\\; próba)\r\n", unfolded);
        Assert.Contains("DESCRIPTION:Kwota: 1 234\\,56 zł\\nUwaga\r\n", unfolded);
        Assert.Contains("X-WR-CALNAME:Terminy — Żółw\\, sp. z o.o.", unfolded);
    }
}
