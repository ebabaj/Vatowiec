using System.Security.Cryptography;
using System.Text.Json;
using Microsoft.EntityFrameworkCore;
using Vatowiec.Core.Application;
using Vatowiec.Core.Domain;
using Vatowiec.Core.Infrastructure.Contractors;
using Vatowiec.Core.Infrastructure.Documents;
using Vatowiec.Core.Infrastructure.Persistence;
using Vatowiec.SharedContracts;
using static Vatowiec.Core.Infrastructure.Imports.VatRegisterImporter;

namespace Vatowiec.Core.Infrastructure.Imports;

// ADR-052: import faktur sprzedaży z JPK_FA. Faktura nowa — pełny dokument; faktura już w kartotece
// bez pozycji (np. z JPK_V7) — uzupełnienie; z pozycjami — zastąpienie tylko po zgodzie (ADR-092 §11.30). Adres nabywcy z datą
// „obowiązuje od” tylko dla kontrahentów bez adresu rejestrowego. Wierszy rejestru VAT nie tworzymy.
public sealed class JpkFaImporter(CompanyDbContext db)
{
    private static readonly JsonSerializerOptions Json = new(JsonSerializerDefaults.Web);

    public sealed class PlannedInvoice(JpkFaInvoice invoice, PlannedContractor? buyer, int? existingId, bool complete, string? attention = null)
    {
        // Opis do „Wymaga uwagi” nowego dokumentu: w kartotece jest inny o tym samym numerze.
        public string? Attention { get; } = attention;
        public JpkFaInvoice Invoice { get; } = invoice;
        public PlannedContractor? Buyer { get; } = buyer;
        public int? ExistingId { get; } = existingId;
        // Dokument już ma pozycje — bez zgody zostaje bez zmian, żeby nie nadpisać ręcznych poprawek.
        public bool Complete { get; } = complete;
        public ImportQuestion? Question { get; set; }
        public bool Agreed { get; set; }
        // Powód, dla którego faktura nie zmieni dokumentu mimo zgody.
        public bool Refused { get; set; }
        public bool Writes => !Refused && (Agreed || !Complete && Question is null);
        public Document? Created { get; set; }
        public int Id => ExistingId ?? Created!.Id;
    }

    public sealed record PlannedAddress(PlannedContractor Contractor, JpkFaAddress Address, DateOnly? ValidFrom, bool IsDefault);

    public sealed class Plan
    {
        public required JpkFaFile File { get; init; }
        public required string Hash { get; init; }
        public List<string> Warnings { get; } = [];
        public List<PlannedContractor> Contractors { get; } = [];
        public List<PlannedInvoice> Invoices { get; } = [];
        public List<PlannedAddress> Addresses { get; } = [];
        public int New => Invoices.Count(x => x.ExistingId is null);
        public int ToComplete => Invoices.Count(x => x.ExistingId is not null && x.Writes);
        public int Skipped => Invoices.Count(x => !x.Writes);
    }

    public static (JpkFaParseResult Parsed, byte[]? Bytes) Read(VatImportRequest? value)
    {
        byte[] bytes;
        try { bytes = Convert.FromBase64String(value?.ContentBase64 ?? ""); }
        catch (FormatException) { return (new(null, ["Nie można odczytać przesłanego pliku."], []), null); }
        using var stream = new MemoryStream(bytes, false);
        return (JpkFaParser.Parse(stream), bytes);
    }

