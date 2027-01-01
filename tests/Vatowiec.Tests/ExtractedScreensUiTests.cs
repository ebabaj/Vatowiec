using Avalonia;
using Avalonia.Automation;
using Avalonia.Controls;
using Avalonia.Controls.ApplicationLifetimes;
using Avalonia.Threading;
using Avalonia.VisualTree;
using Vatowiec.Desktop;
using Vatowiec.Desktop.Services;
using Vatowiec.Desktop.ViewModels;
using Vatowiec.SharedContracts;
using static Vatowiec.Tests.InstallationSecurityUiTests;

namespace Vatowiec.Tests;

// Stabilizacja 3 (§12): ekrany wydzielone z MainViewModel w prawdziwym oknie — wiązania AXAML z modelami ekranów
// (DataContext sekcji, $parent[Window], listy x:Static). Uruchamiane z VATOWIEC_REAL_UI=1, każdy test osobno.
public sealed partial class DesktopTests
{
    // §12 krok 5: przypomnienie i ekran kopii — model kopii firmy.
    [RealSecurityUiFact]
    public Task Backups_ReminderAndScreen_BindToCompanyBackupsModel_InRealWindow()
    {
        var api = new FakeApi { BackupData = Status(A, reminderDue: true, canManage: true) };
        return InRealWindow(api, "operator", async (window, model) =>
        {
            model.SelectedCompany = model.Companies[0]; await model.OpenCompany();
            var reminder = Find<Border>(window, "DashboardBackupReminder");
            await Until(() => reminder.IsEffectivelyVisible);
            Assert.Contains(reminder.GetVisualDescendants().OfType<TextBlock>(), x => x.Text == model.CompanyBackups!.BackupReminderText);

            await model.OpenCompanyBackups();
            var last = await Shown<TextBlock>(window, "LastBackup");
            Assert.Equal("Ta firma nie ma jeszcze żadnej kopii.", last.Text);
            Assert.False(reminder.IsEffectivelyVisible);
            var frequency = Find<ComboBox>(window, "BackupFrequency");
            Assert.Equal(4, frequency.ItemCount); Assert.Equal(3, frequency.SelectedIndex);
            Assert.False(Find<Button>(window, "SaveBackupSchedule").IsEffectivelyEnabled);
            frequency.SelectedIndex = 1;
            Assert.Equal(1, model.CompanyBackups!.BackupFrequencyIndex);
            Click(window, "SaveBackupSchedule");
            await Until(() => api.ScheduleWrites.Count == 1);
            Assert.Equal("Daily", api.ScheduleWrites[0].Frequency);
            Click(window, "CloseCompanyBackups");
            await Until(() => model.IsDashboard);
        });
    }

    // ADR-091 §10: ekran kopii na jednym komputerze i w sieci oraz przejście do odtwarzania w przewiniętym ekranie „Firmy”.
    [RealSecurityUiFact]
    public Task Backups_OnOneComputer_ShowLocalTexts_AndLeadToRestore_InRealWindow() => BackupsScreen(local: true);
    [RealSecurityUiFact]
    public Task Backups_InNetwork_ShowServerTexts_AndLeadToRestore_InRealWindow() => BackupsScreen(local: false);

    private static Task BackupsScreen(bool local)
    {
        var root = Path.Combine(Path.GetTempPath(), "vatowiec-kopie-" + Guid.NewGuid().ToString("N"));
        var api = new FakeApi
        {
            InstallationAdmin = true,
            BackupData = Status(A, reminderDue: true, canManage: true),
            RestoreSourceData = [new("Backup", 7, A, "Firma fikcyjna", null, new(2026, 12, 28, 20, 15, 0, TimeSpan.Zero), 6_000_000, "Regular", true)]
        };
        var tag = local ? "komputer" : "siec";
        return InRealWindow(api, "installation-admin", async (window, model) =>
        {
            try
            {
                window.Width = 1366; window.Height = 768;
                model.SelectedCompany = model.Companies[0]; await model.OpenCompany(); await model.OpenCompanyBackups();
                var create = await Shown<Button>(window, "RequestCompanyBackup");
                Assert.Equal(local ? "Utwórz lokalną kopię zapasową" : "Utwórz kopię na serwerze", create.Content);
                Assert.Equal(local, Find<Border>(window, "LocalBackupInfo").IsEffectivelyVisible);
                Assert.Equal(local, Find<Button>(window, "OpenBackupFolder").IsEffectivelyVisible);
                var mode = Find<ComboBox>(window, "BackupMode");
                mode.SelectedIndex = 1;
                Assert.Equal(1, model.CompanyBackups!.BackupModeIndex); Assert.Equal(1, mode.SelectedIndex); // odświeżenie nie kasuje wyboru
                await Until(() => Find<ComboBox>(window, "BackupHour").IsEffectivelyVisible);
                Snapshot(window, "kopie-" + tag);
                if (local)
                {
                    var opened = new List<string>(); DeclarationsViewModel.LauncherForTests.Value = opened.Add;
                    Click(window, "OpenBackupFolder");
                    Assert.Equal(root, Assert.Single(opened));
                }
                Click(window, "OpenRestore");
                var section = await Shown<StackPanel>(window, "RestoreSection");
                await Until(() => section.TranslatePoint(new Point(0, 0), window) is { } place && place.Y >= 0 && place.Y + section.Bounds.Height <= window.Bounds.Height);
                Assert.Equal(local, window.GetVisualDescendants().OfType<Button>().Any(x => AutomationProperties.GetAutomationId(x) == "OpenImportFolder" && x.IsEffectivelyVisible));
                Snapshot(window, "odtwarzanie-" + tag);
                Click(window, "CloseGusSettings");
                await Until(() => model.IsCompanyBackupsScreen);
            }
            finally { DeclarationsViewModel.LauncherForTests.Value = null; if (Directory.Exists(root)) Directory.Delete(root, true); }
        }, local ? new(root) : null);
    }

    // §12 krok 7: Ustawienia instalacji — wybór usługi, edytor środowiska, stan i klucz GUS.
    [RealSecurityUiFact]
    public Task InstallationSettings_BindToInstallationSettingsModel_InRealWindow()
    {
        var api = new FakeApi { InstallationAdmin = true };
        return InRealWindow(api, "installation-admin", async (window, model) =>
        {
            await model.OpenGusSettings();
            var status = await Shown<TextBlock>(window, "GusStatus");
            Assert.Equal("Nie skonfigurowano", status.Text);
            Find<Expander>(window, "RegistryAddresses").IsExpanded = true;
            await Shown<TextBox>(window, "RegistryTestUrl");
            Assert.Equal(model.InstallationSettings!.RegistrySettingsEditor!.TestUrl, Find<TextBox>(window, "RegistryTestUrl").Text);
            Assert.Equal("GUS", model.InstallationSettings!.RegistrySettingsEditor!.Source);
            Click(window, "OpenMf");
            Assert.Equal("MF", model.InstallationSettings!.RegistrySettingsEditor!.Source);
            await Until(() => Find<TextBox>(window, "RegistryTestWl2Url").IsEffectivelyVisible && !status.IsEffectivelyVisible);
            Snapshot(window, "ustawienia-mf");
            Click(window, "OpenGus");
            await Until(() => status.IsEffectivelyVisible);
            Assert.False(Find<Button>(window, "SaveGusKey").IsEffectivelyEnabled);
            Find<TextBox>(window, "GusKey").Text = "fake-key";
            // Wpisany klucz to niezapisana zmiana: przejście dalej pyta, a po zgodzie pole jest puste.
            Click(window, "OpenVies"); Assert.True(model.DiscardPrompt); model.KeepEditing();
            Assert.Equal("fake-key", Find<TextBox>(window, "GusKey").Text);
            Click(window, "OpenVies"); model.ConfirmDiscard();
            await Until(() => model.InstallationSection == InstallationSections.Vies && string.IsNullOrEmpty(Find<TextBox>(window, "GusKey").Text));
            Click(window, "OpenGus"); await Until(() => status.IsEffectivelyVisible);
            Find<TextBox>(window, "GusKey").Text = "fake-key";
            Click(window, "SaveGusKey");
            await Until(() => api.GusSaves == 1 && status.Text == "Skonfigurowano");
            Snapshot(window, "ustawienia-gus");
            foreach (var section in new[] { "OpenCompanyOperations", "OpenRestoreSection", "OpenDeleteCompany", "OpenPasswordPolicy", "OpenServerCertificate", "OpenJpkGateway", "OpenSmsFly", "OpenExchangeRates" })
            {
                Click(window, section);
                await Until(() => !model.IsBusy && InstallationSections.Of(model.InstallationSection).AutomationId == section);
                await Task.Delay(150);
                Snapshot(window, "ustawienia-" + section);
            }
            Click(window, "OpenPrintTemplates"); await Until(() => !model.IsBusy && model.IsPrintTemplatesScreen);
            // ADR-111 §9: dwa niezależne pola stopki, zapis od razu, bez „Zapisz szablon”.
            var (program, date) = (await Shown<CheckBox>(window, "PrintFooterProgram"), await Shown<CheckBox>(window, "PrintFooterDate"));
            Assert.True(program.IsChecked); Assert.True(date.IsChecked);
            program.IsChecked = false; program.RaiseEvent(new Avalonia.Interactivity.RoutedEventArgs(Button.ClickEvent));
            await Until(() => !model.IsBusy && api.Footer is { Program: false, Date: true } && model.Message.Contains("bez nazwy programu") && program.IsChecked == false && date.IsChecked == true);
            Assert.False(model.HasUnsavedChanges);
            Snapshot(window, "wydruki-stopka");
            model.ClosePrintTemplates(); await Until(() => model.IsScreenSection && Find<Button>(window, "OpenPrintTemplates").Classes.Contains("selected"));
            Snapshot(window, "ustawienia-wydruki");
            Click(window, "CloseGusSettings");
            await Until(() => model.InstallationSettings == null);
        });
    }

