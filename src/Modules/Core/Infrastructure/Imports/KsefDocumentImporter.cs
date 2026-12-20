using System.Text.Json;
using System.Xml;
using Microsoft.EntityFrameworkCore;
using Vatowiec.Core.Application;
using Vatowiec.Core.Domain;
using Vatowiec.Core.Infrastructure.Contractors;
using Vatowiec.Core.Infrastructure.Documents;
using Vatowiec.Core.Infrastructure.Persistence;
using Vatowiec.SharedContracts;
using static Vatowiec.Core.Infrastructure.Imports.VatRegisterImporter;

namespace Vatowiec.Core.Infrastructure.Imports;

// ADR-055 decyzja 7: faktura ze skrzynki KSeF → dokument Vatowca. Dokument już jest (np. z FakturaXL albo JPK) —
// treść z KSeF go zastępuje, chyba że był poprawiany ręcznie w Vatowcu po ostatnim zapisie z importu.
public sealed class KsefDocumentImporter(CompanyDbContext db, IBankAccountValidator accounts)
{
    public const string FormCode = "KSEF";
    public static readonly string[] ImportPrefixes = ["ksef-", "fakturaxl-", "vat-import-", "jpk-", "legacy-"];
    private static readonly JsonSerializerOptions Json = new(JsonSerializerDefaults.Web);

    public sealed class Item(KsefInvoice row, KsefFaInvoice? fa, PlannedContractor? contractor, FxlParty? party)
    {
        public KsefInvoice Row { get; } = row;
        public KsefFaInvoice? Fa { get; } = fa;
        public PlannedContractor? Contractor { get; } = contractor;
        public FxlParty? Party { get; } = party;
        public bool Cost => Row.Role == KsefRoles.Buyer;
        public string Action { get; set; } = "New";
        public int? DocumentId { get; set; }
        public string? Problem { get; set; }
        public bool Writes => Problem is null && Action is "New" or "Replace";
        // Rachunek sprzedawcy z faktury (numer poprawny według wspólnego walidatora) — ADR-066 §8.
        public string? Account { get; set; }
    }

    public sealed class Plan
    {
        public List<Item> Items { get; } = [];
        public List<PlannedContractor> Contractors { get; } = [];
        public List<JpkFaImporter.PlannedAddress> Addresses { get; } = [];
        public List<string> Warnings { get; } = [];
    }

