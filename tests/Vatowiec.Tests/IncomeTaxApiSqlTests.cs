using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using Microsoft.AspNetCore.DataProtection;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Identity;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.Data.SqlClient;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using Microsoft.Extensions.Logging;
using Vatowiec.Core.Application;
using Vatowiec.Core.Domain;
using Vatowiec.Core.Infrastructure.Identity;
using Vatowiec.Core.Infrastructure.Persistence;
using Vatowiec.SharedContracts;

namespace Vatowiec.Tests;

// ADR-084 §6–§8: zaliczki przez API — obliczenie z księgi, zapis kolejnych niezmiennych wersji, dane zmienione po obliczeniu,
// zamknięty okres PIT, wpłaty, korekty, straty (osobne prawo) i podstawa uproszczona. Rok 2027 (jedyny przyszły rok z regułami);
// wszystko w transakcjach wycofywanych na końcu.
[Collection("LocalSql")]
[Trait("Category", "SqlIntegration")]
public sealed class IncomeTaxApiSqlTests
{
    private static readonly Guid A = Guid.Parse("aaaaaaaa-0000-4000-8000-000000000001");
    private static readonly JsonSerializerOptions Web = new(JsonSerializerDefaults.Web);

    private sealed class Contexts(PreservedSystemTransaction a) : ICompanyDatabaseContextFactory
    {
        public CompanyDbContext Create(string connectionString, Guid companyId) =>
            new(new DbContextOptionsBuilder<CompanyDbContext>(a.CompanyOptions).Options, new CompanyContext(companyId));
    }

    private static async Task<T> Ok<T>(Task<HttpResponseMessage> request)
    {
        using var response = await request;
        Assert.True(response.StatusCode == HttpStatusCode.OK, $"{(int)response.StatusCode} {await response.Content.ReadAsStringAsync()}");
        return (await response.Content.ReadFromJsonAsync<T>(Web))!;
    }

    private static async Task Refused(Task<HttpResponseMessage> request, HttpStatusCode status, string code)
    {
        using var response = await request;
        var text = await response.Content.ReadAsStringAsync();
        Assert.True(response.StatusCode == status, $"{(int)response.StatusCode} {text}");
        Assert.Contains(code, text);
    }

