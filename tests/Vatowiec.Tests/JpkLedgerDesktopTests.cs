using System.Text;
using Avalonia.Controls;
using Vatowiec.Desktop.Services;
using Vatowiec.Desktop.ViewModels;
using Vatowiec.SharedContracts;
using static Vatowiec.Tests.InstallationSecurityUiTests;

namespace Vatowiec.Tests;

// ADR-088 §8: ekran RAPORTY → „Pliki JPK: księga, ryczałt, środki trwałe” — tryby i okres, podpowiedzi i ponowne przeliczenie, uwagi w tabeli,
// wytworzenie z odciskiem podglądu, pytanie o zastąpienie, zapis pliku na dysku i uzupełnienie kontrahentów. Atrapa API, dane fikcyjne.
public sealed class JpkLedgerDesktopTests : IDisposable
{
    private readonly string root = Path.Combine(Path.GetTempPath(), "VatowiecJpkLedgerTest", Guid.NewGuid().ToString("N"));
    private readonly List<string> messages = [], questions = [];
    private readonly JpkLedgerFakeApi api = new();
    private bool answer = true;

    public JpkLedgerDesktopTests() => DeclarationsViewModel.PendingDelay = TimeSpan.Zero;

    public void Dispose()
    {
        ReportFolders.DocumentsRootForTests.Value = null;
        if (Directory.Exists(root)) Directory.Delete(root, true);
    }

    private JpkLedgerViewModel Screen(DateOnly today, bool canEdit = true)
    {
        ReportFolders.DocumentsRootForTests.Value = Path.Combine(root, "Dokumenty");
        return new(api, Guid.NewGuid(), "Firma: Test", canEdit, Run, messages.Add, today: today)
        { Confirm = text => { questions.Add(text); return Task.FromResult(answer); } };
    }

    // Jak okno: błąd API to komunikat, nie wyjątek.
    private async Task Run(Func<Task> action)
    {
        try { await action(); }
        catch (ApiException error) { messages.Add(error.Message); }
    }

    private static TaxCodeChoice Kind(JpkLedgerViewModel screen, string code) => screen.KindChoices.Single(x => x.Code == code);

    [Fact]
    public async Task DefaultPeriod_AnnualFrom2027_OnDemandBefore_AndAssetsOnlyOnDemand()
    {
        var early = Screen(new(2026, 12, 19));
        Assert.Equal((true, new DateTime(2026, 1, 1), new DateTime(2026, 11, 30)), (early.IsOnDemand, early.From, early.To));
        early.CaseNumber = " ABC.1 ";
        await early.Load();
        Assert.Equal((JpkLedgerKinds.Kpir, true, new DateOnly(2026, 1, 1), new DateOnly(2026, 11, 30), "ABC.1"),
            (api.Previews[0].Kind, api.Previews[0].OnDemand, api.Previews[0].From!.Value, api.Previews[0].To!.Value, api.Previews[0].CaseNumber));
        Assert.Null(api.Previews[0].Input); // pierwszy podgląd — podpowiada serwer

        var screen = Screen(new(2027, 3, 10));
        Assert.Equal((true, "2026", 2), (screen.IsAnnual, screen.YearText, screen.ModeChoices.Length));
        screen.Kind = Kind(screen, JpkLedgerKinds.Assets);
        Assert.True(screen.IsOnDemand); // JPK_ST składa się co roku dopiero od 2029 r.
        Assert.Single(screen.ModeChoices);
        Assert.Equal(2, Screen(new(2030, 2, 1)).ModeChoices.Length);
    }

    [Fact]
    public async Task LumpSumCompany_OpensRevenueFile()
    {
        api.Form = IncomeTaxForms.LumpSum;
        var screen = Screen(new(2027, 3, 10));
        await screen.Load();
        Assert.Equal((JpkLedgerKinds.Revenue, 2), (screen.Kind.Code, api.Previews.Count));
        screen.Kind = Kind(screen, JpkLedgerKinds.Kpir); // świadomy wybór zostaje
        await screen.Load();
        Assert.Equal(JpkLedgerKinds.Kpir, screen.Kind.Code);
    }

