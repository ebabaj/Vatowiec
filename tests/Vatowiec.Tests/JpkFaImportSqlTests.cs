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
using Vatowiec.Core.Application;
using Vatowiec.Core.Domain;
using Vatowiec.Core.Infrastructure.Identity;
using Vatowiec.Core.Infrastructure.Persistence;
using Vatowiec.SharedContracts;

namespace Vatowiec.Tests;

// ADR-052: import faktur z fikcyjnego JPK_FA na zmigrowanej bazie developerskiej, w transakcji
// wycofywanej na końcu: nowe faktury, uzupełnienie faktury bez pozycji, pominięcie kompletnej,
// adresy nabywcy w wersjach z datą „obowiązuje od”.
[Collection("LocalSql")]
[Trait("Category", "SqlIntegration")]
public sealed class JpkFaImportSqlTests
{
    private static readonly Guid A = Guid.Parse("aaaaaaaa-0000-4000-8000-000000000001");
    private static readonly JsonSerializerOptions Web = new(JsonSerializerDefaults.Web);

    private sealed class Contexts(PreservedSystemTransaction a) : ICompanyDatabaseContextFactory
    {
        public CompanyDbContext Create(string connectionString, Guid companyId) =>
            new(new DbContextOptionsBuilder<CompanyDbContext>(a.CompanyOptions).Options, new CompanyContext(companyId));
    }

    private static VatImportRequest Request(string xml, Guid? operation = null) =>
        new("JPK_FA_fikcyjny.xml", Convert.ToBase64String(Encoding.UTF8.GetBytes(xml)), false, operation ?? Guid.NewGuid());

    [PreservedVatSqlFact]
    public async Task Import_CreatesCompletesAndSkipsInvoices_AddressVersionsWithValidFrom_AllRolledBack()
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
        var owner = new ApplicationUser { Id = Guid.NewGuid(), UserName = "fixture-jpkfa-owner-" + Guid.NewGuid().ToString("N") };
        Assert.True((await users.CreateAsync(owner, password)).Succeeded);
        system.CompanyAccesses.Add(new(owner.Id, A, CompanyPermission.ViewProfile | CompanyPermission.ViewDocuments | CompanyPermission.EditDocuments |
            CompanyPermission.ViewContractors | CompanyPermission.EditContractors));
        await system.SaveChangesAsync();

        using var db = factory.Create("", A);
        var own = await db.Contractors.SingleAsync(x => x.Id == Contractor.OwnCompanyId);
        var companyNip = await db.CompanyProfiles.Select(x => x.Nip).SingleOrDefaultAsync() ?? own.TaxId;
        if (companyNip is null) { companyNip = "4444444444"; own.SetIdentifiers(companyNip, own.VatEuId, own.KsefIdWew); }
        companyNip = new string(companyNip.Where(char.IsAsciiDigit).ToArray());
        // Nabywca już w kartotece, bez adresu (np. z JPK_V7).
        var buyer = new Contractor("FIXTURE-FA-" + Guid.NewGuid().ToString("N")[..12], "Nabywca z kartoteki", "PL", JpkFaTests.BuyerNip);
        db.Contractors.Add(buyer); await db.SaveChangesAsync();
        // FV/1 z JPK_V7 — bez pozycji, ze stopką z pól K; FV/2 — wpisana ręcznie, z pozycją.
        var kinds = await db.DocumentKinds.ToDictionaryAsync(x => x.Symbol, x => x.Id);
        var kr = await db.VatCategories.Where(x => x.Code == "KR").Select(x => x.Id).SingleAsync();
        var fromV7 = new Document { DocumentKindId = kinds["FS"], AuthorContractorId = Contractor.OwnCompanyId, Number = "FV/1/2099", IssueDate = new(2099, 4, 10) };
        var manual = new Document { DocumentKindId = kinds["FS"], AuthorContractorId = Contractor.OwnCompanyId, Number = "FV/2/2099", Notes = "ręcznie" };
        db.Documents.AddRange(fromV7, manual); await db.SaveChangesAsync();
        db.DocumentChanges.Add(new DocumentChange("Document", fromV7.Id, owner.Id, Guid.NewGuid(), "jpk", DateTimeOffset.UtcNow.AddHours(-2), "jpk-test", null, "{}"));
        await db.SaveChangesAsync();
        db.DocumentVatSummaries.Add(new DocumentVatSummary { DocumentId = fromV7.Id, VatCategoryId = kr, NetAmount = 999m, VatAmount = 231m });
        db.DocumentLines.Add(new DocumentLine { DocumentId = manual.Id, LineNumber = 1, Name = "Pozycja ręczna", NetAmount = 1m });
        // ADR-049 §7.3: JPK_FA nie podaje formy płatności — import jej nie dopisuje ani nie kasuje.
        db.DocumentPayments.Add(new DocumentPayment { DocumentId = fromV7.Id, PaymentKind = DocumentPaymentKind.Method, PaymentMethodCode = "CASH" });
        await db.SaveChangesAsync();
        var contractorsBefore = await db.Contractors.CountAsync();
        var xml = JpkFaTests.Sample(companyNip);