    // §12 krok 8: Ustawienia firmy → połączenia (DataPort, KSeF).
    [RealSecurityUiFact]
    public Task CompanySettings_BindToCompanyIntegrationsModel_InRealWindow()
    {
        var api = new FakeApi { Permissions = ["ViewProfile", "ManageCompanyIntegrations", "ViewExchangeRates", "ManageCurrencies"] };
        return InRealWindow(api, "operator", async (window, model) =>
        {
            model.SelectedCompany = model.Companies[0]; await model.OpenCompany();
            await model.OpenDataPortSettings();
            // ADR-110 §5: Waluty otwierają się obok listy działów, a z listy przechodzi się dalej.
            Button Section(string id) => window.GetVisualDescendants().OfType<Button>().Single(x => x.IsEffectivelyVisible && Avalonia.Automation.AutomationProperties.GetAutomationId(x) == id);
            await Shown<Button>(window, "OpenCompanyCurrencies"); Section("OpenCompanyCurrencies").Focus(); Section("OpenCompanyCurrencies").Command!.Execute(null);
            await Until(() => model.IsCompanyCurrencies && !model.IsBusy); await Task.Delay(200);
            Assert.Contains("selected", Section("OpenCompanyCurrencies").Classes); Assert.NotNull(window.FocusManager!.GetFocusedElement());
            Snapshot(window, "firma-waluty");
            Section("OpenDataPortSection").Command!.Execute(null);
            await Until(() => model.IsDataPortPart && !model.IsBusy);
            var status = await Shown<TextBlock>(window, "DataPortStatus");
            Assert.Equal("Nie skonfigurowano", status.Text);
            Find<TextBox>(window, "DataPortKey").Text = "klucz-fikcyjny";
            await Until(() => Find<Button>(window, "SaveDataPortKey").IsEffectivelyEnabled);
            // Wpisany klucz też jest zmianą: przejście dalej pyta, a porzucenie czyści pole.
            Click(window, "OpenKsefSettings"); await Until(() => model.DiscardPrompt);
            model.ConfirmDiscard(); await Until(() => model.CompanySection == CompanySections.Ksef);
            Assert.Equal(0, api.KeySaves); Assert.True(string.IsNullOrEmpty(Find<TextBox>(window, "DataPortKey").Text));
            await Shown<TextBlock>(window, "KsefSettingsStatus");
            Assert.Contains(window.GetVisualDescendants().OfType<TextBlock>(), x => x.IsEffectivelyVisible && x.Text == model.CurrentCompany);
            Assert.Contains("Brak certyfikatu i tokenu KSeF", Find<TextBlock>(window, "KsefSettingsStatus").Text);
            var environment = Find<ComboBox>(window, "KsefEnvironment");
            Assert.Equal(3, environment.ItemCount); Assert.Equal(0, environment.SelectedIndex);
            Find<TextBox>(window, "KsefInterval").Text = "30";
            Assert.Equal("30", model.CompanyIntegrations!.KsefInterval);
            Find<TextBox>(window, "KsefToken").Text = "token-fikcyjny";
            Click(window, "SaveKsefSettings");
            await Until(() => api.KsefSaves.Count == 1);
            Assert.Equal(("token-fikcyjny", 30), (api.KsefSaves[0].Token, api.KsefSaves[0].IntervalMinutes));
            await Until(() => Find<TextBlock>(window, "KsefSettingsStatus").Text?.Contains("Token zapisany") == true);
            Assert.True(string.IsNullOrEmpty(Find<TextBox>(window, "KsefToken").Text)); Assert.False(model.HasUnsavedChanges);
            await Until(() => !Find<Button>(window, "SaveKsefSettings").IsEffectivelyEnabled);
            Snapshot(window, "firma-ksef");
            Click(window, "OpenFakturaXlSettings"); await Shown<TextBox>(window, "FakturaXlToken"); Snapshot(window, "firma-fakturaxl");
            Click(window, "OpenDataPortSection"); await Shown<TextBox>(window, "DataPortKey"); Snapshot(window, "firma-dataport");
            Click(window, "CloseCompanySettings");
            await Until(() => model.CompanyIntegrations == null);
        });
    }

    // Uwaga właściciela 2026-12-19 („trochę jest ucięte”): wpis formy opodatkowania mieści się w ustawieniach razem z „Zapisz” i „Usuń”.
    [RealSecurityUiFact]
    public Task TaxYearRow_ButtonsFitAndSave_InRealWindow()
    {
        var tax = new CompanyTaxSettingsDesktopTests.FakeApi();
        var api = new FakeApi { Permissions = ["ViewProfile", "ManageCompanyIntegrations", "ManageCompanyTaxSettings"], Tax = tax };
        return InRealWindow(api, "operator", async (window, model) =>
        {
            model.SelectedCompany = model.Companies[0]; await model.OpenCompany();
            await model.OpenDataPortSettings();
            await Shown<ComboBox>(window, "VatTaxOffice");
            Click(window, "OpenVatDeduction"); await Shown<ItemsControl>(window, "VatDeductionProportions"); Snapshot(window, "firma-odliczanie");
            Click(window, "OpenClosedPeriods"); await Shown<TextBox>(window, "CloseFrom"); Snapshot(window, "firma-okresy");
            Click(window, "OpenTaxOffices"); await Shown<ComboBox>(window, "VatTaxOffice"); Snapshot(window, "firma-urzedy");
            Click(window, "OpenTaxForm"); await Shown<Button>(window, "SaveTaxYear"); Snapshot(window, "firma-forma");
            window.Width = window.MinWidth;
            var save = await Shown<Button>(window, "SaveTaxYear");
            var row = model.TaxSettings.TaxYears[0];
            row.Form = TaxYearRow.Forms.Single(x => x.Code == IncomeTaxForms.LumpSum);
            save.BringIntoView();
            window.UpdateLayout();
            var view = save.GetVisualAncestors().OfType<ScrollViewer>().First();
            foreach (var id in new[] { "SaveTaxYear", "DeleteTaxYear", "TaxYearLumpSumRate" })
            {
                var control = Find<Control>(window, id);
                var right = control.TranslatePoint(new Point(control.Bounds.Width, 0), view)!.Value.X;
                var section = Find<ItemsControl>(window, "TaxYears");
                Assert.True(right <= view.Viewport.Width && right <= section.TranslatePoint(new Point(section.Bounds.Width, 0), view)!.Value.X + 0.5, $"{id}: {right}");
            }
            Snapshot(window, "ustawienia-forma");
            Click(window, "SaveTaxYear");
            await Until(() => tax.TaxYear is not null);
            Assert.Equal((2026, 1, IncomeTaxForms.LumpSum), (tax.TaxYear!.Value.Year, tax.TaxYear.Value.Month, tax.TaxYear.Value.Form));
        });
    }