    [Fact]
    public async Task InputChangeRequiresRecalculation_RemarksBlockFile()
    {
        api.Remarks = [new(JpkLedgerRemarkKinds.Blocking, "Brak numeru dowodu.", "Lp. 3", EntryId: 33, DocumentId: 7), new(JpkLedgerRemarkKinds.Reminder, "Termin złożenia.")];
        var screen = Screen(new(2027, 3, 10));
        await screen.Load();
        Assert.Equal((2, "Uwagi: 2", "do poprawy", false), (screen.Rows.Length, screen.CountText, (string?)screen.Rows[0].Cell("Kind"), screen.CanGenerate));
        Assert.Contains("Uwagi do poprawy: 1", screen.FooterText);
        Assert.Null(screen.Target);
        screen.Current = screen.Rows[0];
        Assert.Equal(33, screen.Target!.EntryId);

        screen.Opening = "dużo";
        Assert.Contains("najpierw „Przelicz”", screen.GenerateHint);
        Assert.Null(screen.PrintRequest);
        await screen.Calculate();
        Assert.Contains("Spis na początek: wpisz kwotę", messages[^1]);
        Assert.Single(api.Previews);
        (screen.Opening, screen.CashMethod) = ("1 234,50", true);
        api.Remarks = [];
        await screen.Calculate();
        Assert.Equal((1234.5m, true, (decimal?)null), (api.Previews[^1].Input!.Opening!.Value, api.Previews[^1].Input!.CashMethod, api.Previews[^1].Input!.Closing));
        Assert.Equal((true, "1 234,50"), (screen.CanGenerate, screen.Opening.Replace('\u00a0', ' ')));
        Assert.Contains("różnica 10,00 zł", screen.IncomeText.Replace('\u00a0', ' '));

        screen.YearText = "2025"; // inny okres — dane poprzedniego pliku znikają
        Assert.Equal((false, "", false), (screen.HasPreview, screen.Opening, screen.CashMethod));
        Assert.False(Screen(new(2027, 3, 10), canEdit: false).CanGenerate);
    }

    [Fact]
    public async Task Generate_SavesFile_AsksBeforeReplacing_AndRemovesOldFile()
    {
        var screen = Screen(new(2027, 3, 10));
        await screen.Load();
        api.Pending = 2;
        await screen.Generate();
        var folder = Path.Combine(root, "Dokumenty", "Firma_ Test", "Raporty", "JPK");
        var first = Path.Combine(folder, "plik-1.xml");
        Assert.True(File.Exists(first));
        Assert.Equal((3, "odcisk", false), (api.Generated.Count, api.Generated[0].Fingerprint, api.Generated[0].ReplaceUnsent));
        Assert.Single(api.Generated.Select(x => x.OperationId).Distinct());
        Assert.Equal((DeclarationFields.FilePath, first), (api.Fields[0].Value.Field, api.Fields[0].Value.Value));
        Assert.Contains("RAPORTY → Deklaracje", screen.ResultText);

        answer = false;
        await screen.Generate();
        Assert.Contains("Zastąpić", Assert.Single(questions));
        Assert.True(File.Exists(first));
        answer = true;
        await screen.Generate();
        Assert.True(api.Generated[^1].ReplaceUnsent);
        Assert.Equal((false, true, 1), (File.Exists(first), File.Exists(Path.Combine(folder, "plik-2.xml")), api.Stored.Count));

        api.Error = new ApiException(409, "Dane zmieniły się od ostatniego podglądu.") { Code = "jpk_ledger_changed" };
        await screen.Generate();
        Assert.Contains("Dane zmieniły się", messages[^1]);
    }

