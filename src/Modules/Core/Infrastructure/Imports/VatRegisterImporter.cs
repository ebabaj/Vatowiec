using System.Security.Cryptography;
using System.Text.Json;
using Microsoft.EntityFrameworkCore;
using Vatowiec.Core.Application;
using Vatowiec.Core.Domain;
using Vatowiec.Core.Infrastructure.Documents;
using Vatowiec.Core.Infrastructure.Persistence;
using Vatowiec.SharedContracts;

namespace Vatowiec.Core.Infrastructure.Imports;

// ADR-051: plan i wykonanie importu rejestru VAT z pliku JPK. Plan liczymy od nowa w transakcji
// zapisu, żeby podgląd i zapis korzystały z tych samych reguł, a zapis z aktualnego stanu bazy.
public sealed class VatRegisterImporter(CompanyDbContext db)
{
    public const int SellerRole = 1, BuyerRole = 2, RegisteredAddressType = 1;
    private static readonly JsonSerializerOptions Json = new(JsonSerializerDefaults.Web);

    public sealed record ContractorKey(string Country, string? TaxId, string? VatEuId);

    public sealed class PlannedContractor(ContractorKey key, string name, int? existingId)
    {
        public bool Ambiguous { get; init; }
        public ContractorKey Key { get; } = key;
        public string Name { get; } = name;
        public int? ExistingId { get; } = existingId;
        public Contractor? Created { get; set; }
        public int? Id => ExistingId ?? Created?.Id;
        // ADR-050: nazwy z dokumentów importu z datą dokumentu — dla nowego kontrahenta powstają
        // z nich wersje nazwy (pierwsza „od zawsze”, każda zmiana od daty dokumentu).
        public List<(string? Name, DateOnly? Date)> SeenNames { get; } = [];
        public IReadOnlyList<(DateOnly ValidFrom, string Name)> NameVersions => ContractorHistory.Versions(SeenNames);
        public bool GusCandidate => ExistingId is null && Key.Country == "PL" && Key.TaxId is { Length: 10 } tax && tax.All(char.IsAsciiDigit);
    }

    public sealed class PlannedDocument(JpkVatRow first, PlannedContractor? contractor, bool purchase, int? existingId)
    {
        public JpkVatRow First { get; } = first;
        public PlannedContractor? Contractor { get; } = contractor;
        public bool Purchase { get; } = purchase;
        public int? ExistingId { get; } = existingId;
        public Document? Created { get; set; }
        public int Id => ExistingId ?? Created!.Id;
    }

    public sealed class Plan
    {
        public required JpkVatFile File { get; init; }
        public required string Hash { get; init; }
        public List<string> Warnings { get; } = [];
        public List<PlannedContractor> Contractors { get; } = [];
        public List<PlannedDocument> Documents { get; } = [];
        public List<(JpkVatRow Row, PlannedDocument Document)> Rows { get; } = [];
        public int[] PreviousImports { get; set; } = [];
        public int ReplacedEntries { get; set; }
        // ADR-069 §9: zastane wiersze, grupy (konflikty, wiersze zostawione), numery dokumentów grup i odcisk planu.
        public IReadOnlyList<VatImportExistingEntry> Existing { get; set; } = [];
        public IReadOnlyList<VatImportGroup> Groups { get; set; } = [];
        // ADR-069 §7.11: dokumenty z ulgą na złe długi i wiersze pliku, z którymi porównujemy ich podstawę.
        public IReadOnlyList<VatImportReliefDocument> Reliefs { get; set; } = [];
        public IReadOnlyList<VatImportFileEntry> FileEntries { get; set; } = [];
        public Dictionary<int, string?> Numbers { get; set; } = [];
        public string Token { get; set; } = "";
        public IEnumerable<VatImportGroup> Conflicts => Groups.Where(x => x.Action == VatImportConflicts.Conflict);
    }

    public static (JpkVatParseResult Parsed, byte[]? Bytes) Read(VatImportRequest? value)
    {
        byte[] bytes;
        try { bytes = Convert.FromBase64String(value?.ContentBase64 ?? ""); }
        catch (FormatException) { return (new(null, ["Nie można odczytać przesłanego pliku."], []), null); }
        if (bytes.Length == 0) return (new(null, ["Plik jest pusty."], []), null);
        using var stream = new MemoryStream(bytes, false);
        return (JpkVatParser.Parse(stream), bytes);
    }