    // §12 krok 9: karta kontrahenta → Finanse (warunki, limity z etykietą waluty przez $parent[Window], zapis).
    [RealSecurityUiFact]
    public Task ContractorFinance_BindsToFinanceModel_InRealWindow()
    {
        var api = SavedFinanceApi();
        api.FinanceLookupOverride = new([new("PLN", "złoty", true), new("USD", "dolar", false)], [new(1, "TRANSFER", "Przelew", true, "AAAAAAAAAAE=")]);
        api.limitData.Add(new(7, A, 4132, "Sale", "USD", 2500m, true, "AAAAAAAAAAE="));
        return InRealWindow(api, "operator", async (window, model) =>
        {
            model.SelectedCompany = model.Companies[0]; await model.OpenCompany(); await model.NavigateContractors();
            model.SelectedContractor = new(4132, A, "DEMO", "Fikcyjny kontrahent testu wiązań", "PL");
            await model.EditContractor();
            model.Card!.SelectedTab = 5;
            var days = await Shown<TextBox>(window, "TradePaymentDays");
            await Until(() => days.Text == "30");
            Assert.Equal(0, Find<ComboBox>(window, "FinanceDirection").SelectedIndex);
            Assert.Equal("TRANSFER", (Find<ComboBox>(window, "TradePaymentMethod").SelectedItem as Vatowiec.SharedContracts.PaymentMethodResponse)?.Code);
            Assert.True(Find<Button>(window, "RefreshFinance").IsEffectivelyEnabled);
            Assert.DoesNotContain(window.GetVisualDescendants().OfType<TextBlock>(), x => x.IsEffectivelyVisible && x.Text == "Najpierw zapisz nowego kontrahenta w zakładce Dane główne.");
            var limits = Find<ListBox>(window, "CreditLimits");
            await Until(() => limits.GetVisualDescendants().OfType<TextBlock>().Any(x => x.Text == "USD (nieaktywna)"));
            model.Card!.Finance!.FinanceDirectionIndex = 1;
            await Until(() => days.Text == "45" && Find<ComboBox>(window, "FinanceDirection").SelectedIndex == 1);
            days.Text = "60";
            Assert.Equal("60", model.Card!.Finance!.TradeTermsEditor!.Days);
            Click(window, "SaveTradeTerms");
            await Until(() => api.TermWrites.Count == 1);
            Assert.Equal(("Purchase", (int?)60), (api.TermWrites[0].Direction, api.TermWrites[0].Request.Data.PaymentDays));
            model.Card!.SelectedTab = 0;
            await Until(() => model.Card!.Finance == null && !days.IsEffectivelyVisible);
        });
    }

    // §12 krok 10: rdzeń karty kontrahenta — podgląd, tabela pozycji, przejście do edycji w tym samym modelu karty,
    // pole formularza powiązane ze szkicem i zamknięcie z pytaniem o porzucenie zmian.
    [RealSecurityUiFact]
    public Task ContractorCard_BindsToCardModel_InRealWindow()
    {
        var api = new FakeApi
        {
            Permissions = ["ViewProfile", "ViewContractors", "EditContractors"],
            ContractorRow = (company, id) => new(id, company, "KARTA", "Fikcyjny kontrahent karty", "PL", RowVersion: "AAAAAAAAAAE=")
        };
        return InRealWindow(api, "operator", async (window, model) =>
        {
            model.SelectedCompany = model.Companies[0]; await model.OpenCompany(); await model.NavigateContractors();
            model.SelectedContractor = new(41, A, "KARTA", "Fikcyjny kontrahent karty", "PL");
            await model.ShowContractor();
            var card = Assert.IsType<ContractorCardViewModel>(model.Card);
            var heading = await Shown<TextBlock>(window, "CurrentContractor");
            Assert.Equal("Fikcyjny kontrahent karty", heading.Text);
            await Shown<ItemsControl>(window, "ContractorPreview");
            Assert.Equal("KARTA", (await Shown<SelectableTextBlock>(window, "ContractorCardCode")).Text);
            var status = await Shown<TextBlock>(window, "DetailRowsStatus");
            await Until(() => status.Text == "Brak pozycji.");
            // ADR-090: miejsce w zgłoszeniu — karta i zakładka, bez nazwy kontrahenta.
            var report = model.CreateBugReport(fromMessage: false); await report.Load();
            Assert.Contains("KARTOTEKI → Kontrahenci → karta kontrahenta, zakładka „Adresy”", report.Preview.Body);
            Assert.DoesNotContain("Fikcyjny", report.Preview.Body);
            await model.StartContractorEdit();
            Assert.Same(card, model.Card);
            var code = await Shown<TextBox>(window, "ContractorCode");
            Assert.Equal("KARTA", code.Text);
            var name = Find<TextBox>(window, "ContractorName");
            name.Text = "Fikcyjna nowa nazwa";
            Assert.Equal("Fikcyjna nowa nazwa", card.Editor!.Name);
            // ADR-069 §7.3: znacznik dostawcy trafia do zapisu karty.
            var receipt = Find<CheckBox>(window, "ContractorVatByReceipt");
            Assert.False(receipt.IsChecked);
            receipt.IsChecked = true;
            Assert.True(card.Editor.VatByReceipt);
            Assert.True(card.HasCardChanges);
            model.CancelEditor();
            Assert.True(model.DiscardPrompt);
            model.ConfirmDiscard();
            await Until(() => model.Card == null && !code.IsEffectivelyVisible);
            Assert.False(model.IsEditing);
        });
    }

    // Uwaga właściciela 2026-12-13: na kontakcie nie dało się wybrać stanowiska „Dla JPK” — lista wyboru powstawała
    // przy każdym odświeżeniu i ComboBox odpisywał poprzednie „(brak)”. Wybór z listy w oknie musi zostać w szkicu.
    [RealSecurityUiFact]
    public Task ContactPosition_SelectedInRealWindow_StaysInDraft()
    {
        var api = new FakeApi
        {
            Permissions = ["ViewProfile", "ViewContractors", "EditContractors"],
            ContractorRow = (company, id) => new(id, company, "KARTA", "Fikcyjny kontrahent karty", "PL", RowVersion: "AAAAAAAAAAE="),
            DetailData = [new(5, A, 41, "contacts", new() { FirstName = "Jan", Name = "Fikcyjny", Email = "fikcyjny@example.invalid" }, "AAAAAAAAAAE=")],
            ContactPositionData = [new(2, "JPK_CONTACT", "Dla JPK", true, "AAAAAAAAAAE="), new(1, "OWNER", "Właściciel", true, "AAAAAAAAAAE=")]
        };
        return InRealWindow(api, "operator", async (window, model) =>
        {
            model.SelectedCompany = model.Companies[0]; await model.OpenCompany(); await model.NavigateContractors();
            model.SelectedContractor = new(41, A, "KARTA", "Fikcyjny kontrahent karty", "PL");
            await model.EditContractor();
            var card = Assert.IsType<ContractorCardViewModel>(model.Card);
            card.SelectedTab = 2;
            await Until(() => card.DetailRows.Length == 1);
            card.SelectedDetail = api.DetailData[0];
            await card.EditDetail();
            var position = await Shown<ComboBox>(window, "DetailPosition");
            Assert.Equal("(brak)", position.SelectionBoxItem?.ToString());

            position.SelectedIndex = 1;
            await Until(() => card.DetailEditor?.PositionId == 2);
            await Task.Delay(100);
            Assert.Equal(2, card.DetailEditor!.PositionId);
            Assert.Equal("Dla JPK", position.SelectionBoxItem?.ToString());

            position.SelectedIndex = 2;
            await Until(() => card.DetailEditor?.PositionId == 1);
            await Task.Delay(100);
            Assert.Equal(1, card.DetailEditor!.PositionId);
            Assert.Equal("Właściciel", position.SelectionBoxItem?.ToString());
        });
    }

