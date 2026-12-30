using Avalonia.Controls;
using Vatowiec.Desktop;
using Vatowiec.Desktop.Services;
using Vatowiec.Desktop.ViewModels;
using Vatowiec.SharedContracts;
using static Vatowiec.Tests.InstallationSecurityUiTests;

namespace Vatowiec.Tests;

// ADR-105: „SMS do właściciela…” na terminach podatkowych oraz ustawienia instalacji i firmy. Atrapa API, dane fikcyjne.
public sealed class SmsDesktopTests
{
    private readonly List<string> messages = [], asked = [];
    private readonly TaxCalendarFakeApi api = new() { SmsEnabled = true };
    private bool agree = true;

    private async Task<TaxCalendarViewModel> Screen(bool right = true, params string[] kinds)
    {
        var screen = new TaxCalendarViewModel(api, Guid.NewGuid(), "Test", true, action => action(), messages.Add, now: () => new(2026, 11, 10, 9, 0, 0, TimeSpan.FromHours(1)))
        { CanSendSms = right, Confirm = text => { asked.Add(text); return Task.FromResult(agree); }, OpenOwner = () => { messages.Add("kontakt"); return Task.CompletedTask; } };
        await screen.Load();
        if (kinds.Length > 0) screen.Marked = [.. screen.Rows.Where(x => kinds.Contains(x.Item.Kind))];
        screen.Sms.PollInterval = TimeSpan.FromMilliseconds(5);
        return screen;
    }

    [Fact]
    public async Task Operation_NeedsRightAndCompanySwitch()
    {
        Assert.False((await Screen(right: false)).HasSmsOperation);
        Assert.True((await Screen()).HasSmsOperation);
        api.SmsEnabled = false;
        Assert.False((await Screen()).HasSmsOperation);
    }

    [Fact]
    public async Task Marked_ManyRows_ShowListAndHideSingleOperations()
    {
        var screen = await Screen();
        Assert.Equal((true, true, true), (screen.IsOne, screen.ShowsCard, screen.CanMark));
        screen.Marked = [.. screen.Rows];
        Assert.Equal((false, true, false, false), (screen.ShowsCard, screen.ShowsMany, screen.CanMark, screen.HasPaymentAccount));
        Assert.Equal("Zaznaczone terminy: 3", screen.ManyTitle);
        Assert.Equal(3, screen.ManyRows.Length);
        await screen.Load(); // odświeżenie nie gubi zaznaczenia
        Assert.Equal(3, screen.Marked.Count);
        var kept = screen.Marked;
        screen.Marked = []; // lista czyści zaznaczenie przy podmianie wierszy
        Assert.Equal(kept, screen.Marked);
        screen.Current = screen.Rows[0];
        Assert.True(screen.ShowsCard);
    }

