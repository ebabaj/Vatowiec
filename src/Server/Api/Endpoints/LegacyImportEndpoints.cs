using Microsoft.AspNetCore.Antiforgery;
using Vatowiec.Api.Hosting;
using Vatowiec.Core.Domain;
using Vatowiec.Core.Infrastructure.Imports;
using Vatowiec.Core.Infrastructure.Persistence;
using Vatowiec.Core.Infrastructure.Persistence.Files;
using Vatowiec.SharedContracts;

using static Vatowiec.Api.Endpoints.EndpointResults;

namespace Vatowiec.Api.Endpoints;

public sealed record LegacyImportServices(CompanyDatabaseResolver Resolver, IWebHostEnvironment Env, IAntiforgery Csrf, SystemDbContext System, LegacyNumberRules Numbers, TimeProvider Clock);

// ADR-080: IMPORTY → „Import ze starego VATowca”. Endpointy odpowiadają tylko za HTTP; reguły — LegacyImportService i Core.Application/Legacy.
// Decyzja właściciela 2026-12-19: wystarczają prawa edycji dokumentów i kontrahentów, bez osobnego prawa do importu.
public static class LegacyImportEndpoints
{
    private const CompanyPermission Required = CompanyPermission.ViewDocuments | CompanyPermission.EditDocuments | CompanyPermission.ViewContractors | CompanyPermission.EditContractors;