    // ADR-084 §5.1: stanowisko „Właściciel” odsłania urząd skarbowy i udziały; wybór z listy zostaje w szkicu i trafia do zapisu.
    [RealSecurityUiFact]
    public Task OwnerContact_ShowsTaxFields_AndKeepsChoices()
    {
        var api = new FakeApi
        {
            Permissions = ["ViewProfile", "ViewContractors", "EditContractors"],
            ContractorRow = (company, id) => new(id, company, "KARTA", "Fikcyjny kontrahent karty", "PL", RowVersion: "AAAAAAAAAAE="),
            DetailData = [new(5, A, 41, "contacts", new() { FirstName = "Jan", Name = "Fikcyjny", Email = "fikcyjny@example.invalid" }, "AAAAAAAAAAE=")],
            ContactPositionData = [new(2, "JPK_CONTACT", "Dla JPK", true, "AAAAAAAAAAE="), new(1, "OWNER", "Właściciel", true, "AAAAAAAAAAE=")],
            TaxOfficeData = [new("1209", "Urząd pierwszy", true), new("1210", "Urząd Kraków-Podgórze", true)]
        };
        return InRealWindow(api, "operator", async (window, model) =>
        {
            model.SelectedCompany = model.Companies[0]; await model.OpenCompany(); await model.NavigateContractors();
            model.SelectedContractor = new(41, A, "KARTA", "Fikcyjny kontrahent karty", "PL");
            await model.EditContractor();
            var card = Assert.IsType<ContractorCardViewModel>(model.Card);
            card.SelectedTab = 2;
            await Until(() => card.DetailRows.Length == 1);
            card.SelectedDetail = api.DetailData[0];
            await card.EditDetail();
            var position = await Shown<ComboBox>(window, "DetailPosition");
            Assert.False(card.IsOwnerContact);
            position.SelectedIndex = 2;
            var office = await Shown<ComboBox>(window, "OwnerTaxOffice");
            Assert.True(card.IsOwnerContact);

            card.OwnerTaxOfficeSearch = "podgorze";
            await Until(() => office.ItemCount == 2);
            office.SelectedIndex = 1;
            await Until(() => card.DetailEditor?.TaxOfficeCode == "1210");
            card.OwnerTaxOfficeSearch = "";
            await Task.Delay(100);
            Assert.Equal("1210", card.DetailEditor!.TaxOfficeCode);

            card.AddOwnerTerm();
            var rows = await Shown<ItemsControl>(window, "OwnerTerms");
            await Until(() => rows.GetVisualDescendants().OfType<ComboBox>().Count() == 2);
            var form = rows.GetVisualDescendants().OfType<ComboBox>().First();
            card.DetailEditor.OwnerTermRows[0].Share = "1/3";
            form.SelectedIndex = 2;
            await Until(() => card.DetailEditor!.OwnerTermRows[0].Form.Code == IncomeTaxForms.Linear);
            await Task.Delay(100);
            var value = Assert.Single(card.DetailEditor.Request().Data.OwnerTerms!);
            Assert.Equal((1, 3, IncomeTaxForms.Linear), (value.ShareNumerator, value.ShareDenominator, value.IncomeTaxForm));
            Assert.Empty(card.DetailEditor.Validate());
        });
    }

    private static async Task<T> Shown<T>(Window window, string id) where T : Control
    {
        await Until(() => window.GetVisualDescendants().OfType<T>().Any(x => AutomationProperties.GetAutomationId(x) == id && x.IsEffectivelyVisible));
        return Find<T>(window, id);
    }

    // ADR-084 §7: zaliczki na podatek dochodowy — tabela okresów, obliczenie zaznaczonego okresu, zapis i widok wpłat.
    [RealSecurityUiFact]
    public Task IncomeTax_PeriodsStepsAndPayments_InRealWindow()
    {
        var api = new FakeApi { Permissions = ["ViewProfile", "ViewContractors", "ViewDocuments", "EditDocuments"] };
        var due = new DateOnly(2026, 3, 2);
        IncomeTaxUnpaidCandidate Invoice(int id, string kind, string? exclusion) => new(id, kind, "FZ", $"F {id}/2026", due.AddDays(-14), "Kontrahent Fikcyjny", 1_230m, "PLN",
            due, due.AddDays(90), 202605, 1_000m, 1_000m, exclusion, null);
        api.IncomeTax.Unpaid = [Invoice(1, TaxAdjustmentKinds.UnpaidLiability, null), Invoice(2, TaxAdjustmentKinds.UnpaidReceivable, "podmiot powiązany — przepis nie dotyczy (art. 26i ust. 18)")];
        return InRealWindow(api, "operator", async (window, model) =>
        {
            model.SelectedCompany = model.Companies[0]; await model.OpenCompany();
            await model.OpenIncomeTax();
            var rows = await Shown<ListBox>(window, "IncomeTaxRows");
            await Until(() => rows.ItemCount > 0);
            Assert.True(Find<Border>(window, "IncomeTaxDetails").IsEffectivelyVisible);
            Assert.Equal(model.IncomeTax!.Steps.Length, Find<ItemsControl>(window, "IncomeTaxSteps").ItemCount);
            Assert.Contains(rows.GetVisualDescendants().OfType<TextBlock>(), x => x.IsEffectivelyVisible && x.Text == ClosedPeriodAreas.Month(model.IncomeTax.Year * 100 + 1));
            Snapshot(window, "zaliczki-okresy");
            Click(window, "IncomeTaxSave");
            await Until(() => api.IncomeTax.Saved != null && model.IncomeTax.SavedText.StartsWith("Zapisano wersję 1", StringComparison.Ordinal));
            Click(window, "IncomeTaxPay");
            var amount = await Shown<TextBox>(window, "IncomeTaxNewAmount");
            Assert.NotEqual("", amount.Text);
            Snapshot(window, "zaliczki-wplata");
            Click(window, "IncomeTaxAddSave");
            await Until(() => api.IncomeTax.Items.Count == 1 && rows.ItemCount == 1);
            Click(window, "IncomeTaxBack");
            await Until(() => model.IncomeTax.IsPeriods && rows.ItemCount > 1);
            Click(window, "IncomeTaxLosses");
            await Until(() => model.IncomeTax.View == IncomeTaxViewModel.Losses);
            Click(window, "IncomeTaxBack");
            await Until(() => model.IncomeTax.IsPeriods);
            Click(window, "IncomeTaxUnpaid");
            await Until(() => model.IncomeTax.IsUnpaid && rows.ItemCount == 2);
            CheckBox[] Checks() => [.. rows.GetVisualDescendants().OfType<CheckBox>().Where(x => x.IsEffectivelyVisible && x.DataContext == model.IncomeTax.Rows[0])];
            await Until(() => Checks().Length == 1);
            Checks()[0].IsChecked = true;
            Assert.True(model.IncomeTax.Rows[0].Selected);
            Snapshot(window, "zaliczki-niezaplacone");
            Click(window, "IncomeTaxUnpaidApply");
            await Until(() => api.IncomeTax.Items.Count == 2 && rows.ItemCount == 1);
            Click(window, "IncomeTaxBack");
            await Until(() => model.IncomeTax.IsPeriods && rows.ItemCount == 12);

            // §11.7: przy zaliczkach kwartalnych te same 12 miesięcy i wyróżnione kwartały; z miesiąca przechodzi się do obliczenia kwartału.
            api.IncomeTax.Mode = AdvancePaymentModes.Quarterly;
            api.IncomeTax.LastMonth = 8;
            Click(window, "IncomeTaxRefresh");
            await Until(() => rows.ItemCount == 15 && model.StatusCountText == "Miesiące: 12 · kwartały: 3");
            model.IncomeTax.Current = model.IncomeTax.Rows[0];
            await Until(() => Find<Border>(window, "IncomeTaxDetails").IsEffectivelyVisible && Find<ItemsControl>(window, "IncomeTaxSteps").ItemCount == model.IncomeTax.Steps.Length);
            Assert.False(Find<Button>(window, "IncomeTaxSave").IsEffectivelyEnabled);
            // Przybyła operacja „Obliczenie kwartału” — „Zamknij” nadal mieści się w kolumnie.
            await Until(() => Find<Button>(window, "IncomeTaxClose") is { Bounds.Height: > 0 } close && close.FindAncestorOfType<OperationColumn>() is { } column &&
                close.TranslatePoint(new Point(0, close.Bounds.Height), column)!.Value.Y <= column.Bounds.Height);
            Snapshot(window, "zaliczki-kwartalne-miesiac");
            StackPanel Row(int index) => rows.ContainerFromIndex(index)!.GetVisualDescendants().OfType<StackPanel>().First(x => x is not TableCells);
            Assert.Equal((false, true), (Row(0).Classes.Contains("tableSummary"), Row(3).Classes.Contains("tableSummary")));
            Click(window, "IncomeTaxQuarter");
            await Until(() => model.IncomeTax.Current == model.IncomeTax.Rows[3] && rows.SelectedIndex == 3);
            Assert.True(Find<Button>(window, "IncomeTaxSave").IsEffectivelyEnabled);
            Snapshot(window, "zaliczki-kwartalne");
            Click(window, "IncomeTaxClose");
            await Until(() => model.IsDashboard);
        });
    }