    // ADR-089: plik dodany przez administratora jest na liście, ma tryb miesięczny i pola własne; puste pole to brak wartości, nie zero.
    [Fact]
    public async Task AdministratorsFile_MonthlyMode_AndOwnFields()
    {
        api.Files = [.. api.Files, new("JPK_FLOTA", "Flota firmy", [JpkModes.Monthly], 2027)];
        api.OwnFields = [new(OwnFieldPlaces.File, "paliwo", "Paliwo", OwnFieldKinds.Amount), new(OwnFieldPlaces.File, "odczyt", "Data odczytu", OwnFieldKinds.Date),
            new(OwnFieldPlaces.File, "typ", "Typ", OwnFieldKinds.Choice, ["A", "B"])];
        var screen = Screen(new(2027, 3, 10));
        Assert.Equal(3, screen.KindChoices.Length);
        await screen.Load();
        Assert.Equal("Flota firmy — JPK_FLOTA", screen.KindChoices[^1].Label);
        screen.Kind = screen.KindChoices[^1];
        Assert.Equal((true, "2027-02", 1, false), (screen.IsMonthly, screen.MonthText, screen.ModeChoices.Length, screen.IsAnnual));
        await screen.Calculate();
        Assert.Equal((true, false, new DateOnly(2027, 2, 1)), (api.Previews[^1].Monthly, api.Previews[^1].OnDemand, api.Previews[^1].To!.Value));
        Assert.Equal((false, false, 3, true), (screen.IsKpir, screen.HasCashMethod, screen.OwnInputs.Length, screen.CanGenerate));

        screen.OwnInputs[0].Text = "dużo";
        Assert.False(screen.CanGenerate);
        await screen.Calculate();
        Assert.Contains("Paliwo: wpisz kwotę", messages[^1]);
        screen.OwnInputs[0].Text = "1 234,5";
        screen.OwnInputs[1].Date = new DateTime(2027, 2, 28);
        await screen.Calculate();
        Assert.Equal([new OwnValue("paliwo", 1234.5m), new OwnValue("odczyt", Date: new(2027, 2, 28))], api.Previews[^1].Input!.Own!);
        Assert.Equal(("1 234,50", "", "Definicja pliku: program."), (screen.OwnInputs[0].Text.Replace('\u00a0', ' '), screen.OwnInputs[2].Text, screen.OriginText));
        await screen.Generate();
        Assert.Equal(2, api.Generated[^1].Input!.Own!.Length);
    }

    [Fact]
    public async Task CorrectionShowsDifferences_AndFillReportsClosedMonths()
    {
        api.Changes = [new("zmieniony", "Lp. 2, FV 2/2026"), new("dodany", "Lp. 9, FV 9/2026")];
        var screen = Screen(new(2027, 3, 10));
        await screen.Load();
        Assert.Equal([JpkLedgerViewModel.RemarksTab, JpkLedgerViewModel.ChangesTab], screen.Tabs);
        Assert.Contains("korekta pliku JPK_PKPIR/2026/1", screen.Header);
        screen.Tab = JpkLedgerViewModel.ChangesTab;
        Assert.Equal((JpkLedgerViewModel.ChangesTable, 2, "Różnice: 2", "dodany"), (screen.TableId, screen.Rows.Length, screen.CountText, (string?)screen.Rows[1].Cell("Change")));

        await screen.FillCounterparties();
        Assert.Contains("Wypełnionych pól nie zmieni", Assert.Single(questions));
        Assert.Equal((new DateOnly(2026, 1, 1), new DateOnly(2026, 12, 31)), (api.Fills.Single().From!.Value, api.Fills.Single().To!.Value));
        Assert.Equal("Uzupełnione wpisy: 4. Wpisy, w których nadal czegoś brakuje: 1. Pominięte zamknięte miesiące: 01.2026.", messages[^1]);
        screen.Kind = Kind(screen, JpkLedgerKinds.Assets);
        await screen.Calculate();
        Assert.False(screen.CanFill);
    }

    [Fact]
    public void DeclarationsTable_ShowsPeriodPurposeAndCaseOfLedgerFile()
    {
        var annual = new DeclarationRow(JpkLedgerFakeApi.Declaration(1, JpkLedgerKinds.Kpir, "a.xml", false, new(2026, 1, 1), new(2026, 12, 31), null));
        var demand = new DeclarationRow(JpkLedgerFakeApi.Declaration(2, JpkLedgerKinds.Assets, "b.xml", true, new(2026, 3, 1), new(2026, 5, 31), "ABC.1"));
        Assert.Equal(("2026", "złożenie", "01.03–31.05.2026", "na żądanie urzędu", "ABC.1", true),
            ((string?)annual.Cell("Period"), (string?)annual.Cell("Purpose"), (string?)demand.Cell("Period"), (string?)demand.Cell("Purpose"), (string?)demand.Cell("CaseNumber"), (bool?)demand.Cell("IsOnDemand")));
    }
}

public sealed class JpkLedgerFakeApi : IVatowiecApiClient
{
    public readonly List<JpkLedgerRequest> Previews = [], Generated = [];
    public readonly List<JpkCounterpartyFillRequest> Fills = [];
    public readonly List<(int Id, DeclarationFieldRequest Value)> Fields = [];
    public readonly List<DeclarationResponse> Stored = [];
    public JpkLedgerRemark[] Remarks = [];
    public JpkLedgerChange[] Changes = [];
    public string Form = IncomeTaxForms.Linear;
    public int Pending;
    public ApiException? Error;
    private int files;