    public async Task<(Plan? Plan, string? Error)> Analyze(IReadOnlyCollection<int> ids, CancellationToken ct)
    {
        var plan = new Plan();
        if (await MissingKinds(db, ["FS", "FZ"], ct) is { } missing) return (null, missing);
        var rows = await db.KsefInvoices.AsNoTracking().Where(x => ids.Contains(x.Id)).OrderBy(x => x.Role).ThenBy(x => x.IssueDate).ThenBy(x => x.Id).ToListAsync(ct);
        if (rows.Count == 0) return (null, "Nie wybrano faktur ze skrzynki KSeF.");
        var index = await ContractorIndex.Load(db, ct);
        foreach (var row in rows)
        {
            KsefFaInvoice? fa = null; string? problem = null;
            try { fa = row.Content is { } content ? KsefFa.Parse(content) : null; }
            catch (XmlException) { problem = "Nieczytelny plik faktury."; }
            if (fa is null && problem is null) problem = "Brak pliku faktury.";
            if (problem is null && row.FormCode is { } form && !form.StartsWith("FA", StringComparison.Ordinal))
                problem = $"Wzór {form} — dodawanie do dokumentów obsługuje faktury FA.";
            var party = fa is null ? null : row.Role == KsefRoles.Buyer ? fa.Seller : fa.Buyer;
            var contractor = party is null ? null : index.For(FakturaXlMapping.Contractor(party), party.Name, row.IssueDate);
            plan.Items.Add(new Item(row, fa, contractor, party) { Problem = problem, Action = problem is null ? "New" : "Skip" });
        }
        if (index.Planned.Any(x => x.Ambiguous)) return (null, "Konflikt importu — kilku kontrahentów ma ten sam identyfikator.");
        foreach (var item in plan.Items.Where(x => x.Problem is null && x.Fa!.BankAccount is not null && (!x.Cost || x.Contractor is not null)))
        {
            var check = accounts.Validate(item.Fa!.BankAccount!);
            if (check.RequiresWarning)
                plan.Warnings.Add($"Faktura {item.Fa.Number}: rachunek „{item.Fa.BankAccount}” ma niepoprawny numer ({check.Message}) — nie zapisano go w kartotece ani w dokumencie.");
            else item.Account = check.NormalizedNumber;
        }
        plan.Contractors.AddRange(index.Planned);

        // Istniejący dokument: powiązany ze skrzynką, ten sam numer KSeF albo ten sam autor i numer.
        var numbers = plan.Items.Select(x => FakturaXlMapping.Normalize(x.Fa?.Number)).Where(x => x.Length > 0).Distinct().ToList();
        var ksefs = plan.Items.Select(x => x.Row.KsefNumber).Distinct().ToList();
        var linked = plan.Items.Select(x => x.Row.DocumentId).OfType<int>().ToList();
        var candidates = await db.Documents.AsNoTracking()
            .Where(x => linked.Contains(x.Id) || (x.KsefNumber != null && ksefs.Contains(x.KsefNumber)) || (x.NumberNormalized != null && numbers.Contains(x.NumberNormalized)))
            .Select(x => new { x.Id, x.AuthorContractorId, x.NumberNormalized, x.KsefNumber }).ToListAsync(ct);
        var taken = await db.KsefInvoices.AsNoTracking().Where(x => x.DocumentId != null && !ids.Contains(x.Id)).Select(x => x.DocumentId!.Value).ToListAsync(ct);
        foreach (var item in plan.Items.Where(x => x.Problem is null))
        {
            int? author = item.Cost ? item.Contractor?.ExistingId : Contractor.OwnCompanyId;
            var number = FakturaXlMapping.Normalize(item.Fa!.Number);
            var matches = candidates.Where(x => x.Id == item.Row.DocumentId || x.KsefNumber == item.Row.KsefNumber ||
                author is not null && number.Length > 0 && x.AuthorContractorId == author && x.NumberNormalized == number).ToList();
            if (matches.Count == 0) continue;
            var found = matches[0];
            if (matches.Count > 1 || taken.Contains(found.Id) || found.KsefNumber is { } known && known != item.Row.KsefNumber ||
                found.AuthorContractorId is { } existing && existing != author)
                return (null, $"Konflikt importu — sprawdź numer dokumentu, numer KSeF i wystawcę faktury {item.Row.KsefNumber}.");
            item.DocumentId = found.Id; item.Action = "Replace";
            taken.Add(found.Id);
        }
        var documentIds = plan.Items.Select(x => x.DocumentId).OfType<int>().ToList();
        var changes = await db.DocumentChanges.AsNoTracking()
            .Where(x => x.RecordType == "Document" && documentIds.Contains(x.RecordId))
            .Select(x => new { x.RecordId, x.OccurredAtUtc, x.CorrelationId }).ToListAsync(ct);
        foreach (var item in plan.Items.Where(x => x.Action == "Replace"))
        {
            var history = changes.Where(x => x.RecordId == item.DocumentId).ToList();
            var imported = history.Where(x => IsImport(x.CorrelationId)).Select(x => (DateTimeOffset?)x.OccurredAtUtc).Max();
            var manual = history.Where(x => !IsImport(x.CorrelationId)).Select(x => (DateTimeOffset?)x.OccurredAtUtc).Max();
            if (manual is not null && (imported is null || manual >= imported)) item.Action = "Edited";
        }

        var replacements = plan.Items.Where(x => x.Writes).Select(x => x.DocumentId).OfType<int>();
        if (await ReplacementConflict(db, replacements, true, ct) is { } conflict) return (null, conflict);

        var lookups = await Lookups.Load(db, ct);
        foreach (var item in plan.Items.Where(x => x.Writes))
            foreach (var (field, mapping) in Summaries(item.Fa!, lookups))
                if (mapping is null)
                    return (null, $"Faktura {item.Fa!.Number ?? item.Row.KsefNumber}: kwoty {item.Fa.Amounts[field]:N2} ze stopki VAT nie można przypisać do jednej stawki, " +
                        "bo nie wskazują jej pozycje faktury. Nie dodano żadnej z zaznaczonych faktur — odznacz tę fakturę i wpisz ją ręcznie.");

        // Adresy kontrahentów jak w ADR-052/053: tylko bez adresu rejestrowego, z datą „obowiązuje od”.
        var existingIds = plan.Contractors.Where(x => x.ExistingId is not null).Select(x => x.ExistingId!.Value).ToList();
        var withAddress = (await db.ContractorAddresses.AsNoTracking()
            .Where(x => existingIds.Contains(x.ContractorId) && x.AddressTypeId == RegisteredAddressType).Select(x => x.ContractorId).ToListAsync(ct)).ToHashSet();
        foreach (var group in plan.Items.Where(x => x.Writes && x.Contractor is { } c && (c.ExistingId is null || !withAddress.Contains(c.ExistingId.Value)))
                     .GroupBy(x => x.Contractor!))
        {
            var versions = group.Select(x => (Address: new JpkFaAddress(Clip(x.Party!.Street, 200), Clip(x.Party.PostalCode, 20), Clip(x.Party.City, 150)),
                    Date: x.Fa!.SaleDate ?? x.Fa.IssueDate))
                .Where(x => x.Address.Street is not null || x.Address.City is not null)
                .GroupBy(x => JpkFaMapping.AddressKey(x.Address)).Select(x => (x.First().Address, Date: x.Min(y => y.Date)))
                .OrderBy(x => x.Date ?? DateOnly.MinValue).ToList();
            for (var i = 0; i < versions.Count; i++)
                plan.Addresses.Add(new JpkFaImporter.PlannedAddress(group.Key, versions[i].Address, versions[i].Date, i == versions.Count - 1));
        }
        if (plan.Items.Any(x => x.Writes && x.Contractor is null))
            plan.Warnings.Add($"Faktury bez numeru podatkowego kontrahenta ({plan.Items.Count(x => x.Writes && x.Contractor is null)}): bez kontrahenta, nazwa w uwagach.");
        return (plan, null);
    }

