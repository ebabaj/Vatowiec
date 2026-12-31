using System.Net;
using System.Net.Http.Json;
using System.Text;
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
using Vatowiec.Core.Infrastructure.Persistence;
using Vatowiec.Core.Infrastructure.Registries;
using Vatowiec.SharedContracts;

namespace Vatowiec.Tests;

// ADR-051: import rejestru VAT z fikcyjnego pliku JPK na zmigrowanej bazie developerskiej,
// w transakcji wycofywanej na końcu. GUS zastępuje atrapa w trybie produkcyjnym.
[Collection("LocalSql")]
[Trait("Category", "SqlIntegration")]
public sealed class VatRegisterImportSqlTests
{
    private static readonly Guid A = Guid.Parse("aaaaaaaa-0000-4000-8000-000000000001");
    private static readonly JsonSerializerOptions Web = new(JsonSerializerDefaults.Web);

    private sealed class FakeGus : IRegistryAdapters
    {
        public readonly ManualResetEventSlim Gate = new(false);
        public string EnvironmentFor(string operation) { Gate.Wait(TimeSpan.FromSeconds(30)); return "Production"; }
        // Oba NIP-y zwracają kilka podmiotów: nabywca — siedziba i jednostka lokalna o tej samej nazwie
        // (program wskazuje siedzibę po nazwie), dostawca — dwa inne podmioty (wybiera użytkownik).
        public Task<RegistryReply> Execute(string operation, string? nip, string? vat, string? account, DateOnly date, CancellationToken cancellationToken) =>
            Task.FromResult(new RegistryReply("Production", "Unknown", "Ambiguous", "gus_multiple", "GUS zwrócił kilka podmiotów.", null,
                new RegistryData(Candidates: nip == JpkVatTests.PlBuyerNip
                    ? [new("FIKCYJNY NABYWCA", "123456785", "P", "ul. Fikcyjna", "1", "2", "00-001", "Miasto testowe"),
                       new("FIKCYJNY NABYWCA", "12345678500012", "LP", "ul. Oddziałowa", "5", null, "00-002", "Inne miasto"),
                       new("ZUPEŁNIE INNA FIRMA", "987654321", "P")]
                    : [new("ALFA SP. Z O.O.", "111111111", "P", "ul. Alfa", "1", null, "00-100", "Alfa"),
                       new("BETA SA", "222222222", "P", "ul. Beta", "2", null, "00-200", "Beta")]), "fake-gus"));
    }

    private sealed class Contexts(PreservedSystemTransaction a) : ICompanyDatabaseContextFactory
    {
        public CompanyDbContext Create(string connectionString, Guid companyId) =>
            new(new DbContextOptionsBuilder<CompanyDbContext>(a.CompanyOptions).Options, new CompanyContext(companyId));
    }

    private static VatImportRequest Request(string xml, bool gus = false, Guid? operation = null) =>
        new("JPK_V7M_fikcyjny.xml", Convert.ToBase64String(Encoding.UTF8.GetBytes(xml)), gus, operation ?? Guid.NewGuid());