    // ADR-084 §11.8: „Wszyscy podatnicy” wybrani z listy nad tabelą — trzech wspólników w jednej tabeli z własnym układem kolumn, operacje dla zaznaczonego
    // wiersza, wpłata wpisana w komórce i powrót z widoku jednego podatnika oraz z księgi do tego samego widoku.
    [RealSecurityUiFact]
    public Task IncomeTax_EveryTaxpayerInOneTable_InRealWindow()
    {
        var api = new FakeApi { Permissions = ["ViewProfile", "ViewContractors", "ViewDocuments", "EditDocuments"], Partners = new() };
        return InRealWindow(api, "operator", async (window, model) =>
        {
            model.SelectedCompany = model.Companies[0]; await model.OpenCompany();
            await model.OpenIncomeTax();
            model.IncomeTax!.Year = 2027;
            var rows = await Shown<ListBox>(window, "IncomeTaxRows");
            await Until(() => rows.ItemCount == 12 && model.IncomeTax.Year == 2027);
            var owners = await Shown<ComboBox>(window, "IncomeTaxOwner");
            Assert.Equal(5, owners.ItemCount);
            // „Cała firma” (§11.9): miesiące, kwartały i rok, limit pod tabelą i tylko operacje odczytu.
            owners.SelectedIndex = 1;
            await Until(() => rows.ItemCount == 17 && model.IncomeTax.IsCompany && model.StatusCountText == "Miesiące: 12 · podsumowania: 5");
            await Until(() => rows.GetVisualDescendants().OfType<TextBlock>().Any(x => x.IsEffectivelyVisible && x.Text == "1. kwartał 2027"));
            Assert.Equal(["IncomeTaxLedger", "IncomeTaxRefresh", "IncomeTaxClose"], model.IncomeTaxOperations.Select(x => x.AutomationId));
            Assert.Equal(1, Find<ItemsControl>(window, "IncomeTaxLimits").ItemCount);
            Snapshot(window, "zaliczki-cala-firma");
            owners.SelectedIndex = 0;
            await Until(() => rows.ItemCount == 38 && model.IncomeTax.IsEveryone && model.StatusCountText == "Miesiące: 36 · kwartały: 2");
            Assert.Equal((TaxYearViewModel.EveryoneChoice, "IncomeTaxEveryone", "Podatnik"), (owners.SelectedItem, model.IncomeTaxTableId, model.IncomeTaxColumns[0].Label));
            await Until(() => rows.GetVisualDescendants().OfType<TextBlock>().Any(x => x.IsEffectivelyVisible && x.Text == "Anna Fikcyjna"));
            Snapshot(window, "zaliczki-wszyscy");

            // Zaznaczony wiersz wskazuje osobę i okres: zapis, wpłaty, powrót.
            var celina = model.IncomeTax.Rows.First(x => x.ContactId == 3 && !x.IsSummary);
            rows.SelectedItem = celina; rows.ScrollIntoView(celina);
            await Until(() => model.IncomeTax.Current == celina && Find<TextBlock>(window, "IncomeTaxTerms").Text!.StartsWith("Celina Fikcyjna", StringComparison.Ordinal));
            Assert.Equal(TaxYearViewModel.EveryoneChoice, owners.SelectedItem);
            Click(window, "IncomeTaxSave");
            await Until(() => api.Partners!.Saved is { ContactId: 3, Period: 202701 } && Equals(model.IncomeTax.Current?.Cell("State"), "zapisano"));
            Assert.Equal(model.IncomeTax.Current, rows.SelectedItem);
            Snapshot(window, "zaliczki-wszyscy-zaznaczony");
            Click(window, "IncomeTaxPayments");
            await Until(() => model.IncomeTax.View == TaxYearViewModel.Payments && owners.SelectedItem is TaxCodeChoice { Label: "Celina Fikcyjna" });
            Click(window, "IncomeTaxBack");
            await Until(() => model.IncomeTax.IsEveryone && model.IncomeTax.Current?.Key == celina.Key && rows.ItemCount == 38);

            // Kwartał wspólnika kwartalnego i wpłata w jego wierszu.
            var month = model.IncomeTax.Rows.First(x => x.ContactId == 2);
            rows.SelectedItem = month;
            await Until(() => model.IncomeTax.Current == month);
            Assert.False(Find<Button>(window, "IncomeTaxSave").IsEffectivelyEnabled);
            Click(window, "IncomeTaxQuarter");
            await Until(() => model.IncomeTax.Current is { IsSummary: true, ContactId: 2 });
            await model.IncomeTax.WriteCell(model.IncomeTax.Current!, "Paid", "300");
            await model.IncomeTax.WriteCell(model.IncomeTax.Current!, "PaidOn", "20.04.2027");
            await Until(() => api.Partners!.Items.Count == 1 && model.IncomeTax.Current is { IsSummary: true, ContactId: 2 } row && Equals(row.Cell("Paid"), 300m) && rows.SelectedItem == row);
            Snapshot(window, "zaliczki-wszyscy-wplata");

            // Zamknięcie i ponowne otwarcie ekranu pamięta wybór w tej firmie.
            Click(window, "IncomeTaxClose");
            await Until(() => model.IsDashboard);
            await model.OpenIncomeTax();
            await Until(() => model.IncomeTax is { IsEveryone: true, Year: 2027, ContactId: 2 } && rows.ItemCount == 38);
        });
    }

