using System.Security.Claims;
using Microsoft.AspNetCore.Antiforgery;
using Microsoft.EntityFrameworkCore;
using Vatowiec.Api.Security;
using Vatowiec.Core.Domain;
using Vatowiec.Core.Infrastructure.Persistence;
using Vatowiec.Core.Infrastructure.Printing;
using Vatowiec.SharedContracts;

using static Vatowiec.Api.Endpoints.EndpointResults;

namespace Vatowiec.Api.Endpoints;

// ADR-083: Ustawienia instalacji → Wydruki — szablony wydruków (Liquid) instalacji. Tylko administrator instalacji
// (sprawdzany w bazie przy każdym żądaniu), zapis z CSRF, wersją wiersza i niezmiennym audytem treści przed i po.
public static class PrintTemplateEndpoints
{
    public static void MapPrintTemplates(this WebApplication app)
    {
        var group = app.MapGroup("/api/v1/installation/print-templates").RequireAuthorization(InstallationAdministration.Policy);
        group.MapGet("", List);
        group.MapGet("/footer", Footer);
        group.MapPut("/footer", SaveFooter);
        group.MapGet("/{code}", Read);
        group.MapPut("/{code}", Save);
        group.MapDelete("/{code}", Reset);
        group.MapPost("/{code}/preview", Preview);
    }

    private static IResult Unknown() => Error(404, "print_kind_not_found", "Nie ma takiego wydruku.");

    private static async Task<IResult> List(SystemDbContext system, CancellationToken ct)
    {
        var custom = await system.PrintTemplates.AsNoTracking().Select(x => new { x.Code, x.UpdatedAtUtc, x.UpdatedBy }).ToDictionaryAsync(x => x.Code, ct);
        return Results.Ok(PrintKinds.All.Select(x => custom.TryGetValue(x.Code, out var row)
            ? new PrintTemplateSummary(x.Code, x.Name, x.Description, true, row.UpdatedAtUtc, row.UpdatedBy)
            : new PrintTemplateSummary(x.Code, x.Name, x.Description, false, null, null)).ToArray());
    }

    private static PrintTemplateResponse Response(PrintKind kind, PrintTemplate? row) => new(kind.Code, kind.Name, kind.Description, kind.Variables,
        row?.Content ?? kind.DefaultTemplate, kind.DefaultTemplate, row is not null, row is null ? null : Convert.ToBase64String(row.RowVersion),
        row?.UpdatedAtUtc, row?.UpdatedBy);

    private static async Task<IResult> Read(string code, SystemDbContext system, CancellationToken ct)
    {
        if (PrintKinds.Find(code) is not { } kind) return Unknown();
        return Results.Ok(Response(kind, await system.PrintTemplates.AsNoTracking().SingleOrDefaultAsync(x => x.Code == code, ct)));
    }

    // Sprawdzenie szablonu przed zapisem: składnia i próbny wydruk na danych przykładowych.
    private static async Task<string?> Check(PrintKind kind, string? content, TimeProvider clock, CancellationToken ct)
    {
        if (PrintEngine.SyntaxError(content) is { } syntax) return syntax;
        try { await PrintEngine.Render(content!, kind.Sample(clock.GetUtcNow()), ct); return null; }
        catch (PrintTemplateException error) { return error.Message; }
    }

    private static async Task<IResult> Preview(string code, PrintTemplatePreviewRequest? value, HttpContext http, SystemDbContext system, IAntiforgery csrf, TimeProvider clock)
    {
        if (!await csrf.IsValidRequest(http)) return Error(400, "csrf_invalid", "Nie udało się potwierdzić żądania.");
        if (PrintKinds.Find(code) is not { } kind) return Unknown();
        if (PrintEngine.SyntaxError(value?.Content) is { } syntax) return Error(400, "print_template_invalid", syntax);
        try
        {
            var model = await PrintFooter.Apply(system, kind.Sample(clock.GetUtcNow()), http.RequestAborted);
            return Results.Content(await PrintEngine.Render(value!.Content!, model, http.RequestAborted), "text/html; charset=utf-8");
        }
        catch (PrintTemplateException error) { return Error(400, "print_template_invalid", error.Message); }
    }

