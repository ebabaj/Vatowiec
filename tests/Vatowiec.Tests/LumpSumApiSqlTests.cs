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

// ADR-085: ewidencja przychodów i ryczałt przez API — stawka podstawowa, dokumenty do ujęcia, zapis, konflikty, zamknięty okres,
// wpis bez dokumentu i zbiorczy, a z ewidencji rozliczenie właściciela z najmem prywatnym i niezmiennymi wersjami. Rok 2027 (reguły
// znane, bez danych bieżących); wszystko w transakcjach wycofywanych na końcu.
[Collection("LocalSql")]
[Trait("Category", "SqlIntegration")]
public sealed class LumpSumApiSqlTests
{
    private static readonly Guid A = Guid.Parse("aaaaaaaa-0000-4000-8000-000000000001");
    private static readonly JsonSerializerOptions Web = new(JsonSerializerDefaults.Web);

    private sealed class Contexts(PreservedSystemTransaction a) : ICompanyDatabaseContextFactory
    {
        public CompanyDbContext Create(string connectionString, Guid companyId) =>
            new(new DbContextOptionsBuilder<CompanyDbContext>(a.CompanyOptions).Options, new CompanyContext(companyId));
    }

    private static async Task<T> Ok<T>(Task<HttpResponseMessage> request, HttpStatusCode status = HttpStatusCode.OK)
    {
        using var response = await request;
        Assert.True(response.StatusCode == status, $"{(int)response.StatusCode} {await response.Content.ReadAsStringAsync()}");
        return (await response.Content.ReadFromJsonAsync<T>(Web))!;
    }

    private static async Task Refused(Task<HttpResponseMessage> request, HttpStatusCode status, string code)
    {
        using var response = await request;
        var text = await response.Content.ReadAsStringAsync();
        Assert.True(response.StatusCode == status, $"{(int)response.StatusCode} {text}");
        Assert.Contains(code, text);
    }

    private static string V(string rowVersion) => "?rowVersion=" + Uri.EscapeDataString(rowVersion);

    [PreservedVatSqlFact]
    public async Task RecordsAndSettlement_AllRolledBack()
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
        var owner = new ApplicationUser { Id = Guid.NewGuid(), UserName = "fixture-ryc-owner-" + Guid.NewGuid().ToString("N") };
        var clerk = new ApplicationUser { Id = Guid.NewGuid(), UserName = "fixture-ryc-clerk-" + Guid.NewGuid().ToString("N") };
        foreach (var user in new[] { owner, clerk }) Assert.True((await users.CreateAsync(user, password)).Succeeded);
        const CompanyPermission view = CompanyPermission.ViewProfile | CompanyPermission.ViewDocuments;
        system.CompanyAccesses.Add(new(owner.Id, A, view | CompanyPermission.EditDocuments | CompanyPermission.ManageCompanyTaxSettings));
        system.CompanyAccesses.Add(new(clerk.Id, A, view));
        await system.SaveChangesAsync();
        using var edit = app.CreateClient(new() { BaseAddress = new("https://localhost"), AllowAutoRedirect = false });
        using var read = app.CreateClient(new() { BaseAddress = new("https://localhost"), AllowAutoRedirect = false });
        await GusConfigurationSqlTests.Login(edit, owner.UserName!, password);
        await GusConfigurationSqlTests.Login(read, clerk.UserName!, password);
        var root = $"/api/v1/companies/{A}";
        using var db = factory.Create("", A);

        // Własne dane roku 2027 — zastane (gdyby były) znikają tylko w tej, wycofywanej transakcji.
        await db.KpirEntries.Where(x => x.Period >= 202701 && x.Period <= 202712).ExecuteDeleteAsync();
        await db.RevenueEntries.ExecuteDeleteAsync();
        await db.SocialContributions.Where(x => x.PaidOn >= new DateOnly(2027, 1, 1) && x.PaidOn <= new DateOnly(2027, 12, 31)).ExecuteDeleteAsync();
        await db.ClosedPeriods.Where(x => x.Period >= 202701 && x.Period <= 202712).ExecuteDeleteAsync();
        await db.TaxYearSettings.ExecuteDeleteAsync();
        await db.ContractorContacts.Where(x => x.ContractorId == 0 && x.PositionId == ContactPosition.OwnerId).ExecuteDeleteAsync();

