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

// Stabilizacja 3 (pkt 7.3): endpointy wysyłki deklaracji (ADR-076) przez HTTP — logowanie, prawa (odczyt a SubmitDeclarations),
// izolacja firm, CSRF, wersja wiersza, niedozwolone zmiany stanu, wysyłka z wynikiem nieustalonym i „Zakończ jako niewysłaną”.
// Bez połączeń z MF: usługa Operations nie działa w teście, a przerwaną wysyłkę test ustawia wprost w bazie firmy.
// Tworzy własną firmę i jej bazę plików na localhost\SQLEXPRESS i usuwa je po teście; zmiany w Vatowiec_System są wycofywane.
[Collection("LocalSql")]
[Trait("Category", "SqlIntegration")]
public sealed class DeclarationSubmissionApiSqlTests
{
    [ProvisioningSqlFact]
    public async Task SubmissionEndpoints_CheckAccessCsrfVersionAndStates()
    {
        await using var tx = await PreservedSystemTransaction.Open(); using var app = App(tx);
        using var scope = app.Services.CreateScope();
        var password = "Fixture!1a-" + Guid.NewGuid().ToString("N");
        var admin = await Account(scope.ServiceProvider, true, password);
        var submitter = await Account(scope.ServiceProvider, false, password);
        var reader = await Account(scope.ServiceProvider, false, password);
        var outsider = await Account(scope.ServiceProvider, false, password);
        var clock = new MutableClock(DateTimeOffset.UtcNow);
        CompanyOperation provision;
        await using (var db = tx.Context())
            (provision, _) = await new CompanyOperationRequests(db, clock).RequestProvision(new(admin.Id, admin.UserName!),
                Guid.NewGuid(), "Firma fikcyjna wysyłki API " + Guid.NewGuid().ToString("N")[..8], "LocalWindows", Server, default);
        var fileStore = CompanyDatabaseNames.FileStore(provision.DatabaseName, DeclarationSqlTests.JpkYear);
        try
        {
            await using (var db = tx.Context())
            {
                Assert.True(await Executor(db, clock, "worker").RunNext(default));
                const CompanyPermission view = CompanyPermission.ViewProfile | CompanyPermission.ViewDocuments;
                db.CompanyAccesses.Add(new(submitter.Id, provision.CompanyId, view | CompanyPermission.SubmitDeclarations));
                db.CompanyAccesses.Add(new(reader.Id, provision.CompanyId, view));
                await db.SaveChangesAsync();
            }
            async Task Gateway(string environment)
            {
                await using var db = tx.Context();
                var jpk = await db.RegistryConfigurations.SingleAsync(x => x.Source == "JPK");
                jpk.Update(environment, jpk.TestUrl, jpk.ProductionUrl, jpk.TestWl2Url, jpk.ProductionWl2Url);
                await db.SaveChangesAsync();
            }
            await Gateway(JpkGatewayEnvironment.Test);

            // Deklaracja wytworzona (nie zewnętrzna) z plikiem w bazie plików roku — jak w JpkSubmissionSqlTests.
            CompanyDbContext Company() => new(
                new DbContextOptionsBuilder<CompanyDbContext>().UseSqlServer(Local + ";Database=" + provision.DatabaseName).Options,
                new CompanyContext(provision.CompanyId));
            var actor = new DeclarationActor(admin.Id, Guid.NewGuid(), admin.UserName!, "test");
            async Task<DeclarationResponse> Add()
            {
                await using var db = tx.Context();
                await using var data = Company();
                return (await new DeclarationService(data, new CompanyFileStorage(data, db, provision.CompanyId, clock), clock).Add(new DeclarationAddRequest(
                    Guid.NewGuid(), "JPK.xml", Convert.ToBase64String(Encoding.UTF8.GetBytes(DeclarationSqlTests.Jpk)), null, null, false, null, null, null),
                    actor, default)).Result;
            }
            await Assert.ThrowsAsync<FileStorePendingException>(Add);
            await using (var db = tx.Context()) Assert.True(await Executor(db, clock, "worker").RunNext(default));
            var declaration = await Add();
            Assert.Equal(DeclarationStatus.Created, declaration.Status);

            var root = $"/api/v1/companies/{provision.CompanyId:D}";
            var submissions = $"{root}/declarations/{declaration.Id}/submissions";
            using var anonymous = Client(app);
            using var asSubmitter = Client(app); await GusConfigurationSqlTests.Login(asSubmitter, submitter.UserName!, password);
            using var asReader = Client(app); await GusConfigurationSqlTests.Login(asReader, reader.UserName!, password);
            using var asOutsider = Client(app); await GusConfigurationSqlTests.Login(asOutsider, outsider.UserName!, password);
            DeclarationSubmissionRequest Request() => new(Guid.NewGuid(), DeclarationSubmissionMethod.Signature, null, false);
            static async Task Expect(HttpResponseMessage response, HttpStatusCode status, string? code = null)
            {
                using (response)
                {
                    Assert.Equal(status, response.StatusCode);
                    if (code is not null) Assert.Contains($"\"{code}\"", await response.Content.ReadAsStringAsync());
                }
            }
            async Task<int> Count()
            {
                await using var data = Company();
                return await data.DeclarationSubmissions.AsNoTracking().CountAsync(x => x.DeclarationId == declaration.Id);
            }

            // Logowanie, prawa i izolacja firm: bez sesji 401; bez dostępu do firmy 403 (także cudza ścieżka firmy dla uprawnionego);
            // odczyt wystarcza do opcji i listy, a plik metadanych i każda zmiana wymagają SubmitDeclarations.
            await Expect(await anonymous.GetAsync(submissions), HttpStatusCode.Unauthorized);
            await Expect(await asOutsider.GetAsync(submissions), HttpStatusCode.Forbidden, "company_access_denied");
            await Expect(await asOutsider.PostAsJsonAsync(submissions, Request()), HttpStatusCode.Forbidden, "company_access_denied");
            await Expect(await asSubmitter.GetAsync($"/api/v1/companies/{Guid.NewGuid():D}/declarations/{declaration.Id}/submissions"),
                HttpStatusCode.Forbidden, "company_access_denied");
            using (var options = await asReader.GetAsync($"{root}/declarations/{declaration.Id}/submission-options"))
            {
                Assert.Equal(HttpStatusCode.OK, options.StatusCode);
                var value = (await options.Content.ReadFromJsonAsync<DeclarationSubmissionOptionsResponse>())!;
                Assert.Equal((JpkGatewayEnvironment.Test, false, false, (decimal?)null), (value.Environment, value.CanSubmit, value.CanSeeAmount, value.RememberedAmount));
            }
            await Expect(await asReader.GetAsync(submissions), HttpStatusCode.OK);
            await Expect(await asReader.PostAsJsonAsync(submissions, Request()), HttpStatusCode.Forbidden, "company_access_denied");
            Assert.Equal(0, await Count());

            // CSRF: bez tokenu nic się nie zapisuje.
            using (var noCsrf = Client(app))
            {
                await GusConfigurationSqlTests.Login(noCsrf, submitter.UserName!, password);
                noCsrf.DefaultRequestHeaders.Remove("X-CSRF-TOKEN");
                await Expect(await noCsrf.PostAsJsonAsync(submissions, Request()), HttpStatusCode.BadRequest, "csrf_invalid");
            }
            Assert.Equal(0, await Count());

            // PRODUKCJA wymaga świadomego potwierdzenia; bez niego nic nie powstaje.
            await Gateway(JpkGatewayEnvironment.Production);
            await Expect(await asSubmitter.PostAsJsonAsync(submissions, Request()), HttpStatusCode.BadRequest, "production_confirmation_required");
            Assert.Equal(0, await Count());
            await Gateway(JpkGatewayEnvironment.Test);

            // Zlecenie, ponowienie tej samej operacji i drugie zlecenie w toku.
            var request = Request();
            DeclarationSubmissionResponse created;
            using (var response = await asSubmitter.PostAsJsonAsync(submissions, request))
            {
                Assert.Equal(HttpStatusCode.Created, response.StatusCode);
                created = (await response.Content.ReadFromJsonAsync<DeclarationSubmissionResponse>())!;
            }
            Assert.Equal((DeclarationSubmissionStatus.ToSign, JpkGatewayEnvironment.Test), (created.Status, created.Environment));
            using (var replay = await asSubmitter.PostAsJsonAsync(submissions, request))
            {
                Assert.Equal(HttpStatusCode.OK, replay.StatusCode);
                Assert.Equal(created.Id, (await replay.Content.ReadFromJsonAsync<DeclarationSubmissionResponse>())!.Id);
            }
            // Przegląd 98c977d, R13: ten sam klucz operacji z innymi danymi to nie ponowienie.
            await Expect(await asSubmitter.PostAsJsonAsync(submissions, request with { Amount = 123.45m }), HttpStatusCode.Conflict, "operation_payload_mismatch");
            await Expect(await asSubmitter.PostAsJsonAsync(submissions, request with { Method = DeclarationSubmissionMethod.AuthData }), HttpStatusCode.Conflict, "operation_payload_mismatch");
            await Expect(await asSubmitter.PostAsJsonAsync($"{root}/declarations/{declaration.Id + 1000}/submissions", request), HttpStatusCode.Conflict, "operation_payload_mismatch");
            await Expect(await asSubmitter.PostAsJsonAsync(submissions, Request()), HttpStatusCode.Conflict, "declaration_submission_blocked");
            Assert.Equal(1, await Count());
            var sent = $"{root}/declaration-submissions/{created.Id}";
            await Expect(await asReader.GetAsync(sent + "/init-upload"), HttpStatusCode.Forbidden, "company_access_denied");
            await Expect(await asSubmitter.GetAsync(sent + "/init-upload"), HttpStatusCode.OK);
            await Expect(await asReader.PostAsJsonAsync(sent + "/cancel", new DeclarationSubmissionCancelRequest(created.RowVersion)),
                HttpStatusCode.Forbidden, "company_access_denied");

            // Niedozwolone zmiany stanu: „Zakończ jako niewysłaną” tylko dla przerwanej wysyłki z numerem sesji; opis jest wymagany.
            await Expect(await asSubmitter.PostAsJsonAsync(sent + "/abandon", new DeclarationSubmissionAbandonRequest(created.RowVersion, "Sprawdzono w MF.")),
                HttpStatusCode.Conflict, "declaration_submission_state");
            await Expect(await asSubmitter.PostAsJsonAsync(sent + "/abandon", new DeclarationSubmissionAbandonRequest(created.RowVersion, "  ")),
                HttpStatusCode.BadRequest, "declaration_submission_note");

            // Wersja wiersza: nieaktualna — konflikt; aktualna — anulowanie; ponowne anulowanie — niedozwolony stan.
            await Expect(await asSubmitter.PostAsJsonAsync(sent + "/cancel", new DeclarationSubmissionCancelRequest(Convert.ToBase64String(new byte[8]))),
                HttpStatusCode.Conflict, "declaration_submission_changed");
            DeclarationSubmissionResponse cancelled;
            using (var response = await asSubmitter.PostAsJsonAsync(sent + "/cancel", new DeclarationSubmissionCancelRequest(created.RowVersion)))
            {
                Assert.Equal(HttpStatusCode.OK, response.StatusCode);
                cancelled = (await response.Content.ReadFromJsonAsync<DeclarationSubmissionResponse>())!;
            }
            Assert.Equal(DeclarationSubmissionStatus.Cancelled, cancelled.Status);
            await Expect(await asSubmitter.PostAsJsonAsync(sent + "/cancel", new DeclarationSubmissionCancelRequest(cancelled.RowVersion)),
                HttpStatusCode.Conflict, "declaration_submission_state");
            await Expect(await asSubmitter.PostAsJsonAsync(sent + "/signed", new DeclarationSignedRequest("podpisany.xml", Convert.ToBase64String([1, 2, 3]), cancelled.RowVersion)),
                HttpStatusCode.Conflict, "declaration_submission_state");

            // Wynik nieustalony: nowa wysyłka przerwana po otwarciu sesji (stan ustawiony wprost w bazie firmy — bez bramki MF).
            DeclarationSubmissionResponse second;
            using (var response = await asSubmitter.PostAsJsonAsync(submissions, Request()))
            {
                Assert.Equal(HttpStatusCode.Created, response.StatusCode);
                second = (await response.Content.ReadFromJsonAsync<DeclarationSubmissionResponse>())!;
            }
            var interrupted = $"{root}/declaration-submissions/{second.Id}";
            async Task<string> Interrupt(DateTimeOffset sessionExpires, DateTimeOffset nextAttempt)
            {
                await using (var data = Company())
                {
                    var row = await data.DeclarationSubmissions.SingleAsync(x => x.Id == second.Id);
                    (row.Status, row.ReferenceNumber, row.SessionExpiresAtUtc, row.NextAttemptAtUtc, row.Error) =
                        (DeclarationSubmissionStatus.Sending, "ref-fikcyjny", sessionExpires, nextAttempt, "Wynik nieustalony (test).");
                    await data.SaveChangesAsync();
                }
                using var list = await asSubmitter.GetAsync(submissions);
                return (await list.Content.ReadFromJsonAsync<DeclarationSubmissionResponse[]>())!.Single(x => x.Id == second.Id).RowVersion;
            }
            var now = DateTimeOffset.UtcNow;
            var version = await Interrupt(now.AddHours(1), now.AddMinutes(30));
            await Expect(await asSubmitter.PostAsJsonAsync(interrupted + "/cancel", new DeclarationSubmissionCancelRequest(version)),
                HttpStatusCode.Conflict, "declaration_submission_state");
            await Expect(await asSubmitter.PostAsJsonAsync(submissions, Request()), HttpStatusCode.Conflict, "declaration_submission_blocked");
            await Expect(await asSubmitter.PostAsJsonAsync(interrupted + "/abandon", new DeclarationSubmissionAbandonRequest(version, "Sprawdzono w MF.")),
                HttpStatusCode.Conflict, "declaration_submission_session_open");
            version = await Interrupt(now.AddMinutes(-5), now.AddMinutes(-1));
            await Expect(await asSubmitter.PostAsJsonAsync(interrupted + "/abandon", new DeclarationSubmissionAbandonRequest(version, "Sprawdzono w MF.")),
                HttpStatusCode.Conflict, "declaration_submission_busy");
            version = await Interrupt(now.AddMinutes(-5), now.AddMinutes(30));
            await Expect(await asReader.PostAsJsonAsync(interrupted + "/abandon", new DeclarationSubmissionAbandonRequest(version, "Sprawdzono w MF.")),
                HttpStatusCode.Forbidden, "company_access_denied");
            DeclarationSubmissionResponse abandoned;
            using (var response = await asSubmitter.PostAsJsonAsync(interrupted + "/abandon", new DeclarationSubmissionAbandonRequest(version, "Sprawdzono w MF.")))
            {
                Assert.Equal(HttpStatusCode.OK, response.StatusCode);
                abandoned = (await response.Content.ReadFromJsonAsync<DeclarationSubmissionResponse>())!;
            }
            Assert.Equal((DeclarationSubmissionStatus.Failed, "ref-fikcyjny"), (abandoned.Status, abandoned.ReferenceNumber));
            Assert.StartsWith("Zakończono ręcznie jako niewysłaną: Sprawdzono w MF. Wcześniej: Wynik nieustalony (test).", abandoned.Error);
            await Expect(await asSubmitter.PostAsJsonAsync(interrupted + "/abandon", new DeclarationSubmissionAbandonRequest(abandoned.RowVersion, "Ponownie.")),
                HttpStatusCode.Conflict, "declaration_submission_state");

            // Deklaracja nie zmieniła statusu (nic nie trafiło do MF); audyt ma każdą zmianę wysyłek; można zlecić nową wysyłkę.
            await using (var data = Company())
            {
                Assert.Equal(DeclarationStatus.Created, (await data.Declarations.AsNoTracking().SingleAsync(x => x.Id == declaration.Id)).Status);
                Assert.Equal(2, await data.DocumentChanges.AsNoTracking().CountAsync(x => x.RecordType == DeclarationSubmissionService.RecordType &&
                    (x.RecordId == created.Id || x.RecordId == second.Id) && x.Operation == "Update"));
            }
            // Przegląd 98c977d, R14: treść niezgodna ze skrótem (tej samej długości) nie jest pokazywana ani wysyłana.
            var original = Encoding.UTF8.GetBytes(DeclarationSqlTests.Jpk);
            async Task Overwrite(byte[] content)
            {
                await using var connection = new Microsoft.Data.SqlClient.SqlConnection(Local + ";Database=" + fileStore);
                await connection.OpenAsync();
                await using var command = new Microsoft.Data.SqlClient.SqlCommand("""
                    DISABLE TRIGGER files.TR_Files_Immutable ON files.Files;
                    UPDATE files.Files SET Content = @content WHERE Sha256 = @sha;
                    ENABLE TRIGGER files.TR_Files_Immutable ON files.Files;
                    """, connection);
                command.Parameters.AddWithValue("@content", content);
                command.Parameters.AddWithValue("@sha", System.Security.Cryptography.SHA256.HashData(original));
                await command.ExecuteNonQueryAsync();
            }
            var file = $"{root}/declarations/{declaration.Id}/files/{DeclarationFileKinds.Xml}";
            await Expect(await asReader.GetAsync(file), HttpStatusCode.OK);
            var before = await Count();
            await Overwrite([.. original[..^1], (byte)(original[^1] ^ 1)]);
            await Expect(await asReader.GetAsync(file), HttpStatusCode.Conflict, "file_store_corrupt");
            await Expect(await asSubmitter.PostAsJsonAsync(submissions, Request()), HttpStatusCode.Conflict, "file_store_corrupt");
            Assert.Equal(before, await Count());
            await Overwrite(original);
            await Expect(await asReader.GetAsync(file), HttpStatusCode.OK);
            await Expect(await asSubmitter.PostAsJsonAsync(submissions, Request()), HttpStatusCode.Created);
        }
        finally
        {
            await DeclarationSqlTests.DropFileStore(fileStore, provision.CompanyId);
            await DropOwned(provision);
        }
    }
}
