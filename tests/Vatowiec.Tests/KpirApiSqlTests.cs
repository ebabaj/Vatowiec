using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using Microsoft.AspNetCore.DataProtection;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Identity;
using Microsoft.AspNetCore.Mvc.Testing;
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

// ADR-082: księga przychodów i rozchodów przez API — „Do księgi”, zapis z idempotencją, zmiana i wycofanie z wersją, zamknięty okres PIT,
// forma bez księgi, blokada usunięcia dokumentu, miesiąc, dokumenty do ujęcia i wpis zbiorczy. Rok 2099 — poza danymi developerskimi;
// wszystko w transakcjach wycofywanych na końcu.
[Collection("LocalSql")]
[Trait("Category", "SqlIntegration")]
public sealed class KpirApiSqlTests
{
    private static readonly Guid A = Guid.Parse("aaaaaaaa-0000-4000-8000-000000000001");
    private static readonly JsonSerializerOptions Web = new(JsonSerializerDefaults.Web);

    private sealed class Contexts(PreservedSystemTransaction a) : ICompanyDatabaseContextFactory
    {
        public CompanyDbContext Create(string connectionString, Guid companyId) =>
            new(new DbContextOptionsBuilder<CompanyDbContext>(a.CompanyOptions).Options, new CompanyContext(companyId));
    }

    [PreservedVatSqlFact]
    public async Task KpirProposalSaveUpdateWithdrawAndBatch_AllRolledBack()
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
        var owner = new ApplicationUser { Id = Guid.NewGuid(), UserName = "fixture-kpir-owner-" + Guid.NewGuid().ToString("N") };
        var clerk = new ApplicationUser { Id = Guid.NewGuid(), UserName = "fixture-kpir-clerk-" + Guid.NewGuid().ToString("N") };
        Assert.True((await users.CreateAsync(owner, password)).Succeeded); Assert.True((await users.CreateAsync(clerk, password)).Succeeded);
        system.CompanyAccesses.Add(new(owner.Id, A, CompanyPermission.ViewProfile | CompanyPermission.ViewDocuments | CompanyPermission.EditDocuments
            | CompanyPermission.ManageCompanyTaxSettings));
        system.CompanyAccesses.Add(new(clerk.Id, A, CompanyPermission.ViewProfile | CompanyPermission.ViewDocuments));
        await system.SaveChangesAsync();
        using var ownerClient = app.CreateClient(new() { BaseAddress = new("https://localhost"), AllowAutoRedirect = false });
        using var clerkClient = app.CreateClient(new() { BaseAddress = new("https://localhost"), AllowAutoRedirect = false });
        await GusConfigurationSqlTests.Login(ownerClient, owner.UserName!, password); await GusConfigurationSqlTests.Login(clerkClient, clerk.UserName!, password);
        var root = $"/api/v1/companies/{A}";
        using var db = factory.Create("", A);

        // Forma opodatkowania 2099: skala (księga prowadzona).
        using (var form = await ownerClient.PutAsJsonAsync(root + "/tax-settings/years/2099/1", new TaxYearSettingRequest(IncomeTaxForms.Scale, AdvancePaymentModes.Monthly, VatStatuses.Active, null), Web))
            Assert.True(form.StatusCode == HttpStatusCode.OK, await form.Content.ReadAsStringAsync());

        var kr = (await db.VatCategories.AsNoTracking().SingleAsync(x => x.Code == "KR")).Id;
        var rate = (await db.VatRates.AsNoTracking().SingleAsync(x => x.Code == "23")).Id;
        var sales = (await db.AccountingCategories.AsNoTracking().SingleAsync(x => x.Code == "KPIR-SPRZEDAZ")).Id;
        var fs = await db.DocumentKinds.AsNoTracking().SingleAsync(x => x.Symbol == "FS");
        var number = "FIX-ADR082/" + Guid.NewGuid().ToString("N")[..8];
        var data = new DocumentData(new DocumentHeaderData(fs.Id, Number: number, IssueDate: new(2099, 12, 3), SaleDate: new(2099, 11, 28),
                AuthorContractorId: Contractor.OwnCompanyId),
            Lines: [new(LineNumber: 1, Name: "Usługa fikcyjna", VatCategoryId: kr, VatRateId: rate, AccountingCategoryId: sales, NetAmount: 100, VatAmount: 23)],
            VatSummaries: [new(kr, rate, 100, 23)]);
        using var created = await ownerClient.PostAsJsonAsync(root + "/documents", new DocumentWriteRequest(data, OperationId: Guid.NewGuid()), Web);
        Assert.Equal(HttpStatusCode.Created, created.StatusCode);
        var document = (await created.Content.ReadFromJsonAsync<DocumentResponse>(Web))!;
        var kpir = root + $"/documents/{document.Id}/kpir";
        Assert.Empty((await clerkClient.GetFromJsonAsync<KpirDocumentEntries>(kpir, Web))!.Entries);
        Assert.Contains((await clerkClient.GetFromJsonAsync<KpirPendingDocument[]>(root + "/kpir/209911/pending", Web))!, x => x.DocumentId == document.Id);

