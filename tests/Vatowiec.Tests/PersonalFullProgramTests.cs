using System.Diagnostics;
using System.IO.Pipes;
using System.Runtime.Versioning;
using System.Text.Json;
using Microsoft.Data.SqlClient;
using Microsoft.EntityFrameworkCore;
using Vatowiec.Core.Infrastructure.Personal;
using Vatowiec.Core.Infrastructure.Persistence;
using Vatowiec.Desktop.Services;
using Vatowiec.SharedContracts;

namespace Vatowiec.Tests;

// ADR-091: instalacja na jednym komputerze jest pełnym programem — z usługą Operations, wieloma firmami, kopiami
// i aktualizacją danych starszej wersji. Prawdziwy serwer i LocalDB, wyłącznie nowe katalogi i instancje testowe.
[Collection("LocalSql")]
[SupportedOSPlatform("windows")]
public sealed class PersonalFullProgramTests
{
    [PersonalLocalDbFact]
    public Task CompaniesBackupsRestoreDeleteAndFileStoreWorkOnOneComputer() => Isolated(async root =>
    {
        PersonalDatabaseTarget target; int operationsProcess;
        using (var backend = new PersonalBackend(root))
        {
            var input = PersonalSetupTests.Input("a"); input.Nip = "5260250274";
            var created = await backend.Send(input); Assert.True(created.Success, created.Message);
            var ready = await backend.Send(new() { Operation = "serve" }); Assert.True(ready.Success, ready.Message);
            target = new(backend.Connection!.InstallationId);
            using var api = backend.Connect(ready.ApiAddress!); await api.Login("wizard.fixture", "a");
            var first = Assert.Single(await api.Companies()).CompanyId;
            // Własna firma (kontrahent 0) ma nazwę i NIP z kreatora — bez nich dokument i JPK nie mają danych firmy.
            var own = await api.Contractor(first, 0);
            Assert.Equal("Firma fikcyjna kreatora", own.Name); Assert.Equal("5260250274", own.TaxId);

            var profile = Assert.Single(await api.ServerProfiles());
            await Done(api, await api.ProvisionCompany(new(Guid.NewGuid(), "Druga fikcyjna firma", profile.Key)));
            var second = Assert.Single(await api.Companies(), x => x.CompanyId != first).CompanyId;
            var contractor = await api.SaveContractor(second, new ContractorWriteRequest(0, "PRZED", "Kontrahent sprzed kopii", "PL", true, OperationId: Guid.NewGuid()), true);
            operationsProcess = Assert.Single(await OperationsOf(backend.ProcessId));

            // Baza plików roku powstaje tak samo jak w sieci; pliki baz są w katalogu danych programu, nie w katalogu domowym.
            await using (var company = Company(target, second, "Vatowiec_Druga_fikcyjna_firma"))
            await using (var system = System(target))
            {
                var storage = new Core.Infrastructure.Persistence.Files.CompanyFileStorage(company, system, second, TimeProvider.System);
                var actor = new Core.Infrastructure.Persistence.Files.FileActor(Guid.NewGuid(), (await system.InstallationIdentities.SingleAsync()).Id, "Test");
                await Assert.ThrowsAsync<Core.Infrastructure.Persistence.Files.FileStorePendingException>(() => storage.Put(2026, [1, 2, 3], "a.xml", "application/xml", actor, default));
                await Done(api, (await api.CompanyOperations(0)).First(x => x.CompanyId == second && x.Kind == "FileStore"));
                await storage.Put(2026, [1, 2, 3], "a.xml", "application/xml", actor, default);
            }
            Assert.True(File.Exists(Path.Combine(root, "SqlData", "Vatowiec_Druga_fikcyjna_firma.mdf")));
            Assert.True(File.Exists(Path.Combine(root, "SqlData", "Vatowiec_Druga_fikcyjna_firma_Pliki_2026.mdf")));

            foreach (var company in new[] { first, second })
                await Done(api, await api.RequestCompanyBackup(company, new(Guid.NewGuid())));
            var backup = Assert.Single((await api.CompanyBackups(second)).Backups);
            Assert.Equal(2, Directory.GetFiles(Path.Combine(root, "Backups"), "*Druga_fikcyjna_firma*.bak", SearchOption.AllDirectories).Length);

            await api.SaveContractor(second, new ContractorWriteRequest(0, "PO", "Kontrahent po kopii", "PL", true, OperationId: Guid.NewGuid()), true);
            await Done(api, await api.RestoreCompany(new(Guid.NewGuid(), "Backup", backup.Id, second, null, true)));
            Assert.Equal(contractor.Name, (await api.Contractor(second, contractor.Id)).Name);
            Assert.Empty(await api.SearchContractors(second, new("Kontrahent po kopii"), default));

            // Pierwszą firmę można usunąć jak każdą inną — program nadal się uruchamia (niżej).
            var delete = await api.DeleteCompany(new(Guid.NewGuid(), first, true, false));
            await Until(async () => (await api.DeletedCompanies()).Any(x => x.CompanyId == first), $"usunięcie firmy ({delete.Id})");
            Assert.Equal(second, Assert.Single(await api.Companies()).CompanyId);

            // Klucz tokenów KSeF publikuje usługa Operations — bez niej nie da się zapisać tokenu.
            await using (var system = System(target)) Assert.NotEmpty(await system.ServiceKeys.ToArrayAsync());
            await api.Logout();
            Assert.True(await backend.ShutdownAsync());
        }
        Assert.DoesNotContain(Process.GetProcessesByName("Vatowiec.Operations"), x => x.Id == operationsProcess); // kończy się z programem
        using (var backend = new PersonalBackend(root))
        {
            Assert.True((await backend.Send(new())).Complete);
            var ready = await backend.Send(new() { Operation = "serve" }); Assert.True(ready.Success, ready.Message);
            using var api = backend.Connect(ready.ApiAddress!); await api.Login("wizard.fixture", "a");
            Assert.Single(await api.Companies()); await api.Logout();
        }
    });

