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
// §10 (decyzja właściciela 2026-12-20): jedna faktura nie zatrzymuje reszty, a błędna nie ginie — zapisuje się to, co da się
// odczytać, z opisem w polu „Wymaga uwagi”. Pominięta (Problem) jest tylko faktura, która już ma swój dokument w Vatowcu.
public sealed class KsefDocumentImporter(CompanyDbContext db, IBankAccountValidator accounts)
{
    public const string FormCode = "KSEF";
    public static readonly string[] ImportPrefixes = ["ksef-", "fakturaxl-", "vat-import-", "jpk-", "legacy-"];
    private static readonly JsonSerializerOptions Json = new(JsonSerializerDefaults.Web);

    public sealed class Item(KsefInvoice row, KsefFaInvoice? fa, PlannedContractor? contractor, FxlParty? party)
    {
        public KsefInvoice Row { get; } = row;
        public KsefFaInvoice? Fa { get; } = fa;
        public PlannedContractor? Contractor { get; set; } = contractor;
        public FxlParty? Party { get; } = party;
        public bool Cost => Row.Role == KsefRoles.Buyer;
        public string Action { get; set; } = "New";
        public int? DocumentId { get; set; }
        public string? Problem { get; set; }
        // Co użytkownik ma sprawdzić albo poprawić w zapisanym dokumencie (pole „Wymaga uwagi”).
        public List<string> Issues { get; } = [];
        public string? Attention => Issues.Count == 0 ? null : Clip(string.Join(" ", Issues), DocumentValidation.AttentionLength);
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
            catch (XmlException) { problem = "Nie można odczytać pliku faktury."; }
            if (fa is null && problem is null) problem = "Brak pliku faktury w skrzynce.";
            if (fa is not null && row.FormCode is { } form && !form.StartsWith("FA", StringComparison.Ordinal))
                (fa, problem) = (null, $"Faktura ma wzór {form}, którego program nie odczytuje.");
            var readable = fa is not null;
            fa ??= FromMetadata(row);
            var party = row.Role == KsefRoles.Buyer ? fa.Seller : fa.Buyer;
            var contractor = index.For(FakturaXlMapping.Contractor(party), party.Name, row.IssueDate);
            var item = new Item(row, fa, contractor, party);
            if (!readable)
                item.Issues.Add($"{problem} Zapisano tylko dane podstawowe z KSeF (netto {Amount(row.NetAmount)}, VAT {Amount(row.VatAmount)}) — uzupełnij pozycje i stopkę VAT.");
            if (row.HashMatches == false)
                item.Issues.Add("Plik faktury w skrzynce ma inny skrót niż podany przez KSeF — porównaj dokument z fakturą w Aplikacji Podatnika KSeF.");
            if (contractor is { Ambiguous: true })
            {
                item.Contractor = null;
                item.Issues.Add($"W kartotece jest kilku kontrahentów z numerem {contractor.Key.VatEuId ?? contractor.Key.TaxId} — wskaż właściwego i sprawdź, czy tej faktury nie ma już w dokumentach.");
            }
            plan.Items.Add(item);
        }
        foreach (var item in plan.Items.Where(x => x.Fa!.BankAccount is not null && (!x.Cost || x.Contractor is not null)))
        {
            var check = accounts.Validate(item.Fa!.BankAccount!);
            if (check.RequiresWarning)
                plan.Warnings.Add($"Faktura {item.Fa.Number}: rachunek „{item.Fa.BankAccount}” ma niepoprawny numer ({check.Message}) — nie zapisano go w kartotece ani w dokumencie.");
            else item.Account = check.NormalizedNumber;
        }

