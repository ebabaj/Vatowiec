using System.Globalization;
using System.Text.Json;
using Microsoft.EntityFrameworkCore;
using Vatowiec.Core.Application;
using Vatowiec.Core.Domain;
using Vatowiec.Core.Infrastructure.Contractors;
using Vatowiec.Core.Infrastructure.Persistence.Files;
using Vatowiec.SharedContracts;

namespace Vatowiec.Core.Infrastructure.Persistence;

// ADR-076: wysyłka deklaracji przez bramkę JPK MF. API przygotowuje paczkę (JpkPackageBuilder — sama kryptografia kluczem
// publicznym MF, bez połączenia z MF) i zapisuje ją w tax.DeclarationSubmissions/Parts; wysyła wyłącznie usługa Operations
// (metody „Gateway…” niżej). Zmiany wysyłek — w audit.DocumentChanges (RecordType „DeclarationSubmission”), kwota przychodu —
// w historii parametrów firmy (audit.CompanyProfileChanges), atomowo z wierszem. Środowisko bramki zapamiętuje wysyłka.
public sealed class DeclarationSubmissionService(CompanyDbContext db, CompanyFileStorage files, TimeProvider clock)
{
    private const string OperationKind = "DeclarationSubmission";
    public const string RecordType = "DeclarationSubmission";
    private static readonly JsonSerializerOptions Json = new(JsonSerializerDefaults.Web);

    private static DeclarationException Error(int status, string code, string message) => new(status, code, message);

    // Rok zeznania dla danych autoryzujących: rok złożenia dokumentu (czas polski) minus 2 (opis elementu Kwota w SIG-2008_v2-0.xsd).
    public static short AuthorizationYear(DateTimeOffset now) => (short)(PolishTime.Local(now).Year - 2);

    public static DeclarationSubmissionResponse Response(DeclarationSubmission x) => new(x.Id, x.DeclarationId, x.Environment, x.Method, x.Status,
        x.SignerName, x.SignatureVerified, x.SignedAtUtc, x.AuthorizationYear, x.DocumentFileName, x.PartCount, x.ReferenceNumber,
        x.GatewayStatusCode, x.GatewayStatusText, x.GatewayCheckedAtUtc, x.Error, x.Attempts, x.SentAtUtc, x.ActorName, x.CreatedAtUtc,
        Convert.ToBase64String(x.RowVersion), x.SessionExpiresAtUtc);

    public async Task<DeclarationSubmissionResponse[]> List(int declarationId, CancellationToken ct) =>
        [.. (await db.DeclarationSubmissions.AsNoTracking().Where(x => x.DeclarationId == declarationId).OrderByDescending(x => x.Id).ToListAsync(ct)).Select(Response)];

    private sealed record Person(bool IsNaturalPerson, string? TaxId, string? FirstName, string? LastName, DateOnly? BirthDate);

    // Firma (kontrahent 0) i kontakt „Właściciel” — jak Podmiot1 pliku JPK (ADR-067 §3.4).
    private async Task<Person> Owner(CancellationToken ct)
    {
        var company = await db.Contractors.AsNoTracking().Where(x => x.Id == 0).Select(x => new { x.TaxId, x.LegalFormId }).SingleOrDefaultAsync(ct);
        var owner = await db.ContractorContacts.AsNoTracking().Where(x => x.ContractorId == 0 && x.PositionId == ContactPosition.OwnerId)
            .OrderBy(x => x.Id).Select(x => new { x.FirstName, x.Name, x.BirthDate }).FirstOrDefaultAsync(ct);
        var taxId = company?.TaxId is { } tax ? new string([.. tax.Where(char.IsAsciiDigit)]) : null;
        return new(company?.LegalFormId == LegalForm.NaturalPersonId, taxId, owner?.FirstName?.Trim(), owner?.Name?.Trim(), owner?.BirthDate);
    }

