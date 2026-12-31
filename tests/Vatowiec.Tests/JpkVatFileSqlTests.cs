using System.Net;
using System.Net.Http.Json;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Vatowiec.Core.Application;
using Vatowiec.Core.Domain;
using Vatowiec.Core.Infrastructure;
using Vatowiec.Core.Infrastructure.Operations;
using Vatowiec.Core.Infrastructure.Persistence;
using Vatowiec.Core.Infrastructure.Persistence.Files;
using Vatowiec.SharedContracts;
using static Vatowiec.Tests.CompanyProvisioningSqlTests;

namespace Vatowiec.Tests;

// ADR-075: generator JPK_V7M na fikcyjnej firmie (własna baza firmy i baza plików 2026 na localhost\SQLEXPRESS, usuwane
// po teście): podgląd, pouczenia, wytworzenie z Lp. wierszy, ponowienie, zastąpienie niewysłanego pliku, utrwalenie
// numeru KSeF przy statusie „Przyjęty” i korekta z odsyłaczem. Zmiany w Vatowiec_System są wycofywane.
[Collection("LocalSql")]
[Trait("Category", "SqlIntegration")]
public sealed class JpkVatFileSqlTests
{
    private const string KsefNumber = "1234563218-20260310-ABCDEF123456-01";

    [ProvisioningSqlFact]
    public async Task Generate_ReplaceUnsent_PersistKsefOnAcceptance_AndCorrect()
    {
        await using var tx = await PreservedSystemTransaction.Open(); using var app = App(tx);
        using var scope = app.Services.CreateScope();
        var password = "Fixture!1a-" + Guid.NewGuid().ToString("N");
        var admin = await Account(scope.ServiceProvider, true, password);
        var clock = new MutableClock(DateTimeOffset.UtcNow);
        CompanyOperation provision;
        await using (var db = tx.Context())
            (provision, _) = await new CompanyOperationRequests(db, clock).RequestProvision(new(admin.Id, admin.UserName!),
                Guid.NewGuid(), "Firma fikcyjna JPK " + Guid.NewGuid().ToString("N")[..8], "LocalWindows", Server, default);
        var fileStore = CompanyDatabaseNames.FileStore(provision.DatabaseName, 2026);
        try
        {
            await using (var db = tx.Context()) Assert.True(await Executor(db, clock, "worker").RunNext(default));
            var company = provision.DatabaseName;
            // Parametry firmy (ADR-067) i Podmiot1: fikcyjny NIP, osoba niefizyczna, kontakt „Dla JPK”.
            await Execute(company, "UPDATE core.CompanyProfile SET VatTaxOfficeCode = '1271', JpkVatForm = 1;" +
                "UPDATE core.Contractors SET TaxId = '1234563218', LegalFormId = NULL WHERE Id = 0;" +
                "INSERT INTO core.ContractorContacts (ContractorId, Name, PositionId, Email) VALUES (0, N'Biuro', 2, N'biuro@example.com');");
            using var client = Client(app);
            await GusConfigurationSqlTests.Login(client, admin.UserName!, password);
            var root = $"/api/v1/companies/{provision.CompanyId:D}";

            var kr = await Scalar(company, "SELECT Id FROM ref.VatCategories WHERE Code = 'KR'");
            var rate = await Scalar(company, "SELECT Id FROM ref.VatRates WHERE Code = '23'");
            var fs = await Scalar(company, "SELECT Id FROM doc.DocumentKinds WHERE Symbol = 'FS'");
            var line = new DocumentLineData(LineNumber: 1, Name: "Usługa", VatCategoryId: kr, VatRateId: rate, NetAmount: 100, VatAmount: 23);
            var data = new DocumentData(new DocumentHeaderData(fs, KsefNumber: KsefNumber, Number: "FIX-JPK/1", IssueDate: new(2026, 10, 5),
                SaleDate: new(2026, 10, 5), AuthorContractorId: Contractor.OwnCompanyId), Lines: [line], VatSummaries: [new(kr, rate, 100, 23)]);
            using (var created = await client.PostAsJsonAsync(root + "/documents", new DocumentWriteRequest(data, OperationId: Guid.NewGuid())))
            {
                Assert.True(created.StatusCode == HttpStatusCode.Created, await created.Content.ReadAsStringAsync());
                var document = (await created.Content.ReadFromJsonAsync<DocumentResponse>())!;
                var register = root + $"/documents/{document.Id}/vat-register";
                var proposal = (await (await client.PostAsJsonAsync(register + "/proposal", new VatEntryProposalRequest())).Content.ReadFromJsonAsync<VatEntryProposal>())!;
                Assert.Equal(HttpStatusCode.Created, (await client.PostAsJsonAsync(register, new VatEntrySaveRequest(Guid.NewGuid(), proposal.DocumentRowVersion, proposal.Entries))).StatusCode);
            }
            var entryId = await Scalar(company, "SELECT Id FROM doc.VatRegisterEntries");

            // Podgląd: złożenie, wiersz sprzedaży i deklaracja z ewidencji.
            var request = new JpkVatFileRequest(202610, true, true, null, false);
            var preview = await Preview(client, root, request);
            Assert.True(preview.Errors.Length == 0, string.Join(Environment.NewLine, preview.Errors));
            Assert.Equal(("JPK_V7M", (byte)1, true, 1, 0, 23m), (preview.Form, preview.Purpose, preview.DeclarationAllowed, preview.SaleRows, preview.PurchaseRows, preview.OutputTax));
            Assert.Equal([("P_19", 100L), ("P_20", 23L), ("P_37", 100L), ("P_38", 23L), ("P_51", 23L)],
                preview.Declaration.Where(x => x.Amount != 0).Select(x => (x.Field, x.Amount)));

            // Bez pouczeń plik z deklaracją nie powstaje; potem — baza plików 2026 przez usługę Operations i ponowienie.
            var operation = Guid.NewGuid();
            using (var noInstructions = await client.PostAsJsonAsync(root + "/jpk-vat", request with { OperationId = operation }))
                Assert.Contains("jpk_vat_instructions", await noInstructions.Content.ReadAsStringAsync());
            var generate = request with { OperationId = operation, InstructionsAccepted = true, ComputerName = "KOMPUTER" };
            using (var pending = await client.PostAsJsonAsync(root + "/jpk-vat", generate))
                Assert.Contains("file_store_pending", await pending.Content.ReadAsStringAsync());
            await using (var db = tx.Context()) Assert.True(await Executor(db, clock, "worker").RunNext(default));
            // Oddzielne połączenia firmy jak dla dwóch klientów. System jest współdzieloną transakcją fixture.
            await using var central = tx.Context();
            var actor = new DeclarationActor(admin.Id, await central.InstallationIdentities.Select(x => x.Id).SingleAsync(), admin.UserName!, "test");
            async Task<(JpkVatGenerateResponse Result, bool Replay)> Generate()
            {
                await using var data = new CompanyDbContext(new DbContextOptionsBuilder<CompanyDbContext>()
                    .UseSqlServer(Local + ";Database=" + company).Options, new CompanyContext(provision.CompanyId));
                var files = new CompanyFileStorage(data, central, provision.CompanyId, clock);
                return await new JpkVatFileService(data, files, clock).Generate(generate, actor, default);
            }
            var attempts = await Task.WhenAll(Generate(), Generate());
            var first = Assert.Single(attempts, x => !x.Replay).Result;
            Assert.Equal(first.ContentBase64, Assert.Single(attempts, x => x.Replay).Result.ContentBase64);
            Assert.StartsWith("JPK_V7M_202610_zlozenie_", first.FileName);
            Assert.Equal(("JPK_V7M/2026/10/1", DeclarationStatuses.Created, false, 23m), (first.Declaration.DocumentNumber, first.Declaration.Status,
                first.Declaration.IsExternal, first.Declaration.TaxDue));
            var xml = JpkV7Compare.Load(Convert.FromBase64String(first.ContentBase64))!;
            Assert.Empty(JpkV7Schema.Validate(xml, JpkV7Forms.Monthly, 202610));
            Assert.Equal(first.Declaration.Id, (await Generated(client, root, generate, HttpStatusCode.OK)).Declaration.Id); // ponowienie
            foreach (var changed in new[] { generate with { Period = 202611 }, generate with { ReplaceUnsent = true },
                generate with { InstructionsAccepted = false }, generate with { Input = new(PreviousSurplus: 7) } })
            {
                using var collision = await client.PostAsJsonAsync(root + "/jpk-vat", changed);
                Assert.Equal(HttpStatusCode.Conflict, collision.StatusCode);
                Assert.Contains("operation_payload_mismatch", await collision.Content.ReadAsStringAsync());
            }

            // Drugi plik przed wysyłką: pytanie, potem zastąpienie niewysłanego.
            var second = generate with { OperationId = Guid.NewGuid() };
            using (var unsent = await client.PostAsJsonAsync(root + "/jpk-vat", second))
                Assert.Contains("jpk_vat_unsent_exists", await unsent.Content.ReadAsStringAsync());
            var replaced = await Generated(client, root, second with { ReplaceUnsent = true }, HttpStatusCode.Created);
            Assert.Equal([replaced.Declaration.Id], (await client.GetFromJsonAsync<DeclarationResponse[]>(root + "/declarations"))!.Select(x => x.Id));
            Assert.Equal(1, await Scalar(company, $"SELECT COUNT(*) FROM tax.DeclarationEntries WHERE DeclarationId = {replaced.Declaration.Id} AND EntryId = {entryId} AND LineNumber = 1 AND KsefMarker = '{KsefNumber}'"));
            Assert.Equal(0, await Scalar(company, $"SELECT COUNT(*) FROM tax.DeclarationEntries WHERE DeclarationId = {first.Declaration.Id}"));

            // Wysłany — oznaczenie KSeF jeszcze nieutrwalone; „Przyjęty” — utrwalone w wierszu ewidencji (ADR-069 §7.10 pkt 2).
            var route = root + $"/declarations/{replaced.Declaration.Id}/fields";
            Assert.Equal(HttpStatusCode.OK, (await client.PatchAsJsonAsync(route, new DeclarationFieldRequest("Status", "Wysłany", "Created"))).StatusCode);
            Assert.Equal(0, await Scalar(company, "SELECT COUNT(*) FROM doc.VatRegisterEntries WHERE KsefMarker IS NOT NULL"));
            Assert.Equal(HttpStatusCode.OK, (await client.PatchAsJsonAsync(route, new DeclarationFieldRequest("Status", "Przyjęty", "Sent"))).StatusCode);
            Assert.Equal(1, await Scalar(company, $"SELECT COUNT(*) FROM doc.VatRegisterEntries WHERE Id = {entryId} AND KsefMarker = '{KsefNumber}'"));

            // Korekta: bez zmian w ewidencji program nie podpowiada żadnej części; plik korekty ma odsyłacz.
            var correction = await Preview(client, root, request);
            Assert.Equal(((byte)2, replaced.Declaration.Id, false, false), (correction.Purpose, correction.CorrectsDeclarationId, correction.SuggestRecords, correction.SuggestDeclaration));
            Assert.Contains(correction.Warnings, x => x.Contains("nie różnią się", StringComparison.Ordinal));
            Assert.Equal("z pliku JPK_V7M/2026/10/1", correction.SuggestedInputSource);
            var corrected = await Generated(client, root, new JpkVatFileRequest(202610, true, false, null, false, Guid.NewGuid()), HttpStatusCode.Created);
            Assert.Equal(((byte?)2, (decimal?)null), (corrected.Declaration.Purpose, corrected.Declaration.TaxDue));
            Assert.Equal(replaced.Declaration.Id, await Scalar(company, $"SELECT CorrectsDeclarationId FROM tax.Declarations WHERE Id = {corrected.Declaration.Id}"));
            await AsksOnlyAboutDifferences(client, root, company, data);
        }
        finally
        {
            await DeclarationSqlTests.DropFileStore(fileStore, provision.CompanyId);
            await DropOwned(provision);
        }
    }