    public async Task<(Plan? Plan, string[] Errors)> Analyze(JpkVatFile file, byte[] bytes, CancellationToken ct)
    {
        var plan = new Plan { File = file, Hash = Convert.ToHexString(SHA256.HashData(bytes)) };
        if (await CheckCompany(db, file.TaxId, plan.Warnings, ct) is { } wrong) return (null, [wrong]);
        if (await MissingKinds(db, ["FS", "FZ"], ct) is { } missing) return (null, [missing]);
        foreach (var (kind, label) in new[] { (VatRegisterKind.Sale, "sprzedaży"), (VatRegisterKind.Purchase, "zakupu") })
            if (!await db.VatRegisters.AnyAsync(x => x.Kind == kind, ct)) return (null, [$"Brak rejestru VAT {label} w słowniku rejestrów VAT."]);
        var index = await ContractorIndex.Load(db, ct);
        PlannedContractor? ContractorFor(JpkVatRow row) => index.For(JpkVatMapping.Contractor(row), row.ContractorName, row.IssueDate);

        var numbers = file.Sales.Concat(file.Purchases).Select(x => JpkVatMapping.Normalize(x.DocumentNumber)).Where(x => x.Length > 0).Distinct().ToList();
        var ksefNumbers = file.Sales.Concat(file.Purchases).Select(x => x.KsefNumber).OfType<string>().Distinct().ToList();
        var candidates = await db.Documents.AsNoTracking().Where(x => x.NumberNormalized != null && numbers.Contains(x.NumberNormalized) ||
                x.KsefNumber != null && ksefNumbers.Contains(x.KsefNumber))
            .Select(x => new
            {
                x.Id,
                x.AuthorContractorId,
                x.NumberNormalized,
                x.KsefNumber,
                x.IssueDate,
                Seller = db.DocumentParties.Where(p => p.DocumentId == x.Id && p.PartyRoleId == SellerRole).Select(p => (int?)p.ContractorId).FirstOrDefault(),
                Direction = db.DocumentKinds.Where(k => k.Id == x.DocumentKindId).Select(k => k.Direction).FirstOrDefault()
            }).ToListAsync(ct);
        var documents = candidates.ToLookup(x => (x.AuthorContractorId, x.NumberNormalized));
        // Numer KSeF jest unikalny w bazie, więc dopasowujemy także po nim.
        var byKsef = candidates.Where(x => x.KsefNumber != null).ToDictionary(x => x.KsefNumber!, StringComparer.Ordinal);
        // Kluczem źródłowym zakupu jest kraj i identyfikator sprzedawcy, także przed nadaniem Id w bazie firmy.
        var planned = new Dictionary<(ContractorKey? Seller, string Number), PlannedDocument>();
        var unsigned = new List<string>();
        var plannedKsef = new Dictionary<string, PlannedDocument>(StringComparer.Ordinal);
        var linked = new Dictionary<int, PlannedDocument>();
        foreach (var row in file.Sales.Concat(file.Purchases))
        {
            var contractor = ContractorFor(row);
            var purchase = JpkVatMapping.IsPurchaseDocument(row);
            var number = JpkVatMapping.Normalize(row.DocumentNumber);
            var key = (purchase ? contractor?.Key : null, number);
            var label = $"Wiersz {row.LineNumber} ({row.Register}), dowód {row.DocumentNumber}";
            if (purchase && (contractor is null || string.IsNullOrEmpty(contractor.Key.TaxId) && contractor.Key.VatEuId is not { Length: > 2 }))
                return (null, [$"{label} — konflikt importu. Brak jednoznacznego identyfikatora sprzedawcy."]);
            if (contractor?.Ambiguous == true)
                return (null, [$"{label} — konflikt importu. Kilku kontrahentów ma ten sam identyfikator."]);
            if (number.Length == 0) return (null, [$"{label} — brak numeru dowodu."]);
            int? authorId = purchase ? contractor!.ExistingId : Contractor.OwnCompanyId;
            var hits = documents[(authorId, number)].Where(_ => authorId.HasValue).ToArray();
            // Dokument bez wystawcy rozpoznajemy po sprzedawcy, numerze i dacie; wystawcy import nie wpisuje, tylko o nim mówi.
            if (hits.Length == 0)
            {
                hits = [.. documents[(null, number)].Where(x => SameInvoice.Unsigned(x.AuthorContractorId, x.Seller, x.Direction, authorId) &&
                    (x.IssueDate is null || row.IssueDate is null || x.IssueDate == row.IssueDate))];
                if (hits.Length == 1) unsigned.Add(row.DocumentNumber ?? number);
            }
            var invoice = row.KsefNumber is { } k ? byKsef.GetValueOrDefault(k) : null;
            if (hits.Length > 1 || invoice is not null && (authorId is null || invoice.AuthorContractorId != authorId && !SameInvoice.Unsigned(invoice.AuthorContractorId, invoice.Seller, invoice.Direction, authorId) ||
                invoice.NumberNormalized != number || hits.Length == 1 && invoice.Id != hits[0].Id) ||
                hits.Length == 1 && hits[0].KsefNumber is { } known && row.KsefNumber is { } incoming && known != incoming)
                return (null, [$"{label} — konflikt numeru dowodu, numeru KSeF lub sprzedawcy z dokumentami firmy."]);
            var found = invoice?.Id ?? hits.SingleOrDefault()?.Id;
            if (!planned.TryGetValue(key, out var document))
            {
                document = new PlannedDocument(row, contractor, purchase, found);
                planned.Add(key, document);
                plan.Documents.Add(document);
            }
            if (document.Purchase != purchase || document.First.KsefNumber != row.KsefNumber && purchase ||
                purchase && document.First.IssueDate != row.IssueDate ||
                row.KsefNumber is { } kn && !plannedKsef.TryAdd(kn, document) && plannedKsef[kn] != document ||
                found is { } id && !linked.TryAdd(id, document) && linked[id] != document)
                return (null, [$"{label} — konflikt danych dokumentu lub sprzedawcy między wierszami importu."]);
            plan.Rows.Add((row, document));
        }
        // Niejednoznaczna stawka nie zatrzymuje pliku: nowy dokument zapisuje się bez niej, z opisem w „Wymaga uwagi”.
        var unclear = plan.Rows.Where(x => x.Document is { ExistingId: null, Purchase: false } && Unclear(x.Row).Length > 0).Select(x => x.Row.DocumentNumber).Distinct().ToList();
        if (unclear.Count > 0)
            plan.Warnings.Add($"Faktury, w których z kwot nie wynika jedna stawka VAT: {unclear.Count} ({string.Join(", ", unclear.Take(10))}{(unclear.Count > 10 ? "…" : "")}). Dokumenty zapiszą się bez stawki, z opisem w „Wymaga uwagi”.");
        if (unsigned.Distinct().ToList() is { Count: > 0 } open)
            plan.Warnings.Add($"Faktury, które są już w dokumentach, ale bez wystawcy: {open.Count} ({string.Join(", ", open.Take(10))}{(open.Count > 10 ? "…" : "")}). Rozpoznano je po sprzedawcy, numerze i dacie — uzupełnij wystawcę w dokumentach.");
        plan.Contractors.AddRange(index.Planned);
        // Zastępujemy tylko poprzednie importy rejestru VAT (JPK_V7) tego okresu, nie importy JPK_FA.
        plan.PreviousImports = await db.VatRegisterImports.AsNoTracking()
            .Where(x => x.Period == file.Period && x.ReplacedByImportId == null && x.FormCode.StartsWith("JPK_V7")).Select(x => x.Id).ToArrayAsync(ct);
        await PlanGroups(plan, ct);
        return (plan, []);
    }