    // ADR-088: wzory, dla których specyfikacja bramki MF nie przewiduje danych autoryzujących (JPK_ST, JPK_EWP sprzed 2022 r.).
    // Mówi o tym definicja, według której powstał plik (ADR-089), a przy plikach wcześniejszych i obcych — wzory znane programowi.
    private async Task<string[]> AuthDataProblems(Person person, Declaration row, CancellationToken ct)
    {
        var code = $"{row.FormCode} ({row.FormVariant})";
        var allowed = await db.DeclarationDefinitions.AsNoTracking().Where(x => x.DeclarationId == row.Id).Select(x => (bool?)x.AuthData).SingleOrDefaultAsync(ct)
            ?? JpkLedgerForms.BySystemCode(code)?.AuthData ?? JpkDefinitionDefaults.All.FirstOrDefault(x => x.Definition.SystemCode == code)?.Definition.AuthData;
        if (allowed == false)
            return [$"Plik {code} bramka MF przyjmuje tylko z podpisem (zaufanym albo kwalifikowanym) — bez danych autoryzujących."];
        if (!person.IsNaturalPerson)
            return ["Dane autoryzujące są tylko dla osoby fizycznej (forma działalności firmy — kontrahent 0). Firma podpisuje plik metadanych."];
        var problems = new List<string>();
        if (person.TaxId is not { Length: 10 }) problems.Add("Brak NIP firmy (kontrahent 0).");
        if (string.IsNullOrEmpty(person.FirstName) || string.IsNullOrEmpty(person.LastName) || person.BirthDate is null)
            problems.Add("Brak imienia, nazwiska albo daty urodzenia w kontakcie „Właściciel” firmy (kontrahent 0).");
        return [.. problems];
    }

    private static string DocumentType(Declaration row) => row.IsOnDemand ? JpkDocumentTypes.OnDemand : JpkDocumentTypes.Standard;

    // Dlaczego nie można teraz zlecić wysyłki (null — można).
    private async Task<string?> Blocking(Declaration row, string environment, CancellationToken ct)
    {
        if (EDeclarationForms.IsKnown(row.FormCode))
            return $"{row.FormCode} nie przechodzi przez bramkę JPK. Wyślij plik na stronie Ministerstwa Finansów, a potem wpisz numer referencyjny i dołącz UPO.";
        if (row.FileSha256 is null || row.FileStoreYear is null) return "Ta deklaracja nie ma pliku w bazie plików — nie ma czego wysłać.";
        if (await db.DeclarationSubmissions.AnyAsync(x => x.DeclarationId == row.Id &&
                (x.Status == DeclarationSubmissionStatus.ToSign || x.Status == DeclarationSubmissionStatus.Ready || x.Status == DeclarationSubmissionStatus.Sending), ct))
            return "Wysyłka tej deklaracji jest już w toku — dokończ ją albo anuluj.";
        if (environment == JpkGatewayEnvironment.Production && row.Status is not (DeclarationStatus.Created or DeclarationStatus.Rejected))
            return "Deklaracja ma status „" + DeclarationStatuses.Label(row.Status) + "” — do bramki PRODUKCJA wysyła się plik wytworzony albo odrzucony.";
        return null;
    }

    public async Task<DeclarationSubmissionOptionsResponse> Options(int declarationId, string environment, bool canSubmit, bool canSeeAmount, CancellationToken ct)
    {
        var row = await db.Declarations.AsNoTracking().SingleOrDefaultAsync(x => x.Id == declarationId, ct)
            ?? throw Error(404, "declaration_not_found", "Nie znaleziono deklaracji. Odśwież listę.");
        var person = await Owner(ct);
        var year = AuthorizationYear(clock.GetUtcNow());
        var amount = canSeeAmount ? await db.AuthorizationIncomes.AsNoTracking().Where(x => x.Year == year).Select(x => (decimal?)x.Amount).SingleOrDefaultAsync(ct) : null;
        var blocking = await Blocking(row, environment, ct)
            ?? (canSubmit ? null : "Wysyłkę zleca osoba z prawem firmy „Wysyłka deklaracji”.");
        return new(declarationId, environment, blocking is null, blocking, person.IsNaturalPerson, person.TaxId, person.FirstName, person.LastName,
            person.BirthDate, year, canSeeAmount, amount, await AuthDataProblems(person, row, ct), await List(declarationId, ct));
    }

