using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using Microsoft.AspNetCore.DataProtection;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Identity;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.Data.SqlClient;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using Microsoft.Extensions.Logging;
using Vatowiec.Core.Application;
using Vatowiec.Core.Domain;
using Vatowiec.Core.Infrastructure.Identity;
using Vatowiec.Core.Infrastructure.Integrations;
using Vatowiec.Core.Infrastructure.Persistence;
using Vatowiec.Operations;
using Vatowiec.SharedContracts;

namespace Vatowiec.Tests;

// ADR-105 §8: SMS-y o podatkach od ustawień do doręczenia. API i usługa Operations na wycofywanych transakcjach; SMS-fly — wyłącznie atrapa,
// osoby, numery i klucz są wymyślone. Zegar stoi 10 grudnia 2026 r., więc terminy za listopad są przed nami.
[Collection("LocalSql")]
[Trait("Category", "SqlIntegration")]
public sealed class SmsSqlTests
{
    private const string Installation = "/api/v1/installation/integrations/sms", PhoneA = "+48600000001", PhoneB = "+48600000002";
    private static readonly Guid A = Guid.Parse("aaaaaaaa-0000-4000-8000-000000000001");
    private static readonly JsonSerializerOptions Web = new(JsonSerializerDefaults.Web);

    private sealed class Contexts(PreservedSystemTransaction a) : ICompanyDatabaseContextFactory
    {
        public CompanyDbContext Create(string connectionString, Guid companyId) => new(new DbContextOptionsBuilder<CompanyDbContext>(a.CompanyOptions).Options, new CompanyContext(companyId));
    }

    // Wszystko, co trafiłoby do dziennika usługi.
    private sealed class Journal : ILogger<SmsNotificationService>
    {
        public List<string> Lines { get; } = [];
        public IDisposable? BeginScope<TState>(TState state) where TState : notnull => null;
        public bool IsEnabled(LogLevel logLevel) => true;
        public void Log<TState>(LogLevel logLevel, EventId eventId, TState state, Exception? exception, Func<TState, Exception?, string> formatter) => Lines.Add(formatter(state, exception) + exception);
    }

    private static async Task<(HttpStatusCode Status, string Text)> Call(HttpClient client, HttpMethod method, string path, object? body = null)
    {
        using var response = await client.SendAsync(new HttpRequestMessage(method, path) { Content = body is null ? null : JsonContent.Create(body, body.GetType()) });
        return (response.StatusCode, await response.Content.ReadAsStringAsync());
    }

    private static async Task<T> Ok<T>(HttpClient client, HttpMethod method, string path, object? body = null)
    {
        var (status, text) = await Call(client, method, path, body);
        Assert.True(status == HttpStatusCode.OK, $"{method} {path}: {(int)status} {text}");
        return JsonSerializer.Deserialize<T>(text, Web)!;
    }

    private static async Task Refused(HttpClient client, HttpMethod method, string path, object? body, HttpStatusCode status, string code)
    {
        var result = await Call(client, method, path, body);
        Assert.True(result.Status == status && result.Text.Contains(code), $"{method} {path}: {(int)result.Status} {result.Text}");
    }

