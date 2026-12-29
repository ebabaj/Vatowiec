using Avalonia.Controls;
using Vatowiec.SharedContracts;
using static Vatowiec.Tests.InstallationSecurityUiTests;

namespace Vatowiec.Tests;

// ADR-082 §11: zestawienie sum KPiR w prawdziwym oknie (VATOWIEC_REAL_UI=1, osobny przebieg) — szerokie i najwęższe okno.
public sealed partial class DesktopTests
{
    [RealSecurityUiFact]
    public Task KpirSums_InRealWindow()
    {
        var api = new WorkspaceTestApi
        {
            AdditionalPermissions = ["ViewDocuments", "EditDocuments"],
            KpirRows = [new(1, 7, new KpirEntryDraft(202611, new(2026, 11, 2), ProofNumber: "FV 1/2026", CounterpartyName: "Dane fikcyjne", Description: "Usługa", SalesRevenue: 12345.67m), "v1", 1, "FS")],
            KpirSums = (KpirSummaryTests.Month with { FreeAmount = 0, ResearchAmount = 0, OtherRevenue = 0 }, KpirSummaryTests.Year with { FreeAmount = 0, ResearchAmount = 0 })
        };
        return InRealWindow(api, "operator", async (window, model) =>
        {
            model.SelectedCompany = model.Companies[0]; await model.OpenCompany();
            await model.OpenKpir();
            foreach (var (width, height) in new[] { (1440, 900), (1366, 768), (1100, 700), (900, 600) })
            {
                (window.WindowState, window.Width, window.Height) = (WindowState.Normal, width, height);
                await Task.Delay(500); Snapshot(window, $"kpir-sumy-{width}");
            }
        });
    }
}