    private static async Task<(Guid Actor, Guid Issuer, string Name)?> Actor(HttpContext http, SystemDbContext system)
    {
        var issuer = await system.InstallationIssuer(http.RequestAborted);
        if (issuer == Guid.Empty || !Guid.TryParse(http.User.FindFirstValue(ClaimTypes.NameIdentifier), out var actor) || string.IsNullOrWhiteSpace(http.User.Identity?.Name))
            return null;
        return (actor, issuer, http.User.Identity.Name!);
    }

    private static async Task<IResult> Footer(SystemDbContext system, CancellationToken ct) =>
        Results.Ok(Setting(await PrintFooter.Shown(system, ct)));
    private static PrintFooterSetting Setting(PrintFooterParts x) => new(x.Program || x.Date, x.Program, x.Date);

    // ADR-111 §9: stopka wydruków instalacji. Zapis zmienia tylko podane pole, więc bez wersji wiersza; historia jak szablonów.
    private static async Task<IResult> SaveFooter(PrintFooterSetting? value, HttpContext http, SystemDbContext system, IAntiforgery csrf, TimeProvider clock)
    {
        if (!await csrf.IsValidRequest(http)) return Error(400, "csrf_invalid", "Nie udało się potwierdzić żądania.");
        if (value is null) return Error(400, "validation_failed", "Podaj, co drukować w stopce.");
        if (await Actor(http, system) is not { } actor)
            return Error(503, "audit_identity_unavailable", "Brak trwałej identyfikacji wykonawcy. Nie zapisano ustawienia.");
        await using var transaction = await system.Database.BeginTransactionAsync(http.RequestAborted);
        await SqlAppLock.AcquireOperation(system.Database, "PrintTemplate:" + PrintFooter.Code, "Print template lock unavailable", 10000, http.RequestAborted);
        var row = await system.PrintTemplates.SingleOrDefaultAsync(x => x.Code == PrintFooter.Code, http.RequestAborted);
        var before = row?.Content;
        var shown = PrintFooter.Parse(before);
        var next = value is { Program: null, Date: null } ? new PrintFooterParts(value.Show, value.Show) : new(value.Program ?? shown.Program, value.Date ?? shown.Date);
        if (next == shown) return Results.Ok(Setting(shown));
        var (now, content) = (clock.GetUtcNow(), PrintFooter.Text(next));
        if (content is null) system.PrintTemplates.Remove(row!);
        else if (row is null) system.PrintTemplates.Add(new PrintTemplate(PrintFooter.Code, content, now, actor.Name));
        else row.Update(content, now, actor.Name);
        system.PrintTemplateChanges.Add(new PrintTemplateChange(PrintFooter.Code, actor.Actor, actor.Issuer, actor.Name, now, before, content));
        try { await system.SaveChangesAsync(http.RequestAborted); await transaction.CommitAsync(http.RequestAborted); }
        catch (DbUpdateException) { return Error(503, "print_template_audit_failed", "Nie zapisano ustawienia stopki. Spróbuj ponownie."); }
        return Results.Ok(Setting(next));
    }

