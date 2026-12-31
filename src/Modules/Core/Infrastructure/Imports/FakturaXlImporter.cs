using System.Security.Cryptography;
using System.Text;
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

// ADR-053: zapis dokumentów pobranych z FakturaXL. Dokument nowy — pełny zapis; jest w kartotece bez
// pozycji — uzupełnienie; pobrany wcześniej i zmieniony w FakturaXL — nadpisanie. Dokument poprawiony w VATowcu, ujęty
// w ewidencji albo z innego źródła zastępuje się tylko po zgodzie (ADR-092 §11.30). Wierszy rejestru VAT nie zmieniamy.
public sealed class FakturaXlImporter(CompanyDbContext db, IBankAccountValidator accounts)
{
    public const string FormCode = "FAKTURAXL";
    private static readonly JsonSerializerOptions Json = new(JsonSerializerDefaults.Web);

    public sealed record Staged(long ExternalId, bool IsCost, string Xml, string Hash);

    public sealed class Item(Staged staged, FxlDocument doc, PlannedContractor? contractor)
    {
        public Staged Staged { get; } = staged;
        public FxlDocument Doc { get; } = doc;
        public PlannedContractor? Contractor { get; } = contractor;
        public string Action { get; set; } = "New";
        public int? DocumentId { get; set; }
        public FakturaXlDocumentLink? Link { get; set; }
        // Problem — dokument pominięty (zapis zmieniłby albo zdublował dane firmy); reszta pobrania zapisuje się dalej.
        public string? Problem { get; set; }
        // Dokument już jest i jego treść zastępuje się dopiero po zgodzie; po niej Action zmienia się na „Update”.
        public ImportQuestion? Question { get; set; }
        // Opis do pola „Wymaga uwagi” nowego dokumentu.
        public string? Attention { get; set; }
        // Rachunek sprzedawcy z faktury (numer poprawny według wspólnego walidatora) — do kartoteki i dokumentu.
        public FxlParty? AccountParty { get; set; }
        public string? Account { get; set; }
        public bool Writes => Action is "New" or "Fill" or "Update" or "Account";
        public bool Saves => Writes && Problem is null;
        // Zastąpienie treści dokumentu (samo dopisanie rachunku treści nie zmienia).
        public bool Replaces => Saves && Action != "Account";
    }

    public sealed class Plan
    {
        public List<Item> Items { get; } = [];
        public List<PlannedContractor> Contractors { get; } = [];
        public List<JpkFaImporter.PlannedAddress> Addresses { get; } = [];
        public List<string> Warnings { get; } = [];
    }