    // Zlecenie wysyłki: paczka (części AES i InitUpload) w bazie firmy. Dane autoryzujące — od razu do wysłania;
    // podpis — plik metadanych czeka na podpis poza programem. Ponowienie tej samej operacji zwraca zapisany wynik.
    public async Task<(DeclarationSubmissionResponse Result, bool Replay)> Create(int declarationId, DeclarationSubmissionRequest? request, string environment,
        DeclarationActor actor, CancellationToken ct)
    {
        if (request is null || request.OperationId == Guid.Empty) throw Error(400, "operation_key_missing", "Brak klucza operacji.");
        if (!DeclarationSubmissionMethod.All.Contains(request.Method)) throw Error(400, "validation_failed", "Wybierz sposób uwierzytelnienia: dane autoryzujące albo podpis.");
        if (!JpkGatewayEnvironment.All.Contains(environment)) throw Error(503, "jpk_gateway_not_configured", "Brak ustawień bramki JPK w Ustawieniach instalacji.");
        if (environment == JpkGatewayEnvironment.Production && !request.ConfirmProduction)
            throw Error(400, "production_confirmation_required", "Potwierdź wysyłkę do bramki PRODUKCJA — deklaracja zostanie złożona w urzędzie skarbowym.");
        // Ponowienie zwraca wynik tylko dla tego samego zlecenia. Skrót zawiera klucz operacji, więc nie da się po nim porównać kwot różnych zleceń.
        var hash = IdentifierChecks.Hash(JsonSerializer.Serialize(new { request.OperationId, declarationId, request.Method, request.Amount, environment }, Json));
        if (await Previous(request.OperationId, actor, ct) is { } done) return (Replay(done, hash), true);

        var row = await db.Declarations.AsNoTracking().SingleOrDefaultAsync(x => x.Id == declarationId, ct)
            ?? throw Error(404, "declaration_not_found", "Nie znaleziono deklaracji. Odśwież listę.");
        if (await Blocking(row, environment, ct) is { } blocking) throw Error(409, "declaration_submission_blocked", blocking);
        var now = clock.GetUtcNow();
        var year = AuthorizationYear(now);
        JpkAuthorization? authorization = null;
        if (request.Method == DeclarationSubmissionMethod.AuthData)
        {
            var person = await Owner(ct);
            if (await AuthDataProblems(person, row, ct) is { Length: > 0 } problems) throw Error(400, "authorization_data_missing", string.Join(" ", problems));
            if (request.Amount is not { } amount) throw Error(400, "validation_failed", $"Podaj kwotę przychodu z zeznania za {year} r.");
            authorization = new(person.TaxId, null, person.FirstName!, person.LastName!, person.BirthDate!.Value, amount);
            if (JpkPackageBuilder.AuthorizationErrors(authorization) is { Count: > 0 } errors) throw Error(400, "validation_failed", string.Join(" ", errors));
        }
        var stored = await files.Get(row.FileStoreYear!.Value, row.FileSha256!, ct)
            ?? throw Error(404, "declaration_file_missing", "Pliku deklaracji nie ma w bazie plików.");
        JpkPackage package;
        try
        {
            using var certificate = JpkGatewayFiles.Certificate(environment, now);
            package = JpkPackageBuilder.Build(stored.Content, row.FileName ?? row.DocumentNumber?.Replace('/', '_') ?? "JPK", certificate, authorization, now,
                documentType: DocumentType(row));
        }
        catch (JpkPackageException error) { throw Error(400, "jpk_package_invalid", error.Message); }

        await using var transaction = await db.Database.BeginTransactionAsync(ct);
        await CompanyWriteLock.Acquire(db, "Declarations", ct);
        if (await Previous(request.OperationId, actor, ct) is { } again) return (Replay(again, hash), true);
        var current = await db.Declarations.AsNoTracking().SingleOrDefaultAsync(x => x.Id == declarationId, ct)
            ?? throw Error(404, "declaration_not_found", "Nie znaleziono deklaracji. Odśwież listę.");
        if (await Blocking(current, environment, ct) is { } nowBlocking) throw Error(409, "declaration_submission_blocked", nowBlocking);
        if (authorization is not null) await RememberAmount(year, authorization.Amount, actor, now, ct);
        var submission = new DeclarationSubmission
        {
            DeclarationId = declarationId,
            Environment = environment,
            DocumentType = DocumentType(row),
            Method = request.Method,
            Status = authorization is null ? DeclarationSubmissionStatus.ToSign : DeclarationSubmissionStatus.Ready,
            InitUpload = package.InitUpload,
            AuthorizationYear = authorization is null ? null : year,
            DocumentFileName = package.DocumentFileName,
            PartCount = package.Parts.Count,
            ActorId = actor.Id,
            ActorIssuerId = actor.Issuer,
            ActorName = actor.Name
        };
        db.DeclarationSubmissions.Add(submission);
        await db.SaveChangesAsync(ct);
        db.DeclarationSubmissionParts.AddRange(package.Parts.Select(p => new DeclarationSubmissionPart
        { SubmissionId = submission.Id, OrdinalNumber = p.OrdinalNumber, FileName = p.FileName, Md5Base64 = p.Md5Base64, Content = p.Content }));
        db.DocumentChanges.Add(new DocumentChange(RecordType, submission.Id, actor.Id, actor.Issuer, actor.Name, now, actor.CorrelationId, null, Snapshot(submission)));
        await db.SaveChangesAsync(ct);
        var result = Response(submission);
        db.IdempotentOperations.Add(new IdempotentOperation(request.OperationId, actor.Id, actor.Issuer, hash, null,
            JsonSerializer.Serialize(result, Json), OperationKind));
        await db.SaveChangesAsync(ct);
        await transaction.CommitAsync(ct);
        return (result, false);
    }