        // ADR-092 §3.4: liczby przy zakładkach miesięcy zgodne z listą „do ujęcia”.
        async Task<int> Waiting() => (await clerkClient.GetFromJsonAsync<DocumentMonthCount[]>(root + "/kpir/209901/pending/months?to=209912", Web))!.SingleOrDefault(x => x.Period == 209911)?.Incomplete ?? 0;
        var waiting = await Waiting();
        Assert.Equal((await clerkClient.GetFromJsonAsync<KpirPendingDocument[]>(root + "/kpir/209911/pending", Web))!.Length, waiting);

        // Propozycja: przychód ze sprzedaży = netto, miesiąc i data — wcześniejsza z dat sprzedaży i wystawienia.
        KpirProposal proposal;
        using (var proposed = await ownerClient.PostAsJsonAsync(kpir + "/proposal", new { }, Web))
        {
            Assert.True(proposed.StatusCode == HttpStatusCode.OK, await proposed.Content.ReadAsStringAsync());
            proposal = (await proposed.Content.ReadFromJsonAsync<KpirProposal>(Web))!;
        }
        Assert.Empty(proposal.Blocking);
        var draft = Assert.Single(proposal.Entries);
        Assert.Equal((209911, new DateOnly(2099, 11, 28), 100m, number), (draft.Period, draft.EventDate!.Value, draft.SalesRevenue!.Value, draft.ProofNumber));

        // Zapis: tylko z EditDocuments; ponowienie tej samej operacji zwraca wynik, inna treść — konflikt; drugi wpis dokumentu odrzucony.
        var save = new KpirSaveRequest(Guid.NewGuid(), proposal.DocumentRowVersion, proposal.Entries, proposal.VatState);
        Assert.Equal(HttpStatusCode.Forbidden, (await clerkClient.PostAsJsonAsync(kpir, save, Web)).StatusCode);
        KpirEntryItem entry;
        using (var saved = await ownerClient.PostAsJsonAsync(kpir, save, Web))
        {
            Assert.True(saved.StatusCode == HttpStatusCode.Created, await saved.Content.ReadAsStringAsync());
            entry = Assert.Single((await saved.Content.ReadFromJsonAsync<KpirDocumentEntries>(Web))!.Entries);
        }
        using (var replay = await ownerClient.PostAsJsonAsync(kpir, save, Web))
        {
            Assert.Equal(HttpStatusCode.OK, replay.StatusCode);
            Assert.Equal(entry.Id, Assert.Single((await replay.Content.ReadFromJsonAsync<KpirDocumentEntries>(Web))!.Entries).Id);
        }
        Assert.Equal(HttpStatusCode.Conflict, (await ownerClient.PostAsJsonAsync(kpir, save with { Entries = [draft with { Notes = "inna" }] }, Web)).StatusCode);
        using (var again = await ownerClient.PostAsJsonAsync(kpir, save with { OperationId = Guid.NewGuid() }, Web))
        {
            Assert.Equal(HttpStatusCode.Conflict, again.StatusCode);
            Assert.Contains("kpir_document_registered", await again.Content.ReadAsStringAsync());
        }
        Assert.Equal(1, await db.KpirEntries.CountAsync(x => x.DocumentId == document.Id));
        using (var removal = await ownerClient.DeleteAsync(root + $"/documents/{document.Id}?rowVersion={Uri.EscapeDataString(document.RowVersion)}"))
        {
            Assert.Equal(HttpStatusCode.Conflict, removal.StatusCode);
            Assert.Contains("w księdze przychodów i rozchodów (11.2099)", JsonDocument.Parse(await removal.Content.ReadAsStringAsync()).RootElement.GetProperty("confirmation").Deserialize<DocumentConfirmation>(Web)!.Questions.Single().Message);
        }

