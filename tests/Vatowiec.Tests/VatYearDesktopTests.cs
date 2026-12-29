using Avalonia.Controls;
using Vatowiec.Desktop;
using Vatowiec.Desktop.Services;
using Vatowiec.Desktop.ViewModels;
using Vatowiec.SharedContracts;
using static Vatowiec.Tests.InstallationSecurityUiTests;

namespace Vatowiec.Tests;

// ADR-108: ekran „Zestawienie roczne VAT” — okresy i suma na końcu, opis zaznaczonego okresu, arkusz (dane fikcyjne).
public sealed class VatYearDesktopTests
{
    private readonly VatYearFakeApi api = new();
    private TableSort[] sort = [];
    private TableFilter[] filters = [];

    private VatYearViewModel Screen((int, (int, int))? choice = null) =>
        new(api, Guid.Parse("aaaaaaaa-0000-4000-8000-000000000001"), action => action(), () => sort, () => filters, new(2027, 1, 5), choice);

    [Fact]
    public async Task Total_IsLast_AndOutsideSortingFiltersAndCount()
    {
        var screen = Screen();
        await screen.Load();
        Assert.Equal([2026], api.Reads); // w styczniu — rok, który się skończył
        Assert.Equal((17, "Razem 2026", true), (screen.Rows.Length, screen.Rows[^1].Name, screen.Rows[^1].IsSummary));
        Assert.Equal(["10.2026", "11.2026", "12.2026", "4. kwartał 2026", "Razem 2026"], screen.Rows[^5..].Select(x => x.Name));
        Assert.Equal("12.2026", screen.Current!.Name);
        Assert.Equal("Miesiące: 12 · kwartały: 4", screen.CountText);

        sort = [new("Period", true)];
        await screen.Arrange();
        Assert.Equal(["4. kwartał 2026", "12.2026"], screen.Rows[..2].Select(x => x.Name));
        Assert.Equal("Razem 2026", screen.Rows[^1].Name);
        Assert.DoesNotContain(screen.ColumnValues("Period", null, []).Values, x => x.ToString().Contains("Razem"));

        // Ten sam miesiąc po zmianie roku i powrót do zapamiętanego okresu.
        sort = [];
        screen.Current = screen.Rows.Single(x => x.Name == "2. kwartał 2026");
        screen.Year = 2025;
        await screen.Load();
        Assert.Equal((2025, "2. kwartał 2025"), (api.Reads[^1], screen.Current!.Name));
        var back = Screen(screen.Choice);
        await back.Load();
        Assert.Equal("2. kwartał 2025", back.Current!.Name);
    }

    // Atrapa nie ma słownika rejestrów: przejście do zakupów mimo to nie może pokazać sprzedaży.
    [Theory]
    [InlineData(VatRegisterSides.Sale), InlineData(VatRegisterSides.Purchase)]
    public async Task Register_KeepsSide_WithoutRegisterDictionary(string side)
    {
        var registers = new VatRegistersViewModel(api, Guid.NewGuid(), true, async action => { try { await action(); } catch (NotSupportedException) { } }, _ => { }, side) { StartsOnlyJpk = true };
        await registers.Load();
        Assert.Equal((side == VatRegisterSides.Purchase, true), (registers.IsPurchase, registers.OnlyJpk));
    }

    [Fact]
    public async Task Selection_DescribesRegisterAndDeclarationSeparately()
    {
        var screen = Screen();
        await screen.Load();
        string Plain(string text) => text.Replace('\u00a0', ' ');
        screen.Current = screen.Rows.Single(x => x.Name == "4. kwartał 2026");
        Assert.Contains("ewidencja teraz: VAT należny 300,00 zł · VAT naliczony 90,00 zł · różnica 210,00 zł", Plain(screen.CurrentText));
        Assert.Contains("Deklaracja JPK_V7K/2026/12/1 (wysłany) · VAT należny 280,00 zł", Plain(screen.DeclarationText));
        Assert.Contains("do zapłaty 150,00 zł", Plain(screen.DeclarationText));
        Assert.Equal((true, "wysłany — sprawdź korektę"), (screen.NeedsReview, screen.Current.Cell("State")));
        screen.Current = screen.Rows.Single(x => x.Name == "11.2026");
        Assert.Equal(("", null), (screen.DeclarationText, screen.Current.Cell("TaxDue")));
        Assert.Contains("faktury do paragonów (FP) — 2", screen.OutsideText);
        screen.Current = screen.Rows[^1];
        Assert.Equal((null, null, 150m, ""), (screen.Current.Cell("CarryForward"), screen.Current.Cell("PreviousSurplus"), screen.Current.Cell("TaxDue"), screen.DeclarationText));
        Assert.Contains("1 z 4", screen.Note);
    }