    [PreservedVatSqlFact]
    public async Task CalculateSaveVersionsPaymentsLossesAndSimplified_AllRolledBack()
    {
        await using var central = await PreservedSystemTransaction.Open();
        await using var first = await PreservedSystemTransaction.Open("Vatowiec_Company_A_Dev");
        var factory = new Contexts(first);
        using var app = new WebApplicationFactory<Program>().WithWebHostBuilder(builder =>
        {
            builder.UseEnvironment("Development"); builder.ConfigureLogging(log => log.ClearProviders());
            builder.ConfigureServices(services =>
            {
                services.RemoveAll<SystemDbContext>(); services.AddScoped(_ => central.Context());
                services.RemoveAll<ICompanyDatabaseContextFactory>(); services.AddSingleton<ICompanyDatabaseContextFactory>(factory);
                services.AddDataProtection().UseEphemeralDataProtectionProvider();
                services.AddScoped(_ => ProductionRegistryTests.Settings("Mock"));
            });
        });
        using var scope = app.Services.CreateScope(); var system = scope.ServiceProvider.GetRequiredService<SystemDbContext>();
        var users = scope.ServiceProvider.GetRequiredService<UserManager<ApplicationUser>>();
        var password = "Fixture!a1-" + Guid.NewGuid().ToString("N");
        var owner = new ApplicationUser { Id = Guid.NewGuid(), UserName = "fixture-pit-owner-" + Guid.NewGuid().ToString("N") };
        var editor = new ApplicationUser { Id = Guid.NewGuid(), UserName = "fixture-pit-editor-" + Guid.NewGuid().ToString("N") };
        var clerk = new ApplicationUser { Id = Guid.NewGuid(), UserName = "fixture-pit-clerk-" + Guid.NewGuid().ToString("N") };
        foreach (var user in new[] { owner, editor, clerk }) Assert.True((await users.CreateAsync(user, password)).Succeeded);
        const CompanyPermission view = CompanyPermission.ViewProfile | CompanyPermission.ViewDocuments;
        system.CompanyAccesses.Add(new(owner.Id, A, view | CompanyPermission.EditDocuments | CompanyPermission.ManageCompanyTaxSettings));
        system.CompanyAccesses.Add(new(editor.Id, A, view | CompanyPermission.EditDocuments));
        system.CompanyAccesses.Add(new(clerk.Id, A, view));
        await system.SaveChangesAsync();
        HttpClient Client() => app.CreateClient(new() { BaseAddress = new("https://localhost"), AllowAutoRedirect = false });
        using var ownerClient = Client(); using var editorClient = Client(); using var clerkClient = Client();
        await GusConfigurationSqlTests.Login(ownerClient, owner.UserName!, password);
        await GusConfigurationSqlTests.Login(editorClient, editor.UserName!, password);
        await GusConfigurationSqlTests.Login(clerkClient, clerk.UserName!, password);
        var company = $"/api/v1/companies/{A}";
        var root = company + "/income-tax";
        using var db = factory.Create("", A);

        // Własne dane roku 2027 — zastane (gdyby były) znikają tylko w tej, wycofywanej transakcji.
        await db.KpirEntries.Where(x => x.Period >= 202701 && x.Period <= 202712).ExecuteDeleteAsync();
        await db.SocialContributions.Where(x => x.PaidOn >= new DateOnly(2027, 1, 1) && x.PaidOn <= new DateOnly(2027, 12, 31)).ExecuteDeleteAsync();
        await db.ClosedPeriods.Where(x => x.Period >= 202701 && x.Period <= 202712).ExecuteDeleteAsync();
        await db.TaxYearSettings.ExecuteDeleteAsync();
        await db.KpirInventories.ExecuteDeleteAsync();
        await db.ContractorContacts.Where(x => x.ContractorId == 0 && x.PositionId == ContactPosition.OwnerId).ExecuteDeleteAsync();

        // Bez podatnika i bez formy opodatkowania program niczego nie liczy — mówi, czego brakuje.
        Task<IncomeTaxYearResponse> Year(string query = "") => Ok<IncomeTaxYearResponse>(clerkClient.GetAsync(root + "/2027" + query));
        Assert.Contains("Właściciel", (await Year()).Problem);
        Task<IncomeTaxYearResponse[]> Everyone(string query = "") => Ok<IncomeTaxYearResponse[]>(clerkClient.GetAsync(root + "/2027/all" + query)); // §11.8
        Assert.Contains("Właściciel", Assert.Single(await Everyone()).Problem);
        await Refused(clerkClient.GetAsync(root + "/1/all"), HttpStatusCode.BadRequest, "validation_failed");
        var contact = new ContractorContact(0, "Fikcyjny") { FirstName = "Jan", PositionId = ContactPosition.OwnerId, TaxOfficeCode = "1210" };
        db.ContractorContacts.Add(contact);
        var kind = (await db.DocumentKinds.AsNoTracking().SingleAsync(x => x.Symbol == "FS")).Id;
        var document = new Document { DocumentKindId = kind, Number = "FIX-ADR084/1", IssueDate = new(2027, 1, 10) };
        db.Documents.Add(document);
        await db.SaveChangesAsync();
        var entry = new KpirEntry { DocumentId = document.Id, Period = 202701, EventDate = new(2027, 1, 10), ProofNumber = document.Number, SalesRevenue = 100_000m, OtherExpenses = 40_000m };
        db.KpirEntries.Add(entry);
        await db.SaveChangesAsync();
        Assert.Contains("Nie ustalono formy", (await Year()).Problem);
        await Ok<JsonElement>(ownerClient.PutAsJsonAsync(company + "/tax-settings/years/2027/1",
            new TaxYearSettingRequest(IncomeTaxForms.Scale, AdvancePaymentModes.Monthly, VatStatuses.Active, null), Web));

        // 60 000 · 12 % − 3 600 = 3 600.
        var year = await Year();
        Assert.Null(year.Problem);
        Assert.Equal((contact.Id, IncomeTaxForms.Scale, "PIT-2027-1", false), (year.ContactId!.Value, year.Form, year.RulesVersion, year.CanEditLosses));
        Assert.Equal("Jan Fikcyjny", Assert.Single(year.Owners).Name);
        Assert.Equal(JsonSerializer.Serialize(year), JsonSerializer.Serialize(Assert.Single(await Everyone($"?withInventory={contact.Id}&withInventory={int.MaxValue}&withoutInventory=1"))));
        Assert.True(Assert.Single(await Ok<IncomeTaxYearResponse[]>(ownerClient.GetAsync(root + "/2027/all"))).CanEditLosses);
        var january = Assert.Single(year.Periods);
        Assert.Equal((202701, 60_000m, 3_600m, 3_600m, (IncomeTaxSaved?)null), (january.Values.Period, january.Values.Income, january.Values.Due!.Value, january.Values.ToPay!.Value, january.Saved));

        // Zapis: prawo do zmian, ponowienie tej samej operacji bez drugiej wersji, ten sam wynik — bez identycznej wersji.
        var save = new IncomeTaxSaveRequest(Guid.NewGuid(), contact.Id, 202701, january.Token);
        Assert.Equal(HttpStatusCode.Forbidden, (await clerkClient.PostAsJsonAsync(root + "/calculations", save, Web)).StatusCode);
        var saved = await Ok<IncomeTaxSaved>(editorClient.PostAsJsonAsync(root + "/calculations", save, Web));
        Assert.Equal((1, 3_600m, editor.UserName), (saved.Version, saved.Values.ToPay!.Value, saved.ActorName));
        Assert.Equal(saved.Id, (await Ok<IncomeTaxSaved>(editorClient.PostAsJsonAsync(root + "/calculations", save, Web))).Id);
        Assert.Equal(saved.Id, (await Ok<IncomeTaxSaved>(ownerClient.PostAsJsonAsync(root + "/calculations", save with { OperationId = Guid.NewGuid() }, Web))).Id);
        await Refused(editorClient.PostAsJsonAsync(root + "/calculations", save with { Period = 202702 }, Web), HttpStatusCode.Conflict, "operation_payload_mismatch");
        january = Assert.Single((await Year()).Periods);
        Assert.Equal((1, false), (january.Saved!.Version, january.ChangedAfterSave));

        // Wydruk roku według szablonu instalacji — kwoty zapisanej wersji, urząd z karty właściciela.
        using (var printed = await clerkClient.GetAsync(root + $"/2027/print?contactId={contact.Id}"))
        {
            var html = (await printed.Content.ReadAsStringAsync()).Replace('\u00a0', ' ').Replace('\u202f', ' ');
            Assert.True(printed.StatusCode == HttpStatusCode.OK, html);
            Assert.Contains("Jan Fikcyjny", html);
            Assert.Contains("3 600,00", html);
            Assert.Contains("wersja 1, " + editor.UserName, html);
            Assert.Contains("Urząd skarbowy:", html);
        }

        // Zmiana księgi: zapisana wersja zostaje, ekran pokazuje różnicę; stary wynik nie daje się zapisać; nowy — wersja 2.
        entry.OtherExpenses = 30_000m;
        await db.SaveChangesAsync();
        var stale = january.Token;
        january = Assert.Single((await Year()).Periods);
        Assert.Equal((4_800m, true, 3_600m), (january.Values.Due!.Value, january.ChangedAfterSave, january.Saved!.Values.Due!.Value));
        await Refused(editorClient.PostAsJsonAsync(root + "/calculations", new IncomeTaxSaveRequest(Guid.NewGuid(), contact.Id, 202701, stale), Web), HttpStatusCode.Conflict, "income_tax_stale");
        Assert.Equal(2, (await Ok<IncomeTaxSaved>(editorClient.PostAsJsonAsync(root + "/calculations", new IncomeTaxSaveRequest(Guid.NewGuid(), contact.Id, 202701, january.Token), Web))).Version);
        var history = await Ok<IncomeTaxSaved[]>(clerkClient.GetAsync(root + $"/calculations?contactId={contact.Id}&period=202701"));
        Assert.Equal([(2, 4_800m), (1, 3_600m)], history.Select(x => (x.Version, x.Values.Due!.Value)));

        // Korekta (zły dług dłużnika) i wpłata; wpłata nie oznacza, że rozliczenie się zmieniło.
        var adjustment = new TaxAdjustmentDraft(contact.Id, 202701, TaxAdjustmentKinds.UnpaidLiability, 10_000m, DocumentId: document.Id);
        Assert.Equal(HttpStatusCode.Forbidden, (await clerkClient.PostAsJsonAsync(root + "/adjustments", new IncomeTaxWriteRequest<TaxAdjustmentDraft>(adjustment, OperationId: Guid.NewGuid()), Web)).StatusCode);
        await Refused(editorClient.PostAsJsonAsync(root + "/adjustments", new IncomeTaxWriteRequest<TaxAdjustmentDraft>(adjustment with { Amount = -1 }, OperationId: Guid.NewGuid()), Web), HttpStatusCode.BadRequest, "validation_failed");
        await Refused(editorClient.PostAsJsonAsync(root + "/adjustments", new IncomeTaxWriteRequest<TaxAdjustmentDraft>(adjustment with { ContactId = int.MaxValue }, OperationId: Guid.NewGuid()), Web), HttpStatusCode.NotFound, "taxpayer_not_found");
        var add = new IncomeTaxWriteRequest<TaxAdjustmentDraft>(adjustment, OperationId: Guid.NewGuid());
        var added = await Ok<TaxAdjustmentItem>(editorClient.PostAsJsonAsync(root + "/adjustments", add, Web));
        Assert.Equal((document.Number, added.Id), (added.DocumentNumber, (await Ok<TaxAdjustmentItem>(editorClient.PostAsJsonAsync(root + "/adjustments", add, Web))).Id));
        var payment = await Ok<IncomeTaxPaymentItem>(editorClient.PostAsJsonAsync(root + "/payments",
            new IncomeTaxWriteRequest<IncomeTaxPaymentDraft>(new(contact.Id, 202701, new(2027, 2, 22), 5_000m), OperationId: Guid.NewGuid()), Web));
        year = await Year();
        Assert.Equal((6_000m, 1_000m, true), (year.Periods[0].Values.Due!.Value, year.Periods[0].Values.Remaining!.Value, year.Periods[0].ChangedAfterSave));
        Assert.Equal(document.Number, Assert.Single(year.Adjustments).DocumentNumber);
        var changed = await Ok<TaxAdjustmentItem>(editorClient.PutAsJsonAsync(root + $"/adjustments/{added.Id}", new IncomeTaxWriteRequest<TaxAdjustmentDraft>(adjustment with { Amount = 20_000m }, added.RowVersion), Web));
        await Refused(editorClient.PutAsJsonAsync(root + $"/adjustments/{added.Id}", new IncomeTaxWriteRequest<TaxAdjustmentDraft>(adjustment, added.RowVersion), Web), HttpStatusCode.Conflict, "income_tax_item_conflict");

        // Niezapłacone faktury: dokument z księgi z terminem płatności, 90. dzień w roku; po dodaniu korekty znika z podpowiedzi.
        Task<IncomeTaxUnpaidCandidate[]> Unpaid(int forYear = 2027) => Ok<IncomeTaxUnpaidCandidate[]>(clerkClient.GetAsync(root + $"/{forYear}/unpaid?contactId={contact.Id}"));
        Assert.DoesNotContain(await Unpaid(), x => x.DocumentId == document.Id);
        db.DocumentPayments.Add(new DocumentPayment { DocumentId = document.Id, PaymentKind = DocumentPaymentKind.Due, Date = new(2027, 1, 20) });
        await db.SaveChangesAsync();
        var unpaid = Assert.Single(await Unpaid(), x => x.DocumentId == document.Id);
        Assert.Equal((TaxAdjustmentKinds.UnpaidReceivable, new DateOnly(2027, 4, 20), 202704, 100_000m, 100_000m), (unpaid.Kind, unpaid.Day90, unpaid.Period, unpaid.LedgerAmount, unpaid.Amount!.Value));
        Assert.Contains("bez NIP", unpaid.Exclusion); // dokument bez strony — program tego nie zgaduje
        Assert.DoesNotContain(await Unpaid(2026), x => x.DocumentId == document.Id);
        var reduced = await Ok<TaxAdjustmentItem>(editorClient.PostAsJsonAsync(root + "/adjustments", new IncomeTaxWriteRequest<TaxAdjustmentDraft>(
            new(contact.Id, unpaid.Period, unpaid.Kind, unpaid.Amount, DocumentId: document.Id), OperationId: Guid.NewGuid()), Web));
        Assert.DoesNotContain(await Unpaid(), x => x.DocumentId == document.Id);
        await Refused(clerkClient.GetAsync(root + "/2027/unpaid?contactId=" + int.MaxValue), HttpStatusCode.NotFound, "taxpayer_not_found");
        await Ok<IncomeTaxDeleted>(editorClient.DeleteAsync(root + $"/adjustments/{reduced.Id}?rowVersion={Uri.EscapeDataString(reduced.RowVersion)}"));

        // Zamknięty okres PIT: bez rozliczenia i korekt, wpłata nadal dozwolona.
        await Ok<JsonElement>(ownerClient.PostAsJsonAsync(company + "/tax-settings/closed-periods", new ClosedPeriodsRequest(ClosedPeriodAreas.Pit, [202701]), Web));
        january = (await Year()).Periods[0];
        Assert.True(january.IsClosed);
        await Refused(editorClient.PostAsJsonAsync(root + "/calculations", new IncomeTaxSaveRequest(Guid.NewGuid(), contact.Id, 202701, january.Token), Web), HttpStatusCode.Conflict, ClosedPeriodGuard.Code);
        await Refused(editorClient.DeleteAsync(root + $"/adjustments/{added.Id}?rowVersion={Uri.EscapeDataString(changed.RowVersion)}"), HttpStatusCode.Conflict, ClosedPeriodGuard.Code);
        payment = await Ok<IncomeTaxPaymentItem>(editorClient.PutAsJsonAsync(root + $"/payments/{payment.Id}", new IncomeTaxWriteRequest<IncomeTaxPaymentDraft>(payment.Value with { Amount = 4_000m }, payment.RowVersion), Web));
        await Ok<JsonElement>(ownerClient.DeleteAsync(company + "/tax-settings/closed-periods/PIT/202701"));
        await Ok<IncomeTaxDeleted>(editorClient.DeleteAsync(root + $"/adjustments/{added.Id}?rowVersion={Uri.EscapeDataString(changed.RowVersion)}"));
        await Refused(editorClient.DeleteAsync(root + $"/payments/{payment.Id}?rowVersion=AAAAAAAAAAA="), HttpStatusCode.Conflict, "income_tax_item_conflict");

        // Strata: osobne prawo, limit odliczenia, druga strata za ten sam rok; zmiana samego odliczenia podnosi wersję.
        var loss = new TaxLossDraft(contact.Id, 2025, 40_000m, Deductions: [new(2027, 20_000m, TaxLossDeductionKinds.Half)]);
        await Refused(editorClient.PostAsJsonAsync(root + "/losses", new IncomeTaxWriteRequest<TaxLossDraft>(loss, OperationId: Guid.NewGuid()), Web), HttpStatusCode.Forbidden, "tax_settings_permission_denied");
        await Refused(ownerClient.PostAsJsonAsync(root + "/losses", new IncomeTaxWriteRequest<TaxLossDraft>(loss with { Deductions = [new(2027, 25_000m, TaxLossDeductionKinds.Half)] }, OperationId: Guid.NewGuid()), Web), HttpStatusCode.BadRequest, "najwyżej");
        var lost = await Ok<TaxLossItem>(ownerClient.PostAsJsonAsync(root + "/losses", new IncomeTaxWriteRequest<TaxLossDraft>(loss, OperationId: Guid.NewGuid()), Web));
        await Refused(ownerClient.PostAsJsonAsync(root + "/losses", new IncomeTaxWriteRequest<TaxLossDraft>(loss, OperationId: Guid.NewGuid()), Web), HttpStatusCode.Conflict, "income_tax_duplicate");
        january = (await Year()).Periods[0];
        Assert.Equal((20_000m, 2_400m), (january.Values.LossDeduction, january.Values.Due!.Value)); // 50 000 · 12 % − 3 600
        var less = await Ok<TaxLossItem>(ownerClient.PutAsJsonAsync(root + $"/losses/{lost.Id}", new IncomeTaxWriteRequest<TaxLossDraft>(loss with { Deductions = [new(2027, 10_000m, TaxLossDeductionKinds.Half)] }, lost.RowVersion), Web));
        Assert.NotEqual(lost.RowVersion, less.RowVersion);
        Assert.Equal(10_000m, Assert.Single(less.Value.Deductions!).Amount);
        await Ok<IncomeTaxDeleted>(ownerClient.DeleteAsync(root + $"/losses/{lost.Id}?rowVersion={Uri.EscapeDataString(less.RowVersion)}"));

        // Zaliczki uproszczone: 1/12 podatku od dochodu z zeznania (150 000 za 2025 r.), niezależnie od księgi.
        var setting = (await db.TaxYearSettings.AsNoTracking().SingleAsync(x => x.Year == 2027 && x.FromMonth == 1));
        await Ok<JsonElement>(ownerClient.PutAsJsonAsync(company + "/tax-settings/years/2027/1",
            new TaxYearSettingRequest(IncomeTaxForms.Scale, AdvancePaymentModes.Simplified, VatStatuses.Active, null, Convert.ToBase64String(setting.RowVersion)), Web));
        year = await Year();
        Assert.True(year.Problem is not null || year.Periods[0].Values.Blocking.Length > 0); // bez podstawy z zeznania nie ma kwoty
        await Refused(editorClient.PostAsJsonAsync(root + "/simplified-bases", new IncomeTaxWriteRequest<TaxSimplifiedBaseDraft>(new(contact.Id, 202701, 2026, 1), OperationId: Guid.NewGuid()), Web), HttpStatusCode.BadRequest, "validation_failed");
        await Ok<TaxSimplifiedBaseItem>(editorClient.PostAsJsonAsync(root + "/simplified-bases", new IncomeTaxWriteRequest<TaxSimplifiedBaseDraft>(new(contact.Id, 202701, 2025, 150_000m), OperationId: Guid.NewGuid()), Web));
        january = (await Year()).Periods[0];
        // 120 000 · 12 % + 30 000 · 32 % − 3 600 = 20 400; 1/12 = 1 700.
        Assert.Equal((1_700m, 150_000m, 2025), (january.Values.Due!.Value, january.Values.SimplifiedIncome!.Value, january.Values.SimplifiedReturnYear!.Value));

        // Zapisanych wersji nie da się zmienić ani usunąć — także poza programem (wyzwalacz); audyt każdej zmiany.
        // Błąd wyzwalacza unieważnia transakcję, dlatego sprawdzany na końcu.
        Assert.Equal(2, await db.DocumentChanges.CountAsync(x => x.ActorId == editor.Id && x.RecordType == "IncomeTaxCalculation"));
        Assert.Equal(5, await db.DocumentChanges.CountAsync(x => x.ActorId == editor.Id && x.RecordType == "TaxAdjustment"));
        Assert.Equal(3, await db.DocumentChanges.CountAsync(x => x.ActorId == owner.Id && x.RecordType == "TaxLoss"));
        var error = await Assert.ThrowsAsync<SqlException>(() => db.IncomeTaxCalculations.Where(x => x.Id == saved.Id).ExecuteUpdateAsync(x => x.SetProperty(p => p.Due, 1m)));
        Assert.True(SqlErrors.IsImmutableHistory(error), error.Message);
    }
}