    [Fact]
    public async Task Send_AsksOrdersOnceAndFollowsResult()
    {
        api.Preview = _ => new(null, ["Termin już minął."], "Fikcyjna", 0.10m, [TaxCalendarFakeApi.Draft(5, "Jan Fikcyjny", vat: true)]);
        var step = 0;
        api.States = ids => [.. ids.Select(id => TaxCalendarFakeApi.Item(id, 5, ++step switch { 1 => SmsStatuses.Queued, 2 => SmsStatuses.Accepted, _ => SmsStatuses.Delivered }))];
        var screen = await Screen(kinds: [TaxDeadlineKinds.VatPayment]);
        await screen.SendSms();
        var panel = screen.Sms;
        Assert.Equal((true, false, TaxSmsViewModel.TabLabel), (screen.ShowsSms, screen.ShowsCard, screen.PanelLabel));
        Assert.Equal((TaxDeadlineKinds.VatPayment, 202611), api.Previews.Single().Select(x => (x.Kind, x.Period)).Single());
        Assert.Equal((true, "Wyślij (1)", "Nadawca: Fikcyjna"), (panel.CanSend, panel.SendLabel, panel.Sender));
        Assert.Equal(["Termin już minął."], panel.Notes);
        var line = panel.Lines.Single();
        Assert.Equal((true, true, true), (line.IsSelected, line.IncludeVat, line.HasVatChoice)); // jeden właściciel — VAT od razu w treści
        Assert.Contains("0,10 zł netto", line.Info);

        // Bez polskich liter i z powrotem: pole okna oddaje wpisaną treść, a pełny tekst zostaje.
        Assert.Contains("Zapłać", line.Text);
        panel.PlainLetters = true;
        Assert.Contains("Zaplac", line.Text);
        line.Text = line.Text;
        panel.PlainLetters = false;
        Assert.Contains("Zapłać", line.Text);
        line.IncludeVat = false;
        Assert.DoesNotContain("VAT", line.Text);
        line.IncludeVat = true;
        Assert.DoesNotContain("Bez polskich liter", line.Info); // i tak jedna część
        var before = line.Text;
        line.Text = new string('ż', 100);
        Assert.Contains("Bez polskich liter wystarczą części: 1", line.Info);
        line.Text = before;

        agree = false;
        await panel.Send();
        Assert.Empty(api.Orders); Assert.Contains("nic nie zostało zlecone", panel.Status);
        agree = true;
        await panel.Send();
        Assert.Contains("Wysłać SMS do: Jan Fikcyjny (+48500000000)?", asked[^1]); Assert.Contains("nie można cofnąć", asked[^1]);
        var message = Assert.Single(Assert.Single(api.Orders).Messages!);
        Assert.Equal((5, "+48500000000", false, 2), (message.ContactId, message.Phone, message.Repeat, message.Deadlines!.Length));
        Assert.False(line.CanEdit); Assert.False(panel.CanSend);
        await panel.Polling.WaitAsync(TimeSpan.FromSeconds(10));
        Assert.True(line.IsDone); Assert.StartsWith("Doręczony", line.State);
        Assert.True(screen.ShowsSms); // odświeżenie terminów nie zamyka panelu
        screen.Current = screen.Rows[0];
        Assert.Equal((false, null), (screen.ShowsSms, screen.PanelLabel)); // panel dotyczy konkretnych terminów
    }

    [Fact]
    public async Task Lines_ManyOwners_RepeatMissingPhoneAndVat()
    {
        api.Preview = _ => new(null, [], "Fikcyjna", null, [
            TaxCalendarFakeApi.Draft(5, "Jan Fikcyjny", vat: true),
            TaxCalendarFakeApi.Draft(6, "Anna Fikcyjna", vat: false, previous: TaxCalendarFakeApi.Item(9, 6, SmsStatuses.Delivered)),
            TaxCalendarFakeApi.Draft(7, "Ewa Fikcyjna", vat: false, problem: "Kontakt nie ma numeru telefonu."),
            TaxCalendarFakeApi.Draft(8, "Piotr Fikcyjny", vat: false, previous: TaxCalendarFakeApi.Item(10, 8, SmsStatuses.NotSent)),
            TaxCalendarFakeApi.Draft(11, "Olga Fikcyjna", vat: true, own: false)]);
        var screen = await Screen(kinds: [TaxDeadlineKinds.VatPayment]);
        await screen.SendSms();
        var panel = screen.Sms;
        // Właściciel z podatkiem — zaznaczony bez VAT; po wysłanym SMS-ie, bez numeru i sam VAT — wybiera użytkownik.
        Assert.Equal([true, false, false, true, false], panel.Lines.Select(x => x.IsSelected));
        Assert.Equal([false, false, false, false, true], panel.Lines.Select(x => x.IncludeVat));
        Assert.True(panel.CanOpenOwner); await panel.OpenOwnerContact(); Assert.Equal("kontakt", messages[^1]);
        Assert.Contains("Zaznacz odbiorcę, żeby wysłać kolejny", panel.Lines[1].State);
        panel.Lines[1].IsSelected = true;
        await panel.Send();
        Assert.Contains("Dostanie kolejny", asked[^1]);
        Assert.Equal([(5, false), (6, true), (8, false)], api.Orders.Single().Messages!.Select(x => (x.ContactId, x.Repeat)));
    }