        using var client = app.CreateClient(new() { BaseAddress = new("https://localhost"), AllowAutoRedirect = false });
        await GusConfigurationSqlTests.Login(client, owner.UserName!, password);
        var root = $"/api/v1/companies/{A}/vat-register/imports";
        using var previewed = await client.PostAsJsonAsync(root + "/preview", Request(xml));
        Assert.Equal(HttpStatusCode.OK, previewed.StatusCode);
        var preview = (await previewed.Content.ReadFromJsonAsync<VatImportPreview>(Web))!;
        Assert.Equal(("JPK_FA (4)", 4, 2, 1, 1, 1, 4, 3), (preview.FormCode, preview.SaleRows, preview.NewDocuments, preview.DocumentsToComplete,
            preview.ExistingDocuments, preview.NewContractors, preview.Lines, preview.Addresses));
        Assert.True(preview.IsInvoiceFile);
        Assert.Equal(HttpStatusCode.BadRequest, (await client.PostAsJsonAsync(root + "/preview", Request(JpkFaTests.Sample(companyNip, invoiceTotal: "1.00")))).StatusCode);

        var question = Assert.Single(preview.Replacements);
        Assert.Equal(("FV/2/2099", "nie wiadomo, skąd pochodzi jego treść"), (question.Number, question.Question.Text));

        // Dokument bez pozycji ujęty w ewidencji: uzupełnia się, a wpis zostaje (ADR-092 §11.30).
        var registered = new VatRegisterEntry
        {
            DocumentId = fromV7.Id,
            Register = VatRegisterKind.Sale,
            VatRegisterId = VatRegister.SaleId,
            Period = 209912
        };
        db.VatRegisterEntries.Add(registered);
        await db.SaveChangesAsync();

        using var imported = await client.PostAsJsonAsync(root, Request(xml));
        Assert.Equal(HttpStatusCode.Created, imported.StatusCode);
        var import = (await imported.Content.ReadFromJsonAsync<VatImportItem>(Web))!;
        Assert.Equal((2, 1, 1, new DateOnly(2099, 4, 1)), (import.DocumentsCreated, import.DocumentsCompleted, import.ContractorsCreated, import.DateFrom!.Value));
        Assert.True(await db.VatRegisterEntries.AnyAsync(x => x.Id == registered.Id));
        Assert.False(await db.VatRegisterEntries.AnyAsync(x => x.ImportId == import.Id)); // JPK_FA nie tworzy rejestru VAT
        Assert.Equal(contractorsBefore + 1, await db.Contractors.CountAsync());