    public static bool IsImport(string? correlation) =>
        correlation is not null && ImportPrefixes.Any(p => correlation.StartsWith(p, StringComparison.Ordinal));

    public static KsefDocumentsPreview Preview(Plan plan) => new(
        [.. plan.Items.Select(Row)], plan.Contractors.Count(x => x.ExistingId is null), plan.Addresses.Count, [.. plan.Warnings]);

    public static KsefDocumentPreviewRow Row(Item x) => new(x.Row.Id, x.Row.KsefNumber, x.Fa?.Number ?? x.Row.InvoiceNumber, x.Row.Role,
        x.Party?.Name ?? (x.Cost ? x.Row.SellerName : x.Row.BuyerName), x.Problem is null ? x.Action : "Skip", x.DocumentId, x.Problem);

    public async Task<(int Created, int Replaced)> Execute(Plan plan, int importId, Guid actor, Guid issuer, string actorName,
        string correlation, DateTimeOffset now, CancellationToken ct)
    {
        await CreateContractors(db, plan.Contractors, importId, false, actor, issuer, actorName, correlation, now, ct);
        await db.SaveChangesAsync(ct);
        foreach (var address in plan.Addresses)
        {
            var row = new ContractorAddress(address.Contractor.Id!.Value, RegisteredAddressType)
            {
                Street = address.Address.Street,
                PostalCode = address.Address.PostalCode,
                City = address.Address.City,
                CountryCode = address.Contractor.Key.Country,
                ValidFrom = address.ValidFrom,
                IsDefault = address.IsDefault
            };
            db.ContractorAddresses.Add(row);
            await db.SaveChangesAsync(ct);
            db.ContractorChanges.Add(new ContractorChange(row.ContractorId, actor, issuer, actorName, now, correlation, null,
                ContractorDetailMapping.Snapshot(row), "ContractorAddress", row.Id));
        }
        await db.SaveChangesAsync(ct);

        var lookups = await Lookups.Load(db, ct);
        var corrected = plan.Items.Select(x => x.Fa?.CorrectedKsefNumber).OfType<string>().Distinct().ToList();
        var byKsef = (await db.Documents.AsNoTracking().Where(x => x.KsefNumber != null && corrected.Contains(x.KsefNumber))
            .Select(x => new { x.Id, x.KsefNumber }).ToListAsync(ct)).GroupBy(x => x.KsefNumber!).ToDictionary(x => x.Key, x => x.Min(y => y.Id));
        int created = 0, replaced = 0;
        foreach (var item in plan.Items.Where(x => x.Writes))
        {
            var data = await RelatedPartyMarker.Apply(db, Data(item, lookups, byKsef), ct);
            if (item.Account is { } number && (item.Cost ? item.Contractor?.Id : Contractor.OwnCompanyId) is { } payee)
            {
                var account = await ImportedBankAccounts.Resolve(db, payee, number, null, null, actor, issuer, actorName, correlation, now, ct);
                data = data with { BankAccounts = [new DocumentBankAccountData(account)] };
            }
            if (DocumentValidation.Validate(data) is { Count: > 0 } errors)
            {
                item.Problem = string.Join("; ", errors.SelectMany(x => x.Value).Take(3));
                continue;
            }
            Document document;
            string? before = null;
            if (item.Action == "New")
            {
                document = new Document();
                db.Documents.Add(document);
            }
            else
            {
                before = JsonSerializer.Serialize((await DocumentStore.Load(db, Guid.Empty, item.DocumentId!.Value, ct))!.Data, Json);
                document = await db.Documents.SingleAsync(x => x.Id == item.DocumentId, ct);
                db.Entry(document).Property(x => x.UpdatedAtUtc).IsModified = true;
            }
            var h = data.Header;
            document.DocumentKindId = h.DocumentKindId; document.KsefNumber = h.KsefNumber; document.CurrencyCode = h.CurrencyCode;
            document.AuthorContractorId = h.AuthorContractorId; document.IssueDate = h.IssueDate; document.IssuePlace = h.IssuePlace;
            document.Number = h.Number; document.SaleDate = h.SaleDate; document.PeriodFrom = h.PeriodFrom; document.PeriodTo = h.PeriodTo;
            document.TotalAmount = h.TotalAmount; document.KsefAssignedAt = h.KsefAssignedAt; document.ReceivedDate = h.ReceivedDate; document.Notes = h.Notes;
            await db.SaveChangesAsync(ct);
            if (item.Action != "New") await DocumentStore.DeleteChildren(db, document.Id, ct);
            await DocumentStore.AddChildren(db, document.Id, data, ct);
            var after = JsonSerializer.Serialize((await DocumentStore.Load(db, Guid.Empty, document.Id, ct))!.Data, Json);
            if (before != after) db.DocumentChanges.Add(new DocumentChange("Document", document.Id, actor, issuer, actorName, now, correlation, before, after));
            // Powiązanie skrzynki z dokumentem (wyzwalacz pozwala zmieniać tylko to i dane listy).
            await db.KsefInvoices.Where(x => x.DocumentId == document.Id && x.Id != item.Row.Id)
                .ExecuteUpdateAsync(u => u.SetProperty(x => x.DocumentId, (int?)null), ct);
            await db.SaveChangesAsync(ct);
            await db.KsefInvoices.Where(x => x.Id == item.Row.Id).ExecuteUpdateAsync(u => u.SetProperty(x => x.DocumentId, (int?)document.Id), ct);
            item.DocumentId = document.Id;
            if (item.Action == "New") created++; else replaced++;
        }
        return (created, replaced);
    }

