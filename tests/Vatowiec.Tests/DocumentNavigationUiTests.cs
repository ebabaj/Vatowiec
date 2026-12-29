using Vatowiec.Desktop;
using Vatowiec.SharedContracts;
using static Vatowiec.Tests.InstallationSecurityUiTests;

namespace Vatowiec.Tests;

// ADR-092 §11.28: przechodzenie po dokumentach w prawdziwym oknie (VATOWIEC_REAL_UI=1, osobny przebieg). Zachowanie sprawdza też DocumentWindowChecks.
public sealed partial class DesktopTests
{
    [RealSecurityUiFact]
    public Task DocumentForm_PreviousAndNext_InRealWindow()
    {
        DocumentListItem Item(int id) => new(id, 1, "FS", "Sale", $"FV {id}/2026", null, new(2026, 11, id), null, "PLN", 100m * id, null, null, 1, "Dane fikcyjne", "AAAAAAAAAAE=");
        var api = new WorkspaceTestApi { AdditionalPermissions = ["ViewDocuments", "EditDocuments"], DocumentList = [Item(1), Item(2), Item(3)] };
        return InRealWindow(api, "operator", async (window, model) =>
        {
            model.SelectedCompany = model.Companies[0]; await model.OpenCompany();
            await model.OpenDocuments();
            var screen = model.Documents!;
            screen.Selected = screen.Rows[0]; await screen.Open();
            await Task.Delay(400); Snapshot(window, "dokument-pierwszy");
            Click(window, "NextDocument");
            await Until(() => screen.Editor?.Response?.Id == 2 && screen.CanGoPrevious && screen.CanGoNext);
            await Task.Delay(300); Snapshot(window, "dokument-drugi");
            Click(window, "CloseDocument");
            await Until(() => !screen.IsEditing && screen.Selected?.Id == 2);
            await Task.Delay(400); Snapshot(window, "dokument-lista");
        });
    }
}
