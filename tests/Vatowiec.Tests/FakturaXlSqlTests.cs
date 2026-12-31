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
using Vatowiec.Api.Hosting;
using Vatowiec.Core.Application;
using Vatowiec.Core.Domain;
using Vatowiec.Core.Infrastructure.Identity;
using Vatowiec.Core.Infrastructure.Integrations;
using Vatowiec.Core.Infrastructure.Persistence;
using Vatowiec.SharedContracts;

namespace Vatowiec.Tests;

// ADR-053: pobranie miesiąca z FakturaXL (atrapa klienta, dane fikcyjne), podgląd, zapis, ponowne
// pobranie z aktualizacją i ręczną poprawką, faktura z KSeF dodana do kosztów — w transakcji wycofywanej.
[Collection("LocalSql")]
[Trait("Category", "SqlIntegration")]
public sealed class FakturaXlSqlTests
{
    private static readonly Guid A = Guid.Parse("aaaaaaaa-0000-4000-8000-000000000001");
    private static readonly JsonSerializerOptions Web = new(JsonSerializerDefaults.Web);

    private sealed class Protector : IFakturaXlTokenProtector
    {
        public string Protect(Guid company, string token) => "enc:" + token;
        public string Unprotect(Guid company, string encrypted) => encrypted[4..];
    }

    // Atrapa API: dokumenty po id; atrapa czeka na bramkę przy pierwszej liście, żeby usługa w tle nie
    // korzystała z połączenia testu w tym samym czasie co żądanie.
    private sealed class FakeFxl : IFakturaXlClient
    {
        public readonly ManualResetEventSlim Gate = new(false);
        public readonly Dictionary<long, (bool Cost, int Type, string Xml)> Docs = [];
        public readonly List<string> Tokens = [];
        public int? KpirKind;
        public Task<FxlListPage> ListDocuments(string token, DateOnly from, DateOnly to, bool costs, int page, CancellationToken ct)
        {
            Gate.Wait(TimeSpan.FromSeconds(30)); Tokens.Add(token);
            return Task.FromResult(new FxlListPage([.. Docs.Where(x => x.Value.Cost == costs && x.Key < 300)
                .Select(x => new FxlListItem(x.Key, null, x.Value.Type, costs, null, costs ? new DateOnly(2099, 10, 8) : null, null, "PLN"))], 1));
        }
        public Task<string> ReadDocument(string token, long id, CancellationToken ct) => Task.FromResult(Docs[id].Xml);
        public Task<(IReadOnlyList<FxlKsefItem> Items, int Pages)> ListKsef(string token, DateOnly from, DateOnly to, int page, CancellationToken ct) =>
            Task.FromResult<(IReadOnlyList<FxlKsefItem>, int)>(([new FxlKsefItem(900, "5555555555-20991012-AAAA1111BBBB-01", "KSEF/1/2099", "VAT", "Dostawca z KSeF",
                "5555555555", new(2099, 10, 12), 50m, 11.5m, 61.5m, "PLN")], 1));
        public Task<long> AddKsefToCosts(string token, long ksefId, int? kpirKind, CancellationToken ct)
        {
            KpirKind = kpirKind;
            Docs[301] = (true, 0, FakturaXlTests.Document(0, true, "KSEF/1/2099", "Dostawca z KSeF", "5555555555", 50m, ksef: "5555555555-20991012-AAAA1111BBBB-01"));
            return Task.FromResult(301L);
        }
    }

    private sealed class Contexts(PreservedSystemTransaction a) : ICompanyDatabaseContextFactory
    {
        public CompanyDbContext Create(string connectionString, Guid companyId) =>
            new(new DbContextOptionsBuilder<CompanyDbContext>(a.CompanyOptions).Options, new CompanyContext(companyId));
    }

