using System.Globalization;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using Microsoft.Data.SqlClient;
using Microsoft.EntityFrameworkCore;
using Vatowiec.Core.Application;
using Vatowiec.Core.Domain;
using Vatowiec.Core.Infrastructure.Documents;
using Vatowiec.Core.Infrastructure.Persistence.Files;
using Vatowiec.SharedContracts;

namespace Vatowiec.Core.Infrastructure.Persistence;

public sealed class DeclarationException(int status, string code, string message) : Exception(message)
{
    public int Status { get; } = status;
    public string Code { get; } = code;
}

public sealed record DeclarationActor(Guid Id, Guid Issuer, string Name, string CorrelationId)
{
    public FileActor File => new(Id, Issuer, Name);
}

// ADR-072: tabela wytworzonych deklaracji. Plik — w rocznej bazie plików (ADR-073, CompanyFileStorage), wiersz i audyt
// (audit.DocumentChanges, RecordType „Declaration”) — w bazie firmy, atomowo; dopisanie idempotentne (OperationKind „Declaration”).
public sealed class DeclarationService(CompanyDbContext db, CompanyFileStorage files, TimeProvider clock)
{
    private const string OperationKind = "Declaration";
    private const string RecordType = "Declaration";
    private static readonly JsonSerializerOptions Json = new(JsonSerializerDefaults.Web);

    private static DeclarationException Error(int status, string code, string message) => new(status, code, message);

    public async Task<DeclarationResponse[]> List(CancellationToken ct)
    {
        var rows = await db.Declarations.AsNoTracking().OrderByDescending(x => x.Period).ThenByDescending(x => x.Id).ToListAsync(ct);
        var active = (await db.FileStores.AsNoTracking().Where(x => x.State == FileStore.Active).Select(x => x.Year).ToListAsync(ct)).ToHashSet();
        return rows.Select(x => Response(x, active)).ToArray();
    }

    public async Task<DeclarationResponse> Get(int id, CancellationToken ct)
    {
        var row = await db.Declarations.AsNoTracking().SingleOrDefaultAsync(x => x.Id == id, ct) ?? throw NotFound();
        var active = (await db.FileStores.AsNoTracking().Where(x => x.State == FileStore.Active).Select(x => x.Year).ToListAsync(ct)).ToHashSet();
        return Response(row, active);
    }

    private static DeclarationException NotFound() => Error(404, "declaration_not_found", "Nie znaleziono deklaracji. Odśwież listę.");

    public static DeclarationResponse Response(Declaration x, IReadOnlySet<short> activeYears) => new(x.Id, x.FormCode, x.FormVariant, x.Period,
        x.Purpose, x.DocumentNumber, x.TaxId, x.TaxOfficeCode, x.SystemName, x.IsExternal, x.FileName, x.FilePath, x.ComputerName,
        x.FileSha256 is null ? null : Convert.ToHexString(x.FileSha256), x.FileSize, x.FileCreatedAt, x.ActorName, x.CreatedAtUtc,
        x.Status, x.StatusChangedAtUtc, x.ReferenceNumber, x.SentAtUtc, x.GatewayStatusCode, x.GatewayStatusText, x.UpoReceivedAtUtc,
        x.UpoReceiptDate, x.UpoReferenceNumber, x.UpoDocumentHash, x.UpoTaxOfficeCode, x.UpoFileName, x.UpoPdfFileName, x.TaxDue,
        x.Surplus, x.CarryForward, x.PreviousSurplus, x.Notes,
        x.FileSha256 is not null && x.FileStoreYear is { } year && activeYears.Contains(year), Convert.ToBase64String(x.RowVersion), x.GatewayCheckedAtUtc, x.GatewayEnvironment,
        x.PeriodFrom, x.PeriodTo, x.IsOnDemand, x.CaseNumber,
        x.UpoSha256 is null ? null : Convert.ToHexString(x.UpoSha256), x.UpoPdfSha256 is null ? null : Convert.ToHexString(x.UpoPdfSha256));

    private static byte[] Content(string? base64, string what)
    {
        if (string.IsNullOrWhiteSpace(base64)) throw Error(400, "validation_failed", $"Brak pliku {what}.");
        byte[] content;
        try { content = Convert.FromBase64String(base64); }
        catch (FormatException) { throw Error(400, "validation_failed", $"Nieprawidłowa treść pliku {what}."); }
        if (content.Length == 0) throw Error(400, "validation_failed", $"Plik {what} jest pusty.");
        if (content.Length > CompanyFileStorage.MaxFileBytes) throw Error(400, "file_too_large", $"Plik {what} jest za duży (najwyżej 20 MB).");
        return content;
    }

    private static string? Clean(string? text, int max) => text?.Trim() is { Length: > 0 } value ? value.Length <= max ? value : value[..max] : null;