    [PreservedVatSqlFact]
    public async Task Import_CreatesDocumentsContractorsAndRegister_ReplacesPeriod_EnrichesFromGus_AllRolledBack()
    {
        await using var central = await PreservedSystemTransaction.Open();
        await using var first = await PreservedSystemTransaction.Open("Vatowiec_Company_A_Dev");
        var factory = new Contexts(first);
        var gus = new FakeGus();
        using var app = new WebApplicationFactory<Program>().WithWebHostBuilder(builder =>
        {
            builder.UseEnvironment("Development"); builder.ConfigureLogging(log => log.ClearProviders());
            builder.ConfigureServices(services =>
            {
                services.RemoveAll<SystemDbContext>(); services.AddScoped(_ => central.Context());
                services.RemoveAll<ICompanyDatabaseContextFactory>(); services.AddSingleton<ICompanyDatabaseContextFactory>(factory);
                services.AddDataProtection().UseEphemeralDataProtectionProvider();
                services.AddScoped(_ => ProductionRegistryTests.Settings("Mock"));
                services.RemoveAll<IRegistryAdapters>(); services.AddScoped<IRegistryAdapters>(_ => gus);
            });
        });
        using var scope = app.Services.CreateScope(); var system = scope.ServiceProvider.GetRequiredService<SystemDbContext>();
        var users = scope.ServiceProvider.GetRequiredService<UserManager<ApplicationUser>>();
        var password = "Fixture!a1-" + Guid.NewGuid().ToString("N");
        var owner = new ApplicationUser { Id = Guid.NewGuid(), UserName = "fixture-jpk-owner-" + Guid.NewGuid().ToString("N") };
        var reader = new ApplicationUser { Id = Guid.NewGuid(), UserName = "fixture-jpk-reader-" + Guid.NewGuid().ToString("N") };
        Assert.True((await users.CreateAsync(owner, password)).Succeeded); Assert.True((await users.CreateAsync(reader, password)).Succeeded);
        system.CompanyAccesses.Add(new(owner.Id, A, CompanyPermission.ViewProfile | CompanyPermission.ViewDocuments | CompanyPermission.EditDocuments |
            CompanyPermission.ViewContractors | CompanyPermission.EditContractors | CompanyPermission.VerifyRegistries));
        system.CompanyAccesses.Add(new(reader.Id, A, CompanyPermission.ViewProfile | CompanyPermission.ViewDocuments | CompanyPermission.ViewContractors));
        await system.SaveChangesAsync();

        using var db = factory.Create("", A);
        // NIP firmy z profilu albo z kontrahenta 0; fikcyjna firma A go nie ma, więc wpisujemy go w transakcji testu.
        var own = await db.Contractors.SingleAsync(x => x.Id == Contractor.OwnCompanyId);
        var companyNip = await db.CompanyProfiles.Select(x => x.Nip).SingleOrDefaultAsync() ?? own.TaxId;
        if (companyNip is null) { companyNip = "4444444444"; own.SetIdentifiers(companyNip, own.VatEuId, own.KsefIdWew); await db.SaveChangesAsync(); }
        companyNip = new string(companyNip.Where(char.IsAsciiDigit).ToArray());
        var xml = JpkVatTests.Sample(companyNip);
        var contractorsBefore = await db.Contractors.CountAsync();

        using var admin = app.CreateClient(new() { BaseAddress = new("https://localhost"), AllowAutoRedirect = false });
        using var read = app.CreateClient(new() { BaseAddress = new("https://localhost"), AllowAutoRedirect = false });
        var root = $"/api/v1/companies/{A}/vat-register/imports";
        await GusConfigurationSqlTests.Login(admin, owner.UserName!, password); await GusConfigurationSqlTests.Login(read, reader.UserName!, password);
        Assert.Equal(HttpStatusCode.Forbidden, (await read.PostAsJsonAsync(root + "/preview", Request(xml))).StatusCode);
        Assert.Equal(HttpStatusCode.OK, (await read.GetAsync(root)).StatusCode);

        // Podgląd: 5 dokumentów (faktura importu usług jest w obu rejestrach), 4 nowych kontrahentów, 2 z polskim NIP.
        using var previewed = await admin.PostAsJsonAsync(root + "/preview", Request(xml));
        Assert.Equal(HttpStatusCode.OK, previewed.StatusCode);
        var preview = (await previewed.Content.ReadFromJsonAsync<VatImportPreview>(Web))!;
        Assert.Equal((209910, 4, 2, 5, 0, 4, 2, 0), (preview.Period, preview.SaleRows, preview.PurchaseRows, preview.NewDocuments,
            preview.ExistingDocuments, preview.NewContractors, preview.GusCandidates, preview.ReplacedEntries));
        using var badSum = await admin.PostAsJsonAsync(root + "/preview", Request(JpkVatTests.Sample(companyNip, saleTax: "1.00")));
        Assert.Equal(HttpStatusCode.BadRequest, badSum.StatusCode);
        // Komunikat musi dać się odczytać klientowi: „errors” jest u niego słownikiem walidacji.
        using var rejection = JsonDocument.Parse(await badSum.Content.ReadAsStringAsync());
        Assert.Contains("sumą kontrolną", rejection.RootElement.GetProperty("message").GetString());
        Assert.False(rejection.RootElement.TryGetProperty("errors", out _));
        Assert.Equal(HttpStatusCode.BadRequest, (await admin.PostAsJsonAsync(root + "/preview", Request(JpkVatTests.Sample(companyNip == "1111111111" ? "2222222222" : "1111111111")))).StatusCode);

        // Import z uzupełnianiem z GUS; atrapa GUS czeka, aż żądanie skończy pracę na wspólnym połączeniu testu.
        var operation = Guid.NewGuid();
        using var imported = await admin.PostAsJsonAsync(root, Request(xml, gus: true, operation: operation));
        Assert.Equal(HttpStatusCode.Created, imported.StatusCode);
        var import = (await imported.Content.ReadFromJsonAsync<VatImportItem>(Web))!;
        Assert.Equal((5, 4, true), (import.DocumentsCreated, import.ContractorsCreated, import.EnrichFromGus));
        Assert.Equal((2, 2), (import.Gus.Pending, import.Gus.Skipped));
        var queue = app.Services.GetRequiredService<VatRegisterGusQueue>();
        gus.Gate.Set();
        for (var i = 0; i < 300 && queue.IsRunning(A, import.Id); i++) await Task.Delay(100);
        Assert.False(queue.IsRunning(A, import.Id)); Assert.Null(queue.StopReason(A, import.Id));

        Assert.Equal(contractorsBefore + 4, await db.Contractors.CountAsync());
        var buyer = await db.Contractors.SingleAsync(x => x.TaxId == JpkVatTests.PlBuyerNip && x.CountryCode == "PL");
        // Nabywca: nazwa z kartoteki wskazała siedzibę (jednostka lokalna ma tę samą nazwę).
        // ADR-058: import nie nadaje kodu — kontrahent jest w bazie, poza kartoteką.
        Assert.Equal(("FIKCYJNY NABYWCA", "123456785", (string?)null), (buyer.Name, buyer.Regon, buyer.Code));
        var address = await db.ContractorAddresses.SingleAsync(x => x.ContractorId == buyer.Id);
        Assert.Equal((1, "ul. Fikcyjna", "Miasto testowe", true), (address.AddressTypeId, address.Street, address.City, address.IsDefault));
        Assert.True(await db.ExternalVerifications.AnyAsync(x => x.ContractorId == buyer.Id && x.Source == "GUS"));
        Assert.True(await db.ContractorChanges.AnyAsync(x => x.ContractorId == buyer.Id && x.RecordType == "ContractorAddress"));
        // Dostawca: żadna nazwa nie pasuje — czeka na wybór, z czytelną przyczyną na liście problemów.
        var supplier = await db.Contractors.SingleAsync(x => x.TaxId == JpkVatTests.PlSupplierNip && x.CountryCode == "PL");
        Assert.Equal("Fikcyjny Dostawca", supplier.Name);
        Assert.Equal(VatRegisterGusStatus.Choice, (await db.VatRegisterImportContractors.SingleAsync(x => x.ContractorId == supplier.Id)).GusStatus);
        var problems = (await read.GetFromJsonAsync<VatImportProblem[]>($"{root}/{import.Id}/problems", Web))!;
        var problem = Assert.Single(problems);
        Assert.Equal((supplier.Id, "Choice", 2), (problem.ContractorId, problem.Status, problem.Candidates.Length));
        Assert.Contains("Wybierz właściwy podmiot", problem.Message);
        Assert.All(problem.Candidates, x => Assert.True(x.Score < 50));
        var choice = $"{root}/{import.Id}/contractors/{supplier.Id}/gus-choice";
        Assert.Equal(HttpStatusCode.Forbidden, (await read.PostAsJsonAsync(choice, new VatImportChoiceRequest("222222222"))).StatusCode);
        Assert.Equal(HttpStatusCode.BadRequest, (await admin.PostAsJsonAsync(choice, new VatImportChoiceRequest("999999999"))).StatusCode);
        Assert.Equal(HttpStatusCode.NoContent, (await admin.PostAsJsonAsync(choice, new VatImportChoiceRequest("222222222"))).StatusCode);
        Assert.Equal(HttpStatusCode.Conflict, (await admin.PostAsJsonAsync(choice, new VatImportChoiceRequest("222222222"))).StatusCode);
        supplier = await db.Contractors.AsNoTracking().SingleAsync(x => x.Id == supplier.Id);
        Assert.Equal(("BETA SA", "222222222"), (supplier.Name, supplier.Regon));
        Assert.Equal("ul. Beta", (await db.ContractorAddresses.SingleAsync(x => x.ContractorId == supplier.Id)).Street);
        Assert.Empty((await read.GetFromJsonAsync<VatImportProblem[]>($"{root}/{import.Id}/problems", Web))!);
        Assert.Equal("DE123456789", (await db.Contractors.SingleAsync(x => x.Name == "Fiktive GmbH")).VatEuId);

        // Dokumenty: sprzedaż ze stopką, korekta FKS, faktura importu usług jako zakup z dwoma wierszami rejestru.
        var kinds = await db.DocumentKinds.ToDictionaryAsync(x => x.Id, x => x.Symbol);
        var sale = await db.Documents.SingleAsync(x => x.KsefNumber == "1234563218-20991005-ABCDEF123456-01");
        Assert.Equal(("FS", Contractor.OwnCompanyId, new DateOnly(2099, 10, 4)), (kinds[sale.DocumentKindId], sale.AuthorContractorId!.Value, sale.SaleDate!.Value));
        var summary = await db.DocumentVatSummaries.SingleAsync(x => x.DocumentId == sale.Id);
        Assert.Equal((1000m, 230m), (summary.NetAmount!.Value, summary.VatAmount!.Value));
        Assert.Equal(new[] { (1, Contractor.OwnCompanyId), (2, buyer.Id) },
            (await db.DocumentParties.Where(x => x.DocumentId == sale.Id).OrderBy(x => x.PartyRoleId).ToListAsync()).Select(x => (x.PartyRoleId, x.ContractorId)));
        Assert.Equal("FKS", kinds[(await db.Documents.SingleAsync(x => x.Number == "FKS 1/10/2099")).DocumentKindId]);
        var ie = await db.Contractors.SingleAsync(x => x.VatEuId == "IE1234567T");
        var service = await db.Documents.SingleAsync(x => x.Number == "INV-77" && x.AuthorContractorId == ie.Id);
        Assert.Equal("FZ", kinds[service.DocumentKindId]);
        Assert.False(await db.DocumentVatSummaries.AnyAsync(x => x.DocumentId == service.Id));
        var entries = (await read.GetFromJsonAsync<VatRegisterEntryItem[]>($"/api/v1/companies/{A}/documents/{service.Id}/vat-register", Web))!;
        Assert.Equal(new[] { "Purchase", "Sale" }, entries.Select(x => x.Register));
        Assert.Equal(new[] { "K_29", "K_30" }, entries[1].Amounts.Select(x => x.Field));
        Assert.Contains("BFK", entries[0].Markers);
        Assert.True(await db.DocumentChanges.AnyAsync(x => x.RecordType == "Document" && x.RecordId == service.Id && x.Operation == "Create"));
        var bought = await db.Documents.SingleAsync(x => x.Number == "FV/9/2099");
        Assert.Equal(new DateOnly(2099, 10, 3), bought.ReceivedDate);

        // Ponowienie tej samej operacji zwraca ten sam wynik; ponowny import okresu zastępuje wiersze rejestru.
        Assert.Equal(HttpStatusCode.OK, (await admin.PostAsJsonAsync(root, Request(xml, gus: true, operation: operation))).StatusCode);
        Assert.Equal(HttpStatusCode.Conflict, (await admin.PostAsJsonAsync(root, Request(xml, operation: operation))).StatusCode);
        using var again = await admin.PostAsJsonAsync(root, Request(xml));
        Assert.Equal(HttpStatusCode.Created, again.StatusCode);
        var second = (await again.Content.ReadFromJsonAsync<VatImportItem>(Web))!;
        Assert.Equal((0, 0), (second.DocumentsCreated, second.ContractorsCreated));
        Assert.Equal(6, await db.VatRegisterEntries.CountAsync(x => x.Period == 209910));
        Assert.Equal(second.Id, (await db.VatRegisterImports.SingleAsync(x => x.Id == import.Id)).ReplacedByImportId);
        Assert.False(await db.VatRegisterEntries.AnyAsync(x => x.ImportId == import.Id));
        var list = (await read.GetFromJsonAsync<VatImportItem[]>(root, Web))!;
        Assert.Equal(second.Id, list[0].Id); Assert.Equal((2, 0), (list.Single(x => x.Id == import.Id).Gus.Done, list.Single(x => x.Id == import.Id).Gus.Choice));

        // ADR-069: wiersz z importu ma rejestr ze słownika, datę sprzedaży, daty dokumentu i rodzaj zdarzenia.
        var saleEntry = await db.VatRegisterEntries.AsNoTracking().SingleAsync(x => x.DocumentId == sale.Id);
        Assert.Equal((VatRegister.SaleId, new DateOnly(2099, 10, 4), sale.IssueDate, VatEntryEventKind.Regular, true),
            (saleEntry.VatRegisterId, saleEntry.SaleDate, saleEntry.IssueDate, saleEntry.EventKind, saleEntry.ExportToJpk));
        var serviceEntries = await db.VatRegisterEntries.AsNoTracking().Where(x => x.DocumentId == service.Id).OrderBy(x => x.Register).ToListAsync();
        Assert.Equal(new[] { VatRegister.PurchaseId, VatRegister.SaleId }, serviceEntries.Select(x => x.VatRegisterId));
        Assert.All(serviceEntries, x => Assert.Equal(service.IssueDate, x.SaleDate));

        // ADR-092 §11.30: sprzedaż z importu da się usunąć razem z wpisem, ale po pytaniu, które mówi o numerze KSeF.
        var version = Uri.EscapeDataString(Convert.ToBase64String((await db.Documents.AsNoTracking().SingleAsync(x => x.Id == sale.Id)).RowVersion));
        using var refused = await admin.DeleteAsync($"/api/v1/companies/{A}/documents/{sale.Id}?rowVersion={version}");
        Assert.Equal(HttpStatusCode.Conflict, refused.StatusCode);
        Assert.Contains("document_imported", await refused.Content.ReadAsStringAsync());
        Assert.True(await db.VatRegisterEntries.AnyAsync(x => x.DocumentId == sale.Id));

        // ADR-069 §9 (krok 5): wiersz z importu poprawiony ręcznie — przy kolejnym imporcie konflikt do decyzji.
        var documentRegister = $"/api/v1/companies/{A}/documents/{sale.Id}/vat-register";
        var imported1 = Assert.Single((await admin.GetFromJsonAsync<VatRegisterEntryItem[]>(documentRegister, Web))!);
        async Task Correct(VatRegisterEntryItem entry, decimal net, decimal vat)
        {
            using var response = await admin.PutAsJsonAsync($"/api/v1/companies/{A}/vat-register/entries/{entry.Id}",
                new VatEntryUpdateRequest(entry.RowVersion, entry.Period, entry.VatRegisterId, entry.SaleDate, [new("K_19", net), new("K_20", vat)], entry.Markers), Web);
            Assert.True(response.StatusCode == HttpStatusCode.OK, await response.Content.ReadAsStringAsync());
        }
        await Correct(imported1, 1000.00m, 230.00m);
        var same = Assert.Single((await admin.GetFromJsonAsync<VatRegisterEntryItem[]>(documentRegister, Web))!);
        Assert.Equal(imported1.RowVersion, same.RowVersion);
        Assert.Null(same.ManualChangedAtUtc);
        await Correct(imported1, 900, 207);
        async Task<VatImportPreview> Preview()
        {
            using var response = await admin.PostAsJsonAsync(root + "/preview", Request(xml));
            Assert.Equal(HttpStatusCode.OK, response.StatusCode);
            return (await response.Content.ReadFromJsonAsync<VatImportPreview>(Web))!;
        }
        var withConflict = await Preview();
        var conflict = Assert.Single(withConflict.Conflicts);
        Assert.Equal((sale.Id, VatImportActions.Conflict, 1, 1), (conflict.DocumentId, conflict.Action, conflict.VatowiecRows, conflict.FileRows));
        Assert.Equal(new[] { ("K_19", 900m), ("K_20", 207m) }, conflict.VatowiecAmounts.Select(x => (x.Field, x.Amount)));
        Assert.Equal(new[] { ("K_19", 1000m), ("K_20", 230m) }, conflict.FileAmounts.Select(x => (x.Field, x.Amount)));
        Assert.Equal(5, withConflict.ReplacedEntries);
        // Bez podglądu i bez decyzji import się nie wykonuje.
        using (var noPlan = await admin.PostAsJsonAsync(root, Request(xml)))
            Assert.Equal((HttpStatusCode.Conflict, true), (noPlan.StatusCode, (await noPlan.Content.ReadAsStringAsync()).Contains("vat_import_stale")));
        using (var undecided = await admin.PostAsJsonAsync(root, Request(xml) with { PlanToken = withConflict.PlanToken }))
            Assert.Equal((HttpStatusCode.BadRequest, true), (undecided.StatusCode, (await undecided.Content.ReadAsStringAsync()).Contains("vat_import_decisions_required")));

        // „Zostaw wiersz z Vatowca”: wiersz zostaje (odłączony od importu), wiersz pliku pominięty; reszta okresu zastąpiona.
        using (var keep = await admin.PostAsJsonAsync(root, Request(xml) with { PlanToken = withConflict.PlanToken, Decisions = [new(conflict.Key, false)] }))
            Assert.True(keep.StatusCode == HttpStatusCode.Created, await keep.Content.ReadAsStringAsync());
        var kept = await db.VatRegisterEntries.AsNoTracking().SingleAsync(x => x.DocumentId == sale.Id);
        Assert.Equal((imported1.Id, (int?)null), (kept.Id, kept.ImportId));
        Assert.Equal(900m, await db.VatRegisterAmounts.Where(x => x.EntryId == kept.Id && x.Field == "K_19").Select(x => x.Amount).SingleAsync());
        Assert.Equal(6, await db.VatRegisterEntries.CountAsync(x => x.Period == 209910));
        Assert.True(await db.DocumentChanges.AnyAsync(x => x.RecordType == "VatRegisterEntry" && x.RecordId == kept.Id && x.BeforeJson != null && x.AfterJson != null));

        // Zmiana wiersza po podglądzie — decyzje z nieaktualnego podglądu nie są stosowane.
        var stale = await Preview();
        Assert.Equal(VatImportActions.Conflict, Assert.Single(stale.Conflicts).Action);
        await Correct(Assert.Single((await admin.GetFromJsonAsync<VatRegisterEntryItem[]>(documentRegister, Web))!), 800, 184);
        using (var changed = await admin.PostAsJsonAsync(root, Request(xml) with { PlanToken = stale.PlanToken, Decisions = [new(stale.Conflicts[0].Key, true)] }))
            Assert.Equal(HttpStatusCode.Conflict, changed.StatusCode);

        // „Zastąp wierszem z pliku”: wiersz z Vatowca usunięty (z audytem), w ewidencji kwoty z pliku.
        var fresh = await Preview();
        using (var replace = await admin.PostAsJsonAsync(root, Request(xml) with { PlanToken = fresh.PlanToken, Decisions = [new(fresh.Conflicts[0].Key, true)] }))
            Assert.True(replace.StatusCode == HttpStatusCode.Created, await replace.Content.ReadAsStringAsync());
        var replaced = await db.VatRegisterEntries.AsNoTracking().SingleAsync(x => x.DocumentId == sale.Id);
        Assert.NotEqual(kept.Id, replaced.Id);
        Assert.NotNull(replaced.ImportId);
        Assert.Equal(1000m, await db.VatRegisterAmounts.Where(x => x.EntryId == replaced.Id && x.Field == "K_19").Select(x => x.Amount).SingleAsync());
        Assert.True(await db.DocumentChanges.AnyAsync(x => x.RecordType == "VatRegisterEntry" && x.RecordId == kept.Id && x.AfterJson == null));

        // Ulga na złe długi w innym miesiącu, policzona od większej kwoty niż w pliku (ADR-069 §7.11): plik nie obniża podstawy.
        await Correct(Assert.Single((await admin.GetFromJsonAsync<VatRegisterEntryItem[]>(documentRegister, Web))!), 2000, 460);
        var relief = new VatRegisterEntry
        {
            DocumentId = sale.Id,
            Register = VatRegisterKind.Sale,
            VatRegisterId = VatRegister.SaleId,
            Period = 210001,
            EventKind = VatEntryEventKind.BadDebt,
            PaymentDueDate = new(2099, 10, 20)
        };
        db.VatRegisterEntries.Add(relief);
        await db.SaveChangesAsync();
        db.VatRegisterAmounts.AddRange(new VatRegisterAmount { EntryId = relief.Id, Field = "K_19", Amount = -1500 }, new VatRegisterAmount { EntryId = relief.Id, Field = "K_20", Amount = -345 });
        await db.SaveChangesAsync();
        var held = await Preview();
        var heldGroup = Assert.Single(held.Conflicts);
        Assert.Equal((VatImportActions.KeepRelief, relief.Id, 5), (heldGroup.Action, heldGroup.LinkedEntryId!.Value, held.ReplacedEntries));
        using (var heldImport = await admin.PostAsJsonAsync(root, Request(xml) with { PlanToken = held.PlanToken, Decisions = [new(heldGroup.Key, true)] }))
            Assert.True(heldImport.StatusCode == HttpStatusCode.Created, await heldImport.Content.ReadAsStringAsync());
        Assert.Equal(2000m, await db.VatRegisterAmounts.Where(x => x.EntryId == replaced.Id && x.Field == "K_19").Select(x => x.Amount).SingleAsync());
        Assert.Equal(6, await db.VatRegisterEntries.CountAsync(x => x.Period == 209910));
        // Po wycofaniu ulgi ten sam plik znów pyta o decyzję; decyzja z podglądu sprzed wycofania nie jest stosowana.
        held = await Preview();
        await db.VatRegisterAmounts.Where(x => x.EntryId == relief.Id).ExecuteDeleteAsync();
        await db.VatRegisterEntries.Where(x => x.Id == relief.Id).ExecuteDeleteAsync();
        using (var outdated = await admin.PostAsJsonAsync(root, Request(xml) with { PlanToken = held.PlanToken }))
            Assert.Equal(HttpStatusCode.Conflict, outdated.StatusCode);
        Assert.Equal(VatImportActions.Conflict, Assert.Single((await Preview()).Conflicts).Action);

        // Wiersz z importu wskazywany przez wiersz z innego miesiąca (np. zapłata po uldze) — zostaje, bez decyzji.
        var payment = new VatRegisterEntry
        {
            DocumentId = sale.Id,
            Register = VatRegisterKind.Sale,
            VatRegisterId = VatRegister.SaleId,
            Period = 209912,
            EventKind = VatEntryEventKind.BadDebtPaid,
            RelatedEntryId = replaced.Id,
            PaidDate = new(2099, 12, 1)
        };
        db.VatRegisterEntries.Add(payment);
        await db.SaveChangesAsync();
        var linked = await Preview();
        var keptLinked = Assert.Single(linked.Conflicts);
        Assert.Equal((VatImportActions.KeepLinked, replaced.Id), (keptLinked.Action, keptLinked.LinkedEntryId!.Value));
        using (var linkedImport = await admin.PostAsJsonAsync(root, Request(xml) with { PlanToken = linked.PlanToken }))
            Assert.True(linkedImport.StatusCode == HttpStatusCode.Created, await linkedImport.Content.ReadAsStringAsync());
        var stillThere = await db.VatRegisterEntries.AsNoTracking().Where(x => x.DocumentId == sale.Id && x.Period == 209910).SingleAsync();
        Assert.Equal((replaced.Id, (int?)null), (stillThere.Id, stillThere.ImportId));
    }

