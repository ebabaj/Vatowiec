using Avalonia.Controls;
using Vatowiec.Desktop.Services;
using Vatowiec.Desktop.ViewModels;
using Vatowiec.SharedContracts;
using static Vatowiec.Tests.InstallationSecurityUiTests;

namespace Vatowiec.Tests;

// ADR-102: ekran „Księga a VAT” — same różnice, przyczyna zaznaczonego wiersza, podsumowanie i liczby przy miesiącach (dane fikcyjne).
public sealed class LedgerVatDesktopTests
{
    private readonly List<string> messages = [];
    private readonly LedgerVatFakeApi api = new();

    private LedgerVatViewModel Screen() => new(api, Guid.Parse("aaaaaaaa-0000-4000-8000-000000000001"), action => action(), messages.Add, today: new(2026, 12, 5), period: (202609, 202611));

    [Fact]
    public async Task ShowsOnlyDifferences_KeepsRow_AndCountsMonths()
    {
        var screen = Screen();
        await screen.Load();
        await screen.MonthCounting;
        Assert.Equal([202611], api.Reads); // z zakresu innego ekranu — ostatni miesiąc
        Assert.Equal(["FV 2", "FV 3"], screen.Rows.Select(x => x.Item.Number));
        Assert.Equal("FV 2", screen.Current!.Item.Number);
        Assert.Equal("Nie ma w przychodach.", screen.Reason);
        Assert.Equal((1, true, (int?)2), (screen.ToCheck, screen.HasToCheck, screen.DocumentToOpen));
        Assert.Contains("Do sprawdzenia: 1. Różnice wyjaśnione przez program: 1.", screen.Verdict);
        Assert.Contains("przychód 400,00 zł", screen.Summary.Replace('\u00a0', ' '));
        Assert.Contains("50,00", screen.PurchasesText);
        Assert.Equal(1, Assert.Single(screen.MonthCounts).Incomplete);
        Assert.Equal((202601, 202612), api.Months[^1]);

        screen.Current = screen.Rows[1];
        screen.ShowsConsistent = true;
        Assert.Equal((3, "FV 3"), (screen.Rows.Length, screen.Current!.Item.Number));
        screen.Current = null; // lista czyści zaznaczenie przy podmianie wierszy
        Assert.Equal("FV 3", screen.Current!.Item.Number);

        // Poprawiony dokument znika z różnic, a zaznaczenie nie przeskakuje na inny.
        api.Rows = [api.Rows[0], api.Rows[1] with { Ledger = 100m, State = LedgerVatStates.Consistent, Reason = "" }, api.Rows[2]];
        await screen.DocumentChanged();
        Assert.Contains("Program wyjaśnił wszystkie różnice: 1", screen.Verdict);
        Assert.False(screen.HasToCheck);

        await screen.Period.SetRange(202610, 202610);
        Assert.Equal(202610, api.Reads[^1]);
    }

    [Fact]
    public async Task ExemptCompany_ShowsRemarkInsteadOfZeros()
    {
        (api.Rows, api.Remarks) = ([], ["Firma jest zwolniona z VAT."]);
        var screen = Screen();
        await screen.Load();
        Assert.Equal(("", "", true), (screen.Summary, screen.Verdict, screen.HasRemarks));
        Assert.Null(screen.Current);
    }
}

internal sealed class LedgerVatFakeApi : WorkspaceTestApi, IVatowiecApiClient
{
    public List<int> Reads { get; } = [];
    public List<(int, int)> Months { get; } = [];
    public string[] Remarks { get; set; } = [];
    public LedgerVatRow[] Rows { get; set; } = [
        new("d1", 1, "FV 1", new(2026, 11, 2), "Nabywca", 200m, 200m, LedgerVatStates.Consistent, ""),
        new("d2", 2, "FV 2", new(2026, 11, 3), "Nabywca", 0m, 100m, LedgerVatStates.Check, "Nie ma w przychodach."),
        new("d3", 3, "FV 3", new(2026, 11, 4), "Nabywca", 200m, 190m, LedgerVatStates.Explained, "Dwa kursy.")];

    Task<LedgerVatResponse> IVatowiecApiClient.LedgerVat(Guid companyId, int period)
    {
        Reads.Add(period);
        return Task.FromResult(new LedgerVatResponse(period, Rows, 50m, Remarks));
    }
    Task<DocumentMonthCount[]> IVatowiecApiClient.LedgerVatMonths(Guid companyId, int from, int to)
    {
        Months.Add((from, to));
        return Task.FromResult<DocumentMonthCount[]>([new(202611, Rows.Length, Rows.Count(x => x.State == LedgerVatStates.Check))]);
    }
}

// Ekran w prawdziwym oknie (VATOWIEC_REAL_UI=1, osobny przebieg).
public sealed partial class DesktopTests
{
    [RealSecurityUiFact]
    public Task LedgerVat_TableReasonAndClose_InRealWindow()
    {
        var api = new FakeApi { Permissions = ["ViewProfile", "ViewContractors", "ViewDocuments", "EditDocuments"] };
        api.Comparison.Rows = [
            new("d1", 1, "FV/11/001", new(2026, 11, 2), "Nabywca Fikcyjny", 200m, 200m, LedgerVatStates.Consistent, ""),
            new("d2", 2, "FV/11/002", new(2026, 11, 3), "Odbiorca Testowy", 0m, 1100m, LedgerVatStates.Check, "Sprzedaż jest w ewidencji VAT, a nie ma jej w przychodach — ujmij dokument w księdze albo ewidencji przychodów."),
            new("d3", 3, "FZ/11/003", new(2026, 11, 4), "Nabywca Fikcyjny", 0m, 300m, LedgerVatStates.Explained, "Zaliczka: VAT płaci się od otrzymanej wpłaty, a przychód powstaje dopiero przy dostawie towaru albo wykonaniu usługi.")];
        return InRealWindow(api, "operator", async (window, model) =>
        {
            model.SelectedCompany = model.Companies[0]; await model.OpenCompany();
            await model.OpenLedgerVat();
            var rows = await Shown<ListBox>(window, "LedgerVatRows");
            await Until(() => rows.ItemCount == 2 && rows.SelectedItem is LedgerVatTableRow);
            Assert.Contains("Do sprawdzenia: 1", (await Shown<SelectableTextBlock>(window, "LedgerVatToCheck")).Text);
            Assert.Contains("nie ma jej w przychodach", (await Shown<SelectableTextBlock>(window, "LedgerVatReason")).Text);
            Snapshot(window, "ksiega-a-vat");
            Click(window, "LedgerVatClose");
            await Until(() => model.IsDashboard);
        });
    }

    private sealed partial class FakeApi
    {
        public readonly LedgerVatFakeApi Comparison = new();
        public Task<LedgerVatResponse> LedgerVat(Guid companyId, int period) => ((IVatowiecApiClient)Comparison).LedgerVat(companyId, period);
        public Task<DocumentMonthCount[]> LedgerVatMonths(Guid companyId, int from, int to) => ((IVatowiecApiClient)Comparison).LedgerVatMonths(companyId, from, to);
    }
}