    // ADR-075 §13: I kwartał 2026 w JPK_V7K — styczeń według wzoru (2) bez oznaczeń KSeF, luty i marzec według (3), deklaracja w marcu ze wszystkich miesięcy.
    [ProvisioningSqlFact]
    public async Task Quarter_JanuaryInOldSchema_ComparedAndCorrectedInItsOwnSchema()
    {
        await using var tx = await PreservedSystemTransaction.Open(); using var app = App(tx);
        using var scope = app.Services.CreateScope();
        var password = "Fixture!1a-" + Guid.NewGuid().ToString("N");
        var admin = await Account(scope.ServiceProvider, true, password);
        var clock = new MutableClock(DateTimeOffset.UtcNow);
        CompanyOperation provision;
        await using (var db = tx.Context())
            (provision, _) = await new CompanyOperationRequests(db, clock).RequestProvision(new(admin.Id, admin.UserName!),
                Guid.NewGuid(), "Firma fikcyjna kwartal " + Guid.NewGuid().ToString("N")[..8], "LocalWindows", Server, default);
        int[] stores = [2026, DateTimeOffset.UtcNow.Year];
        try
        {
            await using (var db = tx.Context()) Assert.True(await Executor(db, clock, "worker").RunNext(default));
            var company = provision.DatabaseName;
            await Execute(company, "UPDATE core.CompanyProfile SET VatTaxOfficeCode = '1271', JpkVatForm = 2;" +
                "UPDATE core.Contractors SET TaxId = '1234563218', LegalFormId = NULL WHERE Id = 0;" +
                "INSERT INTO core.ContractorContacts (ContractorId, Name, PositionId, Email) VALUES (0, N'Biuro', 2, N'biuro@example.com');");
            using var client = Client(app);
            await GusConfigurationSqlTests.Login(client, admin.UserName!, password);
            var root = $"/api/v1/companies/{provision.CompanyId:D}";
            var kr = await Scalar(company, "SELECT Id FROM ref.VatCategories WHERE Code = 'KR'");
            var rate = await Scalar(company, "SELECT Id FROM ref.VatRates WHERE Code = '23'");
            var fs = await Scalar(company, "SELECT Id FROM doc.DocumentKinds WHERE Symbol = 'FS'");
            foreach (var month in new[] { 1, 2, 3 })
            {
                // Styczeń: faktura ma już numer KSeF, ale wzór (2) nie ma na niego pola.
                var day = new DateOnly(2026, month, 5);
                var data = new DocumentData(new DocumentHeaderData(fs, KsefNumber: $"1234563218-20260{month}05-ABCDEF123456-01", Number: $"FIX-KW/{month}", IssueDate: day, SaleDate: day, AuthorContractorId: Contractor.OwnCompanyId),
                    Lines: [new(LineNumber: 1, Name: "Usługa", VatCategoryId: kr, VatRateId: rate, NetAmount: 100, VatAmount: 23)], VatSummaries: [new(kr, rate, 100, 23)]);
                using var created = await client.PostAsJsonAsync(root + "/documents", new DocumentWriteRequest(data, OperationId: Guid.NewGuid()));
                Assert.True(created.StatusCode == HttpStatusCode.Created, await created.Content.ReadAsStringAsync());
                var register = root + $"/documents/{(await created.Content.ReadFromJsonAsync<DocumentResponse>())!.Id}/vat-register";
                var proposal = (await (await client.PostAsJsonAsync(register + "/proposal", new VatEntryProposalRequest())).Content.ReadFromJsonAsync<VatEntryProposal>())!;
                Assert.Equal(HttpStatusCode.Created, (await client.PostAsJsonAsync(register, new VatEntrySaveRequest(Guid.NewGuid(), proposal.DocumentRowVersion, proposal.Entries))).StatusCode);
            }

            async Task<JpkVatGenerateResponse> File(JpkVatFileRequest request)
            {
                request = request with { OperationId = Guid.NewGuid(), InstructionsAccepted = true };
                using (var first = await client.PostAsJsonAsync(root + "/jpk-vat", request))
                {
                    var text = await first.Content.ReadAsStringAsync();
                    if (first.StatusCode == HttpStatusCode.Created) return (await first.Content.ReadFromJsonAsync<JpkVatGenerateResponse>())!;
                    Assert.Contains("file_store_pending", text);
                }
                await using (var db = tx.Context()) Assert.True(await Executor(db, clock, "worker").RunNext(default));
                return await Generated(client, root, request, HttpStatusCode.Created);
            }
            async Task Accept(int id)
            {
                var route = root + $"/declarations/{id}/fields";
                Assert.Equal(HttpStatusCode.OK, (await client.PatchAsJsonAsync(route, new DeclarationFieldRequest("Status", "Wysłany", "Created"))).StatusCode);
                Assert.Equal(HttpStatusCode.OK, (await client.PatchAsJsonAsync(route, new DeclarationFieldRequest("Status", "Przyjęty", "Sent"))).StatusCode);
            }
            static string System(JpkVatGenerateResponse x, int period)
            {
                var xml = JpkV7Compare.Load(Convert.FromBase64String(x.ContentBase64))!;
                Assert.Empty(JpkV7Schema.Validate(xml, JpkV7Forms.Quarterly, period));
                return xml.Descendants().First(e => e.Name.LocalName == "KodFormularza").Attribute("kodSystemowy")!.Value;
            }

            var records = new JpkVatFileRequest(202601, true, false, null, false);
            var preview = await Preview(client, root, records);
            Assert.True(preview.Errors.Length == 0, string.Join(Environment.NewLine, preview.Errors));
            Assert.Equal(((byte)1, false, 1, 23m), (preview.Purpose, preview.DeclarationAllowed, preview.SaleRows, preview.OutputTax));
            Assert.Contains(preview.Warnings, x => x.Contains("nie ma złożonego pliku za 2026-01", StringComparison.Ordinal));
            var january = await File(records);
            Assert.Equal("JPK_V7K (2)", System(january, 202601));
            await Accept(january.Declaration.Id);
            // W pliku nie było numeru KSeF, więc status „Przyjęty” niczego nie utrwala w ewidencji.
            Assert.Equal(0, await Scalar(company, "SELECT COUNT(*) FROM tax.DeclarationEntries WHERE KsefMarker IS NOT NULL"));
            Assert.Equal(0, await Scalar(company, "SELECT COUNT(*) FROM doc.VatRegisterEntries WHERE KsefMarker IS NOT NULL"));

            var february = await File(records with { Period = 202602 });
            Assert.Equal("JPK_V7K (3)", System(february, 202602));
            await Accept(february.Declaration.Id);
            Assert.Equal(1, await Scalar(company, "SELECT COUNT(*) FROM doc.VatRegisterEntries WHERE KsefMarker IS NOT NULL AND Period = 202602"));

            // Marzec porównuje styczeń z jego własnym wzorem: bez zmian w ewidencji nie ma podpowiedzi korekty.
            var quarter = new JpkVatFileRequest(202603, true, true, null, false);
            var march = await Preview(client, root, quarter);
            Assert.True(march.Errors.Length == 0, string.Join(Environment.NewLine, march.Errors));
            Assert.Equal((1, 23m, 300L, 69L), (march.SaleRows, march.OutputTax, march.Declaration.Single(x => x.Field == "P_19").Amount, march.Declaration.Single(x => x.Field == "P_51").Amount));
            Assert.DoesNotContain(march.Warnings, x => x.Contains("zmieniła się po złożeniu", StringComparison.Ordinal) || x.Contains("Brak złożonego pliku", StringComparison.Ordinal) || x.Contains("złożonego pliku za 2026-03", StringComparison.Ordinal));
            Assert.Equal("JPK_V7K (3)", System(await File(quarter), 202603));

            // Zmiana stycznia: marzec ją widzi, a korekta stycznia powstaje według wzoru (2).
            await Execute(company, "UPDATE doc.VatRegisterAmounts SET Amount = 200 WHERE Field = 'K_19' AND EntryId = (SELECT Id FROM doc.VatRegisterEntries WHERE Period = 202601)");
            Assert.Contains((await Preview(client, root, quarter)).Warnings, x => x.StartsWith("Ewidencja za 2026-01 zmieniła się po złożeniu", StringComparison.Ordinal));
            var changed = await Preview(client, root, records);
            Assert.Equal(((byte)2, true, january.Declaration.Id), (changed.Purpose, changed.SuggestRecords, changed.CorrectsDeclarationId));
            Assert.DoesNotContain(changed.Warnings, x => x.Contains("nie ma złożonego pliku", StringComparison.Ordinal));
            var corrected = await File(records);
            Assert.Equal(("JPK_V7K (2)", (byte?)2), (System(corrected, 202601), corrected.Declaration.Purpose));
        }
        finally
        {
            foreach (var year in stores.Distinct()) await DeclarationSqlTests.DropFileStore(CompanyDatabaseNames.FileStore(provision.DatabaseName, year), provision.CompanyId);
            await DropOwned(provision);
        }
    }