        // Stawka podstawowa: tylko przy ryczałcie i tylko ze wzoru ewidencji.
        var setting = new TaxYearSettingRequest(IncomeTaxForms.LumpSum, AdvancePaymentModes.Monthly, VatStatuses.Active, null, LumpSumRate: 8.5m);
        await Refused(edit.PutAsJsonAsync(root + "/tax-settings/years/2027/1", setting with { IncomeTaxForm = IncomeTaxForms.Scale }, Web), HttpStatusCode.BadRequest, "LumpSumRate");
        await Refused(edit.PutAsJsonAsync(root + "/tax-settings/years/2027/1", setting with { LumpSumRate = 9 }, Web), HttpStatusCode.BadRequest, "LumpSumRate");
        var settings = await Ok<CompanyTaxSettingsResponse>(edit.PutAsJsonAsync(root + "/tax-settings/years/2027/1", setting, Web));
        Assert.Equal(8.5m, Assert.Single(settings.TaxYears).LumpSumRate);

        // Faktura: jedna pozycja ze stawką 12% z kategorii, druga bez kategorii — stawka podstawowa 8,5%.
        var it = (await db.AccountingCategories.AsNoTracking().SingleAsync(x => x.Code == "RYC-12")).Id;
        var fs = (await db.DocumentKinds.AsNoTracking().SingleAsync(x => x.Symbol == "FS")).Id;
        async Task<DocumentResponse> Document(string suffix, params DocumentLineData[] lines) => await Ok<DocumentResponse>(edit.PostAsJsonAsync(root + "/documents",
            new DocumentWriteRequest(new(new(fs, Number: $"FIX-ADR085/{suffix}/" + Guid.NewGuid().ToString("N")[..8], IssueDate: new(2027, 1, 12), SaleDate: new(2027, 1, 10),
                AuthorContractorId: Contractor.OwnCompanyId), Lines: lines), OperationId: Guid.NewGuid()), Web), HttpStatusCode.Created);
        var document = await Document("1", new(LineNumber: 1, Name: "Program", AccountingCategoryId: it, NetAmount: 10_000, VatAmount: 2_300),
            new(LineNumber: 2, Name: "Usługa bez kategorii", NetAmount: 2_000, VatAmount: 460));
        var entries = root + $"/documents/{document.Id}/revenue-entries";
        Task<RevenuePendingDocument[]> Pending() => Ok<RevenuePendingDocument[]>(read.GetAsync(root + "/revenue-entries/202701/pending"));
        var pending = Assert.Single(await Pending(), x => x.DocumentId == document.Id);
        Assert.Equal((true, (string?)null, new DateOnly(2027, 1, 10)), (pending.DefaultRate, pending.Problem, pending.Date!.Value));
        Assert.Equal([12m, 8.5m], pending.Rates);
        // ADR-092 §3.4: liczby przy zakładkach miesięcy zgodne z listą „do ujęcia”.
        Assert.Equal((await Pending()).Length, Assert.Single(await Ok<DocumentMonthCount[]>(read.GetAsync(root + "/revenue-entries/202701/pending/months?to=202712")), x => x.Period == 202701).Incomplete);
        var proposal = await Ok<RevenueProposal>(read.PostAsJsonAsync(entries + "/proposal", new { }, Web));
        Assert.Empty(proposal.Blocking);
        Assert.Equal(8.5m, proposal.DefaultRate);
        var draft = Assert.Single(proposal.Entries);
        Assert.Equal((202701, 12_000m), (draft.Period, draft.Total));

        // Zapis: prawo, ponowienie, inna treść, drugi wpis, usunięcie dokumentu, rozłączność z księgą.
        var save = new RevenueSaveRequest(Guid.NewGuid(), proposal.DocumentRowVersion, proposal.Entries);
        Assert.Equal(HttpStatusCode.Forbidden, (await read.PostAsJsonAsync(entries, save, Web)).StatusCode);
        var saved = await Ok<RevenueDocumentEntries>(edit.PostAsJsonAsync(entries, save, Web));
        Assert.True(saved.KeepsRecords);
        var entry = Assert.Single(saved.Entries);
        Assert.NotNull(entry.Entry.EntryDate);
        Assert.Equal(entry.Id, Assert.Single((await Ok<RevenueDocumentEntries>(edit.PostAsJsonAsync(entries, save, Web))).Entries).Id);
        await Refused(edit.PostAsJsonAsync(entries, save with { Entries = [draft with { Notes = "inna" }] }, Web), HttpStatusCode.Conflict, "operation_payload_mismatch");
        await Refused(edit.PostAsJsonAsync(entries, save with { OperationId = Guid.NewGuid() }, Web), HttpStatusCode.Conflict, "revenue_document_registered");
        await Refused(edit.DeleteAsync(root + $"/documents/{document.Id}" + V(document.RowVersion)), HttpStatusCode.Conflict, DocumentConfirmation.Code);
        Assert.Contains("ewidencji przychodów", Assert.Single((await Ok<KpirProposal>(edit.PostAsJsonAsync(root + $"/documents/{document.Id}/kpir/proposal", new { }, Web))).Blocking));
        Assert.DoesNotContain(await Pending(), x => x.DocumentId == document.Id);