    // Lokalna próba wydajności na prawdziwym pliku właściciela (poza repozytorium), wycofywana:
    // VATOWIEC_JPK_SAMPLE=ścieżka. Fikcyjna firma A nie ma NIP, więc zgodność NIP jest tylko ostrzeżeniem.
    [LocalSampleFact("VATOWIEC_JPK_SAMPLE", preservedVatSql: true)]
    public async Task OptionalLocalSample_ImportsWithinRolledBackTransaction()
    {
        var path = Environment.GetEnvironmentVariable("VATOWIEC_JPK_SAMPLE")!;
        await using var central = await PreservedSystemTransaction.Open();
        await using var first = await PreservedSystemTransaction.Open("Vatowiec_Company_A_Dev");
        var factory = new Contexts(first);
        using var db = factory.Create("", A);
        if (await db.CompanyProfiles.Select(x => x.Nip).SingleOrDefaultAsync() is not null) return;
        var bytes = await File.ReadAllBytesAsync(path);
        var parsed = JpkVatParser.Parse(new MemoryStream(bytes));
        Assert.Empty(parsed.Errors);
        var watch = System.Diagnostics.Stopwatch.StartNew();
        var (plan, errors) = await new Vatowiec.Core.Infrastructure.Imports.VatRegisterImporter(db).Analyze(parsed.File!, bytes, default);
        Assert.Empty(errors);
        var import = await new Vatowiec.Core.Infrastructure.Imports.VatRegisterImporter(db).Execute(plan!, Path.GetFileName(path), false, Guid.NewGuid(), Guid.NewGuid(), "fixture-jpk-sample",
            "fixture-jpk-sample", DateTimeOffset.UtcNow, default);
        Assert.Equal(parsed.File!.Sales.Count + parsed.File.Purchases.Count, await db.VatRegisterEntries.CountAsync(x => x.ImportId == import.Id));
        Console.WriteLine($"JPK sample: {import.DocumentsCreated} dokumentów, {import.ContractorsCreated} kontrahentów, {watch.Elapsed.TotalSeconds:0.0} s");
        Assert.True(watch.Elapsed < TimeSpan.FromMinutes(2));
    }