    private sealed record Mapping(int CategoryId, int? RateId, string? NetField, string? VatField, string? VatPlnField, string? LineRate, string? Annotation);

    private sealed record Lookups(Dictionary<string, int> Kinds, Dictionary<string, int> Gtu, Dictionary<string, int> Relations,
        Dictionary<string, int> Descriptions, Dictionary<string, string> Methods, HashSet<string> Currencies, List<Mapping> Mappings)
    {
        public static async Task<Lookups> Load(CompanyDbContext db, CancellationToken ct) => new(
            await db.DocumentKinds.AsNoTracking().ToDictionaryAsync(x => x.Symbol, x => x.Id, ct),
            await db.GtuCodes.AsNoTracking().ToDictionaryAsync(x => x.Code, x => x.Id, ct),
            await db.DocumentRelationKinds.AsNoTracking().ToDictionaryAsync(x => x.Code, x => x.Id, ct),
            await db.DocumentDescriptionKinds.AsNoTracking().ToDictionaryAsync(x => x.Code, x => x.Id, ct),
            (await db.PaymentMethods.AsNoTracking().Where(x => x.FaPaymentForm != null).Select(x => new { x.Code, x.FaPaymentForm }).ToListAsync(ct))
                .GroupBy(x => x.FaPaymentForm!.Value.ToString(System.Globalization.CultureInfo.InvariantCulture)).ToDictionary(x => x.Key, x => x.First().Code),
            (await db.Currencies.AsNoTracking().Select(x => x.Code).ToListAsync(ct)).ToHashSet(StringComparer.Ordinal),
            (await db.VatFaMappings.AsNoTracking().OrderBy(x => x.Id).ToListAsync(ct))
                .Select(x => new Mapping(x.VatCategoryId, x.VatRateId, x.NetField, x.VatField, x.VatPlnField, x.LineRateCode, x.AnnotationField)).ToList());
    }

