using Avalonia.Controls;
using Vatowiec.Desktop;
using Vatowiec.SharedContracts;
using static Vatowiec.Tests.InstallationSecurityUiTests;

namespace Vatowiec.Tests;

// ADR-079 §17: przycisk usuwania filtrów w prawdziwym oknie (VATOWIEC_REAL_UI=1, osobny przebieg). Zachowanie sprawdza też DocumentWindowChecks.
public sealed partial class DesktopTests
{
    [RealSecurityUiFact]
    public Task TableFilters_CountedAndCleared_InRealWindow()
    {
        DocumentListItem Item(int id) => new(id, 1, "FS", "Sale", $"FV {id}/2026", null, new(2026, 11, id), null, "PLN", 100m * id, null, null, 1, "Dane fikcyjne", "AAAAAAAAAAE=");
        var api = new WorkspaceTestApi { AdditionalPermissions = ["ViewDocuments", "EditDocuments"], DocumentList = [Item(1), Item(2), Item(3)] };
        return InRealWindow(api, "operator", async (window, model) =>
        {
            model.SelectedCompany = model.Companies[0]; await model.OpenCompany();
            await model.OpenDocuments();
            var button = await Shown<TableFiltersButton>(window, "DocumentsClearFiltersButton");
            await Task.Delay(300); Snapshot(window, "filtry-dokumenty-bez");
            Assert.Equal((0, false), (button.Count, button.IsEffectivelyEnabled));
            await model.ApplyFilter("Documents", "Number", new("Number", ["FV 1/2026"]));
            await model.ApplyFilter("Documents", "IssueDate", new("IssueDate", From: "2026-11-01"));
            await Until(() => button.Count == 2 && button.IsEffectivelyEnabled);
            await Task.Delay(300); Snapshot(window, "filtry-dokumenty");
            var period = model.Documents!.Period.Value;
            Click(window, "DocumentsClearFiltersButton");
            await Until(() => button.Count == 0 && model.DocumentFilters.Length == 0);
            Assert.Equal(period, model.Documents.Period.Value);
            model.CloseDocumentArea();
            await model.OpenDeclarations(); await Shown<TableFiltersButton>(window, "DeclarationsClearFiltersButton"); await Task.Delay(300);
            Snapshot(window, "filtry-deklaracje");
        });
    }
}