    // ADR-069 §9 „konflikt”: zastane wiersze — poprzednich importów okresu (także przeniesione do innego miesiąca) i wiersze
    // dokumentów z pliku w importowanym okresie — w grupach; ręczne = wpisane w Vatowcu, poprawione albo przeniesione.
    private async Task PlanGroups(Plan plan, CancellationToken ct)
    {
        var period = plan.File.Period;
        var previous = plan.PreviousImports;
        var documents = plan.Documents.Where(x => x.ExistingId is not null).Select(x => x.ExistingId!.Value).Distinct().ToList();
        var found = await db.VatRegisterEntries.AsNoTracking()
            .Where(x => x.ImportId != null && previous.Contains(x.ImportId.Value) || x.Period == period && documents.Contains(x.DocumentId))
            .Select(x => new { x.Id, x.DocumentId, x.Period, x.Register, x.EventKind, x.ImportId, x.ManualChangedAtUtc, x.RowVersion }).ToListAsync(ct);
        var ids = found.Select(x => x.Id).ToList();
        // ADR-089 §12: wiersz z polem własnym uzupełnił użytkownik, więc import nie zastępuje go bez jego decyzji (jak wiersza poprawionego w VATowcu).
        var own = (await db.OwnFieldValues.AsNoTracking().Where(x => x.VatEntryId != null && ids.Contains(x.VatEntryId.Value)).Select(x => x.VatEntryId!.Value).Distinct().ToListAsync(ct)).ToHashSet();
        var amounts = (await db.VatRegisterAmounts.AsNoTracking().Where(x => ids.Contains(x.EntryId)).Select(x => new { x.EntryId, x.Field, x.Amount }).ToListAsync(ct))
            .ToLookup(x => x.EntryId, x => new VatRegisterAmountItem(x.Field, x.Amount));
        var referrers = (await db.VatRegisterEntries.AsNoTracking().Where(x => x.RelatedEntryId != null && ids.Contains(x.RelatedEntryId.Value))
            .Select(x => new { x.Id, Related = x.RelatedEntryId!.Value }).ToListAsync(ct)).ToLookup(x => x.Related, x => x.Id);
        plan.Existing = [.. found.Select(x => new VatImportExistingEntry(x.Id, x.DocumentId, x.Period, x.Register, x.EventKind,
            x.ImportId is not { } import || !previous.Contains(import) || x.ManualChangedAtUtc is not null || x.Period != period || own.Contains(x.Id),
            Convert.ToBase64String(x.RowVersion), [.. amounts[x.Id]], [.. referrers[x.Id]]))];
        var fileEntries = plan.Rows.Where(x => x.Document.ExistingId is not null)
            .Select(x => new VatImportFileEntry(x.Document.ExistingId!.Value, period, x.Row.Register, JpkVatMapping.EventKind(x.Row), x.Row.Amounts)).ToList();
        plan.FileEntries = fileEntries;
        plan.Reliefs = await Reliefs([.. found.Select(x => x.DocumentId).Concat(documents)], ct);
        plan.Groups = VatImportReliefs.Protect(VatImportConflicts.Plan(plan.Existing, fileEntries), fileEntries, plan.Reliefs);
        plan.Token = VatImportConflicts.Token(plan.Hash, plan.Groups, plan.Existing);
        plan.ReplacedEntries = plan.Groups.Where(x => x.Action == VatImportConflicts.Replace).Sum(x => x.EntryIds.Length);
        var shown = plan.Groups.Where(x => x.Action != VatImportConflicts.Replace).Select(x => x.DocumentId).Distinct().ToList();
        plan.Numbers = await db.Documents.AsNoTracking().Where(x => shown.Contains(x.Id)).ToDictionaryAsync(x => x.Id, x => x.Number, ct);
    }