    // Kwota przychodu zapamiętana dla roku zeznania (ADR-076 §4.1) — w transakcji wywołującego.
    private async Task RememberAmount(short year, decimal amount, DeclarationActor actor, DateTimeOffset now, CancellationToken ct)
    {
        var income = await db.AuthorizationIncomes.SingleOrDefaultAsync(x => x.Year == year, ct);
        if (income?.Amount == amount) return;
        var before = income is null ? "{}" : IncomeSnapshot(income);
        if (income is null) { income = new AuthorizationIncome { Year = year }; db.AuthorizationIncomes.Add(income); }
        income.Amount = amount;
        db.CompanyProfileChanges.Add(new CompanyProfileChange(actor.Id, actor.Issuer, actor.Name, now, actor.CorrelationId, before, IncomeSnapshot(income)));
    }

    private static string IncomeSnapshot(AuthorizationIncome x) => JsonSerializer.Serialize(new { AuthorizationIncome = new { x.Year, x.Amount } }, Json);

    public async Task<DeclarationSubmissionFileResponse> InitUploadFile(int submissionId, CancellationToken ct)
    {
        var row = await db.DeclarationSubmissions.AsNoTracking().SingleOrDefaultAsync(x => x.Id == submissionId, ct) ?? throw NotFound();
        var stem = Path.GetFileNameWithoutExtension(row.DocumentFileName);
        return new($"{stem}_metadane_do_podpisu.xml", Convert.ToBase64String(row.InitUpload));
    }

    private static DeclarationException NotFound() => Error(404, "declaration_submission_not_found", "Nie znaleziono wysyłki. Odśwież okno.");