    // ADR-072 §2.4: dopisanie deklaracji z pliku XML JPK_V7M/V7K, a od ADR-088 też JPK_PKPIR/EWP/ST i od ADR-096 VAT-UE/VAT-UEK (także wytworzonej i wysłanej poza Vatowcem).
    public async Task<(DeclarationResponse Result, bool Replay)> Add(DeclarationAddRequest? request, DeclarationActor actor, CancellationToken ct)
    {
        if (request is null || request.OperationId == Guid.Empty) throw Error(400, "operation_key_missing", "Brak klucza operacji.");
        var content = Content(request.ContentBase64, "deklaracji");
        var status = request.Status is null ? (request.IsExternal ? DeclarationStatus.Sent : DeclarationStatus.Created)
            : DeclarationStatus.All.Contains(request.Status) ? request.Status : throw Error(400, "validation_failed", "Nieznany status deklaracji.");
        var read = JpkDeclarationReader.Read(content);
        if (read.Info is not { } info) throw Error(400, "declaration_file_invalid", string.Join(" ", read.Errors));
        var fileName = Clean(request.FileName, DeclarationFileNames.MaxLength) is { } given ? DeclarationFileNames.Safe(given, DeclarationFileNames.Xml, "deklaracja") : null;
        var filePath = XmlPath(Clean(request.FilePath, 1000));
        var sha = CompanyFileStorage.Sha256(content);
        var hash = Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(JsonSerializer.Serialize(new
        {
            sha = Convert.ToHexString(sha),
            request.FileName,
            request.FilePath,
            request.ComputerName,
            request.IsExternal,
            status,
            request.ReferenceNumber,
            request.Notes
        }, Json))));
        var previous = await Previous(request.OperationId, actor, ct);
        if (previous is not null) return Replay(previous, hash);
        if (await db.Declarations.AsNoTracking().Where(x => x.FileSha256 == sha).Select(x => (int?)x.Id).FirstOrDefaultAsync(ct) is { } existing)
            throw Error(409, "declaration_duplicate", $"Ten plik jest już w tabeli deklaracji (pozycja {existing}).");
        var year = (short)(info.Period!.Value / 100);
        // Najpierw plik w bazie plików roku (może zlecić jej założenie — FileStorePendingException), potem wiersz.
        await files.Put(year, content, fileName, "application/xml", actor.File, ct);

        await using var transaction = await db.Database.BeginTransactionAsync(ct);
        await CompanyWriteLock.Acquire(db, "Declarations", ct);
        previous = await Previous(request.OperationId, actor, ct);
        if (previous is not null) return Replay(previous, hash);
        var now = clock.GetUtcNow();
        var row = await NewRow(info, sha, content.LongLength, year, actor, now, ct);
        (row.IsExternal, row.FileName, row.FilePath, row.ComputerName, row.Status) =
            (request.IsExternal, fileName, filePath, Clean(request.ComputerName, 100), status);
        (row.ReferenceNumber, row.Notes) = (Clean(request.ReferenceNumber, 100), Clean(request.Notes, 2000));
        db.Declarations.Add(row);
        try { await db.SaveChangesAsync(ct); }
        catch (DbUpdateException error) when (error.InnerException is SqlException { Number: 2601 or 2627 })
        {
            throw Error(409, "declaration_duplicate", "Ten plik jest już w tabeli deklaracji.");
        }
        db.DocumentChanges.Add(new DocumentChange(RecordType, row.Id, actor.Id, actor.Issuer, actor.Name, now, actor.CorrelationId, null, Snapshot(row)));
        await db.SaveChangesAsync(ct);
        var active = (await db.FileStores.AsNoTracking().Where(x => x.State == FileStore.Active).Select(x => x.Year).ToListAsync(ct)).ToHashSet();
        var result = Response(row, active);
        db.IdempotentOperations.Add(new IdempotentOperation(request.OperationId, actor.Id, actor.Issuer, hash, null,
            JsonSerializer.Serialize(result, Json), OperationKind));
        await db.SaveChangesAsync(ct);
        await transaction.CommitAsync(ct);
        return (result, false);
    }

    private async Task<Declaration> NewRow(JpkDeclarationInfo info, byte[] sha, long size, short year, DeclarationActor actor, DateTimeOffset now, CancellationToken ct)
    {
        // Plik księgi, ewidencji przychodów i środków trwałych obejmuje okres „od–do” — numeruje się go w roku, pozostałe w miesiącu.
        var yearly = info.To is not null;
        var sameForm = await db.Declarations.CountAsync(x => x.FormCode == info.FormCode && (yearly ? x.Period / 100 == year : x.Period == info.Period), ct);
        return new Declaration
        {
            FormCode = info.FormCode,
            FormVariant = Clean(info.FormVariant, 30),
            Period = info.Period,
            PeriodFrom = info.From,
            PeriodTo = info.To,
            IsOnDemand = info.IsOnDemand,
            Purpose = info.Purpose,
            DocumentNumber = yearly ? $"{info.FormCode}/{year}/{sameForm + 1}" : $"{info.FormCode}/{year}/{info.Period % 100:00}/{sameForm + 1}",
            TaxId = Clean(info.TaxId, 30),
            TaxOfficeCode = Clean(info.TaxOfficeCode, 4),
            SystemName = Clean(info.SystemName, 256),
            FileSha256 = sha,
            FileSize = size,
            FileStoreYear = year,
            FileCreatedAt = info.CreatedAt,
            ActorId = actor.Id,
            ActorIssuerId = actor.Issuer,
            ActorName = actor.Name,
            Status = DeclarationStatus.Created,
            StatusChangedAtUtc = now,
            TaxDue = info.TaxDue,
            Surplus = info.Surplus,
            CarryForward = info.CarryForward,
            PreviousSurplus = info.PreviousSurplus
        };
    }

    // ADR-075 §8: plik JPK wytworzony w Vatowcu — status „Wytworzony”, plik w bazie plików roku, wiersze ewidencji z Lp.
    // pliku (tax.DeclarationEntries), odsyłacz do korygowanej deklaracji. ReplaceIds — niewysłane pliki tego okresu
    // usuwane w tej samej transakcji (ADR-075 §7). Ponowienie tej samej operacji zwraca zapisany wynik.
    public async Task<(DeclarationResponse Result, bool Replay)> AddGenerated(Guid operationId, string hash, byte[] content, string fileName, string? computerName,
        int? correctsId, IReadOnlyCollection<DeclarationEntry> entries, IReadOnlyCollection<int> replaceIds, DeclarationActor actor, CancellationToken ct,
        string? caseNumber = null, JpkBookEntry? entry = null)
    {
        if (operationId == Guid.Empty) throw Error(400, "operation_key_missing", "Brak klucza operacji.");
        if (await Previous(operationId, actor, ct) is { } done) return Replay(done, hash);
        // Plik zbudowany według definicji: kod formularza może być nowy, nieznany programowi (ADR-089).
        var read = JpkDeclarationReader.Read(content, anyForm: true);
        if (read.Info is not { } info) throw Error(400, "declaration_file_invalid", string.Join(" ", read.Errors));
        var sha = CompanyFileStorage.Sha256(content);
        var year = (short)(info.Period!.Value / 100);
        await files.Put(year, content, Clean(fileName, 260), "application/xml", actor.File, ct);

        await using var transaction = await db.Database.BeginTransactionAsync(ct);
        await CompanyWriteLock.Acquire(db, "Declarations", ct);
        if (await Previous(operationId, actor, ct) is { } again) return Replay(again, hash);
        var now = clock.GetUtcNow();
        foreach (var id in replaceIds)
        {
            var old = await db.Declarations.SingleOrDefaultAsync(x => x.Id == id, ct);
            if (old is null) continue;
            if (DeclarationStatus.IsSent(old.Status))
                throw Error(409, "declaration_sent", "Plik do zastąpienia został w tym czasie oznaczony jako wysłany. Odśwież okno.");
            await NoActiveSubmission(id, ct);
            if (await db.Declarations.AnyAsync(x => x.CorrectsDeclarationId == id, ct))
                throw Error(409, "declaration_corrected", "Plik do zastąpienia koryguje inny plik z tabeli — nie można go usunąć.");
            db.DocumentChanges.Add(new DocumentChange(RecordType, old.Id, actor.Id, actor.Issuer, actor.Name, now, actor.CorrelationId, Snapshot(old), null));
            db.Declarations.Remove(old);
        }
        await db.SaveChangesAsync(ct);
        var row = await NewRow(info, sha, content.LongLength, year, actor, now, ct);
        (row.FileName, row.ComputerName, row.CorrectsDeclarationId, row.CaseNumber) = (Clean(fileName, 260), Clean(computerName, 100), correctsId, Clean(caseNumber, 100));
        db.Declarations.Add(row);
        try { await db.SaveChangesAsync(ct); }
        catch (DbUpdateException error) when (error.InnerException is SqlException { Number: 2601 or 2627 })
        {
            throw Error(409, "declaration_duplicate", "Ten plik jest już w tabeli deklaracji.");
        }
        foreach (var line in entries) line.DeclarationId = row.Id;
        if (entry is not null)
            db.DeclarationDefinitions.Add(new DeclarationDefinition
            {
                DeclarationId = row.Id,
                DefinitionId = entry.Id,
                Name = entry.Definition.Name,
                AuthData = entry.Definition.AuthData,
                ContentJson = JsonSerializer.Serialize(entry.Definition, Json)
            });
        db.DeclarationEntries.AddRange(entries);
        db.DocumentChanges.Add(new DocumentChange(RecordType, row.Id, actor.Id, actor.Issuer, actor.Name, now, actor.CorrelationId, null, Snapshot(row)));
        await db.SaveChangesAsync(ct);
        var result = Response(row, await ActiveYears(ct));
        db.IdempotentOperations.Add(new IdempotentOperation(operationId, actor.Id, actor.Issuer, hash, null,
            JsonSerializer.Serialize(result, Json), OperationKind));
        await db.SaveChangesAsync(ct);
        await transaction.CommitAsync(ct);
        return (result, false);
    }

    // ADR-069 §7.10 pkt 2, ADR-075 §8: złożenie ewidencji (deklaracja z UPO) utrwala w wierszach ewidencji oznaczenie KSeF
    // użyte w pliku — wiersze bez utrwalonego oznaczenia; utrwalone DI zmienia się na numer KSeF. Wywołanie w transakcji zmiany statusu.
    private async Task PersistKsefMarkers(int declarationId, CancellationToken ct)
    {
        var used = await db.DeclarationEntries.AsNoTracking().Where(x => x.DeclarationId == declarationId && x.KsefMarker != null)
            .Select(x => new { x.EntryId, x.KsefMarker }).ToListAsync(ct);
        foreach (var group in used.GroupBy(x => x.KsefMarker!))
        {
            var ids = group.Select(x => x.EntryId).ToList();
            var marker = group.Key;
            var isNumber = !JpkV7Fields.KsefMarkers.Contains(marker);
            await db.VatRegisterEntries.Where(e => ids.Contains(e.Id) && (e.KsefMarker == null || (e.KsefMarker == JpkV7Fields.KsefPending && isNumber)))
                .ExecuteUpdateAsync(s => s.SetProperty(e => e.KsefMarker, marker), ct);
        }
    }

    internal Task<IdempotentOperation?> Previous(Guid operationId, DeclarationActor actor, CancellationToken ct) =>
        db.IdempotentOperations.AsNoTracking().SingleOrDefaultAsync(x => x.ActorId == actor.Id && x.ActorIssuerId == actor.Issuer &&
            x.OperationKind == OperationKind && x.OperationId == operationId, ct);

    internal static (DeclarationResponse, bool) Replay(IdempotentOperation previous, string hash) => previous.RequestHash == hash
        ? (JsonSerializer.Deserialize<DeclarationResponse>(previous.ResponseJson, Json)!, true)
        : throw Error(409, "operation_payload_mismatch", "Ta operacja została już zapisana z innymi danymi.");

    // Edycja jednego pola (ADR-057): konflikt tylko, gdy bieżąca wartość pola różni się od widzianej przez użytkownika.
    public async Task<DeclarationResponse> UpdateField(int id, DeclarationFieldRequest? request, DeclarationActor actor, CancellationToken ct)
    {
        if (request is null || !DeclarationFields.All.Contains(request.Field)) throw Error(400, "validation_failed", "Tego pola nie można zmienić.");
        accepted = false; // pole instancji — bez przeniesienia stanu z poprzedniego wywołania w tym samym zakresie (przegląd §5.1 A4)
        await using var transaction = await db.Database.BeginTransactionAsync(ct);
        await CompanyWriteLock.Acquire(db, "Declarations", ct);
        var row = await db.Declarations.SingleOrDefaultAsync(x => x.Id == id, ct) ?? throw NotFound();
        var current = FieldText(row, request.Field);
        if (!string.Equals(current ?? "", request.Seen ?? "", StringComparison.Ordinal))
            throw Error(409, "declaration_field_conflict", $"Ktoś zmienił to pole w tym czasie (obecnie: „{current ?? ""}”). Odśwież listę.");
        var before = Snapshot(row);
        if (request.Field == DeclarationFields.ReferenceNumber) await DetachOtherUpo(row, request, ct);
        Apply(row, request.Field, request.Value);
        if (FieldText(row, request.Field) == current) return Response(row, await ActiveYears(ct));
        db.DocumentChanges.Add(new DocumentChange(RecordType, row.Id, actor.Id, actor.Issuer, actor.Name, clock.GetUtcNow(), actor.CorrelationId, before, Snapshot(row)));
        await db.SaveChangesAsync(ct);
        if (accepted) await PersistKsefMarkers(row.Id, ct);
        await transaction.CommitAsync(ct);
        return Response(row, await ActiveYears(ct));
    }

    // UPO dołączone ręcznie do poprzedniego numeru referencyjnego nie potwierdza nowego, a jego obecność wyłącza sprawdzanie w bramce
    // (GatewayPending). O odłączeniu decyduje użytkownik; plik zostaje w bazie plików, a poprzednie dane w historii zmian.
    private async Task DetachOtherUpo(Declaration row, DeclarationFieldRequest request, CancellationToken ct)
    {
        var number = Limit(request.Value?.Trim() is { Length: > 0 } text ? text : null, 100);
        if (number is null || number == row.ReferenceNumber || ConfirmedByGateway(row) || row is { UpoSha256: null, UpoPdfSha256: null }) return;
        string? known = null;
        if (row is { UpoSha256: { } sha, FileStoreYear: { } year })
            try { known = await files.Get(year, sha, ct) is { } file ? JpkUpoReader.Read(Encoding.UTF8.GetString(file.Content).TrimStart('\uFEFF'))?.ReferenceNumber : null; }
            catch (Exception error) when (error is FileStorePendingException or FileStoreUnavailableException or StoredFileCorruptException) { }
        if (string.Equals(known, number, StringComparison.OrdinalIgnoreCase)) return;
        // Numer wpisany pierwszy raz do UPO, z którego nie da się go odczytać (np. PDF) — nic mu nie przeczy.
        if ((known ?? row.ReferenceNumber) is not { } other) return;
        DocumentQuestion[] questions = [new("upo_other_number", $"Do deklaracji dołączono UPO numeru {other}, a wpisujesz numer {number}. UPO innego numeru nie potwierdza tej deklaracji, " +
            "więc zostanie od niej odłączone razem z jego danymi (plik zostanie w bazie plików), a program sprawdzi nowy numer w bramce MF. Status deklaracji się nie zmieni — sprawdź go. Zmienić numer?")];
        var token = Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(JsonSerializer.Serialize(new { row.Id, Version = row.RowVersion, number, questions }, Json))));
        if (request.Agreement != token) throw new DocumentConfirmationException(new(token, questions));
        (row.UpoSha256, row.UpoFileName, row.UpoPdfSha256, row.UpoPdfFileName, row.UpoReceivedAtUtc) = (null, null, null, null, null);
        (row.UpoReceiptDate, row.UpoReferenceNumber, row.UpoDocumentHash, row.UpoTaxOfficeCode) = (null, null, null, null);
    }

    private async Task<HashSet<short>> ActiveYears(CancellationToken ct) =>
        (await db.FileStores.AsNoTracking().Where(x => x.State == FileStore.Active).Select(x => x.Year).ToListAsync(ct)).ToHashSet();

    // Tekst pola tak, jak pokazuje go tabela (daty ISO 8601) — do porównania z wartością widzianą.
    public static string? FieldText(Declaration row, string field) => field switch
    {
        DeclarationFields.Status => row.Status,
        DeclarationFields.ReferenceNumber => row.ReferenceNumber,
        DeclarationFields.SentAt => row.SentAtUtc?.ToString("O", CultureInfo.InvariantCulture),
        DeclarationFields.UpoReceiptDate => row.UpoReceiptDate?.ToString("O", CultureInfo.InvariantCulture),
        DeclarationFields.UpoReferenceNumber => row.UpoReferenceNumber,
        DeclarationFields.UpoDocumentHash => row.UpoDocumentHash,
        DeclarationFields.UpoTaxOfficeCode => row.UpoTaxOfficeCode,
        DeclarationFields.DocumentNumber => row.DocumentNumber,
        DeclarationFields.CaseNumber => row.CaseNumber,
        DeclarationFields.Notes => row.Notes,
        DeclarationFields.FilePath => row.FilePath,
        DeclarationFields.ComputerName => row.ComputerName,
        _ => null
    };

    private bool accepted;

    private void Apply(Declaration row, string field, string? value)
    {
        var text = value?.Trim() is { Length: > 0 } t ? t : null;
        // Dane UPO z bramki są częścią dowodu przyjęcia; uzupełnić można tylko to, czego bramka nie podała.
        if (ConfirmedByGateway(row) && field is DeclarationFields.UpoReceiptDate or DeclarationFields.UpoReferenceNumber or DeclarationFields.UpoDocumentHash
                or DeclarationFields.UpoTaxOfficeCode && FieldText(row, field) is not null)
            throw Error(409, "upo_confirmed", "Dane UPO pobranego z bramki Ministerstwa Finansów nie zmienia się ręcznie.");
        switch (field)
        {
            case DeclarationFields.Status:
                var status = DeclarationStatuses.FromLabel(text) ?? throw Error(400, "validation_failed", "Wybierz status: wytworzony, wysłany, przetwarzany, przyjęty albo odrzucony.");
                if (status != row.Status) { row.Status = status; row.StatusChangedAtUtc = clock.GetUtcNow(); accepted = status == DeclarationStatus.Accepted; }
                break;
            case DeclarationFields.ReferenceNumber:
                var reference = Limit(text, 100);
                // ADR-076: numer wpisany ręcznie sprawdza się jak w ADR-074 (środowisko z konfiguracji usługi Operations).
                if (reference != row.ReferenceNumber && ConfirmedByGateway(row))
                    throw Error(409, "upo_confirmed", "Numer referencyjny potwierdza UPO pobrane z bramki Ministerstwa Finansów — nie można go zmienić.");
                if (reference != row.ReferenceNumber)
                    (row.ReferenceNumber, row.GatewayStatusCode, row.GatewayStatusText, row.GatewayCheckedAtUtc, row.GatewayEnvironment) = (reference, null, null, null, null);
                break;
            case DeclarationFields.SentAt: row.SentAtUtc = Date(text); break;
            case DeclarationFields.UpoReceiptDate: row.UpoReceiptDate = Date(text); break;
            case DeclarationFields.UpoReferenceNumber: row.UpoReferenceNumber = Limit(text, 100); break;
            case DeclarationFields.UpoDocumentHash: row.UpoDocumentHash = Limit(text, 200); break;
            case DeclarationFields.UpoTaxOfficeCode:
                row.UpoTaxOfficeCode = text is null || (text.Length == 4 && text.All(char.IsAsciiDigit)) ? text
                    : throw Error(400, "validation_failed", "Kod urzędu skarbowego to 4 cyfry.");
                break;
            case DeclarationFields.DocumentNumber: row.DocumentNumber = Limit(text, 60); break;
            case DeclarationFields.CaseNumber:
                if (text is not null && !row.IsOnDemand) throw Error(400, "validation_failed", "Znak sprawy ma tylko plik na żądanie urzędu.");
                row.CaseNumber = Limit(text, 100);
                break;
            case DeclarationFields.Notes: row.Notes = Limit(text, 2000); break;
            case DeclarationFields.FilePath: row.FilePath = XmlPath(Limit(text, 1000)); break;
            case DeclarationFields.ComputerName: row.ComputerName = Limit(text, 100); break;
        }
    }

    // Położenie pliku deklaracji: program otwiera z niego plik, więc przyjmujemy tylko pełną ścieżkę pliku XML.
    private static string? XmlPath(string? path) => path is null || DeclarationFileNames.IsXmlPath(path) ? path
        : throw Error(400, "validation_failed", "Ścieżka pliku musi być pełną ścieżką pliku XML, np. C:\\Raporty\\JPK.xml.");

    private static string? Limit(string? text, int max) => text is null ? null : text.Length <= max ? text
        : throw Error(400, "validation_failed", $"Najwyżej {max} znaków.");

    // Data z godziną (ISO 8601) albo sama data — wtedy północ czasu polskiego.
    private static DateTimeOffset? Date(string? text)
    {
        if (text is null) return null;
        if (KsefSync.TryTimestamp(text, out var at)) return at;
        string[] formats = ["yyyy-MM-dd'T'HH:mm:ss.FFFFFFF", "yyyy-MM-dd'T'HH:mm", "yyyy-MM-dd", "yyyy-MM-dd HH:mm", "yyyy-MM-dd HH:mm:ss", "dd.MM.yyyy", "dd.MM.yyyy HH:mm", "dd.MM.yyyy HH:mm:ss"];
        if (DateTime.TryParseExact(text, formats, CultureInfo.InvariantCulture, DateTimeStyles.None, out var local))
        {
            if (PolishTime.IsAmbiguous(local))
                throw Error(400, "validation_failed", "Niejednoznaczna lub nieistniejąca godzina w Polsce. Podaj czas z przesunięciem UTC.");
            return PolishTime.FromLocal(local);
        }
        throw Error(400, "validation_failed", "Data w postaci RRRR-MM-DD albo RRRR-MM-DD GG:MM.");
    }

    // Dołączenie UPO (XML albo PDF) — do bazy plików roku deklaracji.
    public async Task<DeclarationResponse> AttachUpo(int id, DeclarationUpoRequest? request, DeclarationActor actor, CancellationToken ct)
    {
        if (request is null || request.Kind is not (DeclarationFileKinds.UpoXml or DeclarationFileKinds.UpoPdf))
            throw Error(400, "validation_failed", "Wskaż plik UPO w postaci XML albo PDF.");
        var content = Content(request.ContentBase64, "UPO");
        var fileName = request.FileName?.Trim();
        if (!DeclarationFileNames.IsValid(fileName, DeclarationFileNames.Extension(request.Kind)))
            throw Error(400, "validation_failed", $"Nazwa pliku UPO musi być zwykłą nazwą z rozszerzeniem {DeclarationFileNames.Extension(request.Kind)}, bez katalogu.");
        if (request.Kind == DeclarationFileKinds.UpoPdf ? !IsPdf(content) : JpkV7Compare.Load(content) is null)
            throw Error(400, "validation_failed", request.Kind == DeclarationFileKinds.UpoPdf ? "Wskazany plik UPO nie jest plikiem PDF." : "Wskazany plik UPO nie jest poprawnym plikiem XML.");
        var row = await db.Declarations.AsNoTracking().SingleOrDefaultAsync(x => x.Id == id, ct) ?? throw NotFound();
        if (Convert.ToBase64String(row.RowVersion) != request.RowVersion)
            throw Error(409, "declaration_changed", "Deklaracja zmieniła się w tym czasie. Odśwież listę i dołącz UPO ponownie.");
        var year = row.FileStoreYear ?? (short)((row.Period ?? clock.GetUtcNow().Year * 100) / 100);
        var pdf = request.Kind == DeclarationFileKinds.UpoPdf;
        if (!pdf) EnsureOwnUpo(row, content);
        var sha = await files.Put(year, content, fileName, pdf ? "application/pdf" : "application/xml", actor.File, ct);

        await using var transaction = await db.Database.BeginTransactionAsync(ct);
        await CompanyWriteLock.Acquire(db, "Declarations", ct);
        var tracked = await db.Declarations.SingleOrDefaultAsync(x => x.Id == id, ct) ?? throw NotFound();
        if (Convert.ToBase64String(tracked.RowVersion) != request.RowVersion)
            throw Error(409, "declaration_changed", "Deklaracja zmieniła się w tym czasie. Odśwież listę i dołącz UPO ponownie.");
        if (!pdf) EnsureOwnUpo(tracked, content);
        var before = Snapshot(tracked);
        tracked.FileStoreYear ??= year;
        if (pdf) { tracked.UpoPdfSha256 = sha; tracked.UpoPdfFileName = fileName; }
        else { tracked.UpoSha256 = sha; tracked.UpoFileName = fileName; }
        tracked.UpoReceivedAtUtc ??= clock.GetUtcNow();
        db.DocumentChanges.Add(new DocumentChange(RecordType, tracked.Id, actor.Id, actor.Issuer, actor.Name, clock.GetUtcNow(), actor.CorrelationId, before, Snapshot(tracked)));
        await db.SaveChangesAsync(ct);
        await transaction.CommitAsync(ct);
        return Response(tracked, await ActiveYears(ct));
    }

    // Dowód przyjęcia pobrany z bramki MF (ADR-074) — zgodny z numerem i plikiem deklaracji.
    private static bool ConfirmedByGateway(Declaration row) => row is { UpoFromGateway: true, UpoSha256: not null };

    // ADR-074 §2: UPO dołączone ręcznie przechodzi tę samą próbę co pobrane z bramki — numer referencyjny i skrót pliku nie mogą
    // wskazywać innej deklaracji. Czego nie da się porównać (deklaracja wysłana poza programem bez numeru, skrót w dawnym zapisie),
    // o tym decyduje użytkownik. UPO potwierdzonego przez bramkę inny plik nie zastępuje.
    private static void EnsureOwnUpo(Declaration row, byte[] content)
    {
        if (JpkUpoReader.Read(Encoding.UTF8.GetString(content).TrimStart('\uFEFF')) is not { } upo)
            throw Error(400, "validation_failed", "Wskazany plik XML nie jest urzędowym poświadczeniem odbioru (UPO).");
        if (ConfirmedByGateway(row) && !SHA256.HashData(content).AsSpan().SequenceEqual(row.UpoSha256))
            throw Error(409, "upo_confirmed", "Deklaracja ma już UPO pobrane z bramki Ministerstwa Finansów — nie można go zastąpić innym plikiem.");
        if (row.ReferenceNumber is { } reference && !string.Equals(reference.Trim(), upo.ReferenceNumber, StringComparison.OrdinalIgnoreCase))
            throw Error(409, "upo_mismatch", $"To UPO dotyczy innego numeru referencyjnego ({upo.ReferenceNumber}) niż deklaracja ({reference}).");
        // E-Deklarację (VAT-UE, zeznanie) podpisuje się dopiero na stronie MF, więc skrót w UPO może dotyczyć pliku z podpisem, nie zapisanego u nas.
        if (!EDeclarationForms.IsKnown(row.FormCode) && row.FileSha256 is { } file && JpkUpoReader.HashOf(upo) is { } hash && !hash.AsSpan().SequenceEqual(file))
            throw Error(409, "upo_mismatch", "To UPO dotyczy innego pliku — skrót dokumentu w UPO nie zgadza się z plikiem deklaracji.");
    }

    // Nagłówek PDF stoi na początku pliku, najwyżej za krótkim wstępem.
    private static bool IsPdf(byte[] content) => content.AsSpan(0, Math.Min(content.Length, 1024)).IndexOf("%PDF-"u8) >= 0;

    // ADR-074: deklaracje do sprawdzenia w bramce JPK — z numerem referencyjnym, bez UPO, bez kodu końcowego. Numery VAT-UE i zeznań nadaje bramka
    // e-Deklaracji, więc bramka JPK go nie zna (ADR-096).
    public static async Task<Declaration[]> GatewayPending(CompanyDbContext db, DateTimeOffset now, TimeSpan interval, CancellationToken ct)
    {
        var rows = await db.Declarations.AsNoTracking().Where(x => x.ReferenceNumber != null && x.UpoSha256 == null && !EDeclarationForms.All.Contains(x.FormCode) &&
            (x.GatewayStatusCode == null || x.GatewayStatusCode < 200 || (x.GatewayStatusCode > 300 && x.GatewayStatusCode < 400))).ToArrayAsync(ct);
        return [.. rows.Where(x => JpkGatewayRules.IsReference(x.ReferenceNumber) &&
            JpkGatewayRules.IsDue(x.GatewayStatusCode, x.GatewayCheckedAtUtc, x.SentAtUtc ?? x.CreatedAtUtc, now, interval))
            // Stabilizacja 2 (przegląd §5.1 A3): kolejność deterministyczna — najpierw nigdy niesprawdzone, potem najdawniej sprawdzone;
            // każda próba zapisuje czas sprawdzenia, więc jedna wadliwa deklaracja nie zasłania pozostałych.
            .OrderBy(x => x.GatewayCheckedAtUtc ?? DateTimeOffset.MinValue).ThenBy(x => x.Id)];
    }

    // ADR-074: odpowiedź metody Status zapisana w deklaracji (usługa Operations). UPO trafia do bazy plików i wypełnia
    // dane UPO tylko, gdy jego numer referencyjny i skrót dokumentu zgadzają się z deklaracją. Brak bazy plików roku
    // (FileStorePendingException) — nic nie zapisujemy, sprawdzenie powtórzy się przy następnym obiegu.
    public async Task<bool> ApplyGateway(int id, string reference, JpkGatewayStatus status, DeclarationActor actor, CancellationToken ct)
    {
        var seen = await db.Declarations.AsNoTracking().SingleOrDefaultAsync(x => x.Id == id, ct);
        if (seen is null || seen.ReferenceNumber != reference || seen.UpoSha256 is not null) return false;
        var upo = status.Code == JpkGatewayRules.Accepted ? JpkUpoReader.Read(status.Upo) : null;
        var sameReference = upo is not null && string.Equals(upo.ReferenceNumber, reference, StringComparison.OrdinalIgnoreCase);
        var matches = sameReference && (seen.FileSha256 is null || JpkUpoReader.Matches(upo!, seen.FileSha256));
        var year = seen.FileStoreYear ?? (short)((seen.Period ?? clock.GetUtcNow().Year * 100) / 100);
        var upoName = $"UPO_{reference}.xml";
        var sha = matches ? await files.Put(year, Encoding.UTF8.GetBytes(status.Upo!), upoName, "application/xml", actor.File, ct) : null;

        await using var transaction = await db.Database.BeginTransactionAsync(ct);
        await CompanyWriteLock.Acquire(db, "Declarations", ct);
        var row = await db.Declarations.SingleOrDefaultAsync(x => x.Id == id, ct);
        if (row is null || row.ReferenceNumber != reference || row.UpoSha256 is not null) return false;
        var before = Snapshot(row);
        var now = clock.GetUtcNow();
        row.GatewayCheckedAtUtc = now;
        row.GatewayStatusCode = status.Code;
        row.GatewayStatusText = Clean(status.Code != JpkGatewayRules.Accepted ? status.Description
            : upo is null ? "Bramka zwróciła kod 200 bez czytelnego UPO. Sprawdź numer referencyjny."
            : !sameReference ? "UPO dotyczy innego numeru referencyjnego. Sprawdź numer referencyjny."
            : !matches ? "UPO dotyczy innego pliku (skrót dokumentu w UPO nie zgadza się z plikiem deklaracji). Sprawdź numer referencyjny."
            : status.Description, 1000);
        if (matches)
        {
            row.FileStoreYear ??= year;
            (row.UpoSha256, row.UpoFileName, row.UpoReceivedAtUtc, row.UpoFromGateway) = (sha, upoName, now, true);
            row.UpoReceiptDate = upo!.ReceivedAt;
            row.UpoReferenceNumber = upo.ReferenceNumber;
            row.UpoDocumentHash = upo.DocumentHash;
            row.UpoTaxOfficeCode = upo.TaxOfficeCode is { Length: 4 } code && code.All(char.IsAsciiDigit) ? code : row.UpoTaxOfficeCode;
            row.SentAtUtc ??= upo.ReceivedAt;
        }
        var nowAccepted = false;
        if (JpkGatewayRules.StatusFor(status.Code, row.Status, matches && upo!.Accepted == true) is { } next && next != row.Status)
        {
            (row.Status, row.StatusChangedAtUtc) = (next, now);
            nowAccepted = next == DeclarationStatus.Accepted;
        }
        var after = Snapshot(row);
        if (after != before)
            db.DocumentChanges.Add(new DocumentChange(RecordType, row.Id, actor.Id, actor.Issuer, actor.Name, now, actor.CorrelationId, before, after));
        await db.SaveChangesAsync(ct);
        if (nowAccepted) await PersistKsefMarkers(row.Id, ct);
        await transaction.CommitAsync(ct);
        return true;
    }

    // Stabilizacja 2: bramka odrzuciła zapytanie o ten numer (HTTP 400 metody Status) albo jej odpowiedzi nie dało się
    // zapisać. Zapisujemy czas próby i opis — bez zmiany statusu i kodu MF (to nie jest wynik przetwarzania deklaracji).
    // Kolejna próba według zwykłego odstępu; po poprawieniu numeru referencyjnego sprawdzenie zaczyna się od nowa.
    public async Task<bool> GatewayProblem(int id, string reference, string message, DeclarationActor actor, CancellationToken ct)
    {
        await using var transaction = await db.Database.BeginTransactionAsync(ct);
        await CompanyWriteLock.Acquire(db, "Declarations", ct);
        var row = await db.Declarations.SingleOrDefaultAsync(x => x.Id == id, ct);
        if (row is null || row.ReferenceNumber != reference || row.UpoSha256 is not null) return false;
        var before = Snapshot(row);
        var now = clock.GetUtcNow();
        row.GatewayCheckedAtUtc = now;
        row.GatewayStatusText = Clean(message, 1000);
        var after = Snapshot(row);
        if (after != before)
            db.DocumentChanges.Add(new DocumentChange(RecordType, row.Id, actor.Id, actor.Issuer, actor.Name, now, actor.CorrelationId, before, after));
        await db.SaveChangesAsync(ct);
        await transaction.CommitAsync(ct);
        return true;
    }

    // ADR-076: deklaracji z wysyłką w toku (czeka na podpis, na wysłanie albo jest wysyłana) nie usuwa się.
    private async Task NoActiveSubmission(int id, CancellationToken ct)
    {
        if (await db.DeclarationSubmissions.AnyAsync(x => x.DeclarationId == id && (x.Status == DeclarationSubmissionStatus.ToSign ||
                x.Status == DeclarationSubmissionStatus.Ready || x.Status == DeclarationSubmissionStatus.Sending), ct))
            throw Error(409, "declaration_submitting", "Wysyłka tej deklaracji do bramki MF jest w toku — najpierw ją anuluj (RAPORTY → Deklaracje → Wyślij do MF).");
    }

    // Usunąć z tabeli można tylko deklarację niewysłaną (ADR-072 §2.1). Plik zostaje w bazie plików (niezmienny).
    public async Task Delete(int id, string? rowVersion, DeclarationActor actor, CancellationToken ct)
    {
        await using var transaction = await db.Database.BeginTransactionAsync(ct);
        await CompanyWriteLock.Acquire(db, "Declarations", ct);
        var row = await db.Declarations.SingleOrDefaultAsync(x => x.Id == id, ct) ?? throw NotFound();
        if (Convert.ToBase64String(row.RowVersion) != rowVersion)
            throw Error(409, "declaration_changed", "Deklaracja zmieniła się w tym czasie. Odśwież listę.");
        if (DeclarationStatus.IsSent(row.Status))
            throw Error(409, "declaration_sent", "Wysłanej deklaracji nie usuwa się z tabeli. Zmień jej status albo dopisz uwagę.");
        await NoActiveSubmission(id, ct);
        if (await db.Declarations.AnyAsync(x => x.CorrectsDeclarationId == id, ct))
            throw Error(409, "declaration_corrected", "Tę deklarację koryguje inny plik z tabeli — nie można jej usunąć.");
        db.DocumentChanges.Add(new DocumentChange(RecordType, row.Id, actor.Id, actor.Issuer, actor.Name, clock.GetUtcNow(), actor.CorrelationId, Snapshot(row), null));
        db.Declarations.Remove(row);
        await db.SaveChangesAsync(ct);
        await transaction.CommitAsync(ct);
    }

    public async Task<DeclarationFileResponse> File(int id, string kind, CancellationToken ct)
    {
        var row = await db.Declarations.AsNoTracking().SingleOrDefaultAsync(x => x.Id == id, ct) ?? throw NotFound();
        if (kind == DeclarationFileKinds.UpoHtml)
        {
            if (row.UpoSha256 is null || row.FileStoreYear is not { } upoYear) throw Error(404, "declaration_file_missing", "Ta deklaracja nie ma UPO w formacie XML.");
            var upo = await files.Get(upoYear, row.UpoSha256, ct) ?? throw Error(404, "declaration_file_missing", "Pliku nie ma w bazie plików.");
            var upoName = row.UpoFileName ?? "UPO.xml";
            var html = JpkUpoHtml.Render(Encoding.UTF8.GetString(upo.Content), row.FileSha256, upoName)
                ?? throw Error(422, "upo_unreadable", "Pliku UPO nie da się odczytać jako poświadczenia z bramki JPK.");
            return new DeclarationFileResponse(Path.ChangeExtension(upoName, ".html"), "text/html", Convert.ToBase64String(Encoding.UTF8.GetBytes(html)));
        }
        var (sha, name, type) = kind switch
        {
            DeclarationFileKinds.Xml => (row.FileSha256, row.FileName ?? $"{row.DocumentNumber?.Replace('/', '_') ?? "deklaracja"}.xml", "application/xml"),
            DeclarationFileKinds.UpoXml => (row.UpoSha256, row.UpoFileName ?? "UPO.xml", "application/xml"),
            DeclarationFileKinds.UpoPdf => (row.UpoPdfSha256, row.UpoPdfFileName ?? "UPO.pdf", "application/pdf"),
            _ => throw Error(400, "validation_failed", "Nieznany rodzaj pliku.")
        };
        if (sha is null || row.FileStoreYear is not { } year) throw Error(404, "declaration_file_missing", "Ta deklaracja nie ma takiego pliku w bazie.");
        var stored = await files.Get(year, sha, ct) ?? throw Error(404, "declaration_file_missing", "Pliku nie ma w bazie plików.");
        return new DeclarationFileResponse(name, stored.ContentType ?? type, Convert.ToBase64String(stored.Content));
    }

    private static string Snapshot(Declaration x) => JsonSerializer.Serialize(new
    {
        x.Id,
        x.FormCode,
        x.FormVariant,
        x.Period,
        x.PeriodFrom,
        x.PeriodTo,
        x.IsOnDemand,
        x.CaseNumber,
        x.Purpose,
        x.DocumentNumber,
        x.TaxId,
        x.TaxOfficeCode,
        x.IsExternal,
        x.FileName,
        x.FilePath,
        x.ComputerName,
        FileSha256 = x.FileSha256 is null ? null : Convert.ToHexString(x.FileSha256),
        x.FileSize,
        x.FileStoreYear,
        x.Status,
        x.StatusChangedAtUtc,
        x.ReferenceNumber,
        x.GatewayEnvironment,
        x.SentAtUtc,
        x.GatewayStatusCode,
        x.GatewayStatusText,
        x.UpoReceiptDate,
        x.UpoReferenceNumber,
        x.UpoDocumentHash,
        x.UpoTaxOfficeCode,
        x.UpoFileName,
        UpoSha256 = x.UpoSha256 is null ? null : Convert.ToHexString(x.UpoSha256),
        x.UpoFromGateway,
        x.UpoPdfFileName,
        UpoPdfSha256 = x.UpoPdfSha256 is null ? null : Convert.ToHexString(x.UpoPdfSha256),
        x.TaxDue,
        x.Surplus,
        x.CarryForward,
        x.PreviousSurplus,
        x.CorrectsDeclarationId,
        x.Notes
    }, Json);
}
