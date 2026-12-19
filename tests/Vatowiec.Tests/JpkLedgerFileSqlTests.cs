using System.Net;
using System.Net.Http.Json;
using System.Text;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Vatowiec.Core.Application;
using Vatowiec.Core.Domain;
using Vatowiec.Core.Infrastructure.Operations;
using Vatowiec.Core.Infrastructure.Persistence;
using Vatowiec.Core.Infrastructure.Persistence.Files;
using Vatowiec.SharedContracts;
using static Vatowiec.Tests.CompanyProvisioningSqlTests;

namespace Vatowiec.Tests;

// ADR-088: pliki JPK_PKPIR, JPK_EWP i JPK_ST na fikcyjnej firmie (własna baza firmy i baza plików 2026, usuwane po teście): na żądanie i rocznie,
// uzupełnienie kontrahentów z kartoteki, odcisk podglądu, zastąpienie niewysłanego pliku, korekta z porównaniem, zmiana formy w ciągu roku, typ JPKAH.
[Collection("LocalSql")]
[Trait("Category", "SqlIntegration")]
public sealed class JpkLedgerFileSqlTests
{
    private static readonly DateOnly January = new(2026, 1, 1), June = new(2026, 6, 30);

    [ProvisioningSqlFact]
    public async Task OnDemandAnnualCorrectionAndFill()
    {
        await using var tx = await PreservedSystemTransaction.Open(); using var app = App(tx);
        using var scope = app.Services.CreateScope();
        var password = "Fixture!1a-" + Guid.NewGuid().ToString("N");
        var admin = await Account(scope.ServiceProvider, true, password);
        var reader = await Account(scope.ServiceProvider, false, password);
        var clock = new MutableClock(DateTimeOffset.UtcNow);
        var after = new MutableClock(new DateTimeOffset(2027, 3, 15, 9, 0, 0, TimeSpan.Zero)); // pliki roczne za 2026 r.
        CompanyOperation provision;
        await using (var db = tx.Context())
            (provision, _) = await new CompanyOperationRequests(db, clock).RequestProvision(new(admin.Id, admin.UserName!),
                Guid.NewGuid(), "Firma fikcyjna JPK PD " + Guid.NewGuid().ToString("N")[..8], "LocalWindows", Server, default);
        var fileStore = CompanyDatabaseNames.FileStore(provision.DatabaseName, 2026);
        try
        {
            await using (var db = tx.Context())
            {
                Assert.True(await Executor(db, clock, "worker").RunNext(default));
                db.CompanyAccesses.Add(new(reader.Id, provision.CompanyId, CompanyPermission.ViewProfile | CompanyPermission.ViewDocuments));
                await db.SaveChangesAsync();
            }
            await Execute(provision.DatabaseName, "UPDATE core.CompanyProfile SET IncomeTaxOfficeCode = '1271';" +
                "UPDATE core.Contractors SET TaxId = '1234563218', LegalFormId = 1 WHERE Id = 0;" +
                "INSERT INTO core.ContractorContacts (ContractorId, FirstName, Name, PositionId, BirthDate) VALUES (0, N'Jan', N'Przykładowy', 1, '1980-02-03');");
            CompanyDbContext Company() => new(new DbContextOptionsBuilder<CompanyDbContext>().UseSqlServer(Local + ";Database=" + provision.DatabaseName).Options,
                new CompanyContext(provision.CompanyId));

            // Sprzedaż z kontrahentem (we wpisie sam numer) w marcu i koszt bez kontrahenta w sierpniu.
            int sale;
            await using (var db = Company())
            {
                db.TaxYearSettings.Add(new TaxYearSetting { Year = 2026, FromMonth = 1, IncomeTaxForm = IncomeTaxForms.Scale });
                var buyer = new Contractor(null, "Nabywca fikcyjny", "PL", taxId: "1111111111");
                db.Contractors.Add(buyer);
                await db.SaveChangesAsync();
                db.ContractorAddresses.Add(new ContractorAddress(buyer.Id, 1) { Street = "Przykładowa", BuildingNo = "1", PostalCode = "00-001", City = "Warszawa", CountryCode = "PL" });
                var role = await db.DocumentPartyRoles.Where(x => x.Code == "Buyer").Select(x => x.Id).SingleAsync();
                var fs = await db.DocumentKinds.Where(x => x.Symbol == "FS").Select(x => x.Id).SingleAsync();
                var documents = new[] { new Document { DocumentKindId = fs, Number = "FIX/1", IssueDate = new(2026, 3, 10) }, new Document { DocumentKindId = fs, Number = "FIX/2", IssueDate = new(2026, 8, 5) } };
                db.Documents.AddRange(documents);
                await db.SaveChangesAsync();
                db.DocumentParties.Add(new DocumentParty { DocumentId = documents[0].Id, PartyRoleId = role, ContractorId = buyer.Id });
                var entry = new KpirEntry { DocumentId = documents[0].Id, Period = 202603, EventDate = new(2026, 3, 10), ProofNumber = "FIX/1", CounterpartyTaxId = "1111111111", Description = "Sprzedaż usług", SalesRevenue = 1000 };
                db.KpirEntries.AddRange(entry, new KpirEntry { DocumentId = documents[1].Id, Period = 202608, EventDate = new(2026, 8, 5), ProofNumber = "FIX/2", Description = "Składka", OtherExpenses = 200 });
                db.ClosedPeriods.Add(new ClosedPeriod { Area = ClosedPeriodAreas.Pit, Period = 202603, ActorName = "test", ClosedAtUtc = clock.GetUtcNow() });
                await db.SaveChangesAsync();
                sale = entry.Id;
            }
            using var client = Client(app); await GusConfigurationSqlTests.Login(client, admin.UserName!, password);
            using var asReader = Client(app); await GusConfigurationSqlTests.Login(asReader, reader.UserName!, password);
            var route = $"/api/v1/companies/{provision.CompanyId:D}/jpk-ledgers";

            // Podgląd na żądanie: cel 0, braki wypisane z odsyłaczem do wpisu, plik jeszcze nie powstanie.
            var request = new JpkLedgerRequest(JpkLedgerKinds.Kpir, true, January, June, CaseNumber: " ABC-1/2026 ");
            var preview = await Ok<JpkLedgerPreview>(asReader.PostAsJsonAsync(route + "/preview", request));
            Assert.Equal((0, 1, 1000m, "JPK_PKPIR (3)", false), (preview.Purpose, preview.Rows, preview.Total, preview.FormLabel, preview.CanGenerate));
            var blocking = preview.Remarks.Where(x => x.IsBlocking).ToArray();
            Assert.Contains(blocking, x => x.EntryId == sale && x.Subject == "Lp. 1, FIX/1" && x.Text.StartsWith("Brak kraju", StringComparison.Ordinal));
            Assert.Contains(blocking, x => x.EntryId == sale && x.Text.StartsWith("Brak nazwy i adresu", StringComparison.Ordinal));
            Assert.Equal(2, blocking.Count(x => x.Text.StartsWith("Brak spisu z natury", StringComparison.Ordinal)));
            Assert.Contains(preview.Remarks, x => x.Text.Contains("pocztą elektroniczną", StringComparison.Ordinal));

            // Podsumowanie do akt na szablonie — z tego samego podglądu, także bez prawa do edycji.
            using (var print = await asReader.PostAsJsonAsync(route + "/print", request))
            {
                var html = await print.Content.ReadAsStringAsync();
                Assert.Equal((HttpStatusCode.OK, "text/html"), (print.StatusCode, print.Content.Headers.ContentType!.MediaType));
                Assert.Contains("ABC-1/2026", html);
                Assert.Contains("Plik jeszcze nie może powstać", html);
            }

            // Uzupełnienie z kartoteki: zamknięty miesiąc zostaje, po otwarciu — kraj, nazwa i adres z audytem; ponowienie oddaje ten sam wynik.
            var fill = new JpkCounterpartyFillRequest(JpkLedgerKinds.Kpir, January, June, Guid.NewGuid());
            await Fails(asReader.PostAsJsonAsync(route + "/counterparties", fill), HttpStatusCode.Forbidden);
            var closed = await Ok<JpkCounterpartyFillResult>(client.PostAsJsonAsync(route + "/counterparties", fill));
            Assert.Equal((0, 1, "03.2026"), (closed.Filled, closed.Left, Assert.Single(closed.ClosedMonths)));
            await Execute(provision.DatabaseName, "DELETE FROM core.ClosedPeriods");
            fill = fill with { OperationId = Guid.NewGuid() };
            for (var i = 0; i < 2; i++)
                Assert.Equal((1, 0), (await Ok<JpkCounterpartyFillResult>(client.PostAsJsonAsync(route + "/counterparties", fill))) is var f ? (f.Filled, f.Left) : default);
            await using (var db = Company())
            {
                var entry = await db.KpirEntries.AsNoTracking().SingleAsync(x => x.Id == sale);
                Assert.Equal(("PL", "Nabywca fikcyjny", "Przykładowa 1, 00-001 Warszawa, PL"), (entry.CounterpartyCountryCode, entry.CounterpartyName, entry.CounterpartyAddress));
                Assert.Equal(1, await db.DocumentChanges.CountAsync(x => x.RecordType == "KpirEntry" && x.RecordId == sale));
            }

            // Spisów nie ma — użytkownik potwierdza 0,00. Dochód liczony od początku roku.
            request = request with { Input = new(Opening: 0, Closing: 0) };
            preview = await Ok<JpkLedgerPreview>(client.PostAsJsonAsync(route + "/preview", request));
            Assert.True(preview.CanGenerate, Text(preview));
            Assert.Equal((1000m, 0m, 1000m), (preview.Income!.Revenue, preview.Income.Costs, preview.Income.Income));
            var generate = request with { Fingerprint = preview.Fingerprint, OperationId = Guid.NewGuid(), ComputerName = "KOMPUTER" };
            await Fails(asReader.PostAsJsonAsync(route, generate), HttpStatusCode.Forbidden);
            await Fails(client.PostAsJsonAsync(route, generate with { Fingerprint = null }), HttpStatusCode.Conflict, "jpk_ledger_preview_required");
            await Fails(client.PostAsJsonAsync(route, generate), HttpStatusCode.Conflict, "file_store_pending");
            await using (var db = tx.Context()) Assert.True(await Executor(db, clock, "worker").RunNext(default));
            var first = await Ok<JpkLedgerGenerated>(client.PostAsJsonAsync(route, generate), HttpStatusCode.Created);
            Assert.Equal(("JPK_PKPIR/2026/1", (byte?)0, 202606, January, June, true, "ABC-1/2026"), (first.Declaration.DocumentNumber, first.Declaration.Purpose, first.Declaration.Period,
                first.Declaration.PeriodFrom, first.Declaration.PeriodTo, first.Declaration.IsOnDemand, first.Declaration.CaseNumber));
            Assert.StartsWith("JPK_PKPIR_20260101-20260630_na-zadanie_", first.FileName);
            Assert.Empty(JpkDefinitionBook.Program(JpkLedgerKinds.Kpir, 202606)!.File.Schema.Validate(JpkV7Compare.Load(Convert.FromBase64String(first.ContentBase64))!));
            Assert.Equal(first.Declaration.Id, (await Ok<JpkLedgerGenerated>(client.PostAsJsonAsync(route, generate))).Declaration.Id);
            await Fails(client.PostAsJsonAsync(route, generate with { ComputerName = "INNY" }), HttpStatusCode.Conflict, "operation_payload_mismatch");

            // Drugi plik za ten sam okres i sprawę: pytanie o zastąpienie. Zmiana księgi po podglądzie: ponowne obejrzenie.
            var second = generate with { OperationId = Guid.NewGuid() };
            await Fails(client.PostAsJsonAsync(route, second), HttpStatusCode.Conflict, "jpk_ledger_unsent_exists");
            var replaced = await Ok<JpkLedgerGenerated>(client.PostAsJsonAsync(route, second with { ReplaceUnsent = true }), HttpStatusCode.Created);
            await Execute(provision.DatabaseName, $"UPDATE doc.KpirEntries SET Notes = N'uwaga' WHERE Id = {sale}");
            await Fails(client.PostAsJsonAsync(route, generate with { OperationId = Guid.NewGuid(), ReplaceUnsent = true }), HttpStatusCode.Conflict, "jpk_ledger_changed");

            // Znak sprawy zmienia się w tabeli deklaracji; wysyłka pliku na żądanie ma w metadanych typ JPKAH.
            await using (var central = tx.Context())
            {
                var actor = new DeclarationActor(admin.Id, Guid.NewGuid(), admin.UserName!, "test");
                await using var db = Company();
                var files = new CompanyFileStorage(db, central, provision.CompanyId, clock);
                var declarations = new DeclarationService(db, files, clock);
                Assert.Equal([replaced.Declaration.Id], (await declarations.List(default)).Select(x => x.Id));
                Assert.Equal("ABC-2", (await declarations.UpdateField(replaced.Declaration.Id, new("CaseNumber", "ABC-2", "ABC-1/2026"), actor, default)).CaseNumber);
                var submissions = new DeclarationSubmissionService(db, files, clock);
                Assert.Empty((await submissions.Options(replaced.Declaration.Id, JpkGatewayEnvironment.Test, true, true, default)).AuthDataProblems);
                var (submission, _) = await submissions.Create(replaced.Declaration.Id, new(Guid.NewGuid(), DeclarationSubmissionMethod.Signature, null, false), JpkGatewayEnvironment.Test, actor, default);
                var metadata = Encoding.UTF8.GetString(Convert.FromBase64String((await submissions.InitUploadFile(submission.Id, default)).ContentBase64));
                Assert.Contains("<DocumentType>JPKAH</DocumentType>", metadata);
                Assert.Equal(JpkDocumentTypes.OnDemand, await db.DeclarationSubmissions.Select(x => x.DocumentType).SingleAsync());

                // Środki trwałe na żądanie: pusta ewidencja to też plik, a bramka wymaga przy nim podpisu. Za 2025 r. struktury nie ma.
                var ledgers = new JpkLedgerFileService(db, files, TaxRuleBook.BuiltIn, after);
                var assets = new JpkLedgerRequest(JpkLedgerKinds.Assets, true, January, June);
                var empty = await ledgers.Preview(assets, default);
                Assert.True(empty.CanGenerate, Text(empty));
                var st = (await ledgers.Generate(assets with { Input = empty.Input, Fingerprint = empty.Fingerprint, OperationId = Guid.NewGuid() }, actor, default)).Result;
                Assert.Contains("z podpisem", Assert.Single((await submissions.Options(st.Declaration.Id, JpkGatewayEnvironment.Test, true, true, default)).AuthDataProblems));
                await Assert.ThrowsAsync<DeclarationException>(() => submissions.Create(st.Declaration.Id, new(Guid.NewGuid(), DeclarationSubmissionMethod.AuthData, 10, false), JpkGatewayEnvironment.Test, actor, default));
                await Rejected(ledgers, assets with { From = new(2025, 1, 1), To = new(2025, 12, 31) }, "nie ma struktury");
                await Rejected(ledgers, assets with { From = new(2025, 12, 1) }, "w jednym roku");
                await Rejected(ledgers, new(JpkLedgerKinds.Assets, false, null, new(2026, 12, 31)), "dopiero od 2029");
                await Rejected(ledgers, new(JpkLedgerKinds.Kpir, false, null, new(2027, 12, 31)), "jeszcze się nie skończył");
                await Rejected(ledgers, new(JpkLedgerKinds.Kpir, false, null, new(2025, 12, 31)), "od 2026");

                // Rocznie: cały rok, wpis bez kontrahenta wymaga potwierdzenia „brak”, cel 1.
                var annual = new JpkLedgerRequest(JpkLedgerKinds.Kpir, false, null, new(2026, 12, 31), new(Opening: 0, Closing: 0));
                var year = await ledgers.Preview(annual, default);
                Assert.Equal((January, new DateOnly(2026, 12, 31), 1, 1, false), (year.From, year.To, year.Purpose, year.Placeholders, year.CanGenerate));
                annual = annual with { Input = annual.Input! with { AcceptPlaceholders = true } };
                year = await ledgers.Preview(annual, default);
                Assert.True(year.CanGenerate, Text(year));
                Assert.Equal((2, 800m), (year.Rows, year.Income!.Income));
                var filed = (await ledgers.Generate(annual with { Fingerprint = year.Fingerprint, OperationId = Guid.NewGuid() }, actor, default)).Result;
                Assert.Equal(((byte?)1, false), (filed.Declaration.Purpose, filed.Declaration.IsOnDemand));

                // Korekta: bez różnic nie powstaje, po zmianie wpisu — cel 2, lista różnic i odsyłacz do złożonego pliku.
                await declarations.UpdateField(filed.Declaration.Id, new("Status", "Wysłany", "Created"), actor, default);
                year = await ledgers.Preview(annual, default);
                Assert.Equal(((byte)2, (int?)filed.Declaration.Id, false), (year.Purpose, year.CorrectsDeclarationId, year.CanGenerate));
                Assert.Contains(year.Remarks, x => x.IsBlocking && x.Text.Contains("korekta nie jest potrzebna", StringComparison.Ordinal));
                await Execute(provision.DatabaseName, $"UPDATE doc.KpirEntries SET SalesRevenue = 1100 WHERE Id = {sale}");
                year = await ledgers.Preview(annual, default);
                Assert.True(year.CanGenerate, Text(year));
                Assert.Contains(year.Changes, x => x.Change == "zmieniony" && x.Text.Contains("FIX/1", StringComparison.Ordinal));
                var corrected = (await ledgers.Generate(annual with { Fingerprint = year.Fingerprint, OperationId = Guid.NewGuid() }, actor, default)).Result;
                Assert.Equal(filed.Declaration.Id, await db.Declarations.Where(x => x.Id == corrected.Declaration.Id).Select(x => x.CorrectsDeclarationId).SingleAsync());

                // Plik można też dopisać z dysku: okres i „na żądanie” z nagłówka.
                var imported = JpkDeclarationReader.Read(Convert.FromBase64String(first.ContentBase64)).Info!;
                Assert.Equal((JpkLedgerKinds.Kpir, "3", 202606, January, June, true), (imported.FormCode, imported.FormVariant, imported.Period, imported.From, imported.To, imported.IsOnDemand));

                // Zmiana formy od lipca: księga i ewidencja przychodów obejmują swoje miesiące, sierpniowy wpis księgi nie ginie po cichu.
                db.TaxYearSettings.Add(new TaxYearSetting { Year = 2026, FromMonth = 7, IncomeTaxForm = IncomeTaxForms.LumpSum });
                var lump = new RevenueEntry { Period = 202609, EntryDate = new(2026, 9, 30), RevenueDate = new(2026, 9, 30), ProofNumber = "RF/9" };
                lump.Amounts.AddRange([new RevenueEntryAmount { Rate = 8.5m, Amount = 100 }, new RevenueEntryAmount { Rate = 3, Amount = 50 }]);
                db.RevenueEntries.Add(lump);
                await db.SaveChangesAsync();
                year = await ledgers.Preview(annual, default);
                Assert.Equal((January, June, 1), (year.From, year.To, year.Rows));
                var whole = await ledgers.Preview(annual with { From = January }, default);
                Assert.Contains(whole.Remarks, x => x.IsBlocking && x.Text.Contains("Wpis jest w 08.2026", StringComparison.Ordinal));
                var revenue = await ledgers.Preview(new(JpkLedgerKinds.Revenue, false, null, new(2026, 12, 31)), default);
                Assert.True(revenue.CanGenerate, Text(revenue));
                Assert.Equal((new DateOnly(2026, 7, 1), new DateOnly(2026, 12, 31), 1, 150m, "JPK_EWP (4)"), (revenue.From, revenue.To, revenue.Rows, revenue.Total, revenue.FormLabel));
                Assert.Contains((await ledgers.Preview(assets with { To = new(2026, 12, 31) }, default)).Remarks, x => x.IsBlocking && x.Text.Contains("zmieniła się forma", StringComparison.Ordinal));
            }
        }
        finally
        {
            await DeclarationSqlTests.DropFileStore(fileStore, provision.CompanyId);
            await DropOwned(provision);
        }
    }

    private static string Text(JpkLedgerPreview preview) => string.Join(Environment.NewLine, preview.Remarks.Select(x => $"{x.Kind} {x.Subject} {x.Text}"));

    private static async Task Rejected(JpkLedgerFileService service, JpkLedgerRequest request, string message) =>
        Assert.Contains(message, (await Assert.ThrowsAsync<DeclarationException>(() => service.Preview(request, default))).Message);

    private static async Task<T> Ok<T>(Task<HttpResponseMessage> call, HttpStatusCode expected = HttpStatusCode.OK)
    {
        using var response = await call;
        Assert.True(response.StatusCode == expected, await response.Content.ReadAsStringAsync());
        return (await response.Content.ReadFromJsonAsync<T>())!;
    }

    private static async Task Fails(Task<HttpResponseMessage> call, HttpStatusCode expected, string? code = null)
    {
        using var response = await call;
        var text = await response.Content.ReadAsStringAsync();
        Assert.True(response.StatusCode == expected, text);
        if (code is not null) Assert.Contains(code, text);
    }
}