        // Istniejący dokument: powiązany ze skrzynką albo z tym samym numerem KSeF, a bez takiego — ten sam autor i numer.
        var numbers = plan.Items.Select(x => FakturaXlMapping.Normalize(x.Fa?.Number)).Where(x => x.Length > 0).Distinct().ToList();
        var ksefs = plan.Items.Select(x => x.Row.KsefNumber).Distinct().ToList();
        var linked = plan.Items.Select(x => x.Row.DocumentId).OfType<int>().ToList();
        var candidates = await db.Documents.AsNoTracking()
            .Where(x => linked.Contains(x.Id) || (x.KsefNumber != null && ksefs.Contains(x.KsefNumber)) || (x.NumberNormalized != null && numbers.Contains(x.NumberNormalized)))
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
                Footer = db.DocumentVatSummaries.Any(s => s.DocumentId == x.Id) ? db.DocumentVatSummaries.Where(s => s.DocumentId == x.Id).Sum(s => (s.NetAmount ?? 0) + (s.VatAmount ?? 0)) : (decimal?)null
            }).ToListAsync(ct);
        var taken = await db.KsefInvoices.AsNoTracking().Where(x => x.DocumentId != null && !ids.Contains(x.Id)).Select(x => x.DocumentId!.Value).ToListAsync(ct);
        foreach (var item in plan.Items)
        {
            int? author = item.Cost ? item.Contractor?.ExistingId : Contractor.OwnCompanyId;
            var number = FakturaXlMapping.Normalize(item.Fa!.Number);
            var own = candidates.Where(x => x.Id == item.Row.DocumentId || x.KsefNumber == item.Row.KsefNumber).ToList();
            var same = author is null || number.Length == 0 ? []
                : candidates.Where(x => x.AuthorContractorId == author && x.NumberNormalized == number && !own.Contains(x)).ToList();
            // Decyzja właściciela 2026-12-24 (ADR-055 §12): ten sam wystawca i numer to ta sama faktura tylko przy zgodnej dacie i kwocie.
            var correction = item.Fa.Kind.StartsWith("KOR", StringComparison.Ordinal);
            string? Difference(DateOnly? date, decimal? total, decimal? footer, string? currency) =>
                SameInvoice.Difference(date, total, footer, currency, item.Fa.IssueDate, item.Fa.Total, item.Fa.Currency, correction);
            var others = same.Where(x => Difference(x.IssueDate, x.TotalAmount, x.Footer, x.CurrencyCode) is not null).ToList();
            same = [.. same.Except(others)];
            // Dokument bez wystawcy, ale z tym samym sprzedawcą, numerem, datą i kwotą: wystawcę potwierdza użytkownik, a drugi dokument nie powstaje.
            var unsigned = number.Length == 0 || own.Count > 0 ? [] : candidates.Where(x => x.NumberNormalized == number && x.KsefNumber is null && !taken.Contains(x.Id) &&
                SameInvoice.Unsigned(x.AuthorContractorId, x.Seller, x.Direction, author)).ToList();
            var otherUnsigned = unsigned.Where(x => Difference(x.IssueDate, x.TotalAmount, x.Footer, x.CurrencyCode) is not null).ToList();
            if (same.Count == 0 && unsigned.Count > otherUnsigned.Count)
            {
                item.Problem = "Ta faktura jest już w dokumentach, ale bez wystawcy — wybierz „Powiąż z dokumentami”. Jeżeli to inna faktura, wpisz wystawcę w tamtym dokumencie i dodaj ją ponownie.";
                continue;
            }
            others.AddRange(otherUnsigned);
            if (own.Count > 0)
            {
                var found = own[0];
                if (own.Count > 1 || taken.Contains(found.Id) || found.KsefNumber is { } known && known != item.Row.KsefNumber ||
                    found.AuthorContractorId is { } existing && existing != author)
                {
                    item.Problem = "Ta faktura jest już w dokumentach, ale z innym numerem KSeF, wystawcą albo powiązaniem — dokumentu nie zmieniono, sprawdź go.";
                    continue;
                }
                item.DocumentId = found.Id;
            }
            else if (same.Count == 1 && same[0].KsefNumber is null && !taken.Contains(same[0].Id))
            {
                item.DocumentId = same[0].Id;
                (same, others) = ([], []);
            }
            if (own.Count == 0 && others.Count > 0)
                item.Issues.Add(SameInvoice.Attention([.. others.Select(x => Difference(x.IssueDate, x.TotalAmount, x.Footer, x.CurrencyCode)!)]));
            // Druga faktura o tym samym numerze: nie zastępujemy cudzej treści i nie gubimy faktury — osobny dokument do sprawdzenia.
            if (same.Count > 0) item.Issues.Add("W dokumentach jest już inny dokument tego wystawcy o tym samym numerze — sprawdź, czy to nie duplikat.");
            if (item.DocumentId is { } target) { item.Action = "Replace"; taken.Add(target); }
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

        foreach (var item in plan.Items.Where(x => x.Action == "Replace" && x.Problem is null))
            if (await ReplacementConflict(db, [item.DocumentId!.Value], true, ct) is { } conflict)
                item.Problem = "Faktura jest już w dokumentach — nie zmieniono jej. " +
                    conflict.Replace($"dokument {item.DocumentId} ", "dokument ", StringComparison.Ordinal) + // numer faktury jest w wierszu
                    (item.Row.DocumentId is null ? " Numer KSeF bez zmiany treści dopisze „Powiąż z dokumentami”." : "");

        var lookups = await Lookups.Load(db, ct);
        foreach (var item in plan.Items.Where(x => x.Writes)) item.Issues.AddRange(Unclear(item, lookups));
        // Kontrahentów zakładamy tylko dla faktur, które się zapiszą.
        plan.Contractors.AddRange(index.Planned.Where(c => !c.Ambiguous && plan.Items.Any(x => x.Writes && x.Contractor == c)));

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
        x.Party?.Name ?? (x.Cost ? x.Row.SellerName : x.Row.BuyerName), x.Problem is null ? x.Action : "Skip", x.DocumentId, x.Problem)
    {
        Attention = x.Writes ? x.Attention : null
    };

    private static readonly System.Globalization.CultureInfo Polish = System.Globalization.CultureInfo.GetCultureInfo("pl-PL");
    private static string Amount(decimal? value) => value?.ToString("N2", Polish) ?? "—";

    // Faktura, której pliku nie da się odczytać: dokument z danych listy KSeF — bez pozycji i stopki, których nie zgadujemy.
    private static KsefFaInvoice FromMetadata(KsefInvoice row)
    {
        static FxlParty Party(string? name, string? taxId, int kind) => new(Clip(name, 512), taxId, kind, null, null, null, null, null);
        // Numer nabywcy z innego kraju (nie NIP i nie VAT UE) nie ma w danych listy kraju — kontrahenta wskaże użytkownik.
        var buyer = row.BuyerIdType?.ToUpperInvariant() switch
        {
            "NIP" => Party(row.BuyerName, row.BuyerId, 0),
            "VATUE" when row.BuyerId is { Length: > 2 } id && char.IsAsciiLetter(id[0]) && char.IsAsciiLetter(id[1]) => Party(row.BuyerName, id, 1),
            _ => Party(row.BuyerName, null, 0)
        };
        var kind = row.InvoiceType?.ToUpperInvariant() switch
        {
            "KOR" or "KORPEF" or "KORVATRR" => "KOR",
            "ZAL" => "ZAL",
            "ROZ" => "ROZ",
            "UPR" => "UPR",
            "KORZAL" => "KOR_ZAL",
            "KORROZ" => "KOR_ROZ",
            _ => "VAT"
        };
        return new KsefFaInvoice(kind, row.InvoiceNumber, row.IssueDate, null, null, null, null, row.Currency, row.GrossAmount,
            Party(row.SellerName, row.SellerNip, 0), buyer, [], new Dictionary<string, decimal>(), new HashSet<string>(),
            [], [], null, false, null, null, new([]), null, [], null);
    }

    // To, czego program nie umie jednoznacznie przenieść z faktury: nie zgaduje i nie pomija po cichu, tylko opisuje.
    private static IEnumerable<string> Unclear(Item item, Lookups l)
    {
        var fa = item.Fa!;
        foreach (var (field, _, candidates) in Summaries(fa, l).Where(x => x.Mapping is null))
        {
            var rates = candidates.Select(x => x.LineRate).OfType<string>().Distinct().ToList();
            var vat = candidates.Select(x => x.VatField).OfType<string>().Distinct().Where(fa.Amounts.ContainsKey).Select(x => (decimal?)fa.Amounts[x]).FirstOrDefault();
            yield return $"Stopka VAT: kwoty netto {Amount(fa.Amounts[field])}{(vat is null ? "" : $" i VAT {Amount(vat)}")} nie można przypisać do jednej stawki" +
                (rates.Count > 0 ? $" ({string.Join(" lub ", rates.Select(x => x.All(char.IsAsciiDigit) ? x + "%" : x))})" : " lub procedury") +
                ", bo nie wskazują jej pozycje faktury — " + (Common(candidates) is null ? "dopisz ją w stopce VAT." : "wybierz stawkę w stopce VAT.");
        }
        foreach (var (field, amount) in fa.Amounts.Where(x => x.Value != 0 && x.Key.StartsWith("P_13_", StringComparison.Ordinal) && l.Mappings.All(m => m.NetField != x.Key)))
            yield return $"Stopka VAT: kwota netto {Amount(amount)} (pole faktury {field}) nie ma odpowiednika w słowniku „Mapa pól FA i JPK” — dopisz ją w stopce VAT.";
        foreach (var rate in fa.Lines.Select(x => x.Rate).OfType<string>().Distinct().Where(r => l.Mappings.All(m => m.LineRate != r)))
            yield return $"Stawka „{rate}” z pozycji faktury nie ma odpowiednika w słowniku — uzupełnij stawkę w pozycjach.";
        if (fa.Currency is { } currency && !l.Currencies.Contains(currency))
            yield return $"Waluty {currency} nie ma w słowniku walut — dokument zapisano bez waluty, a kwoty nie są w złotych.";
        foreach (var form in fa.PartialPayments.Select(x => x.Form).Append(fa.PaymentForm).Select(l.Methods.Fa).Where(x => x is { Code: null, Text: not null }).Select(x => x.Text).Distinct())
            yield return $"Formy płatności „{form}” z faktury nie ma w słowniku sposobów płatności — wybierz ją na zakładce „Płatności”.";
        var symbol = KsefFa.KindSymbol(fa.Kind, item.Cost);
        if (!l.Kinds.ContainsKey(symbol)) yield return $"W słowniku nie ma rodzaju dokumentu {symbol} — wybierz właściwy rodzaj.";
        if (fa.Correction.RateBefore is { } before) yield return $"Faktura podaje kurs waluty sprzed korekty ({before.ToString(Polish)}) — uwzględnij go w ewidencji, bo dokument go nie zawiera.";
    }

    // Kategoria VAT wspólna dla wszystkich możliwych stawek pola (np. „8% lub 7%” — sprzedaż krajowa); różne kategorie — null.
    private static int? Common(IReadOnlyList<Mapping> candidates) =>
        candidates.Select(x => x.CategoryId).Distinct().ToList() is [var one] ? one : null;

    public async Task<(int Created, int Replaced)> Execute(Plan plan, IExchangeRateReader tables, int importId, Guid actor, Guid issuer, string actorName,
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
        var corrected = plan.Items.SelectMany(x => x.Fa?.Correction.Invoices ?? []).Select(x => x.KsefNumber).OfType<string>().Distinct().ToList();
        var byKsef = (await db.Documents.AsNoTracking().Where(x => x.KsefNumber != null && corrected.Contains(x.KsefNumber))
            .Select(x => new { x.Id, x.KsefNumber }).ToListAsync(ct)).GroupBy(x => x.KsefNumber!).ToDictionary(x => x.Key, x => x.Min(y => y.Id));
        int created = 0, replaced = 0;
        var rates = new DocumentRates(db, tables);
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
                // Część faktury poza zakresem tabel dokumentu: zapisujemy resztę, a brak opisujemy.
                data = Valid(data, errors);
                item.Issues.Add($"Nie zapisano części danych faktury ({string.Join("; ", errors.SelectMany(x => x.Value).Distinct().Take(3)).TrimEnd('.')}) — uzupełnij je według oryginału z KSeF.");
                if (DocumentValidation.Validate(data) is { Count: > 0 } left)
                {
                    item.Problem = string.Join("; ", left.SelectMany(x => x.Value).Take(3));
                    continue;
                }
            }
            data = await rates.Assign(null, data, [], false, ct);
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
            document.Attention = item.Attention;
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
            // Powiązanie skrzynki z dokumentem (wyzwalacz pozwala zmieniać tylko to i dane listy).
            await db.KsefInvoices.Where(x => x.DocumentId == document.Id && x.Id != item.Row.Id)
                .ExecuteUpdateAsync(u => u.SetProperty(x => x.DocumentId, (int?)null), ct);
            await db.SaveChangesAsync(ct);
            await db.KsefInvoices.Where(x => x.Id == item.Row.Id).ExecuteUpdateAsync(u => u.SetProperty(x => x.DocumentId, (int?)document.Id), ct);
            item.DocumentId = document.Id;
            if (item.Action == "New") created++; else replaced++;
        }
        await AdvanceLinks.Waiting(db, (record, id, before, after) => new(record, id, actor, issuer, actorName, now, correlation, before, after), ct);
        return (created, replaced);
    }

    private sealed record Mapping(int CategoryId, int? RateId, string? NetField, string? VatField, string? VatPlnField, string? LineRate, string? Annotation);

    private sealed record Lookups(Dictionary<string, int> Kinds, Dictionary<string, int> Gtu, Dictionary<string, int> Relations,
        Dictionary<string, int> Descriptions, Dictionary<string, int> RateKinds, PaymentMethodBook Methods, HashSet<string> Currencies, List<Mapping> Mappings)
    {
        public static async Task<Lookups> Load(CompanyDbContext db, CancellationToken ct) => new(
            await db.DocumentKinds.AsNoTracking().ToDictionaryAsync(x => x.Symbol, x => x.Id, ct),
            await db.GtuCodes.AsNoTracking().ToDictionaryAsync(x => x.Code, x => x.Id, ct),
            await db.DocumentRelationKinds.AsNoTracking().ToDictionaryAsync(x => x.Code, x => x.Id, ct),
            await db.DocumentDescriptionKinds.AsNoTracking().ToDictionaryAsync(x => x.Code, x => x.Id, ct),
            await db.ExchangeRateKinds.AsNoTracking().ToDictionaryAsync(x => x.Code, x => x.Id, ct),
            await PaymentMethods.Load(db, ct),
            (await db.Currencies.AsNoTracking().Select(x => x.Code).ToListAsync(ct)).ToHashSet(StringComparer.Ordinal),
            (await db.VatFaMappings.AsNoTracking().OrderBy(x => x.Id).ToListAsync(ct))
                .Select(x => new Mapping(x.VatCategoryId, x.VatRateId, x.NetField, x.VatField, x.VatPlnField, x.LineRateCode, x.AnnotationField)).ToList());
    }

    private static IEnumerable<(string Field, Mapping? Mapping, IReadOnlyList<Mapping> Candidates)> Summaries(KsefFaInvoice fa, Lookups lookups)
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
            yield return (group.Key, matches.Count == 1 ? matches[0] : null, matches);
        }
    }

    // Dokument bez części, których nie przyjmują tabele (klucze błędów: „Lines[0].…”, „Header.TotalAmount”…).
    private static DocumentData Valid(DocumentData data, Dictionary<string, string[]> errors)
    {
        bool Wrong(string part) => errors.Keys.Any(x => x.StartsWith(part, StringComparison.Ordinal));
        return data with
        {
            Header = Wrong("Header.TotalAmount") ? data.Header with { TotalAmount = null } : data.Header,
            Lines = Wrong("Lines") ? [] : data.Lines,
            VatSummaries = Wrong("VatSummaries") ? [] : data.VatSummaries,
            Relations = Wrong("Relations") ? [] : data.Relations,
            Descriptions = Wrong("Descriptions") ? [] : data.Descriptions,
            Payments = Wrong("Payments") ? [] : data.Payments,
            // Kursy wskazują pozycje, więc bez pozycji nie mają czego dotyczyć.
            ExchangeRates = Wrong("ExchangeRates") || Wrong("Lines") ? [] : data.ExchangeRates
        };
    }

    // Dokument Vatowca z faktury FA(3) (ADR-055 pkt 4): stawki i stopka według słownika przypisań pól FA(3).
    private static DocumentData Data(Item item, Lookups l, Dictionary<string, int> byKsef)
    {
        var fa = item.Fa!;
        var cost = item.Cost;
        var currency = fa.Currency is { } c && l.Currencies.Contains(c) ? c : null;
        Mapping? ForLine(string? rate) => rate is null ? null : l.Mappings.FirstOrDefault(x => x.LineRate == rate);
        // Forma płatności całej faktury i formy zapłat częściowych; opis innej formy, którego nie ma w słowniku, zostaje w uwagach.
        var method = l.Methods.Fa(fa.PaymentForm);
        var partial = fa.PartialPayments.Select(x => (Payment: x, Method: l.Methods.Fa(x.Form))).ToArray();
        var notes = string.Join(Environment.NewLine, new[] { item.Contractor is null && item.Party?.Name is { } name
                ? $"Kontrahent: {name}, {item.Party.Street}, {item.Party.PostalCode} {item.Party.City}" : null,
            method is { Code: not null, Text: { } text } ? $"Forma płatności z faktury: {text}" : null }
            .Concat(partial.Select(x => x.Method is { Code: not null, Text: { } own } ? $"Forma zapłaty częściowej z faktury: {own}" : null)).OfType<string>().Distinct());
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
        // Bez rozstrzygnięcia: kwoty zostają w stopce ze wspólną kategorią i pustą stawką; różne kategorie — tylko opis w „Wymaga uwagi”.
        var summaries = Summaries(fa, l).Select(x => x.Mapping ?? (Common(x.Candidates) is not null ? x.Candidates[0] with { RateId = null } : null)).OfType<Mapping>()
            .Select(m => new DocumentVatSummaryData(m.CategoryId, m.RateId, fa.Amounts[m.NetField!],
                m.VatField is { } vf && fa.Amounts.TryGetValue(vf, out var vat) ? vat : null,
                m.VatPlnField is { } pf && fa.Amounts.TryGetValue(pf, out var pln) ? pln : null)).ToArray();
        var parties = new List<DocumentPartyData>();
        if (cost) { if (item.Contractor?.Id is { } s) parties.Add(new(SellerRole, s)); parties.Add(new(BuyerRole, Contractor.OwnCompanyId)); }
        else { parties.Add(new(SellerRole, Contractor.OwnCompanyId)); if (item.Contractor?.Id is { } b) parties.Add(new(BuyerRole, b)); }
        var relations = new List<DocumentRelationData>();
        var correction = fa.Correction;
        if (l.Relations.TryGetValue("COR", out var cor))
            relations.AddRange(correction.Invoices.Where(x => (x.Number ?? x.KsefNumber) is not null).Select(x => new DocumentRelationData(cor,
                x.KsefNumber is { } ck && byKsef.TryGetValue(ck, out var related) ? related : null, Clip(x.Number, 256), x.IssueDate, Clip(x.KsefNumber, 36),
                Clip(correction.Reason, 256), correction.Effect, Clip(correction.Period, 256), Clip(correction.NumberFixed, 256), correction.TotalBefore)));
        // Zaliczki rozliczane tą fakturą: identyfikator z faktury zostaje zawsze, a dokument z bazy dobiera AdvanceLinks — teraz albo później.
        if (l.Relations.TryGetValue(AdvanceLinks.Kind, out var adv))
            relations.AddRange(fa.Advances.Select(x => new DocumentRelationData(adv, RelatedNumber: Clip(x.Number, 256), RelatedKsefNumber: Clip(x.KsefNumber, 36))));
        var descriptions = new List<DocumentDescriptionData>();
        if (l.Descriptions.TryGetValue("DESC", out var desc))
            descriptions.AddRange(fa.Descriptions.Select(x => new DocumentDescriptionData(desc, Key: Clip(x.Key, 256), Value: Clip(x.Value, 256))));
        if (fa.Footer is { } footer && l.Descriptions.TryGetValue("FOOTER", out var foot)) descriptions.Add(new(foot, Value: Clip(footer, 3500)));
        foreach (var (annotation, code) in new[] { ("P_16", "CASH"), ("P_17", "SELFBILL"), ("P_18A", "SPLITPAY"), ("P_23", "TRIANGULAR") })
            if (fa.Annotations.Contains(annotation) && l.Descriptions.TryGetValue(code, out var id)) descriptions.Add(new(id, Value: "1"));
        var payments = new List<DocumentPaymentData>();
        // Kilka terminów: faktura nie podaje kwot rat, więc program ich nie wpisuje.
        payments.AddRange(fa.Due.Select(x => new DocumentPaymentData(DocumentPaymentKind.Due, x.Date, fa.Due.Count == 1 ? fa.Total : null, null, x.Count, Clip(x.Unit, 50), Clip(x.Event, 256))));
        payments.AddRange(partial.Select(x => new DocumentPaymentData(DocumentPaymentKind.Paid, x.Payment.Date, x.Payment.Amount, x.Method.Code)));
        if (fa.Paid) payments.Add(new(DocumentPaymentKind.Paid, fa.PaidDate, fa.Total));
        var rates = new List<DocumentExchangeRateData>();
        if (l.RateKinds.TryGetValue("LINE", out var lineRate))
            rates.AddRange(fa.Lines.Select((x, i) => (x.ExchangeRate, Index: i)).Where(x => x.ExchangeRate is not null).Select(x => new DocumentExchangeRateData(lineRate, x.ExchangeRate, x.Index)));
        if (fa.AdvanceRate is { } advance && l.RateKinds.TryGetValue("ADVANCE", out var advanceRate)) rates.Add(new(advanceRate, advance));
        return new DocumentData(header, lines, summaries, [.. parties], [.. relations], [.. descriptions], [], ImportedPayments.With(payments, method.Code), [], [.. rates]);
    }

    private static string? Clip(string? value, int length) => string.IsNullOrWhiteSpace(value) ? null : value.Trim()[..Math.Min(value.Trim().Length, length)];
}