    // Procedura z docs/personal-windows-installation.md: komplet plików kopii wgrany do „_import” programu na innym komputerze
    // (tu: druga, osobna instalacja z tymczasową firmą) przywraca firmę razem z jej plikami, a tymczasową firmę da się usunąć.
    [PersonalLocalDbFact]
    public Task BackupMovedToAnotherComputerIsRestoredThere() => Isolated(oldRoot => Isolated(async newRoot =>
    {
        Guid moved; ContractorResponse contractor;
        using (var backend = new PersonalBackend(oldRoot))
        {
            Assert.True((await backend.Send(PersonalSetupTests.Input("a"))).Success);
            var ready = await backend.Send(new() { Operation = "serve" }); Assert.True(ready.Success, ready.Message);
            using var api = backend.Connect(ready.ApiAddress!); await api.Login("wizard.fixture", "a");
            moved = Assert.Single(await api.Companies()).CompanyId;
            contractor = await api.SaveContractor(moved, new ContractorWriteRequest(0, "PRZENIESIONY", "Kontrahent z kopii", "PL", true, OperationId: Guid.NewGuid()), true);
            var target = new PersonalDatabaseTarget(backend.Connection!.InstallationId);
            await using (var company = Company(target, moved, PersonalSetupTests.FixtureDatabase))
            await using (var system = System(target))
            {
                var storage = new Core.Infrastructure.Persistence.Files.CompanyFileStorage(company, system, moved, TimeProvider.System);
                var actor = new Core.Infrastructure.Persistence.Files.FileActor(Guid.NewGuid(), (await system.InstallationIdentities.SingleAsync()).Id, "Test");
                await Assert.ThrowsAsync<Core.Infrastructure.Persistence.Files.FileStorePendingException>(() => storage.Put(2026, [1, 2, 3], "a.xml", "application/xml", actor, default));
                await Done(api, (await api.CompanyOperations(0)).First(x => x.Kind == "FileStore"));
                await storage.Put(2026, [1, 2, 3], "a.xml", "application/xml", actor, default);
            }
            await Done(api, await api.RequestCompanyBackup(moved, new(Guid.NewGuid())));
            await api.Logout(); Assert.True(await backend.ShutdownAsync());
        }
        // To, co ekran opisuje jako kompletną kopię: .bak, .manifest.json i _Pliki_RRRR.bak o wspólnym początku nazwy.
        var folder = new LocalBackups(Path.Combine(oldRoot, PersonalLocalPaths.BackupFolderName)).FolderOf(moved);
        var files = Directory.GetFiles(folder).Select(x => Path.GetFileName(x)!).Order(StringComparer.Ordinal).ToArray();
        var manifest = Assert.Single(files, x => x.EndsWith(".manifest.json", StringComparison.Ordinal));
        var name = manifest[..^".manifest.json".Length];
        Assert.Equal(new[] { name + ".bak", manifest, name + "_Pliki_2026.bak" }.Order(StringComparer.Ordinal), files);

        using (var backend = new PersonalBackend(newRoot))
        {
            Assert.True((await backend.Send(PersonalSetupTests.Input("a", "Tymczasowa"))).Success);
            var import = new LocalBackups(Path.Combine(newRoot, PersonalLocalPaths.BackupFolderName)).ImportFolder();
            foreach (var file in files) File.Copy(Path.Combine(folder, file), Path.Combine(import, file));
            var ready = await backend.Send(new() { Operation = "serve" }); Assert.True(ready.Success, ready.Message);
            using var api = backend.Connect(ready.ApiAddress!); await api.Login("wizard.fixture", "a");
            var temporary = Assert.Single(await api.Companies()).CompanyId;
            RestoreSourceResponse? source = null;
            await Until(async () => (source = (await api.RestoreSources()).SingleOrDefault(x => x.Source == "Import")) != null, "lista kopii");
            Assert.Equal((moved, false), (source!.CompanyId, source.CompanyExists));
            await Done(api, await api.RestoreCompany(new(Guid.NewGuid(), "Import", null, null, source.FileName, false)));
            Assert.Equal(contractor.Name, (await api.Contractor(moved, contractor.Id)).Name);
            Assert.Single(Directory.GetFiles(Path.Combine(newRoot, "SqlData"), "*_Pliki_2026*.mdf"));
            await api.DeleteCompany(new(Guid.NewGuid(), temporary, true, false));
            await Until(async () => (await api.DeletedCompanies()).Any(x => x.CompanyId == temporary), "usunięcie firmy tymczasowej");
            Assert.Equal(moved, Assert.Single(await api.Companies()).CompanyId);
            await api.Logout();
        }
    }));

