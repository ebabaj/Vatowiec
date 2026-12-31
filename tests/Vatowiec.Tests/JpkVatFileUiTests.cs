using Avalonia.Controls;
using Vatowiec.Desktop.ViewModels;
using static Vatowiec.Tests.InstallationSecurityUiTests;

namespace Vatowiec.Tests;

// ADR-075 §13: terminy zwrotu według miesiąca pliku w prawdziwym oknie (VATOWIEC_REAL_UI=1, osobny przebieg) — wybór nie ginie po przeliczeniu.
public sealed partial class DesktopTests
{
    [RealSecurityUiFact]
    public Task JpkVatFile_RefundTermFollowsMonth_InRealWindow()
    {
        var api = new WorkspaceTestApi { AdditionalPermissions = ["ViewDocuments", "EditDocuments"] };
        return InRealWindow(api, "operator", async (window, model) =>
        {
            model.SelectedCompany = model.Companies[0]; await model.OpenCompany();
            await model.OpenJpkVat();
            var month = await Shown<TextBox>(window, "JpkVatMonth");
            month.Text = "2026-01";
            await model.JpkVat!.Load();
            var terms = await Shown<ComboBox>(window, "JpkVatRefundTerm");
            string Codes() => string.Join(" ", terms.Items.Cast<JpkVatRefundTerm>().Select(x => x.Code ?? "—"));
            Assert.Equal("— P_540 P_55 P_56 P_560 P_57 P_58", Codes());
            terms.SelectedItem = terms.Items.Cast<JpkVatRefundTerm>().Single(x => x.Code == "P_57");
            Find<TextBox>(window, "JpkVatP54").Text = "50";
            await model.JpkVat.Recalculate();
            await Task.Delay(200);
            Assert.Equal(("P_57", "P_57"), (model.JpkVat.RefundTerm.Code, (terms.SelectedItem as JpkVatRefundTerm)?.Code));
            terms.BringIntoView(); await Task.Delay(200); Snapshot(window, "jpk-termin-60-dni");
            month.Text = "2026-02";
            await model.JpkVat.Load();
            await Task.Delay(200);
            Assert.Equal("— P_540 P_55 P_56 P_560 P_58", Codes());
            Assert.Null(model.JpkVat.RefundTerm.Code);
            Assert.Equal("—", (terms.SelectedItem as JpkVatRefundTerm)?.Label);
            // Termin znany obu wzorom zostaje wybrany i widoczny po zmianie miesiąca.
            terms.SelectedItem = terms.Items.Cast<JpkVatRefundTerm>().Single(x => x.Code == "P_58");
            month.Text = "2026-01";
            await Task.Delay(200);
            Assert.Equal(("P_58", "P_58"), (model.JpkVat.RefundTerm.Code, (terms.SelectedItem as JpkVatRefundTerm)?.Code));
        });
    }
}
