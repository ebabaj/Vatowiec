using System.Text;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Vatowiec.Core.Application;
using Vatowiec.Core.Domain;
using Vatowiec.Core.Infrastructure.Integrations;
using Vatowiec.Core.Infrastructure.Operations;
using Vatowiec.Core.Infrastructure.Persistence;
using Vatowiec.Core.Infrastructure.Persistence.Files;
using Vatowiec.SharedContracts;
using static Vatowiec.Tests.CompanyProvisioningSqlTests;

namespace Vatowiec.Tests;

// ADR-076: wysyłka deklaracji przez usługę Operations na atrapie bramki JPK (bez połączeń z MF), dane fikcyjne.
// Tworzy własną firmę i jej bazę plików na localhost\SQLEXPRESS i usuwa je po teście; zmiany w Vatowiec_System są wycofywane.
[Collection("LocalSql")]
[Trait("Category", "SqlIntegration")]
public sealed class JpkSubmissionSqlTests
{
    [ProvisioningSqlFact]
    public async Task SignedSubmission_IsSent_TestKeepsDeclaration_ProductionRecoversWithoutSecondSession()
    {
        await using var tx = await PreservedSystemTransaction.Open(); using var app = App(tx);
        using var scope = app.Services.CreateScope();
        var admin = await Account(scope.ServiceProvider, true, "Fixture!1a-" + Guid.NewGuid().ToString("N"));
        var clock = new MutableClock(DateTimeOffset.UtcNow);
        CompanyOperation provision;
        await using (var db = tx.Context())
            (provision, _) = await new CompanyOperationRequests(db, clock).RequestProvision(new(admin.Id, admin.UserName!),
                Guid.NewGuid(), "Firma fikcyjna wysyłki " + Guid.NewGuid().ToString("N")[..8], "LocalWindows", Server, default);
        var fileStore = CompanyDatabaseNames.FileStore(provision.DatabaseName, DeclarationSqlTests.JpkYear);
        try
        {
            await using (var db = tx.Context()) Assert.True(await Executor(db, clock, "worker").RunNext(default));
            CompanyDbContext Company() => new(
                new DbContextOptionsBuilder<CompanyDbContext>().UseSqlServer(Local + ";Database=" + provision.DatabaseName).Options,
                new CompanyContext(provision.CompanyId));
            var actor = new DeclarationActor(admin.Id, Guid.NewGuid(), admin.UserName!, "test");
            async Task<T> Use<T>(Func<CompanyDbContext, CompanyFileStorage, Task<T>> action)
            {
                await using var db = tx.Context();
                await using var data = Company();
                return await action(data, new CompanyFileStorage(data, db, provision.CompanyId, clock));
            }
            Task<T> Submissions<T>(Func<DeclarationSubmissionService, Task<T>> action) =>
                Use((data, files) => action(new DeclarationSubmissionService(data, files, clock)));
            Task<DeclarationResponse> Add() => Use(async (data, files) => (await new DeclarationService(data, files, clock).Add(new DeclarationAddRequest(
                Guid.NewGuid(), "JPK.xml", Convert.ToBase64String(Encoding.UTF8.GetBytes(DeclarationSqlTests.Jpk)), null, null, false, null, null, null), actor, default)).Result);
            await Assert.ThrowsAsync<FileStorePendingException>(Add);
            await using (var db = tx.Context()) Assert.True(await Executor(db, clock, "worker").RunNext(default));
            var declaration = await Add();

            using var signer = JpkGatewayPackageTests.Certificate("CN=Podpis fikcyjny");
            async Task<DeclarationSubmissionResponse> Signed(string environment)
            {
                var created = (await Submissions(s => s.Create(declaration.Id, new DeclarationSubmissionRequest(Guid.NewGuid(),
                    DeclarationSubmissionMethod.Signature, null, environment == JpkGatewayEnvironment.Production), environment, actor, default))).Result;
                Assert.Equal(DeclarationSubmissionStatus.ToSign, created.Status);
                var file = await Submissions(s => s.InitUploadFile(created.Id, default));
                var signed = JpkGatewayPackageTests.SignEnveloped(Convert.FromBase64String(file.ContentBase64), signer);
                return await Submissions(s => s.Sign(created.Id, new DeclarationSignedRequest("podpisany.xml", Convert.ToBase64String(signed), created.RowVersion), actor, default));
            }

            var statuses = new Queue<JpkGatewayStatus>();
            var sessions = 0;
            var sent = new List<(string Environment, string File, byte[] Content)>();
            var finished = new List<string>();
            var failPut = false;
            byte[]? lastMetadata = null;
            var gateway = new FakeGateway(_ => statuses.Dequeue())
            {
                Init = (environment, metadata, validate) =>
                {
                    lastMetadata = metadata;
                    Assert.True(validate); // podpis — na TEST bramka ma go sprawdzić
                    var reference = "ref" + ++sessions;
                    System.Xml.Linq.XNamespace m = JpkGatewayFiles.Namespace;
                    var parts = System.Xml.Linq.XDocument.Load(new MemoryStream(metadata)).Descendants(m + "FileSignature").Select(x => (string)x.Element(m + "FileName")!).ToArray();
                    return new(reference, 900, [.. parts.Select(p => new JpkUploadTarget("blob-" + p, p, "https://taxdocumentstorage01tst.blob.core.windows.net/x?sig=1", "PUT", []))]);
                },
                Put = (environment, target, content) =>
                {
                    if (failPut) { failPut = false; throw new JpkGatewayException("Magazyn bramki JPK niedostępny przy wysyłaniu części."); }
                    sent.Add((environment, target.FileName, content));
                },
                Finish = (environment, reference, blobs) => finished.Add(reference)
            };
            async Task<int> Run()
            {
                await using var db = tx.Context();
                var registration = await db.CompanyDatabases.AsNoTracking().SingleAsync(x => x.CompanyId == provision.CompanyId);
                var configuration = new ConfigurationBuilder().AddInMemoryCollection(new Dictionary<string, string?> { ["OperationsConnections:LocalWindows"] = Local }).Build();
                var service = new Vatowiec.Operations.JpkSubmissionService(db, new Vatowiec.Operations.OperationsConnections(configuration,
                    new Microsoft.Extensions.Hosting.Internal.HostingEnvironment { EnvironmentName = "Development" }), gateway, clock, configuration,
                    Microsoft.Extensions.Logging.Abstractions.NullLogger<Vatowiec.Operations.JpkSubmissionService>.Instance)
                { CompanyFactory = _ => Company() };
                return await service.RunCompany(registration, Guid.NewGuid(), default);
            }
            async Task<DeclarationSubmission> Submission(int id)
            {
                await using var data = Company();
                return await data.DeclarationSubmissions.AsNoTracking().SingleAsync(x => x.Id == id);
            }
            async Task<Declaration> Declaration()
            {
                await using var data = Company();
                return await data.Declarations.AsNoTracking().SingleAsync(x => x.Id == declaration.Id);
            }

            // TEST: plik oczekujący na podpis nie jest wysyłany; po podpisie — sesja, części, FinishUpload.
            var unsigned = (await Submissions(s => s.Create(declaration.Id, new DeclarationSubmissionRequest(Guid.NewGuid(),
                DeclarationSubmissionMethod.Signature, null, false), JpkGatewayEnvironment.Test, actor, default))).Result;
            Assert.Equal(0, await Run());
            await Submissions(s => s.Cancel(unsigned.Id, new DeclarationSubmissionCancelRequest(unsigned.RowVersion), actor, default));
            var test = await Signed(JpkGatewayEnvironment.Test);
            Assert.Equal(DeclarationSubmissionStatus.Ready, test.Status);
            Assert.Equal(1, await Run());
            var row = await Submission(test.Id);
            Assert.Equal((DeclarationSubmissionStatus.Sent, "ref1", 1), (row.Status, row.ReferenceNumber, row.Attempts));
            Assert.Equal(row.SignedInitUpload, lastMetadata); // podpisany plik bajt w bajt
            Assert.Equal(row.PartCount, sent.Count);
            Assert.All(sent, x => Assert.Equal(JpkGatewayEnvironment.Test, x.Environment));
            Assert.Equal(["ref1"], finished);
            Assert.Equal(0, await Use((data, _) => data.DeclarationSubmissionParts.CountAsync())); // części usunięte po wysłaniu
            var unchanged = await Declaration();
            Assert.Equal((DeclarationStatus.Created, (string?)null), (unchanged.Status, unchanged.ReferenceNumber)); // TEST nie zmienia deklaracji

            // TEST: status w samej wysyłce, do kodu końcowego.
            statuses.Enqueue(new(200, "Przetwarzanie dokumentu zakończone poprawnie. Wygenerowano UPO", null, null, null));
            Assert.Equal(1, await Run());
            Assert.Equal(200, (await Submission(test.Id)).GatewayStatusCode);
            clock.Advance(TimeSpan.FromMinutes(5));
            Assert.Equal(0, await Run());

            // PRODUKCJA: przerwa przy wysyłaniu części — numer sesji zapisany; po przerwie Status (120) kończy wysyłkę
            // bez drugiej sesji, a deklaracja dostaje numer referencyjny i status „Wysłany”.
            var production = await Signed(JpkGatewayEnvironment.Production);
            failPut = true;
            Assert.Equal(1, await Run());
            row = await Submission(production.Id);
            Assert.Equal((DeclarationSubmissionStatus.Sending, "ref2"), (row.Status, row.ReferenceNumber));
            Assert.NotNull(row.Error);
            Assert.Equal(0, await Run()); // ponowienie dopiero po przerwie
            clock.Advance(TimeSpan.FromMinutes(2));
            statuses.Enqueue(new(120, "Sesja została poprawnie zakończona. Trwa weryfikacja dokumentu", null, null, null));
            Assert.Equal(1, await Run());
            Assert.Equal(2, sessions);
            row = await Submission(production.Id);
            Assert.Equal((DeclarationSubmissionStatus.Sent, 120, (string?)null), (row.Status, row.GatewayStatusCode, row.Error));
            var submitted = await Declaration();
            Assert.Equal((DeclarationStatus.Sent, "ref2", JpkGatewayEnvironment.Production), (submitted.Status, submitted.ReferenceNumber, submitted.GatewayEnvironment));
            await using (var data = Company())
                Assert.True(await data.DocumentChanges.AnyAsync(x => x.RecordType == "Declaration" && x.RecordId == declaration.Id &&
                    x.ActorId == Vatowiec.Operations.JpkGatewaySyncService.ActorId));

            // PRODUKCJA po wysłaniu jest zablokowana; TEST — odrzucenie bramki kończy wysyłkę z komunikatem MF.
            await Assert.ThrowsAsync<DeclarationException>(() => Signed(JpkGatewayEnvironment.Production));
            var rejected = await Signed(JpkGatewayEnvironment.Test);
            var normalInit = gateway.Init;
            gateway.Init = (_, _, _) => throw new JpkGatewayRejectedException(130, "Bramka MF (InitUploadSigned): kod 130 — błąd weryfikacji podpisu");
            Assert.Equal(1, await Run());
            row = await Submission(rejected.Id);
            Assert.Equal(DeclarationSubmissionStatus.Failed, row.Status);
            Assert.Contains("kod 130", row.Error);
            Assert.Equal(0, await Use((data, _) => data.DeclarationSubmissionParts.CountAsync()));

            // Stabilizacja 2 (scenariusze 3, 4, 12): TEST po wysłaniu — odrzucenie zapytania o status zapisane przy wysyłce
            // (bez zmiany kodu MF), niedostępność bramki — odroczenie z opisem, bez nowej sesji.
            gateway.Init = normalInit;
            var test3 = await Signed(JpkGatewayEnvironment.Test);
            Assert.Equal(1, await Run());
            Assert.Equal((DeclarationSubmissionStatus.Sent, "ref3"), ((await Submission(test3.Id)).Status, (await Submission(test3.Id)).ReferenceNumber));
            gateway.StatusError = _ => new JpkGatewayRejectedException(null, "Bramka MF odrzuciła zapytanie o status tego numeru referencyjnego (HTTP 400).");
            Assert.Equal(1, await Run());
            row = await Submission(test3.Id);
            Assert.Equal((DeclarationSubmissionStatus.Sent, (int?)null, clock.GetUtcNow()), (row.Status, row.GatewayStatusCode, row.GatewayCheckedAtUtc));
            Assert.Contains("HTTP 400", row.GatewayStatusText);
            clock.Advance(TimeSpan.FromMinutes(5));
            gateway.StatusError = _ => new JpkGatewayException("Bramka JPK: HTTP 500.");
            Assert.Equal(0, await Run());
            row = await Submission(test3.Id);
            Assert.Equal((DeclarationSubmissionStatus.Sent, "Bramka JPK: HTTP 500.", clock.GetUtcNow()), (row.Status, row.Error, row.GatewayCheckedAtUtc));

            // Przerwana wysyłka z numerem sesji, a bramka odrzuca pytanie o tę sesję: wynik nieustalony — bez nowej sesji
            // (ryzyko podwójnej wysyłki), opis dla użytkownika i ponowne sprawdzenie dopiero po godzinie.
            gateway.StatusError = null;
            var interrupted = await Signed(JpkGatewayEnvironment.Test);
            failPut = true;
            await Run();
            row = await Submission(interrupted.Id);
            Assert.Equal((DeclarationSubmissionStatus.Sending, "ref4"), (row.Status, row.ReferenceNumber));
            clock.Advance(TimeSpan.FromMinutes(3));
            gateway.StatusError = reference => reference == "ref4" ? new JpkGatewayRejectedException(null, "Bramka MF odrzuciła zapytanie o status tego numeru referencyjnego (HTTP 400).") : null;
            statuses.Enqueue(new(120, "Trwa weryfikacja dokumentu", null, null, null)); // dla test3 (TEST, ponowne sprawdzenie)
            await Run();
            row = await Submission(interrupted.Id);
            Assert.Equal((DeclarationSubmissionStatus.Sending, "ref4", 4), (row.Status, row.ReferenceNumber, sessions));
            Assert.Contains("nie jest ustalony", row.Error);
            Assert.Equal(clock.GetUtcNow().AddHours(1), row.NextAttemptAtUtc);

            // Decyzja właściciela 2026-12-12: zakończenie jako niewysłanej — nie przy otwartej sesji MF, z opisem ustalenia,
            // nie w trakcie sprawdzania przez usługę; potem nowa wysyłka jest dozwolona.
            Task<DeclarationSubmissionResponse> Abandon(string? note) => Submissions(async s => await
                s.Abandon(interrupted.Id, new DeclarationSubmissionAbandonRequest(Convert.ToBase64String((await Submission(interrupted.Id)).RowVersion), note), actor, default));
            Assert.Equal("declaration_submission_session_open", (await Assert.ThrowsAsync<DeclarationException>(() => Abandon("sprawdzono"))).Code);
            clock.Advance(TimeSpan.FromMinutes(30));
            statuses.Enqueue(new(120, "Trwa weryfikacja dokumentu", null, null, null));
            await Run();
            Assert.Equal((DeclarationSubmissionStatus.Sending, 4), ((await Submission(interrupted.Id)).Status, sessions));
            Assert.Equal("declaration_submission_note", (await Assert.ThrowsAsync<DeclarationException>(() => Abandon("  "))).Code);
            clock.Advance(TimeSpan.FromMinutes(31)); // termin sprawdzenia minął — usługa może je właśnie wykonywać
            Assert.Equal("declaration_submission_busy", (await Assert.ThrowsAsync<DeclarationException>(() => Abandon("sprawdzono"))).Code);
            statuses.Enqueue(new(120, "Trwa weryfikacja dokumentu", null, null, null));
            await Run();
            var abandoned = await Abandon("Infolinia KAS: deklaracja nie wpłynęła");
            Assert.Equal((DeclarationSubmissionStatus.Failed, "ref4"), (abandoned.Status, abandoned.ReferenceNumber));
            Assert.StartsWith("Zakończono ręcznie jako niewysłaną: Infolinia KAS: deklaracja nie wpłynęła Wcześniej: Wynik poprzedniej", abandoned.Error);
            Assert.Equal(0, await Use((data, _) => data.DeclarationSubmissionParts.CountAsync(x => x.SubmissionId == interrupted.Id)));
            await using (var data = Company())
                Assert.True(await data.DocumentChanges.AnyAsync(x => x.RecordType == DeclarationSubmissionService.RecordType &&
                    x.RecordId == interrupted.Id && x.ActorId == actor.Id && x.AfterJson!.Contains("Failed")));
            Assert.Equal("declaration_submission_state", (await Assert.ThrowsAsync<DeclarationException>(() => Abandon("ponownie"))).Code);
            var last = await Signed(JpkGatewayEnvironment.Test);
            Assert.Equal(DeclarationSubmissionStatus.Ready, last.Status); // nowa wysyłka dozwolona

            // Przegląd 2026-12-24, A6: odmowa FinishUpload bez kodu (HTTP 400) — plik mógł dotrzeć, więc wynik ustala dopiero Status.
            var opened = sessions;
            gateway.Finish = (_, _, _) => throw new JpkGatewayRejectedException(null, "Bramka MF (FinishUpload): HTTP 400");
            statuses.Enqueue(new(120, "Trwa weryfikacja dokumentu", null, null, null)); // interrupted albo test3 — wcześniejsze wysyłki TEST
            statuses.Enqueue(new(120, "Trwa weryfikacja dokumentu", null, null, null));
            await Run();
            row = await Submission(last.Id);
            Assert.Equal((DeclarationSubmissionStatus.Sending, "ref" + (opened + 1)), (row.Status, row.ReferenceNumber));
            Assert.NotNull(row.NextAttemptAtUtc);
        }
        finally
        {
            await DeclarationSqlTests.DropFileStore(fileStore, provision.CompanyId);
            await DropOwned(provision);
        }
    }