        // Zmiana samych kwot podnosi wersję wpisu; stara wersja nie nadpisuje; wpis bez kwot jest odrzucony.
        var update = new RevenueUpdateRequest(entry.RowVersion, entry.Entry.WithAmount(8.5m, null).WithAmount(12, 12_000));
        var changed = await Ok<RevenueEntryItem>(edit.PutAsJsonAsync(root + $"/revenue-entries/entries/{entry.Id}", update, Web));
        Assert.Equal((12_000m, (decimal?)null, entry.Entry.EntryDate), (changed.Entry.Amount(12)!.Value, changed.Entry.Amount(8.5m), changed.Entry.EntryDate));
        Assert.NotEqual(entry.RowVersion, changed.RowVersion);
        await Refused(edit.PutAsJsonAsync(root + $"/revenue-entries/entries/{entry.Id}", update, Web), HttpStatusCode.Conflict, "revenue_entry_conflict");
        await Refused(edit.PutAsJsonAsync(root + $"/revenue-entries/entries/{entry.Id}", new RevenueUpdateRequest(changed.RowVersion, changed.Entry with { Amounts = [] }), Web), HttpStatusCode.BadRequest, "Amounts");

        // Wpis bez dokumentu (raport kasy) i wpis zbiorczy.
        var receipts = new RevenueCreateRequest(Guid.NewGuid(), new(202702, new(2027, 2, 28), [new(3, 5_000)], ProofNumber: "Raport miesięczny 2/2027"));
        var cash = await Ok<RevenueEntryItem>(edit.PostAsJsonAsync(root + "/revenue-entries", receipts, Web));
        Assert.Equal((cash.Id, (int?)null, 2), ((await Ok<RevenueEntryItem>(edit.PostAsJsonAsync(root + "/revenue-entries", receipts, Web))).Id, cash.DocumentId, cash.Lp));
        var second = await Document("2", new DocumentLineData(LineNumber: 1, Name: "Usługa", NetAmount: 1_000, VatAmount: 230));
        var batch = await Ok<RevenueBatchResponse>(edit.PostAsJsonAsync(root + "/revenue-entries/batch", new RevenueBatchRequest([second.Id, document.Id],
            [new(second.Id, second.RowVersion, [8.5m]), new(document.Id, document.RowVersion, [12m, 8.5m])]), Web));
        Assert.Equal((1, 1, document.Id), (batch.Saved, batch.WithDefaultRate, Assert.Single(batch.Skipped).DocumentId));
        var month = await Ok<RevenueMonthResponse>(read.GetAsync(root + "/revenue-entries/202701?to=202702"));
        Assert.Equal([(12m, 12_000m), (8.5m, 1_000m), (3m, 5_000m)], month.Month.Select(x => (x.Rate, x.Amount)));
        Assert.Equal([1, 2, 3], month.Entries.Select(x => x.Lp));
        Assert.Equal((8.5m, "FS", (string?)null), (month.DefaultRate!.Value, month.Entries[0].DocumentKind, month.Notice));

        var book = await read.GetStringAsync(root + "/revenue-entries/print?from=202701&to=202702");
        Assert.Contains("EWIDENCJA PRZYCHODÓW", book);
        Assert.Contains("18 000,00", book); // od początku roku
        await Refused(read.GetAsync(root + "/revenue-entries/print?from=202612&to=202701"), HttpStatusCode.BadRequest, "validation_failed");

        // Zamknięty okres PIT wstrzymuje wpis, zmianę i wycofanie.
        await Ok<JsonElement>(edit.PostAsJsonAsync(root + "/tax-settings/closed-periods", new ClosedPeriodsRequest(ClosedPeriodAreas.Pit, [202702]), Web));
        await Refused(edit.PostAsJsonAsync(root + "/revenue-entries", receipts with { OperationId = Guid.NewGuid() }, Web), HttpStatusCode.Conflict, ClosedPeriodGuard.Code);
        await Refused(edit.DeleteAsync(root + $"/revenue-entries/entries/{cash.Id}" + V(cash.RowVersion)), HttpStatusCode.Conflict, ClosedPeriodGuard.Code);
        await Ok<JsonElement>(edit.DeleteAsync(root + "/tax-settings/closed-periods/PIT/202702"));