    public static void MapLegacyImport(this RouteGroupBuilder companies)
    {
        var root = companies.MapGroup("/{companyId:guid}/legacy-import").AddEndpointFilter(CompanyEndpoints.ValidateCompanySource);
        root.MapGet("/", (Guid companyId, HttpContext http, [AsParameters] LegacyImportServices s) =>
            Read(companyId, http, s, (x, ct) => x.Imports.Batches(ct)));
        root.MapGet("/{batchId:int}/scan", (Guid companyId, int batchId, HttpContext http, [AsParameters] LegacyImportServices s) =>
            Read(companyId, http, s, (x, ct) => x.Imports.Scan(batchId, ct)));
        root.MapPost("/scan", async (Guid companyId, LegacyPackageRequest? value, HttpContext http, [AsParameters] LegacyImportServices s) =>
            await s.Csrf.IsValidRequest(http) ? await Read(companyId, http, s, (x, ct) => x.Imports.Scan(value, ct)) : Error(400, "csrf_invalid", "Nie potwierdzono żądania."));
        root.MapPost("/", (Guid companyId, LegacyPackageRequest? value, HttpContext http, [AsParameters] LegacyImportServices s) =>
            Write(companyId, http, s, async (x, actor, ct) =>
            {
                var (batch, created) = await x.Imports.Accept(value, actor, ct);
                return created ? Results.Created($"/api/v1/companies/{companyId:D}/legacy-import/{batch.Id}", batch) : Results.Ok(batch);
            }));

        // Krok 2: odpowiedniki słowników i kontrahenci.
        root.MapGet("/{batchId:int}/mappings", (Guid companyId, int batchId, HttpContext http, [AsParameters] LegacyImportServices s) =>
            Read(companyId, http, s, async (x, ct) => await (await x.Mappings(ct)).View(batchId, ct)));
        root.MapPut("/{batchId:int}/mappings", (Guid companyId, int batchId, LegacyMappingWrite[]? value, HttpContext http, [AsParameters] LegacyImportServices s) =>
            Write(companyId, http, s, async (x, actor, ct) => Results.Ok(await (await x.Mappings(ct)).Save(batchId, value, actor, ct))));
        // all=true — wszyscy kontrahenci starego programu, bez zawężenia do roku początkowego (import samej kartoteki, §10.12).
        root.MapGet("/{batchId:int}/contractors", (Guid companyId, int batchId, bool? all, HttpContext http, [AsParameters] LegacyImportServices s) =>
            Read(companyId, http, s, (x, ct) => x.Contractors.View(batchId, ct, all == true)));
        root.MapPut("/{batchId:int}/contractors/decisions", (Guid companyId, int batchId, LegacyContractorDecisions? value, HttpContext http, [AsParameters] LegacyImportServices s) =>
            Write(companyId, http, s, async (x, actor, ct) => Results.Ok(await x.Contractors.Decide(batchId, value, actor, ct))));
        root.MapPost("/{batchId:int}/contractors", (Guid companyId, int batchId, LegacyContractorMove? value, HttpContext http, [AsParameters] LegacyImportServices s) =>
            Write(companyId, http, s, async (x, actor, ct) => Results.Ok(await x.Contractors.Move(batchId, value, actor, ct))));

        // §10.12: towary i usługi.
        root.MapGet("/{batchId:int}/products", (Guid companyId, int batchId, HttpContext http, [AsParameters] LegacyImportServices s) =>
            Read(companyId, http, s, (x, ct) => x.Products.View(batchId, ct)));
        root.MapPost("/{batchId:int}/products", (Guid companyId, int batchId, LegacyProductMove? value, HttpContext http, [AsParameters] LegacyImportServices s) =>
            Write(companyId, http, s, async (x, actor, ct) => Results.Ok(await x.Products.Move(batchId, value, actor, ct))));

        // Krok 3: dokumenty z ewidencją VAT i uzgodnienie VAT.
        root.MapPut("/{batchId:int}/start-year", (Guid companyId, int batchId, LegacyStartYear? value, HttpContext http, [AsParameters] LegacyImportServices s) =>
            Write(companyId, http, s, async (x, actor, ct) => Results.Ok(await x.Documents.SetStartYear(batchId, value, actor, ct))));
        root.MapGet("/{batchId:int}/documents", (Guid companyId, int batchId, HttpContext http, [AsParameters] LegacyImportServices s) =>
            Read(companyId, http, s, (x, ct) => x.Documents.View(batchId, ct)));
        root.MapGet("/{batchId:int}/documents/source", (Guid companyId, int batchId, string? key, HttpContext http, [AsParameters] LegacyImportServices s) =>
            Read(companyId, http, s, (x, ct) => x.Documents.Source(batchId, key, ct)));
        root.MapPut("/{batchId:int}/documents/decisions", (Guid companyId, int batchId, LegacyDocumentDecisions? value, HttpContext http, [AsParameters] LegacyImportServices s) =>
            Write(companyId, http, s, async (x, actor, ct) => Results.Ok(await x.Documents.Decide(batchId, value, actor, ct))));
        root.MapPost("/{batchId:int}/documents", (Guid companyId, int batchId, LegacyDocumentMove? value, HttpContext http, [AsParameters] LegacyImportServices s) =>
            Write(companyId, http, s, async (x, actor, ct) => Results.Ok(await x.Documents.Move(batchId, value, actor, ct))));
        root.MapGet("/{batchId:int}/vat-check", (Guid companyId, int batchId, HttpContext http, [AsParameters] LegacyImportServices s) =>
            Read(companyId, http, s, (x, ct) => x.Documents.VatCheck(batchId, ct)));

        // Krok 4: księga, ewidencja przychodów, remanenty i uzgodnienie podatku dochodowego.
        root.MapGet("/{batchId:int}/ledger", (Guid companyId, int batchId, HttpContext http, [AsParameters] LegacyImportServices s) =>
            Read(companyId, http, s, async (x, ct) => await (await x.Ledger(ct)).View(batchId, ct)));
        root.MapPost("/{batchId:int}/ledger", (Guid companyId, int batchId, LegacyLedgerMove? value, HttpContext http, [AsParameters] LegacyImportServices s) =>
            Write(companyId, http, s, async (x, actor, ct) => Results.Ok(await (await x.Ledger(ct)).Move(batchId, value, actor, ct))));
        root.MapPost("/{batchId:int}/ledger/resolve", (Guid companyId, int batchId, LegacyLedgerResolve? value, HttpContext http, [AsParameters] LegacyImportServices s) =>
            Write(companyId, http, s, async (x, actor, ct) => Results.Ok(await (await x.Ledger(ct)).Resolve(batchId, value, actor, ct))));
        // Formy opodatkowania zmienia ta sama osoba co w Ustawieniach firmy → Podatki.
        root.MapPost("/{batchId:int}/ledger/forms", (Guid companyId, int batchId, LegacyLedgerMove? value, HttpContext http, [AsParameters] LegacyImportServices s) =>
            Write(companyId, http, s, async (x, actor, ct) => await TaxSettingsEndpoints.CanEdit(x.Access, s.System, http)
                ? Results.Ok(await (await x.Ledger(ct)).AcceptForms(batchId, value, actor, ct))
                : Error(403, "tax_settings_permission_denied", "Formę opodatkowania zmienia osoba z prawem „Parametry podatkowe firmy” albo administrator instalacji.")));
        root.MapGet("/{batchId:int}/tax-check", (Guid companyId, int batchId, HttpContext http, [AsParameters] LegacyImportServices s) =>
            Read(companyId, http, s, async (x, ct) => await (await x.Ledger(ct)).TaxCheck(batchId, ct)));

        // Krok 5: środki trwałe i wyposażenie.
        root.MapGet("/{batchId:int}/assets", (Guid companyId, int batchId, HttpContext http, [AsParameters] LegacyImportServices s) =>
            Read(companyId, http, s, async (x, ct) => await (await x.Assets(ct)).View(batchId, ct)));
        root.MapPost("/{batchId:int}/assets", (Guid companyId, int batchId, LegacyAssetMove? value, HttpContext http, [AsParameters] LegacyImportServices s) =>
            Write(companyId, http, s, async (x, actor, ct) => Results.Ok(await (await x.Assets(ct)).Move(batchId, value, actor, ct))));
        root.MapPost("/{batchId:int}/assets/resolve", (Guid companyId, int batchId, LegacyAssetResolve? value, HttpContext http, [AsParameters] LegacyImportServices s) =>
            Write(companyId, http, s, async (x, actor, ct) => Results.Ok(await (await x.Assets(ct)).Resolve(batchId, value, actor, ct))));

        // Zakończenie: miesiące do zamknięcia i koniec importu. Okresy zamyka ta sama osoba co w Ustawieniach firmy → Podatki.
        root.MapGet("/{batchId:int}/closing", (Guid companyId, int batchId, HttpContext http, [AsParameters] LegacyImportServices s) =>
            Read(companyId, http, s, async (x, ct) => await (await x.Closing(ct)).View(batchId, ct)));
        root.MapPost("/{batchId:int}/closing", (Guid companyId, int batchId, LegacyClosingRequest? value, HttpContext http, [AsParameters] LegacyImportServices s) =>
            Write(companyId, http, s, async (x, actor, ct) => await TaxSettingsEndpoints.CanEdit(x.Access, s.System, http)
                ? Results.Ok(await (await x.Closing(ct)).Close(batchId, value, actor, ct))
                : Error(403, "tax_settings_permission_denied", "Okresy zamyka osoba z prawem „Parametry podatkowe firmy” albo administrator instalacji.")));
        root.MapPost("/{batchId:int}/completion", (Guid companyId, int batchId, LegacyCompletion? value, HttpContext http, [AsParameters] LegacyImportServices s) =>
            Write(companyId, http, s, async (x, actor, ct) => Results.Ok(await (await x.Closing(ct)).Complete(batchId, value, actor, ct))));

        // §10.11: wycofanie importu — wszystkie paczki firmy naraz. Zamknięte miesiące otwiera tylko osoba, która może to zrobić w Ustawieniach firmy → Podatki.
        root.MapGet("/rollback", (Guid companyId, HttpContext http, [AsParameters] LegacyImportServices s) =>
            Read(companyId, http, s, async (x, ct) => await (await x.Rollback(ct)).View(ct)));
        root.MapPost("/rollback", (Guid companyId, LegacyRollbackRequest? value, HttpContext http, [AsParameters] LegacyImportServices s) =>
            Write(companyId, http, s, async (x, actor, ct) =>
                Results.Ok(await (await x.Rollback(ct)).Rollback(value, await TaxSettingsEndpoints.CanEdit(x.Access, s.System, http), actor, ct))));
    }