    public static DeclarationResponse Declaration(int id, string kind, string file, bool onDemand, DateOnly from, DateOnly to, string? caseNumber, string? sha = null) => new(id, kind, "3", TablePeriods.Of(to),
        (byte)(onDemand ? 0 : 1), $"{kind}/{id}", "0000000000", "1271", "VATowiec", false, file, null, "PC", sha, 10, null, "Tester", DateTimeOffset.UnixEpoch, DeclarationStatuses.Created, null, null, null, null,
        null, null, null, null, null, null, null, null, null, null, null, null, null, true, "AAAAAAAAAAE=", PeriodFrom: from, PeriodTo: to, IsOnDemand: onDemand, CaseNumber: caseNumber);

    public JpkLedgerChoice[] Files =
    [
        .. JpkLedgerKinds.All.Select(x => new JpkLedgerChoice(x, JpkLedgerKinds.Label(x), [JpkModes.Yearly, JpkModes.OnDemand], x == JpkLedgerKinds.Assets ? 2029 : 2026))
    ];
    public OwnField[] OwnFields = [];
    public Task<JpkLedgerChoice[]> JpkLedgerChoices(Guid companyId) => Task.FromResult(Files);
    private static string[] Areas(string kind) => kind switch
    {
        JpkLedgerKinds.Kpir => [JpkDataAreas.Kpir],
        JpkLedgerKinds.Revenue => [JpkDataAreas.Revenue],
        JpkLedgerKinds.Assets => [JpkDataAreas.Assets],
        _ => []
    };

    public Task<JpkLedgerPreview> JpkLedgerPreview(Guid companyId, JpkLedgerRequest value)
    {
        Previews.Add(value);
        var kpir = value.Kind == JpkLedgerKinds.Kpir;
        return Task.FromResult(new JpkLedgerPreview(value.Kind!, $"{value.Kind} (3)", value.OnDemand, value.From ?? new(value.To!.Value.Year, 1, 1), value.To!.Value,
            (byte)(value.OnDemand ? 0 : Changes.Length > 0 ? 2 : 1), Form, 12, 1_000m, value.Kind == JpkLedgerKinds.Assets ? 50m : null,
            kpir ? new(1_000m, 100m, 200m, 0, 50m, 40m, 0, 290m, 710m, "spis z 01.01.2026", "spis z 31.12.2026", 700m, 202612) : null, value.Kind == JpkLedgerKinds.Assets ? 0 : 2, false, value.Input ?? new(),
            Changes.Length > 0 ? 1 : null, Changes.Length > 0 ? "JPK_PKPIR/2026/1" : null, Changes, Changes.Length, Stored.Count, Remarks, Remarks.Any(x => x.IsBlocking) ? null : "odcisk",
            Origin: "program", Areas: Areas(value.Kind!), OwnFields: OwnFields));
    }

    public Task<JpkLedgerGenerated> GenerateJpkLedger(Guid companyId, JpkLedgerRequest value)
    {
        Generated.Add(value);
        if (Error is { } error) throw error;
        if (Pending-- > 0) throw new ApiException(409, "Przygotowuję bazę plików za rok 2027.") { Code = "file_store_pending" };
        if (Stored.Count > 0 && !value.ReplaceUnsent) throw new ApiException(409, "Jest niewysłany plik. Zastąpić go nowym?") { Code = "jpk_ledger_unsent_exists" };
        Stored.Clear();
        var content = Encoding.UTF8.GetBytes($"<JPK>{++files}</JPK>");
        var saved = Declaration(files, value.Kind!, $"plik-{files}.xml", value.OnDemand, value.From ?? new(2026, 1, 1), value.To!.Value, value.CaseNumber,
            Convert.ToHexString(System.Security.Cryptography.SHA256.HashData(content)));
        Stored.Add(saved);
        return Task.FromResult(new JpkLedgerGenerated(saved, saved.FileName!, Convert.ToBase64String(content), []));
    }

    public Task<JpkCounterpartyFillResult> FillJpkCounterparties(Guid companyId, JpkCounterpartyFillRequest value)
    {
        Fills.Add(value);
        return Task.FromResult(new JpkCounterpartyFillResult(4, 1, ["01.2026"]));
    }