    public async Task<(Plan? Plan, string[] Errors)> Analyze(JpkFaFile file, byte[] bytes, CancellationToken ct, IReadOnlyCollection<string>? agreements = null)
    {
        var plan = new Plan { File = file, Hash = Convert.ToHexString(SHA256.HashData(bytes)) };
        if (await CheckCompany(db, file.TaxId, plan.Warnings, ct) is { } wrong) return (null, [wrong]);
        if (await MissingKinds(db, ["FS", "FKS", "FZS", "FRS"], ct) is { } missing) return (null, [missing]);
        var index = await ContractorIndex.Load(db, ct);
        var numbers = file.Invoices.Select(x => JpkFaMapping.Normalize(x.Number)).Distinct().ToList();
        var existing = (await db.Documents.AsNoTracking()
                .Where(x => (x.AuthorContractorId == null || x.AuthorContractorId == Contractor.OwnCompanyId) && x.NumberNormalized != null && numbers.Contains(x.NumberNormalized))
                .Select(x => new
                {
                    x.Id,
                    x.NumberNormalized,
                    x.AuthorContractorId,
                    Seller = db.DocumentParties.Where(p => p.DocumentId == x.Id && p.PartyRoleId == SellerRole).Select(p => (int?)p.ContractorId).FirstOrDefault(),
                    Direction = db.DocumentKinds.Where(k => k.Id == x.DocumentKindId).Select(k => k.Direction).FirstOrDefault(),
                    x.IssueDate,
                    x.TotalAmount,
                    x.CurrencyCode,
                    // Suma pustego zbioru to w EF 0, a dokument bez stopki nie ma kwoty do porównania.
                    Footer = db.DocumentVatSummaries.Any(s => s.DocumentId == x.Id) ? db.DocumentVatSummaries.Where(s => s.DocumentId == x.Id).Sum(s => (s.NetAmount ?? 0) + (s.VatAmount ?? 0)) : (decimal?)null,
                    Lines = db.DocumentLines.Any(l => l.DocumentId == x.Id)
                }).ToListAsync(ct))
            .Where(x => x.AuthorContractorId is not null || SameInvoice.Unsigned(null, x.Seller, x.Direction, Contractor.OwnCompanyId))
            .ToLookup(x => x.NumberNormalized!);
        foreach (var invoice in file.Invoices)
        {
            var buyer = index.For(JpkFaMapping.Buyer(invoice), invoice.BuyerName, invoice.IssueDate);
            // Ten sam numer to ta sama faktura tylko przy zgodnej dacie i kwocie (decyzja właściciela 2026-12-24, ADR-052 §6.2).
            var compared = existing[JpkFaMapping.Normalize(invoice.Number)].Select(x => (Row: x, Text: SameInvoice.Difference(x.IssueDate, x.TotalAmount, x.Footer, x.CurrencyCode,
                invoice.IssueDate, invoice.Amounts.TryGetValue("P_15", out var total) ? total : null, invoice.Currency, invoice.Kind == "KOREKTA"))).ToList();
            var matches = compared.Where(x => x.Text is null).Select(x => x.Row).ToList();
            if (matches.Count > 1) return (null, [$"Konflikt importu — kilka dokumentów o numerze {invoice.Number} z tą samą datą i kwotą."]);
            var found = matches.SingleOrDefault();
            var attention = found is null && compared.Count > 0 ? SameInvoice.Attention([.. compared.Select(x => x.Text!)]) : null;
            if (attention is not null) plan.Warnings.Add($"Faktura {invoice.Number}: {attention}");
            // Dokument bez wystawcy: nie zmieniamy go i nie zakładamy drugiego.
            if (found is { AuthorContractorId: null })
            {
                plan.Warnings.Add($"Faktura {invoice.Number} jest już w dokumentach, ale bez wystawcy — nie zmieniono jej. Wpisz wystawcę w dokumencie{(found.Lines ? "" : " i powtórz import, żeby uzupełnić pozycje")}.");
                plan.Invoices.Add(new PlannedInvoice(invoice, buyer, found.Id, true) { Refused = true });
                continue;
            }
            if (found?.Lines != true && Unclear(invoice) is not null)
                plan.Warnings.Add($"Faktura {invoice.Number}: z kwot stopki nie wynika jedna stawka VAT (7% czy 8%, 22% czy 23%). Dokument zapisze się bez stawki, z opisem w „Wymaga uwagi”.");
            plan.Invoices.Add(new PlannedInvoice(invoice, buyer, found?.Id, found?.Lines == true, attention));
        }
        if (index.Planned.Any(x => x.Ambiguous)) return (null, ["Konflikt importu — kilku kontrahentów ma ten sam identyfikator."]);
        plan.Contractors.AddRange(index.Planned);

        // Problem jednej faktury nie zatrzymuje pliku (ADR-092 §11.30).
        var existingDocuments = plan.Invoices.Where(x => x.ExistingId is not null && !x.Refused).ToList();
        foreach (var same in existingDocuments.GroupBy(x => x.ExistingId).Where(x => x.Count() > 1))
        {
            plan.Warnings.Add($"Kilka faktur z pliku ({string.Join(", ", same.Select(x => x.Invoice.Number))}) wskazuje ten sam dokument — nie zmieniono go, sprawdź je.");
            foreach (var x in same) x.Refused = true;
        }
        var targets = await ImportTargets.Load(db, [.. existingDocuments.Select(x => x.ExistingId!.Value)], false, ct);
        foreach (var x in existingDocuments.Where(x => !x.Refused))
        {
            var target = targets[x.ExistingId!.Value];
            if (target.IsSent)
            {
                x.Refused = true;
                if (!x.Complete) plan.Warnings.Add($"Faktura {x.Invoice.Number}: {ImportTargets.Sent}");
                continue;
            }
            if (!x.Complete && target.Reasons.Length == 0) continue;
            x.Question = target.Ask();
            x.Agreed = agreements?.Contains(x.Question.Agreement) == true;
        }

        // Adresy z faktur: tylko dla kontrahentów bez adresu rejestrowego; każdy inny adres — kolejna wersja.
        var existingIds = plan.Contractors.Where(x => x.ExistingId is not null).Select(x => x.ExistingId!.Value).ToList();
        var withAddress = (await db.ContractorAddresses.AsNoTracking()
            .Where(x => existingIds.Contains(x.ContractorId) && x.AddressTypeId == RegisteredAddressType).Select(x => x.ContractorId).ToListAsync(ct)).ToHashSet();
        foreach (var group in plan.Invoices.Where(x => x.Buyer is { } b && (b.ExistingId is null || !withAddress.Contains(b.ExistingId.Value)))
                     .GroupBy(x => x.Buyer!))
        {
            var versions = group.Select(x => (Address: JpkFaMapping.Address(x.Invoice.BuyerAddress), Date: x.Invoice.AddressDate))
                .Where(x => x.Address is not null)
                .GroupBy(x => JpkFaMapping.AddressKey(x.Address!))
                .Select(x => (x.First().Address!, Date: x.Min(y => y.Date)))
                .OrderBy(x => x.Date ?? DateOnly.MinValue).ToList();
            for (var i = 0; i < versions.Count; i++)
                plan.Addresses.Add(new PlannedAddress(group.Key, versions[i].Item1, versions[i].Date, i == versions.Count - 1));
        }

        var rates = await db.VatRates.AsNoTracking().Select(x => x.Code).ToListAsync(ct);
        foreach (var rate in file.Invoices.SelectMany(x => x.Lines).Select(x => JpkFaMapping.RateCode(x.Rate)).OfType<string>().Distinct().Where(x => !rates.Contains(x)))
            plan.Warnings.Add($"Stawki „{rate}” nie ma w słowniku stawek — pozycje z nią zostaną bez stawki.");
        var currencies = await db.Currencies.AsNoTracking().Select(x => x.Code).ToListAsync(ct);
        foreach (var currency in file.Invoices.Select(x => x.Currency).OfType<string>().Distinct().Where(x => !currencies.Contains(x)))
            plan.Warnings.Add($"Waluty {currency} nie ma w słowniku walut — dokumenty zostaną bez waluty.");
        var filled = file.Invoices.Where(x => JpkFaMapping.SummaryFilledFromLines(x).Count > 0).ToList();
        if (filled.Count > 0)
            plan.Warnings.Add($"Stopka VAT uzupełniona z pozycji (plik nie podaje sumy dla stawek zw/0/np) w fakturach ({filled.Count}): " +
                string.Join(", ", filled.Take(10).Select(x => $"{x.Number} ({string.Join("/", JpkFaMapping.SummaryFilledFromLines(x).Select(r => r.ToLowerInvariant()))})")) +
                (filled.Count > 10 ? " …" : "") + ".");
        if (plan.Invoices.Any(x => x.Buyer is null))
            plan.Warnings.Add($"Faktury bez NIP nabywcy ({plan.Invoices.Count(x => x.Buyer is null)}): dokument bez nabywcy, nazwa i adres w uwagach.");
        return (plan, []);
    }