    [Fact]
    public async Task Send_LostAnswer_ClearsLinesAndNeedsCheck()
    {
        var screen = await Screen(kinds: [TaxDeadlineKinds.VatPayment]);
        await screen.SendSms();
        api.SendFails = new HttpRequestException("brak połączenia");
        await screen.Sms.Send();
        Assert.Equal((false, false, true), (screen.Sms.HasLines, screen.Sms.CanSend, screen.Sms.CanCheck));
        Assert.Contains("nie wiadomo", screen.Sms.Status);
        // Po sprawdzeniu widać zlecenie, które jednak dotarło — drugi raz się go nie wyśle.
        api.Preview = _ => new(null, [], "Fikcyjna", null, [TaxCalendarFakeApi.Draft(5, "Jan Fikcyjny", vat: false, previous: TaxCalendarFakeApi.Item(1, 5, SmsStatuses.Sending))]);
        var reads = api.Reads.Count;
        await screen.Sms.Check();
        Assert.Equal(reads + 1, api.Reads.Count); // „Sprawdź” bierze bieżące kwoty i terminy
        Assert.Equal((false, false), (screen.Sms.Lines.Single().CanEdit, screen.Sms.CanSend));
        await screen.Sms.Polling.WaitAsync(TimeSpan.FromSeconds(10));
    }

    [Fact]
    public async Task Table_ShowsStateAndChangedAmount()
    {
        api.Sms = [new(TaxCalendarFakeApi.Item(1, 5, SmsStatuses.Delivered), 1000m)];
        var screen = await Screen(kinds: [TaxDeadlineKinds.VatPayment]);
        Assert.Equal("Doręczony 10.11.2026 — inna kwota", screen.Current!.Cell("Sms"));
        Assert.Contains("a teraz kwota wynosi", Assert.Single(screen.CurrentSms));
        Assert.Null(screen.Rows[0].Cell("Sms"));
    }

    private ScreenHost Host() => new(async action => { try { await action(); } catch (Exception ex) when (ex is ApiException or ArgumentException) { messages.Add(ex.Message); } }, messages.Add, () => { }, () => false, () => false, action => action());

    [Fact]
    public async Task Installation_SavesKeyChecksGatewayAndDeletesAfterConfirmation()
    {
        var model = new SmsInstallationViewModel(api, Host(), () => true, () => true) { PollInterval = TimeSpan.FromMilliseconds(5) };
        Assert.False(model.CanManage);
        await model.Load();
        Assert.Contains("Brak klucza", model.Status); Assert.False(model.CanCheck);
        model.SenderName = "Zła nazwa ąę";
        await model.Save("klucz-fikcyjny");
        Assert.Equal(SmsSender.Rule, messages[^1]); Assert.Null(api.SavedKey);
        model.SenderName = " Fikcyjna ";
        await model.Save(" klucz-fikcyjny ");
        Assert.Equal(("klucz-fikcyjny", "Fikcyjna"), (api.SavedKey, model.SenderName));
        Assert.DoesNotContain(messages, x => x.Contains("klucz-fikcyjny"));
        Assert.Equal(MessageTone.Info, MessageTones.Infer(messages[^1]));
        await model.Polling.WaitAsync(TimeSpan.FromSeconds(10));
        Assert.Contains("Połączenie działa", model.Connection); Assert.Contains("Saldo: 12,50 zł", model.Connection);
        Assert.Contains("nie ma w koncie", model.UnknownSender); // atrapa zna tylko „Inna”
        await model.Save(""); Assert.Null(api.LastSave!.ApiKey); // puste pole — klucz bez zmian

        await model.Delete(); Assert.True(model.CanDelete); // bez potwierdzenia nic się nie dzieje
        model.RequestDelete(); await model.Delete();
        Assert.Contains("Brak klucza", model.Status);
    }

