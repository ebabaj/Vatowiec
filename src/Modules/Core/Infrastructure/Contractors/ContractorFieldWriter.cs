using System.Text.Json;
using Microsoft.Data.SqlClient;
using Microsoft.EntityFrameworkCore;
using Vatowiec.Core.Domain;
using Vatowiec.Core.Infrastructure.Persistence;
using Vatowiec.SharedContracts;

namespace Vatowiec.Core.Infrastructure.Contractors;

public sealed record ContractorFieldActor(Guid ActorId, Guid IssuerId, string Name, string CorrelationId);

public abstract record ContractorFieldOutcome
{
    public sealed record Saved(Contractor Row, string? Warning) : ContractorFieldOutcome;
    public sealed record Invalid(Dictionary<string, string[]> Errors) : ContractorFieldOutcome;
    public sealed record NotFound : ContractorFieldOutcome;
    public sealed record PeselDenied : ContractorFieldOutcome;
    public sealed record Conflict(Contractor Current, string? Server, string? ChangedBy, DateTimeOffset? ChangedAtUtc) : ContractorFieldOutcome;
    public sealed record WarningDenied(string Message) : ContractorFieldOutcome;
    public sealed record CodeExists : ContractorFieldOutcome;
    public sealed record SaveFailed : ContractorFieldOutcome;
}