    public static VatImportPreview Preview(Plan plan, IReadOnlyList<string> warnings) => new(plan.File.Period, plan.File.FormCode, plan.File.Purpose,
        null, plan.File.Invoices.Count, 0, plan.New, plan.Skipped, plan.Contractors.Count(x => x.ExistingId is null),
        plan.Contractors.Count(x => x.GusCandidate), 0, [], [.. warnings, .. plan.Warnings])
    {
        DocumentsToComplete = plan.ToComplete,
        Lines = plan.File.Invoices.Sum(x => x.Lines.Count),
        Addresses = plan.Addresses.Count,
        DateFrom = plan.File.DateFrom,
        DateTo = plan.File.DateTo,
        Replacements = [.. plan.Invoices.Where(x => x.Question is not null && !x.Refused).Select(x => new ImportReplacement(x.Invoice.Number, x.Buyer?.Name ?? x.Invoice.BuyerName, x.Question!))]
    };

    public async Task<VatRegisterImport> Execute(Plan plan, IExchangeRateReader tables, string fileName, bool enrich, Guid actor, Guid issuer, string actorName,
        string correlation, DateTimeOffset now, CancellationToken ct)
    {
        var file = plan.File;
        var import = new VatRegisterImport
        {
            Period = file.Period,
            FormCode = file.FormCode,
            FormVariant = file.FormVariant,
            Purpose = file.Purpose,
            FileName = Path.GetFileName(fileName) is { Length: > 0 } name ? name[..Math.Min(name.Length, 260)] : null,
            FileHash = plan.Hash,
            FileCreatedAt = file.CreatedAt,
            ActorId = actor,
            ActorIssuerId = issuer,
            ActorName = actorName,
            SaleRows = file.Invoices.Count,
            DocumentsCreated = plan.New,
            DocumentsCompleted = plan.ToComplete,
            ContractorsCreated = plan.Contractors.Count(x => x.ExistingId is null),
            EnrichFromGus = enrich,
            DateFrom = file.DateFrom,
            DateTo = file.DateTo
        };
        db.VatRegisterImports.Add(import);
        await db.SaveChangesAsync(ct);
        await CreateContractors(db, plan.Contractors, import.Id, enrich, actor, issuer, actorName, correlation, now, ct);
        await db.SaveChangesAsync(ct);

        foreach (var address in plan.Addresses)
        {
            var row = new ContractorAddress(address.Contractor.Id!.Value, RegisteredAddressType)
            {
                Street = address.Address.Street,
                PostalCode = address.Address.PostalCode,
                City = address.Address.City,
                Region = address.Address.Region,
                CountryCode = address.Contractor.Key.Country,
                ValidFrom = address.ValidFrom,
                IsDefault = address.IsDefault
            };
            db.ContractorAddresses.Add(row);
            await db.SaveChangesAsync(ct);
            db.ContractorChanges.Add(new ContractorChange(row.ContractorId, actor, issuer, actorName, now, correlation, null,
                ContractorDetailMapping.Snapshot(row), "ContractorAddress", row.Id));
        }

        var kinds = await db.DocumentKinds.AsNoTracking().ToDictionaryAsync(x => x.Symbol, x => x.Id, ct);
        var currencies = (await db.Currencies.AsNoTracking().Select(x => x.Code).ToListAsync(ct)).ToHashSet(StringComparer.Ordinal);
        foreach (var planned in plan.Invoices.Where(x => x.ExistingId is null))
        {
            var invoice = planned.Invoice;
            planned.Created = new Document
            {
                DocumentKindId = kinds[JpkFaMapping.KindSymbol(invoice)],
                AuthorContractorId = Contractor.OwnCompanyId,
                Number = Clip(invoice.Number, 256),
                IssueDate = invoice.IssueDate,
                SaleDate = invoice.SaleDate,
                CurrencyCode = invoice.Currency is { } c && currencies.Contains(c) ? c : null,
                TotalAmount = invoice.Amounts.TryGetValue("P_15", out var total) ? total : null,
                Notes = BuyerNote(planned),
                Attention = Clip($"{planned.Attention} {Unclear(invoice)}", DocumentValidation.AttentionLength)
            };
            db.Documents.Add(planned.Created);
        }
        await db.SaveChangesAsync(ct);

        // Powiązania wskazują dokumenty sprzedaży firmy po numerze (także te z tego importu) — tylko gdy numer ma jeden dokument.
        var related = plan.Invoices.SelectMany(x => References(x.Invoice)).Select(JpkFaMapping.Normalize).Distinct().ToList();
        var byNumber = plan.Invoices.Select(x => (Number: JpkFaMapping.Normalize(x.Invoice.Number), x.Id))
            .Concat((await db.Documents.AsNoTracking().Where(d => d.AuthorContractorId == Contractor.OwnCompanyId && d.NumberNormalized != null && related.Contains(d.NumberNormalized))
                .Select(d => new { d.Id, d.NumberNormalized }).ToListAsync(ct)).Select(x => (Number: x.NumberNormalized!, x.Id)))
            .Distinct().ToLookup(x => x.Number, x => x.Id, StringComparer.Ordinal);

        var lookups = await Lookups.Load(db, ct);
        var rates = new DocumentRates(db, tables);
        foreach (var planned in plan.Invoices.Where(x => x.ExistingId is null))
        {
            await AddChildren(planned, planned.Created!, lookups, byNumber, replaceSummary: false, ct);
            await db.SaveChangesAsync(ct);
            await RelatedPartyMarker.ApplyStored(db, planned.Id, ct);
            await rates.AssignStored(planned.Id, ct);
            var data = (await DocumentStore.Load(db, Guid.Empty, planned.Id, ct))!.Data;
            db.DocumentChanges.Add(new DocumentChange("Document", planned.Id, actor, issuer, actorName, now, correlation, null, JsonSerializer.Serialize(data, Json)));
        }
        await db.SaveChangesAsync(ct);

        // Uzupełnienie dokumentów bez pozycji (ADR-052 decyzja 1), a po zgodzie — zastąpienie treści.
        foreach (var planned in plan.Invoices.Where(x => x.ExistingId is not null && x.Writes))
        {
            var invoice = planned.Invoice;
            var before = JsonSerializer.Serialize((await DocumentStore.Load(db, Guid.Empty, planned.Id, ct))!.Data, Json);
            var document = await db.Documents.SingleAsync(x => x.Id == planned.Id, ct);
            document.DocumentKindId = kinds[JpkFaMapping.KindSymbol(invoice)];
            // Zgoda na zastąpienie treści: dane z pliku, a to, czego plik nie podaje, zostaje.
            if (planned.Agreed) (document.IssueDate, document.SaleDate, document.CurrencyCode, document.TotalAmount) = (invoice.IssueDate ?? document.IssueDate, invoice.SaleDate ?? document.SaleDate,
                invoice.Currency is { } known && currencies.Contains(known) ? known : document.CurrencyCode, invoice.Amounts.TryGetValue("P_15", out var gross) ? gross : document.TotalAmount);
            document.IssueDate ??= invoice.IssueDate;
            document.SaleDate ??= invoice.SaleDate;
            document.CurrencyCode ??= invoice.Currency is { } c && currencies.Contains(c) ? c : null;
            if (Unclear(invoice) is { } unclear) Note(document, unclear);
            document.TotalAmount ??= invoice.Amounts.TryGetValue("P_15", out var total) ? total : null;
            db.Entry(document).Property(x => x.UpdatedAtUtc).IsModified = true;
            // Pozycje powstają od nowa: pola własne, towar i kategoria wracają do tej samej pozycji.
            var own = await OwnLineValues.Keep(db, [planned.Id], ct);
            var kept = await KeptAssignments.Load(db, planned.Id, ct);
            await db.DocumentLines.Where(x => x.DocumentId == planned.Id).ExecuteDeleteAsync(ct);
            var lines = await AddChildren(planned, document, lookups, byNumber, replaceSummary: true, ct);
            foreach (var line in lines) (line.ProductId, line.AccountingCategoryId) = kept.Of(line.LineNumber, line.Name);
            await db.SaveChangesAsync(ct);
            own.Attach(db, planned.Id, [.. lines.Select(x => new DocumentLineData(x.LineNumber, Name: x.Name))], lines);
            own.Audit(db, (record, id, was, next) => new(record, id, actor, issuer, actorName, now, correlation, was, next));
            document.Attention = own.Attention(planned.Id, document.Attention);
            await db.SaveChangesAsync(ct);
            await RelatedPartyMarker.ApplyStored(db, planned.Id, ct);
            await rates.AssignStored(planned.Id, ct);
            var after = JsonSerializer.Serialize((await DocumentStore.Load(db, Guid.Empty, planned.Id, ct))!.Data, Json);
            if (before != after) db.DocumentChanges.Add(new DocumentChange("Document", planned.Id, actor, issuer, actorName, now, correlation, before, after));
        }
        await db.SaveChangesAsync(ct);
        await AdvanceLinks.Waiting(db, (record, id, before, after) => new(record, id, actor, issuer, actorName, now, correlation, before, after), ct);
        return import;
    }

