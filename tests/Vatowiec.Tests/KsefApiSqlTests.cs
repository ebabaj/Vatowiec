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
using Vatowiec.Core.Infrastructure.Integrations;
using Vatowiec.Core.Infrastructure.Persistence;
using Vatowiec.SharedContracts;

namespace Vatowiec.Tests;

// ADR-055: API skrzynki KSeF — ustawienia z tokenem zaszyfrowanym kluczem usługi, „Pobierz teraz”, lista miesiąca,
// podgląd i dodanie do dokumentów (nowy / zastąpienie dokumentu z FakturaXL / dokument poprawiony ręcznie zostaje).
// Faktury FA(3) fikcyjne; transakcja wycofywana na bazie developerskiej.
[Collection("LocalSql")]
[Trait("Category", "SqlIntegration")]
public sealed class KsefApiSqlTests
{
    private static readonly Guid A = Guid.Parse("aaaaaaaa-0000-4000-8000-000000000001");
    private static readonly JsonSerializerOptions Web = new(JsonSerializerDefaults.Web);
    private const string SupplierNip = "1111111111", BuyerNip = "2222222222";
    private const string K1 = "4444444444-20990105-0123456789AB-01", K2 = "1111111111-20990106-0123456789AB-02", K3 = "4444444444-20990107-0123456789AB-03";

    private sealed class Contexts(PreservedSystemTransaction a) : ICompanyDatabaseContextFactory
    {
        public CompanyDbContext Create(string connectionString, Guid companyId) =>
            new(new DbContextOptionsBuilder<CompanyDbContext>(a.CompanyOptions).Options, new CompanyContext(companyId));
    }

    // Faktura FA(3) w kształcie wzoru MF (dane fikcyjne).
    internal static byte[] Fa(string sellerNip, string sellerName, string buyerNip, string buyerName, string number, string issued,
        string kind = "VAT", string? corrected = null, string footer = "") => Encoding.UTF8.GetBytes($"""
        <?xml version="1.0" encoding="UTF-8"?>
        <Faktura xmlns="http://crd.gov.pl/wzor/2025/06/25/13775/">
          <Naglowek><KodFormularza kodSystemowy="FA (3)" wersjaSchemy="1-0E">FA</KodFormularza><WariantFormularza>3</WariantFormularza>
            <DataWytworzeniaFa>{issued}T10:00:00Z</DataWytworzeniaFa></Naglowek>
          <Podmiot1><DaneIdentyfikacyjne><NIP>{sellerNip}</NIP><Nazwa>{sellerName}</Nazwa></DaneIdentyfikacyjne>
            <Adres><KodKraju>PL</KodKraju><AdresL1>ul. Testowa 1</AdresL1><AdresL2>00-001 Warszawa</AdresL2></Adres></Podmiot1>
          <Podmiot2><DaneIdentyfikacyjne><NIP>{buyerNip}</NIP><Nazwa>{buyerName}</Nazwa></DaneIdentyfikacyjne>
            <Adres><KodKraju>PL</KodKraju><AdresL1>ul. Polna 2</AdresL1><AdresL2>00-002 Kraków</AdresL2></Adres><JST>2</JST><GV>2</GV></Podmiot2>
          <Fa><KodWaluty>PLN</KodWaluty><P_1>{issued}</P_1><P_1M>Warszawa</P_1M><P_2>{number}</P_2><P_6>{issued}</P_6>
            <P_13_1>100.00</P_13_1><P_14_1>23.00</P_14_1>{footer}<P_15>123.00</P_15>
            <Adnotacje><P_16>2</P_16><P_17>2</P_17><P_18>2</P_18><P_18A>1</P_18A><Zwolnienie><P_19N>1</P_19N></Zwolnienie>
              <NoweSrodkiTransportu><P_22N>1</P_22N></NoweSrodkiTransportu><P_23>2</P_23><PMarzy><P_PMarzyN>1</P_PMarzyN></PMarzy></Adnotacje>
            <RodzajFaktury>{kind}</RodzajFaktury>{(corrected is null ? "" : $"<PrzyczynaKorekty>Rabat</PrzyczynaKorekty><DaneFaKorygowanej><DataWystFaKorygowanej>2099-01-02</DataWystFaKorygowanej><NrFaKorygowanej>FV 0/2099</NrFaKorygowanej><NrKSeF>1</NrKSeF><NrKSeFFaKorygowanej>{corrected}</NrKSeFFaKorygowanej></DaneFaKorygowanej>")}
            <DodatkowyOpis><Klucz>Zamówienie</Klucz><Wartosc>ZAM/7</Wartosc></DodatkowyOpis>
            <FaWiersz><NrWierszaFa>1</NrWierszaFa><P_7>Usługa testowa</P_7><P_8A>szt.</P_8A><P_8B>2</P_8B><P_9A>50.00</P_9A><P_11>100.00</P_11><P_12>23</P_12><GTU>GTU_12</GTU></FaWiersz>
            <Platnosc><TerminPlatnosci><Termin>2099-01-20</Termin></TerminPlatnosci><FormaPlatnosci>6</FormaPlatnosci>
              <RachunekBankowy><NrRB>73111111111111111111111111</NrRB></RachunekBankowy></Platnosc></Fa>
          <Stopka><Informacje><StopkaFaktury>Kapitał zakładowy fikcyjny</StopkaFaktury></Informacje></Stopka>
        </Faktura>
        """);