    // ADR-085 §5.1: „Wszyscy podatnicy” na ekranie „Ryczałt” — wybór z listy, własny układ kolumn, operacje i wpłata dla osoby z wiersza, ustawienia roku
    // należące do osoby, dla której je otwarto, i powrót z ewidencji do tego samego widoku.
    [RealSecurityUiFact]
    public Task LumpSum_EveryTaxpayerInOneTable_InRealWindow()
    {
        var api = new FakeApi { Permissions = ["ViewProfile", "ViewContractors", "ViewDocuments", "EditDocuments"], LumpSumPartners = new() };
        return InRealWindow(api, "operator", async (window, model) =>
        {
            model.SelectedCompany = model.Companies[0]; await model.OpenCompany();
            await model.OpenLumpSum();
            model.LumpSum!.Year = 2027;
            var rows = await Shown<ListBox>(window, "LumpSumRows");
            await Until(() => rows.ItemCount == 5 && model.LumpSum.Year == 2027);
            var owners = await Shown<ComboBox>(window, "LumpSumOwner");
            Assert.Equal(5, owners.ItemCount);
            // „Cała firma” (§5.2): przychody z ewidencji, limity pod tabelą; z ewidencji wraca się do tego samego widoku.
            owners.SelectedIndex = 1;
            await Until(() => rows.ItemCount == 17 && model.LumpSum.IsCompany && model.StatusCountText == "Miesiące: 12 · podsumowania: 5");
            Assert.Equal(["LumpSumRecords", "LumpSumRefresh", "LumpSumClose"], model.LumpSumOperations.Select(x => x.AutomationId));
            Assert.Equal(2, Find<ItemsControl>(window, "LumpSumLimits").ItemCount);
            Snapshot(window, "ryczalt-cala-firma");
            Click(window, "LumpSumRecords");
            await Shown<ListBox>(window, "RevenueRows");
            Click(window, "RevenueClose");
            await Until(() => model.LumpSum is { IsCompany: true, Year: 2027 });
            rows = await Shown<ListBox>(window, "LumpSumRows"); owners = await Shown<ComboBox>(window, "LumpSumOwner");
            await Until(() => rows.ItemCount == 17);
            owners.SelectedIndex = 0;
            await Until(() => rows.ItemCount == 12 && model.LumpSum.IsEveryone && model.StatusCountText == "Okresy: 12");
            Assert.Equal((TaxYearViewModel.EveryoneChoice, "LumpSumEveryone", "Podatnik"), (owners.SelectedItem, model.LumpSumTableId, model.LumpSumColumns[0].Label));
            await Until(() => rows.GetVisualDescendants().OfType<TextBlock>().Any(x => x.IsEffectivelyVisible && x.Text == "Anna Fikcyjna"));
            Snapshot(window, "ryczalt-wszyscy");

            // Zaznaczony wiersz wskazuje osobę i okres: zapis, stawki, powrót.
            var celina = model.LumpSum.Rows.First(x => x.ContactId == 3);
            rows.SelectedItem = celina; rows.ScrollIntoView(celina);
            await Until(() => model.LumpSum.Current == celina && Find<TextBlock>(window, "LumpSumTerms").Text!.StartsWith("Celina Fikcyjna", StringComparison.Ordinal));
            Assert.Equal(TaxYearViewModel.EveryoneChoice, owners.SelectedItem);
            Click(window, "LumpSumSave");
            await Until(() => api.LumpSumPartners!.Saved is { ContactId: 3, Period: 202701 } && Equals(model.LumpSum.Current?.Cell("State"), "zapisano"));
            Assert.Equal(model.LumpSum.Current, rows.SelectedItem);
            Click(window, "LumpSumRates");
            await Until(() => model.LumpSum.View == LumpSumViewModel.Rates && owners.SelectedItem is TaxCodeChoice { Label: "Celina Fikcyjna" });
            Click(window, "LumpSumBack");
            await Until(() => model.LumpSum.IsEveryone && model.LumpSum.Current?.Key == celina.Key && rows.ItemCount == 12);

            // Ustawienia roku otwarte dla jednej osoby zostają przy niej po zaznaczeniu wiersza innej.
            Click(window, "LumpSumChoice");
            await Shown<ComboBox>(window, "LumpSumMethod");
            var bogdan = model.LumpSum.Rows.First(x => x.ContactId == 2);
            rows.SelectedItem = bogdan;
            await Until(() => model.LumpSum.Current == bogdan);
            Assert.Equal("Ustawienia roku — Celina Fikcyjna", Find<TextBlock>(window, "LumpSumChoiceTitle").Text);
            Snapshot(window, "ryczalt-wszyscy-ustawienia");
            Click(window, "LumpSumChoiceSave");
            await Until(() => !model.LumpSum.IsChoosing && api.LumpSumPartners!.Items.Count == 1 && model.LumpSum.Current?.ContactId == 2);
            Assert.Equal(3, ((IncomeTaxWriteRequest<LumpSumYearDraft>)api.LumpSumPartners!.Items[0].Request).Value!.ContactId);

            // Wpłata w wierszu kwartału tej osoby.
            await model.LumpSum.WriteCell(model.LumpSum.Current!, "Paid", "300");
            await model.LumpSum.WriteCell(model.LumpSum.Current!, "PaidOn", "20.04.2027");
            await Until(() => api.LumpSumPartners!.Items.Count == 2 && model.LumpSum.Current is { ContactId: 2 } row && Equals(row.Cell("Paid"), 300m) && rows.SelectedItem == row);
            Snapshot(window, "ryczalt-wszyscy-wplata");

            // Ewidencja i powrót: wszyscy, ta sama osoba i ten sam rok.
            Click(window, "LumpSumRecords");
            await Shown<ListBox>(window, "RevenueRows");
            await Until(() => model.IsRevenueScreen && api.Revenue.Months.Count > 0);
            Assert.Equal((202701, 202703), (api.Revenue.Months[^1].From, api.Revenue.Months[^1].To));
            Click(window, "RevenueClose");
            await Until(() => model.LumpSum is { IsEveryone: true, Year: 2027, ContactId: 2 } && rows.ItemCount == 12);
            Click(window, "LumpSumClose");
            await Until(() => model.IsDashboard);
        });
    }

    // ADR-085 §5: ryczałt — okresy i obliczenie, zapis, wpłata, najem, ustawienia roku i przejście do ewidencji przychodów.
    [RealSecurityUiFact]
    public Task LumpSum_PeriodsRentsAndRecords_InRealWindow()
    {
        var api = new FakeApi { Permissions = ["ViewProfile", "ViewContractors", "ViewDocuments", "EditDocuments"] };
        return InRealWindow(api, "operator", async (window, model) =>
        {
            model.SelectedCompany = model.Companies[0]; await model.OpenCompany();
            await model.OpenLumpSum();
            var rows = await Shown<ListBox>(window, "LumpSumRows");
            await Until(() => rows.ItemCount == 2);
            Assert.Equal(model.LumpSum!.Steps.Length, Find<ItemsControl>(window, "LumpSumSteps").ItemCount);
            Assert.Contains(rows.GetVisualDescendants().OfType<TextBlock>(), x => x.IsEffectivelyVisible && x.Text == ClosedPeriodAreas.Month(model.LumpSum.Year * 100 + 1));
            Snapshot(window, "ryczalt-okresy");

            // Wpłaty wprost w tabeli, samą klawiaturą i bez „Dodaj wpłatę”: kwota, Tab, data, Enter — i od razu następny miesiąc.
            var table = rows.FindAncestorOfType<ConfigurableTable>()!;
            Avalonia.Input.InputElement Focused() => (Avalonia.Input.InputElement)window.FocusManager!.GetFocusedElement()!;
            void Key(Avalonia.Input.Key key) => Focused().RaiseEvent(new Avalonia.Input.KeyEventArgs { RoutedEvent = Avalonia.Input.InputElement.KeyDownEvent, Key = key });
            Task At(int row, string column) => Until(() => !model.IsBusy && rows.SelectedIndex == row && table.CurrentColumn == column && Focused() is ListBoxItem x && rows.IndexFromContainer(x) == row);
            async Task Type(string text)
            {
                Focused().RaiseEvent(new Avalonia.Input.TextInputEventArgs { RoutedEvent = Avalonia.Input.InputElement.TextInputEvent, Text = text });
                await Until(() => Focused() is TextBox box && box.Text == text);
            }
            api.LumpSum.Delay = 30;
            rows.SelectedIndex = 0; table.CurrentColumn = "Paid"; rows.ContainerFromIndex(0)!.Focus();
            await At(0, "Paid");
            await Type("126"); Key(Avalonia.Input.Key.Tab);
            await At(0, "PaidOn");
            Assert.True(model.LumpSum.HasStartedPayments);
            Snapshot(window, "ryczalt-wplata-w-tabeli");
            await Type($"20.02.{model.LumpSum.Year}"); Key(Avalonia.Input.Key.Enter);
            await At(1, "Paid");
            await Until(() => api.LumpSum.Items.Count == 1 && !model.LumpSum.HasStartedPayments && Equals(model.LumpSum.Rows[0].Cell("Paid"), 126m));
            await At(1, "Paid");
            await Type("50"); Key(Avalonia.Input.Key.Escape);
            await At(1, "Paid");
            api.LumpSum.Delay = 0;
            Snapshot(window, "ryczalt-wplata-zapisana");
            Click(window, "LumpSumSave");
            await Until(() => api.LumpSum.Saved != null && model.LumpSum.SavedText.StartsWith("Zapisano wersję 1", StringComparison.Ordinal));
            Click(window, "LumpSumPay");
            Assert.NotEqual("", (await Shown<TextBox>(window, "LumpSumNewAmount")).Text);
            Click(window, "LumpSumAddSave");
            await Until(() => api.LumpSum.Items.Count == 2 && rows.ItemCount == 2);
            Click(window, "LumpSumBack");
            await Until(() => model.LumpSum.IsPeriods && rows.ItemCount == 2);
            Click(window, "LumpSumYearSummary");
            await Until(() => model.LumpSum.View == LumpSumViewModel.Rates && rows.ItemCount == 2);
            Snapshot(window, "ryczalt-stawki");
            Click(window, "LumpSumBack");
            await Until(() => model.LumpSum.IsPeriods);
            Click(window, "LumpSumRents");
            await Until(() => model.LumpSum.AddsRent);
            Click(window, "LumpSumAdd");
            (await Shown<TextBox>(window, "LumpSumNewDate")).Text = $"05.02.{model.LumpSum.Year}";
            Find<TextBox>(window, "LumpSumNewAmount").Text = "1500";
            Snapshot(window, "ryczalt-najem");
            Click(window, "LumpSumAddSave");
            await Until(() => rows.ItemCount == 1);
            Click(window, "LumpSumBack");
            await Until(() => model.LumpSum.IsPeriods);
            Click(window, "LumpSumChoice");
            (await Shown<CheckBox>(window, "LumpSumJoint")).IsChecked = true;
            Click(window, "LumpSumChoiceSave");
            await Until(() => model.LumpSum.TermsText.Contains("małżeństwa", StringComparison.Ordinal));

            await Until(() => rows.SelectedItem == model.LumpSum.Current); // zapis ustawień nie gubi wskazanego okresu
            Assert.True(model.LumpSum.HasPeriod);
            await Until(() => Find<Button>(window, "LumpSumRecords").IsEffectivelyEnabled);
            Click(window, "LumpSumRecords");
            var entries = await Shown<ListBox>(window, "RevenueRows");
            await Until(() => model.IsRevenueScreen && api.Revenue.Months.Count > 0);
            Assert.Equal(1, api.Revenue.Months[^1].From % 100); // od początku roku do zaznaczonego okresu
            Click(window, "RevenueClose");
            await Until(() => model.IsLumpSumScreen && rows.ItemCount == 2);
            Click(window, "LumpSumClose");
            await Until(() => model.IsDashboard);
        });
    }