// ADR-057 krok 4: zapis jednej komórki kontrahenta. Konflikt tylko na poziomie pola: inna wersja
// wiersza nie blokuje zapisu, jeśli bieżąca wartość pola jest równa wartości widzianej przez
// użytkownika. Ostrzeżenie wywołane tą zmianą: z prawem AcceptWarnings zapis od razu z wpisem
// w audycie, bez prawa — odmowa. Te same reguły domeny, blokada i audyt co formularz.
public sealed class ContractorFieldWriter(IdentifierChecks identifiers, TimeProvider clock)
{
    public async Task<ContractorFieldOutcome> Write(CompanyDbContext db, Guid companyId, int contractorId,
        ContractorFieldWriteRequest value, bool canPesel, bool canAcceptWarnings, ContractorFieldActor actor, CancellationToken ct)
    {
        var field = value.Field;
        if (!ContractorFields.IsEditable(field)) return Invalid("Field", "Tej kolumny nie można edytować w tabeli.");
        if (field == "Pesel" && !canPesel) return new ContractorFieldOutcome.PeselDenied();
        if (field == "IsActive" && value.Value is not ("true" or "false")) return Invalid(field, "Status: aktywny albo nieaktywny.");
        if (value.Value?.Length > 1000 || value.Seen?.Length > 1000) return Invalid(field, "Za długa wartość.");
        byte[] version = [];
        try { version = Convert.FromBase64String(value.RowVersion ?? ""); }
        catch (FormatException) { }
        if (version.Length != 8) return Invalid("RowVersion", "Brak prawidłowej wersji wiersza. Odśwież listę.");
        if (contractorId == Contractor.OwnCompanyId && field == "IsActive" && value.Value == "false")
            return Invalid("IsActive", "Twojej firmy (kontrahent 0) nie można wyłączyć.");

        await using var transaction = await db.Database.BeginTransactionAsync(ct);
        try
        {
            // Ta sama blokada co zapis formularza: aktualne duplikaty i brak wyścigu z innym zapisem.
            await CompanyWriteLock.Acquire(db, "ContractorHierarchy", ct);
            var row = await db.Contractors.SingleOrDefaultAsync(x => x.Id == contractorId, ct);
            if (row is null) return new ContractorFieldOutcome.NotFound();
            var full = Full(row, companyId);
            var current = ContractorFields.Value(full, field);
            var request = ContractorFields.With(full, field, value.Value);
            var errors = ContractorValidation.Validate(request);
            if (errors.Count != 0) return new ContractorFieldOutcome.Invalid(errors);
            var checks = await identifiers.Check(db, companyId, actor.ActorId, request, ct);
            var proposed = Normalized(request, checks, field);
            // Ta sama wartość (także ponowienie po utracie odpowiedzi) — nic do zapisu.
            if (proposed == current) return new ContractorFieldOutcome.Saved(row, null);
            if (!row.RowVersion.SequenceEqual(version) && current != TableFilters.Canonical(value.Seen))
            {
                var (by, at) = await LastChange(db, contractorId, field, ct);
                return new ContractorFieldOutcome.Conflict(row, current, by, at);
            }

            var previous = await identifiers.Check(db, companyId, actor.ActorId, ContractorFields.With(full, field, current), ct);
            var bad = new[] { "Invalid", "Unknown" };
            var warnings = checks.Checks.Where(c => bad.Contains(c.Status) && c.Normalized != null &&
                (c.Field == field || !bad.Contains(previous.Checks.Single(p => p.Field == c.Field).Status))).ToArray();
            var duplicates = checks.Duplicates.Where(d => d.Field == field ||
                !previous.Duplicates.Any(p => p.Field == d.Field && p.Id == d.Id)).ToArray();
            string? warning = null;
            if (warnings.Length != 0 || duplicates.Length != 0)
            {
                warning = string.Join(Environment.NewLine, warnings.Select(c => $"{Label(c.Field)}: {c.Message}")
                    .Concat(duplicates.Select(d => $"{Label(d.Field)}: ta sama wartość jest u kontrahenta {d.Code} — {d.Name}.")));
                if (!canAcceptWarnings)
                    return new ContractorFieldOutcome.WarningDenied(warning + Environment.NewLine + "Brak prawa do zapisu mimo ostrzeżenia.");
            }

            var before = ContractorSnapshots.Json(row);
            try { Apply(row, field, proposed); }
            catch (ArgumentException error) { return Invalid(field, error.Message); }
            var after = ContractorSnapshots.Json(row);
            if (before == after) return new ContractorFieldOutcome.Saved(row, null);
            await db.SaveChangesAsync(ct);
            db.ContractorChanges.Add(new ContractorChange(row.Id, actor.ActorId, actor.IssuerId, actor.Name, clock.GetUtcNow(), actor.CorrelationId,
                before, after, warningJson: warning == null ? null : JsonSerializer.Serialize(new
                {
                    accepted = true,
                    cell = field,
                    checks = warnings,
                    duplicates
                }), snapshotVersion: 3));
            await db.SaveChangesAsync(ct);
            await transaction.CommitAsync(ct);
            return new ContractorFieldOutcome.Saved(row, warning);
        }
        catch (DbUpdateConcurrencyException)
        {
            await transaction.RollbackAsync(ct);
            db.ChangeTracker.Clear();
            var current = await db.Contractors.AsNoTracking().SingleOrDefaultAsync(x => x.Id == contractorId, ct);
            if (current is null) return new ContractorFieldOutcome.NotFound();
            var (by, at) = await LastChange(db, contractorId, field, ct);
            return new ContractorFieldOutcome.Conflict(current, ContractorFields.Value(Full(current, companyId), field), by, at);
        }
        catch (DbUpdateException error) when (error.InnerException is SqlException { Number: 2601 or 2627 })
        {
            return new ContractorFieldOutcome.CodeExists();
        }
        catch (Exception error) when (error is DbUpdateException or SqlException)
        {
            return new ContractorFieldOutcome.SaveFailed();
        }
    }

    public static string Label(string field) => field switch
    {
        "Code" => "Kod",
        "Name" => "Nazwa",
        "TaxId" => "NIP",
        "CountryCode" => "Kraj",
        "IsActive" => "Status",
        "VatEuId" => "VAT UE",
        "Regon" => "REGON",
        "Krs" => "KRS",
        "Bdo" => "BDO",
        "Pesel" => "PESEL",
        "KsefIdWew" => "Identyfikator wewnętrzny KSeF",
        _ => field
    };

    private static ContractorFieldOutcome Invalid(string field, string message) =>
        new ContractorFieldOutcome.Invalid(new() { [field] = [message] });