    [PreservedVatSqlFact]
    public async Task Settings_Download_InboxAndAddToDocuments_AllRolledBack()
    {
        var keys = Path.Combine(Path.GetTempPath(), "VatowiecKsefKeyTest", Guid.NewGuid().ToString("N"));
        await using var central = await PreservedSystemTransaction.Open();
        await using var first = await PreservedSystemTransaction.Open("Vatowiec_Company_A_Dev");
        var factory = new Contexts(first);
        var pdf = new FakePdf();
        using var app = new WebApplicationFactory<Program>().WithWebHostBuilder(builder =>
        {
            builder.UseEnvironment("Development"); builder.ConfigureLogging(log => log.ClearProviders());
            builder.ConfigureServices(services =>
            {
                services.RemoveAll<SystemDbContext>(); services.AddScoped(_ => central.Context());
                services.RemoveAll<ICompanyDatabaseContextFactory>(); services.AddSingleton<ICompanyDatabaseContextFactory>(factory);
                services.AddDataProtection().UseEphemeralDataProtectionProvider();
                services.AddScoped(_ => ProductionRegistryTests.Settings("Mock"));
                services.RemoveAll<IKsefPdfRenderer>(); services.AddSingleton<IKsefPdfRenderer>(pdf);
            });
        });
        try
        {
            using var scope = app.Services.CreateScope(); var system = scope.ServiceProvider.GetRequiredService<SystemDbContext>();
            var users = scope.ServiceProvider.GetRequiredService<UserManager<ApplicationUser>>();
            var password = "Fixture!a1-" + Guid.NewGuid().ToString("N");
            var owner = new ApplicationUser { Id = Guid.NewGuid(), UserName = "fixture-ksef-owner-" + Guid.NewGuid().ToString("N") };
            Assert.True((await users.CreateAsync(owner, password)).Succeeded);
            system.CompanyAccesses.Add(new(owner.Id, A, CompanyPermission.ViewProfile | CompanyPermission.ViewDocuments | CompanyPermission.EditDocuments |
                CompanyPermission.ViewContractors | CompanyPermission.EditContractors | CompanyPermission.ManageCompanyIntegrations));
            // Klucz usługi Operations (jak po jej uruchomieniu).
            var store = KsefTests.Store(keys);
            await system.ServiceKeys.Where(x => x.Purpose == ServiceKey.KsefToken).ExecuteDeleteAsync();
            system.ServiceKeys.Add(new ServiceKey { PublicKey = store.PublicKey, KeyId = KsefTokenSeal.KeyId(store.PublicKey), CreatedAtUtc = DateTimeOffset.UtcNow });
            await system.SaveChangesAsync();

            using var db = factory.Create("", A);
            var own = await db.Contractors.SingleAsync(x => x.Id == Contractor.OwnCompanyId);
            if (await db.CompanyProfiles.Select(x => x.Nip).SingleOrDefaultAsync() is null && own.TaxId is null)
            { own.SetIdentifiers(KsefTests.CompanyNip, own.VatEuId, own.KsefIdWew); await db.SaveChangesAsync(); }
            await db.KsefConfigurations.ExecuteDeleteAsync();

            using var client = app.CreateClient(new() { BaseAddress = new("https://localhost"), AllowAutoRedirect = false });
            await GusConfigurationSqlTests.Login(client, owner.UserName!, password);
            var root = $"/api/v1/companies/{A}";

            // Ustawienia i token.
            var status = (await client.GetFromJsonAsync<KsefSettingsResponse>(root + "/integrations/ksef", Web))!;
            Assert.Equal((false, true, 60, KsefEnvironments.Production), (status.TokenConfigured, status.ServiceReady, status.IntervalMinutes, status.Environment));
            Assert.Equal(HttpStatusCode.BadRequest, (await client.PostAsync(root + "/ksef/downloads", null)).StatusCode); // brak tokenu
            Assert.Equal(HttpStatusCode.BadRequest, (await client.PutAsJsonAsync(root + "/integrations/ksef",
                new SaveKsefSettingsRequest(KsefEnvironments.Test, "x", 5, true, null, status.RowVersion))).StatusCode); // za często
            using var saved = await client.PutAsJsonAsync(root + "/integrations/ksef",
                new SaveKsefSettingsRequest(KsefEnvironments.Test, " token-fikcyjny ", 60, true, new DateOnly(2026, 3, 1), status.RowVersion));
            Assert.Equal(HttpStatusCode.OK, saved.StatusCode);
            status = (await saved.Content.ReadFromJsonAsync<KsefSettingsResponse>(Web))!;
            Assert.True(status.TokenConfigured);
            Assert.DoesNotContain("token-fikcyjny", await saved.Content.ReadAsStringAsync());
            var config = await db.KsefConfigurations.AsNoTracking().SingleAsync();
            Assert.Equal("token-fikcyjny", store.Unseal(config.ProtectedToken!));
            Assert.NotNull((await system.KsefSchedules.AsNoTracking().SingleAsync(x => x.CompanyId == A)).NextRunAtUtc);

            // ADR-099 §1: data końca z tokenu; zapis samych ustawień jej nie zmienia, a nowy token — tak.
            Assert.Null(status.TokenValidTo);
            async Task<DateOnly?> TokenEnd(string? token)
            {
                using var response = await client.PutAsJsonAsync(root + "/integrations/ksef",
                    new SaveKsefSettingsRequest(KsefEnvironments.Test, token, 60, true, new DateOnly(2026, 3, 1), status.RowVersion));
                Assert.Equal(HttpStatusCode.OK, response.StatusCode);
                status = (await response.Content.ReadFromJsonAsync<KsefSettingsResponse>(Web))!;
                return status.TokenValidTo;
            }
            var dated = "20270115-EC-0000000000-0000000000-00|nip-0000000000|exp-20270414|" + new string('a', 64);
            Assert.Equal(new DateOnly(2027, 4, 14), await TokenEnd(dated));
            Assert.Equal(dated, store.Unseal((await db.KsefConfigurations.AsNoTracking().SingleAsync()).ProtectedToken!));
            Assert.Equal(new DateOnly(2027, 4, 14), await TokenEnd(null));
            Assert.Null(await TokenEnd("token-fikcyjny"));
            Assert.Equal(HttpStatusCode.Conflict, (await client.PutAsJsonAsync(root + "/integrations/ksef",
                new SaveKsefSettingsRequest(KsefEnvironments.Test, null, 60, true, null, "AAAAAAAAAAA="))).StatusCode);

            // ADR-099: certyfikat — hasło sprawdzane od razu, w bazie tylko zaszyfrowany certyfikat z kluczem, bez hasła i klucza w odpowiedzi.
            using (var login = KsefCertificateTests.Create(true))
            {
                var path = root + "/integrations/ksef/certificate"; var key = KsefCertificateTests.Key(login, "haslo-fikcyjne");
                using (var wrong = await client.PutAsJsonAsync(path, new SaveKsefCertificateRequest(login.RawData, key, "inne", status.RowVersion)))
                {
                    Assert.Equal(HttpStatusCode.BadRequest, wrong.StatusCode);
                    Assert.Contains("ksef_certificate_password", await wrong.Content.ReadAsStringAsync());
                }
                Assert.Equal(HttpStatusCode.Conflict, (await client.PutAsJsonAsync(path, new SaveKsefCertificateRequest(login.RawData, key, "haslo-fikcyjne", "AAAAAAAAAAA="))).StatusCode);
                using var stored = await client.PutAsJsonAsync(path, new SaveKsefCertificateRequest(login.RawData, key, "haslo-fikcyjne", status.RowVersion));
                Assert.Equal(HttpStatusCode.OK, stored.StatusCode);
                var withCertificate = (await stored.Content.ReadFromJsonAsync<KsefSettingsResponse>(Web))!;
                Assert.Equal((true, true, "Jan Fikcyjny"), (withCertificate.CertificateConfigured, withCertificate.TokenConfigured, withCertificate.CertificateName));
                using (var unpacked = KsefCertificateFile.Unpack(store.UnsealLarge((await db.KsefConfigurations.AsNoTracking().SingleAsync()).ProtectedCertificate!)))
                    Assert.Equal((login.Thumbprint, true), (unpacked.Thumbprint, unpacked.HasPrivateKey));
                using var gone = await client.SendAsync(new HttpRequestMessage(HttpMethod.Delete, path) { Content = JsonContent.Create(new DeleteKsefTokenRequest(withCertificate.RowVersion, true)) });
                status = (await gone.Content.ReadFromJsonAsync<KsefSettingsResponse>(Web))!;
                Assert.Equal((false, null, true), (status.CertificateConfigured, status.CertificateName, status.TokenConfigured));
                Assert.NotNull((await system.KsefSchedules.AsNoTracking().SingleAsync(x => x.CompanyId == A)).NextRunAtUtc); // token zostaje — pobieranie też
            }

            // „Pobierz teraz”: jedno zlecenie naraz.
            using var requested = await client.PostAsync(root + "/ksef/downloads", null);
            Assert.Equal(HttpStatusCode.Created, requested.StatusCode);
            var download = (await requested.Content.ReadFromJsonAsync<KsefDownloadItem>(Web))!;
            Assert.Equal((KsefDownloadTriggers.Manual, KsefDownloadStatus.Requested), (download.Trigger, download.Status));
            using var again = await client.PostAsync(root + "/ksef/downloads", null);
            Assert.Equal((HttpStatusCode.OK, download.Id), (again.StatusCode, (await again.Content.ReadFromJsonAsync<KsefDownloadItem>(Web))!.Id));

            // Skrzynka (jak po pobraniu przez usługę Operations): sprzedaż nowa, koszt z FakturaXL, sprzedaż poprawiona ręcznie.
            var kinds = await db.DocumentKinds.ToDictionaryAsync(x => x.Symbol, x => x.Id);
            var supplier = new Contractor("KSEFTEST-DOSTAWCA", "Dostawca fikcyjny", "PL", SupplierNip, null);
            db.Contractors.Add(supplier); await db.SaveChangesAsync();
            var fromFxl = new Document { DocumentKindId = kinds["FZ"], AuthorContractorId = supplier.Id, Number = "FZ 5/2099", KsefNumber = K2, Notes = "z FakturaXL" };
            var edited = new Document { DocumentKindId = kinds["FS"], AuthorContractorId = Contractor.OwnCompanyId, Number = "FV 3/2099", KsefNumber = K3 };
            db.Documents.AddRange(fromFxl, edited); await db.SaveChangesAsync();
            db.DocumentChanges.Add(new DocumentChange("Document", fromFxl.Id, owner.Id, Guid.NewGuid(), "fxl", DateTimeOffset.UtcNow.AddHours(-2), "fakturaxl-test", null, "{}"));
            await db.SaveChangesAsync();
            var current = (await client.GetFromJsonAsync<DocumentResponse>($"{root}/documents/{edited.Id}", Web))!;
            using (var put = await client.PutAsJsonAsync($"{root}/documents/{edited.Id}",
                new DocumentWriteRequest(current.Data with { Header = current.Data.Header with { Notes = "poprawka ręczna" } }, current.RowVersion)))
                Assert.Equal(HttpStatusCode.OK, put.StatusCode);
            var box = new KsefDownload { Status = KsefDownloadStatus.Done, RequestedAtUtc = DateTimeOffset.UtcNow };
            db.KsefDownloads.Add(box); await db.SaveChangesAsync();
            KsefInvoice Inbox(string number, string role, byte[] content, string invoice, DateOnly issued, DateTimeOffset acquired) => new()
            {
                KsefNumber = number,
                Role = role,
                Content = content,
                InvoiceNumber = invoice,
                InvoiceType = "Vat",
                FormCode = "FA (3)",
                IssueDate = issued,
                AcquisitionAtUtc = acquired,
                SellerNip = role == KsefRoles.Seller ? KsefTests.CompanyNip : SupplierNip,
                GrossAmount = 123m,
                Currency = "PLN",
                DownloadId = box.Id
            };
            var sale = Inbox(K1, KsefRoles.Seller, Fa(KsefTests.CompanyNip, "Firma fikcyjna", BuyerNip, "Nabywca fikcyjny", "FV 1/2099", "2099-01-05",
                // Puste pole stopki „8% lub 7%” bez takich pozycji nie wstrzymuje dodania, a wiersz stopki nie powstaje.
                footer: "<P_13_2>0.00</P_13_2><P_14_2>0.00</P_14_2>"),
                "FV 1/2099", new(2099, 1, 5), new(2099, 1, 5, 9, 0, 0, TimeSpan.Zero));
            var cost = Inbox(K2, KsefRoles.Buyer, Fa(SupplierNip, "Dostawca fikcyjny", KsefTests.CompanyNip, "Firma fikcyjna", "FZ 5/2099", "2099-01-06", "KOR", K3),
                "FZ 5/2099", new(2099, 1, 6), new(2099, 1, 31, 23, 30, 0, TimeSpan.Zero)); // 1 lutego w Polsce
            var manual = Inbox(K3, KsefRoles.Seller, Fa(KsefTests.CompanyNip, "Firma fikcyjna", BuyerNip, "Nabywca fikcyjny", "FV 3/2099", "2099-01-07"),
                "FV 3/2099", new(2099, 1, 7), new(2099, 1, 7, 9, 0, 0, TimeSpan.Zero));
            db.KsefInvoices.AddRange(sale, cost, manual); await db.SaveChangesAsync();

            var sales = (await client.GetFromJsonAsync<KsefInvoiceItem[]>($"{root}/ksef/invoices?period=209901&role=Seller", Web))!;
            Assert.Equal([K1, K3], sales.Select(x => x.KsefNumber));
            Assert.Empty((await client.GetFromJsonAsync<KsefInvoiceItem[]>($"{root}/ksef/invoices?period=209901&role=Buyer", Web))!);
            Assert.Equal(K2, Assert.Single((await client.GetFromJsonAsync<KsefInvoiceItem[]>($"{root}/ksef/invoices?period=209902&role=Buyer", Web))!).KsefNumber);
            // ADR-057 krok 5: wspólna tabela — miesiąc wg wpływu (czas polski), lista wartości autofiltru, złe kryteria.
            using (var search = await client.PostAsJsonAsync(root + "/ksef/invoices/search", new KsefInvoiceSearchRequest(KsefRoles.Buyer, new(TablePeriods.Received, 209902, 209902))))
                Assert.Equal(K2, Assert.Single((await search.Content.ReadFromJsonAsync<KsefInvoiceItem[]>(Web))!).KsefNumber);
            using (var values = await client.PostAsJsonAsync(root + "/ksef/invoices/column-values",
                new KsefColumnValuesRequest(new(KsefRoles.Seller, new(TablePeriods.Issue, 209901, 209901)), "InvoiceNumber")))
                Assert.Equal(["FV 1/2099", "FV 3/2099"], (await values.Content.ReadFromJsonAsync<TableColumnValuesResponse>(Web))!.Values.Select(x => x.Value));
            using (var invalid = await client.PostAsJsonAsync(root + "/ksef/invoices/search", new KsefInvoiceSearchRequest(KsefRoles.Buyer, new("Paid", 209901, 209901))))
                Assert.Equal(HttpStatusCode.BadRequest, invalid.StatusCode);
            // ADR-079 §10: liczba faktur na pasek stanu — pasujące do autofiltru z wszystkich faktur miesiąca i roli.
            using (var count = await client.PostAsJsonAsync(root + "/ksef/invoices/count", new KsefInvoiceSearchRequest(KsefRoles.Seller, new(TablePeriods.Issue, 209901, 209901),
                Filters: [new("InvoiceNumber", ["FV 1/2099"])])))
                Assert.Equal(new TableCountResponse(1, 2), await count.Content.ReadFromJsonAsync<TableCountResponse>(Web));
            // ADR-092 §3.4: liczby przy zakładkach miesięcy — wszystkie faktury i niedodane do dokumentów; data wystawienia albo wpływu.
            foreach (var (kind, period) in new[] { (TablePeriods.Issue, 209901), (TablePeriods.Received, 209902) })
                using (var months = await client.PostAsJsonAsync(root + "/ksef/invoices/months", new KsefInvoiceSearchRequest(KsefRoles.Buyer, new(kind, 209901, 209912))))
                    Assert.Equal([new DocumentMonthCount(period, 1, 1)], (await months.Content.ReadFromJsonAsync<DocumentMonthCount[]>(Web))!);
            Assert.StartsWith("<?xml", Encoding.UTF8.GetString(await client.GetByteArrayAsync($"{root}/ksef/invoices/{sale.Id}/xml")));

            // ADR-064: wizualizacja PDF — oryginał, numer KSeF i KOD I środowiska ustawionego w firmie (tu Test).
            using (var visual = await client.GetAsync($"{root}/ksef/invoices/{sale.Id}/pdf"))
            {
                Assert.Equal(("application/pdf", $"{K1}.pdf"), (visual.Content.Headers.ContentType!.MediaType, visual.Content.Headers.ContentDisposition!.FileName));
                Assert.Equal("%PDF-fikcyjny"u8.ToArray(), await visual.Content.ReadAsByteArrayAsync());
            }
            var rendered = pdf.Requests.Single();
            Assert.Equal((K1, $"https://qr-test.ksef.mf.gov.pl/invoice/{KsefTests.CompanyNip}/05-01-2099/{KsefVerificationLink.Hash(rendered.Xml)}"),
                (rendered.KsefNumber, rendered.VerificationUrl));
            Assert.Equal(await db.KsefInvoices.Where(x => x.Id == sale.Id).Select(x => x.Content).SingleAsync(), rendered.Xml);
            pdf.Next = KsefPdfResult.Missing;
            Assert.Equal(HttpStatusCode.ServiceUnavailable, (await client.GetAsync($"{root}/ksef/invoices/{sale.Id}/pdf")).StatusCode);
            pdf.Next = KsefPdfResult.Failed("Unknown XML Version");
            using (var failed = await client.GetAsync($"{root}/ksef/invoices/{sale.Id}/pdf"))
                Assert.Equal((HttpStatusCode.UnprocessableEntity, true), (failed.StatusCode, (await failed.Content.ReadAsStringAsync()).Contains("ksef_pdf_failed")));
            Assert.Equal(HttpStatusCode.NotFound, (await client.GetAsync($"{root}/ksef/invoices/999999/pdf")).StatusCode);

            var request = new KsefDocumentsRequest([sale.Id, cost.Id, manual.Id]);
            using var previewResponse = await client.PostAsJsonAsync(root + "/ksef/documents/preview", request);
            var preview = (await previewResponse.Content.ReadFromJsonAsync<KsefDocumentsPreview>(Web))!;
            Assert.Equal(("New", "Replace", "Edited"), (preview.Rows.Single(x => x.InvoiceId == sale.Id).Action,
                preview.Rows.Single(x => x.InvoiceId == cost.Id).Action, preview.Rows.Single(x => x.InvoiceId == manual.Id).Action));
            Assert.Equal((1, 2), (preview.NewContractors, preview.Addresses)); // nabywca nowy; adres nabywcy i dostawcy

            // Po podglądzie inny operator ujął dokument z pozycjami w ewidencji: bez zgody ta faktura zostaje bez zmian (ADR-092 §11.30).
            var typedLine = new DocumentLine { DocumentId = fromFxl.Id, LineNumber = 1, Name = "Pozycja z FakturaXL", NetAmount = 5m };
            db.DocumentLines.Add(typedLine);
            var registered = new VatRegisterEntry
            {
                DocumentId = fromFxl.Id,
                Register = VatRegisterKind.Purchase,
                VatRegisterId = VatRegister.PurchaseId,
                Period = 209912
            };
            db.VatRegisterEntries.Add(registered);
            await db.SaveChangesAsync();
            using (var blocked = await client.PostAsJsonAsync(root + "/ksef/documents", new KsefDocumentsRequest([cost.Id])))
            {
                var skipped = (await blocked.Content.ReadFromJsonAsync<KsefDocumentsResult>(Web))!;
                Assert.Equal((0, 0, "Present"), (skipped.Created, skipped.Replaced, skipped.Rows.Single().Action));
                Assert.Equal("jest w rejestrze VAT (12.2099)", skipped.Rows.Single().Question!.Text);
                Assert.Equal("Pozycja z FakturaXL", await db.DocumentLines.Where(x => x.DocumentId == fromFxl.Id).Select(x => x.Name).SingleAsync());
                Assert.True(await db.VatRegisterEntries.AnyAsync(x => x.Id == registered.Id));
            }
            db.VatRegisterEntries.Remove(registered); db.DocumentLines.Remove(typedLine);
            await db.SaveChangesAsync();

            using var addResponse = await client.PostAsJsonAsync(root + "/ksef/documents", request);
            Assert.Equal(HttpStatusCode.OK, addResponse.StatusCode);
            var result = (await addResponse.Content.ReadFromJsonAsync<KsefDocumentsResult>(Web))!;
            Assert.Equal((1, 1), (result.Created, result.Replaced));

            var symbols = kinds.ToDictionary(x => x.Value, x => x.Key);
            var saleDoc = await db.Documents.AsNoTracking().SingleAsync(x => x.KsefNumber == K1);
            Assert.Equal(("FS", "FV 1/2099", 123m, (DateOnly?)null), (symbols[saleDoc.DocumentKindId], saleDoc.Number, saleDoc.TotalAmount!.Value, saleDoc.ReceivedDate));
            Assert.Equal(saleDoc.Id, (await db.KsefInvoices.AsNoTracking().SingleAsync(x => x.Id == sale.Id)).DocumentId);
            var line = await db.DocumentLines.AsNoTracking().SingleAsync(x => x.DocumentId == saleDoc.Id);
            Assert.Equal(("Usługa testowa", 2m, 100m), (line.Name, line.Quantity!.Value, line.NetAmount!.Value));
            Assert.Equal("23", await db.VatRates.Where(x => x.Id == line.VatRateId).Select(x => x.Code).SingleAsync());
            Assert.NotNull(line.GtuCodeId);
            var summary = await db.DocumentVatSummaries.AsNoTracking().SingleAsync(x => x.DocumentId == saleDoc.Id);
            Assert.Equal((100m, 23m, "KR"), (summary.NetAmount!.Value, summary.VatAmount!.Value,
                await db.VatCategories.Where(x => x.Id == summary.VatCategoryId).Select(x => x.Code).SingleAsync()));
            Assert.Equal("TRANSFER", (await db.DocumentPayments.AsNoTracking().SingleAsync(x => x.DocumentId == saleDoc.Id)).PaymentMethodCode);
            var buyer = await db.Contractors.AsNoTracking().SingleAsync(x => x.TaxId == BuyerNip && x.CountryCode == "PL");
            Assert.Equal(new[] { (1, Contractor.OwnCompanyId), (2, buyer.Id) },
                (await db.DocumentParties.AsNoTracking().Where(x => x.DocumentId == saleDoc.Id).OrderBy(x => x.PartyRoleId).ToListAsync()).Select(x => (x.PartyRoleId, x.ContractorId)));
            Assert.True(await db.DocumentDescriptions.AnyAsync(x => x.DocumentId == saleDoc.Id && x.Key == "Zamówienie" && x.Value == "ZAM/7"));
            // ADR-066 §8: rachunek z faktury — sprzedaż: rachunek firmy (kontrahent 0), koszt: rachunek dostawcy; w kartotece i dokumencie.
            async Task<(int, string)> DocumentAccount(int documentId) => await db.DocumentBankAccounts.AsNoTracking().Where(x => x.DocumentId == documentId)
                .Join(db.ContractorBankAccounts, x => x.ContractorBankAccountId, x => x.Id, (_, a) => ValueTuple.Create(a.ContractorId, a.AccountNumber)).SingleAsync();
            Assert.Equal((Contractor.OwnCompanyId, "73111111111111111111111111"), await DocumentAccount(saleDoc.Id));

            // Koszt z FakturaXL zastąpiony treścią z KSeF (korekta, data otrzymania w czasie polskim).
            var costDoc = await db.Documents.AsNoTracking().SingleAsync(x => x.Id == fromFxl.Id);
            Assert.Equal(("FKZ", new DateOnly(2099, 2, 1), (string?)null), (symbols[costDoc.DocumentKindId], costDoc.ReceivedDate!.Value, costDoc.Notes));
            var relation = await db.DocumentRelations.AsNoTracking().SingleAsync(x => x.DocumentId == costDoc.Id);
            Assert.Equal((K3, edited.Id, "Rabat"), (relation.RelatedKsefNumber, relation.RelatedDocumentId!.Value, relation.CorrectionReason));
            Assert.True(await db.DocumentChanges.AnyAsync(x => x.RecordId == costDoc.Id && x.CorrelationId.StartsWith("ksef-") && x.BeforeJson != null));
            var costAccount = await DocumentAccount(costDoc.Id);
            Assert.Equal(("73111111111111111111111111", costDoc.AuthorContractorId!.Value), (costAccount.Item2, costAccount.Item1));

            // Dokument poprawiony ręcznie zostaje, ale faktura o tym samym numerze KSeF jest z nim powiązana (§11).
            Assert.Equal("poprawka ręczna", (await db.Documents.AsNoTracking().SingleAsync(x => x.Id == edited.Id)).Notes);
            Assert.Equal(edited.Id, (await db.KsefInvoices.AsNoTracking().SingleAsync(x => x.Id == manual.Id)).DocumentId);

            // ADR-065: wizualizacja dokumentu. Powiązany ze skrzynką — oryginał z KSeF (numer i KOD I).
            pdf.Next = new("%PDF-fikcyjny"u8.ToArray()); pdf.Requests.Clear();
            var check = (await client.GetFromJsonAsync<DocumentPdfCheck>($"{root}/documents/{saleDoc.Id}/pdf-check", Web))!;
            Assert.Equal((true, DocumentPdfSources.Ksef, K1), (check.Available, check.Source, check.KsefNumber));
            using (var original = await client.GetAsync($"{root}/documents/{saleDoc.Id}/pdf"))
            {
                Assert.Equal((HttpStatusCode.OK, DocumentPdfSources.Ksef), (original.StatusCode, original.Headers.GetValues(DocumentPdfSources.Header).Single()));
                Assert.Equal(await db.KsefInvoices.Where(x => x.Id == sale.Id).Select(x => x.Content).SingleAsync(), pdf.Requests.Single().Xml);
                Assert.Equal((K1, (string?)null), (pdf.Requests.Single().KsefNumber, pdf.Requests.Single().Watermark)); // oryginał bez znaku wodnego
            }
            // Dokument poprawiony ręcznie (bez powiązania) z numerem KSeF faktury ze skrzynki — także oryginał z KSeF.
            check = (await client.GetFromJsonAsync<DocumentPdfCheck>($"{root}/documents/{edited.Id}/pdf-check", Web))!;
            Assert.Equal((true, DocumentPdfSources.Ksef), (check.Available, check.Source));
            // Bez oryginału i bez danych FA(3) — lista braków zamiast PDF; generatora nie uruchamiamy.
            using var emptyResponse = await client.PostAsJsonAsync($"{root}/documents",
                new DocumentWriteRequest(new DocumentData(new DocumentHeaderData(kinds["FS"])), OperationId: Guid.NewGuid()));
            var emptyId = (await emptyResponse.Content.ReadFromJsonAsync<DocumentResponse>(Web))!.Id;
            pdf.Requests.Clear();
            check = (await client.GetFromJsonAsync<DocumentPdfCheck>($"{root}/documents/{emptyId}/pdf-check", Web))!;
            Assert.Equal((false, DocumentPdfSources.Document), (check.Available, check.Source));
            Assert.Contains("Brak daty wystawienia (P_1).", check.Problems);
            using (var incomplete = await client.GetAsync($"{root}/documents/{emptyId}/pdf"))
                Assert.Equal((HttpStatusCode.UnprocessableEntity, true), (incomplete.StatusCode, (await incomplete.Content.ReadAsStringAsync()).Contains("document_pdf_incomplete")));
            Assert.Empty(pdf.Requests);
            // Dokument wpisany ręcznie z kompletem danych — plik FA(3) z tabel (zgodny z XSD), bez numeru KSeF i kodu QR.
            own = await db.Contractors.SingleAsync(x => x.Id == Contractor.OwnCompanyId);
            if (own.TaxId is null) { own.SetIdentifiers(KsefTests.CompanyNip, own.VatEuId, own.KsefIdWew); await db.SaveChangesAsync(); }
            if (!await db.ContractorAddresses.AnyAsync(x => x.ContractorId == Contractor.OwnCompanyId && x.AddressTypeId == 1))
            {
                db.ContractorAddresses.Add(new ContractorAddress(Contractor.OwnCompanyId, 1) { Street = "Fikcyjna", BuildingNo = "1", PostalCode = "00-001", City = "Warszawa", CountryCode = "PL" });
                await db.SaveChangesAsync();
            }
            var kr = await db.VatCategories.Where(x => x.Code == "KR").Select(x => x.Id).SingleAsync();
            var rate23 = await db.VatRates.Where(x => x.Code == "23").Select(x => x.Id).SingleAsync();
            var roleIds = await db.DocumentPartyRoles.ToDictionaryAsync(x => x.Code, x => x.Id);
            var typed = new DocumentData(new DocumentHeaderData(kinds["FS"], CurrencyCode: "PLN", AuthorContractorId: Contractor.OwnCompanyId,
                    IssueDate: new DateOnly(2026, 12, 1), Number: "FV TABELE/1", SaleDate: new DateOnly(2026, 11, 30), TotalAmount: 123m),
                Lines: [new(1, Name: "Usługa fikcyjna", Quantity: 1m, UnitPriceNet: 100m, VatCategoryId: kr, VatRateId: rate23, NetAmount: 100m, VatAmount: 23m)],
                VatSummaries: [new(kr, rate23, 100m, 23m)],
                Parties: [new(roleIds["Seller"], Contractor.OwnCompanyId), new(roleIds["Buyer"], buyer.Id)],
                Payments: [new(DocumentPaymentKind.Due, new DateOnly(2026, 12, 15), 123m, "TRANSFER")]);
            using var typedResponse = await client.PostAsJsonAsync($"{root}/documents", new DocumentWriteRequest(typed, OperationId: Guid.NewGuid()));
            Assert.Equal(HttpStatusCode.Created, typedResponse.StatusCode);
            var typedId = (await typedResponse.Content.ReadFromJsonAsync<DocumentResponse>(Web))!.Id;
            // ADR-066 §7: przelew bez wybranego rachunku — plik podaje domyślny rachunek sprzedawcy z kartoteki (dokument bez rachunku).
            var ownDefaults = await db.ContractorBankAccounts.AsNoTracking()
                .Where(x => x.ContractorId == Contractor.OwnCompanyId && x.IsActive && x.IsDefault).ToListAsync();
            var expectedAccount = BankAccountDefaults.Choose(ownDefaults, x => x.IsActive && x.IsDefault, x => x.CurrencyCode, "PLN");
            if (expectedAccount is null)
            {
                expectedAccount = new ContractorBankAccount(Contractor.OwnCompanyId, "61 1090 1014 0000 0712 1981 2874", "PLN") { IsDefault = true };
                db.ContractorBankAccounts.Add(expectedAccount); await db.SaveChangesAsync();
            }
            Assert.Empty(await db.DocumentBankAccounts.Where(x => x.DocumentId == typedId).ToListAsync());
            check = (await client.GetFromJsonAsync<DocumentPdfCheck>($"{root}/documents/{typedId}/pdf-check", Web))!;
            Assert.True(check.Available, string.Join("; ", check.Problems));
            using (var fromTables = await client.GetAsync($"{root}/documents/{typedId}/pdf"))
            {
                Assert.Equal((HttpStatusCode.OK, DocumentPdfSources.Document), (fromTables.StatusCode, fromTables.Headers.GetValues(DocumentPdfSources.Header).Single()));
                var built = pdf.Requests.Single();
                Assert.Equal(((string?)null, (string?)null, DocumentPdfWatermarks.Draft), (built.KsefNumber, built.VerificationUrl, built.Watermark));
                var fa = KsefFa.Parse(built.Xml);
                Assert.Equal(("FV TABELE/1", KsefTests.CompanyNip, BuyerNip, 123m), (fa.Number, fa.Seller.TaxId, fa.Buyer.TaxId, fa.Total));
                Assert.Empty(KsefFaSchema.Validate(System.Xml.Linq.XDocument.Parse(Encoding.UTF8.GetString(built.Xml))));
                var xml = Encoding.UTF8.GetString(built.Xml);
                Assert.Contains($"<NrRB>{string.Concat(expectedAccount.AccountNumber.Where(c => !char.IsWhiteSpace(c) && c != '-'))}</NrRB>", xml);
            }
            Assert.Empty(await db.DocumentBankAccounts.Where(x => x.DocumentId == typedId).ToListAsync()); // dokument bez zmian
            // Numer KSeF w nagłówku (np. z FakturaXL) bez oryginału w skrzynce — numer w wizualizacji, bez kodu QR.
            const string headerKsef = "1111111111-20261201-0123456789AB-01";
            var typedRow = await db.Documents.SingleAsync(x => x.Id == typedId);
            typedRow.KsefNumber = headerKsef; await db.SaveChangesAsync();
            check = (await client.GetFromJsonAsync<DocumentPdfCheck>($"{root}/documents/{typedId}/pdf-check", Web))!;
            Assert.Equal((true, DocumentPdfSources.Document, headerKsef), (check.Available, check.Source, check.KsefNumber));
            pdf.Requests.Clear();
            using (var numbered = await client.GetAsync($"{root}/documents/{typedId}/pdf"))
            {
                Assert.Equal((HttpStatusCode.OK, DocumentPdfSources.Document), (numbered.StatusCode, numbered.Headers.GetValues(DocumentPdfSources.Header).Single()));
                Assert.Equal((headerKsef, (string?)null, DocumentPdfWatermarks.NotOriginal),
                    (pdf.Requests.Single().KsefNumber, pdf.Requests.Single().VerificationUrl, pdf.Requests.Single().Watermark));
            }
            typedRow.KsefNumber = null; await db.SaveChangesAsync();

            // ADR-092 §11.30: sprzedaż pobrana z KSeF da się usunąć, ale po pytaniu, które mówi o numerze KSeF.
            var saleResponse = (await client.GetFromJsonAsync<DocumentResponse>($"{root}/documents/{saleDoc.Id}", Web))!;
            using (var deleted = await client.DeleteAsync($"{root}/documents/{saleDoc.Id}?rowVersion={Uri.EscapeDataString(saleResponse.RowVersion!)}"))
            {
                Assert.Equal(HttpStatusCode.Conflict, deleted.StatusCode);
                Assert.Contains("document_imported", await deleted.Content.ReadAsStringAsync());
            }
            Assert.Equal(saleDoc.Id, (await db.KsefInvoices.AsNoTracking().SingleAsync(x => x.Id == sale.Id)).DocumentId);

            // Usunięcie tokenu wyłącza harmonogram.
            status = (await client.GetFromJsonAsync<KsefSettingsResponse>(root + "/integrations/ksef", Web))!;
            using var removed = await client.SendAsync(new HttpRequestMessage(HttpMethod.Delete, root + "/integrations/ksef/token")
            { Content = JsonContent.Create(new DeleteKsefTokenRequest(status.RowVersion, true)) });
            Assert.Equal(HttpStatusCode.OK, removed.StatusCode);
            var afterRemoval = (await removed.Content.ReadFromJsonAsync<KsefSettingsResponse>(Web))!;
            Assert.Equal((false, null), (afterRemoval.TokenConfigured, afterRemoval.TokenValidTo));
            Assert.Null((await system.KsefSchedules.AsNoTracking().SingleAsync(x => x.CompanyId == A)).NextRunAtUtc);

            // §10 (decyzja właściciela 2026-12-20): błędna faktura nie zatrzymuje reszty i nie ginie — trafia do dokumentów z opisem.
            KsefInvoice Faulty(int n, byte[]? content, string invoice) => Inbox($"4444444444-20990108-0123456789AB-1{n}", KsefRoles.Seller, content!, invoice,
                new(2099, 1, 8), new(2099, 1, 8, 9, 0, 0, TimeSpan.Zero));
            byte[] Sale(string invoice, string footer = "") => Fa(KsefTests.CompanyNip, "Firma fikcyjna", BuyerNip, "Nabywca fikcyjny", invoice, "2099-01-08", footer: footer);
            var unclear = Faulty(1, Sale("FV 11/2099", "<P_13_2>10.00</P_13_2><P_14_2>0.80</P_14_2>"), "FV 11/2099"); // 8% czy 7%
            var margin = Faulty(2, Sale("FV 12/2099", "<P_13_11>50.00</P_13_11>"), "FV 12/2099");                      // marża bez procedury
            var broken = Faulty(3, "<Faktura"u8.ToArray(), "FV 13/2099");                                              // nieczytelny plik
            (broken.BuyerIdType, broken.BuyerId, broken.BuyerName, broken.NetAmount, broken.VatAmount) = ("Nip", BuyerNip, "Nabywca fikcyjny", 100m, 23m);
            var duplicate = Faulty(4, Sale("FV 3/2099"), "FV 3/2099");                                                 // numer już w dokumentach
            var good = Faulty(5, Sale("FV 15/2099"), "FV 15/2099");
            db.KsefInvoices.AddRange(unclear, margin, broken, duplicate, good); await db.SaveChangesAsync();
            var mixed = new KsefDocumentsRequest([unclear.Id, margin.Id, broken.Id, duplicate.Id, good.Id]);
            using (var response = await client.PostAsJsonAsync(root + "/ksef/documents/preview", mixed))
            {
                var rows = (await response.Content.ReadFromJsonAsync<KsefDocumentsPreview>(Web))!.Rows;
                Assert.All(rows, x => Assert.Equal(("New", (string?)null), (x.Action, x.Problem)));
                Assert.Equal([good.Id], rows.Where(x => x.Attention is null).Select(x => x.InvoiceId));
            }
            using (var response = await client.PostAsJsonAsync(root + "/ksef/documents", mixed))
            {
                var mixedResult = (await response.Content.ReadFromJsonAsync<KsefDocumentsResult>(Web))!;
                Assert.Equal((5, 0, 4), (mixedResult.Created, mixedResult.Replaced, mixedResult.Rows.Count(x => x.Attention != null)));
            }
            db.ChangeTracker.Clear();
            async Task<(Document Document, DocumentVatSummary[] Summaries)> Added(KsefInvoice invoice)
            {
                var document = await db.Documents.AsNoTracking().SingleAsync(x => x.KsefNumber == invoice.KsefNumber);
                Assert.Equal(document.Id, await db.KsefInvoices.Where(x => x.Id == invoice.Id).Select(x => x.DocumentId).SingleAsync());
                return (document, await db.DocumentVatSummaries.AsNoTracking().Where(x => x.DocumentId == document.Id).OrderBy(x => x.Id).ToArrayAsync());
            }
            // Kwoty jak na fakturze, stawka pusta — program jej nie zgaduje.
            var added = await Added(unclear);
            Assert.Contains("10,00 i VAT 0,80 nie można przypisać do jednej stawki (8% lub 7%)", added.Document.Attention!.Replace('\u00a0', ' '));
            var open = Assert.Single(added.Summaries, x => x.VatRateId == null);
            Assert.Equal((10m, 0.80m), (open.NetAmount!.Value, open.VatAmount!.Value));
            Assert.Equal(2, added.Summaries.Length);
            added = await Added(margin);
            Assert.Contains("50,00", added.Document.Attention); Assert.Single(added.Summaries);
            // Nieczytelny plik: dane z listy KSeF, kontrahent z NIP, bez pozycji i stopki.
            added = await Added(broken);
            Assert.Contains("Nie można odczytać pliku faktury", added.Document.Attention);
            Assert.Equal(("FV 13/2099", 123m, 0), (added.Document.Number, added.Document.TotalAmount!.Value, added.Summaries.Length));
            Assert.True(await db.DocumentParties.AnyAsync(x => x.DocumentId == added.Document.Id && x.ContractorId == buyer.Id));
            Assert.Contains("duplikat", (await Added(duplicate)).Document.Attention);
            Assert.Null((await Added(good)).Document.Attention);

            // Dokument bez stopki jest na liście do ujęcia w ewidencji VAT; lista dokumentów filtruje po oznaczeniu.
            using (var response = await client.PostAsJsonAsync(root + "/vat-register/pending", new VatPendingRequest(VatRegisterKind.Sale, 209901, 209901)))
                Assert.Contains((await response.Content.ReadFromJsonAsync<VatPendingDocument[]>(Web))!, x => x.DocumentId == added.Document.Id);
            using (var response = await client.PostAsJsonAsync(root + "/documents/search", new DocumentSearchRequest(Period: new(TablePeriods.Issue, 209901, 209901),
                Filters: [new("Attention", [added.Document.Attention!])])))
                Assert.Equal(added.Document.Id, Assert.Single((await response.Content.ReadFromJsonAsync<DocumentListItem[]>(Web))!).Id);

            // Użytkownik poprawia dokument i usuwa oznaczenie — zapis z historią; ponowne dodanie faktury nie cofa poprawki.
            current = (await client.GetFromJsonAsync<DocumentResponse>($"{root}/documents/{added.Document.Id}", Web))!;
            using (var put = await client.PutAsJsonAsync($"{root}/documents/{current.Id}",
                new DocumentWriteRequest(current.Data with { Header = current.Data.Header with { Attention = null } }, current.RowVersion)))
                Assert.Equal(HttpStatusCode.OK, put.StatusCode);
            using (var response = await client.PostAsJsonAsync(root + "/ksef/documents", new KsefDocumentsRequest([broken.Id])))
            {
                var kept = (await response.Content.ReadFromJsonAsync<KsefDocumentsResult>(Web))!;
                Assert.Equal((0, "Edited", "zmieniony w VATowcu"), (kept.Replaced, kept.Rows.Single().Action, kept.Rows.Single().Question!.Text));
                Assert.Null(await db.Documents.Where(x => x.Id == current.Id).Select(x => x.Attention).SingleAsync());
                // Po zgodzie wraca treść z KSeF, razem z opisem do sprawdzenia.
                using var agreed = await client.PostAsJsonAsync(root + "/ksef/documents", new KsefDocumentsRequest([broken.Id], [kept.Rows.Single().Question!.Agreement]));
                Assert.Equal((1, "Replace"), await agreed.Content.ReadFromJsonAsync<KsefDocumentsResult>(Web) is { } done ? (done.Replaced, done.Rows.Single().Action) : default);
                Assert.NotNull(await db.Documents.Where(x => x.Id == current.Id).Select(x => x.Attention).SingleAsync());
            }

            await Links(client, root, db, kinds["FS"], Faulty, Sale);

            // Firma bez prawa odczytu (ViewProfile) nie jest na liście firm użytkownika.
            async Task<bool> Listed() => (await client.GetFromJsonAsync<CompanyResponse[]>("/api/v1/companies", Web))!.Any(x => x.CompanyId == A);
            Assert.True(await Listed());
            await system.CompanyAccesses.Where(x => x.UserId == owner.Id && x.CompanyId == A).ExecuteUpdateAsync(u => u.SetProperty(x => x.Permissions, CompanyPermission.ViewDocuments));
            Assert.False(await Listed());
        }
        finally { if (Directory.Exists(keys)) Directory.Delete(keys, true); }
    }