    // ADR-092 §11.25: pytanie o korektę wysłanego JPK tylko wtedy, gdy ewidencja po zmianie różni się od wysłanego pliku.
    private static async Task AsksOnlyAboutDifferences(HttpClient client, string root, string company, DocumentData data)
    {
        async Task<(DocumentFieldsResponse? Saved, DocumentConfirmation? Question)> Patch(int id, string field, string? value, string? seen, string? agreement = null)
        {
            using var response = await client.PatchAsJsonAsync(root + $"/documents/{id}/fields", new DocumentFieldsRequest(Guid.NewGuid(), [new(field, value, seen)], agreement));
            var text = await response.Content.ReadAsStringAsync();
            if (response.IsSuccessStatusCode) return (System.Text.Json.JsonSerializer.Deserialize<DocumentFieldsResponse>(text, Web), null);
            Assert.Contains(DocumentConfirmation.Code, text);
            return (null, Confirmation(text));
        }
        async Task Silent(int id, string field, string? value, string? seen)
        {
            var (saved, question) = await Patch(id, field, value, seen);
            Assert.True(saved is not null, string.Join(" | ", question?.Questions.Select(x => x.Message) ?? []));
        }
        async Task Asked(int id, string field, string? value, string? seen)
        {
            var question = (await Patch(id, field, value, seen)).Question;
            Assert.Equal("vat_sent", Assert.Single(question!.Questions).Code);
            Assert.NotNull((await Patch(id, field, value, seen, question.Token)).Saved);
        }
        var sent = await Scalar(company, "SELECT Id FROM doc.Documents WHERE Number = 'FIX-JPK/1'");
        // Dokument z pliku: wycofanie i inny miesiąc pytają, powrót do treści z pliku — nie, choć wiersz ewidencji powstał od nowa.
        await Asked(sent, DocumentFields.VatRegister, null, "1");
        await Silent(sent, DocumentFields.VatRegister, "1", null);
        await Asked(sent, DocumentFields.VatPeriod, "202611", "202610");
        // ADR-100: kalendarz terminów widzi wysłany plik i różnicę po zmianie ewidencji.
        async Task<TaxDeadline> Deadline(string kind)
        {
            using var response = await client.GetAsync(root + "/tax-calendar?from=2026-11-01&to=2026-12-31");
            Assert.True(response.IsSuccessStatusCode, await response.Content.ReadAsStringAsync());
            return Assert.Single((await response.Content.ReadFromJsonAsync<TaxCalendarResponse>())!.Deadlines, x => x.Kind == kind && x.Period == 202610);
        }
        Assert.Equal(TaxDeadlineStates.Correction, (await Deadline(TaxDeadlineKinds.JpkVat)).State);
        // ADR-108: zestawienie roczne pokazuje ewidencję z tej chwili obok kwot wysłanego pliku.
        async Task<VatYearRow> Year()
        {
            using var response = await client.GetAsync(root + "/vat-year/2026");
            Assert.True(response.IsSuccessStatusCode, await response.Content.ReadAsStringAsync());
            return Assert.Single((await response.Content.ReadFromJsonAsync<VatYearResponse>())!.Rows, x => x.Period == 202610);
        }
        var moved = await Year();
        Assert.Equal((0m, 23m, true, true), (moved.Current!.OutputTax, moved.Declaration!.OutputTax, moved.NeedsReview, moved.IsSubmitted));
        await Silent(sent, DocumentFields.VatPeriod, "202610", "202611");
        Assert.Equal(TaxDeadlineStates.Done, (await Deadline(TaxDeadlineKinds.JpkVat)).State);
        var filed = await Year();
        Assert.Equal((23m, 23m, 0m, 23m, false), (filed.Current!.OutputTax, filed.Declaration!.OutputTax, filed.Declaration.InputTax, filed.Declaration.TaxDue, filed.NeedsReview));
        Assert.Equal((23m, true), ((await Deadline(TaxDeadlineKinds.VatPayment)).Amount, (await Deadline(TaxDeadlineKinds.VatPayment)).IsPending));
        // ADR-101: rachunek z NIP firmy, sprawdzony wspólnym walidatorem, i tytuł przelewu.
        var payment = (await Deadline(TaxDeadlineKinds.VatPayment)).Payment!;
        Assert.Equal(("JPK-V7M 26M10 / NIP 1234563218", "2222123456321800", (string?)null), (payment.Title, payment.Account![10..], payment.Problem));
        Assert.Equal(BankAccountStatus.ValidIban, new IbanNetBankAccountValidator().Validate(payment.Account!).Status);
        Assert.Null((await Deadline(TaxDeadlineKinds.JpkVat)).Payment);
        for (var i = 0; i < 2; i++) // ponowienie niczego nie zmienia
            using (var marked = await client.PostAsJsonAsync(root + "/tax-calendar/marks", new TaxDeadlineMarkRequest(TaxDeadlineKinds.VatPayment, 202610, null, true))) Assert.Equal(HttpStatusCode.NoContent, marked.StatusCode);
        Assert.Equal(TaxDeadlineStates.Marked, (await Deadline(TaxDeadlineKinds.VatPayment)).State);
        using (var unmarked = await client.PostAsJsonAsync(root + "/tax-calendar/marks", new TaxDeadlineMarkRequest(TaxDeadlineKinds.VatPayment, 202610, null, false))) Assert.Equal(HttpStatusCode.NoContent, unmarked.StatusCode);
        Assert.True((await Deadline(TaxDeadlineKinds.VatPayment)).IsPending);
        Assert.Equal(2, await Scalar(company, "SELECT COUNT(*) FROM audit.DocumentChanges WHERE RecordType = 'DeadlineMark'"));
        foreach (var wrong in new[] { "?from=2022-01-01&to=2022-12-31", "?from=2026-12-31&to=2026-01-01", "?from=2024-01-01&to=2027-01-01" })
            Assert.Equal(HttpStatusCode.BadRequest, (await client.GetAsync(root + "/tax-calendar" + wrong)).StatusCode);
        // Ta sama zmiana na zakładce „Rejestr VAT”.
        var register = root + $"/documents/{sent}/vat-register";
        var row = Assert.Single((await client.GetFromJsonAsync<VatRegisterEntryItem[]>(register))!);
        using (var refused = await client.DeleteAsync(root + $"/vat-register/entries/{row.Id}?rowVersion={Uri.EscapeDataString(row.RowVersion)}"))
        {
            var text = await refused.Content.ReadAsStringAsync();
            Assert.Contains("vat_sent", text);
            var token = Confirmation(text).Token;
            using var withdrawn = await client.DeleteAsync(root + $"/vat-register/entries/{row.Id}?rowVersion={Uri.EscapeDataString(row.RowVersion)}&agreement={token}");
            Assert.True(withdrawn.IsSuccessStatusCode, await withdrawn.Content.ReadAsStringAsync());
        }
        var proposal = (await (await client.PostAsJsonAsync(register + "/proposal", new VatEntryProposalRequest())).Content.ReadFromJsonAsync<VatEntryProposal>())!;
        using (var restored = await client.PostAsJsonAsync(register, new VatEntrySaveRequest(Guid.NewGuid(), proposal.DocumentRowVersion, proposal.Entries, RegisterState: proposal.RegisterState)))
            Assert.True(restored.StatusCode == HttpStatusCode.Created, await restored.Content.ReadAsStringAsync());

        // Dokument, którego w pliku nie było: wejście do wysłanego miesiąca pyta, wyjście z niego — nie.
        using var created = await client.PostAsJsonAsync(root + "/documents", new DocumentWriteRequest(data with { Header = data.Header with { Number = "FIX-JPK/2", KsefNumber = null } }, OperationId: Guid.NewGuid()));
        Assert.True(created.StatusCode == HttpStatusCode.Created, await created.Content.ReadAsStringAsync());
        var other = (await created.Content.ReadFromJsonAsync<DocumentResponse>())!.Id;
        await Asked(other, DocumentFields.VatRegister, "1", null);
        await Silent(other, DocumentFields.VatPeriod, "202611", "202610");
        // Numer dokumentu jest w pliku: inny pyta, poprzedni już nie.
        await Asked(other, DocumentFields.VatPeriod, "202610", "202611");
        await Silent(other, DocumentFields.VatRegister, null, "1");
    }

    private static readonly System.Text.Json.JsonSerializerOptions Web = new(System.Text.Json.JsonSerializerDefaults.Web);
    private static DocumentConfirmation Confirmation(string text) =>
        System.Text.Json.JsonSerializer.Deserialize<DocumentConfirmation>(System.Text.Json.JsonDocument.Parse(text).RootElement.GetProperty("confirmation").GetRawText(), Web)!;

    private static async Task<JpkVatPreviewResponse> Preview(HttpClient client, string root, JpkVatFileRequest request)
    {
        using var response = await client.PostAsJsonAsync(root + "/jpk-vat/preview", request);
        Assert.True(response.StatusCode == HttpStatusCode.OK, await response.Content.ReadAsStringAsync());
        return (await response.Content.ReadFromJsonAsync<JpkVatPreviewResponse>())!;
    }

    private static async Task<JpkVatGenerateResponse> Generated(HttpClient client, string root, JpkVatFileRequest request, HttpStatusCode expected)
    {
        using var response = await client.PostAsJsonAsync(root + "/jpk-vat", request);
        Assert.True(response.StatusCode == expected, await response.Content.ReadAsStringAsync());
        return (await response.Content.ReadFromJsonAsync<JpkVatGenerateResponse>())!;
    }
}