    [PreservedVatSqlFact]
    public async Task Stability_PurchaseIdentityIsNotTheLocalId()
    {
        await using var first = await PreservedSystemTransaction.Open("Vatowiec_Company_A_Dev");
        using var db = new Contexts(first).Create("", A);
        var importer = new Vatowiec.Core.Infrastructure.Imports.VatRegisterImporter(db);
        var sample = JpkVatParser.Parse(new MemoryStream(Encoding.UTF8.GetBytes(JpkVatTests.Sample("1111111111")))).File!;
        var a = sample.Purchases[0] with { DocumentNumber = "TEST-IDENTITY-2099" };
        var b = sample.Purchases[1] with { DocumentNumber = a.DocumentNumber };
        var (plan, errors) = await importer.Analyze(sample with { Sales = [], Purchases = [a, b, a with { LineNumber = 3 }] }, [1], default);
        Assert.Empty(errors);
        Assert.Equal(2, plan!.Documents.Count);
        Assert.Same(plan.Rows[0].Document, plan.Rows[2].Document);
        Assert.NotSame(plan.Rows[0].Document, plan.Rows[1].Document);
        var unknown = a with { ContractorNumber = "BRAK" };
        var conflict = await importer.Analyze(sample with { Sales = [], Purchases = [unknown, b with { ContractorNumber = null }] }, [2], default);
        Assert.Null(conflict.Plan);
        Assert.Contains(conflict.Errors, x => x.Contains("sprzedawc"));
    }
}