        // Miesiąc: wpis z Lp., sumy miesiąca i narastająco; dokument znika z „do ujęcia”.
        var month = (await clerkClient.GetFromJsonAsync<KpirMonthResponse>(root + "/kpir/209911", Web))!;
        var listed = Assert.Single(month.Entries, x => x.Id == entry.Id);
        Assert.True(listed.Lp > 0);
        Assert.Equal((IncomeTaxForms.Scale, 100m), (month.IncomeTaxForm, month.Month.SalesRevenue));
        Assert.True(month.YearToDate.TotalRevenue >= 100m);
        Assert.DoesNotContain((await clerkClient.GetFromJsonAsync<KpirPendingDocument[]>(root + "/kpir/209911/pending", Web))!, x => x.DocumentId == document.Id);
        Assert.Equal(waiting - 1, await Waiting());
        var range = (await clerkClient.GetFromJsonAsync<KpirMonthResponse>(root + "/kpir/209901?to=209912", Web))!;
        Assert.Contains(range.Entries, x => x.Id == entry.Id);
        Assert.Equal(209912, range.To);
        Assert.Equal(HttpStatusCode.BadRequest, (await clerkClient.GetAsync(root + "/kpir/209912?to=209901")).StatusCode);

        // ADR-082 §9: koszt częściowy (paliwo do samochodu osobowego) — kategoria z migracji, procent w propozycji.
        var fuel = await db.AccountingCategories.AsNoTracking().SingleAsync(x => x.Code == "AUTO-75");
        Assert.Equal((IncomeTaxRules.OtherExpenses, 75m, (decimal?)20m), (fuel.KpirField, fuel.CostPercent, (await db.AccountingCategories.AsNoTracking().SingleAsync(x => x.Code == "AUTO-20")).CostPercent));
        var fz = await db.DocumentKinds.AsNoTracking().SingleAsync(x => x.Symbol == "FZ");
        using (var bought = await ownerClient.PostAsJsonAsync(root + "/documents", new DocumentWriteRequest(new DocumentData(new DocumentHeaderData(fz.Id, Number: number + "/Z", IssueDate: new(2099, 11, 5), ReceivedDate: new(2099, 11, 5)),
            Lines: [new(LineNumber: 1, Name: "Paliwo fikcyjne", AccountingCategoryId: fuel.Id, NetAmount: 111.5m)]), OperationId: Guid.NewGuid()), Web))
        {
            Assert.Equal(HttpStatusCode.Created, bought.StatusCode);
            var purchase = (await bought.Content.ReadFromJsonAsync<DocumentResponse>(Web))!;
            using var asked = await ownerClient.PostAsJsonAsync(root + $"/documents/{purchase.Id}/kpir/proposal", new { }, Web);
            Assert.Equal(83.63m, Assert.Single((await asked.Content.ReadFromJsonAsync<KpirProposal>(Web))!.Entries).OtherExpenses);
        }