    [Fact]
    public async Task Sheet_TotalsOnlySummableColumns()
    {
        var screen = Screen();
        await screen.Load();
        var (totals, label) = VatYearViewModel.SheetTotals(TableCatalog.VatYear.Columns, screen.Rows);
        Assert.Equal("Razem 2026", label);
        Assert.Equal((300m, 210m, 150m), (totals!["OutputTax"], totals["Difference"], totals["TaxDue"]));
        Assert.DoesNotContain("CarryForward", totals.Keys);
        Assert.DoesNotContain("PreviousSurplus", totals.Keys);
        Assert.DoesNotContain("Period", totals.Keys);
    }
}

internal sealed class VatYearFakeApi : WorkspaceTestApi, IVatowiecApiClient
{
    public List<int> Reads { get; } = [];

    public static VatYearResponse Year(int year)
    {
        var zero = new VatYearAmounts(0, 0, 0, 0, 0);
        VatYearRow Month(int month, VatYearAmounts now, string state = VatYearStates.NoFile, int receipts = 0) =>
            new(year * 100 + month, false, false, now, state, false, false, null, receipts, 0, state == VatYearStates.NoFile ? "Deklaracja jest za cały kwartał." : "");
        VatYearRow Quarter(int number, VatYearAmounts now, VatYearDeclaration? declaration = null, string note = "") =>
            new(year * 100 + number * 3, true, true, now, declaration is null ? VatYearStates.NoFile : DeclarationStatuses.Sent, declaration is not null, note.Length > 0, declaration, 0, 0, note);
        VatYearAmounts october = new(1000m, 0, 230m, 200m, 46m), november = new(100m, 200m, 70m, 200m, 44m), whole = october + november;
        List<VatYearRow> rows = [];
        for (var month = 1; month <= 9; month++) { rows.Add(Month(month, zero)); if (month % 3 == 0) rows.Add(Quarter(month / 3, zero)); }
        rows.AddRange([Month(10, october, DeclarationStatuses.Accepted), Month(11, november, DeclarationStatuses.Sent, 2), Month(12, zero),
            Quarter(4, whole, new($"JPK_V7K/{year}/12/1", 280, 90, 40, 150, 0, 0), "VAT należny w pliku 280 zł, z ewidencji 300 zł. Sprawdź, czy potrzebna jest korekta.")]);
        return new(year, [2025, 2026], [.. rows], new(whole, 280, 90, 150, 0, "Kwoty z deklaracji: 1 z 4 okresów."), []);
    }

    Task<VatYearResponse> IVatowiecApiClient.VatYear(Guid companyId, int year) { Reads.Add(year); return Task.FromResult(Year(year)); }
}

// Ekran w prawdziwym oknie (VATOWIEC_REAL_UI=1, osobny przebieg).
public sealed partial class DesktopTests
{
    [RealSecurityUiFact]
    public Task VatYear_RegisterAndBack_InRealWindow()
    {
        var api = new FakeApi { Permissions = ["ViewProfile", "ViewContractors", "ViewDocuments", "EditDocuments"] };
        return InRealWindow(api, "operator", async (window, model) =>
        {
            model.SelectedCompany = model.Companies[0]; await model.OpenCompany();
            await model.OpenVatYear();
            model.VatYear!.Year = 2026;
            var rows = await Shown<ListBox>(window, "VatYearRows");
            await Until(() => rows.ItemCount == 17);
            rows.SelectedItem = rows.Items.OfType<VatYearTableRow>().Single(x => x.Name == "4. kwartał 2026");
            await Until(() => model.VatYear!.Current?.Name == "4. kwartał 2026");
            Assert.Contains("Sprawdź", (await Shown<SelectableTextBlock>(window, "VatYearReview")).Text);
            Assert.Contains("nie kwota do zapłaty", (await Shown<SelectableTextBlock>(window, "VatYearExplanation")).Text);
            Snapshot(window, "zestawienie-roczne-vat");

            Click(window, "VatYearPurchases");
            await Until(() => model.IsVatRegistersScreen);
            Assert.Equal((202610, 202612, true), (model.VatRegisters!.Period.From, model.VatRegisters.Period.To, model.VatRegisters.OnlyJpk));
            await Until(() => model.VatEntryTableId == TableCatalog.VatPurchaseEntries.Id);
            await Until(() => model.ReturnTarget == "VatYear");
            await Shown<Button>(window, "VatRegisterClose"); await Until(() => Find<Button>(window, "VatRegisterClose").IsEffectivelyEnabled);
            Click(window, "VatRegisterClose");
            await Until(() => model.IsVatYearScreen && model.VatYear!.Current?.Name == "4. kwartał 2026");
            await Shown<Button>(window, "VatYearClose"); await Until(() => Find<Button>(window, "VatYearClose").IsEffectivelyEnabled);
            Click(window, "VatYearClose");
            await Until(() => model.IsDashboard);
        });
    }

    private sealed partial class FakeApi
    {
        public Task<VatYearResponse> VatYear(Guid companyId, int year) => Task.FromResult(VatYearFakeApi.Year(year));
    }
}
