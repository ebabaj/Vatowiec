using Microsoft.AspNetCore.Antiforgery;
using Microsoft.Data.SqlClient;
using Microsoft.EntityFrameworkCore;
using Vatowiec.Api.Hosting;
using Vatowiec.Core.Domain;
using Vatowiec.Core.Infrastructure.Documents;
using Vatowiec.Core.Infrastructure.Persistence;
using Vatowiec.Core.Infrastructure.Printing;
using Vatowiec.SharedContracts;

using static Vatowiec.Api.Endpoints.EndpointResults;

namespace Vatowiec.Api.Endpoints;

// ADR-069 §7.1: „Do ewidencji” i działania na wierszach ewidencji dokumentu. Endpointy odpowiadają tylko za HTTP
// (prawa, CSRF, kody błędów); wyliczenia i zapis — VatEntryService (ADR-046). Odczyt ViewDocuments, zapis EditDocuments.
public static class VatEntryEndpoints
{
    public static void MapVatEntries(this RouteGroupBuilder companies)
    {
        var root = companies.MapGroup("/{companyId:guid}").AddEndpointFilter(CompanyEndpoints.ValidateCompanySource);
        root.MapGet("/documents/{documentId:int}/vat-register/state", State);
        root.MapPost("/documents/{documentId:int}/vat-register/proposal", Propose);
        root.MapPost("/documents/{documentId:int}/vat-register/bad-debt/proposal", BadDebtProposal);
        root.MapPost("/documents/{documentId:int}/vat-register", Save);
        root.MapPut("/vat-register/entries/{entryId:int}", Update);
        root.MapDelete("/vat-register/entries/{entryId:int}", Withdraw);
        root.MapPut("/documents/{documentId:int}/vat-register/coverage/{register}", Review);
        root.MapDelete("/documents/{documentId:int}/vat-register/coverage/{register}", Unreview);
        // §8: ekran DOKUMENTY → Rejestry VAT (POST z CSRF — filtry nie trafiają do adresu, jak lista dokumentów).
        root.MapPost("/vat-register/entries/search", Search);
        root.MapPost("/vat-register/entries/column-values", ColumnValues);
        root.MapPost("/vat-register/entries/totals", Totals);
        root.MapPost("/vat-register/entries/print", Print); // ADR-083 §3.3: wydruk według szablonu instalacji
        root.MapGet("/vat-register/print", PrintRecords); // ADR-083 §3.4: cała ewidencja VAT miesięcy (?from=RRRRMM&to=RRRRMM)
        root.MapPost("/vat-register/pending", Pending);
        root.MapPost("/vat-register/pending/months", PendingMonths);
        root.MapPost("/vat-register/bad-debt/candidates", BadDebtCandidates);
    }

    private static IResult InvalidSearch() =>
        Error(400, "vat_entry_search_invalid", "Nieprawidłowa strona, rejestr, miesiące, sortowanie, filtr lub porcja ewidencji VAT.");

    private static Task<OwnField[]> OwnFields(SystemDbContext system, VatEntrySearchRequest? value, string? column, CancellationToken ct) =>
        JpkDefinitionStore.FieldsFor(system, false, null, value?.Sort, value?.Filters, column, ct);

    private static async Task<IResult> Search(Guid companyId, VatEntrySearchRequest? value, HttpContext http, CompanyDatabaseResolver resolver,
        IWebHostEnvironment env, IAntiforgery csrf, SystemDbContext system)
    {
        await using var access = await Resolve(companyId, http, resolver, env, false);
        if (!await csrf.IsValidRequest(http)) return Error(400, "csrf_invalid", "Nie potwierdzono żądania.");
        var own = await OwnFields(system, value, null, http.RequestAborted);
        if (!VatEntryTableQuery.Valid(value, own)) return InvalidSearch();
        return Results.Ok(await new VatEntryTableQuery(access.Context, own).Page(value!, http.RequestAborted));
    }

    private static async Task<IResult> Totals(Guid companyId, VatEntrySearchRequest? value, HttpContext http, CompanyDatabaseResolver resolver,
        IWebHostEnvironment env, IAntiforgery csrf, SystemDbContext system)
    {
        await using var access = await Resolve(companyId, http, resolver, env, false);
        if (!await csrf.IsValidRequest(http)) return Error(400, "csrf_invalid", "Nie potwierdzono żądania.");
        var own = await OwnFields(system, value, null, http.RequestAborted);
        if (!VatEntryTableQuery.Valid(value, own)) return InvalidSearch();
        return Results.Ok(await new VatEntryTableQuery(access.Context, own).Totals(value!, http.RequestAborted));
    }

