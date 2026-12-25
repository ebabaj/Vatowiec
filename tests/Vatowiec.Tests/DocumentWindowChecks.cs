using Avalonia;
using Avalonia.Automation;
using Avalonia.Controls;
using Avalonia.Headless;
using Avalonia.Input;
using Avalonia.Threading;
using Avalonia.VisualTree;
using Vatowiec.Desktop;
using Vatowiec.Desktop.ViewModels;
using Vatowiec.SharedContracts;

namespace Vatowiec.Tests;

// Przegląd 2026-12-24 (E1, E2, E5): okno główne z ekranem Dokumenty w trybie bez ekranu — edycja szczegółów pod listą i listy
// wyboru formularza. Wywołuje je DesktopStartupSmokeTests (Avalonia uruchamia się raz na proces). Dane fikcyjne.
internal static class DocumentWindowChecks
{
    private static async Task Settle(int milliseconds = 60)
    {
        Dispatcher.UIThread.RunJobs(); await Task.Delay(milliseconds); Dispatcher.UIThread.RunJobs();
    }

    private static DocumentListItem Item(int id) => new(id, 1, "FS", "Sale", $"FV {id}/2026", null, new(2026, 11, 2), null, "PLN", 123m, null, null, 1, "Dane fikcyjne", "AAAAAAAAAAE=");

    private static async Task InWindow(Func<MainWindow, MainViewModel, WorkspaceTestApi, Task> check)
    {
        var api = new WorkspaceTestApi
        {
            AdditionalPermissions = ["ViewDocuments", "EditDocuments"],
            DocumentList = [Item(7), Item(9)],
            OpenedDocument = new DocumentResponse(7, WorkspaceTestApi.A, new DocumentData(new DocumentHeaderData(1, Number: "FV 7/2026", IssueDate: new(2026, 11, 2), SaleDate: new(2026, 11, 1), CurrencyCode: "PLN"),
                Lines: [new(1, Name: "Usługa A", NetAmount: 60m, VatAmount: 13.8m, VatRateId: 1), new(2, Name: "Usługa B", NetAmount: 40m, VatAmount: 9.2m, VatRateId: 1)],
                Descriptions: [new(1, 1, "Klucz", "Opis drugiej pozycji")]), null, DateTimeOffset.UtcNow, DateTimeOffset.UtcNow, "AAAAAAAAAAE=")
            { LineIds = [71, 72] }
        };
        var delay = DocumentDetailsViewModel.Delay;
        DocumentDetailsViewModel.Delay = TimeSpan.FromMilliseconds(20);
        using var model = new MainViewModel(_ => api) { UserName = "fixture" };
        var window = new MainWindow(model) { Width = 1700, Height = 1000 };
        try
        {
            window.Show(); await Settle();
            await model.Login("memory-only"); model.SelectedCompany = model.Companies[0]; await model.OpenCompany(); await Settle();
            await model.OpenDocuments(); await Settle();
            await check(window, model, api);
        }
        finally
        {
            DocumentDetailsViewModel.Delay = delay;
            window.Close();
            if (model.DiscardPrompt) model.ConfirmDiscard();
            await Settle();
        }
    }