    [Fact]
    public async Task Installation_ServiceSilent_StopsAskingAndSaysSo()
    {
        api.GatewaySilent = true;
        var model = new SmsInstallationViewModel(api, Host(), () => true, () => true) { PollInterval = TimeSpan.FromMilliseconds(1) };
        await model.Load(); model.SenderName = "Fikcyjna"; await model.Save("klucz-fikcyjny");
        await model.Polling.WaitAsync(TimeSpan.FromSeconds(20));
        Assert.Contains("VATowiec Operations jeszcze nie odpowiedziała", model.Connection);
    }

    [Fact]
    public async Task Company_SwitchIsOffUntilSaved_AndNeedsRight()
    {
        var company = Guid.NewGuid();
        var model = new CompanySmsSettingsViewModel(api, company, Host(), () => true, () => true, id => Assert.Equal(company, id));
        await model.Load();
        Assert.False(model.IsEnabled); Assert.Contains("wyłączona", model.Status); Assert.Contains("Administrator musi", model.Status);
        model.IsEnabled = true; model.SenderName = "ab";
        await model.Save(); Assert.Equal(SmsSender.Rule, messages[^1]);
        model.SenderName = "";
        await model.Save();
        Assert.Contains("jest włączona", model.Status);
        Assert.False(new CompanySmsSettingsViewModel(api, company, Host(), () => true, () => false, _ => { }).CanManage);
    }
}

public sealed partial class TaxCalendarFakeApi
{
    public bool SmsEnabled, GatewaySilent;
    public TaxDeadlineSms[]? Sms;
    public Exception? SendFails;
    public string? SavedKey;
    public SaveSmsInstallationRequest? LastSave;
    public readonly List<TaxSmsDeadline[]> Previews = [];
    public readonly List<TaxSmsRequest> Orders = [];
    public Func<TaxSmsDeadline[], TaxSmsPreview> Preview = _ => new(null, [], "Fikcyjna", 0.10m, [Draft(5, "Jan Fikcyjny", vat: true)]);
    public Func<int[], TaxSmsItem[]> States = ids => [.. ids.Select(id => Item(id, 5, SmsStatuses.Delivered))];
    private string? savedSender;
    private bool pending;
    private SmsCompanyResponse? company;

    public static TaxSmsItem Item(int id, int contact, string status) => new(id, contact, "Jan Fikcyjny", status, null, new(2026, 11, 10, 8, 0, 0, TimeSpan.Zero), new(2026, 11, 10, 8, 5, 0, TimeSpan.Zero), 1, 0.10m, "Tester");
    public static TaxSmsDraft Draft(int contact, string name, bool vat, TaxSmsItem? previous = null, string? problem = null, bool own = true)
    {
        TaxSmsDeadline[] tax = own ? [new(TaxDeadlineKinds.IncomeTax, 202610, contact, new(2026, 11, 20), 100m)] : [], firm = vat ? [new(TaxDeadlineKinds.VatPayment, 202610, null, new(2026, 11, 25), 200m)] : [];
        return new(contact, name, problem is null ? "+48500000000" : null, problem, tax, own ? "Zapłać: PIT 100,00 zł do 20.11.2026." : "", firm, vat ? "Zapłać: PIT 100,00 zł do 20.11.2026, VAT 200,00 zł do 25.11.2026." : "", previous is null ? [] : [previous]);
    }