    [PreservedVatSqlFact]
    public async Task TaxMessages_FromSettingsToDelivery_NeverSendTwice()
    {
        var keys = Path.Combine(Path.GetTempPath(), "VatowiecSmsKeyTest", Guid.NewGuid().ToString("N"));
        var clock = new CompanyProvisioningSqlTests.MutableClock(new(2026, 12, 10, 9, 0, 0, TimeSpan.Zero));
        await using var central = await PreservedSystemTransaction.Open();
        await using var first = await PreservedSystemTransaction.Open("Vatowiec_Company_A_Dev");
        var factory = new Contexts(first);
        using var app = new WebApplicationFactory<Program>().WithWebHostBuilder(builder =>
        {
            builder.UseEnvironment("Development"); builder.ConfigureLogging(log => log.ClearProviders());
            builder.ConfigureServices(services =>
            {
                services.RemoveAll<TimeProvider>(); services.AddSingleton<TimeProvider>(clock);
                services.RemoveAll<SystemDbContext>(); services.AddScoped(_ => central.Context());
                services.RemoveAll<ICompanyDatabaseContextFactory>(); services.AddSingleton<ICompanyDatabaseContextFactory>(factory);
                services.AddDataProtection().UseEphemeralDataProtectionProvider();
                services.AddScoped(_ => ProductionRegistryTests.Settings("Mock"));
            });
        });
        try
        {
            using var scope = app.Services.CreateScope(); var system = scope.ServiceProvider.GetRequiredService<SystemDbContext>();
            system.ChangeTracker.QueryTrackingBehavior = QueryTrackingBehavior.NoTracking;
            var users = scope.ServiceProvider.GetRequiredService<UserManager<ApplicationUser>>();
            var password = "Fixture!a1-" + Guid.NewGuid().ToString("N");
            var admin = new ApplicationUser { Id = Guid.NewGuid(), UserName = "fixture-sms-admin-" + Guid.NewGuid().ToString("N") };
            var clerk = new ApplicationUser { Id = Guid.NewGuid(), UserName = "fixture-sms-clerk-" + Guid.NewGuid().ToString("N") };
            foreach (var user in new[] { admin, clerk }) Assert.True((await users.CreateAsync(user, password)).Succeeded);
            Assert.True((await users.AddToRoleAsync(await users.FindByIdAsync(admin.Id.ToString()) ?? admin, InstallationRoles.Administrator)).Succeeded);
            const CompanyPermission work = CompanyPermission.ViewProfile | CompanyPermission.ViewDocuments | CompanyPermission.EditDocuments;
            system.CompanyAccesses.Add(new(admin.Id, A, work | CompanyPermission.ManageCompanyIntegrations | CompanyPermission.SendSms));
            system.CompanyAccesses.Add(new(clerk.Id, A, work));
            var store = KsefTests.Store(keys);
            await system.ServiceKeys.Where(x => x.Purpose == ServiceKey.KsefToken).ExecuteDeleteAsync();
            system.ServiceKeys.Add(new ServiceKey { PublicKey = store.PublicKey, KeyId = KsefTokenSeal.KeyId(store.PublicKey), CreatedAtUtc = clock.GetUtcNow() });
            await system.SaveChangesAsync();
            await system.SmsConfigurations.ExecuteUpdateAsync(u => u.SetProperty(x => x.ProtectedApiKey, (byte[]?)null).SetProperty(x => x.KeySavedAtUtc, (DateTimeOffset?)null).SetProperty(x => x.SenderName, (string?)null));
            await system.SmsGatewayStates.ExecuteUpdateAsync(u => u.SetProperty(x => x.RequestedAtUtc, (DateTimeOffset?)null).SetProperty(x => x.CheckedAtUtc, (DateTimeOffset?)null).SetProperty(x => x.PartPrice, (decimal?)null));
            // Pozostałe firmy tej instalacji nie biorą udziału w próbie (zmiana znika z transakcją).
            await system.Companies.Where(x => x.Id != A).ExecuteUpdateAsync(u => u.SetProperty(x => x.IsActive, false));
            var companyName = await system.Companies.Where(x => x.Id == A).Select(x => x.Name).SingleAsync();

            // Spółka dwóch wspólników na ryczałcie: każdy ma inny podatek za listopad; VAT z wysłanego pliku.
            using var db = factory.Create("", A);
            db.ChangeTracker.QueryTrackingBehavior = QueryTrackingBehavior.NoTracking;
            await db.SmsSettings.ExecuteDeleteAsync(); await db.SmsTemplates.ExecuteDeleteAsync(); await db.SmsItems.ExecuteDeleteAsync();
            await db.KpirEntries.ExecuteDeleteAsync(); await db.RevenueEntries.ExecuteDeleteAsync();
            await db.SocialContributions.ExecuteDeleteAsync(); await db.ClosedPeriods.ExecuteDeleteAsync(); await db.TaxYearSettings.ExecuteDeleteAsync();
            await db.ContractorContacts.Where(x => x.ContractorId == 0 && x.PositionId == ContactPosition.OwnerId).ExecuteDeleteAsync();
            await db.CompanyProfiles.ExecuteUpdateAsync(u => u.SetProperty(x => x.JpkVatForm, JpkVatForm.Monthly));
            db.TaxYearSettings.Add(new TaxYearSetting { Year = 2026, IncomeTaxForm = IncomeTaxForms.LumpSum, AdvancePayments = AdvancePaymentModes.Monthly, VatStatus = VatStatuses.Active, LumpSumRate = 8.5m });
            ContractorContact Owner(string firstName, string name, string? phone)
            {
                var contact = new ContractorContact(0, name) { FirstName = firstName, PositionId = ContactPosition.OwnerId, Phone = phone };
                contact.OwnerTerms.Add(new ContactOwnerTerm { FromPeriod = 202601, ShareNumerator = 1, ShareDenominator = 2 });
                db.ContractorContacts.Add(contact);
                return contact;
            }
            var (jan, anna) = (Owner("Jan", "Fikcyjny", PhoneA), Owner("Anna", "Fikcyjna", null));
            await db.SaveChangesAsync();
            db.LumpSumAdjustments.Add(new LumpSumAdjustment { ContactId = jan.Id, Period = 202611, Kind = IncomeTaxRules.OtherRevenue, Amount = 10_000m, Rate = 8.5m });
            db.LumpSumAdjustments.Add(new LumpSumAdjustment { ContactId = anna.Id, Period = 202611, Kind = IncomeTaxRules.OtherRevenue, Amount = 20_000m, Rate = 8.5m });
            db.Declarations.Add(new Declaration { FormCode = "JPK_V7M", Period = 202611, Status = DeclarationStatus.Accepted, TaxDue = 2500m, ActorId = admin.Id, ActorIssuerId = Guid.NewGuid(), ActorName = "fikcyjny" });
            await db.SaveChangesAsync();
            db.ChangeTracker.Clear();

            using var client = app.CreateClient(new() { BaseAddress = new("https://localhost"), AllowAutoRedirect = false });
            using var other = app.CreateClient(new() { BaseAddress = new("https://localhost"), AllowAutoRedirect = false });
            await GusConfigurationSqlTests.Login(client, admin.UserName!, password);
            await GusConfigurationSqlTests.Login(other, clerk.UserName!, password);
            var (root, sms) = ($"/api/v1/companies/{A}", $"/api/v1/companies/{A}/tax-calendar/sms");
            async Task<TaxCalendarResponse> Calendar() => await Ok<TaxCalendarResponse>(client, HttpMethod.Get, root + "/tax-calendar?from=2026-12-01&to=2026-12-31");
            async Task<TaxDeadline> Term(string kind, int? contact = null) => (await Calendar()).Deadlines.Single(x => x.Kind == kind && x.Period == 202611 && x.ContactId == contact);
            Task<TaxSmsPreview> Preview(params TaxDeadline[] rows) => Ok<TaxSmsPreview>(client, HttpMethod.Post, sms + "/preview", new TaxSmsPreviewRequest([.. rows.Select(TaxSmsDeadline.Of)]));
            var (taxJan, taxAnna, vat) = (await Term(TaxDeadlineKinds.LumpSum, jan.Id), await Term(TaxDeadlineKinds.LumpSum, anna.Id), await Term(TaxDeadlineKinds.VatPayment));
            Assert.Equal((850m, 1700m, 2500m), (taxJan.Amount, taxAnna.Amount, vat.Amount));

            // Na początku wszystko wyłączone: brak polecenia na ekranie, serwer odmawia.
            Assert.False((await Calendar()).SmsEnabled);
            Assert.Contains("wyłączona", (await Preview(taxJan)).Problem);
            TaxSmsRequest Request(params TaxSmsMessage[] messages) => new(Guid.NewGuid(), messages);
            TaxSmsMessage Message(string text, TaxDeadline[] rows, bool repeat = false) => new(jan.Id, PhoneA, text, [.. rows.Select(TaxSmsDeadline.Of)], repeat);
            await Refused(client, HttpMethod.Post, sms, Request(Message("Treść", [taxJan])), HttpStatusCode.Conflict, "tax_sms_unavailable");

            // Ustawienia instalacji: tylko administrator; klucz nie wraca z API ani nie trafia do historii.
            Assert.Equal(HttpStatusCode.Forbidden, (await Call(other, HttpMethod.Get, Installation)).Status);
            var settings = await Ok<SmsInstallationResponse>(client, HttpMethod.Get, Installation);
            Assert.Equal((false, true), (settings.KeyConfigured, settings.ServiceReady));
            await Refused(client, HttpMethod.Post, Installation + "/check", new { }, HttpStatusCode.Conflict, "sms_key_missing");
            await Refused(client, HttpMethod.Put, Installation, new SaveSmsInstallationRequest("za-krotki", null, settings.RowVersion), HttpStatusCode.BadRequest, "sms_key_invalid");
            await Refused(client, HttpMethod.Put, Installation, new SaveSmsInstallationRequest(SmsTests.Key, "Zażółć", settings.RowVersion), HttpStatusCode.BadRequest, "sms_sender_invalid");
            var (saved, answer) = await Call(client, HttpMethod.Put, Installation, new SaveSmsInstallationRequest(SmsTests.Key, "FIRMA", settings.RowVersion));
            Assert.Equal(HttpStatusCode.OK, saved);
            Assert.DoesNotContain(SmsTests.Key, answer);
            Assert.True(JsonSerializer.Deserialize<SmsInstallationResponse>(answer, Web) is { KeyConfigured: true, SenderName: "FIRMA", Gateway.IsPending: true });
            await Refused(client, HttpMethod.Put, Installation, new SaveSmsInstallationRequest(null, "INNA", settings.RowVersion), HttpStatusCode.Conflict, "configuration_stale");
            var audit = await system.RegistryConfigurationChanges.OrderByDescending(x => x.Id).FirstAsync();
            Assert.Contains("Replaced", audit.AfterJson); Assert.DoesNotContain(SmsTests.Key, audit.BeforeJson + audit.AfterJson);

            // Usługa: sprawdzenie połączenia bez wysyłania.
            var (fake, journal) = (new SmsTests.FakeSmsFly(), new Journal());
            var service = new SmsNotificationService(central.Context(), null!, new SmsFlyClient(fake), store, clock, new ConfigurationBuilder().Build(), journal) { CompanyFactory = _ => factory.Create("", A) };
            await service.Run(default);
            Assert.True(await Ok<SmsGatewayStatus>(client, HttpMethod.Get, Installation + "/state") is { IsPending: false, Problem: null, Balance: 12.345m, PartPrice: 0.09m, Senders: ["FIRMA", "Biuro X"] });
            Assert.Empty(fake.Sent);

            // Włącznik firmy: prawo do integracji, historia zmian firmy.
            var company = await Ok<SmsCompanyResponse>(client, HttpMethod.Get, root + "/integrations/sms/");
            Assert.Equal((false, true, "FIRMA", null), (company.IsEnabled, company.InstallationReady, company.DefaultSender, company.RowVersion));
            Assert.Equal(HttpStatusCode.Forbidden, (await Call(other, HttpMethod.Put, root + "/integrations/sms/", new SaveSmsCompanyRequest(true, null, null))).Status);
            company = await Ok<SmsCompanyResponse>(client, HttpMethod.Put, root + "/integrations/sms/", new SaveSmsCompanyRequest(true, null, null));
            Assert.True(company.IsEnabled);
            Assert.Contains("\"SmsEnabled\":true", (await db.CompanyProfileChanges.OrderByDescending(x => x.Id).FirstAsync()).AfterJson);
            Assert.True((await Calendar()).SmsEnabled);

            // Bez prawa „Wysyłka SMS” serwer odmawia podglądu i wysyłki.
            Assert.Equal(HttpStatusCode.Forbidden, (await Call(other, HttpMethod.Post, sms + "/preview", new TaxSmsPreviewRequest([TaxSmsDeadline.Of(taxJan)]))).Status);
            Assert.Equal(HttpStatusCode.Forbidden, (await Call(other, HttpMethod.Post, sms, Request(Message("Treść", [taxJan])))).Status);

            // Podgląd: każdy wspólnik dostaje swój podatek, VAT — do wyboru; brak numeru jest nazwany.
            var preview = await Preview(taxJan, taxAnna, vat);
            Assert.Equal((null, "FIRMA", 0.09m, 2), (preview.Problem, preview.SenderName, preview.PartPrice, preview.Drafts.Length));
            var draft = preview.Drafts.Single(x => x.ContactId == jan.Id);
            Assert.Equal(("Jan Fikcyjny", PhoneA, null), (draft.Recipient, draft.Phone, draft.Problem));
            Assert.Equal($"{companyName}: podatek za 11.2026. Ryczałt 850,00 zł do 21.12.2026.", draft.OwnText);
            Assert.Equal($"{companyName}: podatki za 11.2026. Ryczałt 850,00 zł do 21.12.2026, VAT 2 500,00 zł do 28.12.2026.", draft.VatText);
            Assert.Contains("brak numeru telefonu", preview.Drafts.Single(x => x.ContactId == anna.Id).Problem);
            Assert.DoesNotContain("1 700", draft.OwnText + draft.VatText);
            var social = (await Calendar()).Deadlines.First(x => x.Kind == TaxDeadlineKinds.Social);
            Assert.Contains("SMS dotyczy tylko", Assert.Single((await Preview(taxJan, social)).Notes));

            // Własny szablon, nazwa należności i zmienna wypełniana przez operatora; błędnych ustawień serwer nie zapisze.
            var smsPath = root + "/integrations/sms/";
            SaveSmsCompanyRequest Change(string content, params SmsItem[] items) => new(true, null, company.RowVersion)
            {
                DateFormat = "d MMMM",
                Items = [.. SmsItems.BuiltIn.Select(x => x.Code == SmsItems.LumpSum ? x with { Name = "PPE", Decimals = 0 } : x), .. items],
                Templates = [new(0, "Krótki", content, true), new(0, "Drugi", SmsTemplates.Program)]
            };
            var pit4 = new SmsItem("pit_4", "PIT-4", Thousands: ".");
            await Refused(client, HttpMethod.Put, smsPath, Change("{{ pit_4 }}"), HttpStatusCode.BadRequest, "pit_4");
            await Refused(client, HttpMethod.Put, smsPath, Change("x", pit4 with { Thousands = "," }), HttpStatusCode.BadRequest, "sms_settings_invalid");
            var stale = Change("x");
            company = await Ok<SmsCompanyResponse>(client, HttpMethod.Put, smsPath, Change("{{ ryczalt.nazwa }} {{ ryczalt.kwota }} do {{ ryczalt.termin }}, PIT-4 {{ pit_4 }}", pit4));
            await Refused(client, HttpMethod.Put, smsPath, stale, HttpStatusCode.Conflict, "configuration_stale");
            Assert.Equal(["Drugi", "Krótki"], company.Templates.Select(x => x.Name));
            Assert.Equal((" ", 0, "."), (company.Items.Single(x => x.Name == "PPE").Thousands, company.Items.Single(x => x.Name == "PPE").Decimals, company.Items[^1].Thousands));
            Assert.Contains("SmsTemplates", (await db.CompanyProfileChanges.OrderByDescending(x => x.Id).FirstAsync()).AfterJson);
            Assert.Contains("PIT-4", (await Ok<SmsTemplateTest>(client, HttpMethod.Post, smsPath + "template-test", new SmsTemplateTestRequest("PIT-4 {{ pit_4 }}", company.Items, "dd.MM"))).Text);
            Assert.Equal(HttpStatusCode.Forbidden, (await Call(other, HttpMethod.Post, smsPath + "template-test", new SmsTemplateTestRequest("x", null, null))).Status);
            Task<TaxSmsPreview> Filled(int? template, params TaxSmsValue[] values) => Ok<TaxSmsPreview>(client, HttpMethod.Post, sms + "/preview", new TaxSmsPreviewRequest([TaxSmsDeadline.Of(taxJan)], template, values));
            var own = await Filled(null);
            Assert.Equal(("PPE 850 do 21 grudnia, PIT-4 [PIT-4: brak]", "pit_4", 3, "850"), (own.Drafts[0].OwnText, own.Fields.Single().Code, own.Templates.Length, own.Drafts[0].Own[0].AmountText));
            await Refused(client, HttpMethod.Post, sms, Request(Message(own.Drafts[0].OwnText!, [taxJan])), HttpStatusCode.BadRequest, "tax_sms_text");
            Assert.Equal("PPE 850 do 21 grudnia, PIT-4 1.234,50", (await Filled(null, new TaxSmsValue("pit_4", 1234.5m))).Drafts[0].OwnText);
            Assert.StartsWith(companyName, (await Filled(0)).Drafts[0].OwnText);
            Assert.Contains("już nie ma", (await Filled(int.MaxValue)).Notes[^1]);
            // Zamiana nazw i domyślnego w jednym zapisie, potem powrót do ustawień programu.
            company = await Ok<SmsCompanyResponse>(client, HttpMethod.Put, smsPath, new SaveSmsCompanyRequest(true, null, company.RowVersion) { Templates = [.. company.Templates.Select(x => x with { Name = x.Name == "Drugi" ? "Krótki" : "Drugi", IsDefault = !x.IsDefault })] });
            Assert.Equal(("Krótki", SmsTemplates.Program), company.Templates.Where(x => x.IsDefault).Select(x => (x.Name, x.Content)).Single());
            company = await Ok<SmsCompanyResponse>(client, HttpMethod.Put, smsPath, new SaveSmsCompanyRequest(true, null, company.RowVersion) { DateFormat = SmsDates.Default, Items = SmsItems.BuiltIn, Templates = [] });
            Assert.Empty(company.Templates);

            // Odmowy: kwota wspólnika, zmieniona kwota, brak numeru, inny numer niż w podglądzie.
            await Refused(client, HttpMethod.Post, sms, Request(Message("Treść", [taxAnna])), HttpStatusCode.Conflict, "tax_sms_other_owner");
            await Refused(client, HttpMethod.Post, sms, Request(Message("Treść", [taxJan with { Amount = 1m }])), HttpStatusCode.Conflict, "tax_sms_stale");
            await Refused(client, HttpMethod.Post, sms, Request(new TaxSmsMessage(anna.Id, "", "Treść", [TaxSmsDeadline.Of(taxAnna)], false)), HttpStatusCode.Conflict, "tax_sms_recipient");
            await Refused(client, HttpMethod.Post, sms, Request(Message("Treść", [taxJan]) with { Phone = PhoneB }), HttpStatusCode.Conflict, "tax_sms_recipient");
            await Refused(client, HttpMethod.Post, sms, Request(Message("  ", [taxJan])), HttpStatusCode.BadRequest, "tax_sms_text");
            Assert.Empty(await db.TaxNotifications.ToListAsync());

            // Zlecenie: ponowione żądanie zwraca to samo, nowe o tym samym terminie czeka na wynik pierwszego.
            var order = Request(Message(draft.OwnText!, [taxJan]));
            var item = Assert.Single(await Ok<TaxSmsItem[]>(client, HttpMethod.Post, sms, order));
            Assert.Equal((SmsStatuses.Queued, "Jan Fikcyjny"), (item.Status, item.Recipient));
            Assert.Equal(item.Id, Assert.Single(await Ok<TaxSmsItem[]>(client, HttpMethod.Post, sms, order)).Id);
            await Refused(client, HttpMethod.Post, sms, order with { Messages = [Message("Inna", [taxJan])] }, HttpStatusCode.Conflict, "operation_payload_mismatch");
            await Refused(client, HttpMethod.Post, sms, Request(Message("Inna", [taxJan], true)), HttpStatusCode.Conflict, "tax_sms_pending");

            async Task<TaxSmsItem> State(int id) => Assert.Single(await Ok<TaxSmsItem[]>(client, HttpMethod.Get, $"{sms}/state?ids={id}"));
            await service.Run(default);
            item = await State(item.Id);
            Assert.Equal((SmsStatuses.Accepted, 0.089m), (item.Status, item.Cost));
            Assert.Equal(draft.OwnText, Assert.Single(fake.Sent));
            await service.Run(default); // następne sprawdzenie dopiero po 30 s
            Assert.Equal((SmsStatuses.Accepted, 1), ((await State(item.Id)).Status, fake.Sent.Count));
            clock.Advance(TimeSpan.FromMinutes(1)); await service.Run(default);
            Assert.Equal(SmsStatuses.Sent, (await State(item.Id)).Status);
            fake.Delivery = "DELIVRD"; clock.Advance(TimeSpan.FromMinutes(5)); await service.Run(default);
            Assert.Equal((SmsStatuses.Delivered, 1), ((await State(item.Id)).Status, fake.Sent.Count));
            // Przy terminie widać SMS; termin nie jest przez to zrobiony.
            taxJan = await Term(TaxDeadlineKinds.LumpSum, jan.Id);
            Assert.Equal((SmsStatuses.Delivered, 850m, TaxDeadlineStates.Open), (Assert.Single(taxJan.Sms!).Message.Status, taxJan.Sms![0].Amount, taxJan.State));
            Assert.Null((await Term(TaxDeadlineKinds.LumpSum, anna.Id)).Sms);

            // Ponowna wysyłka dopiero po potwierdzeniu. Odpowiedź ginie: powtarza się tylko to samo zapytanie, a SMS wychodzi raz.
            await Refused(client, HttpMethod.Post, sms, Request(Message(draft.OwnText!, [taxJan])), HttpStatusCode.Conflict, "tax_sms_repeat");
            Assert.Equal(item.Id, Assert.Single((await Preview(taxJan)).Drafts.Single(x => x.ContactId == jan.Id).Previous).Id);
            var second = Assert.Single(await Ok<TaxSmsItem[]>(client, HttpMethod.Post, sms, Request(Message("Druga wiadomość", [taxJan], true))));
            fake.After = () => throw new HttpRequestException(HttpRequestError.ResponseEnded);
            await service.Run(default);
            Assert.Equal((SmsStatuses.Sending, 2), ((await State(second.Id)).Status, fake.Sent.Count));
            fake.After = null; clock.Advance(TimeSpan.FromSeconds(31)); await service.Run(default);
            Assert.Equal((SmsStatuses.Accepted, 2), ((await State(second.Id)).Status, fake.Sent.Count));

            // Przerwa dłuższa niż pamięć serwisu: wynik nieustalony i żadnej kolejnej wysyłki.
            var third = Assert.Single(await Ok<TaxSmsItem[]>(client, HttpMethod.Post, sms, Request(Message("Trzecia wiadomość", [taxJan], true))));
            fake.After = () => throw new HttpRequestException(HttpRequestError.ResponseEnded);
            await service.Run(default);
            fake.After = null; clock.Advance(TimeSpan.FromMinutes(4));
            await service.Run(default); clock.Advance(TimeSpan.FromHours(1)); await service.Run(default);
            await GusConfigurationSqlTests.Login(client, admin.UserName!, password); // sesja wygasła po bezczynności
            var lost = await State(third.Id);
            Assert.Equal((SmsStatuses.Unknown, 3), (lost.Status, fake.Sent.Count));
            Assert.Contains("Nie wiadomo", lost.StatusText);

            // Bez internetu nic nie wyszło, więc zlecenie czeka; po godzinie kończy się bez wysyłki.
            var fourth = Assert.Single(await Ok<TaxSmsItem[]>(client, HttpMethod.Post, sms, Request(Message("Czwarta wiadomość", [taxJan], true))));
            fake.Before = () => throw new HttpRequestException(HttpRequestError.NameResolutionError);
            await service.Run(default);
            Assert.Equal(SmsStatuses.Queued, (await State(fourth.Id)).Status);
            clock.Advance(TimeSpan.FromMinutes(61)); await service.Run(default); fake.Before = null; await service.Run(default);
            await GusConfigurationSqlTests.Login(client, admin.UserName!, password);
            Assert.Equal((SmsStatuses.NotSent, 3), ((await State(fourth.Id)).Status, fake.Sent.Count));

            // Taka sama wiadomość w ciągu 5 minut jest odrzucana; brak środków to jawna odmowa, nie „nieustalony”.
            fake.Refusal = "INSUFFICIENTFUNDS";
            var fifth = Assert.Single(await Ok<TaxSmsItem[]>(client, HttpMethod.Post, sms, Request(Message("Piąta wiadomość", [taxJan], true))));
            await service.Run(default);
            var refused = await State(fifth.Id);
            Assert.Equal(SmsStatuses.NotSent, refused.Status); Assert.Contains("Doładuj", refused.StatusText);
            await Refused(client, HttpMethod.Post, sms, Request(Message("Piąta wiadomość", [taxJan], true)), HttpStatusCode.Conflict, "tax_sms_same");
            fake.Refusal = null;

            // Ten sam numer wiadomości dla dwóch SMS-ów nie potwierdza drugiego.
            fake.FixedId = "FIKCYJNY1";
            var sixth = Assert.Single(await Ok<TaxSmsItem[]>(client, HttpMethod.Post, sms, Request(Message("Szósta wiadomość", [taxJan], true))));
            await service.Run(default);
            Assert.Equal(SmsStatuses.Unknown, (await State(sixth.Id)).Status);
            fake.FixedId = null;

            // Wyłączenie przed wysłaniem i odtworzenie kopii: czekające wiadomości nie wychodzą.
            var count = fake.Sent.Count;
            var seventh = Assert.Single(await Ok<TaxSmsItem[]>(client, HttpMethod.Post, sms, Request(Message("Siódma wiadomość", [taxJan], true))));
            company = await Ok<SmsCompanyResponse>(client, HttpMethod.Put, root + "/integrations/sms/", new SaveSmsCompanyRequest(false, null, company.RowVersion));
            await service.Run(default);
            Assert.Equal((SmsStatuses.NotSent, count), ((await State(seventh.Id)).Status, fake.Sent.Count));
            await Ok<SmsCompanyResponse>(client, HttpMethod.Put, root + "/integrations/sms/", new SaveSmsCompanyRequest(true, "Biuro X", company.RowVersion));
            var eighth = Assert.Single(await Ok<TaxSmsItem[]>(client, HttpMethod.Post, sms, Request(Message("Ósma wiadomość", [taxJan], true))));
            await TaxNotificationService.AfterRestore(factory.Create("", A), clock, Guid.NewGuid(), default);
            await service.Run(default);
            Assert.Equal((SmsStatuses.Unknown, count), ((await State(eighth.Id)).Status, fake.Sent.Count));

            // --- Planowanie (§11). Zegar: 10.12.2026 po południu; termin ryczałtu 21.12.2026. ---
            var planned = new DateTimeOffset(2026, 12, 17, 8, 0, 0, TimeSpan.Zero); // 9:00 w Polsce
            TaxSmsRequest Plan(string text, DateTimeOffset at) => Request(Message(text, [taxJan], true) with { SendAt = at });
            foreach (var wrong in new[] { clock.GetUtcNow().AddSeconds(30), clock.GetUtcNow().AddYears(1), planned.AddSeconds(1) })
                await Refused(client, HttpMethod.Post, sms, Plan("Zaplanowana 1", wrong), HttpStatusCode.Conflict, "tax_sms_time");

            // Usługa przekazuje SMS od razu, razem z chwilą wysłania; ponowne obiegi niczego nie powtarzają.
            var plan1 = Assert.Single(await Ok<TaxSmsItem[]>(client, HttpMethod.Post, sms, Plan("Zaplanowana 1", planned)));
            Assert.Equal((SmsStatuses.Queued, planned, false), (plan1.Status, plan1.ScheduledAt, plan1.IsPlanned));
            await service.Run(default);
            Assert.Equal("2026-12-17 09:00:00 +0100", fake.Requests[^1].GetProperty("data").GetProperty("startDateTime").GetString());
            plan1 = await State(plan1.Id);
            Assert.Equal((SmsStatuses.Accepted, true, count + 1), (plan1.Status, plan1.IsPlanned, fake.Sent.Count));
            Assert.True(Assert.Single((await Term(TaxDeadlineKinds.LumpSum, jan.Id)).Sms!, x => x.Message.Id == plan1.Id).Message.IsPlanned);
            await Refused(client, HttpMethod.Post, sms, Request(Message("Zaplanowana 1b", [taxJan])), HttpStatusCode.Conflict, "zaplanowany na 17.12.2026 09:00");
            await Refused(client, HttpMethod.Post, $"{sms}/{plan1.Id}/cancel", new { }, HttpStatusCode.Conflict, "tax_sms_not_queued");
            var asked = fake.Requests.Count;
            clock.Advance(TimeSpan.FromHours(1)); await service.Run(default);
            Assert.Equal(asked, fake.Requests.Count); // przed zaplanowaną chwilą program pyta rzadko

            // Odwołanie przed przekazaniem: SMS nie wychodzi.
            await GusConfigurationSqlTests.Login(client, admin.UserName!, password);
            var plan2 = Assert.Single(await Ok<TaxSmsItem[]>(client, HttpMethod.Post, sms, Plan("Zaplanowana 2", planned)));
            await GusConfigurationSqlTests.Login(other, clerk.UserName!, password);
            Assert.Equal(HttpStatusCode.Forbidden, (await Call(other, HttpMethod.Post, $"{sms}/{plan2.Id}/cancel", new { })).Status);
            Assert.Equal(SmsStatuses.NotSent, Assert.Single(await Ok<TaxSmsItem[]>(client, HttpMethod.Post, $"{sms}/{plan2.Id}/cancel", new { })).Status);
            await service.Run(default);
            Assert.Equal(count + 1, fake.Sent.Count);

            // Brak internetu dłużej niż godzinę nie kończy zaplanowanego zlecenia, a po powrocie sieci wychodzi jeden raz.
            fake.Before = () => throw new HttpRequestException(HttpRequestError.NameResolutionError);
            var plan3 = Assert.Single(await Ok<TaxSmsItem[]>(client, HttpMethod.Post, sms, Plan("Zaplanowana 3", planned)));
            await service.Run(default); clock.Advance(TimeSpan.FromHours(5)); await service.Run(default);
            await GusConfigurationSqlTests.Login(client, admin.UserName!, password);
            Assert.Equal((SmsStatuses.Queued, count + 1), ((await State(plan3.Id)).Status, fake.Sent.Count));
            fake.Before = null; clock.Advance(TimeSpan.FromHours(1)); await service.Run(default); await service.Run(default);
            await GusConfigurationSqlTests.Login(client, admin.UserName!, password);
            Assert.Equal((SmsStatuses.Accepted, count + 2), ((await State(plan3.Id)).Status, fake.Sent.Count));

            // Zerwane połączenie tuż przed zaplanowaną chwilą: potem nie wolno powtórzyć, bo serwis wysłałby SMS od razu.
            var soon = new DateTimeOffset(clock.GetUtcNow().Ticks / TimeSpan.TicksPerMinute * TimeSpan.TicksPerMinute, TimeSpan.Zero).AddMinutes(2);
            var plan5 = Assert.Single(await Ok<TaxSmsItem[]>(client, HttpMethod.Post, sms, Plan("Zaplanowana 5", soon)));
            fake.After = () => throw new HttpRequestException(HttpRequestError.ResponseEnded);
            await service.Run(default);
            Assert.Equal((SmsStatuses.Sending, count + 3), ((await State(plan5.Id)).Status, fake.Sent.Count));
            fake.After = null; clock.Advance(TimeSpan.FromSeconds(125)); asked = fake.Requests.Count; await service.Run(default);
            Assert.Equal((SmsStatuses.Unknown, asked), ((await State(plan5.Id)).Status, fake.Requests.Count));

            // Wyłączony komputer: po uruchomieniu, gdy zaplanowana chwila już minęła, nic nie wychodzi.
            var plan4 = Assert.Single(await Ok<TaxSmsItem[]>(client, HttpMethod.Post, sms, Plan("Zaplanowana 4", planned.AddDays(-5))));
            clock.Advance(TimeSpan.FromDays(3)); await service.Run(default); await service.Run(default);
            await GusConfigurationSqlTests.Login(client, admin.UserName!, password);
            var missed = await State(plan4.Id);
            Assert.Equal((SmsStatuses.NotSent, count + 3), (missed.Status, fake.Sent.Count));
            Assert.Contains("nie wysyła spóźnionych", missed.StatusText);

            // Po zaplanowanej chwili przychodzi doręczenie.
            clock.Advance(planned.AddMinutes(1) - clock.GetUtcNow()); fake.Delivery = "DELIVRD"; await service.Run(default);
            clock.Advance(TimeSpan.FromMinutes(5)); await service.Run(default);
            await GusConfigurationSqlTests.Login(client, admin.UserName!, password);
            plan1 = await State(plan1.Id);
            Assert.Equal((SmsStatuses.Delivered, false, count + 3), (plan1.Status, plan1.IsPlanned, fake.Sent.Count));

            // Propozycja wysyłki jest ustawieniem firmy.
            company = await Ok<SmsCompanyResponse>(client, HttpMethod.Get, smsPath);
            Assert.Equal((2, new TimeOnly(9, 0)), (company.DaysBefore, company.SendTime));
            await Refused(client, HttpMethod.Put, smsPath, new SaveSmsCompanyRequest(true, null, company.RowVersion) { DaysBefore = 31 }, HttpStatusCode.BadRequest, "sms_settings_invalid");
            company = await Ok<SmsCompanyResponse>(client, HttpMethod.Put, smsPath, new SaveSmsCompanyRequest(true, null, company.RowVersion) { DaysBefore = 3, SendTime = new(8, 30) });
            Assert.True(await Preview(taxJan) is { DaysBefore: 3 } proposal && proposal.SendTime == new TimeOnly(8, 30));

            // Historia zmian i dziennik usługi mają przebieg bez klucza, numeru i treści.
            var history = string.Join("\n", await db.DocumentChanges.Where(x => x.RecordType == TaxNotificationService.AuditRecord).Select(x => x.BeforeJson + x.AfterJson).ToListAsync());
            Assert.Contains(SmsStatuses.Delivered, history);
            foreach (var secret in new[] { SmsTests.Key, "600000001", "wiadomość", "Zaplanowana", "850,00" })
            {
                Assert.DoesNotContain(secret, history);
                Assert.DoesNotContain(journal.Lines, x => x.Contains(secret));
            }
            Assert.NotEmpty(journal.Lines);

            // Usunięcie klucza: potwierdzenie, a stan konta znika.
            settings = await Ok<SmsInstallationResponse>(client, HttpMethod.Get, Installation);
            await Refused(client, HttpMethod.Delete, Installation, new DeleteSmsKeyRequest(settings.RowVersion, false), HttpStatusCode.BadRequest, "confirmation_required");
            settings = await Ok<SmsInstallationResponse>(client, HttpMethod.Delete, Installation, new DeleteSmsKeyRequest(settings.RowVersion, true));
            Assert.Equal((false, null, null), (settings.KeyConfigured, settings.Gateway.Balance, settings.Gateway.CheckedAtUtc));
            Assert.Contains("klucza SMS-fly", (await Preview(taxJan)).Problem);
        }
        finally { if (Directory.Exists(keys)) Directory.Delete(keys, true); }
    }