    // Ulga bywa w innym miesiącu niż faktura, więc czytamy wszystkie wiersze dokumentu, który ją ma.
    private async Task<IReadOnlyList<VatImportReliefDocument>> Reliefs(HashSet<int> documents, CancellationToken ct)
    {
        var ids = (await db.VatRegisterEntries.AsNoTracking().Where(x => x.EventKind == VatEntryEventKind.BadDebt || x.EventKind == VatEntryEventKind.DebtorCorr)
            .Select(x => x.DocumentId).Distinct().ToListAsync(ct)).Where(documents.Contains).ToList();
        if (ids.Count == 0) return [];
        var entries = await db.VatRegisterEntries.AsNoTracking().Where(x => ids.Contains(x.DocumentId)).OrderBy(x => x.Id)
            .Select(x => new { x.Id, x.DocumentId, x.Register, x.EventKind, x.VatRegisterId, x.Period, x.RelatedEntryId }).ToListAsync(ct);
        var amounts = (await db.VatRegisterAmounts.AsNoTracking().Where(x => db.VatRegisterEntries.Any(e => e.Id == x.EntryId && ids.Contains(e.DocumentId)))
            .Select(x => new { x.EntryId, x.Field, x.Amount }).ToListAsync(ct)).ToLookup(x => x.EntryId, x => new VatRegisterAmountItem(x.Field, x.Amount));
        var purchases = (await db.Documents.AsNoTracking().Where(x => ids.Contains(x.Id) &&
            db.DocumentKinds.Any(k => k.Id == x.DocumentKindId && k.Direction == DocumentDirection.Purchase)).Select(x => x.Id).ToListAsync(ct)).ToHashSet();
        return [.. entries.GroupBy(x => x.DocumentId).Select(d => new VatImportReliefDocument(d.Key, purchases.Contains(d.Key),
            [.. d.Select(x => new VatAdjustmentEntry(x.Id, x.Register, x.EventKind, x.VatRegisterId, x.Period, x.RelatedEntryId, [.. amounts[x.Id]],
                x.Register == VatRegisterKind.Sale && purchases.Contains(d.Key)))]))];
    }

    // Decyzje „zastąp”, które razem obniżyłyby kwoty faktury poniżej ujętej od niej ulgi (numery dokumentów).
    public async Task<string[]> ReliefProblems(Plan plan, IReadOnlyDictionary<string, bool> decisions, CancellationToken ct)
    {
        var ids = VatImportReliefs.Problems(plan.Groups, plan.FileEntries, plan.Reliefs, decisions);
        return ids.Count == 0 ? [] : [.. (await db.Documents.AsNoTracking().Where(x => ids.Contains(x.Id)).Select(x => new { x.Id, x.Number }).ToListAsync(ct))
            .Select(x => x.Number ?? $"dokument nr {x.Id}")];
    }

    public static VatImportPreview Preview(Plan plan, VatImportItem[] previous, IReadOnlyList<string> warnings) => new(plan.File.Period,
        plan.File.FormCode, plan.File.Purpose, plan.File.SystemName, plan.File.Sales.Count, plan.File.Purchases.Count,
        plan.Documents.Count(x => x.ExistingId is null), plan.Documents.Count(x => x.ExistingId is not null),
        plan.Contractors.Count(x => x.ExistingId is null), plan.Contractors.Count(x => x.GusCandidate), plan.ReplacedEntries,
        previous, [.. warnings, .. plan.Warnings])
    {
        Conflicts = [.. plan.Groups.Where(x => x.Action != VatImportConflicts.Replace).Select(x => new VatImportConflict(x.Key, x.DocumentId,
            plan.Numbers.GetValueOrDefault(x.DocumentId), x.Period, x.Register, x.Kind, x.Action, x.EntryIds.Length, x.FileRows, x.LinkedEntryId,
            x.ExistingAmounts, x.FileAmounts))],
        PlanToken = plan.Token
    };