    public Task<DeclarationResponse[]> Declarations(Guid companyId) => Task.FromResult(Stored.ToArray());
    public Task<DeclarationResponse> WriteDeclarationField(Guid companyId, int id, DeclarationFieldRequest value)
    {
        Fields.Add((id, value));
        return Task.FromResult<DeclarationResponse>(null!);
    }

    public Task<SessionResponse> Login(string userName, string password) => throw new NotSupportedException();
    public Task<CompanyResponse[]> Companies() => throw new NotSupportedException();
    public Task<CompanyProfileResponse> Profile(Guid companyId) => throw new NotSupportedException();
    public Task<ContractorResponse> Contractor(Guid companyId, int id) => throw new NotSupportedException();
    public Task<ContractorResponse> SaveContractor(Guid companyId, ContractorWriteRequest value, bool isNew) => throw new NotSupportedException();
    public Task Logout() => throw new NotSupportedException();
    public Task<ContractorResponse[]> Contractors(Guid companyId, string? search = null, string? country = null, bool? active = null, int offset = 0, int limit = 50) => throw new NotSupportedException();
    public void Dispose() { }
}

// Ekran w prawdziwym oknie (VATOWIEC_REAL_UI=1, osobny przebieg): menu, uwagi, karta środka z uwagi i powrót do tego samego pliku.
public sealed partial class DesktopTests
{
    [RealSecurityUiFact]
    public Task JpkLedger_RemarkOpensAssetAndReturns_InRealWindow()
    {
        var api = new FakeApi { Permissions = ["ViewProfile", "ViewContractors", "ViewDocuments", "EditDocuments"] };
        api.Ledger.Remarks = [new(JpkLedgerRemarkKinds.Blocking, "Brak symbolu Klasyfikacji Środków Trwałych — uzupełnij kartę środka.", "001, Tokarka", AssetId: 1),
            new(JpkLedgerRemarkKinds.Reminder, "Plik na żądanie wyślij przez bramkę MF albo przekaż na nośniku.")];
        return InRealWindow(api, "operator", async (window, model) =>
        {
            model.SelectedCompany = model.Companies[0]; await model.OpenCompany();
            await model.OpenJpkLedger();
            var screen = model.JpkLedger!;
            var rows = await Shown<ListBox>(window, "JpkLedgerRows");
            await Until(() => rows.ItemCount == 2);
            Snapshot(window, "jpk-ksiega");
            screen.Kind = screen.KindChoices.Single(x => x.Code == JpkLedgerKinds.Assets);
            screen.CaseNumber = "ABC.1";
            Assert.False(Find<Button>(window, "JpkLedgerGenerate").IsEffectivelyEnabled);
            Click(window, "JpkLedgerCalculate");
            await Until(() => rows.ItemCount == 2 && screen.HasPreview);
            rows.SelectedIndex = 0;
            await Until(() => Find<Button>(window, "JpkLedgerOpen").IsEffectivelyEnabled);
            Snapshot(window, "jpk-srodki");
            Click(window, "JpkLedgerOpen");
            await Until(() => model.Assets?.IsCard == true);
            var back = await Shown<Button>(window, "AssetBack");
            await Until(() => back.IsEffectivelyEnabled);
            Click(window, "AssetBack");
            await Until(() => model.Assets?.IsList == true);
            var close = await Shown<Button>(window, "AssetsClose");
            await Until(() => close.IsEffectivelyEnabled);
            Click(window, "AssetsClose");
            await Until(() => model.JpkLedger == screen && rows.IsEffectivelyVisible && rows.ItemCount == 2);
            Assert.Equal((JpkLedgerKinds.Assets, "ABC.1"), (screen.Kind.Code, screen.CaseNumber));
            await Until(() => Find<Button>(window, "JpkLedgerClose").IsEffectivelyEnabled);
            Click(window, "JpkLedgerClose");
            await Until(() => model.IsDashboard);
        });
    }

    private sealed partial class FakeApi
    {
        public readonly JpkLedgerFakeApi Ledger = new();
        public Task<JpkLedgerChoice[]> JpkLedgerChoices(Guid companyId) => Ledger.JpkLedgerChoices(companyId);
        public Task<JpkLedgerPreview> JpkLedgerPreview(Guid companyId, JpkLedgerRequest value) => Ledger.JpkLedgerPreview(companyId, value);
    }
}
