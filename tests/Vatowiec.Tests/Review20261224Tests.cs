using System.Text;
using Microsoft.Extensions.Options;
using Vatowiec.Core.Application;
using Vatowiec.Core.Application.Legacy;
using Vatowiec.Core.Domain;
using Vatowiec.Core.Infrastructure.Integrations;
using Vatowiec.Desktop.Services;
using Vatowiec.Desktop.ViewModels;
using Vatowiec.SharedContracts;

namespace Vatowiec.Tests;

// Przegląd 2026-12-24 (docs/przeglad-kodu-2026-12-24.md): przykłady z ustaleń A–F bez bazy. Dane fikcyjne.
public sealed class Review20261224Tests
{
    private static readonly Dictionary<int, KpirCategory> Categories = new()
    {
        [1] = new(1, "KPIR-SPRZEDAZ", "Sprzedaż", IncomeTaxRules.SalesRevenue, false),
        [2] = new(2, "KPIR-WYDATKI", "Pozostałe wydatki", IncomeTaxRules.OtherExpenses, false),
        [5] = new(5, "NKUP", "Nie jest kosztem", null, false),
    };
    private static readonly KpirContext Ledger = new(Categories, _ => VatStatuses.Active, _ => IncomeTaxForms.Scale);

    private static KpirSource Document(string direction, decimal? deducted, string? kind, params (decimal Net, decimal Vat, int Category)[] lines) =>
        new(1, direction, false, "F 1/2026", null, new(2026, 12, 4), new(2026, 12, 4), new(2026, 12, 4), "PLN", null,
            [.. lines.Select((x, i) => new KpirSourceLine("Pozycja " + (i + 1), x.Net, x.Vat, x.Net + x.Vat, x.Category, false))],
            new("PL", "1111111111", null, "Fikcyjna Sp. z o.o.", null), deducted, kind);

    [Fact]
    public void A2_DeductedVatOfSkippedLineDoesNotLowerCost()
    {
        var x = KpirEntryCalculator.Propose(Document(DocumentDirection.Purchase, 253m, null, (100, 23, 2), (1000, 230, 5)), Ledger);
        Assert.Empty(x.Blocking);
        Assert.Equal(100m, x.Entries.Single().OtherExpenses);

        // Odliczenie tylko części VAT: nie wiadomo, której pozycji dotyczy — rozstrzyga użytkownik.
        Assert.Contains(KpirEntryCalculator.Propose(Document(DocumentDirection.Purchase, 23m, null, (100, 23, 2), (1000, 230, 5)), Ledger).Blocking, y => y.Contains("tylko w części"));
    }

    [Theory]
    [InlineData("ZAL", false)]
    [InlineData("KOR_ZAL", false)]
    [InlineData("VAT", true)]
    public void A3_AdvanceAndReceiptInvoicesWaitForUser(string kind, bool toReceipt)
    {
        var x = KpirEntryCalculator.Propose(Document(DocumentDirection.Sale, null, kind, (1000, 230, 1)) with { IsInvoiceToReceipt = toReceipt }, Ledger);
        Assert.NotEmpty(x.Blocking);
    }

    [Fact]
    public void A4_SettlingInvoiceDoesNotAddAdvanceVatToCost()
    {
        // Pozycje mają pełną wartość, stopka i odliczenie — resztę po zaliczce. Cały VAT stopki odliczony: koszt to netto pozycji.
        var source = Document(DocumentDirection.Purchase, 460m, "ROZ", (3000, 690, 2)) with { SummaryVat = 460m };
        var x = KpirEntryCalculator.Propose(source, Ledger);
        Assert.Empty(x.Blocking);
        Assert.Equal(3000m, x.Entries.Single().OtherExpenses);

        // Odliczenie częściowe: z faktury nie wynika VAT zaliczki, więc kwotę wpisuje użytkownik.
        Assert.Contains(KpirEntryCalculator.Propose(source with { DeductedVat = 230m }, Ledger).Blocking, y => y.Contains("różni się od VAT stopki"));
    }

