using Avalonia.Controls;
using Avalonia.Interactivity;
using Avalonia.VisualTree;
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
    private DateTimeOffset now = new(2026, 11, 10, 9, 0, 0, TimeSpan.FromHours(1));

    private async Task<TaxCalendarViewModel> Screen(bool right = true, params string[] kinds)
    {
        var screen = new TaxCalendarViewModel(api, Guid.NewGuid(), "Test", true, action => action(), messages.Add, now: () => now)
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
        while (ReferenceEquals(kept, screen.Marked)) await Task.Delay(1); // bez okna zaznaczenie wraca na innym wątku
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
        Assert.Equal((true, "Zaplanuj (1)"), (panel.CanSend, panel.SendLabel));
        panel.Plan = TaxSmsViewModel.PlanChoices[0];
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
    public async Task Plan_ProposesWorkingDaysBeforeEarliestDeadline_AndCanBeChanged()
    {
        api.Preview = _ => new(null, [], "Fikcyjna", 0.10m, [TaxCalendarFakeApi.Draft(5, "Jan Fikcyjny", vat: true), TaxCalendarFakeApi.Draft(11, "Olga Fikcyjna", vat: true, own: false)]);
        var screen = await Screen(kinds: [TaxDeadlineKinds.VatPayment]);
        await screen.SendSms();
        var panel = screen.Sms; var (jan, olga) = (panel.Lines[0], panel.Lines[1]);
        olga.IsSelected = true;
        // Jan: ryczałt 20.11 — 2 dni robocze przed; Olga: tylko VAT 25.11.
        Assert.Equal((true, "2", "09:00"), (panel.IsBeforeDeadline, panel.Days, panel.Time));
        Assert.Equal([new(2026, 11, 18, 9, 0, 0, TimeSpan.FromHours(1)), new DateTimeOffset(2026, 11, 23, 9, 0, 0, TimeSpan.FromHours(1))], panel.Lines.Select(x => x.At!.Value));
        Assert.Contains("środa, 18.11.2026 09:00", jan.PlanText); Assert.Contains("20.11.2026", jan.PlanText);
        panel.Days = "x"; Assert.False(panel.CanSend); Assert.Contains("od 0 do 30", jan.PlanProblem);
        panel.Days = "9"; Assert.False(panel.CanSend); Assert.Contains("już minęło", jan.PlanProblem);
        panel.Days = "1"; Assert.True(panel.CanSend); Assert.Contains("19.11.2026 09:00", jan.PlanText);
        // Wybrany dzień zaczyna od propozycji.
        panel.Plan = TaxSmsViewModel.PlanChoices[2];
        Assert.Equal((new DateTime(2026, 11, 19), true), (panel.Day, panel.CanSend));
        panel.Time = "8.30"; Assert.False(panel.CanSend);
        panel.Time = "8:30"; panel.Day = new(2026, 11, 21);
        Assert.Contains("wyjdzie już po terminie", jan.PlanText); Assert.DoesNotContain("po terminie", olga.PlanText);
        await panel.Send();
        Assert.Contains("Zaplanować SMS do: Jan Fikcyjny (+48500000000) — 21.11.2026 08:30", asked[^1]); Assert.Contains("tylko w koncie SMS-fly", asked[^1]);
        Assert.All(api.Orders.Single().Messages!, x => Assert.Equal(new DateTimeOffset(2026, 11, 21, 7, 30, 0, TimeSpan.Zero), x.SendAt));
        await panel.Polling.WaitAsync(TimeSpan.FromSeconds(10));
    }

    [Fact]
    public async Task Plan_TimePassedWhileAsking_SendsNothing()
    {
        var screen = await Screen(kinds: [TaxDeadlineKinds.VatPayment]);
        await screen.SendSms();
        now = new(2026, 11, 18, 8, 58, 0, TimeSpan.FromHours(1)); // panel otwarty tydzień
        Assert.True(screen.Sms.CanSend);
        await screen.Sms.Send();
        Assert.Empty(asked); Assert.Empty(api.Orders); Assert.False(screen.Sms.CanSend); Assert.Contains("już minęło", messages[^1]);
        screen.Sms.Plan = TaxSmsViewModel.PlanChoices[0];
        await screen.Sms.Send();
        Assert.Null(api.Orders.Single().Messages!.Single().SendAt);
        await screen.Sms.Polling.WaitAsync(TimeSpan.FromSeconds(10));
    }

    [Fact]
    public async Task Planned_IsNamedEverywhere_AndQueuedOneCanBeCancelled()
    {
        var planned = TaxCalendarFakeApi.Item(9, 5, SmsStatuses.Accepted) with { ScheduledAt = new(2026, 11, 18, 8, 0, 0, TimeSpan.Zero), IsPlanned = true };
        api.Sms = [new(planned, 1000m)];
        var screen = await Screen(kinds: [TaxDeadlineKinds.VatPayment]);
        Assert.Equal("Zaplanowany na 18.11.2026 09:00 — inna kwota", screen.Current!.Cell("Sms"));
        Assert.Contains("Zatrzymaj go w koncie SMS-fly", Assert.Single(screen.CurrentSms));
        api.Preview = _ => new(null, [], "Fikcyjna", null, [TaxCalendarFakeApi.Draft(5, "Jan Fikcyjny", vat: false, previous: planned)]);
        api.States = ids => [planned];
        await screen.SendSms();
        var line = screen.Sms.Lines.Single();
        Assert.Equal((false, false), (line.IsSelected, line.CanCancel)); Assert.Contains("Zaplanowany na 18.11.2026 09:00", line.State);
        line.IsSelected = true; await screen.Sms.Send();
        Assert.Contains("jest już zaplanowany na 18.11.2026 09:00. Dostanie kolejny", asked[^1]);
        api.Preview = _ => new(null, [], "Fikcyjna", null, [TaxCalendarFakeApi.Draft(5, "Jan Fikcyjny", vat: false, previous: planned with { Status = SmsStatuses.Queued, IsPlanned = false })]);
        api.States = ids => [planned with { Status = SmsStatuses.Queued, IsPlanned = false }];
        await screen.Sms.Check();
        line = screen.Sms.Lines.Single();
        Assert.True(line.CanCancel); Assert.Contains("W kolejce", line.State); Assert.Contains("zaplanowany na 18.11.2026 09:00", line.State);
        await screen.Sms.Cancel(line);
        Assert.Equal((9, SmsStatuses.NotSent, false), (api.Cancelled.Single(), line.Latest!.Status, line.CanCancel));
        await screen.Sms.Polling.WaitAsync(TimeSpan.FromSeconds(10));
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

    [Fact]
    public async Task Company_EditsTemplatesNamesAndVariables_AndSavesThemTogether()
    {
        var company = Guid.NewGuid();
        var model = new CompanySmsSettingsViewModel(api, company, Host(), () => true, () => true, _ => { });
        await model.Load();
        Assert.Equal(["Szablon programu — domyślny"], model.Templates.Select(x => x.Label));
        Assert.False(model.CanEditTemplate); model.RemoveTemplate(); Assert.Single(model.Templates); // szablonu programu nie zmienia się ani nie usuwa
        model.AddTemplate();
        Assert.Equal(("Szablon 1", SmsTemplates.Program, true), (model.Current!.Name, model.Current.Content, model.CanEditTemplate));
        model.Current.Name = "Krótki"; model.IsDefault = true;
        Assert.Equal(["Szablon programu", "Krótki — domyślny"], model.Templates.Select(x => x.Label));
        model.NewVariable = "PIT-4"; model.AddVariable(); model.NewVariable = "pit-4"; model.AddVariable();
        Assert.Contains("już jest", messages[^1]);
        var row = model.Items.Single(x => x.IsOwn);
        Assert.Equal(("pit_4", "PIT-4 {{ pit_4 }} zł", "1 234,00 zł"), (row.Code, row.Snippet, row.Sample));
        model.Items.Single(x => x.Code == SmsItems.LumpSum).Name = "PPE";
        row.Places = SmsItemRow.PlacesChoices.Single(x => x.Code == "0"); row.Thousands = SmsItemRow.ThousandsChoices.Single(x => x.Code == "");
        Assert.Equal("1234 zł", row.Sample);
        await model.ShowSample();
        Assert.True(model.IsSampleText); Assert.Equal("pit_4", api.Tested!.Items![^1].Code);
        api.Sample = new(null, "Błąd"); await model.ShowSample(); Assert.True(model.IsSampleProblem);
        row.Separator = SmsItemRow.DecimalChoices.Single(x => x.Code == "."); row.Thousands = SmsItemRow.ThousandsChoices.Single(x => x.Code == ".");
        await model.Save(); Assert.Null(api.SavedCompany); Assert.Contains("ten sam znak", messages[^1]);
        row.Thousands = SmsItemRow.ThousandsChoices[0];
        await model.Save();
        Assert.Equal(("Krótki", true, 0), (api.SavedCompany!.Templates!.Single().Name, api.SavedCompany.Templates![0].IsDefault, api.SavedCompany.Templates[0].Id));
        Assert.Equal([("pit", "PIT"), ("ryczalt", "PPE"), ("vat", "VAT"), ("pit_4", "PIT-4")], api.SavedCompany.Items!.Select(x => (x.Code, x.Name)));
        Assert.Equal("Krótki", model.Current!.Name); // zapis nie zmienia wybranego szablonu
        model.RemoveTemplate(); model.RemoveVariable(model.Items.Single(x => x.IsOwn));
        Assert.True(model.Templates.Single().IsDefault); Assert.DoesNotContain(model.Items, x => x.IsOwn);
    }

    [Fact]
    public async Task Panel_TemplateAndOwnValues_RefillText_AndGapBlocksSending()
    {
        SmsTemplate[] templates = [new(0, SmsTemplates.ProgramName, "", true), new(3, "Z PIT-4", "")];
        api.Fill = x =>
        {
            var draft = TaxCalendarFakeApi.Draft(5, "Jan Fikcyjny", vat: true);
            var pit4 = x.Values?.SingleOrDefault(v => v.Code == "pit_4")?.Amount;
            return new TaxSmsPreview(null, [], "Fikcyjna", 0.10m, [x.TemplateId != 3 ? draft : draft with { VatText = $"PIT-4 {(pit4 is { } a ? DocumentText.Amount(a) : SmsTemplates.Gap("PIT-4"))} zł, VAT 200,00 zł", OwnText = "PIT",
                Own = [draft.Own[0] with { AmountText = "100,00", Title = "Zaliczka" }], Vat = [draft.Vat[0] with { AmountText = "200,00" }] }])
            { Templates = templates, TemplateId = x.TemplateId ?? 0, Fields = x.TemplateId == 3 ? [new("pit_4", "PIT-4")] : [] };
        };
        var screen = await Screen(kinds: [TaxDeadlineKinds.VatPayment]);
        await screen.SendSms();
        var panel = screen.Sms;
        Assert.Equal((true, false, SmsTemplates.ProgramName), (panel.HasTemplates, panel.HasFields, panel.Template!.Name));
        panel.Template = templates[1]; await panel.Refilling;
        Assert.Equal((3, true, false), (api.Fills[^1].TemplateId, panel.HasFields, panel.CanSend));
        Assert.Contains("brakuje wartości", panel.Lines[0].Warning);
        panel.Fields[0].Text = "abc"; await panel.Refilling;
        Assert.Contains("Podaj kwotę", panel.Fields[0].Problem); Assert.False(panel.CanSend);
        panel.Fields[0].Text = "1 234,5"; await panel.Refilling;
        Assert.Equal((1234.5m, true), (api.Fills[^1].Values!.Single().Amount, panel.CanSend));
        Assert.StartsWith("PIT-4 1 234,50 zł", SmsText.Clean(panel.Lines[0].Text));
        Assert.Equal("Treść nie podaje kwoty: Zaliczka 100,00 zł.", panel.Lines[0].Warning); // tylko ostrzeżenie
        panel.Lines[0].Text += " i PIT 100,00 zł"; Assert.Equal("", panel.Lines[0].Warning);
        // Wybór użytkownika i wpisane wartości zostają przy zmianie szablonu tam i z powrotem.
        panel.Lines[0].IncludeVat = false;
        panel.Template = templates[0]; await panel.Refilling;
        Assert.False(panel.Lines[0].IncludeVat);
        panel.Template = templates[1]; await panel.Refilling;
        Assert.Equal(("1 234,5", 1234.5m), (panel.Fields[0].Text, api.Fills[^1].Values!.Single().Amount));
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

    public readonly List<int> Cancelled = [];
    public Task<TaxSmsItem[]> CancelTaxSms(Guid companyId, int id) { Cancelled.Add(id); States = ids => [.. ids.Select(x => Item(x, 5, SmsStatuses.NotSent))]; return Task.FromResult<TaxSmsItem[]>([Item(id, 5, SmsStatuses.NotSent)]); }
    public readonly List<TaxSmsPreviewRequest> Fills = [];
    public Func<TaxSmsPreviewRequest, TaxSmsPreview>? Fill;
    public Task<TaxSmsPreview> PreviewTaxSms(Guid companyId, TaxSmsPreviewRequest value) { Fills.Add(value); Previews.Add(value.Deadlines!); return Task.FromResult(Fill?.Invoke(value) ?? Preview(value.Deadlines!)); }
    public SaveSmsCompanyRequest? SavedCompany;
    public SmsTemplateTest Sample = new("Przykład 1 234,00 zł", null);
    public SmsTemplateTestRequest? Tested;
    public Task<SmsTemplateTest> TestSmsTemplate(Guid companyId, SmsTemplateTestRequest value) { Tested = value; return Task.FromResult(Sample); }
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
    public Task<SmsCompanyResponse> SaveSmsCompany(Guid companyId, SaveSmsCompanyRequest value)
    {
        SavedCompany = value;
        return Task.FromResult(company = new(companyId, value.IsEnabled, value.SenderName, SavedKey is not null, savedSender, "AAAAAAAAAAI=")
        { DateFormat = value.DateFormat!, DaysBefore = value.DaysBefore!.Value, SendTime = value.SendTime!.Value, Items = value.Items!, Templates = [.. value.Templates!.Select((x, i) => x with { Id = i + 1 })] });
    }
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
            await Until(() => Find<ItemsControl>(window, "TaxSmsLines").ItemCount == 2);
            // Terminy atrapy są w przeszłości, więc proponowana chwila minęła: program to pisze i nie wysyła.
            Assert.False(send.IsEffectivelyEnabled); Assert.Contains("minęło", model.TaxCalendar!.Sms.Lines[0].PlanProblem);
            var plan = Find<ComboBox>(window, "TaxSmsPlan");
            Assert.Equal((1, "2", "09:00", false), (plan.SelectedIndex, Find<TextBox>(window, "TaxSmsDays").Text, Find<TextBox>(window, "TaxSmsTime").Text, Find<CalendarDatePicker>(window, "TaxSmsDay").IsVisible));
            Snapshot(window, "sms-plan-minal");
            plan.SelectedIndex = 2;
            var day = await Shown<CalendarDatePicker>(window, "TaxSmsDay");
            day.SelectedDate = DateTime.Today.AddDays(7);
            await Until(() => send.IsEffectivelyEnabled && send.Content as string == "Zaplanuj (1)");
            Snapshot(window, "sms-plan-dzien");
            plan.SelectedIndex = 0;
            await Until(() => send.IsEffectivelyEnabled && send.Content as string == "Wyślij (1)");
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
            await model.OpenGusSettings(); await model.OpenInstallationSection(InstallationSections.Sms);
            var key = await Shown<TextBox>(window, "SmsKey");
            await Until(() => key.IsEffectivelyEnabled);
            key.BringIntoView(); await Task.Delay(100);
            key.Text = "klucz-fikcyjny";
            Find<TextBox>(window, "SmsSenderName").Text = "Fikcyjna";
            Click(window, "SaveSms");
            await Until(() => api.Calendar.SavedKey == "klucz-fikcyjny" && string.IsNullOrEmpty(key.Text));
            await Until(() => Find<SelectableTextBlock>(window, "SmsConnection").Text!.Contains("Połączenie działa"));
            await Until(() => Find<Button>(window, "DeleteSmsKey").IsEffectivelyEnabled);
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
            await Shown<Button>(window, "OpenCompanySms"); Click(window, "OpenCompanySms");
            var enabled = await Shown<CheckBox>(window, "CompanySmsEnabled");
            await Until(() => enabled.IsEffectivelyEnabled);
            enabled.IsChecked = true;
            await Until(() => Find<Button>(window, "SaveCompanySms").IsEffectivelyEnabled);
            Click(window, "SaveCompanySms");
            await Until(() => Find<SelectableTextBlock>(window, "CompanySmsStatus").Text!.Contains("jest włączona"));
            // Szablon: nowy, wstawka w miejscu kursora, własna zmienna, podgląd i zapis.
            Assert.Equal(("2", "09:00"), (Find<TextBox>(window, "CompanySmsDays").Text, Find<TextBox>(window, "CompanySmsTime").Text));
            Find<TextBox>(window, "CompanySmsDays").Text = "3";
            Find<TextBox>(window, "CompanySmsNewVariable").Text = "PIT-4";
            Click(window, "CompanySmsAddVariable");
            Click(window, "CompanySmsAddTemplate");
            var content = await Shown<TextBox>(window, "CompanySmsTemplateContent");
            await Until(() => !content.IsReadOnly && Find<ItemsControl>(window, "CompanySmsSnippets").IsVisible);
            content.Text = "Podatki: "; content.CaretIndex = content.Text.Length;
            await Task.Delay(100);
            var snippet = Find<ItemsControl>(window, "CompanySmsSnippets").GetVisualDescendants().OfType<Button>().Single(x => x.Content as string == "PIT-4");
            snippet.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
            await Until(() => content.Text == "Podatki: PIT-4 {{ pit_4 }} zł");
            Click(window, "CompanySmsSample");
            await Until(() => Find<SelectableTextBlock>(window, "CompanySmsSampleText").Text!.Contains("1 234,00"));
            Snapshot(window, "sms-firma-gora");
            Find<SelectableTextBlock>(window, "CompanySmsSampleText").BringIntoView(); await Task.Delay(150);
            Snapshot(window, "sms-firma");
            Click(window, "SaveCompanySms");
            await Until(() => api.Calendar.SavedCompany?.Templates?.Length == 1);
            Assert.Equal((3, new TimeOnly(9, 0)), (api.Calendar.SavedCompany!.DaysBefore, api.Calendar.SavedCompany.SendTime));
            Assert.Equal(("Szablon 1", "Podatki: PIT-4 {{ pit_4 }} zł"), (api.Calendar.SavedCompany!.Templates![0].Name, api.Calendar.SavedCompany.Templates[0].Content));
        });
    }

    private sealed partial class FakeApi
    {
        public Task<TaxSmsPreview> PreviewTaxSms(Guid companyId, TaxSmsPreviewRequest value) => Calendar.PreviewTaxSms(companyId, value);
        public Task<TaxSmsItem[]> CancelTaxSms(Guid companyId, int id) => Calendar.CancelTaxSms(companyId, id);
        public Task<SmsTemplateTest> TestSmsTemplate(Guid companyId, SmsTemplateTestRequest value) => Calendar.TestSmsTemplate(companyId, value);
        public Task<TaxSmsItem[]> SendTaxSms(Guid companyId, TaxSmsRequest value) => Calendar.SendTaxSms(companyId, value);
        public Task<TaxSmsItem[]> TaxSmsStates(Guid companyId, int[] ids) => Calendar.TaxSmsStates(companyId, ids);
        public Task<SmsInstallationResponse> SmsInstallation() => Calendar.SmsInstallation();
        public Task<SmsInstallationResponse> SaveSmsInstallation(SaveSmsInstallationRequest value) => Calendar.SaveSmsInstallation(value);
        public Task<SmsGatewayStatus> SmsGatewayState() => Calendar.SmsGatewayState();
        public Task<SmsCompanyResponse> SmsCompany(Guid companyId) => Calendar.SmsCompany(companyId);
        public Task<SmsCompanyResponse> SaveSmsCompany(Guid companyId, SaveSmsCompanyRequest value) => Calendar.SaveSmsCompany(companyId, value);
    }
}
