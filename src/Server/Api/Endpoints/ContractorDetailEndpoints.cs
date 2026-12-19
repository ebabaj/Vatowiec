using System.Security.Claims;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using Microsoft.AspNetCore.Antiforgery;
using Microsoft.Data.SqlClient;
using Microsoft.EntityFrameworkCore;
using Vatowiec.Core.Application;
using Vatowiec.Core.Domain;
using Vatowiec.Core.Infrastructure.Contractors;
using Vatowiec.Core.Infrastructure.Persistence;
using Vatowiec.SharedContracts;
using static Vatowiec.Core.Infrastructure.Contractors.ContractorDetailMapping;

using static Vatowiec.Api.Endpoints.EndpointResults;

namespace Vatowiec.Api.Endpoints;

public static class ContractorDetailEndpoints
{
    private static readonly JsonSerializerOptions Json = new(JsonSerializerDefaults.Web);
    public static void MapContractorDetails(this RouteGroupBuilder companies)
    {
        var types = companies.MapGroup("/{companyId:guid}/address-types").AddEndpointFilter(CompanyEndpoints.ValidateCompanySource);
        types.MapGet("", async (Guid companyId, HttpContext http, CompanyDatabaseResolver resolver, IWebHostEnvironment env) =>
        {
            await using var db = await Resolve(companyId, http, resolver, env, false);
            return Results.Ok(await db.Context.AddressTypes.AsNoTracking().OrderBy(x => x.Name)
                .Select(x => new AddressTypeResponse(x.Id, x.Name)).ToArrayAsync(http.RequestAborted));
        });
        types.MapPost("", AddType);
        foreach (var kind in new[] { "addresses", "contacts", "bank-accounts" })
        {
            var group = companies.MapGroup("/{companyId:guid}/contractors/{contractorId:int}/" + kind)
                .AddEndpointFilter(CompanyEndpoints.ValidateCompanySource);
            if (kind == "bank-accounts") group.MapPost("/validate", ValidateBankAccount);
            group.MapGet("", (Guid companyId, int contractorId, HttpContext http, CompanyDatabaseResolver resolver,
                IWebHostEnvironment env, IBankAccountValidator validator, int offset = 0, int limit = 50) => List(companyId, contractorId, kind, offset, limit, http, resolver, env, validator));
            group.MapGet("/{detailId:int}", (Guid companyId, int contractorId, int detailId, HttpContext http,
                CompanyDatabaseResolver resolver, IWebHostEnvironment env, IBankAccountValidator validator) => Get(companyId, contractorId, detailId, kind, http, resolver, env, validator));
            group.MapPost("", (Guid companyId, int contractorId, DetailWriteRequest value, HttpContext http,
                CompanyDatabaseResolver resolver, IWebHostEnvironment env, IAntiforgery csrf, SystemDbContext system, TimeProvider clock, IBankAccountValidator validator) =>
                Write(companyId, contractorId, null, kind, value, http, resolver, env, csrf, system, clock, validator));
            group.MapPut("/{detailId:int}", (Guid companyId, int contractorId, int detailId, DetailWriteRequest value, HttpContext http,
                CompanyDatabaseResolver resolver, IWebHostEnvironment env, IAntiforgery csrf, SystemDbContext system, TimeProvider clock, IBankAccountValidator validator) =>
                Write(companyId, contractorId, detailId, kind, value, http, resolver, env, csrf, system, clock, validator));
        }
    }
    private static async Task<IResult> ValidateBankAccount(Guid companyId, int contractorId,
        BankAccountValidationRequest value, HttpContext http, CompanyDatabaseResolver resolver,
        IWebHostEnvironment env, IAntiforgery csrf, IBankAccountValidator validator, IBankDirectory directory)
    {
        await using var access = await Resolve(companyId, http, resolver, env, false);
        if (!await csrf.IsValidRequest(http)) return Error(400, "csrf_invalid", "Nie potwierdzono żądania.");
        if (string.IsNullOrWhiteSpace(value.AccountNumber) || value.AccountNumber.Length > 100)
            return Error(400, "validation_failed", "Wpisz numer rachunku, najwyżej 100 znaków.");
        if (!await access.Context.Contractors.AnyAsync(x => x.Id == contractorId, http.RequestAborted))
            return Error(404, "contractor_not_found", "Nie znaleziono kontrahenta.");
        var check = validator.Validate(value.AccountNumber);
        var response = ValidationResponse(check);
        if (check.PolishClearingNumber is { } clearingNumber)
        {
            var bank = await directory.Find(clearingNumber, http.RequestAborted);
            response = response with { BankLookup = new(bank.Status, bank.Message, bank.ClearingNumber, bank.BankName, bank.Bics ?? []) };
        }
        return Results.Ok(response);
    }
    private static Task<AuthorizedCompanyDatabase> Resolve(Guid id, HttpContext http, CompanyDatabaseResolver resolver,
        IWebHostEnvironment env, bool edit) => resolver.Resolve(http.UserId(), id,
        CompanyPermission.ViewContractors | (edit ? CompanyPermission.EditContractors : CompanyPermission.None), env.IsDevelopment(), http.RequestAborted);
    private static string Hash(string text) => Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(text)));
    private static async Task<List<object>> Rows(CompanyDbContext db, int contractorId, string kind, int offset, int limit, CancellationToken ct)
    {
        return kind switch
        {
            "addresses" => (await db.ContractorAddresses.Where(x => x.ContractorId == contractorId).OrderBy(x => x.Id).Skip(offset).Take(limit).ToListAsync(ct)).Cast<object>().ToList(),
            "contacts" => (await db.ContractorContacts.Where(x => x.ContractorId == contractorId).OrderBy(x => x.Id).Skip(offset).Take(limit).ToListAsync(ct)).Cast<object>().ToList(),
            _ => (await db.ContractorBankAccounts.Where(x => x.ContractorId == contractorId).OrderBy(x => x.Id).Skip(offset).Take(limit).ToListAsync(ct)).Cast<object>().ToList()
        };
    }
    private static async Task<object?> Find(CompanyDbContext db, int owner, int id, string kind, CancellationToken ct) => kind switch
    {
        "addresses" => await db.ContractorAddresses.SingleOrDefaultAsync(x => x.ContractorId == owner && x.Id == id, ct),
        "contacts" => await db.ContractorContacts.SingleOrDefaultAsync(x => x.ContractorId == owner && x.Id == id, ct),
        _ => await db.ContractorBankAccounts.SingleOrDefaultAsync(x => x.ContractorId == owner && x.Id == id, ct)
    };
    private static async Task<IResult> List(Guid companyId, int contractorId, string kind, int offset, int limit,
        HttpContext http, CompanyDatabaseResolver resolver, IWebHostEnvironment env, IBankAccountValidator validator)
    {
        await using var access = await Resolve(companyId, http, resolver, env, false);
        if (offset < 0 || limit is < 1 or > 100) return Error(400, "invalid_filter", "Nieprawidłowa strona.");
        if (!await access.Context.Contractors.AnyAsync(x => x.Id == contractorId, http.RequestAborted)) return Error(404, "contractor_not_found", "Nie znaleziono kontrahenta.");
        return Results.Ok((await Rows(access.Context, contractorId, kind, offset, limit, http.RequestAborted)).Select(x => Response(x, kind, companyId, contractorId, validator)));
    }
    private static async Task<IResult> Get(Guid companyId, int contractorId, int detailId, string kind,
        HttpContext http, CompanyDatabaseResolver resolver, IWebHostEnvironment env, IBankAccountValidator validator)
    {
        await using var access = await Resolve(companyId, http, resolver, env, false);
        var row = await Find(access.Context, contractorId, detailId, kind, http.RequestAborted);
        return row is null ? Error(404, "detail_not_found", "Nie znaleziono pozycji u tego kontrahenta.") : Results.Ok(Response(row, kind, companyId, contractorId, validator));
    }
    private static async Task<IResult> Write(Guid companyId, int contractorId, int? detailId, string kind, DetailWriteRequest value,
        HttpContext http, CompanyDatabaseResolver resolver, IWebHostEnvironment env, IAntiforgery csrf, SystemDbContext system, TimeProvider clock, IBankAccountValidator validator)
    {
        await using var access = await Resolve(companyId, http, resolver, env, true);
        if (!await csrf.IsValidRequest(http)) return Error(400, "csrf_invalid", "Nie potwierdzono żądania.");
        if (value.Data is null) return Error(400, "validation_failed", "Brak danych formularza.");
        var data = value.Data;
        if (kind == "bank-accounts" && data.AccountNumber is not null)
            data = data with { AccountNumber = BankAccountPreparation.Normalize(data.AccountNumber), CurrencyCode = string.IsNullOrWhiteSpace(data.CurrencyCode) ? null : data.CurrencyCode.Trim().ToUpperInvariant() };
        var errors = new Dictionary<string, string[]>();
        byte[] version = [];
        if (detailId.HasValue)
        {
            if (value.Id != detailId || detailId <= 0) errors["Id"] = ["Niezgodny identyfikator pozycji."];
            version = EndpointResults.RowVersion(value.RowVersion);
            if (version.Length != 8) errors["RowVersion"] = ["Otwórz pozycję ponownie, aby pobrać jej wersję."];
            if (value.OperationId.HasValue) errors["OperationId"] = ["Klucz tworzenia nie dotyczy edycji."];
        }
        else if (value.Id != 0 || value.OperationId is null || value.OperationId == Guid.Empty || value.RowVersion is not null)
            errors["OperationId"] = ["Nowa pozycja wymaga Id=0, klucza tworzenia i braku RowVersion."];
        if (errors.Count != 0) return Results.Json(new { code = "validation_failed", errors }, statusCode: 400);
        var db = access.Context;
        var issuer = await system.InstallationIssuer(http.RequestAborted);
        if (issuer == Guid.Empty || string.IsNullOrWhiteSpace(http.User.Identity?.Name)) return Error(503, "audit_identity_unavailable", "Zapis zablokowany: brak identyfikacji wykonawcy.");
        await using var transaction = await db.Database.BeginTransactionAsync(http.RequestAborted);
        try
        {
            await CompanyWriteLock.Acquire(db, "ContractorDetails", http.RequestAborted);
            if (!await db.Contractors.AnyAsync(x => x.Id == contractorId, http.RequestAborted)) return Error(404, "contractor_not_found", "Nie znaleziono kontrahenta.");
            var entity = detailId.HasValue ? await Find(db, contractorId, detailId.Value, kind, http.RequestAborted) : null;
            if (detailId.HasValue && entity is null) return Error(404, "detail_not_found", "Nie znaleziono pozycji.");
            if (detailId.HasValue && !Version(entity!).SequenceEqual(version)) return Conflict(entity!, kind, companyId, contractorId, validator);
            var original = entity is null ? null : Values(entity);
            errors = DetailValidation.Validate(kind, data, original);
            if (errors.Count != 0) return Results.Json(new { code = "validation_failed", errors }, statusCode: 400);
            if (kind == "contacts") data = data with
            {
                Phone = original is null
                ? PhoneNumberService.NormalizeForStorage(data.Phone) : PhoneNumberService.NormalizeForUpdate(data.Phone, original.Phone)
            };
            var normalized = New(kind, contractorId, data);
            Apply(normalized, data);
            var fingerprint = Hash(JsonSerializer.Serialize(new { kind, contractorId, Data = Values(normalized) }));
            var check = kind == "bank-accounts" ? validator.Validate(data.AccountNumber!) : null;
            var warningHash = Hash(JsonSerializer.Serialize(new
            {
                check,
                fingerprint,
                companyId,
                contractorId,
                ActorId = http.UserId(),
                issuer,
                value.Id,
                value.RowVersion,
                value.OperationId
            }));
            var warning = check?.RequiresWarning == true;
            if (!detailId.HasValue)
            {
                var previous = await db.IdempotentOperations.SingleOrDefaultAsync(x => x.ActorId == http.UserId() && x.ActorIssuerId == issuer && x.OperationKind == Type(kind) && x.OperationId == value.OperationId, http.RequestAborted);
                if (previous is not null) return previous.RequestHash == fingerprint ? Results.Content(previous.ResponseJson, "application/json", statusCode: 200)
                    : Error(409, "operation_payload_mismatch", "Ta operacja została już zapisana z innymi danymi. Odśwież listę.");
            }
            entity ??= normalized;
            if (warning)
            {
                if (!value.AcceptWarning || value.WarningHash != warningHash)
                    return Results.Json(new { code = "bank_warning", message = check!.Message, warningHash, bankValidation = ValidationResponse(check) }, statusCode: 422);
                if ((access.Permissions & CompanyPermission.AcceptWarnings) == 0) return Error(403, "warning_permission_required", "Brak uprawnienia do świadomej akceptacji ostrzeżeń.");
            }
            if (kind == "addresses" && !await db.AddressTypes.AnyAsync(x => x.Id == data.AddressTypeId, http.RequestAborted)) return Error(400, "invalid_address_type", "Wybierz istniejący rodzaj adresu.");
            // ADR-067: stanowisko ze słownika; najwyżej jeden kontakt „Dla JPK” u kontrahenta (także indeks w bazie).
            if (kind == "contacts" && data.PositionId is { } positionId)
            {
                if (!await db.ContactPositions.AnyAsync(x => x.Id == positionId, http.RequestAborted)) return Error(400, "invalid_contact_position", "Wybierz istniejące stanowisko ze słownika.");
                if (positionId == ContactPosition.JpkContactId && await db.ContractorContacts.AnyAsync(x => x.ContractorId == contractorId && x.PositionId == positionId && x.Id != value.Id, http.RequestAborted))
                    return JpkContactExists();
            }
            // ADR-084: urząd skarbowy właściciela ze słownika MF; nieaktualny tylko, gdy był już zapisany przy tym kontakcie.
            if (kind == "contacts" && data.TaxOfficeCode?.Trim() is { Length: > 0 } office && office != original?.TaxOfficeCode
                && !await system.TaxOffices.AnyAsync(x => x.Code == office && x.IsActive, http.RequestAborted))
                return Results.Json(new { code = "validation_failed", errors = new Dictionary<string, string[]> { ["TaxOfficeCode"] = ["Urząd skarbowy: wybierz aktualny urząd z listy."] } }, statusCode: 400);
            var before = detailId.HasValue ? Snapshot(entity) : null;
            Apply(entity, data);
            var changes = new List<(object Entity, string? Before)>();
            if (data.IsDefault && kind != "contacts")
            {
                // Wyłącz poprzedni znacznik przed INSERT/UPDATE nowego; jedna transakcja i audyt obu rekordów.
                var siblings = kind == "addresses"
                    ? (await db.ContractorAddresses.Where(x => x.ContractorId == contractorId && x.AddressTypeId == data.AddressTypeId && x.IsDefault && x.Id != value.Id).ToListAsync(http.RequestAborted)).Cast<object>().ToList()
                    : (await db.ContractorBankAccounts.Where(x => x.ContractorId == contractorId && x.CurrencyCode == data.CurrencyCode && x.IsDefault && x.Id != value.Id).ToListAsync(http.RequestAborted)).Cast<object>().ToList();
                foreach (var sibling in siblings)
                {
                    changes.Add((sibling, Snapshot(sibling)));
                    sibling.GetType().GetProperty("IsDefault")!.SetValue(sibling, false);
                }
                // Nie zapisuj jeszcze zmiany selected, aby kolejność UPDATE nie naruszyła unikalnego indeksu.
                if (detailId.HasValue) db.Entry(entity).State = EntityState.Unchanged;
                await db.SaveChangesAsync(http.RequestAborted);
                if (detailId.HasValue) { Apply(entity, data); db.Entry(entity).State = EntityState.Modified; }
            }
            if (!detailId.HasValue) db.Add(entity);
            if (before == Snapshot(entity) && changes.Count == 0 && !warning) return Results.Ok(Response(entity, kind, companyId, contractorId, validator));
            // Wpisy właściciela są w osobnej tabeli — zmiana samych wpisów też musi podnieść wersję kontaktu.
            if (detailId.HasValue && entity is ContractorContact changed) db.Entry(changed).Property(x => x.Notes).IsModified = true;
            await db.SaveChangesAsync(http.RequestAborted);
            changes.Add((entity, before));
            foreach (var change in changes)
                db.ContractorChanges.Add(new ContractorChange(contractorId, http.UserId(), issuer, http.User.Identity!.Name!, clock.GetUtcNow(), http.TraceIdentifier,
                    change.Before, Snapshot(change.Entity), Type(kind), Id(change.Entity), warning && ReferenceEquals(change.Entity, entity)
                        ? JsonSerializer.Serialize(new { Rule = check!.RuleVersion, Message = check.Message, check.Status, check.Code, check.NormalizedNumber, check.IsPolishNrb, Accepted = true, warningHash }) : null));
            var response = Response(entity, kind, companyId, contractorId, validator);
            if (!detailId.HasValue) db.IdempotentOperations.Add(new IdempotentOperation(value.OperationId!.Value, http.UserId(), issuer, fingerprint, contractorId, JsonSerializer.Serialize(response, Json), Type(kind)));
            await db.SaveChangesAsync(http.RequestAborted);
            await transaction.CommitAsync(); // bez anulowania: przerwane zatwierdzenie dałoby wynik nieznany
            return detailId.HasValue ? Results.Ok(response) : Results.Created($"/api/v1/companies/{companyId}/contractors/{contractorId}/{kind}/{response.Id}", response);
        }
        catch (DbUpdateConcurrencyException)
        {
            await transaction.RollbackAsync();
            db.ChangeTracker.Clear();
            var row = await Find(db, contractorId, value.Id, kind, http.RequestAborted);
            return row is null ? Error(404, "detail_not_found", "Pozycja nie jest dostępna.") : Conflict(row, kind, companyId, contractorId, validator);
        }
        catch (DbUpdateException error) when (error.InnerException is SqlException { Number: 2601 or 2627 } sql && sql.Message.Contains("UX_ContractorContacts_JpkContact", StringComparison.Ordinal))
        { return JpkContactExists(); }
        catch (DbUpdateException error) when (error.InnerException is SqlException { Number: 2601 or 2627 })
        { return Error(409, "detail_default_conflict", "Ktoś zmienił pozycję preferowaną. Odśwież dane i ponów świadomie."); }
        catch (DbUpdateException) { return Error(503, "detail_save_failed", "Nie zapisano pozycji ani audytu. Ponów operację."); }
    }
    private static IResult JpkContactExists() => Error(409, "jpk_contact_exists", "Ten kontrahent ma już kontakt ze stanowiskiem „Dla JPK” — może być tylko jeden.");
    private static IResult Conflict(object entity, string kind, Guid company, int contractor, IBankAccountValidator validator) => Results.Json(new
    { code = "detail_conflict", message = "Inna osoba zmieniła pozycję. Porównaj dane przed ponownym zapisem.", detailCurrent = Response(entity, kind, company, contractor, validator) }, statusCode: 409);

    private static async Task<IResult> AddType(Guid companyId, AddressTypeWriteRequest value, HttpContext http,
        CompanyDatabaseResolver resolver, IWebHostEnvironment env, IAntiforgery csrf, SystemDbContext system, TimeProvider clock)
    {
        await using var access = await Resolve(companyId, http, resolver, env, true);
        if (!await csrf.IsValidRequest(http)) return Error(400, "csrf_invalid", "Nie potwierdzono żądania.");
        if (value.OperationId == Guid.Empty || string.IsNullOrWhiteSpace(value.Name) || value.Name.Trim().Length > 100)
            return Error(400, "invalid_address_type", "Nazwa rodzaju jest wymagana, najwyżej 100 znaków.");
        var issuer = await system.InstallationIssuer(http.RequestAborted);
        if (issuer == Guid.Empty) return Error(503, "audit_identity_unavailable", "Brak identyfikacji instalacji.");
        var db = access.Context;
        await using var transaction = await db.Database.BeginTransactionAsync(http.RequestAborted);
        try
        {
            await CompanyWriteLock.Acquire(db, "ContractorDetails", http.RequestAborted);
            var hash = Hash(value.Name.Trim());
            var previous = await db.IdempotentOperations.SingleOrDefaultAsync(x => x.ActorId == http.UserId() && x.ActorIssuerId == issuer && x.OperationKind == "AddressType" && x.OperationId == value.OperationId, http.RequestAborted);
            if (previous is not null) return previous.RequestHash == hash ? Results.Content(previous.ResponseJson, "application/json", statusCode: 200) : Error(409, "operation_payload_mismatch", "Ta operacja ma inny zapisany wynik.");
            if (await db.AddressTypes.AnyAsync(x => x.Name == value.Name.Trim(), http.RequestAborted)) return Error(409, "address_type_exists", "Taki rodzaj adresu już istnieje. Wybierz go z listy.");
            var row = new AddressType(value.Name);
            db.AddressTypes.Add(row);
            await db.SaveChangesAsync(http.RequestAborted);
            var result = new AddressTypeResponse(row.Id, row.Name);
            db.ContractorChanges.Add(new ContractorChange(null, http.UserId(), issuer, http.User.Identity!.Name!, clock.GetUtcNow(), http.TraceIdentifier,
                null, JsonSerializer.Serialize(result), "AddressType", row.Id));
            db.IdempotentOperations.Add(new IdempotentOperation(value.OperationId, http.UserId(), issuer, hash, null, JsonSerializer.Serialize(result, Json), "AddressType"));
            await db.SaveChangesAsync(http.RequestAborted);
            await transaction.CommitAsync(); // bez anulowania: przerwane zatwierdzenie dałoby wynik nieznany
            return Results.Created($"/api/v1/companies/{companyId}/address-types/{row.Id}", result);
        }
        catch (DbUpdateException) { return Error(503, "address_type_save_failed", "Nie zapisano rodzaju ani audytu. Ponów operację."); }
    }
}