    // ADR-055 §11: dokumenty, które są już w ewidencji VAT, dostają numer KSeF i powiązanie bez zmiany treści; niezgodne czekają na użytkownika.
    private static async Task Links(HttpClient client, string root, CompanyDbContext db, int sale, Func<int, byte[]?, string, KsefInvoice> inbox, Func<string, string, byte[]> file)
    {
        async Task<KsefPending> Pending() => (await client.GetFromJsonAsync<KsefPending>(root + "/ksef/pending", Web))!;
        async Task<KsefLinkResult> Post(string path, object body)
        {
            using var response = await client.PostAsJsonAsync(root + "/ksef/documents/links" + path, body);
            Assert.Equal(HttpStatusCode.OK, response.StatusCode);
            return (await response.Content.ReadFromJsonAsync<KsefLinkResult>(Web))!;
        }
        async Task<int?> Linked(KsefInvoice x) => await db.KsefInvoices.AsNoTracking().Where(i => i.Id == x.Id).Select(i => i.DocumentId).SingleAsync();
        var start = await Pending();
        Assert.Equal(0, start.Known);
        Document Existing(string number, decimal total) => new() { DocumentKindId = sale, AuthorContractorId = Contractor.OwnCompanyId, Number = number, IssueDate = new(2099, 1, 8), TotalAmount = total };
        var (same, other, exact) = (Existing("FV 21/2099", 123m), Existing("FV 22/2099", 124m), Existing("FV 23/2099", 999m));
        exact.KsefNumber = "4444444444-20990108-0123456789AB-19";
        db.Documents.AddRange(same, other, exact); await db.SaveChangesAsync();
        db.VatRegisterEntries.Add(new() { DocumentId = same.Id, Register = VatRegisterKind.Sale, VatRegisterId = VatRegister.SaleId, Period = 209901, SaleDate = new(2099, 1, 8) });
        var (missing, different, numbered, absent) = (inbox(6, file("FV 21/2099", ""), "FV 21/2099"), inbox(7, file("FV 22/2099", ""), "FV 22/2099"),
            inbox(9, file("FV 23/2099", ""), "FV 23/2099"), inbox(8, file("FV 24/2099", ""), "FV 24/2099"));
        db.KsefInvoices.AddRange(missing, different, numbered, absent); await db.SaveChangesAsync();
        Assert.Equal(new KsefPending(start.Missing + 4, 3), await Pending());

        // Podgląd niczego nie zapisuje; różnica kwoty jest opisana, a nie zgadywana.
        var rows = (await Post("/preview", new { })).Rows;
        Assert.Equal((true, null), (rows.Single(x => x.InvoiceId == missing.Id).AddsNumber, rows.Single(x => x.InvoiceId == missing.Id).Problem));
        Assert.Equal((false, null), (rows.Single(x => x.InvoiceId == numbered.Id).AddsNumber, rows.Single(x => x.InvoiceId == numbered.Id).Problem));
        Assert.Contains("kwota brutto", rows.Single(x => x.InvoiceId == different.Id).Problem);
        Assert.Equal((3, (int?)null), (rows.Length, await Linked(missing)));

        // „Dodaj do dokumentów” nie zastępuje bez zgody treści dokumentu, który nie pochodzi z importu.
        using (var refused = await client.PostAsJsonAsync(root + "/ksef/documents", new KsefDocumentsRequest([missing.Id])))
            Assert.NotNull((await refused.Content.ReadFromJsonAsync<KsefDocumentsResult>(Web))!.Rows.Single().Question);
        // Każdy zapis z KSeF wiąże też faktury o numerze, który dokument już ma.
        Assert.Equal(exact.Id, await Linked(numbered));

        var saved = await Post("", new KsefLinkRequest([new(missing.Id, same.Id), new(different.Id, other.Id)]));
        Assert.Equal((1, other.Id), (saved.Linked, Assert.Single(saved.Rows).DocumentId));
        var after = await db.Documents.AsNoTracking().SingleAsync(x => x.Id == same.Id);
        Assert.Equal((missing.KsefNumber, missing.AcquisitionAtUtc, 123m), (after.KsefNumber, after.KsefAssignedAt, after.TotalAmount!.Value));
        Assert.Equal((same.Id, (int?)null), (await Linked(missing), await Linked(different)));
        Assert.True(await db.VatRegisterEntries.AnyAsync(x => x.DocumentId == same.Id && x.Period == 209901));
        Assert.True(await db.DocumentChanges.AnyAsync(x => x.RecordType == "Document" && x.RecordId == same.Id && x.AfterJson!.Contains(missing.KsefNumber)));
        Assert.Equal(new KsefPending(start.Missing + 2, 1), await Pending());

        // Numer wpisany ręcznie w formularzu wiąże fakturę; usunięcie numeru pyta i dopiero po zgodzie rozwiązuje powiązanie.
        async Task<HttpResponseMessage> Number(string? ksef, string? agreement = null)
        {
            var document = (await client.GetFromJsonAsync<DocumentResponse>($"{root}/documents/{other.Id}", Web))!;
            return await client.PutAsJsonAsync($"{root}/documents/{other.Id}",
                new DocumentWriteRequest(document.Data with { Header = document.Data.Header with { KsefNumber = ksef } }, document.RowVersion) { Agreement = agreement });
        }
        using (var typed = await Number(different.KsefNumber)) Assert.Equal(HttpStatusCode.OK, typed.StatusCode);
        Assert.Equal(other.Id, await Linked(different));
        using var asked = await Number(null);
        Assert.Equal(HttpStatusCode.Conflict, asked.StatusCode);
        var confirmation = JsonDocument.Parse(await asked.Content.ReadAsStringAsync()).RootElement.GetProperty("confirmation").Deserialize<DocumentConfirmation>(Web)!;
        Assert.Equal("ksef_link", Assert.Single(confirmation.Questions).Code);
        Assert.Equal(other.Id, await Linked(different));
        using (var agreed = await Number(null, confirmation.Token)) Assert.Equal(HttpStatusCode.OK, agreed.StatusCode);
        Assert.Null(await Linked(different));

        // Przegląd 98c977d, R21: dokument wpisany bez wystawcy rozpoznaje sprzedawca; wystawcę potwierdza zgoda na powiązanie, a przy
        // samofakturowaniu zostaje pusty. „Dodaj do dokumentów” nie zakłada drugiego dokumentu, chyba że różni się data albo kwota.
        Document Unsigned(string number, decimal total) { var x = Existing(number, total); x.AuthorContractorId = null; return x; }
        var (typedIn, selfIssued, unlike) = (Unsigned("FV 31/2099", 123m), Unsigned("FV 32/2099", 123m), Unsigned("FV 33/2099", 500m));
        db.Documents.AddRange(typedIn, selfIssued, unlike); await db.SaveChangesAsync();
        db.DocumentParties.Add(new() { DocumentId = typedIn.Id, PartyRoleId = 1, ContractorId = Contractor.OwnCompanyId });
        var (ordinary, self, mismatch) = (Fresh(31), Fresh(32), Fresh(33));
        KsefInvoice Fresh(int n)
        {
            var x = inbox(6, file($"FV {n}/2099", ""), $"FV {n}/2099");
            (x.KsefNumber, x.IsSelfInvoicing) = ($"4444444444-20990108-0123456789AB-{n}", n == 32);
            return x;
        }
        db.KsefInvoices.AddRange(ordinary, self, mismatch); await db.SaveChangesAsync();
        using (var add = await client.PostAsJsonAsync(root + "/ksef/documents", new KsefDocumentsRequest([ordinary.Id, mismatch.Id])))
        {
            var result = (await add.Content.ReadFromJsonAsync<KsefDocumentsResult>(Web))!;
            Assert.Contains("bez wystawcy", result.Rows.Single(x => x.InvoiceId == ordinary.Id).Problem);
            Assert.Contains("kwota 500,00", result.Rows.Single(x => x.InvoiceId == mismatch.Id).Attention!.Replace('\u00a0', ' '));
        }
        Assert.Equal((1, 2), (await db.Documents.CountAsync(x => x.Number == "FV 31/2099"), await db.Documents.CountAsync(x => x.Number == "FV 33/2099")));
        rows = [.. (await Post("/preview", new { })).Rows.Where(x => x.DocumentId == typedIn.Id || x.DocumentId == selfIssued.Id)];
        Assert.Equal([(typedIn.Id, true, true, null), (selfIssued.Id, true, false, (string?)null)], rows.OrderBy(x => x.DocumentId).Select(x => (x.DocumentId, x.MissingAuthor, x.AddsAuthor, x.Problem)));
        Assert.Equal(2, (await Post("", new KsefLinkRequest([new(ordinary.Id, typedIn.Id), new(self.Id, selfIssued.Id)]))).Linked);
        var authors = await db.Documents.AsNoTracking().Where(x => x.Id == typedIn.Id || x.Id == selfIssued.Id).OrderBy(x => x.Id).Select(x => new { x.AuthorContractorId, x.KsefNumber }).ToListAsync();
        Assert.Equal([(Contractor.OwnCompanyId, ordinary.KsefNumber), ((int?)null, self.KsefNumber)], authors.Select(x => (x.AuthorContractorId, x.KsefNumber!)));
    }

    private sealed class FakePdf : IKsefPdfRenderer
    {
        public List<KsefPdfRequest> Requests { get; } = [];
        public KsefPdfResult Next { get; set; } = new("%PDF-fikcyjny"u8.ToArray());
        public Task<KsefPdfResult> Render(KsefPdfRequest request, CancellationToken ct) { Requests.Add(request); return Task.FromResult(Next); }
    }
}