    // Zgłoszenie właściciela 2026-12-25: zapamiętany rejestr zakupu — pole wyboru pokazywało „Cała sprzedaż”, a tabela zakup.
    internal static Task RememberedVatRegisterIsShown() => InWindow(async (window, model, api) =>
    {
        foreach (var code in new[] { "Purchase", "Sale:1", "Purchase:5", "Sale" })
        {
            if (code == "Purchase") api.MoreRegisters = [new(5, new() { ["Code"] = "ZAKUP", ["Name"] = "Zakup (100%)", ["Kind"] = "Purchase", ["IsActive"] = "true" }, "AAAAAAAAAAE=")];
            await model.OpenVatRegisters(); await Settle();
            model.VatRegisters!.Register = model.VatRegisters.Registers.Single(x => x.Code == code); await Settle();
            model.CloseDocumentArea(); await Settle();
            // Lista rejestrów przychodzi dopiero po narysowaniu ekranu, jak z prawdziwego serwera.
            api.DictionaryDelay = TimeSpan.FromMilliseconds(80);
            var opening = model.OpenVatRegisters(); await Settle(20);
            await opening; api.DictionaryDelay = null; await Settle();
            var box = window.GetVisualDescendants().OfType<ComboBox>().Single(x => AutomationProperties.GetAutomationId(x) == "VatRegisterChoice");
            Assert.Equal(code, model.VatRegisters!.Register.Code);
            Assert.Equal(model.VatRegisters.Register.Label, (box.SelectedItem as TextChoice)?.Label);
            Assert.DoesNotContain("Trwa inna operacja", model.Message);
        }
        // Wybór w trakcie odczytu jest odrzucony — pole wraca do rejestru, który pokazuje tabela.
        api.DictionaryDelay = TimeSpan.FromMilliseconds(400);
        var busy = model.VatRegisters!.Load(); await Settle(20);
        var choice = window.GetVisualDescendants().OfType<ComboBox>().Single(x => AutomationProperties.GetAutomationId(x) == "VatRegisterChoice");
        choice.SelectedItem = model.VatRegisters.Registers.Single(x => x.Code == "Purchase"); await Settle(20);
        Assert.Contains("Trwa inna operacja", model.Message);
        Assert.Equal("Sale", (choice.SelectedItem as TextChoice)?.Code);
        await busy; api.DictionaryDelay = null; await Settle();
        Assert.Equal(model.VatRegisters.Register.Code, (choice.SelectedItem as TextChoice)?.Code);
    });

    private static ListBox List(Window window, string id) => window.GetVisualDescendants().OfType<ListBox>().Single(x => AutomationProperties.GetAutomationId(x) == id);

    private static async Task Press(Window window, Key key)
    {
        window.KeyPress(key, RawInputModifiers.None, PhysicalKey.None, null); window.KeyRelease(key, RawInputModifiers.None, PhysicalKey.None, null); await Settle();
    }

    private static async Task Click(Window window, Control target)
    {
        var at = target.TranslatePoint(new Point(30, target.Bounds.Height / 2), window)!.Value;
        window.MouseDown(at, MouseButton.Left); window.MouseUp(at, MouseButton.Left); await Settle();
    }

    private static async Task<ListBox> EditFirstDate(Window window, DocumentsViewModel screen)
    {
        screen.Selected = screen.Rows[0]; await Settle(150); await screen.Details.Loading; await Settle();
        var lines = List(window, "DocumentDetailLines");
        lines.SelectedIndex = 0;
        lines.FindAncestorOfType<ConfigurableTable>()!.CurrentColumn = "LineSaleDate";
        lines.ContainerFromIndex(0)!.Focus(); await Settle();
        await Press(window, Key.F2);
        Assert.NotNull(lines.ContainerFromIndex(0)!.GetVisualDescendants().OfType<TableCells>().Single().Editor);
        return lines;
    }

    // E2: F2 i Enter na pustej dacie pozycji niczego nie zapisują.
    public static Task EmptyLineDateStaysEmpty() => InWindow(async (window, model, api) =>
    {
        await EditFirstDate(window, model.Documents!);
        await Press(window, Key.Enter);
        Assert.Empty(api.DocumentPatches);
    });

    // E1: wartość wpisana w szczegółach zapisuje się po kliknięciu innego dokumentu.
    public static Task TypedDateIsSavedWhenAnotherDocumentIsClicked() => InWindow(async (window, model, api) =>
    {
        var lines = await EditFirstDate(window, model.Documents!);
        window.KeyTextInput("15.11.2026"); await Settle();
        var list = window.GetVisualDescendants().OfType<ListBox>().Single(x => x.ItemsSource == (System.Collections.IEnumerable)model.Documents!.Rows);
        await Click(window, list.ContainerFromIndex(1)!); await Settle(150);
        Assert.Equal(9, model.Documents!.Selected?.Id);
        var sent = Assert.Single(api.DocumentPatches);
        Assert.Equal(("Line.LineSaleDate", "2026-11-15", (int?)1), (sent.Changes[0].Field, sent.Changes[0].Value, sent.Changes[0].Line));
    });