    // ADR-087: lista, nowa karta z wyborem KŚT i stawki, odpisy miesiąca, zestawienia i zdarzenie w prawdziwym oknie.
    [RealSecurityUiFact]
    public Task Assets_CardWriteOffsAndEvent_InRealWindow()
    {
        var api = new FakeApi { Permissions = ["ViewProfile", "ViewContractors", "ViewDocuments", "EditDocuments"] };
        return InRealWindow(api, "operator", async (window, model) =>
        {
            model.SelectedCompany = model.Companies[0]; await model.OpenCompany();
            await model.OpenAssets();
            var screen = model.Assets!;
            var rows = await Shown<ListBox>(window, "AssetRows");
            await Until(() => rows.ItemCount == 2);
            Snapshot(window, "srodki-lista");
            Click(window, "AssetsNew");
            (await Shown<TextBox>(window, "AssetName")).Text = "Regał magazynowy";
            var card = screen.Card!;
            Find<AutoCompleteBox>(window, "AssetSymbol").Text = "741";
            card.EnteredOn = DateTime.Today.AddMonths(-2);
            Find<TextBox>(window, "AssetValue").Text = "30000";
            card.CurrentTerms.Method = AssetTermsRow.Methods[0];
            await card.Previewing;
            await Until(() => Find<WrapPanel>(window, "AssetRates").IsEffectivelyVisible && Find<ComboBox>(window, "AssetCar").IsEffectivelyVisible);
            Assert.Equal("30000", card.ValueText);
            card.TakeRate(card.Rates[0]);
            card.CarKind = AssetEditor.Cars.Single(x => x.Code == AssetCarKinds.Other);
            await card.Previewing;
            Snapshot(window, "srodki-karta");
            Click(window, "AssetSave");
            await Until(() => !card.IsUnsaved);
            Assert.Equal(("741", 20m), (api.Asset.Cards[^1].Data.Symbol, api.Asset.Cards[^1].Data.Terms![0].Rate));
            card.Open(AssetEditor.Plan);
            await Until(() => rows.IsEffectivelyVisible && rows.ItemCount == 60);
            Snapshot(window, "srodki-plan");
            Click(window, "AssetAddEvent");
            await Shown<ComboBox>(window, "AssetEventKind");
            card.NewEventKind = card.EventChoices.Single(x => x.Code == AssetEventKinds.Improvement);
            (await Shown<TextBox>(window, "AssetEventAmount")).Text = "12000";
            Snapshot(window, "srodki-zdarzenie");
            Click(window, "AssetEventSave");
            await Until(() => rows.ItemCount == 1 && !card.IsAddingEvent);
            Click(window, "AssetBack");
            await Until(() => screen.IsList && rows.ItemCount == 3);

            Click(window, "AssetsProposal");
            await Until(() => screen.IsProposal && rows.ItemCount > 0);
            await Shown<ComboBox>(window, "AssetsCategory");
            Snapshot(window, "srodki-odpisy");
            Click(window, "AssetsApprove");
            await Until(() => api.Asset.Statements.Count == 1);
            await Until(() => Find<Button>(window, "AssetsStatements").IsEffectivelyEnabled);
            Click(window, "AssetsStatements");
            await Until(() => screen.IsStatements && rows.ItemCount == 1);
            Click(window, "AssetsBack");
            await Until(() => screen.IsList);
            Click(window, "AssetsClose");
            await Until(() => model.IsDashboard);
        });
    }

    [RealSecurityUiFact]
    public Task Revenue_EntriesManualEntryAndPending_InRealWindow()
    {
        var api = new FakeApi { Permissions = ["ViewProfile", "ViewContractors", "ViewDocuments", "EditDocuments"] };
        return InRealWindow(api, "operator", async (window, model) =>
        {
            model.SelectedCompany = model.Companies[0]; await model.OpenCompany();
            await model.OpenRevenue();
            var screen = model.Revenue!;
            while (screen.Period.To > 202611) await screen.Period.Previous();
            var rows = await Shown<ListBox>(window, "RevenueRows");
            await Until(() => rows.ItemCount == 1);
            Assert.Contains("8,5%", Find<SelectableTextBlock>(window, "RevenueTotals").Text);
            Click(window, "RevenueAdd");
            var fields = await Shown<ItemsControl>(window, "RevenueNewFields");
            Assert.Equal(screen.NewEntry!.Fields.Length, fields.ItemCount);
            screen.NewEntry.Fields.Single(x => x.Column == "ProofNumber").Text = "RF 11/2026";
            screen.NewEntry.Fields.Single(x => x.Column == "Rate55").Text = "300";
            Snapshot(window, "ewidencja-wpis");
            Click(window, "RevenueAddSave");
            await Until(() => api.Revenue.Created.Count == 1 && rows.ItemCount == 2);
            screen.View = RevenueViewModel.Views[1];
            var pending = await Shown<ListBox>(window, "RevenuePendingRows");
            await Until(() => pending.ItemCount == 3);
            Click(window, "RevenueSelectAll");
            Snapshot(window, "ewidencja-do-ujecia");
            Click(window, "RevenueBook");
            await Until(() => pending.ItemCount == 2);
            Click(window, "RevenueClose");
            await Until(() => model.IsDashboard);
        });
    }