    [Fact]
    public void B2_LedgerOfLumpSumMonthsIsReported()
    {
        var source = new IncomeTaxSource(2026, 202604, 1, [new(1, "Jan Fikcyjny", [])],
            [new(202601, IncomeTaxForms.LumpSum, AdvancePaymentModes.Monthly), new(202604, IncomeTaxForms.Scale, AdvancePaymentModes.Monthly)],
            [new(202601, 10_000, 0)], [], [], [], 0, [], [], false);
        var (problem, input) = IncomeTaxSetup.Build(TaxRuleBook.BuiltIn, source);
        Assert.Null(problem);
        Assert.Contains(input!.Problems!, x => x.Text.Contains("01.2026", StringComparison.Ordinal));
    }

    // G3 (decyzja właściciela): spis z pozycją bez ceny ostrzega, a zaliczka liczy się dalej.
    [Fact]
    public void G3_UnpricedInventoryOnlyWarns()
    {
        var draft = new KpirInventoryDraft(new(2026, 1, 1), KpirInventoryReasons.YearStart,
            Items: [new(Name: "Towar", Quantity: 2, UnitPrice: 10), new(Name: "Bez ceny", Quantity: 5), new(Name: "Cudzy", Quantity: 1, IsForeign: true)]);
        Assert.Equal((1, 20m), (draft.Unpriced, draft.Total));
        var source = new IncomeTaxSource(2026, 202604, 1, [new(1, "Jan Fikcyjny", [])], [new(202601, IncomeTaxForms.Scale, AdvancePaymentModes.Monthly)],
            [new(202601, 10_000, 0)], [], [], [], 0, [new(1, draft.Date!.Value, draft.Reason!, null, 3, draft.ItemsValue, 0, draft.Total, null, "", draft.Unpriced)], [], false);
        var (problem, input) = IncomeTaxSetup.Build(TaxRuleBook.BuiltIn, source);
        Assert.Null(problem);
        Assert.Contains(input!.Problems!, x => !x.Blocking && x.Text.Contains("bez ceny albo ilości: 1", StringComparison.Ordinal));
        Assert.DoesNotContain(input.Problems!, x => x.Blocking);
    }

    [Fact]
    public void B3_CorrectionInsideQuarterKeepsInstallment()
    {
        // 12 000 zł, 20% rocznie = 200 zł miesięcznie; rata kwartalna 600 zł.
        AssetTerms[] terms = [new(202512, DepreciationMethods.Linear, 20, Frequency: DepreciationFrequencies.Quarterly)];
        AssetPlan Plan(params DepreciationBooked[] booked) => DepreciationCalculator.Calculate(new(202512, 12_000, terms, null, null, booked, null, null, 0));
        decimal March(AssetPlan plan) => plan.Rows.Single(x => x.Period == 202603 && x.Kind == AssetWriteOffKinds.Regular).Amount;
        Assert.Equal(600m, March(Plan()));
        Assert.Equal(600m, March(Plan(new DepreciationBooked(202602, AssetWriteOffKinds.Correction, 10, 10))));
    }

    [Fact]
    public void B4_LastInstallmentIsNotRejectedByRounding()
    {
        static VatAdjustmentEntry Row(int id, string kind, int? related, decimal net, decimal vat) =>
            new(id, "Sale", kind, 1, 202606, related, [new("K_19", net), new("K_20", vat)], false);
        var doc = new VatEntrySource(1, DocumentDirection.Sale, new(2026, 6, 1), new(2026, 6, 1), null, null, "PLN", null, null, null, null, [],
            [new(1, 1, 1000, 230, null)], new HashSet<string>());
        var rows = new List<VatAdjustmentEntry> { Row(1, "Regular", null, 1000, 230) };
        VatEntryCalculation Propose(string kind, decimal amount) => VatBadDebtCalculator.Propose(doc, rows,
            new(kind, null, new(2026, 7, 1), kind == "BadDebtPaid" ? new(2026, 12, 3) : null, amount, null), [new(2026, 7, 1)], new(2026, 12, 24));
        void Save(int id, VatEntryCalculation x, int? related)
        {
            Assert.Empty(x.Blocking);
            rows.Add(new(id, "Sale", x.Entries[0].EventKind!, 1, 202612, related, x.Entries[0].Amounts, false));
        }
        Save(2, Propose("BadDebt", 100m), null);
        Save(3, Propose("BadDebtPaid", 33.33m), 2);
        Save(4, Propose("BadDebtPaid", 33.33m), 2);
        Save(5, Propose("BadDebtPaid", 33.34m), 2);
        foreach (var field in new[] { "K_19", "K_20" }) Assert.Equal(0m, rows.Skip(1).SelectMany(x => x.Amounts).Where(x => x.Field == field).Sum(x => x.Amount));
    }