    public Task<TaxSmsPreview> PreviewTaxSms(Guid companyId, TaxSmsDeadline[] value) { Previews.Add(value); return Task.FromResult(Preview(value)); }
    public Task<TaxSmsItem[]> SendTaxSms(Guid companyId, TaxSmsRequest value)
    {
        if (SendFails is { } error) throw error;
        Orders.Add(value);
        return Task.FromResult<TaxSmsItem[]>([.. value.Messages!.Select((x, i) => Item(100 + i, x.ContactId, SmsStatuses.Queued))]);
    }
    public Task<TaxSmsItem[]> TaxSmsStates(Guid companyId, int[] ids) => Task.FromResult(States(ids));

    private SmsGatewayStatus Gateway() => pending ? new(true, null, null, null, [], null) : SavedKey is null ? new(false, null, null, null, [], null) : new(false, new(2026, 11, 10, 8, 0, 0, TimeSpan.Zero), null, 12.5m, ["Inna"], 0.10m);
    public Task<SmsInstallationResponse> SmsInstallation() => Task.FromResult(new SmsInstallationResponse(SavedKey is not null, SavedKey is null ? null : new(2026, 11, 10, 8, 0, 0, TimeSpan.Zero), savedSender, true, Gateway(), "AAAAAAAAAAE="));
    public Task<SmsInstallationResponse> SaveSmsInstallation(SaveSmsInstallationRequest value) { LastSave = value; SavedKey = value.ApiKey ?? SavedKey; savedSender = value.SenderName; pending = true; return SmsInstallation(); }
    public Task<SmsInstallationResponse> DeleteSmsKey(DeleteSmsKeyRequest value) { Assert.True(value.Confirm); SavedKey = null; pending = false; return SmsInstallation(); }
    public Task<SmsGatewayStatus> CheckSmsGateway() { pending = true; return Task.FromResult(Gateway()); }
    public Task<SmsGatewayStatus> SmsGatewayState() { pending = GatewaySilent; return Task.FromResult(Gateway()); }
    public Task<SmsCompanyResponse> SmsCompany(Guid companyId) => Task.FromResult(company ??= new(companyId, false, null, SavedKey is not null, savedSender, "AAAAAAAAAAE="));
    public Task<SmsCompanyResponse> SaveSmsCompany(Guid companyId, SaveSmsCompanyRequest value) => Task.FromResult(company = new(companyId, value.IsEnabled, value.SenderName, SavedKey is not null, savedSender, "AAAAAAAAAAI="));
}

// Okna w prawdziwym Windows (VATOWIEC_REAL_UI=1, każdy test osobnym przebiegiem).
public sealed partial class DesktopTests
{
    [RealSecurityUiFact]
    public Task TaxSms_ManyDeadlinesPanelAndSend_InRealWindow()
    {
        var api = new FakeApi { Permissions = ["ViewProfile", "ViewContractors", "EditContractors", "ViewDocuments", "EditDocuments", "SendSms"] };
        api.Calendar.SmsEnabled = true;
        api.Calendar.Preview = _ => new(null, [], "Fikcyjna", 0.10m, [TaxCalendarFakeApi.Draft(5, "Jan Fikcyjny", vat: true),
            TaxCalendarFakeApi.Draft(7, "Ewa Fikcyjna", vat: false, problem: "Kontakt nie ma numeru telefonu.")]);
        return InRealWindow(api, "operator", async (window, model) =>
        {
            model.SelectedCompany = model.Companies[0]; await model.OpenCompany();
            await model.OpenTaxCalendar();
            var rows = await Shown<ListBox>(window, "TaxCalendarRows");
            await Until(() => rows.ItemCount == 3 && rows.SelectedItem is TaxDeadlineRow);
            rows.SelectAll();
            await Until(() => model.TaxCalendar!.Marked.Count == 3);
            await Shown<Border>(window, "TaxCalendarMany");
            Snapshot(window, "sms-zaznaczone");
            Click(window, "TaxCalendarSms");
            var send = await Shown<Button>(window, "TaxSmsSend");
            await Until(() => send.IsEffectivelyEnabled && Find<ItemsControl>(window, "TaxSmsLines").ItemCount == 2);
            Assert.False(Find<Border>(window, "TaxCalendarMany").IsVisible);
            Snapshot(window, "sms-panel");
            model.TaxCalendar!.Sms.PlainLetters = true;
            await Until(() => model.TaxCalendar!.Sms.Lines[0].Text.Contains("Zaplac"));
            model.TaxCalendar!.Sms.PlainLetters = false;
            await Task.Delay(100);
            Assert.Contains("Zapłać", model.TaxCalendar!.Sms.Lines[0].Text); // pole okna nie skasowało polskich liter
            Click(window, "TaxSmsClose");
            await Until(() => Find<Border>(window, "TaxCalendarMany").IsVisible);
            Assert.Equal(3, model.TaxCalendar!.Marked.Count);
        });
    }

