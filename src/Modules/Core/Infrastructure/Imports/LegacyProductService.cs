using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using Microsoft.EntityFrameworkCore;
using Vatowiec.Core.Application;
using Vatowiec.Core.Application.Legacy;
using Vatowiec.Core.Domain;
using Vatowiec.Core.Infrastructure.Persistence;
using Vatowiec.SharedContracts;

namespace Vatowiec.Core.Infrastructure.Imports;

// ADR-080 §10.12: towary i usługi starego programu → kartoteka towarów i usług. Przenosi tylko pozycje wskazane przez użytkownika; istniejących pozycji kartoteki
// nie zmienia. Plan — LegacyProducts. Zapis pod blokadą importu i słowników dokumentów, z historią zmian jak przy zapisie ze słownika.
public sealed class LegacyProductService(CompanyDbContext db, LegacyImportService imports, TimeProvider clock)
{
    internal const string SourceTable = LegacyProducts.Table, TargetType = "Product";
    private static readonly JsonSerializerOptions Json = new(JsonSerializerDefaults.Web);
    private static readonly DocumentDictionaryDefinition Definition = DocumentDictionaries.Find("Products")!;

    private static VatEntryException Error(int status, string code, string message) => new(status, code, message);

    private sealed record State(LegacyProductPlan[] Plans, LegacyProductTargets Targets, string Token);