    public async Task<VatRegisterImport> Execute(Plan plan, string fileName, bool enrich, Guid actor, Guid issuer, string actorName,
        string correlation, DateTimeOffset now, CancellationToken ct, IReadOnlyDictionary<string, bool>? decisions = null)
    {
        decisions ??= new Dictionary<string, bool>();
        var file = plan.File;
        var import = new VatRegisterImport
        {
            Period = file.Period,
            FormCode = file.FormCode,
            FormVariant = file.FormVariant,
            Purpose = file.Purpose,
            FileName = Path.GetFileName(fileName) is { Length: > 0 } name ? name[..Math.Min(name.Length, 260)] : null,
            FileHash = plan.Hash,
            SystemName = file.SystemName is { } system ? system[..Math.Min(system.Length, 256)] : null,
            FileCreatedAt = file.CreatedAt,
            ActorId = actor,
            ActorIssuerId = issuer,
            ActorName = actorName,
            SaleRows = file.Sales.Count,
            PurchaseRows = file.Purchases.Count,
            DocumentsCreated = plan.Documents.Count(x => x.ExistingId is null),
            ContractorsCreated = plan.Contractors.Count(x => x.ExistingId is null),
            EnrichFromGus = enrich
        };
        db.VatRegisterImports.Add(import);
        await db.SaveChangesAsync(ct);

        await CreateContractors(db, plan.Contractors, import.Id, enrich, actor, issuer, actorName, correlation, now, ct);

        // Dokumenty nowe: nagłówek, strony i — dla sprzedaży — stopka VAT z pól K.
        var kinds = await db.DocumentKinds.AsNoTracking().ToDictionaryAsync(x => x.Symbol, x => x.Id, ct);
        var categories = await db.VatCategories.AsNoTracking().ToDictionaryAsync(x => x.Code, x => x.Id, ct);
        var rates = await db.VatRates.AsNoTracking().ToDictionaryAsync(x => x.Code, x => x.Id, ct);
        var created = plan.Documents.Where(x => x.ExistingId is null).ToList();
        foreach (var planned in created)
        {
            var row = planned.First;
            var symbol = JpkVatMapping.KindSymbol(row);
            planned.Created = new Document
            {
                DocumentKindId = kinds.TryGetValue(symbol, out var kind) ? kind : kinds[planned.Purchase ? "FZ" : "FS"],
                KsefNumber = Clip(row.KsefNumber, 36),
                AuthorContractorId = planned.Purchase ? planned.Contractor?.Id : Contractor.OwnCompanyId,
                IssueDate = row.IssueDate,
                Number = Clip(row.DocumentNumber, 256),
                SaleDate = row.SaleDate,
                ReceivedDate = row.ReceivedDate,
                Attention = planned.Purchase ? null
                    : Clip(string.Join(" ", plan.Rows.Where(x => x.Document == planned && x.Row.Register == VatRegisterKind.Sale).SelectMany(x => Unclear(x.Row)).Distinct()), DocumentValidation.AttentionLength)
            };
            db.Documents.Add(planned.Created);
        }
        await db.SaveChangesAsync(ct);
        foreach (var planned in created)
        {
            var id = planned.Created!.Id;
            var parties = new List<DocumentParty>();
            if (planned.Purchase)
            {
                if (planned.Contractor?.Id is { } seller) parties.Add(new DocumentParty { DocumentId = id, PartyRoleId = SellerRole, ContractorId = seller });
                parties.Add(new DocumentParty { DocumentId = id, PartyRoleId = BuyerRole, ContractorId = Contractor.OwnCompanyId });
            }
            else
            {
                parties.Add(new DocumentParty { DocumentId = id, PartyRoleId = SellerRole, ContractorId = Contractor.OwnCompanyId });
                if (planned.Contractor?.Id is { } buyer) parties.Add(new DocumentParty { DocumentId = id, PartyRoleId = BuyerRole, ContractorId = buyer });
            }
            db.DocumentParties.AddRange(parties);
            var summaries = new List<DocumentVatSummary>();
            if (!planned.Purchase)
                foreach (var line in plan.Rows.Where(x => x.Document == planned && x.Row.Register == VatRegisterKind.Sale).SelectMany(x => JpkVatMapping.SaleSummary(x.Row)))
                {
                    if (!categories.TryGetValue(line.CategoryCode, out var category)) continue;
                    summaries.Add(new DocumentVatSummary
                    {
                        DocumentId = id,
                        VatCategoryId = category,
                        VatRateId = line.RateCode is { } r && rates.TryGetValue(r, out var rate) ? rate : null,
                        NetAmount = line.Net,
                        VatAmount = line.Vat
                    });
                }
            db.DocumentVatSummaries.AddRange(summaries);
            var d = planned.Created;
            // ADR-067: nabywca — podmiot powiązany → opis TP dokumentu sprzedaży.
            DocumentDescriptionData[] descriptions = await RelatedPartyMarker.Needed(db, d.DocumentKindId,
                parties.Select(x => (x.PartyRoleId, x.ContractorId)), [], ct) is { } tp ? [RelatedPartyMarker.Description(tp)] : [];
            db.DocumentDescriptions.AddRange(descriptions.Select(x => new DocumentDescription { DocumentId = id, DescriptionKindId = x.DescriptionKindId, Value = x.Value }));
            var data = new DocumentData(new DocumentHeaderData(d.DocumentKindId, d.KsefNumber, d.CurrencyCode, d.AuthorContractorId, d.IssueDate,
                    d.IssuePlace, d.Number, d.SaleDate, d.PeriodFrom, d.PeriodTo, d.TotalAmount, d.KsefAssignedAt, d.ReceivedDate, d.Notes, d.Description, d.InternalNumber),
                [], [.. summaries.Select(x => new DocumentVatSummaryData(x.VatCategoryId, x.VatRateId, x.NetAmount, x.VatAmount, x.VatAmountPLN))],
                [.. parties.Select(x => new DocumentPartyData(x.PartyRoleId, x.ContractorId, x.Share))], [], descriptions, [], [], [], []);
            db.DocumentChanges.Add(new DocumentChange("Document", id, actor, issuer, actorName, now, correlation, null, JsonSerializer.Serialize(data, Json)));
        }
        await db.SaveChangesAsync(ct);

        // Wiersze rejestru (ADR-069 §9): usuwamy wiersze grup zastępowanych (poprzedni import albo konflikt „zastąp”),
        // pozostałe zastane wiersze zostają w wersji z Vatowca i są odłączane od importu, żeby kolejny import ich nie ruszył.
        var previous = plan.PreviousImports;
        var removed = VatImportConflicts.Removed(plan.Groups, decisions).ToList();
        var detached = plan.Existing.Where(x => !removed.Contains(x.Id)).Select(x => x.Id).ToList();
        var manualRemoved = plan.Existing.Where(x => x.Manual && removed.Contains(x.Id)).Select(x => x.Id).ToList();
        var touched = manualRemoved.Concat(detached).ToList();
        var before = await db.VatRegisterEntries.AsNoTracking().Where(x => touched.Contains(x.Id))
            .Select(x => new { x.Id, x.DocumentId, x.Register, x.Period, x.ImportId, x.EventKind, x.VatRegisterId }).ToDictionaryAsync(x => x.Id, ct);
        string Snapshot(int id, int? importId) => JsonSerializer.Serialize(before[id] with { ImportId = importId }, Json);
        foreach (var id in manualRemoved)
            db.DocumentChanges.Add(new DocumentChange("VatRegisterEntry", id, actor, issuer, actorName, now, correlation, Snapshot(id, before[id].ImportId), null));
        foreach (var id in detached.Where(x => before[x].ImportId is not null))
            db.DocumentChanges.Add(new DocumentChange("VatRegisterEntry", id, actor, issuer, actorName, now, correlation,
                Snapshot(id, before[id].ImportId), Snapshot(id, null)));
        if (removed.Count > 0)
        {
            await db.VatRegisterAmounts.Where(x => removed.Contains(x.EntryId)).ExecuteDeleteAsync(ct);
            await db.VatRegisterMarkers.Where(x => removed.Contains(x.EntryId)).ExecuteDeleteAsync(ct);
            await db.VatRegisterEntryBases.Where(x => removed.Contains(x.EntryId)).ExecuteDeleteAsync(ct);
            await db.VatRegisterEntryLines.Where(x => removed.Contains(x.EntryId)).ExecuteDeleteAsync(ct);
            await db.VatRegisterEntryMarginSources.Where(x => removed.Contains(x.EntryId)).ExecuteDeleteAsync(ct);
            await db.VatRegisterEntries.Where(x => removed.Contains(x.Id)).ExecuteDeleteAsync(ct);
        }
        if (detached.Count > 0)
            await db.VatRegisterEntries.Where(x => detached.Contains(x.Id) && x.ImportId != null)
                .ExecuteUpdateAsync(x => x.SetProperty(y => y.ImportId, (int?)null).SetProperty(y => y.UpdatedAtUtc, now), ct);
        if (previous.Length > 0)
            await db.VatRegisterImports.Where(x => previous.Contains(x.Id))
                .ExecuteUpdateAsync(x => x.SetProperty(y => y.ReplacedByImportId, import.Id).SetProperty(y => y.UpdatedAtUtc, now), ct);
        var skipped = VatImportConflicts.Skipped(plan.Groups, decisions);
        var registers = await db.VatRegisters.AsNoTracking().ToListAsync(ct);
        int RegisterFor(string kind, string code) => (registers.FirstOrDefault(r => r.Code == code && r.Kind == kind)
            ?? registers.Where(r => r.Kind == kind).OrderBy(r => r.Id).First()).Id;
        var saleRegister = RegisterFor(VatRegisterKind.Sale, "SPRZEDAZ");
        var purchaseRegister = RegisterFor(VatRegisterKind.Purchase, "ZAKUP");
        // ADR-069 §9: plik nie mówi, który zakup był np. samochodowy — rejestry startowe SPRZEDAZ/ZAKUP, kwoty
        // bez przeliczania; daty wiersza z pliku (DataSprzedazy — przy jej braku równa dacie wystawienia, zasada XSD).
        var entries = plan.Rows.Where(x => x.Document.ExistingId is not { } existing ||
                !skipped.Contains(VatImportConflicts.Key(existing, file.Period, x.Row.Register, JpkVatMapping.EventKind(x.Row))))
            .Select(x => (x.Row, Entry: new VatRegisterEntry
            {
                DocumentId = x.Document.Id,
                Register = x.Row.Register,
                VatRegisterId = x.Row.Register == VatRegisterKind.Sale ? saleRegister : purchaseRegister,
                Period = file.Period,
                ImportId = import.Id,
                LineNumber = x.Row.LineNumber,
                PaymentDueDate = x.Row.PaymentDueDate,
                PaidDate = x.Row.PaidDate,
                SaleDate = x.Row.SaleDate ?? x.Row.IssueDate,
                IssueDate = x.Row.IssueDate,
                ReceivedDate = x.Row.ReceivedDate,
                EventKind = JpkVatMapping.EventKind(x.Row),
                ExportToJpk = true
            })).ToList();
        db.VatRegisterEntries.AddRange(entries.Select(x => x.Entry));
        await db.SaveChangesAsync(ct);
        foreach (var (row, entry) in entries)
        {
            db.VatRegisterAmounts.AddRange(row.Amounts.Select(x => new VatRegisterAmount { EntryId = entry.Id, Field = x.Key, Amount = x.Value }));
            db.VatRegisterMarkers.AddRange(row.Markers.Distinct(StringComparer.Ordinal).Select(x => new VatRegisterMarker { EntryId = entry.Id, Code = Clip(x, 32)! }));
        }
        await db.SaveChangesAsync(ct);
        await Documents.KsefDocumentLinks.LinkByNumber(db, ct);
        await Documents.AdvanceLinks.Waiting(db, (record, id, before, after) => new(record, id, actor, issuer, actorName, now, correlation, before, after), ct);
        return import;
    }