    [RealSecurityUiFact]
    public Task SmsSettings_InstallationSection_InRealWindow()
    {
        var api = new FakeApi { InstallationAdmin = true };
        return InRealWindow(api, "installation-admin", async (window, model) =>
        {
            await model.OpenGusSettings();
            var key = await Shown<TextBox>(window, "SmsKey");
            await Until(() => key.IsEffectivelyEnabled);
            key.BringIntoView(); await Task.Delay(100);
            key.Text = "klucz-fikcyjny";
            Find<TextBox>(window, "SmsSenderName").Text = "Fikcyjna";
            Click(window, "SaveSms");
            await Until(() => api.Calendar.SavedKey == "klucz-fikcyjny" && string.IsNullOrEmpty(key.Text));
            await Until(() => Find<SelectableTextBlock>(window, "SmsConnection").Text!.Contains("Połączenie działa"));
            Find<Button>(window, "DeleteSmsKey").BringIntoView(); await Task.Delay(150);
            Snapshot(window, "sms-instalacja");
        });
    }

    [RealSecurityUiFact]
    public Task SmsSettings_CompanySection_InRealWindow()
    {
        var api = new FakeApi { Permissions = ["ViewProfile", "ViewContractors", "ManageCompanyIntegrations"] };
        return InRealWindow(api, "operator", async (window, model) =>
        {
            model.SelectedCompany = model.Companies[0]; await model.OpenCompany();
            await model.OpenDataPortSettings();
            var enabled = await Shown<CheckBox>(window, "CompanySmsEnabled");
            await Until(() => enabled.IsEffectivelyEnabled);
            enabled.IsChecked = true;
            Click(window, "SaveCompanySms");
            await Until(() => Find<SelectableTextBlock>(window, "CompanySmsStatus").Text!.Contains("jest włączona"));
            Find<Button>(window, "SaveCompanySms").BringIntoView(); await Task.Delay(150);
            Snapshot(window, "sms-firma");
        });
    }

    private sealed partial class FakeApi
    {
        public Task<TaxSmsPreview> PreviewTaxSms(Guid companyId, TaxSmsDeadline[] value) => Calendar.PreviewTaxSms(companyId, value);
        public Task<TaxSmsItem[]> SendTaxSms(Guid companyId, TaxSmsRequest value) => Calendar.SendTaxSms(companyId, value);
        public Task<TaxSmsItem[]> TaxSmsStates(Guid companyId, int[] ids) => Calendar.TaxSmsStates(companyId, ids);
        public Task<SmsInstallationResponse> SmsInstallation() => Calendar.SmsInstallation();
        public Task<SmsInstallationResponse> SaveSmsInstallation(SaveSmsInstallationRequest value) => Calendar.SaveSmsInstallation(value);
        public Task<SmsGatewayStatus> SmsGatewayState() => Calendar.SmsGatewayState();
        public Task<SmsCompanyResponse> SmsCompany(Guid companyId) => Calendar.SmsCompany(companyId);
        public Task<SmsCompanyResponse> SaveSmsCompany(Guid companyId, SaveSmsCompanyRequest value) => Calendar.SaveSmsCompany(companyId, value);
    }
}