    // Obraz okna do obejrzenia układu — tylko gdy wskazano katalog (VATOWIEC_UI_SHOTS).
    private static void Snapshot(Window window, string name)
    {
        if (Environment.GetEnvironmentVariable("VATOWIEC_UI_SHOTS") is not { Length: > 0 } folder) return;
        window.UpdateLayout();
        using var bitmap = new Avalonia.Media.Imaging.RenderTargetBitmap(new PixelSize((int)window.Bounds.Width, (int)window.Bounds.Height), new Vector(96, 96));
        bitmap.Render(window);
        bitmap.Save(Path.Combine(folder, name + ".png"), Avalonia.Media.Imaging.PngBitmapEncoderOptions.Default);
    }

    private sealed partial class FakeApi
    {
        public CompanyTaxSettingsDesktopTests.FakeApi? Tax { get; init; }
        public Task<CompanyTaxSettingsResponse> TaxSettings(Guid companyId) => (Tax ?? throw new NotSupportedException()).TaxSettings(companyId);
        public Task<CompanyTaxSettingsResponse> SaveTaxYear(Guid companyId, int year, int month, TaxYearSettingRequest value) => Tax!.SaveTaxYear(companyId, year, month, value);
        public readonly LumpSumFakeApi LumpSum = new();
        public readonly RevenueFakeApi Revenue = new();
        public LumpSumPartnersFakeApi? LumpSumPartners; // spółka trzech wspólników zamiast jednego właściciela
        private IVatowiecApiClient Ryc => LumpSumPartners ?? (IVatowiecApiClient)LumpSum;
        public Task<CompanyTaxYearResponse> LumpSumCompany(Guid companyId, int year) => Ryc.LumpSumCompany(companyId, year);
        public Task<LumpSumYearResponse[]> LumpSumEveryone(Guid companyId, int year) => Ryc.LumpSumEveryone(companyId, year);
        public Task<LumpSumYearResponse> LumpSumYear(Guid companyId, int year, int? contactId) => Ryc.LumpSumYear(companyId, year, contactId);
        public Task<LumpSumSaved[]> LumpSumHistory(Guid companyId, int contactId, int period) => Ryc.LumpSumHistory(companyId, contactId, period);
        public Task<LumpSumSaved> SaveLumpSum(Guid companyId, LumpSumSaveRequest value) => Ryc.SaveLumpSum(companyId, value);
        public Task SaveLumpSumItem<T>(Guid companyId, string path, int? id, IncomeTaxWriteRequest<T> value) where T : class => Ryc.SaveLumpSumItem(companyId, path, id, value);
        public Task<RevenueMonthResponse> RevenueMonth(Guid companyId, int from, int to) => Revenue.RevenueMonth(companyId, from, to);
        public Task<RevenuePendingDocument[]> RevenuePending(Guid companyId, int from, int to) => Revenue.RevenuePending(companyId, from, to);
        public Task<RevenueBatchResponse> RevenueBatch(Guid companyId, RevenueBatchRequest value) => Revenue.RevenueBatch(companyId, value);
        public Task CreateRevenueEntry(Guid companyId, RevenueCreateRequest value) => Revenue.CreateRevenueEntry(companyId, value);

        public readonly AssetFakeApi Asset = new();
        Task<DocumentLookups> IVatowiecApiClient.DocumentLookups(Guid companyId) => Asset.DocumentLookups(companyId);
        Task<AssetListItem[]> IVatowiecApiClient.Assets(Guid companyId) => Asset.Assets(companyId);
        Task<AssetDetails> IVatowiecApiClient.Asset(Guid companyId, int id) => Asset.Asset(companyId, id);
        public Task<AssetDraft> NewAsset(Guid companyId, int? documentId, int? lineId) => Asset.NewAsset(companyId, documentId, lineId);
        public Task<AssetPreview> PreviewAsset(Guid companyId, AssetPreviewRequest value) => Asset.PreviewAsset(companyId, value);
        public Task<AssetDetails> SaveAsset(Guid companyId, int? id, AssetWriteRequest value) => Asset.SaveAsset(companyId, id, value);
        public Task<AssetDetails> AddAssetEvent(Guid companyId, int id, AssetEventRequest value) => Asset.AddAssetEvent(companyId, id, value);
        public Task<AssetProposal> AssetProposal(Guid companyId, int period) => Asset.AssetProposal(companyId, period);
        public Task<AssetStatementItem[]> AssetStatements(Guid companyId, int? year) => Asset.AssetStatements(companyId, year);
        public Task<AssetStatementItem> ApproveAssetStatement(Guid companyId, AssetStatementRequest value) => Asset.ApproveAssetStatement(companyId, value);
        public readonly IncomeTaxFakeApi IncomeTax = new();
        public PartnersFakeApi? Partners; // spółka trzech wspólników zamiast jednego podatnika
        private IVatowiecApiClient Pit => Partners ?? (IVatowiecApiClient)IncomeTax;
        public Task<CompanyTaxYearResponse> IncomeTaxCompany(Guid companyId, int year, IReadOnlyDictionary<int, bool> yearEndInventory) => Pit.IncomeTaxCompany(companyId, year, yearEndInventory);
        public Task<IncomeTaxYearResponse[]> IncomeTaxEveryone(Guid companyId, int year, IReadOnlyDictionary<int, bool> yearEndInventory) => Pit.IncomeTaxEveryone(companyId, year, yearEndInventory);
        public Task<IncomeTaxYearResponse> IncomeTaxYear(Guid companyId, int year, int? contactId, bool? yearEndInventory) => Pit.IncomeTaxYear(companyId, year, contactId, yearEndInventory);
        public Task<IncomeTaxSaved[]> IncomeTaxHistory(Guid companyId, int contactId, int period) => Pit.IncomeTaxHistory(companyId, contactId, period);
        public Task<IncomeTaxUnpaidCandidate[]> IncomeTaxUnpaid(Guid companyId, int year, int contactId) => Pit.IncomeTaxUnpaid(companyId, year, contactId);
        public Task<IncomeTaxSaved> SaveIncomeTax(Guid companyId, IncomeTaxSaveRequest value) => Pit.SaveIncomeTax(companyId, value);
        public Task SaveIncomeTaxItem<T>(Guid companyId, string path, int? id, IncomeTaxWriteRequest<T> value) where T : class => Pit.SaveIncomeTaxItem(companyId, path, id, value);
        public Task DeleteIncomeTaxItem(Guid companyId, string path, int id, string rowVersion) => Pit.DeleteIncomeTaxItem(companyId, path, id, rowVersion);
    }

    private static async Task InRealWindow(IVatowiecApiClient api, string user, Func<Window, MainViewModel, Task> body, LocalBackups? backups = null)
    {
        if (!OperatingSystem.IsWindows()) throw new PlatformNotSupportedException();
        var finished = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var thread = new Thread(() =>
        {
            try
            {
                AppBuilder.Configure<SecurityTestApp>().UsePlatformDetect().AfterSetup(_ => Dispatcher.UIThread.Post(async () =>
                {
                    var lifetime = (IClassicDesktopStyleApplicationLifetime)Application.Current!.ApplicationLifetime!;
                    using var model = new MainViewModel(_ => api) { UserName = user, LocalBackups = backups };
                    var window = new MainWindow(model); lifetime.MainWindow = window;
                    try
                    {
                        window.Show(); await model.Login("fixture-password");
                        await body(window, model);
                        await model.Logout(); finished.TrySetResult();
                    }
                    catch (Exception e) { finished.TrySetException(e); }
                    finally { window.Close(); lifetime.Shutdown(); }
                })).StartWithClassicDesktopLifetime([], ShutdownMode.OnExplicitShutdown);
            }
            catch (Exception e) { finished.TrySetException(e); }
        })
        { IsBackground = true, Name = "Extracted screen UI verification" };
        thread.SetApartmentState(ApartmentState.STA); thread.Start();
        await finished.Task.WaitAsync(TimeSpan.FromSeconds(40));
        Assert.True(thread.Join(TimeSpan.FromSeconds(5)));
    }
}