    // ADR-083 §3.3: wydruk ewidencji z kryteriami ekranu (strona, rejestr, miesiące, filtry, sortowanie) — HTML według
    // szablonu instalacji „Rejestr VAT”; nic nie zapisuje.
    private static async Task<IResult> Print(Guid companyId, VatEntrySearchRequest? value, HttpContext http, CompanyDatabaseResolver resolver,
        IWebHostEnvironment env, IAntiforgery csrf, SystemDbContext system, TimeProvider clock)
    {
        await using var access = await Resolve(companyId, http, resolver, env, false);
        if (!await csrf.IsValidRequest(http)) return Error(400, "csrf_invalid", "Nie potwierdzono żądania.");
        var own = await OwnFields(system, value, null, http.RequestAborted);
        if (!VatEntryTableQuery.Valid(value, own)) return InvalidSearch();
        access.Context.Database.SetCommandTimeout(TimeSpan.FromMinutes(2));
        return await Run(async () => Results.Content(await PrintTemplateStore.Render(system, PrintKindCodes.VatRegister,
            await new VatRegisterPrintService(access.Context, clock).Register(value!, own, http.RequestAborted), http.RequestAborted), "text/html; charset=utf-8"));
    }

    // ADR-083 §3.4: cała ewidencja VAT (sprzedaż, zakup, podsumowanie pól deklaracji) — HTML według szablonu „Ewidencja VAT”.
    private static async Task<IResult> PrintRecords(Guid companyId, int from, int? to, HttpContext http, CompanyDatabaseResolver resolver,
        IWebHostEnvironment env, SystemDbContext system, TimeProvider clock)
    {
        await using var access = await Resolve(companyId, http, resolver, env, false);
        access.Context.Database.SetCommandTimeout(TimeSpan.FromMinutes(2));
        return await Run(async () => Results.Content(await PrintTemplateStore.Render(system, PrintKindCodes.VatRecords,
            await new VatRecordsPrintService(access.Context, clock).Records(from, to ?? from, http.RequestAborted), http.RequestAborted), "text/html; charset=utf-8"));
    }

    private static async Task<IResult> ColumnValues(Guid companyId, VatEntryColumnValuesRequest? value, HttpContext http, CompanyDatabaseResolver resolver,
        IWebHostEnvironment env, IAntiforgery csrf, SystemDbContext system)
    {
        await using var access = await Resolve(companyId, http, resolver, env, false);
        if (!await csrf.IsValidRequest(http)) return Error(400, "csrf_invalid", "Nie potwierdzono żądania.");
        var own = await OwnFields(system, value?.Table, value?.Column, http.RequestAborted);
        if (value is null || !VatEntryTableQuery.Valid(value.Table, own) || value.Search?.Length > 200 ||
            VatEntryTableQuery.Table(value.Table.Register, own).Columns.FirstOrDefault(c => c.Id == value.Column) is not { Searchable: true } column ||
            !TableFilters.HasValueList(column))
            return InvalidSearch();
        var query = new VatEntryTableQuery(access.Context, own);
        return Results.Ok(await TableFiltering.Values(query.Search(value.Table, value.Column), value.Column,
            query.Keys(value.Table.Register)(value.Column), value.Search, http.RequestAborted));
    }

    private static async Task<IResult> Pending(Guid companyId, VatPendingRequest? value, HttpContext http, CompanyDatabaseResolver resolver,
        IWebHostEnvironment env, IAntiforgery csrf, TimeProvider clock)
    {
        await using var access = await Resolve(companyId, http, resolver, env, false);
        if (!await csrf.IsValidRequest(http)) return Error(400, "csrf_invalid", "Nie potwierdzono żądania.");
        return await Run(async () => Results.Ok(await new VatEntryService(access.Context, clock).Pending(value, http.RequestAborted)));
    }

    // ADR-092 §3.4: liczby przy zakładkach miesięcy.
    private static async Task<IResult> PendingMonths(Guid companyId, VatPendingRequest? value, HttpContext http, CompanyDatabaseResolver resolver,
        IWebHostEnvironment env, IAntiforgery csrf, TimeProvider clock)
    {
        await using var access = await Resolve(companyId, http, resolver, env, false);
        if (!await csrf.IsValidRequest(http)) return Error(400, "csrf_invalid", "Nie potwierdzono żądania.");
        return await Run(async () => Results.Ok(await new VatEntryService(access.Context, clock).PendingMonths(value, http.RequestAborted)));
    }