    [Fact]
    public void B5_FirstInvoicesOfTwoMonthsStaySeparate()
    {
        static JpkV7Entry Entry(int id, int month) => new(id, id, VatRegisterKind.Sale, 202600 + month, VatEntryEventKind.Regular, new(2026, month, 5), new(2026, month, 5), null,
            "PL", "1111111111", null, "Kontrahent", $"F {month}/2026", null, null, "BFK", [], new Dictionary<string, decimal> { ["K_19"] = 100 }, null, null);
        var x = JpkV7Rows.Build([Entry(1, 1), Entry(2, 2)], true);
        Assert.Equal(["F 1/2026", "F 2/2026"], x.Rows.Select(r => r.DocumentNumber));
        Assert.Equal([1, 2], x.Rows.Select(r => r.Lp));
    }

    [Fact]
    public void C3_OnlyOneOldCardGivesCodeToTheSameContractor()
    {
        var data = LegacyFixture.Company();
        foreach (var (key, code) in new[] { ("0011", "ALFA"), ("0012", "BETA") })
            data.Add("DK", ("DST_KLI", key), ("NAZWA", "Wspólna nazwa"), ("NAZWA_SKR", code), ("NIPBK", "5555555555"), ("KK", "PL"));
        var sources = LegacyContractors.Read(LegacyPackage.Read(data.Zip()), new Dictionary<string, string>(), (_, v, _) => (LegacyContractors.Compact(v), null), _ => true, true,
            new Dictionary<string, string>());
        var plans = LegacyContractorPlanner.Plan(sources, [new(0, null, "Firma własna", "1234563218", null, null), new(7, null, "Wspólna nazwa", "5555555555", null, null)], [],
            new Dictionary<string, LegacyContractorChoice>());
        // Tak samo jak LegacyContractorService.Move: kod dla kontrahenta o danym Id.
        var ready = plans.Where(x => x.State == LegacyContractorStates.Ready && x.Choice is { Action: LegacyContractorActions.Link, Code: not null }).ToArray();
        Assert.True(ready.Select(x => x.Choice!.ContractorId).Distinct().Count() == ready.Length, string.Join("; ", ready.Select(x => x.Choice)));
    }

    [Theory]
    [InlineData(812.34, 186.85, "23")]
    [InlineData(812.34, 186.84, "23")]
    [InlineData(1000, 225, null)]
    [InlineData(0.02, 0, null)]
    public void C4_OneGroszDoesNotHideRate(double net, double vat, string? rate) => Assert.Equal(rate, JpkVatMapping.SaleSummary(new(VatRegisterKind.Sale, 1, null, null,
        null, "F 1", null, null, null, null, null, [], new Dictionary<string, decimal> { ["K_19"] = (decimal)net, ["K_20"] = (decimal)vat }, null, null)).Single().RateCode);

