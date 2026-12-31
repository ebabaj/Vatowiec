using System.Text.Json.Nodes;
using System.Text.RegularExpressions;
using System.Runtime.CompilerServices;
using Vatowiec.Desktop.ViewModels;
using Vatowiec.SharedContracts;
using Vatowiec.SharedContracts.BugReports;

namespace Vatowiec.Tests;

// ADR-090 (uwaga właściciela 2026-12-20): miejsce w programie w zgłoszeniu — nazwy wyłącznie ze stałych list programu,
// każda zgodna z kontraktem (inaczej program pominąłby ją bez śladu).
public sealed class BugReportPlaceTests
{
    private static string Desktop([CallerFilePath] string path = "") => Path.Combine(Path.GetDirectoryName(path)!, "..", "..", "src", "Desktop");

    private static void AssertAllowed(string? place)
    {
        Assert.NotNull(place);
        Assert.Equal(place, BugReportSchema.KeepAllowed(new JsonObject { ["place"] = place })["place"]?.GetValue<string>());
    }

    [Fact]
    public void EveryScreen_HasPolishPlace()
    {
        var source = File.ReadAllText(Path.Combine(Desktop(), "ViewModels", "MainViewModel.Screen.cs"));
        var current = source[source.IndexOf("Current() => screen switch", StringComparison.Ordinal)..source.IndexOf("private Task ShowDashboard", StringComparison.Ordinal)];
        var keys = Regex.Matches(current, "[(?] ?\"([A-Za-z]+)\"|: \"([A-Za-z]+)\"").Select(x => x.Groups[1].Value + x.Groups[2].Value).ToArray();
        Assert.Contains("LegacyImportScreenKey", current); Assert.Contains("CurrencyRates", keys);
        // Import ze starego VATowca ma trzy wejścia z menu (ADR-080 §10.12) — klucz podaje LegacyImportViewModel.ScreenKey.
        string[] legacy = ["LegacyImport", "LegacyContractors", "LegacyProducts"];
        foreach (var key in keys.Concat(legacy).Concat(Enum.GetNames<ActiveScreen>().Except([nameof(ActiveScreen.DocumentArea), nameof(ActiveScreen.Currencies)])))
            AssertAllowed(ReportPlaces.Describe(key));
        Assert.Null(ReportPlaces.Describe("Nieznany"));
    }

    [Fact]
    public void EveryTab_IsAllowedByContract()
    {
        string[] labels =
        [
            .. KpirViewModel.Views.Concat(RevenueViewModel.Views).Concat(VatRegistersViewModel.Views).Select(x => x.Label),
            .. TaxRulesViewModel.Sections.Concat(JpkDefinitionsViewModel.Lists).Concat(JpkDefinitionsViewModel.Sections).Select(x => x.Label),
            LegacyImportViewModel.FindingsTab, LegacyImportViewModel.YearsTab, LegacyImportViewModel.FilesTab, LegacyImportViewModel.MappingsTab, LegacyImportViewModel.ContractorsTab, LegacyImportViewModel.ProductsTab,
            LegacyImportViewModel.DocumentsTab, LegacyImportViewModel.VatCheckTab, LegacyImportViewModel.LedgerTab, LegacyImportViewModel.TaxCheckTab, LegacyImportViewModel.AssetsTab,
            LegacyImportViewModel.ClosingTab, JpkLedgerViewModel.RemarksTab, JpkLedgerViewModel.ChangesTab, .. EuSummaryViewModel.Tabs, .. TaxReturnViewModel.Tabs, .. InstallationSections.All.Concat(CompanySections.All).Select(x => x.Title),
            .. new[] { "DocumentsView.axaml", "DocumentDetailsView.axaml", "PrintTemplatesView.axaml", "MainWindow.axaml" }
                .SelectMany(x => Regex.Matches(File.ReadAllText(Path.Combine(Desktop(), x)), "<TabItem Header=\"([^\"]+)\"").Select(m => m.Groups[1].Value))
        ];
        Assert.Contains("Historia nazwy", labels); Assert.Contains("Podsumowanie VAT", labels);
        foreach (var label in labels) AssertAllowed(ReportPlaces.Describe("JpkDefinitions", part: label));
        Assert.Equal("DOKUMENTY → Rejestry VAT, zakładka „Złe długi”", ReportPlaces.Describe("VatRegisters", part: VatRegistersViewModel.Views[2].Label));
        Assert.Equal("DOKUMENTY → Rejestry VAT → formularz dokumentu, zakładka „Pozycje”", ReportPlaces.Describe(ReportPlaces.Document, "VatRegisters", "Pozycje"));
    }
}