        // Ryczałt właściciela: styczeń 12 000 · 12% + 1 000 · 8,5% = 1 525; luty + 5 000 · 3% = 150.
        var ryc = root + "/lump-sum";
        Task<LumpSumYearResponse> Year() => Ok<LumpSumYearResponse>(read.GetAsync(ryc + "/2027"));
        Assert.Contains("Właściciel", (await Year()).Problem);
        var contact = new ContractorContact(0, "Fikcyjny") { FirstName = "Jan", PositionId = ContactPosition.OwnerId, TaxOfficeCode = "1210" };
        db.ContractorContacts.Add(contact);
        await db.SaveChangesAsync();
        var year = await Year();
        Assert.Null(year.Problem);
        Assert.Equal(JsonSerializer.Serialize(year), JsonSerializer.Serialize(Assert.Single(await Ok<LumpSumYearResponse[]>(read.GetAsync(ryc + "/2027/all"))))); // §5.1: ta sama odpowiedź w odczycie wszystkich
        Assert.Equal([1_525m, 150m], year.Periods.Select(x => x.Values.Due!.Value));
        Assert.Equal((AdvancePaymentModes.Monthly, "RYC-2027-1"), (year.Mode, year.RulesVersion));

        // Zapis wersji: prawo, ponowienie, ten sam wynik bez nowej wersji, nieaktualny wynik, nowa wersja po zmianie ewidencji.
        var settle = new LumpSumSaveRequest(Guid.NewGuid(), contact.Id, 202701, year.Periods[0].Token);
        Assert.Equal(HttpStatusCode.Forbidden, (await read.PostAsJsonAsync(ryc + "/calculations", settle, Web)).StatusCode);
        var version = await Ok<LumpSumSaved>(edit.PostAsJsonAsync(ryc + "/calculations", settle, Web));
        Assert.Equal((1, 1_525m, 2), (version.Version, version.Values.ToPay!.Value, version.Values.Rows.Length));
        Assert.Equal(version.Id, (await Ok<LumpSumSaved>(edit.PostAsJsonAsync(ryc + "/calculations", settle with { OperationId = Guid.NewGuid() }, Web))).Id);
        Assert.False((await Year()).Periods[0].ChangedAfterSave);
        changed = await Ok<RevenueEntryItem>(edit.PutAsJsonAsync(root + $"/revenue-entries/entries/{entry.Id}", new RevenueUpdateRequest(changed.RowVersion, changed.Entry.WithAmount(12, 10_000)), Web));
        year = await Year();
        Assert.Equal((true, 1_285m), (year.Periods[0].ChangedAfterSave, year.Periods[0].Values.Due!.Value));
        await Refused(edit.PostAsJsonAsync(ryc + "/calculations", settle with { OperationId = Guid.NewGuid() }, Web), HttpStatusCode.Conflict, "lump_sum_stale");
        Assert.Equal(2, (await Ok<LumpSumSaved>(edit.PostAsJsonAsync(ryc + "/calculations", settle with { OperationId = Guid.NewGuid(), Token = year.Periods[0].Token }, Web))).Version);
        Assert.Equal([2, 1], (await Ok<LumpSumSaved[]>(read.GetAsync(ryc + $"/calculations?contactId={contact.Id}&period=202701"))).Select(x => x.Version));