    // E5: dodanie pozycji nie kasuje przypisania opisu do pozycji.
    public static Task AddedLineKeepsDescriptionAssignment() => InWindow(async (window, model, _) =>
    {
        var screen = model.Documents!;
        await screen.OpenId(7); await Settle();
        var editor = screen.Editor!;
        Assert.Equal(1, editor.Descriptions[0].Line.Id);
        var tabs = window.GetVisualDescendants().OfType<TabControl>().Single(x => x.IsEffectivelyVisible && x.Items.OfType<TabItem>().Any(t => (t.Header as string) == "Opisy"));
        tabs.SelectedItem = tabs.Items.OfType<TabItem>().Single(t => (t.Header as string) == "Opisy"); await Settle();
        Assert.Equal(1, editor.Descriptions[0].Line.Id);
        tabs.SelectedIndex = 0; await Settle();
        editor.AddLine(); await Settle();
        Assert.Equal(1, editor.Descriptions[0].Line.Id);
        tabs.SelectedItem = tabs.Items.OfType<TabItem>().Single(t => (t.Header as string) == "Opisy"); await Settle();
        editor.AddLine(); await Settle();
        Assert.Equal(1, editor.Descriptions[0].Line.Id);
    });

    // ADR-092 §11.19: „Nowy dokument” dodaje wiersz na górze tabeli, a cały dokument da się wpisać klawiaturą bez formularza.
    public static Task NewDocumentIsTypedInTableRow() => InWindow(async (window, model, api) =>
    {
        api.KeepNewDocuments = true;
        var screen = model.Documents!;
        var button = window.GetVisualDescendants().OfType<Button>().Single(x => AutomationProperties.GetAutomationId(x) == "NewDocument" && x.IsEffectivelyVisible);
        await Click(window, button); await Settle(200);
        Assert.False(screen.IsEditing);
        Assert.Equal((8, 8), (screen.Rows[0].Id, screen.Selected?.Id));
        Assert.Equal(0, Assert.Single(Assert.Single(api.SavedDocuments).Data.Parties!).ContractorId);
        var list = window.GetVisualDescendants().OfType<ListBox>().Single(x => x.ItemsSource == (System.Collections.IEnumerable)screen.Rows);
        var table = list.FindAncestorOfType<ConfigurableTable>()!;
        Assert.Equal("Number", table.CurrentColumn);
        async Task Enter(string column, string text)
        {
            for (var i = 0; table.CurrentColumn != column; i++) { Assert.True(i < 12, $"Tab nie doszedł do {column}, jest {table.CurrentColumn}"); await Press(window, Key.Tab); }
            window.KeyTextInput(text); await Settle(40);
            await Press(window, Key.Tab); await Settle(80);
        }
        await Enter("Number", "FV/12");
        await Enter("IssueDate", "05.12.2026");
        await Enter("NetTotal", "100");
        await Enter("VatTotal", "23");
        Assert.Equal(["Number", "IssueDate", "NetTotal", "VatTotal"], api.DocumentPatches.Select(x => x.Changes[0].Field));
        var row = screen.Rows[0];
        Assert.Equal((8, "FV/12", new DateOnly(2026, 12, 5), 100m, 23m, 123m), (row.Id, row.Number, row.IssueDate!.Value, row.NetTotal, row.VatTotal, row.TotalAmount));
        Assert.DoesNotContain(screen.CellStates.Values, x => x.Kind is "Error" or "Conflict" or "Validation");
    });