    // Instalacja założona opublikowanym wydaniem 0.1.1-preview (jego prawdziwy serwer) otwiera się w bieżącym programie z danymi.
    [PersonalLocalDbFact]
    public Task DataOfThePublishedPreviewAreBackedUpAndUpdated() => Isolated(async root =>
    {
        await CreateWithPublishedPreview(root);
        PersonalDatabaseTarget target; Guid company;
        using (var backend = new PersonalBackend(root))
        {
            var status = await backend.Send(new()); Assert.True(status.Success, status.Message); Assert.True(status.Complete);
            var stages = new List<string>();
            var ready = await backend.Send(new() { Operation = "serve" }, x => stages.Add(x.Stage)); Assert.True(ready.Success, ready.Message);
            Assert.Contains("update", stages);
            target = new(backend.Connection!.InstallationId);
            using var api = backend.Connect(ready.ApiAddress!); await api.Login("wizard.fixture", "a");
            company = Assert.Single(await api.Companies()).CompanyId;
            Assert.Equal("Firma fikcyjna kreatora", (await api.Profile(company)).Name);
            await Done(api, await api.RequestCompanyBackup(company, new(Guid.NewGuid())));
            await api.Logout();
        }
        Assert.Equal(2, Directory.GetFiles(Path.Combine(root, "Backups", "_aktualizacja"), "*.bak", SearchOption.AllDirectories).Length);
        await using (var system = System(target))
            Assert.Equal(PersonalSetupTests.FixtureDatabase, (await system.CompanyDatabases.SingleAsync()).DatabaseName);
        using (var backend = new PersonalBackend(root))
        {
            var stages = new List<string>();
            Assert.True((await backend.Send(new() { Operation = "serve" }, x => stages.Add(x.Stage))).Success);
            Assert.DoesNotContain("update", stages); // Druga praca: nic do zmiany, bez kolejnej kopii.
        }
    });

    // Sprzątanie także po nieudanej próbie, na każdym jej etapie; jego błąd nie przesłania wtedy błędu testu.
    internal static async Task Isolated(Func<string, Task> test)
    {
        var root = PersonalSetupTests.NewRoot(); var passed = false;
        try { await test(root); passed = true; }
        finally
        {
            try { await Clean(root); }
            catch (Exception) when (!passed) { }
        }
    }

    // Weryfikacja przeglądu 98c977d, R31: próba przerwana zaraz po założeniu instalacji i przed nim nie zostawia instancji ani katalogu.
    [PersonalLocalDbFact]
    public async Task FailedTestLeavesNoInstanceAndNoDirectory()
    {
        string root = ""; PersonalDatabaseTarget? target = null;
        await Assert.ThrowsAsync<InvalidOperationException>(() => Isolated(async path =>
        {
            root = path;
            using (var setup = new PersonalInstallation(path))
            {
                target = setup.Target;
                // Błąd już po utworzeniu instancji (pierwszy etap), zanim instalacja jest gotowa.
                await setup.Initialize(PersonalSetupTests.Input(), async status =>
                {
                    if (status.Stage == "instance") return;
                    Assert.Contains(target.Instance, await PersonalInstallation.LocalDb("info"));
                    throw new InvalidOperationException("Celowy błąd próby.");
                });
            }
        }));
        Assert.False(Directory.Exists(root));
        Assert.DoesNotContain(target!.Instance, await PersonalInstallation.LocalDb("info"));
        await Assert.ThrowsAsync<InvalidOperationException>(() => Isolated(path =>
        {
            root = path;
            using (new PersonalInstallation(path)) throw new InvalidOperationException("Celowy błąd próby.");
        }));
        Assert.False(Directory.Exists(root));
    }