    [PreservedVatSqlFact]
    public async Task FetchPreviewSave_RefetchUpdatesOrKeepsManualEdits_KsefAddToCosts_AllRolledBack()
    {
        await using var central = await PreservedSystemTransaction.Open();
        await using var first = await PreservedSystemTransaction.Open("Vatowiec_Company_A_Dev");
        var factory = new Contexts(first);
        var fxl = new FakeFxl();
        using var app = new WebApplicationFactory<Program>().WithWebHostBuilder(builder =>
        {
            builder.UseEnvironment("Development"); builder.ConfigureLogging(log => log.ClearProviders());
            builder.ConfigureServices(services =>
            {
                services.RemoveAll<SystemDbContext>(); services.AddScoped(_ => central.Context());
                services.RemoveAll<ICompanyDatabaseContextFactory>(); services.AddSingleton<ICompanyDatabaseContextFactory>(factory);
                services.AddDataProtection().UseEphemeralDataProtectionProvider();
                services.AddScoped(_ => ProductionRegistryTests.Settings("Mock"));
                services.RemoveAll<IFakturaXlClient>(); services.AddScoped<IFakturaXlClient>(_ => fxl);
                services.RemoveAll<IFakturaXlTokenProtector>(); services.AddSingleton<IFakturaXlTokenProtector>(new Protector());
            });
        });
        using var scope = app.Services.CreateScope(); var system = scope.ServiceProvider.GetRequiredService<SystemDbContext>();
        var users = scope.ServiceProvider.GetRequiredService<UserManager<ApplicationUser>>();
        var password = "Fixture!a1-" + Guid.NewGuid().ToString("N");
        var owner = new ApplicationUser { Id = Guid.NewGuid(), UserName = "fixture-fxl-owner-" + Guid.NewGuid().ToString("N") };
        Assert.True((await users.CreateAsync(owner, password)).Succeeded);
        system.CompanyAccesses.Add(new(owner.Id, A, CompanyPermission.ViewProfile | CompanyPermission.ViewDocuments | CompanyPermission.EditDocuments |
            CompanyPermission.ViewContractors | CompanyPermission.EditContractors | CompanyPermission.ManageCompanyIntegrations));
        await system.SaveChangesAsync();

        using var db = factory.Create("", A);
        var own = await db.Contractors.SingleAsync(x => x.Id == Contractor.OwnCompanyId);
        if (await db.CompanyProfiles.Select(x => x.Nip).SingleOrDefaultAsync() is null && own.TaxId is null)
        { own.SetIdentifiers(FakturaXlTests.CompanyNip, own.VatEuId, own.KsefIdWew); await db.SaveChangesAsync(); }
        // Faktura z JPK_V7 — bez pozycji; FakturaXL ją uzupełni.
        var fs = await db.DocumentKinds.Where(x => x.Symbol == "FS").Select(x => x.Id).SingleAsync();
        var fromV7 = new Document { DocumentKindId = fs, AuthorContractorId = Contractor.OwnCompanyId, Number = "FV 2/10/2099" };
        db.Documents.Add(fromV7); await db.SaveChangesAsync();
        db.DocumentChanges.Add(new DocumentChange("Document", fromV7.Id, owner.Id, Guid.NewGuid(), "jpk", DateTimeOffset.UtcNow.AddHours(-2), "jpk-test", null, "{}"));
        await db.SaveChangesAsync();

        fxl.Docs[101] = (false, 0, FakturaXlTests.Document(0, false, "FV 1/10/2099", "Fikcyjny Nabywca", FakturaXlTests.BuyerNip, 100m));
        fxl.Docs[102] = (false, 0, FakturaXlTests.Document(0, false, "FV 2/10/2099", "Fikcyjny Nabywca", FakturaXlTests.BuyerNip, 40m));
        fxl.Docs[103] = (false, 1, FakturaXlTests.Document(1, false, "PRO 1/10/2099", "Fikcyjny Nabywca", FakturaXlTests.BuyerNip, 1m)); // proforma
        fxl.Docs[104] = (false, 14, FakturaXlTests.Document(14, false, "PAR 1/10/2099", "Fikcyjny Nabywca", FakturaXlTests.BuyerNip, 2m)); // paragon
        fxl.Docs[201] = (true, 0, FakturaXlTests.Document(0, true, "FZ 9/2099", "Fikcyjny Dostawca", FakturaXlTests.SupplierNip, 300m, issued: "2099-09-28",
            ksefAt: "2099-10-05 14:30:00", account: "39114021050000561640001001\nFikcyjny Bank\nPLN")); // FakturaXL bez strefy — czas polski
        fxl.Docs[202] = (true, 4, FakturaXlTests.Correction("KOR 1/2099", "FZ 9/2099", FakturaXlTests.SupplierNip, 300m, 270m,
            ksefAt: "nieczytelna")); // dokument i tak się zapisuje, bez daty, z uwagą

        using var client = app.CreateClient(new() { BaseAddress = new("https://localhost"), AllowAutoRedirect = false });
        await GusConfigurationSqlTests.Login(client, owner.UserName!, password);
        var root = $"/api/v1/companies/{A}";
        Assert.Equal(HttpStatusCode.BadRequest, (await client.PostAsJsonAsync(root + "/fakturaxl/fetches", new FakturaXlFetchRequest(209910, false))).StatusCode); // brak tokenu
        var status = (await client.GetFromJsonAsync<FakturaXlConfigurationResponse>(root + "/integrations/fakturaxl", Web))!;
        using var saved = await client.PutAsJsonAsync(root + "/integrations/fakturaxl", new SaveFakturaXlTokenRequest { Token = "token-fikcyjny", RowVersion = status.RowVersion });
        Assert.Equal(HttpStatusCode.OK, saved.StatusCode);
        Assert.Equal("enc:token-fikcyjny", await db.FakturaXlConfigurations.Select(x => x.ProtectedApiToken).SingleAsync());

        var queue = app.Services.GetRequiredService<FakturaXlFetchQueue>();
        async Task<FakturaXlFetchItem> Fetch()
        {
            using var started = await client.PostAsJsonAsync(root + "/fakturaxl/fetches", new FakturaXlFetchRequest(209910, false));
            Assert.Equal(HttpStatusCode.Created, started.StatusCode);
            var fetch = (await started.Content.ReadFromJsonAsync<FakturaXlFetchItem>(Web))!;
            fxl.Gate.Set();
            for (var i = 0; i < 300 && queue.IsRunning(fetch.Id); i++) await Task.Delay(100);
            fxl.Gate.Reset();
            var done = (await client.GetFromJsonAsync<FakturaXlFetchItem[]>(root + "/fakturaxl/fetches", Web))!.Single(x => x.Id == fetch.Id);
            Assert.Equal((FakturaXlFetchStatus.Ready, 4, 4), (done.Status, done.Total, done.Done)); // bez proformy i paragonu
            return done;
        }
        var fetch1 = await Fetch();
        Assert.All(fxl.Tokens, x => Assert.Equal("token-fikcyjny", x));
        var preview = (await client.GetFromJsonAsync<FakturaXlPreview>($"{root}/fakturaxl/fetches/{fetch1.Id}/preview", Web))!;
        Assert.Equal((2, 2, 3, 1, 2, 2), (preview.Sales, preview.Costs, preview.Count("New"), preview.Count("Fill"), preview.NewContractors, preview.Addresses));
        // Nieczytelna data nadania numeru KSeF — uwaga przy dokumencie i na liście ostrzeżeń, dokument dalej do zapisu.
        var unreadable = preview.Rows.Single(x => x.ExternalId == 202);
        Assert.Equal("New", unreadable.Action);
        Assert.Contains("nieczytelna", unreadable.Problem);
        Assert.Contains(preview.Warnings, x => x.Contains("KOR 1/2099", StringComparison.Ordinal));
        // Dokument z JPK_V7 jest już w ewidencji VAT, ale bez pozycji: uzupełnia się mimo to, a wpis zostaje (ADR-092 §11.30).
        var registered = new VatRegisterEntry
        {
            DocumentId = fromV7.Id,
            Register = VatRegisterKind.Sale,
            VatRegisterId = VatRegister.SaleId,
            Period = 209912
        };
        db.VatRegisterEntries.Add(registered);
        await db.SaveChangesAsync();
        var waiting = (await client.GetFromJsonAsync<FakturaXlPreview>($"{root}/fakturaxl/fetches/{fetch1.Id}/preview", Web))!.Rows.Single(x => x.ExternalId == 102);
        Assert.Equal(("Fill", null, null), (waiting.Action, waiting.Problem, waiting.Question));
        using var save1 = await client.PostAsync($"{root}/fakturaxl/fetches/{fetch1.Id}/save", null);
        Assert.Equal(HttpStatusCode.OK, save1.StatusCode);
        var import1 = (await save1.Content.ReadFromJsonAsync<VatImportItem>(Web))!;
        Assert.Equal(("FAKTURAXL", 3, 1, 2), (import1.FormCode, import1.DocumentsCreated, import1.DocumentsCompleted, import1.ContractorsCreated));
        Assert.True(await db.DocumentLines.AnyAsync(x => x.DocumentId == fromV7.Id));
        Assert.True(await db.VatRegisterEntries.AnyAsync(x => x.Id == registered.Id));
        Assert.False(await db.FakturaXlFetchDocuments.AnyAsync(x => x.FetchId == fetch1.Id));
        Assert.Equal(HttpStatusCode.Conflict, (await client.PostAsync($"{root}/fakturaxl/fetches/{fetch1.Id}/save", null)).StatusCode);

        // Kolejne pobranie tej samej treści: bez zmian i bez pytań.
        var fetch1b = await Fetch();
        var preview1b = (await client.GetFromJsonAsync<FakturaXlPreview>($"{root}/fakturaxl/fetches/{fetch1b.Id}/preview", Web))!;
        Assert.Equal((4, 0), (preview1b.Count("Same"), preview1b.Rows.Count(x => x.Question is not null)));
        using var save1b = await client.PostAsync($"{root}/fakturaxl/fetches/{fetch1b.Id}/save", null);
        Assert.Equal(HttpStatusCode.OK, save1b.StatusCode);
        var import1b = (await save1b.Content.ReadFromJsonAsync<VatImportItem>(Web))!;
        Assert.Equal((0, 0, 0), (import1b.DocumentsCreated, import1b.DocumentsCompleted, import1b.ContractorsCreated));
        db.VatRegisterEntries.Remove(registered);
        await db.SaveChangesAsync();

        // Koszt: dostawca z <nabywca> jako wystawca i sprzedawca, firma jako nabywca; data wpływu z listy.
        var kinds = await db.DocumentKinds.ToDictionaryAsync(x => x.Id, x => x.Symbol);
        var supplier = await db.Contractors.SingleAsync(x => x.TaxId == FakturaXlTests.SupplierNip && x.CountryCode == "PL");
        var cost = await db.Documents.SingleAsync(x => x.Number == "FZ 9/2099" && x.AuthorContractorId == supplier.Id);
        Assert.Equal(("FZ", new DateOnly(2099, 10, 8), 369m), (kinds[cost.DocumentKindId], cost.ReceivedDate!.Value, cost.TotalAmount!.Value));
        Assert.Equal(new[] { (1, supplier.Id), (2, Contractor.OwnCompanyId) },
            (await db.DocumentParties.Where(x => x.DocumentId == cost.Id).OrderBy(x => x.PartyRoleId).ToListAsync()).Select(x => (x.PartyRoleId, x.ContractorId)));
        var line = await db.DocumentLines.SingleAsync(x => x.DocumentId == cost.Id);
        Assert.Equal(("Usługa testowa", 300m, 69m), (line.Name, line.NetAmount!.Value, line.VatAmount!.Value));
        Assert.NotNull(line.GtuCodeId);
        var summary = await db.DocumentVatSummaries.SingleAsync(x => x.DocumentId == cost.Id);
        Assert.Equal((300m, 69m), (summary.NetAmount!.Value, summary.VatAmount!.Value));
        Assert.Equal(new[] { "DUE", "PAID" }, (await db.DocumentPayments.Where(x => x.DocumentId == cost.Id).OrderBy(x => x.Id).ToListAsync()).Select(x => x.PaymentKind));
        // Rachunek dostawcy z faktury (ADR-066 §7): wpis w kartotece z audytem i rachunek dokumentu.
        var supplierAccount = await db.ContractorBankAccounts.SingleAsync(x => x.ContractorId == supplier.Id);
        Assert.Equal(("39114021050000561640001001", "Fikcyjny Bank", "PLN", false), (supplierAccount.AccountNumber, supplierAccount.BankName,
            supplierAccount.CurrencyCode, supplierAccount.IsDefault));
        Assert.True(await db.ContractorChanges.AnyAsync(x => x.RecordType == "ContractorBankAccount" && x.RecordId == supplierAccount.Id));
        Assert.Equal(supplierAccount.Id, (await db.DocumentBankAccounts.SingleAsync(x => x.DocumentId == cost.Id)).ContractorBankAccountId);
        var correction = await db.Documents.SingleAsync(x => x.Number == "KOR 1/2099");
        Assert.Null(correction.KsefAssignedAt);
        Assert.Equal(DateTimeOffset.Parse("2099-10-05T14:30:00+02:00", System.Globalization.CultureInfo.InvariantCulture), cost.KsefAssignedAt);
        Assert.Equal("FKZ", kinds[correction.DocumentKindId]);
        Assert.Equal(("FZ 9/2099", "Rabat"), await db.DocumentRelations.Where(x => x.DocumentId == correction.Id).Select(x => ValueTuple.Create(x.RelatedNumber!, x.CorrectionReason!)).SingleAsync());
        // Korekta: pozycje „było” (stan przed korektą) i „powinno być”, stopka VAT — różnica.
        Assert.Equal(new[] { (1, true, 300m, 69m), (1, false, 270m, 62.1m) }, (await db.DocumentLines.Where(x => x.DocumentId == correction.Id)
            .OrderBy(x => x.LineNumber).ThenBy(x => !x.IsBeforeCorrection).ToListAsync()).Select(x => (x.LineNumber!.Value, x.IsBeforeCorrection, x.NetAmount!.Value, x.VatAmount!.Value)));
        var correctionSummary = await db.DocumentVatSummaries.SingleAsync(x => x.DocumentId == correction.Id);
        Assert.Equal((-30m, -6.9m), (correctionSummary.NetAmount!.Value, correctionSummary.VatAmount!.Value));
        Assert.Equal(new DateOnly(2099, 9, 28), (await db.ContractorAddresses.SingleAsync(x => x.ContractorId == supplier.Id)).ValidFrom);
        // Faktura z JPK_V7 uzupełniona i powiązana.
        Assert.True(await db.DocumentLines.AnyAsync(x => x.DocumentId == fromV7.Id));
        Assert.True(await db.FakturaXlDocumentLinks.AnyAsync(x => x.DocumentId == fromV7.Id && x.ExternalId == 102));

        // Ponowne pobranie: 101 zmieniony w FakturaXL → aktualizacja; 102 zmieniony, ale poprawiony ręcznie → zostaje.
        var sale101 = await db.FakturaXlDocumentLinks.Where(x => x.ExternalId == 101).Select(x => x.DocumentId).SingleAsync();
        var current = (await client.GetFromJsonAsync<DocumentResponse>($"{root}/documents/{fromV7.Id}", Web))!;
        using var edited = await client.PutAsJsonAsync($"{root}/documents/{fromV7.Id}",
            new DocumentWriteRequest(current.Data with { Header = current.Data.Header with { Notes = "poprawka ręczna" } }, current.RowVersion));
        Assert.Equal(HttpStatusCode.OK, edited.StatusCode);
        fxl.Docs[101] = (false, 0, FakturaXlTests.Document(0, false, "FV 1/10/2099", "Fikcyjny Nabywca", FakturaXlTests.BuyerNip, 200m));
        fxl.Docs[102] = (false, 0, FakturaXlTests.Document(0, false, "FV 2/10/2099", "Fikcyjny Nabywca", FakturaXlTests.BuyerNip, 41m));
        // Korekta zapisana przed odczytem pozycji „było/powinno być” nie ma pozycji ani stopki — ta sama treść ją uzupełnia.
        await db.DocumentLines.Where(x => x.DocumentId == correction.Id).ExecuteDeleteAsync();
        await db.DocumentVatSummaries.Where(x => x.DocumentId == correction.Id).ExecuteDeleteAsync();
        // Dokument zapisany przed odczytem rachunku — ta sama treść dopisuje sam rachunek (rachunek z kartoteki, bez drugiego wpisu).
        await db.DocumentBankAccounts.Where(x => x.DocumentId == cost.Id).ExecuteDeleteAsync();
        // ADR-055 §11: numer KSeF, którego FakturaXL nie podaje, zostaje w dokumencie po aktualizacji.
        await db.Documents.Where(x => x.Id == sale101).ExecuteUpdateAsync(u => u.SetProperty(x => x.KsefNumber, "4444444444-20991001-AAAA1111BBBB-02"));
        db.ChangeTracker.Clear();
        var fetch2 = await Fetch();
        var preview2 = (await client.GetFromJsonAsync<FakturaXlPreview>($"{root}/fakturaxl/fetches/{fetch2.Id}/preview", Web))!;
        Assert.Equal(("Update", "Edited", "Account", "Update"), (preview2.Rows.Single(x => x.ExternalId == 101).Action, preview2.Rows.Single(x => x.ExternalId == 102).Action,
            preview2.Rows.Single(x => x.ExternalId == 201).Action, preview2.Rows.Single(x => x.ExternalId == 202).Action));
        using var save2 = await client.PostAsync($"{root}/fakturaxl/fetches/{fetch2.Id}/save", null);
        Assert.Equal(HttpStatusCode.OK, save2.StatusCode);
        var updated101 = await db.Documents.AsNoTracking().SingleAsync(x => x.Id == sale101);
        Assert.Equal((246m, "4444444444-20991001-AAAA1111BBBB-02"), (updated101.TotalAmount!.Value, updated101.KsefNumber));
        Assert.Equal("poprawka ręczna", (await db.Documents.AsNoTracking().SingleAsync(x => x.Id == fromV7.Id)).Notes);
        Assert.Equal(supplierAccount.Id, (await db.DocumentBankAccounts.SingleAsync(x => x.DocumentId == cost.Id)).ContractorBankAccountId);
        Assert.Equal(1, await db.ContractorBankAccounts.CountAsync(x => x.ContractorId == supplier.Id));
        Assert.Equal((2, -30m), (await db.DocumentLines.CountAsync(x => x.DocumentId == correction.Id),
            (await db.DocumentVatSummaries.SingleAsync(x => x.DocumentId == correction.Id)).NetAmount!.Value));
        Assert.True(await db.DocumentChanges.AnyAsync(x => x.RecordId == sale101 && x.Operation == "Update" && x.CorrelationId.StartsWith("fakturaxl")));

        // ADR-092 §11.30: ta sama treść z FakturaXL przywraca dokument poprawiony ręcznie i ujęty w ewidencji — po zgodzie; wpis i kategoria pozycji zostają.
        var category = await db.AccountingCategories.Select(x => x.Id).FirstAsync();
        await db.DocumentLines.Where(x => x.DocumentId == fromV7.Id).ExecuteUpdateAsync(u => u.SetProperty(x => x.AccountingCategoryId, category));
        db.ChangeTracker.Clear();
        db.VatRegisterEntries.Add(new() { DocumentId = fromV7.Id, Register = VatRegisterKind.Sale, VatRegisterId = VatRegister.SaleId, Period = 209912 });
        await db.SaveChangesAsync();
        async Task<FakturaXlPreviewRow> Row(Guid fetch) => (await client.GetFromJsonAsync<FakturaXlPreview>($"{root}/fakturaxl/fetches/{fetch}/preview", Web))!.Rows.Single(x => x.ExternalId == 102);
        var fetch3 = await Fetch();
        var asked = await Row(fetch3.Id);
        Assert.Equal(("Edited", "zmieniony w VATowcu, jest w rejestrze VAT (12.2099)"), (asked.Action, asked.Question!.Text));
        async Task<int> Again(Guid fetch, params string[] agreements)
        {
            using var response = await client.PostAsJsonAsync($"{root}/fakturaxl/fetches/{fetch}/save", new FakturaXlSaveRequest(agreements));
            Assert.Equal(HttpStatusCode.OK, response.StatusCode);
            return (await response.Content.ReadFromJsonAsync<VatImportItem>(Web))!.DocumentsCompleted;
        }
        Assert.Equal(0, await Again(fetch3.Id, "zgoda na coś innego"));
        Assert.Equal("poprawka ręczna", (await db.Documents.AsNoTracking().SingleAsync(x => x.Id == fromV7.Id)).Notes);
        var fetch4 = await Fetch();
        Assert.Equal(1, await Again(fetch4.Id, (await Row(fetch4.Id)).Question!.Agreement));
        var restored = await db.Documents.AsNoTracking().SingleAsync(x => x.Id == fromV7.Id);
        Assert.NotEqual("poprawka ręczna", restored.Notes);
        Assert.Equal((41m, category), await db.DocumentLines.Where(x => x.DocumentId == fromV7.Id).Select(x => ValueTuple.Create(x.NetAmount!.Value, x.AccountingCategoryId!.Value)).SingleAsync());
        Assert.True(await db.VatRegisterEntries.AnyAsync(x => x.DocumentId == fromV7.Id && x.Period == 209912));

        // Faktura z KSeF: lista czekających i dodanie do kosztów z rodzajem KPiR.
        var ksef = (await client.GetFromJsonAsync<FakturaXlKsefInvoice[]>($"{root}/fakturaxl/ksef?period=209910", Web))!;
        Assert.Equal(("KSEF/1/2099", 61.5m), (Assert.Single(ksef).Number, ksef[0].Gross!.Value));
        Assert.Equal(HttpStatusCode.BadRequest, (await client.PostAsJsonAsync($"{root}/fakturaxl/ksef/900/costs", new FakturaXlAddToCostsRequest(5))).StatusCode);
        using var added = await client.PostAsJsonAsync($"{root}/fakturaxl/ksef/900/costs", new FakturaXlAddToCostsRequest(1));
        Assert.Equal(HttpStatusCode.OK, added.StatusCode);
        var addedDoc = (await added.Content.ReadFromJsonAsync<FakturaXlAddToCostsResponse>(Web))!;
        Assert.Equal((1, 301L), (fxl.KpirKind!.Value, addedDoc.ExternalId));
        var ksefDoc = await db.Documents.AsNoTracking().SingleAsync(x => x.Id == addedDoc.DocumentId);
        Assert.Equal(("KSEF/1/2099", "5555555555-20991012-AAAA1111BBBB-01", "FZ"), (ksefDoc.Number, ksefDoc.KsefNumber, kinds[ksefDoc.DocumentKindId]));
    }
}