        // Najem prywatny, składki, kwoty ręczne, wpłata i wybór na rok (kwartalnie, próg małżeński).
        var rent = await Ok<PrivateRentItem>(edit.PostAsJsonAsync(ryc + "/rents", new IncomeTaxWriteRequest<PrivateRentDraft>(new(contact.Id, new(2027, 2, 10), 120_000, "Mieszkanie"), OperationId: Guid.NewGuid()), Web));
        Assert.Equal([(8.5m, 100_000m), (12.5m, 20_000m)], (await Year()).Periods[1].Values.Rows.Where(x => x.Source == LumpSumSources.Rent).Select(x => (x.Rate, x.Revenue)).OrderBy(x => x.Rate));
        var choice = await Ok<LumpSumYearItem>(edit.PostAsJsonAsync(ryc + "/years", new IncomeTaxWriteRequest<LumpSumYearDraft>(new(contact.Id, 2027, AdvancePaymentModes.Quarterly, true), OperationId: Guid.NewGuid()), Web));
        await Refused(edit.PostAsJsonAsync(ryc + "/years", new IncomeTaxWriteRequest<LumpSumYearDraft>(choice.Value, OperationId: Guid.NewGuid()), Web), HttpStatusCode.Conflict, "income_tax_duplicate");
        db.SocialContributions.Add(new SocialContribution { Period = 202701, PaidOn = new(2027, 2, 15), Kind = SocialContributionKinds.Health, Amount = 1_000 });
        await db.SaveChangesAsync();
        await Refused(edit.PostAsJsonAsync(ryc + "/adjustments", new IncomeTaxWriteRequest<LumpSumAdjustmentDraft>(new(contact.Id, 202702, LumpSumAdjustmentKinds.OtherRevenue, 100), OperationId: Guid.NewGuid()), Web), HttpStatusCode.BadRequest, "Rate");
        var adjustment = await Ok<LumpSumAdjustmentItem>(edit.PostAsJsonAsync(ryc + "/adjustments", new IncomeTaxWriteRequest<LumpSumAdjustmentDraft>(
            new(contact.Id, 202702, LumpSumAdjustmentKinds.UnpaidReceivable, 500, DocumentId: document.Id), OperationId: Guid.NewGuid()), Web));
        Assert.Equal(document.Data.Header.Number, adjustment.DocumentNumber);
        await Ok<IncomeTaxPaymentItem>(edit.PostAsJsonAsync(ryc + "/payments", new IncomeTaxWriteRequest<IncomeTaxPaymentDraft>(new(contact.Id, 202703, new(2027, 4, 20), 5_000), OperationId: Guid.NewGuid()), Web));
        year = await Year();
        var quarter = Assert.Single(year.Periods);
        Assert.Equal((202703, 120_000m, 500m, 500m, 5_000m), (quarter.Values.Period, quarter.Values.RentRevenue, quarter.Values.HealthDeduction, quarter.Values.UnpaidDecrease, quarter.Values.Paid));
        Assert.Equal(120_000m, Assert.Single(quarter.Values.Rows, x => x.Source == LumpSumSources.Rent).TaxBase); // próg 200 000 zł
        var settlement = await read.GetStringAsync(ryc + "/2027/print");
        Assert.Contains("1. kwartał 2027", settlement);
        Assert.Contains("Obliczenie według stawek od początku roku do 03.2027", settlement); // rok niepełny — to nie jest jeszcze zestawienie roczne
        Assert.Contains("najem całego małżeństwa", settlement);
        Assert.Equal((true, 1, 1, 1), (year.Choice!.Value.JointRent, year.Rents.Length, year.Adjustments.Length, year.Payments.Length));
        await Ok<IncomeTaxDeleted>(edit.DeleteAsync(ryc + $"/rents/{rent.Id}" + V(rent.RowVersion)));
        await Ok<IncomeTaxDeleted>(edit.DeleteAsync(ryc + $"/adjustments/{adjustment.Id}" + V(adjustment.RowVersion)));

        // Zmiana formy na skalę: wpisy ewidencji poza ryczałtem wstrzymują wynik, nowych nie da się dodać.
        await Ok<JsonElement>(edit.PutAsJsonAsync(root + "/tax-settings/years/2027/2", new TaxYearSettingRequest(IncomeTaxForms.Scale, AdvancePaymentModes.Monthly, VatStatuses.Active, null), Web));
        Assert.Contains(Assert.Single((await Year()).Periods).Values.Blocking, x => x.Contains("02.2027"));
        await Refused(edit.PostAsJsonAsync(root + "/revenue-entries", receipts with { OperationId = Guid.NewGuid() }, Web), HttpStatusCode.Conflict, "revenue_not_applicable");
        await Ok<IncomeTaxDeleted>(edit.DeleteAsync(root + $"/revenue-entries/entries/{changed.Id}" + V(changed.RowVersion)));
        Assert.Empty((await Ok<RevenueDocumentEntries>(read.GetAsync(entries))).Entries);

        // Audyt i niezmienność zapisanych rozliczeń także poza programem; błąd wyzwalacza unieważnia transakcję — na końcu.
        Assert.Equal(6, await db.DocumentChanges.CountAsync(x => x.ActorId == owner.Id && x.RecordType == "RevenueEntry"));
        Assert.Equal(2, await db.DocumentChanges.CountAsync(x => x.ActorId == owner.Id && x.RecordType == "LumpSumCalculation"));
        var error = await Assert.ThrowsAsync<SqlException>(() => db.LumpSumCalculations.Where(x => x.Id == version.Id).ExecuteUpdateAsync(x => x.SetProperty(p => p.Due, 1m)));
        Assert.True(SqlErrors.IsImmutableHistory(error), error.Message);
    }
}