    private static void Note(Document document, string text)
    {
        if (document.Attention?.Contains(text, StringComparison.Ordinal) != true) document.Attention = Clip($"{document.Attention} {text}", DocumentValidation.AttentionLength);
    }

    // Numery faktur wskazanych przez fakturę: korygowana i zaliczkowe.
    private static IEnumerable<string> References(JpkFaInvoice invoice) =>
        invoice.AdvanceNumbers.Append(invoice.CorrectedNumber ?? "").Where(x => JpkFaMapping.Normalize(x).Length > 0);

    private static string? Unclear(JpkFaInvoice invoice) => JpkFaMapping.Summary(invoice).Where(x => x.Category == "KR" && x.Rate is null)
        .Select(x => JpkVatMapping.RateUnclear(x.Net, x.Vat)).ToArray() is { Length: > 0 } found ? string.Join(" ", found) : null;

    private sealed record Lookups(Dictionary<string, int> Rates, Dictionary<string, int> Categories, Dictionary<string, int> Descriptions,
        Dictionary<string, int> Relations)
    {
        public static async Task<Lookups> Load(CompanyDbContext db, CancellationToken ct) => new(
            await db.VatRates.AsNoTracking().ToDictionaryAsync(x => x.Code, x => x.Id, ct),
            await db.VatCategories.AsNoTracking().ToDictionaryAsync(x => x.Code, x => x.Id, ct),
            await db.DocumentDescriptionKinds.AsNoTracking().ToDictionaryAsync(x => x.Code, x => x.Id, ct),
            await db.DocumentRelationKinds.AsNoTracking().ToDictionaryAsync(x => x.Code, x => x.Id, ct));
    }

