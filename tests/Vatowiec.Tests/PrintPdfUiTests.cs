using Avalonia.Automation;
using Avalonia.Controls;
using Avalonia.Interactivity;
using Avalonia.VisualTree;
using Vatowiec.Core.Infrastructure.Printing;
using Vatowiec.Desktop.Services;
using Vatowiec.SharedContracts;
using static Vatowiec.Tests.InstallationSecurityUiTests;

namespace Vatowiec.Tests;

// ADR-111: księga zapisana do PDF prawdziwą przeglądarką z prawdziwego okna (VATOWIEC_REAL_UI=1, osobny przebieg).
public sealed partial class DesktopTests
{
    [RealSecurityUiFact]
    public Task PrintToPdf_InRealWindow()
    {
        var root = Path.Combine(Path.GetTempPath(), "vatowiec-pdf-" + Guid.NewGuid().ToString("N"));
        var opened = new List<string>();
        var api = new PrintPdfTests.PrintingApi
        {
            AdditionalPermissions = ["ViewDocuments", "EditDocuments"],
            KpirRows = [new(1, 7, new KpirEntryDraft(202611, new(2026, 11, 2), ProofNumber: "FV 1/2026", CounterpartyName: "Dane fikcyjne", Description: "Usługa", SalesRevenue: 12345.67m), "v1", 1, "FS")]
        };
        return InRealWindow(api, "operator", async (window, model) =>
        {
            ReportFolders.DocumentsRootForTests.Value = root;
            model.FileOpener = path => { opened.Add(path); return Task.CompletedTask; };
            model.SelectedCompany = model.Companies[0]; await model.OpenCompany();
            await model.OpenKpir();
            var print = await Shown<Button>(window, "KpirPrint");
            print.Command!.Execute(null); // jak kliknięcie: samo zdarzenie nie uruchamia polecenia przycisku
            for (var i = 0; i < 300 && !model.CanOpenPrinted; i++) await Task.Delay(100);
            Assert.True(model.PrintedPath?.StartsWith(root, StringComparison.Ordinal) == true && model.PrintedPath.EndsWith(".pdf", StringComparison.Ordinal), model.Message);
            Assert.Empty(opened);
            var open = await Shown<Button>(window, "OpenPrinted");
            Snapshot(window, "wydruk-pdf");
            open.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
            await Task.Delay(200);
            Assert.Equal([model.PrintedPath!], opened);
            Assert.Equal("%PDF-", System.Text.Encoding.ASCII.GetString(await File.ReadAllBytesAsync(opened[0]), 0, 5));
            Directory.Delete(root, true);
        });
    }

    private sealed partial class FakeApi
    {
        public PrintFooterSetting Footer = new(true, true, true);
        public Task<PrintTemplateSummary[]> PrintTemplates() => Task.FromResult(PrintKinds.All.Select(x => new PrintTemplateSummary(x.Code, x.Name, x.Description, false, null, null)).ToArray());
        public Task<PrintTemplateResponse> PrintTemplate(string code) => Task.FromResult(PrintKinds.Find(code) is { } x
            ? new PrintTemplateResponse(code, x.Name, x.Description, x.Variables, x.DefaultTemplate, x.DefaultTemplate, false, null, null, null) : throw new NotSupportedException());
        public Task<PrintFooterSetting> PrintFooter() => Task.FromResult(Footer);
        public Task<PrintFooterSetting> SavePrintFooter(PrintFooterSetting value) =>
            Task.FromResult(Footer = Footer with { Program = value.Program ?? Footer.Program, Date = value.Date ?? Footer.Date });
    }
}