    private static ContractorResponse Full(Contractor row, Guid companyId) => new(row.Id, companyId, row.Code, row.Name,
        row.CountryCode, row.TaxId, row.IsActive, Convert.ToBase64String(row.RowVersion), row.ParentId, row.VatEuId, row.KsefIdWew,
        row.Regon, row.Krs, row.Bdo, row.Pesel);

    // Nowa wartość po normalizacji tymi samymi regułami co formularz (identyfikatory przez IdentifierChecks).
    private static string? Normalized(ContractorWriteRequest request, IdentifierPreview checks, string field) => field switch
    {
        "Code" => string.IsNullOrWhiteSpace(request.Code) ? null : request.Code.Trim().ToUpperInvariant(),
        "Name" => request.Name.Trim(),
        "CountryCode" => request.CountryCode.Trim().ToUpperInvariant(),
        "IsActive" => request.IsActive ? "true" : "false",
        _ => TableFilters.Canonical(checks.Checks.Single(c => c.Field == field).Normalized)
    };

    // Zmienia wyłącznie edytowane pole — pozostałe identyfikatory zostają w zapisanej postaci.
    private static void Apply(Contractor row, string field, string? value)
    {
        switch (field)
        {
            case "Code": row.Update(value, row.Name, row.CountryCode, row.IsActive); break;
            case "Name": row.Update(row.Code, value!, row.CountryCode, row.IsActive); break;
            case "CountryCode": row.Update(row.Code, row.Name, value!, row.IsActive); break;
            case "IsActive": row.Update(row.Code, row.Name, row.CountryCode, value == "true"); break;
            case "TaxId": row.SetIdentifiers(value, row.VatEuId, row.KsefIdWew); break;
            case "VatEuId": row.SetIdentifiers(row.TaxId, value, row.KsefIdWew); break;
            case "KsefIdWew": row.SetIdentifiers(row.TaxId, row.VatEuId, value); break;
            case "Regon": row.SetStandardIdentifiers(value, row.Krs, row.Bdo, row.Pesel); break;
            case "Krs": row.SetStandardIdentifiers(row.Regon, value, row.Bdo, row.Pesel); break;
            case "Bdo": row.SetStandardIdentifiers(row.Regon, row.Krs, value, row.Pesel); break;
            case "Pesel": row.SetStandardIdentifiers(row.Regon, row.Krs, row.Bdo, value); break;
            default: throw new ArgumentException("Tej kolumny nie można edytować w tabeli.");
        }
    }

    // Kto i kiedy ostatnio zmienił to pole — z historii zmian kontrahenta (bez wartości).
    private static async Task<(string? By, DateTimeOffset? At)> LastChange(CompanyDbContext db, int contractorId, string field, CancellationToken ct)
    {
        var changes = await db.ContractorChanges.AsNoTracking()
            .Where(x => x.RecordType == "Contractor" && x.RecordId == contractorId)
            .OrderByDescending(x => x.OccurredAtUtc).Take(50)
            .Select(x => new { x.ActorName, x.OccurredAtUtc, x.BeforeJson, x.AfterJson }).ToListAsync(ct);
        var hit = changes.FirstOrDefault(x => x.BeforeJson == null || Property(x.BeforeJson, field) != Property(x.AfterJson, field)) ?? changes.FirstOrDefault();
        return (hit?.ActorName, hit?.OccurredAtUtc);
    }

    private static string? Property(string json, string field)
    {
        try
        {
            using var document = JsonDocument.Parse(json);
            return document.RootElement.TryGetProperty(field, out var value) ? value.ToString() : null;
        }
        catch (JsonException) { return null; }
    }
}

public static class ContractorSnapshots
{
    // Migawka danych głównych do audit.ContractorChanges (SnapshotVersion 3).
    public static string Json(Contractor row) => JsonSerializer.Serialize(new
    {
        row.Code,
        row.Name,
        row.TaxId,
        row.VatEuId,
        row.KsefIdWew,
        row.Regon,
        row.Krs,
        row.Bdo,
        row.Pesel,
        row.ParentId,
        row.CountryCode,
        row.IsActive
    });
}