    // §7.11: lista podpowiedzi ulgi na złe długi / korekty niezapłaconego zakupu (odczyt, filtry w treści żądania z CSRF).
    private static async Task<IResult> BadDebtCandidates(Guid companyId, VatPendingRequest? value, HttpContext http, CompanyDatabaseResolver resolver,
        IWebHostEnvironment env, IAntiforgery csrf, TimeProvider clock)
    {
        await using var access = await Resolve(companyId, http, resolver, env, false);
        if (!await csrf.IsValidRequest(http)) return Error(400, "csrf_invalid", "Nie potwierdzono żądania.");
        return await Run(async () => Results.Ok(await new VatEntryService(access.Context, clock).BadDebtCandidates(value, http.RequestAborted)));
    }

    private static Task<AuthorizedCompanyDatabase> Resolve(Guid companyId, HttpContext http, CompanyDatabaseResolver resolver, IWebHostEnvironment env, bool edit) =>
        DocumentEndpoints.Resolve(companyId, http, resolver, env, edit);

    private static IResult Failed(VatEntryException error) => error.Errors is { } errors
        ? Results.Json(new { code = error.Code, message = error.Message, errors }, statusCode: error.Status)
        : Error(error.Status, error.Code, error.Message);

    private static async Task<VatEntryActor?> Actor(HttpContext http, SystemDbContext system) =>
        await http.AuditActor(system) is { } actor ? new VatEntryActor(actor.Id, actor.Issuer, actor.Name, actor.CorrelationId) : null;

    private static IResult NoActor() => NoAuditActor();

    private static async Task<IResult> Run(Func<Task<IResult>> action)
    {
        try { return await action(); }
        catch (DocumentConfirmationException question) { return DocumentEndpoints.Question(question.Confirmation); }
        catch (VatEntryException error) { return Failed(error); }
        catch (PrintTemplateException error)
        {
            return Error(422, "print_template_failed", error.Message + " Szablon poprawia administrator instalacji: Ustawienia instalacji → Wydruki.");
        }
        catch (DbUpdateConcurrencyException) { return Error(409, "vat_entry_conflict", "Ktoś zmienił ewidencję dokumentu w tym samym czasie. Odśwież ją i ponów zmianę."); }
        // Stabilizacja 2 (przegląd §6.1 A2): „odrzucenie” tylko dla naruszenia klucza obcego i unikalności. Zakleszczenie,
        // przekroczony czas i niedostępność bazy obsługuje ApiPipeline (503, sprawdź stan przed ponowieniem).
        catch (DbUpdateException error) when (error.InnerException is SqlException { Number: 547 or 2601 or 2627 })
        {
            return Error(409, "vat_entry_rejected", "Baza odrzuciła zapis ewidencji (np. słownik zmieniony w tym czasie). Odśwież dane i ponów.");
        }
        catch (SqlException error) when (SqlErrors.IsCompanyLockUnavailable(error)) { return Error(409, "vat_register_busy", "Ewidencję zmienia w tej chwili ktoś inny. Spróbuj za chwilę."); }
    }

    private static async Task<IResult> State(Guid companyId, int documentId, HttpContext http, CompanyDatabaseResolver resolver, IWebHostEnvironment env, TimeProvider clock)
    {
        await using var access = await Resolve(companyId, http, resolver, env, false);
        return await Run(async () => Results.Ok(await new VatEntryService(access.Context, clock).Read(documentId, http.RequestAborted)));
    }

    private static async Task<IResult> Propose(Guid companyId, int documentId, VatEntryProposalRequest? value, HttpContext http, CompanyDatabaseResolver resolver,
        IWebHostEnvironment env, IAntiforgery csrf, TimeProvider clock)
    {
        await using var access = await Resolve(companyId, http, resolver, env, false);
        if (!await csrf.IsValidRequest(http)) return Error(400, "csrf_invalid", "Nie potwierdzono żądania.");
        return await Run(async () => Results.Ok(await new VatEntryService(access.Context, clock).Propose(documentId, value, http.RequestAborted)));
    }