    // Usługi importu dla bazy jednej firmy.
    private sealed class Scope(AuthorizedCompanyDatabase access, LegacyImportServices s)
    {
        public AuthorizedCompanyDatabase Access => access;
        public LegacyImportService Imports { get; } = new(access.Context, new CompanyFileStorage(access.Context, s.System, access.Context.CurrentCompanyId!.Value, s.Clock), s.Clock);
        public async Task<LegacyMappingService> Mappings(CancellationToken ct) => new(access.Context, Imports, await JpkDefinitionStore.ActiveFields(s.System, ct), s.Clock);
        public LegacyContractorService Contractors => new(access.Context, Imports, s.Numbers, s.Clock, (access.Permissions & CompanyPermission.ManageContractorPesel) != 0);
        public LegacyDocumentService Documents => new(access.Context, Imports, s.Clock);
        public LegacyProductService Products => new(access.Context, Imports, s.Clock);
        public async Task<LegacyLedgerService> Ledger(CancellationToken ct) => new(access.Context, Imports, await TaxRuleStore.Book(s.System, ct), s.Clock);
        public async Task<LegacyClosingService> Closing(CancellationToken ct) => new(access.Context, Imports, Contractors, Documents, await Ledger(ct), await Assets(ct), s.Clock);
        public async Task<LegacyAssetService> Assets(CancellationToken ct) => new(access.Context, Imports, await TaxRuleStore.Book(s.System, ct), s.Clock);
        public async Task<LegacyRollbackService> Rollback(CancellationToken ct) => new(access.Context, await TaxRuleStore.Book(s.System, ct), s.Clock);
    }

    private static Task<AuthorizedCompanyDatabase> Resolve(Guid companyId, HttpContext http, LegacyImportServices s) =>
        s.Resolver.Resolve(http.UserId(), companyId, Required, s.Env.IsDevelopment(), http.RequestAborted);

    private static async Task<IResult> Read<T>(Guid companyId, HttpContext http, LegacyImportServices s, Func<Scope, CancellationToken, Task<T>> read)
    {
        await using var access = await Resolve(companyId, http, s);
        return await JpkVatEndpoints.Run(async () => Results.Ok(await read(new(access, s), http.RequestAborted)));
    }

    private static async Task<IResult> Write(Guid companyId, HttpContext http, LegacyImportServices s, Func<Scope, VatEntryActor, CancellationToken, Task<IResult>> write)
    {
        await using var access = await Resolve(companyId, http, s);
        if (!await s.Csrf.IsValidRequest(http)) return Error(400, "csrf_invalid", "Nie potwierdzono żądania.");
        if (await http.AuditActor(s.System) is not { } actor) return NoAuditActor();
        return await JpkVatEndpoints.Run(() => write(new(access, s), new(actor.Id, actor.Issuer, actor.Name, actor.CorrelationId), http.RequestAborted));
    }
}