    private async Task<State> Plan(LegacyPackage package, CancellationToken ct)
    {
        var targets = new LegacyProductTargets(
            await db.VatRates.AsNoTracking().OrderBy(x => x.Id).Select(x => new LegacyVatOption(x.Id, x.Code, x.IsActive)).ToArrayAsync(ct),
            await db.VatCategories.AsNoTracking().OrderBy(x => x.Id).Select(x => new LegacyVatOption(x.Id, x.Code, x.IsActive)).ToArrayAsync(ct),
            await db.AccountingCategories.AsNoTracking().OrderBy(x => x.Id).Select(x => new LegacyCategoryOption(x.Id, x.Code, x.KpirField, x.ResearchCost, x.LumpSumRate, x.IsActive)).ToArrayAsync(ct),
            await db.GtuCodes.AsNoTracking().OrderBy(x => x.Id).Select(x => new LegacyVatOption(x.Id, x.Code, x.IsActive)).ToArrayAsync(ct),
            (await db.LegacyMappings.AsNoTracking().Where(x => x.Kind == LegacyMappingKinds.Vat || x.Kind == LegacyMappingKinds.Category).ToListAsync(ct))
                .ToDictionary(x => (x.Kind, x.SourceKey), x => new LegacyTarget(AccountingCategoryId: x.AccountingCategoryId, VatCategoryId: x.VatCategoryId, VatRateId: x.VatRateId)));
        var known = await db.Products.AsNoTracking().OrderBy(x => x.Id).Select(x => new LegacyKnownProduct(x.Id, x.Code, x.Name)).ToArrayAsync(ct);
        var links = await db.LegacyRecordLinks.AsNoTracking().Where(x => x.SourceTable == SourceTable).Select(x => new LegacyProductLink(x.SourceKey, x.TargetId)).ToArrayAsync(ct);
        var plans = LegacyProducts.Plan(LegacyProducts.Read(package), known, links, targets);
        // Skrót tego, co widzi użytkownik: zmiana kartoteki, odpowiedników albo danych źródłowych daje inny skrót.
        var token = Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(JsonSerializer.Serialize(
            plans.Select(x => new { x.Source.Key, Hash = Convert.ToHexString(x.Source.Hash), x.State, x.Proposal, x.Questions, x.ProductId }), Json))));
        return new(plans, targets, token);
    }

    private async Task<LegacyProductView> Response(State state, CancellationToken ct)
    {
        static string Text(string code, string? name) => string.IsNullOrWhiteSpace(name) || name == code ? code : $"{code} — {name}";
        return new([.. state.Plans.Select(x => new LegacyProductRow(x.Source.Key, x.Source.Name, x.Source.Code, x.Source.Kind, x.Source.Unit, x.Source.Rate, x.Source.Marks, x.Source.IsActive,
                x.State, x.Proposal, x.Questions, x.Remark, x.ProductId))], state.Token,
            [.. (await db.VatRates.AsNoTracking().OrderBy(x => x.Id).ToListAsync(ct)).Select(x => new LegacyOption(x.Id, x.Name ?? x.Code))],
            [.. (await db.VatCategories.AsNoTracking().OrderBy(x => x.Id).ToListAsync(ct)).Select(x => new LegacyOption(x.Id, Text(x.Code, x.Name)))],
            [.. (await db.AccountingCategories.AsNoTracking().OrderBy(x => x.Code).ToListAsync(ct)).Select(x => new LegacyOption(x.Id, Text(x.Code, x.Name)))],
            [.. (await db.GtuCodes.AsNoTracking().OrderBy(x => x.Code).ToListAsync(ct)).Select(x => new LegacyOption(x.Id, x.Code))]);
    }

    public async Task<LegacyProductView> View(int batchId, CancellationToken ct) => await Response(await Plan(await imports.Package(batchId, ct), ct), ct);

    // Przenosi wskazane pozycje: bez pytań — według propozycji, z pytaniami — tylko z treścią zatwierdzoną przez użytkownika. Powtórzone żądanie nie założy drugiej
    // pozycji: po przeniesieniu zmienia się skrót planu.
    public async Task<LegacyProductMoved> Move(int batchId, LegacyProductMove? value, VatEntryActor actor, CancellationToken ct)
    {
        if (value?.Items is not { Length: > 0 and <= 20000 } items || items.Any(x => string.IsNullOrEmpty(x?.Key)) || items.Select(x => x.Key).Distinct(StringComparer.Ordinal).Count() != items.Length)
            throw Error(400, "validation_failed", "Zaznacz towary i usługi do przeniesienia, każdy raz.");
        var package = await imports.Package(batchId, ct);
        await using var transaction = await db.Database.BeginTransactionAsync(ct);
        await imports.Lock(batchId, ct);
        await CompanyWriteLock.Acquire(db, "DocumentDictionaries", ct); // ta sama blokada co zapis ze słownika
        var state = await Plan(package, ct);
        if (state.Token != value.PlanToken) throw Error(409, "legacy_plan_stale", "Lista towarów i usług zmieniła się w tym czasie. Odśwież ją i sprawdź jeszcze raz.");
        var plans = state.Plans.ToDictionary(x => x.Source.Key, StringComparer.Ordinal);
        var chosen = new List<(LegacyProductPlan Plan, LegacyProductTarget Target)>();
        foreach (var item in items)
        {
            if (plans.GetValueOrDefault(item.Key) is not { } plan) throw Error(409, "legacy_plan_stale", "Tej pozycji nie ma już w danych starego programu. Odśwież listę.");
            if (plan.State == LegacyProductStates.Moved) continue;
            if (item.Target is null && plan.Questions.Length > 0) continue; // „do decyzji” bez zatwierdzenia czeka
            var target = item.Target ?? plan.Proposal;
            if (LegacyProducts.Check(target, state.Targets) is { } problem) throw Error(400, "validation_failed", $"{plan.Source.Name}: {problem}");
            chosen.Add((plan, target with
            {
                Name = target.Name.Trim(),
                Code = Blank(target.Code),
                Unit = Blank(target.Unit),
                Pkwiu = Blank(target.Pkwiu),
                Gtin = Blank(target.Gtin),
                Pkob = Blank(target.Pkob),
                Cn = Blank(target.Cn)
            }));
        }
        if (chosen.Count == 0) throw Error(409, "legacy_nothing_ready", "Wśród zaznaczonych nie ma pozycji gotowych do przeniesienia. Pozycje „do decyzji” najpierw zatwierdź pod tabelą.");

        var created = chosen.Select(x => (x.Plan, Row: new Product
        {
            Name = x.Target.Name,
            Code = x.Target.Code,
            ProductType = x.Target.Type,
            Unit = x.Target.Unit,
            VatRateId = x.Target.VatRateId,
            VatCategoryId = x.Target.VatCategoryId,
            SaleAccountingCategoryId = x.Target.SaleCategoryId,
            PurchaseAccountingCategoryId = x.Target.PurchaseCategoryId,
            GtuCodeId = x.Target.GtuCodeId,
            Pkwiu = x.Target.Pkwiu,
            Gtin = x.Target.Gtin,
            Pkob = x.Target.Pkob,
            Cn = x.Target.Cn,
            IsActive = x.Target.IsActive
        })).ToArray();
        db.Products.AddRange(created.Select(x => x.Row));
        await db.SaveChangesAsync(ct);
        var marked = LegacyDocumentService.Marked(actor);
        var now = clock.GetUtcNow();
        foreach (var (plan, row) in created)
        {
            db.DocumentChanges.Add(new DocumentChange(Definition.Name, row.Id, marked.Id, marked.Issuer, marked.Name, now, marked.CorrelationId, null,
                JsonSerializer.Serialize(DocumentDictionaryValues.Of(Definition, row), Json)));
            db.LegacyRecordLinks.Add(new LegacyRecordLink
            {
                SourceTable = SourceTable,
                SourceKey = plan.Source.Key,
                SourceHash = plan.Source.Hash,
                TargetType = TargetType,
                TargetId = row.Id,
                IsCreated = true,
                ImportBatchId = batchId
            });
        }
        await db.SaveChangesAsync(ct);
        var result = await Response(await Plan(package, ct), ct);
        await transaction.CommitAsync(ct);
        return new(created.Length, result);
    }

    private static string? Blank(string? text) => string.IsNullOrWhiteSpace(text) ? null : text.Trim();
}