    // Usługa Operations tej instalacji to proces potomny jej serwera. Po samej nazwie trafiłby się też proces instalacji sieciowej.
    private static async Task<int[]> OperationsOf(int serverProcess)
    {
        var start = new ProcessStartInfo("powershell.exe") { UseShellExecute = false, CreateNoWindow = true, RedirectStandardOutput = true };
        foreach (var argument in new[] { "-NoProfile", "-NonInteractive", "-Command",
                     $"(Get-CimInstance Win32_Process -Filter \"ParentProcessId={serverProcess} AND Name='Vatowiec.Operations.exe'\").ProcessId" }) start.ArgumentList.Add(argument);
        using var process = Process.Start(start)!;
        var text = await process.StandardOutput.ReadToEndAsync();
        await process.WaitForExitAsync();
        return [.. text.Split((char[])['\r', '\n', ' '], StringSplitOptions.RemoveEmptyEntries).Select(int.Parse)];
    }

    private static async Task CreateWithPublishedPreview(string root)
    {
        var directory = new DirectoryInfo(AppContext.BaseDirectory);
        while (directory != null && !File.Exists(Path.Combine(directory.FullName, "AGENTS.md"))) directory = directory.Parent;
        var server = Path.Combine(directory!.FullName, "artifacts", "personal-releases", "0.1.1-preview", "publish", "Server", "Vatowiec.Api.exe");
        Assert.True(File.Exists(server), "Próba wymaga zachowanych plików wydania 0.1.1-preview.");
        using var input = new AnonymousPipeServerStream(PipeDirection.In, HandleInheritability.Inheritable);
        using var output = new AnonymousPipeServerStream(PipeDirection.Out, HandleInheritability.Inheritable);
        var start = new ProcessStartInfo(server) { UseShellExecute = false, CreateNoWindow = true };
        foreach (var argument in new[] { "--personal-worker", output.GetClientHandleAsString(), input.GetClientHandleAsString() }) start.ArgumentList.Add(argument);
        using var worker = Process.Start(start)!;
        output.DisposeLocalCopyOfClientHandle(); input.DisposeLocalCopyOfClientHandle();
        using (var reader = new StreamReader(input))
        using (var writer = new StreamWriter(output) { AutoFlush = true })
        {
            await writer.WriteLineAsync(JsonSerializer.Serialize(root));
            await writer.WriteLineAsync(JsonSerializer.Serialize(PersonalSetupTests.Input("a")));
            PersonalSetupStatus status;
            do status = JsonSerializer.Deserialize<PersonalSetupStatus>(await reader.ReadLineAsync().WaitAsync(TimeSpan.FromMinutes(3)) ?? throw new IOException())!;
            while (!status.Final);
            Assert.True(status.Complete, status.Message);
        }
        await worker.WaitForExitAsync().WaitAsync(TimeSpan.FromMinutes(1));
    }

    private static async Task Done(IVatowiecApiClient api, CompanyOperationResponse operation)
    {
        CompanyOperationResponse? current = null;
        await Until(async () =>
        {
            current = (await api.CompanyOperations(0)).Single(x => x.Id == operation.Id);
            Assert.True(current.LastErrorCode is null, $"{current.Kind}: {current.LastErrorCode}");
            return current.Status == "Completed";
        }, operation.Kind);
    }
    private static async Task Until(Func<Task<bool>> ready, string what)
    {
        var deadline = DateTime.UtcNow.AddMinutes(3);
        while (!await ready()) { if (DateTime.UtcNow > deadline) throw new TimeoutException(what); await Task.Delay(300); }
    }
    private static SystemDbContext System(PersonalDatabaseTarget t) => new(new DbContextOptionsBuilder<SystemDbContext>().UseSqlServer(t.Connection(t.System)).Options);
    private static CompanyDbContext Company(PersonalDatabaseTarget t, Guid id, string database) => CompanyDatabaseContextFactory.For(t.Connection(database), id);

    // Tylko katalog i instancja utworzone przez ten test: katalog ma nazwę z jego GUID, a instancję wskazuje zapis instalacji w tym katalogu.
    private static async Task Clean(string root)
    {
        if (!Directory.Exists(root)) return;
        var file = Path.Combine(PersonalInstallation.ValidateRoot(root), "installation.json");
        if (File.Exists(file) && JsonSerializer.Deserialize<PersonalInstallationState>(await File.ReadAllTextAsync(file)) is { InstanceReserved: true } state)
        {
            var instance = new PersonalDatabaseTarget(state.InstallationId).Instance;
            SqlConnection.ClearAllPools();
            if ((await PersonalInstallation.LocalDb("info")).Split('\n').Any(x => string.Equals(x.Trim(), instance, StringComparison.OrdinalIgnoreCase)))
            {
                await PersonalInstallation.LocalDb("stop", instance, "-k");
                await PersonalInstallation.LocalDb("delete", instance);
            }
        }
        Directory.Delete(root, recursive: true);
    }
}