    private static IEnumerable<(string Field, Mapping? Mapping)> Summaries(KsefFaInvoice fa, Lookups lookups)
    {
        var rates = fa.Lines.Select(x => x.Rate).OfType<string>().ToHashSet(StringComparer.Ordinal);
        bool Zero(string? field) => field is null || fa.Amounts.GetValueOrDefault(field) == 0m;
        foreach (var group in lookups.Mappings.Where(x => x.NetField is not null && fa.Amounts.ContainsKey(x.NetField)).GroupBy(x => x.NetField!))
        {
            var byRate = group.Where(x => x.LineRate is not null && rates.Contains(x.LineRate)).ToList();
            var matches = byRate.Count == 0 ? group.ToList() : byRate;
            var byAnnotation = matches.Where(x => x.Annotation is not null && fa.Annotations.Contains(x.Annotation)).ToList();
            if (byAnnotation.Count > 0) matches = byAnnotation;
            // Wystawca wpisał same zera w polu kilku stawek (np. „8% lub 7%”), a żadna pozycja go nie dotyczy: nie ma kwoty
            // do przypisania i nie wybieramy stawki za wystawcę — wiersz stopki nie powstaje, zera zostają w oryginale XML.
            if (matches.Count > 1 && byRate.Count == 0 && byAnnotation.Count == 0 && group.All(x => Zero(x.NetField) && Zero(x.VatField) && Zero(x.VatPlnField))) continue;
            yield return (group.Key, matches.Count == 1 ? matches[0] : null);
        }
    }

