using System.Security.Cryptography;
using Microsoft.Data.SqlClient;
using Microsoft.EntityFrameworkCore;
using Vatowiec.Core.Domain;
using Vatowiec.Core.Infrastructure.Operations;
using Vatowiec.SharedContracts;

namespace Vatowiec.Core.Infrastructure.Persistence.Files;

// Baza plików danego roku jeszcze nie istnieje: zlecono jej założenie usłudze Operations (zwykle kilka sekund).
public sealed class FileStorePendingException(short year) : Exception($"Baza plików za rok {year} jest w przygotowaniu.")
{
    public short Year { get; } = year;
}

// Baza plików danego roku została usunięta po terminie przechowywania albo jest niedostępna.
public sealed class FileStoreUnavailableException(short year, bool deleted) : Exception(deleted
    ? $"Pliki za rok {year} usunięto po terminie przechowywania."
    : $"Baza plików za rok {year} jest niedostępna.")
{
    public short Year { get; } = year;
    public bool Deleted { get; } = deleted;
}

// Treść w bazie plików nie zgadza się ze skrótem, pod którym ją zapisano — nie wolno jej pokazać, wysłać ani dołączyć.
public sealed class StoredFileCorruptException(short year) : Exception($"Plik w bazie plików za rok {year} jest uszkodzony (treść nie zgadza się ze skrótem SHA-256). Odtwórz go z kopii firmy.")
{
    public short Year { get; } = year;
}

public sealed record FileActor(Guid Id, Guid Issuer, string Name);

// ADR-073: zapis i odczyt plików firmy w rocznych bazach plików. API nie zakłada baz (brak prawa CREATE DATABASE):
// brak bazy danego roku = zlecenie FileStore dla usługi Operations i FileStorePendingException.
// Bez transakcji między bazami: najpierw plik (niezmienny, po skrócie), potem wiersz w bazie firmy.
public sealed class CompanyFileStorage(CompanyDbContext company, SystemDbContext system, Guid companyId, TimeProvider clock)
{
    // Treść przesyłana w JSON (base64) mieści się w domyślnym limicie żądania Kestrel (30 MB).
    public const int MaxFileBytes = 20 * 1024 * 1024;

    public static byte[] Sha256(byte[] content) => SHA256.HashData(content);

    public async Task<byte[]> Put(short year, byte[] content, string? fileName, string? contentType, FileActor actor, CancellationToken ct)
    {
        var sha = Sha256(content);
        await using var files = await Open(year, actor, ct);
        var stored = await files.Files.AsNoTracking().SingleOrDefaultAsync(x => x.Sha256 == sha, ct);
        if (stored is not null && Sha256(stored.Content).AsSpan().SequenceEqual(sha)) return sha;
        await using var transaction = await files.Database.BeginTransactionAsync(ct);
        // Uszkodzona treść pod tym samym skrótem: dodawany plik jest dokładnie tym, który tam zapisano, więc ją zastępuje.
        // Nazwa, typ, autor i data pierwszego zapisu zostają.
        if (stored is not null) await files.Files.Where(x => x.Sha256 == sha).ExecuteDeleteAsync(ct);
        files.Files.Add(new StoredFile
        {
            Sha256 = sha,
            Content = content,
            Size = content.LongLength,
            ContentType = stored is null ? contentType : stored.ContentType,
            FileName = stored is null ? fileName is { Length: > 260 } ? fileName[..260] : fileName : stored.FileName,
            ActorId = stored?.ActorId ?? actor.Id,
            ActorIssuerId = stored?.ActorIssuerId ?? actor.Issuer,
            ActorName = stored?.ActorName ?? actor.Name,
            CreatedAtUtc = stored?.CreatedAtUtc ?? clock.GetUtcNow()
        });
        try
        {
            await files.SaveChangesAsync(ct);
            await transaction.CommitAsync(ct);
        }
        // Ten sam plik zapisany równolegle — ten sam skrót, ta sama treść.
        catch (DbUpdateException error) when (error.InnerException is SqlException { Number: 2601 or 2627 }) { }
        return sha;
    }