    // Podpisany poza programem plik metadanych — sprawdzony (JpkSignedMetadata) i zapisany bez zmian; wysyłka czeka na Operations.
    public async Task<DeclarationSubmissionResponse> Sign(int submissionId, DeclarationSignedRequest? request, DeclarationActor actor, CancellationToken ct)
    {
        if (request is null || string.IsNullOrWhiteSpace(request.ContentBase64)) throw Error(400, "validation_failed", "Wskaż podpisany plik metadanych.");
        byte[] content;
        try { content = Convert.FromBase64String(request.ContentBase64); }
        catch (FormatException) { throw Error(400, "validation_failed", "Nieprawidłowa treść pliku."); }
        await using var transaction = await db.Database.BeginTransactionAsync(ct);
        await CompanyWriteLock.Acquire(db, "Declarations", ct);
        var row = await db.DeclarationSubmissions.SingleOrDefaultAsync(x => x.Id == submissionId, ct) ?? throw NotFound();
        if (Convert.ToBase64String(row.RowVersion) != request.RowVersion)
            throw Error(409, "declaration_submission_changed", "Wysyłka zmieniła się w tym czasie. Odśwież okno.");
        if (row.Status != DeclarationSubmissionStatus.ToSign)
            throw Error(409, "declaration_submission_state", "Ta wysyłka nie czeka na podpis (" + DeclarationSubmissionStatuses.Label(row.Status) + ").");
        var check = JpkSignedMetadata.Check(content, row.InitUpload);
        if (!check.Ok) throw Error(400, "signed_metadata_invalid", check.Error!);
        var before = Snapshot(row);
        var now = clock.GetUtcNow();
        row.SignedInitUpload = content;
        row.SignerName = Clean(check.Signer, 256);
        row.SignatureForm = check.Form;
        row.SignatureVerified = check.Verified;
        row.SignedAtUtc = check.SigningTime ?? now;
        row.Status = DeclarationSubmissionStatus.Ready;
        row.Error = null;
        db.DocumentChanges.Add(new DocumentChange(RecordType, row.Id, actor.Id, actor.Issuer, actor.Name, now, actor.CorrelationId, before, Snapshot(row)));
        await db.SaveChangesAsync(ct);
        await transaction.CommitAsync(ct);
        return Response(row);
    }

    // Anulować można wysyłkę, która jeszcze nie trafiła do bramki (czeka na podpis albo na wysłanie).
    public async Task<DeclarationSubmissionResponse> Cancel(int submissionId, DeclarationSubmissionCancelRequest? request, DeclarationActor actor, CancellationToken ct)
    {
        await using var transaction = await db.Database.BeginTransactionAsync(ct);
        await CompanyWriteLock.Acquire(db, "Declarations", ct);
        var row = await db.DeclarationSubmissions.SingleOrDefaultAsync(x => x.Id == submissionId, ct) ?? throw NotFound();
        if (Convert.ToBase64String(row.RowVersion) != request?.RowVersion)
            throw Error(409, "declaration_submission_changed", "Wysyłka zmieniła się w tym czasie. Odśwież okno.");
        if (row.Status is not (DeclarationSubmissionStatus.ToSign or DeclarationSubmissionStatus.Ready))
            throw Error(409, "declaration_submission_state", row.Status == DeclarationSubmissionStatus.Sending
                ? "Wysyłka trwa — usługa VATowca przesyła plik do bramki MF. Nie można jej przerwać."
                : "Tej wysyłki nie można anulować (" + DeclarationSubmissionStatuses.Label(row.Status) + ").");
        var before = Snapshot(row);
        row.Status = DeclarationSubmissionStatus.Cancelled;
        await db.DeclarationSubmissionParts.Where(x => x.SubmissionId == row.Id).ExecuteDeleteAsync(ct);
        db.DocumentChanges.Add(new DocumentChange(RecordType, row.Id, actor.Id, actor.Issuer, actor.Name, clock.GetUtcNow(), actor.CorrelationId, before, Snapshot(row)));
        await db.SaveChangesAsync(ct);
        await transaction.CommitAsync(ct);
        return Response(row);
    }