    // Dokument Vatowca z faktury FA(3) (ADR-055 pkt 4): stawki i stopka według słownika przypisań pól FA(3).
    private static DocumentData Data(Item item, Lookups l, Dictionary<string, int> byKsef)
    {
        var fa = item.Fa!;
        var cost = item.Cost;
        var currency = fa.Currency is { } c && l.Currencies.Contains(c) ? c : null;
        Mapping? ForLine(string? rate) => rate is null ? null : l.Mappings.FirstOrDefault(x => x.LineRate == rate);
        var notes = item.Contractor is null && item.Party?.Name is { } name
            ? $"Kontrahent: {name}, {item.Party.Street}, {item.Party.PostalCode} {item.Party.City}" : null;
        var kind = l.Kinds.TryGetValue(KsefFa.KindSymbol(fa.Kind, cost), out var k) ? k : l.Kinds[cost ? "FZ" : "FS"];
        var received = cost && item.Row.AcquisitionAtUtc is { } acquired ? PolishTime.Date(acquired) : (DateOnly?)null;
        var header = new DocumentHeaderData(kind, item.Row.KsefNumber, currency, cost ? item.Contractor?.Id : Contractor.OwnCompanyId, fa.IssueDate,
            Clip(fa.IssuePlace, 256), Clip(fa.Number, 256), fa.SaleDate, fa.PeriodFrom, fa.PeriodTo, fa.Total, item.Row.AcquisitionAtUtc, received, Clip(notes, 2000));
        var lines = fa.Lines.Select(x => new DocumentLineData(x.Index, Name: Clip(x.Name, 512), Unit: Clip(x.Unit, 256), Quantity: x.Quantity,
            UnitPriceNet: x.UnitNet, UnitPriceGross: x.UnitGross, VatCategoryId: ForLine(x.Rate)?.CategoryId, VatRateId: ForLine(x.Rate)?.RateId,
            NetAmount: x.Net, VatAmount: x.Vat ?? (x.Gross is { } g && x.Net is { } n ? g - n : null), GrossAmount: x.Gross,
            LineUid: Clip(x.Uid, 50), LineSaleDate: x.Date, ProductIndex: Clip(x.Code, 50), Gtin: Clip(x.Gtin, 20), Pkwiu: Clip(x.Pkwiu, 50),
            Cn: Clip(x.Cn, 50), Pkob: Clip(x.Pkob, 50), Discount: x.Discount, OssVatRate: x.OssRate, Annex15: x.Annex15, ExciseAmount: x.Excise,
            GtuCodeId: x.Gtu is { } gtu && l.Gtu.TryGetValue(gtu, out var gtuId) ? gtuId : null, IsBeforeCorrection: x.BeforeCorrection)).ToArray();
        // Stopka: pole P_13_x jest w fakturze — przypisanie z tym polem; kilka przypisań (np. 23% i 22%) — według stawek pozycji albo adnotacji.
        var summaries = Summaries(fa, l).Select(x => x.Mapping ?? throw new InvalidOperationException("Niejednoznaczna stopka VAT."))
            .Select(m => new DocumentVatSummaryData(m.CategoryId, m.RateId, fa.Amounts[m.NetField!],
                m.VatField is { } vf && fa.Amounts.TryGetValue(vf, out var vat) ? vat : null,
                m.VatPlnField is { } pf && fa.Amounts.TryGetValue(pf, out var pln) ? pln : null)).ToArray();
        var parties = new List<DocumentPartyData>();
        if (cost) { if (item.Contractor?.Id is { } s) parties.Add(new(SellerRole, s)); parties.Add(new(BuyerRole, Contractor.OwnCompanyId)); }
        else { parties.Add(new(SellerRole, Contractor.OwnCompanyId)); if (item.Contractor?.Id is { } b) parties.Add(new(BuyerRole, b)); }
        var relations = new List<DocumentRelationData>();
        if ((fa.CorrectedNumber ?? fa.CorrectedKsefNumber) is not null && l.Relations.TryGetValue("COR", out var cor))
            relations.Add(new(cor, fa.CorrectedKsefNumber is { } ck && byKsef.TryGetValue(ck, out var related) ? related : null, Clip(fa.CorrectedNumber, 256),
                fa.CorrectedIssueDate, Clip(fa.CorrectedKsefNumber, 36), Clip(fa.CorrectionReason, 256)));
        var descriptions = new List<DocumentDescriptionData>();
        if (l.Descriptions.TryGetValue("DESC", out var desc))
            descriptions.AddRange(fa.Descriptions.Select(x => new DocumentDescriptionData(desc, Key: Clip(x.Key, 256), Value: Clip(x.Value, 256))));
        if (fa.Footer is { } footer && l.Descriptions.TryGetValue("FOOTER", out var foot)) descriptions.Add(new(foot, Value: Clip(footer, 3500)));
        foreach (var (annotation, code) in new[] { ("P_16", "CASH"), ("P_17", "SELFBILL"), ("P_18A", "SPLITPAY"), ("P_23", "TRIANGULAR") })
            if (fa.Annotations.Contains(annotation) && l.Descriptions.TryGetValue(code, out var id)) descriptions.Add(new(id, Value: "1"));
        var method = fa.PaymentForm is { } f && l.Methods.TryGetValue(f, out var m2) ? m2 : null;
        var payments = new List<DocumentPaymentData>();
        if (fa.DueDate is not null) payments.Add(new(DocumentPaymentKind.Due, fa.DueDate, fa.Total, method));
        if (fa.Paid) payments.Add(new(DocumentPaymentKind.Paid, fa.PaidDate, fa.Total, method));
        return new DocumentData(header, lines, summaries, [.. parties], [.. relations], [.. descriptions], [], [.. payments], [], []);
    }

    private static string? Clip(string? value, int length) => string.IsNullOrWhiteSpace(value) ? null : value.Trim()[..Math.Min(value.Trim().Length, length)];
}