    // ---- Wspólne dla importu JPK_V7 i JPK_FA (ADR-051, ADR-052) ----

    // NIP pliku musi być NIP-em firmy (z profilu albo kontrahenta 0); bez NIP firmy — ostrzeżenie.
    public static async Task<string?> CheckCompany(CompanyDbContext db, string? fileNip, List<string> warnings, CancellationToken ct)
    {
        var profile = await db.CompanyProfiles.AsNoTracking().Select(x => x.Nip).SingleOrDefaultAsync(ct);
        var own = await db.Contractors.AsNoTracking().Where(x => x.Id == Contractor.OwnCompanyId).Select(x => x.TaxId).SingleOrDefaultAsync(ct);
        var companyNip = Digits(profile) ?? Digits(own);
        if (companyNip is null) { warnings.Add("Nie można sprawdzić, czy plik dotyczy tej firmy: firma nie ma wpisanego NIP."); return null; }
        return Digits(fileNip) != companyNip ? "Plik dotyczy innego podatnika (NIP w pliku nie zgadza się z NIP firmy)." : null;
    }

    public static async Task<string?> MissingKinds(CompanyDbContext db, string[] symbols, CancellationToken ct)
    {
        var kinds = await db.DocumentKinds.AsNoTracking().Select(x => x.Symbol).ToListAsync(ct);
        return symbols.FirstOrDefault(x => !kinds.Contains(x)) is { } missing ? $"Brak rodzaju dokumentu {missing} w słowniku rodzajów." : null;
    }