    [Fact]
    public async Task E3_PeriodChangedDuringReadIsReadAgain()
    {
        var api = new SlowLedger();
        var busy = false;
        // Jak MainViewModel.Run: żądanie w trakcie innego jest pomijane.
        async Task Run(Func<Task> action) { if (busy) return; busy = true; try { await action(); } finally { busy = false; } }
        var model = new KpirViewModel(api, Guid.NewGuid(), true, Run, _ => { }, today: new(2026, 12, 14));
        var load = model.Load();
        var next = model.Period.Next();
        api.Gate.SetResult();
        await load; await next;
        Assert.Equal((202612, "FS 12"), (model.Period.From, model.Rows.Single().Item.Entry.ProofNumber));
    }

    [Fact]
    public async Task E4_AmountOfOnePartnerIsNotTakenByAnother()
    {
        var api = new IncomeTaxFakeApi { Partner = new(8, "Anna Fikcyjna", []) };
        var due = new DateOnly(2026, 1, 20);
        api.Unpaid = [new(1, TaxAdjustmentKinds.UnpaidLiability, "FZ", "F 1/2026", due, "Kontrahent", 1_230m, "PLN", due, due.AddDays(90), 202704, 1_000m, 500m, null, null)];
        var model = new IncomeTaxViewModel(api, Guid.NewGuid(), true, action => action(), _ => { }, today: new(2027, 3, 10));
        await model.Load();
        await model.Open(IncomeTaxViewModel.Unpaid);
        await model.WriteCell(model.Rows[0], "Amount", "300");
        Assert.Equal(300m, model.Rows[0].Cell("Amount"));
        model.Owner = model.OwnerChoices.Single(x => x.Code == "8");
        Assert.Equal((500m, false), (model.Rows[0].Cell("Amount"), model.Rows[0].Selected));
    }

    [Fact]
    public async Task F2_GeneratorErrorTextIsNotShownToUser()
    {
        var folder = Directory.CreateDirectory(Path.Combine(Path.GetTempPath(), "VatowiecPdfErrorTest", Guid.NewGuid().ToString("N"))).FullName;
        try
        {
            var exe = Path.Combine(folder, "ksef-pdf.cmd");
            await File.WriteAllTextAsync(exe, "@echo TypeError: secret at C:\\serwer\\ksef.js 1>&2\r\n@exit /b 1\r\n", Encoding.ASCII);
            var result = await new KsefPdfRenderer(Options.Create(new KsefPdfOptions { ExecutablePath = exe })).Render(new([1], null, null, null), default);
            Assert.NotNull(result.Error);
            Assert.DoesNotContain("TypeError", result.Error);
        }
        finally { Directory.Delete(folder, true); }
    }

    private sealed class SlowLedger : IVatowiecApiClient
    {
        public readonly TaskCompletionSource Gate = new();
        public async Task<KpirMonthResponse> KpirMonth(Guid companyId, int from, int to)
        {
            await Gate.Task;
            var entry = new KpirEntryItem(from, from, new KpirEntryDraft(from, new DateOnly(from / 100, from % 100, 1), ProofNumber: "FS " + from % 100, SalesRevenue: 1), "AAE=", 1, "FS");
            var totals = KpirTotals.Of([entry.Entry]);
            return new(from, [entry], totals, totals, null, null, to);
        }
        public Task<OwnFieldsResponse> OwnFields(Guid companyId, string place, int? recordId = null, int? contractorId = null) => new OwnFieldFake().Read(place, recordId);
        public Task<SessionResponse> Login(string userName, string password) => throw new NotSupportedException();
        public Task<CompanyResponse[]> Companies() => throw new NotSupportedException();
        public Task<CompanyProfileResponse> Profile(Guid companyId) => throw new NotSupportedException();
        public Task<ContractorResponse> Contractor(Guid companyId, int id) => throw new NotSupportedException();
        public Task<ContractorResponse> SaveContractor(Guid companyId, ContractorWriteRequest value, bool isNew) => throw new NotSupportedException();
        public Task Logout() => throw new NotSupportedException();
        public Task<ContractorResponse[]> Contractors(Guid companyId, string? search = null, string? country = null, bool? active = null, int offset = 0, int limit = 50) => throw new NotSupportedException();
        public void Dispose() { }
    }
}