        // Zmiana: wersja wiersza, zamknięty okres PIT wstrzymuje zmianę i wycofanie.
        var update = new KpirUpdateRequest(entry.RowVersion, entry.Entry with { Description = "Usługa — opis poprawiony", Notes = "Fikcyjna uwaga" });
        Assert.Equal(HttpStatusCode.Forbidden, (await clerkClient.PutAsJsonAsync(root + $"/kpir/entries/{entry.Id}", update, Web)).StatusCode);
        Assert.Equal(HttpStatusCode.OK, (await ownerClient.PostAsJsonAsync(root + "/tax-settings/closed-periods", new ClosedPeriodsRequest(ClosedPeriodAreas.Pit, [209911]), Web)).StatusCode);
        using (var locked = await ownerClient.PutAsJsonAsync(root + $"/kpir/entries/{entry.Id}", update, Web))
            Assert.Contains(ClosedPeriodGuard.Code, await locked.Content.ReadAsStringAsync());
        using (var locked = await ownerClient.DeleteAsync(root + $"/kpir/entries/{entry.Id}?rowVersion={Uri.EscapeDataString(entry.RowVersion)}"))
            Assert.Contains(ClosedPeriodGuard.Code, await locked.Content.ReadAsStringAsync());
        Assert.Equal(HttpStatusCode.OK, (await ownerClient.DeleteAsync(root + "/tax-settings/closed-periods/PIT/209911")).StatusCode);
        using (var changed = await ownerClient.PutAsJsonAsync(root + $"/kpir/entries/{entry.Id}", update, Web))
        {
            Assert.True(changed.StatusCode == HttpStatusCode.OK, await changed.Content.ReadAsStringAsync());
            entry = (await changed.Content.ReadFromJsonAsync<KpirEntryItem>(Web))!;
        }
        Assert.Equal(("Usługa — opis poprawiony", 100m), (entry.Entry.Description, entry.Entry.SalesRevenue!.Value));
        using (var stale = await ownerClient.PutAsJsonAsync(root + $"/kpir/entries/{entry.Id}", update, Web))
            Assert.Equal(HttpStatusCode.Conflict, stale.StatusCode);

        // Wycofanie z wersją, potem wpis zbiorczy tego samego dokumentu.
        Assert.Equal(HttpStatusCode.Conflict, (await ownerClient.DeleteAsync(root + $"/kpir/entries/{entry.Id}?rowVersion=AAAAAAAAAAA=")).StatusCode);
        using (var withdrawn = await ownerClient.DeleteAsync(root + $"/kpir/entries/{entry.Id}?rowVersion={Uri.EscapeDataString(entry.RowVersion)}"))
        {
            Assert.Equal(HttpStatusCode.OK, withdrawn.StatusCode);
            Assert.Empty((await withdrawn.Content.ReadFromJsonAsync<KpirDocumentEntries>(Web))!.Entries);
        }
        Assert.Equal(HttpStatusCode.Forbidden, (await clerkClient.PostAsJsonAsync(root + "/kpir/batch", new KpirBatchRequest([document.Id]), Web)).StatusCode);
        using (var batch = await ownerClient.PostAsJsonAsync(root + "/kpir/batch", new KpirBatchRequest([document.Id, document.Id], [new(document.Id, document.RowVersion)]), Web))
        {
            Assert.True(batch.StatusCode == HttpStatusCode.OK, await batch.Content.ReadAsStringAsync());
            var result = (await batch.Content.ReadFromJsonAsync<KpirBatchResponse>(Web))!;
            Assert.Equal(1, result.Saved);
        }
        var batched = await db.KpirEntries.AsNoTracking().SingleAsync(x => x.DocumentId == document.Id);
        Assert.Equal(100m, batched.SalesRevenue);

        // Forma bez księgi (ryczałt od grudnia 2099 — miesiąc listopada nadal na skali; przeniesienie wpisu na grudzień odrzucone).
        Assert.Equal(HttpStatusCode.OK, (await ownerClient.PutAsJsonAsync(root + "/tax-settings/years/2099/12",
            new TaxYearSettingRequest(IncomeTaxForms.LumpSum, AdvancePaymentModes.Monthly, VatStatuses.Active, null), Web)).StatusCode);
        var current = Assert.Single((await ownerClient.GetFromJsonAsync<KpirDocumentEntries>(kpir, Web))!.Entries);
        using (var moved = await ownerClient.PutAsJsonAsync(root + $"/kpir/entries/{current.Id}",
                   new KpirUpdateRequest(current.RowVersion, current.Entry with { Period = 209912, EventDate = new(2099, 12, 3) }), Web))
        {
            Assert.Equal(HttpStatusCode.Conflict, moved.StatusCode);
            Assert.Contains("kpir_not_applicable", await moved.Content.ReadAsStringAsync());
        }

        // Audyt: zapis, zmiana, wycofanie i wpis zbiorczy.
        Assert.Equal(4, await db.DocumentChanges.CountAsync(x => x.ActorId == owner.Id && x.RecordType == "KpirEntry"));
    }
}