    // §7.11: propozycja ulgi na złe długi / korekty dłużnika i zwiększeń po zapłacie — odczyt, jak zwykła propozycja.
    private static async Task<IResult> BadDebtProposal(Guid companyId, int documentId, VatBadDebtRequest? value, HttpContext http, CompanyDatabaseResolver resolver,
        IWebHostEnvironment env, IAntiforgery csrf, TimeProvider clock)
    {
        await using var access = await Resolve(companyId, http, resolver, env, false);
        if (!await csrf.IsValidRequest(http)) return Error(400, "csrf_invalid", "Nie potwierdzono żądania.");
        return await Run(async () => Results.Ok(await new VatEntryService(access.Context, clock).BadDebtProposal(documentId, value, http.RequestAborted)));
    }

    private static async Task<IResult> Save(Guid companyId, int documentId, VatEntrySaveRequest? value, HttpContext http, CompanyDatabaseResolver resolver,
        IWebHostEnvironment env, IAntiforgery csrf, SystemDbContext system, TimeProvider clock)
    {
        await using var access = await Resolve(companyId, http, resolver, env, true);
        if (!await csrf.IsValidRequest(http)) return Error(400, "csrf_invalid", "Nie potwierdzono żądania.");
        if (await Actor(http, system) is not { } actor) return NoActor();
        return await Run(async () =>
        {
            var (result, replay) = await new VatEntryService(access.Context, clock, JpkVatEndpoints.Files(access, system, clock)).Save(documentId, value, actor, http.RequestAborted);
            return Results.Json(result, statusCode: replay ? 200 : 201);
        });
    }

    private static async Task<IResult> Update(Guid companyId, int entryId, VatEntryUpdateRequest? value, HttpContext http, CompanyDatabaseResolver resolver,
        IWebHostEnvironment env, IAntiforgery csrf, SystemDbContext system, TimeProvider clock)
    {
        await using var access = await Resolve(companyId, http, resolver, env, true);
        if (!await csrf.IsValidRequest(http)) return Error(400, "csrf_invalid", "Nie potwierdzono żądania.");
        if (await Actor(http, system) is not { } actor) return NoActor();
        return await Run(async () => Results.Ok(await new VatEntryService(access.Context, clock, JpkVatEndpoints.Files(access, system, clock)).Update(entryId, value, actor, http.RequestAborted)));
    }

    private static async Task<IResult> Withdraw(Guid companyId, int entryId, string? rowVersion, string? agreement, HttpContext http, CompanyDatabaseResolver resolver,
        IWebHostEnvironment env, IAntiforgery csrf, SystemDbContext system, TimeProvider clock)
    {
        await using var access = await Resolve(companyId, http, resolver, env, true);
        if (!await csrf.IsValidRequest(http)) return Error(400, "csrf_invalid", "Nie potwierdzono żądania.");
        if (await Actor(http, system) is not { } actor) return NoActor();
        return await Run(async () => Results.Ok(await new VatEntryService(access.Context, clock, JpkVatEndpoints.Files(access, system, clock)).Withdraw(entryId, rowVersion, actor, http.RequestAborted, agreement)));
    }

    private static async Task<IResult> Review(Guid companyId, int documentId, string register, VatCoverageRequest? value, HttpContext http,
        CompanyDatabaseResolver resolver, IWebHostEnvironment env, IAntiforgery csrf, SystemDbContext system, TimeProvider clock)
    {
        await using var access = await Resolve(companyId, http, resolver, env, true);
        if (!await csrf.IsValidRequest(http)) return Error(400, "csrf_invalid", "Nie potwierdzono żądania.");
        if (await Actor(http, system) is not { } actor) return NoActor();
        return await Run(async () => Results.Ok(await new VatEntryService(access.Context, clock).Review(documentId, register, value, false, actor, http.RequestAborted)));
    }

    private static async Task<IResult> Unreview(Guid companyId, int documentId, string register, string? rowVersion, HttpContext http,
        CompanyDatabaseResolver resolver, IWebHostEnvironment env, IAntiforgery csrf, SystemDbContext system, TimeProvider clock)
    {
        await using var access = await Resolve(companyId, http, resolver, env, true);
        if (!await csrf.IsValidRequest(http)) return Error(400, "csrf_invalid", "Nie potwierdzono żądania.");
        if (await Actor(http, system) is not { } actor) return NoActor();
        return await Run(async () => Results.Ok(await new VatEntryService(access.Context, clock)
            .Review(documentId, register, new VatCoverageRequest(null, rowVersion), true, actor, http.RequestAborted)));
    }
}