    private async Task<List<DocumentLine>> AddChildren(PlannedInvoice planned, Document document, Lookups lookups, ILookup<string, int> byNumber, bool replaceSummary, CancellationToken ct)
    {
        var id = planned.Id; var invoice = planned.Invoice;
        List<DocumentLine> lines = [.. invoice.Lines.Select(x => new DocumentLine
        {
            DocumentId = id,
            LineNumber = x.LineNumber,
            Name = Clip(x.Name, 512),
            Unit = Clip(x.Unit, 256),
            Quantity = x.Quantity,
            UnitPriceNet = x.UnitNet,
            UnitPriceGross = x.UnitGross,
            Discount = x.Discount,
            NetAmount = x.Net,
            GrossAmount = x.Gross,
            VatRateId = JpkFaMapping.RateCode(x.Rate) is { } r && lookups.Rates.TryGetValue(r, out var rate) ? rate : null
        })];
        db.DocumentLines.AddRange(lines);
        if (replaceSummary) await db.DocumentVatSummaries.Where(x => x.DocumentId == id).ExecuteDeleteAsync(ct);
        foreach (var line in JpkFaMapping.Summary(invoice))
            if (lookups.Categories.TryGetValue(line.Category, out var category))
                db.DocumentVatSummaries.Add(new DocumentVatSummary
                {
                    DocumentId = id,
                    VatCategoryId = category,
                    VatRateId = line.Rate is { } r && lookups.Rates.TryGetValue(r, out var rate) ? rate : null,
                    NetAmount = line.Net,
                    VatAmount = line.Vat,
                    VatAmountPLN = line.VatPln
                });
        var hasDescriptions = planned.ExistingId is not null && await db.DocumentDescriptions.AnyAsync(x => x.DocumentId == id, ct);
        if (!hasDescriptions)
            foreach (var (kind, value) in JpkFaMapping.Descriptions(invoice))
                if (lookups.Descriptions.TryGetValue(kind, out var kindId))
                    db.DocumentDescriptions.Add(new DocumentDescription { DocumentId = id, DescriptionKindId = kindId, Value = Clip(value, 3500) });
        // Kilka dokumentów o tym numerze (np. z różnych lat): zostaje sam numer, a właściwy wskazuje użytkownik.
        int? Related(string number)
        {
            var found = byNumber[JpkFaMapping.Normalize(number)].Where(x => x != id).ToList();
            if (found.Count > 1) Note(document, $"Dokumentów o numerze {number} jest kilka — wskaż właściwy na zakładce „Powiązania”.");
            return found.Count == 1 ? found[0] : null;
        }
        var hasRelations = planned.ExistingId is not null && await db.DocumentRelations.AnyAsync(x => x.DocumentId == id, ct);
        if (!hasRelations)
        {
            if (invoice.CorrectedNumber is { } corrected && lookups.Relations.TryGetValue("COR", out var correctionKind))
                db.DocumentRelations.Add(new DocumentRelation
                {
                    DocumentId = id,
                    RelationKindId = correctionKind,
                    RelatedNumber = Clip(corrected, 256),
                    RelatedDocumentId = Related(corrected),
                    CorrectionReason = Clip(invoice.CorrectionReason, 256),
                    CorrectedPeriod = Clip(invoice.CorrectedPeriod, 256)
                });
            foreach (var advance in lookups.Relations.TryGetValue("ADV", out var advanceKind) ? invoice.AdvanceNumbers : [])
                db.DocumentRelations.Add(new DocumentRelation
                {
                    DocumentId = id,
                    RelationKindId = advanceKind,
                    RelatedNumber = Clip(advance, 256),
                    RelatedDocumentId = Related(advance)
                });
        }
        if (!await db.DocumentParties.AnyAsync(x => x.DocumentId == id, ct))
        {
            db.DocumentParties.Add(new DocumentParty { DocumentId = id, PartyRoleId = SellerRole, ContractorId = Contractor.OwnCompanyId });
            if (planned.Buyer?.Id is { } buyer) db.DocumentParties.Add(new DocumentParty { DocumentId = id, PartyRoleId = BuyerRole, ContractorId = buyer });
        }
        return lines;
    }

    private static string? BuyerNote(PlannedInvoice planned) => planned.Buyer is null && (planned.Invoice.BuyerName ?? planned.Invoice.BuyerAddress) is not null
        ? Clip($"Nabywca: {planned.Invoice.BuyerName}, {planned.Invoice.BuyerAddress}", 2000) : null;

    private static string? Clip(string? value, int length) => string.IsNullOrWhiteSpace(value) ? null : value.Trim()[..Math.Min(value.Trim().Length, length)];
}