    // Stabilizacja 2 (decyzja właściciela 2026-12-12): wysyłka z wynikiem nieustalonym (numer sesji, bramka nie potwierdza
    // stanu) — użytkownik, po wyjaśnieniu poza programem, że plik nie dotarł do MF, kończy ją jako niewysłaną i może zlecić
    // nową. Tylko gdy sesja MF wygasła (nikt jej już nie domknie) i usługa Operations jej teraz nie sprawdza (następna próba
    // w przyszłości) — bez wyścigu z usługą. Numer sesji i poprzedni opis zostają w wysyłce i w audycie.
    public async Task<DeclarationSubmissionResponse> Abandon(int submissionId, DeclarationSubmissionAbandonRequest? request, DeclarationActor actor, CancellationToken ct)
    {
        var note = Clean(request?.Note, 500) ?? throw Error(400, "declaration_submission_note", "Wpisz, jak ustalono, że deklaracja nie dotarła do MF.");
        await using var transaction = await db.Database.BeginTransactionAsync(ct);
        await CompanyWriteLock.Acquire(db, "Declarations", ct);
        var row = await db.DeclarationSubmissions.SingleOrDefaultAsync(x => x.Id == submissionId, ct) ?? throw NotFound();
        if (Convert.ToBase64String(row.RowVersion) != request?.RowVersion)
            throw Error(409, "declaration_submission_changed", "Wysyłka zmieniła się w tym czasie. Odśwież okno.");
        if (row.Status != DeclarationSubmissionStatus.Sending || row.ReferenceNumber is null)
            throw Error(409, "declaration_submission_state", "Jako niewysłaną można zakończyć tylko przerwaną wysyłkę z numerem sesji bramki MF (" +
                DeclarationSubmissionStatuses.Label(row.Status) + ").");
        var now = clock.GetUtcNow();
        if (row.SessionExpiresAtUtc is { } expires && expires > now)
            throw Error(409, "declaration_submission_session_open", "Sesja w bramce MF jest jeszcze otwarta (do " +
                PolishTime.Local(expires).ToString("yyyy-MM-dd HH:mm", CultureInfo.InvariantCulture) +
                ") — usługa VATowca może jeszcze dokończyć wysyłkę. Spróbuj po tym czasie.");
        if (row.NextAttemptAtUtc is not { } next || next <= now)
            throw Error(409, "declaration_submission_busy", "Usługa VATowca właśnie sprawdza tę wysyłkę. Odśwież okno za chwilę i spróbuj ponownie.");
        var before = Snapshot(row);
        row.Status = DeclarationSubmissionStatus.Failed;
        var text = "Zakończono ręcznie jako niewysłaną: " + note + (row.Error is { Length: > 0 } previous ? " Wcześniej: " + previous : "");
        row.Error = text.Length <= 2000 ? text : text[..2000];
        row.NextAttemptAtUtc = null;
        await db.DeclarationSubmissionParts.Where(x => x.SubmissionId == row.Id).ExecuteDeleteAsync(ct);
        db.DocumentChanges.Add(new DocumentChange(RecordType, row.Id, actor.Id, actor.Issuer, actor.Name, now, actor.CorrelationId, before, Snapshot(row)));
        await db.SaveChangesAsync(ct);
        await transaction.CommitAsync(ct);
        return Response(row);
    }

    public async Task<AuthorizationIncomeResponse[]> Incomes(CancellationToken ct) =>
        [.. (await db.AuthorizationIncomes.AsNoTracking().OrderByDescending(x => x.Year).ToListAsync(ct))
            .Select(x => new AuthorizationIncomeResponse(x.Year, x.Amount, Convert.ToBase64String(x.RowVersion)))];

    private static DeclarationSubmissionResponse Replay(IdempotentOperation previous, string hash) =>
        previous.RequestHash == hash ? JsonSerializer.Deserialize<DeclarationSubmissionResponse>(previous.ResponseJson, Json)!
            : throw Error(409, "operation_payload_mismatch", "Ta operacja została już zapisana z innymi danymi. Odśwież okno i zleć wysyłkę ponownie.");