    internal sealed class FakeGateway(Func<string, JpkGatewayStatus> reply) : IJpkGatewayClient
    {
        public Func<string, byte[], bool, JpkUploadSession>? Init { get; set; }
        public Action<string, JpkUploadTarget, byte[]>? Put { get; set; }
        public Action<string, string, IReadOnlyList<string>>? Finish { get; set; }

        // Stabilizacja 2: błąd metody Status (odrzucenie zapytania, niedostępność bramki).
        public Func<string, Exception?>? StatusError { get; set; }

        public Task<JpkGatewayStatus> Status(string environment, string referenceNumber, CancellationToken ct) =>
            StatusError?.Invoke(referenceNumber) is { } error ? Task.FromException<JpkGatewayStatus>(error) : Task.FromResult(reply(referenceNumber));

        public Task<JpkUploadSession> InitUploadSigned(string environment, byte[] metadata, bool validateSignature, CancellationToken ct) =>
            Task.FromResult((Init ?? throw new InvalidOperationException("Atrapa: brak InitUploadSigned."))(environment, metadata, validateSignature));

        public Task PutBlob(string environment, JpkUploadTarget target, byte[] content, string md5Base64, CancellationToken ct)
        {
            (Put ?? throw new InvalidOperationException("Atrapa: brak Put Blob."))(environment, target, content);
            return Task.CompletedTask;
        }

        public Task FinishUpload(string environment, string referenceNumber, IReadOnlyList<string> blobNames, CancellationToken ct)
        {
            (Finish ?? throw new InvalidOperationException("Atrapa: brak FinishUpload."))(environment, referenceNumber, blobNames);
            return Task.CompletedTask;
        }
    }
}