    // Kartoteka kontrahentów do dopasowania po kraju i numerze; nowi kontrahenci są planowani raz na klucz.
    public sealed class ContractorIndex
    {
        private readonly ILookup<(string, string), int> byTax;
        private readonly ILookup<string, int> byVat;
        private readonly Dictionary<ContractorKey, PlannedContractor> planned = [];
        public List<PlannedContractor> Planned { get; } = [];

        private ContractorIndex(ILookup<(string, string), int> tax, ILookup<string, int> vat) { byTax = tax; byVat = vat; }

        public static async Task<ContractorIndex> Load(CompanyDbContext db, CancellationToken ct)
        {
            var existing = await db.Contractors.AsNoTracking().Select(x => new { x.Id, x.CountryCode, x.TaxId, x.VatEuId }).ToListAsync(ct);
            return new(existing.Where(x => x.TaxId != null).ToLookup(x => (x.CountryCode, x.TaxId!), x => x.Id),
                existing.Where(x => x.VatEuId != null).ToLookup(x => x.VatEuId!, x => x.Id));
        }

        // date — data dokumentu, na którym kontrahent występuje pod tą nazwą (ADR-050).
        public PlannedContractor? For((string Country, string? TaxId, string? VatEuId)? value, string? name, DateOnly? date = null)
        {
            if (value is not { } k) return null;
            var key = new ContractorKey(k.Country, k.TaxId, k.VatEuId);
            if (!planned.TryGetValue(key, out var result))
            {
                var matches = key.VatEuId is { Length: >= 2 } vat
                    ? byVat[vat].Concat(byTax[(key.Country, vat[2..])])
                    : byTax[(key.Country, key.TaxId!)].Concat(key.Country == "PL" ? byVat["PL" + key.TaxId] : []);
                var ids = matches.Distinct().ToArray();
                int? id = ids.Length == 1 ? ids[0] : null;
                var label = string.IsNullOrWhiteSpace(name) ? $"Kontrahent {key.VatEuId ?? key.TaxId}" : name.Trim();
                result = new PlannedContractor(key, label.Length > ContractorName.MaxLength ? label[..ContractorName.MaxLength] : label, id) { Ambiguous = ids.Length > 1 };
                planned[key] = result;
                Planned.Add(result);
            }
            result.SeenNames.Add((name, date));
            return result;
        }
    }