    public static string Hash(string xml) => Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(xml)));

    public async Task<(Plan? Plan, string? Error)> Analyze(IReadOnlyList<Staged> staged, CancellationToken ct, IReadOnlyCollection<string>? agreements = null)
    {
        var plan = new Plan();
        var companyNip = await CompanyNip(ct);
        if (companyNip is null) plan.Warnings.Add("Firma nie ma wpisanego NIP — kontrahent to zawsze sekcja „nabywca” z FakturaXL.");
        if (await MissingKinds(db, ["FS", "FZ", "FKS", "FKZ"], ct) is { } missing) return (null, missing);
        var index = await ContractorIndex.Load(db, ct);
        foreach (var s in staged)
        {
            FxlDocument doc;
            try { doc = FakturaXlXml.Document(FakturaXlXml.Load(s.Xml), s.ExternalId) with { IsCost = s.IsCost }; }
            catch (System.Xml.XmlException) { plan.Warnings.Add($"Dokument FakturaXL nr {s.ExternalId}: nieczytelna treść — pominięty."); continue; }
            var party = FakturaXlMapping.Counterparty(doc, companyNip);
            var contractor = index.For(FakturaXlMapping.Contractor(party), party.Name, doc.IssueDate);
            plan.Items.Add(new Item(s, doc, contractor));
            if (doc.Remark is { } remark) plan.Warnings.Add($"Faktura {doc.Number} (FakturaXL nr {s.ExternalId}): {remark}");
        }
        // Polecenie właściciela 2026-12-13: problem jednego dokumentu nie zatrzymuje pobrania — zostaje przy dokumencie.
        foreach (var item in plan.Items.Where(x => x.Contractor?.Ambiguous == true))
            item.Problem = "Kilku kontrahentów w kartotece ma ten sam numer podatkowy — wskaż właściwego (usuń zdublowanie) i pobierz miesiąc ponownie.";
        // Decyzja właściciela 2026-12-13 (ADR-066 §7): rachunek sprzedawcy z faktury trafia do kartoteki (gdy go tam nie ma)
        // i do dokumentu. Numer sprawdza wspólny walidator; niepoprawnego nie zapisujemy — uwaga przy pobraniu.
        foreach (var item in plan.Items)
        {
            var payee = FakturaXlMapping.PaymentParty(item.Doc, companyNip);
            if (payee.BankAccount is not { } text || item.Doc.IsCost && item.Contractor is null) continue;
            var check = accounts.Validate(text);
            if (check.RequiresWarning)
                plan.Warnings.Add($"Faktura {item.Doc.Number}: rachunek „{text}” ma niepoprawny numer ({check.Message}) — nie zapisano go w kartotece ani w dokumencie.");
            else (item.AccountParty, item.Account) = (payee, check.NormalizedNumber);
        }

        // Powiązania z wcześniejszych pobrań i ręczne zmiany w Vatowcu od ostatniego zapisu z FakturaXL.
        var ids = plan.Items.Select(x => x.Staged.ExternalId).ToList();
        var links = await db.FakturaXlDocumentLinks.Where(x => ids.Contains(x.ExternalId)).ToDictionaryAsync(x => x.ExternalId, ct);
        var linkedDocs = links.Values.Select(x => x.DocumentId).ToList();
        var edits = (await db.DocumentChanges.AsNoTracking()
                .Where(x => x.RecordType == "Document" && linkedDocs.Contains(x.RecordId) && !x.CorrelationId.StartsWith("fakturaxl"))
                .Select(x => new { x.RecordId, x.OccurredAtUtc }).ToListAsync(ct))
            .GroupBy(x => x.RecordId).ToDictionary(x => x.Key, x => x.Max(y => y.OccurredAtUtc));
        // Korekty zapisane przed odczytem pozycji „było/powinno być” (2026-12-13) nie mają pozycji — ta sama treść z FakturaXL
        // je uzupełnia, zamiast uznać za „bez zmian”.
        var emptyDocs = (await db.Documents.AsNoTracking().Where(x => linkedDocs.Contains(x.Id) && !db.DocumentLines.Any(l => l.DocumentId == x.Id))
            .Select(x => x.Id).ToListAsync(ct)).ToHashSet();
        // Dokumenty zapisane przed odczytem rachunku (2026-12-13) — ta sama treść dopisuje sam rachunek, bez zastępowania treści.
        var withAccount = (await db.DocumentBankAccounts.AsNoTracking().Where(x => linkedDocs.Contains(x.DocumentId)).Select(x => x.DocumentId)
            .Distinct().ToListAsync(ct)).ToHashSet();
        var numbers = plan.Items.Select(x => FakturaXlMapping.Normalize(x.Doc.Number)).Where(x => x.Length > 0).Distinct().ToList();
        var ksefs = plan.Items.Select(x => x.Doc.KsefNumber).OfType<string>().Distinct().ToList();
        var candidates = await db.Documents.AsNoTracking()
            .Where(x => (x.NumberNormalized != null && numbers.Contains(x.NumberNormalized)) || (x.KsefNumber != null && ksefs.Contains(x.KsefNumber)))
            .Select(x => new
            {
                x.Id,
                x.AuthorContractorId,
                Seller = db.DocumentParties.Where(p => p.DocumentId == x.Id && p.PartyRoleId == SellerRole).Select(p => (int?)p.ContractorId).FirstOrDefault(),
                Direction = db.DocumentKinds.Where(k => k.Id == x.DocumentKindId).Select(k => k.Direction).FirstOrDefault(),
                x.NumberNormalized,
                x.KsefNumber,
                x.IssueDate,
                x.TotalAmount,
                x.CurrencyCode,
                // Suma pustego zbioru to w EF 0, a dokument bez stopki nie ma kwoty do porównania.
                Footer = db.DocumentVatSummaries.Any(s => s.DocumentId == x.Id) ? db.DocumentVatSummaries.Where(s => s.DocumentId == x.Id).Sum(s => (s.NetAmount ?? 0) + (s.VatAmount ?? 0)) : (decimal?)null,
                Lines = db.DocumentLines.Any(l => l.DocumentId == x.Id)
            })
            .ToListAsync(ct);
        var linkedIds = await db.FakturaXlDocumentLinks.Select(x => x.DocumentId).ToListAsync(ct);
        var linkedNumbers = await db.Documents.AsNoTracking().Where(x => linkedDocs.Contains(x.Id) && x.KsefNumber != null).ToDictionaryAsync(x => x.Id, x => x.KsefNumber!, ct);
        foreach (var item in plan.Items.Where(x => x.Problem is null))
        {
            if (links.TryGetValue(item.Staged.ExternalId, out var link))
            {
                item.Link = link; item.DocumentId = link.DocumentId;
                var changed = edits.TryGetValue(link.DocumentId, out var edited) && edited > link.UpdatedAtUtc;
                item.Action = changed ? "Edited" : link.ContentHash == item.Staged.Hash && !(item.Doc.Lines.Count > 0 && emptyDocs.Contains(link.DocumentId)) ? "Same" : "Update";
                if (item.Action != "Same" && item.Doc.KsefNumber is { } newer && linkedNumbers.TryGetValue(link.DocumentId, out var older) && newer != older)
                { item.Problem = $"Dokument ma w Vatowcu numer KSeF {older}, a w FakturaXL {newer} — nie zmieniono go, sprawdź, który jest właściwy."; continue; }
                if (link.ContentHash == item.Staged.Hash && item.Action != "Update" && item.Account is not null && !withAccount.Contains(link.DocumentId)) item.Action = "Account";
                continue;
            }
            int? author = item.Doc.IsCost ? item.Contractor?.ExistingId : Contractor.OwnCompanyId;
            var number = FakturaXlMapping.Normalize(item.Doc.Number);
            var matches = candidates.Where(x => item.Doc.KsefNumber is { } k && x.KsefNumber == k ||
                author is not null && number.Length > 0 && x.AuthorContractorId == author && x.NumberNormalized == number).ToList();
            string? Difference(DateOnly? date, decimal? total, decimal? footer, string? currency) =>
                SameInvoice.Difference(date, total, footer, currency, item.Doc.IssueDate, item.Doc.Gross, item.Doc.Currency, FakturaXlMapping.IsCorrection(item.Doc));
            // Ten sam wystawca i numer, ale inna data albo kwota — to inna faktura (decyzja właściciela 2026-12-24); ten sam numer KSeF rozstrzyga zawsze.
            var others = matches.Where(x => item.Doc.KsefNumber is null || x.KsefNumber != item.Doc.KsefNumber)
                .Select(x => (Row: x, Text: Difference(x.IssueDate, x.TotalAmount, x.Footer, x.CurrencyCode)))
                .Where(x => x.Text is not null).ToList();
            matches = [.. matches.Except(others.Select(x => x.Row))];
            // Dokument bez wystawcy, ale z tym samym sprzedawcą, numerem, datą i kwotą: wystawcę wpisuje użytkownik, a drugi dokument nie powstaje.
            foreach (var x in candidates.Where(x => number.Length > 0 && x.NumberNormalized == number && !(x.KsefNumber is { } a && item.Doc.KsefNumber is { } b && a != b) &&
                         matches.All(m => m.Id != x.Id) && SameInvoice.Unsigned(x.AuthorContractorId, x.Seller, x.Direction, author)))
                if (Difference(x.IssueDate, x.TotalAmount, x.Footer, x.CurrencyCode) is { } text) others.Add((x, text));
                else if (matches.Count == 0)
                    item.Problem = "Ta faktura jest już w Vatowcu, ale bez wystawcy — wpisz go w dokumencie (Wszystkie pola → Szczegóły) i pobierz fakturę ponownie.";
            if (item.Problem is not null) continue;
            if (matches.Count == 0 && others.Count > 0) item.Attention = SameInvoice.Attention([.. others.Select(x => x.Text!)]);
            if (matches.Count > 1) { item.Problem = "W Vatowcu jest kilka dokumentów pasujących do tej faktury — sprawdź je."; continue; }
            var found = matches.SingleOrDefault();
            if (found is not null && (linkedIds.Contains(found.Id) || found.KsefNumber is { } known && item.Doc.KsefNumber is { } incoming && known != incoming ||
                found.AuthorContractorId is { } existing && existing != author))
            {
                item.Problem = "W Vatowcu jest już dokument o tym numerze, ale z innym powiązaniem z FakturaXL, numerem KSeF albo wystawcą — sprawdź go.";
                continue;
            }
            if (found is not null) { item.DocumentId = found.Id; item.Action = found.Lines ? "Present" : "Fill"; }
        }

        foreach (var same in plan.Items.Where(x => x.Problem is null && x.DocumentId is not null).GroupBy(x => x.DocumentId!.Value).Where(x => x.Count() > 1))
            foreach (var item in same) item.Problem = $"Kilka faktur z FakturaXL ({string.Join(", ", same.Select(x => x.Doc.Number))}) wskazuje ten sam dokument w Vatowcu — sprawdź je.";
        // Zastąpienie treści istniejącego dokumentu — sprawdzane osobno dla każdego (ADR-092 §11.30).
        var targets = await ImportTargets.Load(db, [.. plan.Items.Where(x => x.Problem is null).Select(x => x.DocumentId).OfType<int>()], false, ct);
        foreach (var item in plan.Items.Where(x => x.Problem is null && x.Action != "Same" && x.DocumentId is not null))
        {
            var target = targets[item.DocumentId!.Value];
            var edited = item.Link is { } link && edits.TryGetValue(link.DocumentId, out var at) && at > link.UpdatedAtUtc;
            if (item.Action == "Account" && !edited) continue;
            if (target.IsSent)
            {
                if (item.Action != "Account") item.Problem = ImportTargets.Sent;
                continue;
            }
            if (item.Action is "Fill" or "Update" && target.Reasons.Length == 0) continue;
            item.Question = target.Ask();
            if (agreements?.Contains(item.Question.Agreement) == true) item.Action = "Update";
            else if (item.Action != "Account") item.Action = target.Manual ? "Edited" : "Present";
        }
        // Kontrahenci do założenia — tylko dla dokumentów bez problemu (pominięty dokument nie zakłada nikogo).
        plan.Contractors.AddRange(index.Planned.Where(c => !c.Ambiguous && plan.Items.Any(x => x.Problem is null && x.Contractor == c)));

        // Adresy kontrahentów jak w ADR-052: tylko bez adresu rejestrowego, wersje z datą „obowiązuje od”.
        var existingIds = plan.Contractors.Where(x => x.ExistingId is not null).Select(x => x.ExistingId!.Value).ToList();
        var withAddress = (await db.ContractorAddresses.AsNoTracking()
            .Where(x => existingIds.Contains(x.ContractorId) && x.AddressTypeId == RegisteredAddressType).Select(x => x.ContractorId).ToListAsync(ct)).ToHashSet();
        foreach (var group in plan.Items.Where(x => x.Replaces && x.Contractor is { } c && (c.ExistingId is null || !withAddress.Contains(c.ExistingId.Value)))
                     .GroupBy(x => x.Contractor!))
        {
            var versions = group.Select(x => (Party: Party(x.Doc, companyNip), Date: x.Doc.SaleDate ?? x.Doc.IssueDate))
                .Select(x => (Address: new JpkFaAddress(Clip(x.Party.Street, 200), Clip(x.Party.PostalCode, 20), Clip(x.Party.City, 150)), x.Date))
                .Where(x => x.Address.Street is not null || x.Address.City is not null)
                .GroupBy(x => JpkFaMapping.AddressKey(x.Address)).Select(x => (x.First().Address, Date: x.Min(y => y.Date)))
                .OrderBy(x => x.Date ?? DateOnly.MinValue).ToList();
            for (var i = 0; i < versions.Count; i++)
                plan.Addresses.Add(new JpkFaImporter.PlannedAddress(group.Key, versions[i].Address, versions[i].Date, i == versions.Count - 1));
        }
        if (plan.Items.Any(x => x.Replaces && x.Contractor is null))
            plan.Warnings.Add($"Dokumenty bez numeru podatkowego kontrahenta ({plan.Items.Count(x => x.Replaces && x.Contractor is null)}): bez kontrahenta, nazwa w uwagach.");
        var methods = await PaymentMethods.Load(db, ct);
        if (plan.Items.Where(x => x.Replaces).Select(x => methods.Named(x.Doc.PaymentForm).Text).OfType<string>().Distinct(StringComparer.OrdinalIgnoreCase).Order().ToArray() is { Length: > 0 } unknown)
            plan.Warnings.Add($"Form płatności „{string.Join("”, „", unknown)}” nie ma w słowniku sposobów płatności — zapiszą się w uwagach dokumentów. Aby trafiły do formy płatności, dodaj je do słownika przed zapisem.");
        return (plan, null);
    }

    private static FxlParty Party(FxlDocument doc, string? companyNip) => FakturaXlMapping.Counterparty(doc, companyNip);

    public static FakturaXlPreview Preview(Guid fetchId, int period, Plan plan, string? companyNip) => new(fetchId, period,
        plan.Items.Count(x => !x.Doc.IsCost), plan.Items.Count(x => x.Doc.IsCost),
        [.. plan.Items.OrderBy(x => x.Doc.IsCost).ThenBy(x => x.Doc.IsCost ? x.Doc.ReceivedDate ?? x.Doc.IssueDate : x.Doc.IssueDate).ThenBy(x => x.Doc.Number)
            .Select(x => new FakturaXlPreviewRow(x.Staged.ExternalId, x.Doc.Number, x.Doc.IsCost, Party(x.Doc, companyNip).Name ?? "(brak kontrahenta)",
                x.Doc.IsCost ? x.Doc.ReceivedDate ?? x.Doc.IssueDate : x.Doc.IssueDate, x.Doc.Gross, x.Doc.Currency, x.Problem is null ? x.Action : "Skip", x.DocumentId,
                x.Problem ?? (x.Saves ? x.Attention ?? x.Doc.Remark : null)) { Question = x.Question })],
        plan.Contractors.Count(x => x.ExistingId is null), plan.Addresses.Count, [.. plan.Warnings]);

    public async Task<string?> CompanyNip(CancellationToken ct)
    {
        var profile = await db.CompanyProfiles.AsNoTracking().Select(x => x.Nip).SingleOrDefaultAsync(ct);
        var own = await db.Contractors.AsNoTracking().Where(x => x.Id == Contractor.OwnCompanyId).Select(x => x.TaxId).SingleOrDefaultAsync(ct);
        return profile ?? own;
    }

    public async Task<(int Created, int Completed, int Updated)> Execute(Plan plan, IExchangeRateReader tables, int importId, Guid actor, Guid issuer, string actorName,
        string correlation, DateTimeOffset now, CancellationToken ct)
    {
        var companyNip = await CompanyNip(ct);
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
        var byExternal = await db.FakturaXlDocumentLinks.AsNoTracking().ToDictionaryAsync(x => x.ExternalId, x => x.DocumentId, ct);
        int created = 0, completed = 0, updated = 0;
        var rates = new DocumentRates(db, tables);
        foreach (var item in plan.Items.Where(x => x.Saves))
        {
            var accountId = await AccountId(item, actor, issuer, actorName, correlation, now, ct);
            if (item.Action == "Account")
            {
                if (accountId is null) continue;
                var id = item.DocumentId!.Value;
                var previous = JsonSerializer.Serialize((await DocumentStore.Load(db, Guid.Empty, id, ct))!.Data, Json);
                db.DocumentBankAccounts.Add(new DocumentBankAccount { DocumentId = id, ContractorBankAccountId = accountId.Value });
                var header = await db.Documents.SingleAsync(x => x.Id == id, ct);
                db.Entry(header).Property(x => x.UpdatedAtUtc).IsModified = true;
                await db.SaveChangesAsync(ct);
                db.DocumentChanges.Add(new DocumentChange("Document", id, actor, issuer, actorName, now, correlation, previous,
                    JsonSerializer.Serialize((await DocumentStore.Load(db, Guid.Empty, id, ct))!.Data, Json)));
                var linked = await db.FakturaXlDocumentLinks.SingleAsync(x => x.Id == item.Link!.Id, ct);
                linked.ImportId = importId;
                db.Entry(linked).Property(x => x.UpdatedAtUtc).IsModified = true;
                await db.SaveChangesAsync(ct);
                updated++;
                continue;
            }
            var data = await RelatedPartyMarker.Apply(db, Data(item, lookups, byExternal, companyNip), ct);
            if (accountId is { } account) data = data with { BankAccounts = [new DocumentBankAccountData(account)] };
            if (DocumentValidation.Validate(data) is { Count: > 0 } errors)
            {
                item.Problem = string.Join("; ", errors.SelectMany(x => x.Value).Take(3));
                continue;
            }
            data = await rates.Assign(null, data, [], false, ct);
            Document document;
            string? before = null;
            if (item.Action == "New")
            {
                document = new Document { Attention = Clip(item.Attention, DocumentValidation.AttentionLength) };
                db.Documents.Add(document);
            }
            else
            {
                before = JsonSerializer.Serialize((await DocumentStore.Load(db, Guid.Empty, item.DocumentId!.Value, ct))!.Data, Json);
                data = (await KeptAssignments.Load(db, item.DocumentId.Value, ct)).Apply(data);
                document = await db.Documents.SingleAsync(x => x.Id == item.DocumentId, ct);
                db.Entry(document).Property(x => x.UpdatedAtUtc).IsModified = true;
            }
            var h = data.Header;
            // ADR-055 §11: brak numeru KSeF w FakturaXL nie kasuje numeru, który dokument już ma.
            document.DocumentKindId = h.DocumentKindId; document.KsefNumber = h.KsefNumber ?? document.KsefNumber; document.CurrencyCode = h.CurrencyCode;
            document.AuthorContractorId = h.AuthorContractorId; document.IssueDate = h.IssueDate; document.IssuePlace = h.IssuePlace;
            document.Number = h.Number; document.SaleDate = h.SaleDate; document.TotalAmount = h.TotalAmount; document.KsefAssignedAt = h.KsefAssignedAt ?? document.KsefAssignedAt;
            document.ReceivedDate = h.ReceivedDate; document.Notes = h.Notes;
            await db.SaveChangesAsync(ct);
            if (item.Action == "New") await DocumentStore.AddChildren(db, document.Id, data, ct);
            else
            {
                var own = await DocumentStore.Replace(db, document.Id, data, (record, id, was, next) => new(record, id, actor, issuer, actorName, now, correlation, was, next), ct);
                document.Attention = own.Attention(document.Id, document.Attention);
                await db.SaveChangesAsync(ct);
            }
            var after = JsonSerializer.Serialize((await DocumentStore.Load(db, Guid.Empty, document.Id, ct))!.Data, Json);
            if (before != after) db.DocumentChanges.Add(new DocumentChange("Document", document.Id, actor, issuer, actorName, now, correlation, before, after));
            if (item.Link is { } link)
            {
                var tracked = await db.FakturaXlDocumentLinks.SingleAsync(x => x.Id == link.Id, ct);
                tracked.ContentHash = item.Staged.Hash; tracked.ImportId = importId; tracked.IsCost = item.Doc.IsCost;
                db.Entry(tracked).Property(x => x.UpdatedAtUtc).IsModified = true;
            }
            else db.FakturaXlDocumentLinks.Add(new FakturaXlDocumentLink
            {
                DocumentId = document.Id,
                ExternalId = item.Staged.ExternalId,
                IsCost = item.Doc.IsCost,
                ContentHash = item.Staged.Hash,
                ImportId = importId
            });
            await db.SaveChangesAsync(ct);
            byExternal[item.Staged.ExternalId] = document.Id;
            item.DocumentId = document.Id;
            switch (item.Action) { case "New": created++; break; case "Fill": completed++; break; default: updated++; break; }
        }
        await KsefDocumentLinks.LinkByNumber(db, ct);
        await AdvanceLinks.Waiting(db, (record, id, before, after) => new(record, id, actor, issuer, actorName, now, correlation, before, after), ct);
        return (created, completed, updated);
    }

    // Rachunek sprzedawcy: w kosztach kontrahent, w przychodach firma (kontrahent 0).
    private async Task<int?> AccountId(Item item, Guid actor, Guid issuer, string actorName, string correlation, DateTimeOffset now, CancellationToken ct)
    {
        var contractorId = item.Doc.IsCost ? item.Contractor?.Id : Contractor.OwnCompanyId;
        if (contractorId is null || item.Account is null || item.AccountParty is not { } party) return null;
        return await ImportedBankAccounts.Resolve(db, contractorId.Value, item.Account, party.BankName, party.BankCurrency, actor, issuer, actorName,
            correlation, now, ct);
    }

    private sealed record Lookups(Dictionary<string, int> Kinds, Dictionary<string, int> Rates, Dictionary<string, int> Categories,
        Dictionary<string, int> Gtu, Dictionary<string, int> Relations, Dictionary<string, int> RateKinds, PaymentMethodBook Methods,
        HashSet<string> Currencies)
    {
        public static async Task<Lookups> Load(CompanyDbContext db, CancellationToken ct) => new(
            await db.DocumentKinds.AsNoTracking().ToDictionaryAsync(x => x.Symbol, x => x.Id, ct),
            await db.VatRates.AsNoTracking().ToDictionaryAsync(x => x.Code, x => x.Id, ct),
            await db.VatCategories.AsNoTracking().ToDictionaryAsync(x => x.Code, x => x.Id, ct),
            await db.GtuCodes.AsNoTracking().ToDictionaryAsync(x => x.Code, x => x.Id, ct),
            await db.DocumentRelationKinds.AsNoTracking().ToDictionaryAsync(x => x.Code, x => x.Id, ct),
            await db.ExchangeRateKinds.AsNoTracking().ToDictionaryAsync(x => x.Code, x => x.Id, ct),
            await PaymentMethods.Load(db, ct),
            (await db.Currencies.AsNoTracking().Select(x => x.Code).ToListAsync(ct)).ToHashSet(StringComparer.Ordinal));
    }

    // Dokument Vatowca z dokumentu FakturaXL (ADR-053 pkt 5).
    private static DocumentData Data(Item item, Lookups l, Dictionary<long, int> byExternal, string? companyNip)
    {
        var d = item.Doc;
        int? Rate(string? rate) => FakturaXlMapping.RateCode(rate) is { } r && l.Rates.TryGetValue(r, out var id) ? id : null;
        int? Category(string? rate) => l.Categories.TryGetValue(FakturaXlMapping.Category(d, FakturaXlMapping.RateCode(rate)), out var id) ? id : null;
        var party = Party(d, companyNip);
        var currency = d.Currency is { } c && l.Currencies.Contains(c) ? c : null;
        var method = l.Methods.Named(d.PaymentForm);
        var notes = string.Join(Environment.NewLine, new[] { d.Notes, item.Contractor is null && party.Name is not null
            ? $"Kontrahent: {party.Name}, {party.Street}, {party.PostalCode} {party.City}" : null,
            method.Text is { } form ? $"Forma płatności w FakturaXL: {form}" : null }.OfType<string>());
        var symbol = FakturaXlMapping.KindSymbol(d);
        var header = new DocumentHeaderData(l.Kinds.TryGetValue(symbol, out var kind) ? kind : l.Kinds[d.IsCost ? "FZ" : "FS"], Clip(d.KsefNumber, 36), currency,
            d.IsCost ? item.Contractor?.Id : Contractor.OwnCompanyId, d.IssueDate, Clip(d.IssuePlace, 256), Clip(d.Number, 256), d.SaleDate,
            TotalAmount: d.Gross, KsefAssignedAt: d.KsefAssignedAt, ReceivedDate: d.IsCost ? d.ReceivedDate : null, Notes: Clip(notes, 2000));
        var lines = d.Lines.Select(x => new DocumentLineData(x.Index, Name: Clip(x.Name, 512), Unit: Clip(x.Unit, 256), Quantity: x.Quantity,
            UnitPriceNet: x.UnitNet, UnitPriceGross: x.UnitGross, VatCategoryId: Category(x.Rate), VatRateId: Rate(x.Rate), NetAmount: x.Net,
            VatAmount: x.Gross is { } g && x.Net is { } n ? g - n : null, GrossAmount: x.Gross, ProductIndex: Clip(x.Code, 50), Pkwiu: Clip(x.Pkwiu, 50),
            GtuCodeId: x.Gtu is { } gtu && l.Gtu.TryGetValue($"GTU_{gtu:00}", out var gtuId) ? gtuId : null, IsBeforeCorrection: x.BeforeCorrection)).ToArray();
        var summaries = FakturaXlMapping.Summary(d).Where(x => l.Categories.ContainsKey(x.Category))
            .Select(x => new DocumentVatSummaryData(l.Categories[x.Category], x.Rate is { } r && l.Rates.TryGetValue(r, out var rate) ? rate : null, x.Net, x.Vat)).ToArray();
        var parties = new List<DocumentPartyData>();
        if (d.IsCost) { if (item.Contractor?.Id is { } s) parties.Add(new(SellerRole, s)); parties.Add(new(BuyerRole, Contractor.OwnCompanyId)); }
        else { parties.Add(new(SellerRole, Contractor.OwnCompanyId)); if (item.Contractor?.Id is { } b) parties.Add(new(BuyerRole, b)); }
        var relations = new List<DocumentRelationData>();
        if ((d.CorrectedId is not null || d.CorrectedNumber is not null) && l.Relations.TryGetValue("COR", out var cor))
            relations.Add(new(cor, d.CorrectedId is { } cid && byExternal.TryGetValue(cid, out var docId) ? docId : null, Clip(d.CorrectedNumber, 256),
                CorrectionReason: Clip(d.CorrectionReason, 256)));
        var payments = new List<DocumentPaymentData>();
        if (d.DueDate is not null) payments.Add(new(DocumentPaymentKind.Due, d.DueDate, d.Gross));
        if (d.PaidAmount is > 0) payments.Add(new(DocumentPaymentKind.Paid, d.PaidDate, d.PaidAmount));
        var rates = currency is not null and not "PLN" && d.Rate is > 0 and not 1 && l.RateKinds.TryGetValue("DOCUMENT", out var rateKind)
            ? new[] { new DocumentExchangeRateData(rateKind, d.Rate, RateDate: d.RateDate, RateTable: Clip(d.RateTable, 32)) } : [];
        return new DocumentData(header, lines, summaries, [.. parties], [.. relations], [], [], ImportedPayments.With(payments, method.Code), [], rates);
    }

    private static string? Clip(string? value, int length) => string.IsNullOrWhiteSpace(value) ? null : value.Trim()[..Math.Min(value.Trim().Length, length)];
}