    private Task<IdempotentOperation?> Previous(Guid operationId, DeclarationActor actor, CancellationToken ct) =>
        db.IdempotentOperations.AsNoTracking().SingleOrDefaultAsync(x => x.ActorId == actor.Id && x.ActorIssuerId == actor.Issuer &&
            x.OperationKind == OperationKind && x.OperationId == operationId, ct);

    private static string? Clean(string? text, int max) => text?.Trim() is { Length: > 0 } value ? value.Length <= max ? value : value[..max] : null;

    public static string Snapshot(DeclarationSubmission x) => JsonSerializer.Serialize(new
    {
        x.Id,
        x.DeclarationId,
        x.Environment,
        x.DocumentType,
        x.Method,
        x.Status,
        x.SignerName,
        x.SignatureForm,
        x.SignatureVerified,
        x.SignedAtUtc,
        x.AuthorizationYear,
        x.DocumentFileName,
        x.PartCount,
        x.ReferenceNumber,
        x.GatewayStatusCode,
        x.GatewayStatusText,
        x.Error,
        x.Attempts,
        x.SentAtUtc
    }, Json);

    // --- usługa Operations ---

    public static readonly TimeSpan RetryDelay = TimeSpan.FromMinutes(2);
    public const int MaxAttempts = 5;

    // Wysyłki do obsłużenia: gotowe do wysłania, przerwane w trakcie i wysłane na TEST bez kodu końcowego (status w samej wysyłce).
    public static async Task<DeclarationSubmission[]> GatewayDue(CompanyDbContext db, DateTimeOffset now, TimeSpan statusInterval, CancellationToken ct)
    {
        var rows = await db.DeclarationSubmissions.AsNoTracking().Where(x =>
                ((x.Status == DeclarationSubmissionStatus.Ready || x.Status == DeclarationSubmissionStatus.Sending) && (x.NextAttemptAtUtc == null || x.NextAttemptAtUtc <= now)) ||
                (x.Status == DeclarationSubmissionStatus.Sent && x.Environment == JpkGatewayEnvironment.Test && x.ReferenceNumber != null &&
                    (x.GatewayStatusCode == null || x.GatewayStatusCode < 200 || (x.GatewayStatusCode > 300 && x.GatewayStatusCode < 400))))
            .OrderBy(x => x.Id).ToArrayAsync(ct);
        return [.. rows.Where(x => x.Status != DeclarationSubmissionStatus.Sent ||
            JpkGatewayRules.IsDue(x.GatewayStatusCode, x.GatewayCheckedAtUtc, x.SentAtUtc ?? x.CreatedAtUtc, now, statusInterval))];
    }

    public static Task<DeclarationSubmissionPart[]> Parts(CompanyDbContext db, int submissionId, CancellationToken ct) =>
        db.DeclarationSubmissionParts.AsNoTracking().Where(x => x.SubmissionId == submissionId).OrderBy(x => x.OrdinalNumber).ToArrayAsync(ct);

    // Zmiana wysyłki przez usługę Operations — z audytem, pod blokadą tabeli deklaracji; null — wysyłka zmieniła się w tym czasie.
    public async Task<DeclarationSubmission?> GatewayUpdate(int submissionId, string expectedStatus, Action<DeclarationSubmission, DateTimeOffset> change,
        DeclarationActor actor, CancellationToken ct)
    {
        await using var transaction = await db.Database.BeginTransactionAsync(ct);
        await CompanyWriteLock.Acquire(db, "Declarations", ct);
        var row = await db.DeclarationSubmissions.SingleOrDefaultAsync(x => x.Id == submissionId, ct);
        if (row is null || row.Status != expectedStatus) return null;
        var before = Snapshot(row);
        var now = clock.GetUtcNow();
        change(row, now);
        var after = Snapshot(row);
        if (after != before)
            db.DocumentChanges.Add(new DocumentChange(RecordType, row.Id, actor.Id, actor.Issuer, actor.Name, now, actor.CorrelationId, before, after));
        if (row.Status is DeclarationSubmissionStatus.Sent or DeclarationSubmissionStatus.Failed or DeclarationSubmissionStatus.Cancelled)
            await db.DeclarationSubmissionParts.Where(x => x.SubmissionId == row.Id).ExecuteDeleteAsync(ct);
        if (row.Status == DeclarationSubmissionStatus.Sent && expectedStatus != DeclarationSubmissionStatus.Sent && row.Environment == JpkGatewayEnvironment.Production)
            await MarkDeclarationSent(row, actor, now, ct);
        await db.SaveChangesAsync(ct);
        await transaction.CommitAsync(ct);
        return row;
    }