    // Kontrahenci: bez kodu (ADR-058 — kod nadaje wyłącznie użytkownik, kontrahent z importu jest poza
    // kartoteką, tylko w bazie przy dokumentach); historia zmian i kolejka GUS importu.
    public static async Task CreateContractors(CompanyDbContext db, IEnumerable<PlannedContractor> contractors, int importId, bool enrich,
        Guid actor, Guid issuer, string actorName, string correlation, DateTimeOffset now, CancellationToken ct)
    {
        var created = contractors.Where(x => x.ExistingId is null).ToList();
        foreach (var contractor in created)
        {
            var versions = contractor.NameVersions;
            contractor.Created = new Contractor(null, versions.Count > 0 ? versions[0].Name : contractor.Name, contractor.Key.Country,
                contractor.Key.TaxId, contractor.Key.VatEuId);
            db.Contractors.Add(contractor.Created);
        }
        await db.SaveChangesAsync(ct);
        foreach (var contractor in created)
        {
            db.ContractorChanges.Add(new ContractorChange(contractor.Created!.Id, actor, issuer, actorName, now, correlation, null,
                ContractorSnapshot(contractor.Created), snapshotVersion: Vatowiec.Core.Infrastructure.Contractors.ContractorSnapshots.Version));
            // ADR-050: kolejne nazwy z dokumentów importu — wpisy historii od daty dokumentu.
            foreach (var (validFrom, name) in contractor.NameVersions.Skip(1))
            {
                var entry = new ContractorName(contractor.Created.Id, validFrom, name);
                db.ContractorNames.Add(entry);
                await db.SaveChangesAsync(ct);
                db.ContractorChanges.Add(new ContractorChange(contractor.Created.Id, actor, issuer, actorName, now, correlation, null,
                    JsonSerializer.Serialize(new { entry.Id, entry.ContractorId, entry.ValidFrom, entry.Name }), "ContractorName", entry.Id));
            }
            db.VatRegisterImportContractors.Add(new VatRegisterImportContractor
            {
                ImportId = importId,
                ContractorId = contractor.Created.Id,
                GusStatus = enrich && contractor.GusCandidate ? VatRegisterGusStatus.Pending : VatRegisterGusStatus.Skipped
            });
        }
    }

    // Ta sama migawka kontrahenta co ContractorEndpoints (ContractorSnapshots, wersja 4 — ADR-067).
    public static string ContractorSnapshot(Contractor row) => Vatowiec.Core.Infrastructure.Contractors.ContractorSnapshots.Json(row);

    private static string? Digits(string? value) => value is null ? null : new string(value.Where(char.IsAsciiDigit).ToArray()) is { Length: > 0 } d ? d : null;
    private static string? Clip(string? value, int length) => string.IsNullOrWhiteSpace(value) ? null : value.Trim()[..Math.Min(value.Trim().Length, length)];

    private static string[] Unclear(JpkVatRow row) => row.Register != VatRegisterKind.Sale ? []
        : [.. JpkVatMapping.SaleSummary(row).Where(x => x.RateCode is null).Select(x => JpkVatMapping.RateUnclear(x.Net, x.Vat))];

    // Plan zapisu jest ponownie sprawdzany po uzyskaniu blokad DocumentCreate i VatRegister.
    public static async Task<string?> ReplacementConflict(CompanyDbContext db, IEnumerable<int> targets, bool fromKsef, CancellationToken ct)
    {
        var ids = targets.ToList();
        if (ids.Count == 0) return null;
        if (ids.Distinct().Count() != ids.Count)
            return "Konflikt importu — kilka faktur wskazuje ten sam dokument.";
        if (!fromKsef && (await Documents.KsefSubmissions.Locked(db, ids, ct)).Order().FirstOrDefault() is > 0 and var sending)
            return $"Konflikt importu — dokument {sending} jest właśnie wysyłany do KSeF.";
        var registered = await db.VatRegisterEntries.Where(x => ids.Contains(x.DocumentId)).OrderBy(x => x.DocumentId)
            .Select(x => new { x.DocumentId, x.Period }).FirstOrDefaultAsync(ct);
        if (registered is not null)
            return $"Konflikt importu — dokument {registered.DocumentId} jest w ewidencji VAT za {registered.Period}. Sprawdź dokument i wpis przed zastąpieniem treści.";
        if (await db.KpirEntries.Where(x => ids.Contains(x.DocumentId)).OrderBy(x => x.DocumentId).Select(x => new { x.DocumentId, x.Period }).FirstOrDefaultAsync(ct) is { } booked)
            return $"Konflikt importu — dokument {booked.DocumentId} jest w księdze za {ClosedPeriodAreas.Month(booked.Period)}. Sprawdź dokument i wpis przed zastąpieniem treści.";
        if (await db.RevenueEntries.Where(x => x.DocumentId != null && ids.Contains(x.DocumentId.Value)).OrderBy(x => x.DocumentId).Select(x => new { x.DocumentId, x.Period }).FirstOrDefaultAsync(ct) is { } recorded)
            return $"Konflikt importu — dokument {recorded.DocumentId} jest w ewidencji przychodów za {ClosedPeriodAreas.Month(recorded.Period)}. Sprawdź dokument i wpis przed zastąpieniem treści.";
        var history = (await db.DocumentChanges.AsNoTracking().Where(x => x.RecordType == "Document" && ids.Contains(x.RecordId))
            .Select(x => new { x.RecordId, x.CorrelationId }).ToListAsync(ct)).ToLookup(x => x.RecordId, x => x.CorrelationId);
        foreach (var id in ids)
        {
            if (!history[id].Any() || history[id].Any(x => !KsefDocumentImporter.IsImport(x)))
                return $"Konflikt importu — dokument {id} zawiera dane ręczne lub nie można potwierdzić ich źródła.";
            // Samo powiązanie ze skrzynką (ADR-055 §11) nie oznacza, że treść jest z KSeF — świadczy o tym historia dokumentu.
            if (!fromKsef && history[id].Any(x => x.StartsWith("ksef-", StringComparison.Ordinal)))
                return $"Konflikt importu — dokument {id} pochodzi z KSeF.";
        }
        return null;
    }
}