    public async Task<StoredFile?> Get(short year, byte[] sha, CancellationToken ct)
    {
        await using var files = await Open(year, null, ct);
        var file = await files.Files.AsNoTracking().SingleOrDefaultAsync(x => x.Sha256 == sha, ct);
        if (file is not null && !Sha256(file.Content).AsSpan().SequenceEqual(sha)) throw new StoredFileCorruptException(year);
        return file;
    }

    public async Task<bool> IsAvailable(short year, CancellationToken ct) =>
        await company.FileStores.AsNoTracking().AnyAsync(x => x.Year == year && x.State == FileStore.Active, ct);

    // actor == null: tylko odczyt (bez zlecania założenia bazy).
    private async Task<CompanyFilesDbContext> Open(short year, FileActor? actor, CancellationToken ct)
    {
        var store = await company.FileStores.AsNoTracking().SingleOrDefaultAsync(x => x.Year == year, ct);
        if (store is null)
        {
            if (actor is null) throw new FileStoreUnavailableException(year, false);
            await Request(year, actor, ct);
            throw new FileStorePendingException(year);
        }
        if (store.State != FileStore.Active) throw new FileStoreUnavailableException(year, true);
        var connection = new SqlConnectionStringBuilder(company.Database.GetConnectionString());
        if (!CompanyDatabaseNames.IsFileStore(store.DatabaseName, connection.InitialCatalog))
            throw new FileStoreUnavailableException(year, false);
        connection.InitialCatalog = store.DatabaseName;
        var files = new CompanyFilesDbContext(new DbContextOptionsBuilder<CompanyFilesDbContext>().UseSqlServer(connection.ConnectionString).Options);
        try
        {
            var identity = await files.Identity.AsNoTracking().SingleOrDefaultAsync(ct);
            if (identity is null || identity.CompanyId != companyId || identity.Year != year) throw new FileStoreUnavailableException(year, false);
            return files;
        }
        catch (SqlException)
        {
            await files.DisposeAsync();
            throw new FileStoreUnavailableException(year, false);
        }
        catch
        {
            await files.DisposeAsync();
            throw;
        }
    }

    // Zlecenie założenia bazy plików; jedno oczekujące na bazę pilnuje filtrowany unikalny indeks w System.
    private async Task Request(short year, FileActor actor, CancellationToken ct)
    {
        var registration = await system.CompanyDatabases.AsNoTracking().SingleOrDefaultAsync(x => x.CompanyId == companyId, ct)
            ?? throw new FileStoreUnavailableException(year, false);
        var name = CompanyDatabaseNames.FileStore(registration.DatabaseName, year);
        if (await system.CompanyOperations.AsNoTracking().AnyAsync(x => x.Kind == CompanyOperationKinds.FileStore &&
                x.ServerName == registration.ServerName && x.DatabaseName == name &&
                (x.Status == CompanyOperationStatuses.Pending || x.Status == CompanyOperationStatuses.Running), ct))
            return;
        var companyName = await system.Companies.AsNoTracking().Where(x => x.Id == companyId).Select(x => x.Name).SingleOrDefaultAsync(ct) ?? name;
        var operation = CompanyOperation.FileStore(Guid.NewGuid(), Guid.NewGuid(), companyId, companyName, actor.Id, actor.Name, actor.Issuer,
            CompanyOperationRequests.Hash(CompanyOperationKinds.FileStore, name, registration.ConnectionProfileKey),
            registration.ServerName, registration.ConnectionProfileKey, name);
        system.CompanyOperations.Add(operation);
        system.CompanyOperationEvents.Add(new CompanyOperationEvent(operation, clock.GetUtcNow(), CompanyOperationEvent.UserActor,
            actor.Id, actor.Name, "Requested"));
        try { await system.SaveChangesAsync(ct); }
        catch (DbUpdateException error) when (error.InnerException is SqlException { Number: 2601 or 2627 }) { system.ChangeTracker.Clear(); }
    }
}