    // ADR-092 §11.20: pusta firma — pulpit pokazuje pierwsze kroki, a przycisk kliknięty myszą prowadzi do celu.
    public static Task EmptyCompanyShowsFirstSteps() => InWindow(async (window, model, api) =>
    {
        api.KeepNewDocuments = true; api.DocumentList = []; api.DocumentCount = new(0, 0);
        api.TaxSettingsData = new(WorkspaceTestApi.A, null, null, null, null, null, "AAAAAAAAAAE=", true);
        model.CloseDocumentArea(); await Settle(200);
        Assert.True(model.IsDashboard);
        Button[] Buttons() => [.. window.GetVisualDescendants().OfType<Button>().Where(x => x.IsEffectivelyVisible && x.DataContext is CompanyStartAction)];
        Assert.Equal(["StartTaxForm", "StartIncomeTaxOffice", "StartVat", "StartAddDocument", "StartKsef"], Buttons().Select(AutomationProperties.GetAutomationId).Take(5));
        Assert.Equal("StartTaxForm", AutomationProperties.GetAutomationId(Assert.Single(Buttons(), x => x.Classes.Contains("primary"))));
        await Click(window, Buttons().Single(x => AutomationProperties.GetAutomationId(x) == "StartAddDocument")); await Settle(300);
        Assert.False(model.IsDashboard);
        Assert.Single(api.SavedDocuments);
        Assert.Single(model.Documents!.Rows);
    });

    // Zgłoszenie właściciela 2026-12-25: kontrahent wybrany myszą albo klawiaturą z listy podpowiedzi jest kontrahentem dokumentu.
    public static async Task CounterpartyIsTakenFromSuggestions()
    {
        foreach (var way in new[] { "mysz", "Enter", "Tab", "klik obok" })
            await InWindow(async (window, model, _) =>
            {
                var screen = model.Documents!;
                screen.New(); await Settle(150);
                var editor = screen.Editor!;
                // Własna firma jest drugą stroną od razu, a pusty szkic nie pyta o porzucenie.
                Assert.True((editor.IsPurchase ? editor.Buyer : editor.Seller).IsOwnCompany); Assert.False(editor.IsDirty);
                var box = window.GetVisualDescendants().OfType<AutoCompleteBox>().Single(x => AutomationProperties.GetAutomationId(x) == "DocumentCounterparty");
                box.GetVisualDescendants().OfType<TextBox>().First().Focus(); await Settle();
                foreach (var letter in "fikc") { window.KeyTextInput(letter.ToString()); await Settle(20); }
                await Settle(500);
                Assert.True(box.IsDropDownOpen, way);
                if (way == "mysz")
                {
                    var popup = box.GetVisualDescendants().OfType<Avalonia.Controls.Primitives.Popup>().Single();
                    var row = popup.Child!.GetVisualDescendants().OfType<ListBoxItem>().First();
                    var top = TopLevel.GetTopLevel(row)!;
                    var at = row.TranslatePoint(new Point(20, row.Bounds.Height / 2), top)!.Value;
                    top.MouseDown(at, MouseButton.Left); top.MouseUp(at, MouseButton.Left); await Settle(200);
                }
                else
                {
                    await Press(window, Key.Down);
                    if (way == "klik obok") { window.GetVisualDescendants().OfType<TextBox>().First(x => x.Name == "DocumentNumberInput").Focus(); await Settle(); }
                    else await Press(window, way == "Enter" ? Key.Enter : Key.Tab);
                    await Settle(200);
                }
                Assert.Equal((way, false, 1), (way, editor.IsCounterpartyPending, editor.CounterpartyId ?? -1));
                Assert.True((editor.IsPurchase ? editor.Seller : editor.Buyer).HasContractor, way);
            });
    }

    // Zgłoszenie właściciela 2026-12-25: po przełączeniu firmy z menu wszystkie pozycje menu były niedostępne.
    public static Task SwitchedCompanyKeepsMenu() => InWindow(async (window, model, _) =>
    {
        foreach (var company in new[] { WorkspaceTestApi.B, WorkspaceTestApi.A })
        {
            await model.LoadMenuCompanies(); await model.SwitchCompany(company); await Settle(150);
            Assert.Equal(company, model.SelectedCompany?.CompanyId);
            Assert.True(model.CanViewDocuments); Assert.True(model.CanViewContractors);
            Assert.True(window.GetVisualDescendants().OfType<Button>().Single(x => AutomationProperties.GetAutomationId(x) == "MenuDocuments").IsEnabled);
        }
    });
}