    // Stabilizacja 2: odłożenie wysyłki po awarii bramki albo nieoczekiwanym błędzie usługi — bez zmiany stanu wysyłki
    // (nie oznacza błędu końcowego ani nie otwiera nowej sesji). Ready/Sending: następna próba najwcześniej po delay
    // (późniejszy termin już zapisany zostaje); Sent (TEST): czas sprawdzenia, kolejne według zwykłego odstępu.
    public async Task<DeclarationSubmission?> GatewayDefer(int submissionId, string message, TimeSpan delay, DeclarationActor actor, CancellationToken ct)
    {
        var current = await db.DeclarationSubmissions.AsNoTracking().Where(x => x.Id == submissionId).Select(x => x.Status).SingleOrDefaultAsync(ct);
        if (current is not (DeclarationSubmissionStatus.Ready or DeclarationSubmissionStatus.Sending or DeclarationSubmissionStatus.Sent)) return null;
        return await GatewayUpdate(submissionId, current, (row, now) =>
        {
            row.Error = message.Length <= 2000 ? message : message[..2000];
            if (row.Status == DeclarationSubmissionStatus.Sent) row.GatewayCheckedAtUtc = now;
            else if (row.NextAttemptAtUtc is not { } next || next < now + delay) row.NextAttemptAtUtc = now + delay;
        }, actor, ct);
    }

    // PRODUKCJA: deklaracja dostaje numer referencyjny, środowisko i status „Wysłany” — dalej status i UPO jak w ADR-074.
    // TEST nie zmienia deklaracji (decyzja właściciela).
    private async Task MarkDeclarationSent(DeclarationSubmission submission, DeclarationActor actor, DateTimeOffset now, CancellationToken ct)
    {
        var declaration = await db.Declarations.SingleOrDefaultAsync(x => x.Id == submission.DeclarationId, ct);
        if (declaration is null) return;
        var before = DeclarationSnapshot(declaration);
        declaration.ReferenceNumber = submission.ReferenceNumber;
        declaration.GatewayEnvironment = JpkGatewayEnvironment.Production;
        (declaration.GatewayStatusCode, declaration.GatewayStatusText, declaration.GatewayCheckedAtUtc) = (submission.GatewayStatusCode, submission.GatewayStatusText, null);
        declaration.SentAtUtc = submission.SentAtUtc ?? now;
        if (declaration.Status is DeclarationStatus.Created or DeclarationStatus.Rejected) (declaration.Status, declaration.StatusChangedAtUtc) = (DeclarationStatus.Sent, now);
        db.DocumentChanges.Add(new DocumentChange("Declaration", declaration.Id, actor.Id, actor.Issuer, actor.Name, now, actor.CorrelationId, before, DeclarationSnapshot(declaration)));
    }

    private static string DeclarationSnapshot(Declaration x) => JsonSerializer.Serialize(new
    { x.Id, x.Status, x.ReferenceNumber, x.GatewayEnvironment, x.SentAtUtc, x.GatewayStatusCode, x.GatewayStatusText }, Json);

    public static string Text(int code, string? message) =>
        string.Create(CultureInfo.InvariantCulture, $"Bramka MF: kod {code}{(string.IsNullOrWhiteSpace(message) ? "" : " — " + message.Trim())}");
}
