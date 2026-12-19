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
            Assert.Equal(model.InstallationSettings!.GusEnvironment, Find<TextBlock>(window, "GusEnvironment").Text);
            var service = Find<ComboBox>(window, "RegistryService");
            Assert.Equal(0, service.SelectedIndex);
            Assert.Equal(model.InstallationSettings!.RegistrySettingsEditor!.TestUrl, Find<TextBox>(window, "RegistryTestUrl").Text);
            Assert.Equal("GUS", model.InstallationSettings!.RegistrySettingsEditor!.Source);
            service.SelectedIndex = 1;
            Assert.Equal("MF", model.InstallationSettings!.RegistrySettingsEditor!.Source);
            await Until(() => Find<TextBox>(window, "RegistryTestWl2Url").IsEffectivelyVisible && !status.IsEffectivelyVisible);
            service.SelectedIndex = 0;
            await Until(() => status.IsEffectivelyVisible);
            Find<TextBox>(window, "GusKey").Text = "fake-key";
            Click(window, "SaveGusKey");
            await Until(() => api.GusSaves == 1 && status.Text == "Skonfigurowano");
            Click(window, "CloseGusSettings");
            await Until(() => model.InstallationSettings == null);
        });
    }

    // §12 krok 8: Ustawienia firmy → Integracje zewnętrzne (DataPort, KSeF) obok sekcji Podatki.
    [RealSecurityUiFact]
    public Task CompanySettings_BindToCompanyIntegrationsModel_InRealWindow()
    {
        var api = new FakeApi { Permissions = ["ViewProfile", "ManageCompanyIntegrations"] };
        return InRealWindow(api, "operator", async (window, model) =>
        {
            model.SelectedCompany = model.Companies[0]; await model.OpenCompany();
            await model.OpenDataPortSettings();
            var status = await Shown<TextBlock>(window, "DataPortStatus");
            Assert.Equal("Nie skonfigurowano", status.Text);
            Assert.Contains(window.GetVisualDescendants().OfType<TextBlock>(), x => x.IsEffectivelyVisible && x.Text == model.CurrentCompany);
            Assert.Contains("Brak tokenu KSeF", Find<TextBlock>(window, "KsefSettingsStatus").Text);
            var environment = Find<ComboBox>(window, "KsefEnvironment");
            Assert.Equal(3, environment.ItemCount); Assert.Equal(0, environment.SelectedIndex);
            Find<TextBox>(window, "KsefInterval").Text = "30";
            Assert.Equal("30", model.CompanyIntegrations!.KsefInterval);
            Find<TextBox>(window, "KsefToken").Text = "token-fikcyjny";
            Click(window, "SaveKsefSettings");
            await Until(() => api.KsefSaves.Count == 1);
            Assert.Equal(("token-fikcyjny", 30), (api.KsefSaves[0].Token, api.KsefSaves[0].IntervalMinutes));
            await Until(() => Find<TextBlock>(window, "KsefSettingsStatus").Text?.Contains("Token zapisany") == true);
            Click(window, "CloseCompanySettings");
            await Until(() => model.CompanyIntegrations == null);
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
            await Shown<TextBlock>(window, "ContractorReadOnly");
            var status = await Shown<TextBlock>(window, "DetailRowsStatus");
            await Until(() => status.Text == "Brak pozycji.");
            await model.StartContractorEdit();
            Assert.Same(card, model.Card);
            var code = await Shown<TextBox>(window, "ContractorCode");
            Assert.Equal("KARTA", code.Text);
            var name = Find<TextBox>(window, "ContractorName");
            name.Text = "Fikcyjna nowa nazwa";
            Assert.Equal("Fikcyjna nowa nazwa", card.Editor!.Name);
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
            await Until(() => model.IncomeTax.IsPeriods);
            Click(window, "IncomeTaxClose");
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
        public readonly IncomeTaxFakeApi IncomeTax = new();
        public Task<IncomeTaxYearResponse> IncomeTaxYear(Guid companyId, int year, int? contactId, bool? yearEndInventory) => IncomeTax.IncomeTaxYear(companyId, year, contactId, yearEndInventory);
        public Task<IncomeTaxSaved[]> IncomeTaxHistory(Guid companyId, int contactId, int period) => IncomeTax.IncomeTaxHistory(companyId, contactId, period);
        public Task<IncomeTaxUnpaidCandidate[]> IncomeTaxUnpaid(Guid companyId, int year, int contactId) => IncomeTax.IncomeTaxUnpaid(companyId, year, contactId);
        public Task<IncomeTaxSaved> SaveIncomeTax(Guid companyId, IncomeTaxSaveRequest value) => IncomeTax.SaveIncomeTax(companyId, value);
        public Task SaveIncomeTaxItem<T>(Guid companyId, string path, int? id, IncomeTaxWriteRequest<T> value) where T : class => IncomeTax.SaveIncomeTaxItem(companyId, path, id, value);
        public Task DeleteIncomeTaxItem(Guid companyId, string path, int id, string rowVersion) => IncomeTax.DeleteIncomeTaxItem(companyId, path, id, rowVersion);
    }

    private static async Task InRealWindow(IVatowiecApiClient api, string user, Func<Window, MainViewModel, Task> body)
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
                    using var model = new MainViewModel(_ => api) { UserName = user };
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