    private static async Task<IResult> Save(string code, PrintTemplateWriteRequest? value, HttpContext http, SystemDbContext system, IAntiforgery csrf, TimeProvider clock)
    {
        if (!await csrf.IsValidRequest(http)) return Error(400, "csrf_invalid", "Nie udało się potwierdzić żądania.");
        if (PrintKinds.Find(code) is not { } kind) return Unknown();
        var content = value?.Content?.Replace("\r\n", "\n", StringComparison.Ordinal);
        if (await Check(kind, content, clock, http.RequestAborted) is { } problem)
            return Error(400, "print_template_invalid", problem + " Szablonu nie zapisano.");
        if (await Actor(http, system) is not { } actor)
            return Error(503, "audit_identity_unavailable", "Brak trwałej identyfikacji wykonawcy. Nie zapisano szablonu.");
        await using var transaction = await system.Database.BeginTransactionAsync(http.RequestAborted);
        await SqlAppLock.AcquireOperation(system.Database, "PrintTemplate:" + code, "Print template lock unavailable", 10000, http.RequestAborted);
        var row = await system.PrintTemplates.SingleOrDefaultAsync(x => x.Code == code, http.RequestAborted);
        var expected = value!.RowVersion is null ? null : EndpointResults.RowVersion(value.RowVersion);
        if (row is null ? expected is not null : expected is null || !row.RowVersion.SequenceEqual(expected))
            return Error(409, "print_template_stale", "Inny administrator zmienił ten szablon. Odśwież go i ponów zmianę (swoją wersję możesz najpierw zapisać do pliku).");
        var before = row?.Content;
        if (before == content) return Results.Ok(Response(kind, row));
        var now = clock.GetUtcNow();
        if (row is null) system.PrintTemplates.Add(row = new PrintTemplate(code, content!, now, actor.Name));
        else row.Update(content!, now, actor.Name);
        system.PrintTemplateChanges.Add(new PrintTemplateChange(code, actor.Actor, actor.Issuer, actor.Name, now, before, content));
        try { await system.SaveChangesAsync(http.RequestAborted); await transaction.CommitAsync(http.RequestAborted); }
        catch (DbUpdateConcurrencyException) { return Error(409, "print_template_stale", "Szablon zmienił się. Odśwież go."); }
        catch (DbUpdateException) { return Error(503, "print_template_audit_failed", "Nie zapisano szablonu i jego historii. Spróbuj ponownie."); }
        return Results.Ok(Response(kind, row));
    }

    // „Przywróć domyślny” — usunięcie własnego szablonu (treść zostaje w historii zmian).
    private static async Task<IResult> Reset(string code, string? rowVersion, HttpContext http, SystemDbContext system, IAntiforgery csrf, TimeProvider clock)
    {
        if (!await csrf.IsValidRequest(http)) return Error(400, "csrf_invalid", "Nie udało się potwierdzić żądania.");
        if (PrintKinds.Find(code) is not { } kind) return Unknown();
        if (await Actor(http, system) is not { } actor)
            return Error(503, "audit_identity_unavailable", "Brak trwałej identyfikacji wykonawcy. Nie przywrócono szablonu.");
        await using var transaction = await system.Database.BeginTransactionAsync(http.RequestAborted);
        await SqlAppLock.AcquireOperation(system.Database, "PrintTemplate:" + code, "Print template lock unavailable", 10000, http.RequestAborted);
        var row = await system.PrintTemplates.SingleOrDefaultAsync(x => x.Code == code, http.RequestAborted);
        if (row is null) return Results.Ok(Response(kind, null));
        if (rowVersion is null || !row.RowVersion.SequenceEqual(EndpointResults.RowVersion(rowVersion)))
            return Error(409, "print_template_stale", "Inny administrator zmienił ten szablon. Odśwież go.");
        system.PrintTemplateChanges.Add(new PrintTemplateChange(code, actor.Actor, actor.Issuer, actor.Name, clock.GetUtcNow(), row.Content, null));
        system.PrintTemplates.Remove(row);
        try { await system.SaveChangesAsync(http.RequestAborted); await transaction.CommitAsync(http.RequestAborted); }
        catch (DbUpdateConcurrencyException) { return Error(409, "print_template_stale", "Szablon zmienił się. Odśwież go."); }
        catch (DbUpdateException) { return Error(503, "print_template_audit_failed", "Nie przywrócono szablonu. Spróbuj ponownie."); }
        return Results.Ok(Response(kind, null));
    }
}