    // Treść, odbiorca i kwoty zapisanej wiadomości są niezmienne także poza programem. Błąd wyzwalacza unieważnia transakcję, więc każda próba ma własną.
    [PreservedVatSqlFact]
    public async Task SavedMessage_CannotBeChangedOrDeleted()
    {
        foreach (var sql in new[] { "UPDATE tax.TaxNotifications SET Text = N'zmieniona' WHERE Id = {0}", "UPDATE tax.TaxNotifications SET PhoneNumber = '+48600000009' WHERE Id = {0}", "UPDATE tax.TaxNotifications SET ScheduledAtUtc = NULL WHERE Id = {0}",
            "DELETE FROM tax.TaxNotifications WHERE Id = {0}", "UPDATE tax.TaxNotificationDeadlines SET Amount = 1 WHERE NotificationId = {0}", "DELETE FROM tax.TaxNotificationDeadlines WHERE NotificationId = {0}" })
        {
            await using var transaction = await PreservedSystemTransaction.Open("Vatowiec_Company_A_Dev");
            using var db = new Contexts(transaction).Create("", A);
            var now = new DateTimeOffset(2026, 12, 10, 9, 0, 0, TimeSpan.Zero);
            var row = new TaxNotification { ContactId = 1, Recipient = "Jan Fikcyjny", PhoneNumber = PhoneA, Text = "Treść", Parts = 1, Provider = "SmsFly", SenderName = "FIRMA", CreatedAtUtc = now, StatusAtUtc = now, ActorName = "fikcyjny" };
            row.Deadlines.Add(new TaxNotificationDeadline { Kind = TaxDeadlineKinds.VatPayment, Period = 202611, Date = new(2026, 12, 28), Amount = 2500m });
            db.TaxNotifications.Add(row);
            await db.SaveChangesAsync();
            row.Status = SmsStatuses.Sending; // przebieg wysyłki zmienia się normalnie
            await db.SaveChangesAsync();
            var error = await Assert.ThrowsAsync<SqlException>(() => db.Database.ExecuteSqlRawAsync(sql, row.Id));
            // Usunięcie samej wiadomości wstrzymują już jej terminy (klucz obcy), których też nie da się usunąć.
            Assert.True(error.Number == (sql.StartsWith("DELETE FROM tax.TaxNotifications ") ? 547 : 51105), $"{sql}: {error.Number} {error.Message}");
        }
    }
}