        // Uzupełniona faktura z JPK_V7: pozycje, stopka z JPK_FA zamiast pól K, data sprzedaży, historia zmian.
        var completed = await db.Documents.AsNoTracking().SingleAsync(x => x.Id == fromV7.Id);
        Assert.Equal((new DateOnly(2099, 4, 9), 1230m, "PLN"), (completed.SaleDate!.Value, completed.TotalAmount!.Value, completed.CurrencyCode));
        Assert.Equal("Usługa A", (await db.DocumentLines.SingleAsync(x => x.DocumentId == fromV7.Id)).Name);
        var summary = await db.DocumentVatSummaries.SingleAsync(x => x.DocumentId == fromV7.Id);
        Assert.Equal((1000m, 230m), (summary.NetAmount!.Value, summary.VatAmount!.Value));
        Assert.True(await db.DocumentChanges.AnyAsync(x => x.RecordType == "Document" && x.RecordId == fromV7.Id && x.Operation == "Update"));
        Assert.Equal((DocumentPaymentKind.Method, "CASH"), await db.DocumentPayments.Where(x => x.DocumentId == fromV7.Id).Select(x => ValueTuple.Create(x.PaymentKind, x.PaymentMethodCode!)).SingleAsync());
        // Faktura kompletna (z pozycjami) — bez zmian.
        Assert.Equal("Pozycja ręczna", (await db.DocumentLines.SingleAsync(x => x.DocumentId == manual.Id)).Name);
        Assert.False(await db.DocumentVatSummaries.AnyAsync(x => x.DocumentId == manual.Id));
        // Korekta: rodzaj FKS i powiązanie z fakturą korygowaną.
        var correction = await db.Documents.SingleAsync(x => x.Number == "KOR/1/2099" && x.AuthorContractorId == Contractor.OwnCompanyId);
        Assert.Equal(kinds["FKS"], correction.DocumentKindId);
        var relation = await db.DocumentRelations.SingleAsync(x => x.DocumentId == correction.Id);
        Assert.Equal((fromV7.Id, "FV/1/2099", "Rabat"), (relation.RelatedDocumentId!.Value, relation.RelatedNumber, relation.CorrectionReason));
        Assert.Equal(new[] { (1, Contractor.OwnCompanyId), (2, buyer.Id) },
            (await db.DocumentParties.Where(x => x.DocumentId == correction.Id).OrderBy(x => x.PartyRoleId).ToListAsync()).Select(x => (x.PartyRoleId, x.ContractorId)));
        Assert.False(await db.DocumentPayments.AnyAsync(x => x.DocumentId == correction.Id && x.PaymentMethodCode != null));
        // Faktura dla nabywcy z UE: stopka WDT 0%, pozycja ze stawką 0.
        var eu = await db.Documents.SingleAsync(x => x.Number == "FV/3/2099" && x.AuthorContractorId == Contractor.OwnCompanyId);
        var wdt = await db.VatCategories.Where(x => x.Code == "WDT").Select(x => x.Id).SingleAsync();
        Assert.Equal(wdt, (await db.DocumentVatSummaries.SingleAsync(x => x.DocumentId == eu.Id)).VatCategoryId);
        Assert.Equal(await db.VatRates.Where(x => x.Code == "0").Select(x => (int?)x.Id).SingleAsync(), (await db.DocumentLines.SingleAsync(x => x.DocumentId == eu.Id)).VatRateId);

        // Adresy nabywcy: dwie wersje z datą „obowiązuje od”, domyślna najnowsza; nazwa z kartoteki bez zmian.
        var addresses = await db.ContractorAddresses.Where(x => x.ContractorId == buyer.Id).OrderBy(x => x.ValidFrom).ToListAsync();
        Assert.Equal(new[] { ("ul. Długa 5", "00-001", new DateOnly(2099, 4, 9), false), ("ul. Krótka 2", "00-002", new DateOnly(2099, 6, 15), true) },
            addresses.Select(x => (x.Street!, x.PostalCode!, x.ValidFrom!.Value, x.IsDefault)));
        Assert.Equal("Nabywca z kartoteki", (await db.Contractors.AsNoTracking().SingleAsync(x => x.Id == buyer.Id)).Name);
        var german = await db.Contractors.SingleAsync(x => x.VatEuId == "DE123456789");
        var germanAddress = await db.ContractorAddresses.SingleAsync(x => x.ContractorId == german.Id);
        Assert.Equal(("Hauptstraße 1, Berlin", "DE", new DateOnly(2099, 5, 5)), (germanAddress.Street!, germanAddress.CountryCode!, germanAddress.ValidFrom!.Value));

        // Ponowny import tego samego pliku: wszystko już kompletne, adresy istnieją — bez zmian.
        using var again = await client.PostAsJsonAsync(root, Request(xml));
        Assert.Equal(HttpStatusCode.Created, again.StatusCode);
        var second = (await again.Content.ReadFromJsonAsync<VatImportItem>(Web))!;
        Assert.Equal((0, 0, 0), (second.DocumentsCreated, second.DocumentsCompleted, second.ContractorsCreated));
        Assert.Equal(2, await db.ContractorAddresses.CountAsync(x => x.ContractorId == buyer.Id));
        Assert.Null((await db.VatRegisterImports.SingleAsync(x => x.Id == import.Id)).ReplacedByImportId);

        // Dokument z pozycjami: po zgodzie treść z pliku zastępuje ręczną, a dane, których plik nie podaje, zostają.
        db.ChangeTracker.Clear();
        using var asking = await client.PostAsJsonAsync(root + "/preview", Request(xml));
        var agreements = (await asking.Content.ReadFromJsonAsync<VatImportPreview>(Web))!.Replacements;
        Assert.Contains(agreements, x => x.Number == "FV/1/2099" && x.Question.Text.Contains("rejestrze VAT (12.2099)", StringComparison.Ordinal));
        using var replaced = await client.PostAsJsonAsync(root, Request(xml) with { Agreements = [agreements.Single(x => x.Number == "FV/2/2099").Question.Agreement] });
        Assert.Equal(HttpStatusCode.Created, replaced.StatusCode);
        Assert.Equal((0, 1), await replaced.Content.ReadFromJsonAsync<VatImportItem>(Web) is { } third ? (third.DocumentsCreated, third.DocumentsCompleted) : default);
        Assert.DoesNotContain("Pozycja ręczna", await db.DocumentLines.Where(x => x.DocumentId == manual.Id).Select(x => x.Name).ToListAsync());
        Assert.True(await db.DocumentVatSummaries.AnyAsync(x => x.DocumentId == manual.Id));
        Assert.Equal("ręcznie", (await db.Documents.AsNoTracking().SingleAsync(x => x.Id == manual.Id)).Notes);
    }

    // Lokalna próba na prawdziwych plikach właściciela (poza repozytorium), wycofywana:
    // VATOWIEC_JPK_FA_SAMPLES=ścieżki oddzielone średnikiem. Fikcyjna firma A nie ma NIP.
    [LocalSampleFact("VATOWIEC_JPK_FA_SAMPLES", preservedVatSql: true)]
    public async Task OptionalLocalSamples_ImportWithinRolledBackTransaction()
    {
        var paths = (Environment.GetEnvironmentVariable("VATOWIEC_JPK_FA_SAMPLES") ?? "").Split(';', StringSplitOptions.RemoveEmptyEntries);
        await using var central = await PreservedSystemTransaction.Open();
        await using var first = await PreservedSystemTransaction.Open("Vatowiec_Company_A_Dev");
        using var db = new Contexts(first).Create("", A);
        if (await db.CompanyProfiles.Select(x => x.Nip).SingleOrDefaultAsync() is not null) return;
        foreach (var path in paths)
        {
            var bytes = await File.ReadAllBytesAsync(path);
            var parsed = JpkFaParser.Parse(new MemoryStream(bytes));
            Assert.Empty(parsed.Errors);
            var (plan, errors) = await new Vatowiec.Core.Infrastructure.Imports.JpkFaImporter(db).Analyze(parsed.File!, bytes, default);
            Assert.Empty(errors);
            var import = await new Vatowiec.Core.Infrastructure.Imports.JpkFaImporter(db).Execute(plan!, new FakeRates(), Path.GetFileName(path), false, Guid.NewGuid(), Guid.NewGuid(),
                "fixture-jpkfa-sample", "fixture-jpkfa-sample", DateTimeOffset.UtcNow, default);
            Console.WriteLine($"JPK_FA sample {Path.GetFileName(path)}: nowe {import.DocumentsCreated}, uzupełnione {import.DocumentsCompleted}, " +
                $"kontrahenci {import.ContractorsCreated}, adresy {plan!.Addresses.Count}, ostrzeżenia: {string.Join(" | ", plan.Warnings)}");
        }
    }
}
