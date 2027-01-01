using System.Text.Json;
using Microsoft.EntityFrameworkCore;
using Vatowiec.Core.Application;
using Vatowiec.Core.Domain;
using Vatowiec.Core.Infrastructure.Documents;
using Vatowiec.Core.Infrastructure.Imports;
using Vatowiec.Core.Infrastructure.Persistence;
using Vatowiec.SharedContracts;

namespace Vatowiec.Core.Infrastructure.Contractors;

// ADR-112: jedyna droga zmiany NIP i numeru VAT UE kontrahenta, który występuje na dokumentach. Blokada z ADR-062 zostaje w formularzu, tabeli i imporcie —
// tutaj zmienia się numer tego samego podmiotu, po podglądzie skutków. Dokument, którego nie wolno zmienić albo który jest poza zakresem, zachowuje dawny numer.
public sealed class ContractorNumberRepairService(CompanyDbContext db, IdentifierChecks identifiers, TimeProvider clock)
{
    public const string OperationKind = "ContractorNumberRepair";
    public const string DocumentRecord = "DocumentCounterparty";
    private const int ShownDocuments = 200;
    private static readonly string[] EuFields = ["K_11", "K_12", "K_21", "K_23"];

    private sealed record DocumentRow(int Id, string? Symbol, string? Number, DateOnly? IssueDate, string? KsefNumber, bool IsSale);
    private sealed record Composed(Contractor Row, ContractorNumbers Was, ContractorNumbers Next, string Kind, NumberRepairStep[] Steps, Dictionary<int, DocumentRow> Documents,
        string[] Consequences, string[] Warnings, string Token);

    public async Task<ContractorNumberRepairStart> Start(Guid companyId, int contractorId, Guid actor, CancellationToken ct)
    {
        var row = await db.Contractors.AsNoTracking().SingleOrDefaultAsync(x => x.Id == contractorId, ct) ?? throw Missing();
        var (tax, vat) = (row.TaxId, row.VatEuId);
        // Propozycja tylko dla numeru, który z prefiksem pasuje do wzoru kraju; bez niej w polach zostają numery z karty.
        if (vat is null && ContractorNumberRepair.WithVatEuPrefix(row.CountryCode, tax) is { } wanted &&
            (await Check(companyId, row, null, wanted, actor, ct)).Checks.Single(x => x.Field == "VatEuId") is { Status: not "Invalid", Normalized: { } number }) (tax, vat) = (null, number);
        return new(row.TaxId, row.VatEuId, tax, vat,
            await db.Documents.CountAsync(d => d.AuthorContractorId == contractorId || db.DocumentParties.Any(p => p.DocumentId == d.Id && p.ContractorId == contractorId), ct),
            await db.DocumentPartyNumbers.CountAsync(x => x.ContractorId == contractorId, ct));
    }

    private static VatEntryException Missing() => TaxItemStore.Error(404, "contractor_not_found", "Nie znaleziono kontrahenta w tej firmie.");

    private Task<IdentifierPreview> Check(Guid companyId, Contractor row, string? taxId, string? vatEuId, Guid actor, CancellationToken ct) =>
        identifiers.Check(db, companyId, actor, new ContractorWriteRequest(row.Id, row.Code, row.Name, row.CountryCode, row.IsActive, TaxId: taxId, VatEuId: vatEuId), ct);

    public async Task<ContractorNumberRepairPreview> Preview(Guid companyId, int contractorId, ContractorNumberRepairRequest value, CompanyPermission permissions, Guid actor, CancellationToken ct)
    {
        var x = await Compose(companyId, contractorId, value, actor, ct);
        // Bez prawa do dokumentów — same liczby i skutki.
        var shown = (permissions & CompanyPermission.ViewDocuments) == 0 ? [] : x.Steps.OrderByDescending(s => s.Changes).ThenBy(s => s.Source.IssueDate).ThenBy(s => s.Source.Id).Take(ShownDocuments).Select(s =>
        {
            var d = x.Documents[s.Source.Id];
            return new ContractorNumberRepairDocument(d.Id, d.Symbol, d.Number, d.IssueDate, d.KsefNumber, s.Source.Now.Text, s.Changes, s.Changes ? null : s.Why ?? "ma już ten numer");
        }).ToArray();
        return new(x.Kind, x.Was.TaxId, x.Was.VatEuId, x.Next.TaxId, x.Next.VatEuId, x.Steps.Count(s => s.Changes), x.Steps.Count(s => s.Why is not null), shown, x.Consequences, x.Warnings, x.Token);
    }

    public async Task<ContractorNumberRepairResult> Apply(Guid companyId, int contractorId, ContractorNumberRepairRequest value, CompanyPermission permissions, VatEntryActor actor, CancellationToken ct)
    {
        if (value.OperationId is not { } operation || operation == Guid.Empty) throw TaxItemStore.Error(400, "validation_failed", "Brak klucza operacji.");
        if (string.IsNullOrEmpty(value.PlanToken)) throw TaxItemStore.Error(400, "validation_failed", "Najpierw obejrzyj podgląd skutków.");
        var store = new TaxItemStore(db, clock);
        var hash = TaxItemStore.Hash(new { contractorId, value.TaxId, value.VatEuId, value.Scope, value.From, value.PlanToken, value.Reason });
        await using var transaction = await db.Database.BeginTransactionAsync(ct);
        await CompanyWriteLock.Acquire(db, "ContractorHierarchy", ct);
        await CompanyWriteLock.Acquire(db, "DocumentCreate", ct);
        await CompanyWriteLock.Acquire(db, VatEntryService.LockResource, ct);
        await CompanyWriteLock.Acquire(db, KpirEntryService.LockResource, ct);
        if (await store.Replay<ContractorNumberRepairResult>(OperationKind, operation, hash, actor, ct) is { } done) return done;

        var x = await Compose(companyId, contractorId, value, actor.Id, ct);
        if (x.Token != value.PlanToken) throw TaxItemStore.Error(409, "number_repair_stale", "Dane zmieniły się po podglądzie (karta, dokumenty albo okresy). Obejrzyj skutki ponownie.");
        var reason = TaxItemStore.Text(value.Reason);
        if (x.Kind == NumberRepairKinds.Identifier && (!value.SameEntity || reason is null))
            throw TaxItemStore.Error(422, "number_repair_same_entity", "Numer jest inny niż dotychczasowy. Potwierdź, że to ten sam podmiot, i napisz, skąd to wiadomo. Inny podmiot to nowy kontrahent.");
        if (x.Warnings.Length != 0 && !value.AcceptWarnings) throw TaxItemStore.Error(422, "number_repair_warnings", string.Join(Environment.NewLine, x.Warnings));
        if (x.Warnings.Length != 0 && (permissions & CompanyPermission.AcceptWarnings) == 0)
            throw TaxItemStore.Error(403, "warning_permission_denied", "Brak prawa do zapisu mimo ostrzeżenia.");
        var changed = x.Steps.Where(s => s.Changes).ToArray();
        if (changed.Length != 0 && (permissions & CompanyPermission.EditDocuments) == 0)
            throw TaxItemStore.Error(403, "document_permission_denied", "Zmiana numeru na dokumentach wymaga prawa do edycji dokumentów. Bez niego można poprawić tylko kartotekę.");

        var now = clock.GetUtcNow();
        var ledger = await ChangeLedger(x, changed, store, actor, ct);
        // Numer zachowany jest potrzebny tylko tam, gdzie dokument ma inny numer niż karta po naprawie.
        var kept = (await db.DocumentPartyNumbers.Where(n => n.ContractorId == contractorId).ToListAsync(ct)).ToDictionary(n => n.DocumentId);
        foreach (var s in x.Steps)
        {
            if (s.Changes || s.Source.Now == x.Next) { if (kept.GetValueOrDefault(s.Source.Id) is { } unnecessary) db.DocumentPartyNumbers.Remove(unnecessary); }
            else if (!kept.ContainsKey(s.Source.Id)) db.DocumentPartyNumbers.Add(new DocumentPartyNumber { DocumentId = s.Source.Id, ContractorId = contractorId, TaxId = s.Source.Now.TaxId, VatEuId = s.Source.Now.VatEuId });
        }
        var numbers = JsonSerializer.Serialize(new { contractorId, x.Next.TaxId, x.Next.VatEuId });
        foreach (var s in changed) store.Audit(DocumentRecord, s.Source.Id, actor, JsonSerializer.Serialize(new { contractorId, s.Source.Now.TaxId, s.Source.Now.VatEuId }), numbers);
        var before = ContractorSnapshots.Json(x.Row);
        x.Row.SetIdentifiers(x.Next.TaxId, x.Next.VatEuId, x.Row.KsefIdWew);
        var after = ContractorSnapshots.Json(x.Row);
        var warning = x.Warnings.Length == 0 ? null : JsonSerializer.Serialize(new { accepted = true, messages = x.Warnings });
        if (before != after) db.ContractorChanges.Add(new ContractorChange(contractorId, actor.Id, actor.Issuer, actor.Name, now, actor.CorrelationId, before, after, warningJson: warning, snapshotVersion: ContractorSnapshots.Version));
        var result = new ContractorNumberRepairResult(changed.Length, x.Steps.Count(s => s.Why is not null), ledger);
        db.ContractorChanges.Add(new ContractorChange(contractorId, actor.Id, actor.Issuer, actor.Name, now, actor.CorrelationId, null,
            JsonSerializer.Serialize(new { x.Kind, value.Scope, value.From, result.Changed, result.Kept, Reason = reason }), recordType: OperationKind));
        store.Remember(OperationKind, operation, hash, actor, result);
        await db.SaveChangesAsync(ct);
        // Data zmiany dokumentu: po niej program poznaje, że wysłaną ewidencję trzeba porównać z plikiem („Sprawdź korektę”).
        foreach (var part in changed.Select(s => s.Source.Id).Chunk(1000))
            await db.Documents.Where(d => part.Contains(d.Id)).ExecuteUpdateAsync(u => u.SetProperty(d => d.UpdatedAtUtc, now), ct);
        await transaction.CommitAsync(ct);
        return result;
    }

    private async Task<Composed> Compose(Guid companyId, int contractorId, ContractorNumberRepairRequest value, Guid actor, CancellationToken ct)
    {
        if (!NumberRepairScopes.Values.Contains(value.Scope)) throw TaxItemStore.Error(400, "validation_failed", "Wybierz zakres naprawy.");
        if (value.Scope == NumberRepairScopes.FromDate && value.From is null) throw TaxItemStore.Error(400, "validation_failed", "Podaj datę, od której poprawić dokumenty.");
        if (value.Reason?.Length > 500) throw TaxItemStore.Error(400, "validation_failed", "Opis ustalenia może mieć najwyżej 500 znaków.");
        if (contractorId == Contractor.OwnCompanyId) throw TaxItemStore.Error(409, "number_repair_own_company", "Numerów własnej firmy nie poprawia się w ten sposób — są na każdym jej dokumencie i w deklaracjach.");
        var row = await db.Contractors.SingleOrDefaultAsync(x => x.Id == contractorId, ct) ?? throw Missing();
        var checks = await Check(companyId, row, value.TaxId, value.VatEuId, actor, ct);
        var next = new ContractorNumbers(checks.Checks.Single(x => x.Field == "TaxId").Normalized, checks.Checks.Single(x => x.Field == "VatEuId").Normalized);
        if (next is { TaxId: null, VatEuId: null }) throw TaxItemStore.Error(400, "validation_failed", "Podaj numer podatkowy albo numer VAT UE.");
        if (next.TaxId?.Length > 100 || next.VatEuId?.Length > 100) throw TaxItemStore.Error(400, "validation_failed", "Numer może mieć najwyżej 100 znaków.");
        var card = new ContractorNumbers(row.TaxId, row.VatEuId);

        var documents = (await (from d in db.Documents.AsNoTracking()
                                join k in db.DocumentKinds.AsNoTracking() on d.DocumentKindId equals k.Id
                                where d.AuthorContractorId == contractorId || db.DocumentParties.Any(p => p.DocumentId == d.Id && p.ContractorId == contractorId)
                                select new DocumentRow(d.Id, k.Symbol, d.Number ?? d.InternalNumber, d.IssueDate, d.KsefNumber, k.Direction == DocumentDirection.Sale)).ToListAsync(ct)).ToDictionary(x => x.Id);
        var kept = (await db.DocumentPartyNumbers.AsNoTracking().Where(x => x.ContractorId == contractorId).ToListAsync(ct)).ToDictionary(x => x.DocumentId, x => new ContractorNumbers(x.TaxId, x.VatEuId));
        var blocked = await Blocked([.. documents.Keys], ct);
        var steps = ContractorNumberRepair.Plan(documents.Values.OrderBy(x => x.Id).Select(x => new NumberRepairSource(x.Id, x.IssueDate, kept.TryGetValue(x.Id, out var old) ? old : card, blocked.GetValueOrDefault(x.Id))),
            next, value.Scope, value.From);
        if (card == next && !steps.Any(x => x.Changes)) throw TaxItemStore.Error(409, "number_repair_nothing", "Nie ma czego zmienić: karta i dokumenty z wybranego zakresu mają już te numery.");

        // Przy ponownej naprawie (karta poprawiona wcześniej) o rodzaju zmiany decyduje dawny numer na dokumentach.
        var before = new[] { card }.Concat(steps.Where(x => x.Changes).Select(x => x.Source.Now)).Distinct().ToArray();
        var kind = before.All(x => x == next || ContractorNumberRepair.Kind(row.CountryCode, x, next) == NumberRepairKinds.Classification) ? NumberRepairKinds.Classification : NumberRepairKinds.Identifier;
        string[] warnings = [.. checks.Checks.Where(c => c.Field is "TaxId" or "VatEuId" && c.Normalized is not null && c.Status is "Invalid" or "Unknown").Select(c => $"{Label(c.Field)}: {c.Message}"),
            .. checks.Duplicates.Where(d => d.Field is "TaxId" or "VatEuId").Select(d => $"{Label(d.Field)}: ten sam numer ma już {d.Name}{(d.Code is null ? "" : $" ({d.Code})")}.")];
        var consequences = await Consequences(row, next, steps, documents, ct);
        var token = TaxItemStore.Hash(new { row.RowVersion, next, value.Scope, value.From, kind, warnings, consequences, Steps = steps.Select(x => new { x.Source.Id, x.Source.Now, x.Changes, x.Why }) });
        return new(row, card, next, kind, steps, documents, consequences, warnings, token);
    }

    private static string Label(string field) => field == "TaxId" ? "NIP / nr podatkowy" : "VAT UE";

    // Dokumenty, których numeru nie wolno zmienić — z powodem.
    private async Task<Dictionary<int, string>> Blocked(int[] documents, CancellationToken ct)
    {
        var result = new Dictionary<int, string>();
        foreach (var part in documents.Chunk(1000))
        {
            foreach (var id in await KsefSubmissions.Locked(db, part, ct)) result[id] = "wysłany z programu do KSeF — numer nabywcy poprawia faktura korygująca";
            var vat = await db.VatRegisterEntries.AsNoTracking().Where(x => part.Contains(x.DocumentId) && db.ClosedPeriods.Any(c => c.Area == ClosedPeriodAreas.Vat && c.Period == x.Period))
                .Select(x => new { x.DocumentId, x.Period }).ToListAsync(ct);
            foreach (var x in vat) result.TryAdd(x.DocumentId, $"ewidencja VAT za {ClosedPeriodAreas.Month(x.Period)} jest zamknięta");
            var kpir = await db.KpirEntries.AsNoTracking().Where(x => part.Contains(x.DocumentId) && db.ClosedPeriods.Any(c => c.Area == ClosedPeriodAreas.Pit && c.Period == x.Period))
                .Select(x => new { x.DocumentId, x.Period }).ToListAsync(ct);
            foreach (var x in kpir) result.TryAdd(x.DocumentId, $"księga za {ClosedPeriodAreas.Month(x.Period)} jest zamknięta");
            var revenue = await db.RevenueEntries.AsNoTracking().Where(x => x.DocumentId != null && part.Contains(x.DocumentId.Value) && db.ClosedPeriods.Any(c => c.Area == ClosedPeriodAreas.Pit && c.Period == x.Period))
                .Select(x => new { Id = x.DocumentId!.Value, x.Period }).ToListAsync(ct);
            foreach (var x in revenue) result.TryAdd(x.Id, $"ewidencja przychodów za {ClosedPeriodAreas.Month(x.Period)} jest zamknięta");
        }
        return result;
    }

    private async Task<string[]> Consequences(Contractor row, ContractorNumbers next, NumberRepairStep[] steps, Dictionary<int, DocumentRow> documents, CancellationToken ct)
    {
        List<string> result = [];
        var changed = steps.Where(x => x.Changes).ToDictionary(x => x.Source.Id, x => x.Source.Now);
        if (changed.Count != 0)
        {
            var vat = new List<(int Document, int Period, string Field)>();
            var books = new List<(int Document, int Period, bool Kpir)>();
            foreach (var part in changed.Keys.Chunk(1000))
            {
                vat.AddRange((await db.VatRegisterEntries.AsNoTracking().Where(x => part.Contains(x.DocumentId) && x.ExportToJpk).Select(x => new { x.DocumentId, x.Period }).ToListAsync(ct)).Select(x => (x.DocumentId, x.Period, "")));
                vat.AddRange((await (from e in db.VatRegisterEntries.AsNoTracking()
                                     join a in db.VatRegisterAmounts.AsNoTracking() on e.Id equals a.EntryId
                                     where part.Contains(e.DocumentId) && e.ExportToJpk && e.Register == VatRegisterKind.Sale && EuFields.Contains(a.Field)
                                     select new { e.DocumentId, e.Period, a.Field }).ToListAsync(ct)).Select(x => (x.DocumentId, x.Period, x.Field)));
                books.AddRange((await db.KpirEntries.AsNoTracking().Where(x => part.Contains(x.DocumentId)).Select(x => new { x.DocumentId, x.Period }).ToListAsync(ct)).Select(x => (x.DocumentId, x.Period, true)));
                books.AddRange((await db.RevenueEntries.AsNoTracking().Where(x => x.DocumentId != null && part.Contains(x.DocumentId.Value)).Select(x => new { Id = x.DocumentId!.Value, x.Period }).ToListAsync(ct)).Select(x => (x.Id, x.Period, false)));
            }
            // Ten sam numer w JPK (np. numer z pola NIP przy kraju DE i VAT UE „DE…”) — plik się nie zmienia.
            var inJpk = vat.Where(x => x.Field.Length == 0).ToList();
            var moved = inJpk.Where(x => JpkV7Rows.Counterparty(row.CountryCode, changed[x.Document].TaxId, changed[x.Document].VatEuId) != JpkV7Rows.Counterparty(row.CountryCode, next.TaxId, next.VatEuId)).Select(x => x.Period).Distinct().ToArray();
            if (inJpk.Count != 0 && moved.Length == 0) result.Add("JPK_V7: w ewidencji VAT nic się nie zmieni — plik podaje ten sam kraj i numer co dotychczas.");
            else if (moved.Length != 0)
            {
                var sent = await new VatEntryService(db, clock).SentMonths(moved, ct);
                result.Add(sent.Length == 0 ? $"JPK_V7: nowy numer wejdzie do plików za {Months(moved)} (jeszcze niewysłane)."
                    : $"JPK_V7: pliki za {Months(sent)} są już wysłane z dawnym numerem. Program ich nie zmienia — sprawdź, czy potrzebna jest korekta.");
            }
            var eu = vat.Where(x => x.Field.Length != 0).Select(x => x.Period).Distinct().ToArray();
            if (eu.Length != 0)
            {
                int?[] wanted = [.. eu.Select(x => (int?)x)];
                int[] filed = [.. await db.Declarations.AsNoTracking().Where(x => wanted.Contains(x.Period) && EuSummaryForms.All.Contains(x.FormCode) && JpkVatFileService.Submitted.Contains(x.Status)).Select(x => x.Period!.Value).Distinct().ToListAsync(ct)];
                if (filed.Length != 0) result.Add($"VAT-UE: informacje za {Months(filed)} są już złożone — sprawdź korektę VAT-UEK.");
                if (eu.Except(filed).ToArray() is { Length: > 0 } open)
                    result.Add(next.VatEuId is null ? $"VAT-UE: dokumenty za {Months(open)} należą do informacji podsumowującej, a kontrahent nie będzie miał numeru VAT UE." : $"VAT-UE: informacje za {Months(open)} obejmą nowy numer.");
            }
            if (books.Count != 0)
            {
                result.Add($"Księga i ewidencja przychodów: numer kontrahenta zmieni się najwyżej w {books.Count} wpisach — tylko tam, gdzie jest dawny numer z karty; kwoty bez zmian.");
                var files = await db.Declarations.AsNoTracking().Where(x => JpkVatFileService.Submitted.Contains(x.Status) && (x.FormCode.StartsWith("JPK_PKPIR") || x.FormCode.StartsWith("JPK_EWP")) && x.PeriodFrom != null && x.PeriodTo != null)
                    .Select(x => new { x.FormCode, From = x.PeriodFrom!.Value, To = x.PeriodTo!.Value }).ToListAsync(ct);
                foreach (var file in files.Where(f => books.Any(b => b.Kpir == f.FormCode.StartsWith("JPK_PKPIR", StringComparison.Ordinal) && b.Period >= Month(f.From) && b.Period <= Month(f.To))).Distinct())
                    result.Add($"{file.FormCode} za {ClosedPeriodAreas.Month(Month(file.From))}–{ClosedPeriodAreas.Month(Month(file.To))} jest wysłany z dawnym numerem — sprawdź, czy potrzebna jest korekta.");
            }
            var ksef = changed.Keys.Where(x => documents[x].KsefNumber is not null).ToList();
            if (ksef.Count != 0)
                result.Add($"KSeF: {ksef.Count} z tych dokumentów ma numer KSeF. Oryginałów faktur to nie zmienia." + (ksef.Any(x => documents[x].IsSale) ? " Jeżeli błędny numer nabywcy jest na samej fakturze sprzedaży, potrzebna jest faktura korygująca." : ""));
        }
        if (next.VatEuId is { } number && !number.StartsWith("PL", StringComparison.Ordinal) && number != row.VatEuId)
        {
            var last = await db.ExternalVerifications.AsNoTracking().Where(x => x.ContractorId == row.Id && x.Source == "VIES" && x.VatEuId == number).OrderByDescending(x => x.CompletedAtUtc)
                .Select(x => new { x.Environment, x.Message, x.CompletedAtUtc }).FirstOrDefaultAsync(ct);
            result.Add(last is null ? "VIES: nowego numeru jeszcze nie sprawdzano — po zapisie sprawdź go na karcie." : $"VIES ({last.Environment}), {PolishTime.Date(last.CompletedAtUtc):dd.MM.yyyy}: {last.Message}");
        }
        return [.. result];
    }

    private static int Month(DateOnly date) => date.Year * 100 + date.Month;
    private static string Months(IEnumerable<int> periods)
    {
        var all = periods.Distinct().Order().ToArray();
        return string.Join(", ", all.Take(12).Select(ClosedPeriodAreas.Month)) + (all.Length > 12 ? $" i {all.Length - 12} kolejnych miesięcy" : "");
    }

    // Kopia numeru we wpisie księgi zmienia się tylko wtedy, gdy jest dokładnie dawnym numerem strony dokumentu — wpisanej ręcznie program nie rusza.
    private async Task<int> ChangeLedger(Composed x, NumberRepairStep[] changed, TaxItemStore store, VatEntryActor actor, CancellationToken ct)
    {
        KpirCounterparty Party(ContractorNumbers n) => new(x.Row.CountryCode, n.TaxId, n.VatEuId, null, null);
        var was = changed.ToDictionary(s => s.Source.Id, s => KpirEntryCalculator.TaxId(Party(s.Source.Now)));
        var (number, country) = (KpirEntryCalculator.TaxId(Party(x.Next)), KpirEntryCalculator.Country(Party(x.Next)));
        var count = 0;
        foreach (var part in was.Keys.Chunk(1000))
        {
            var main = (await (from d in db.Documents.AsNoTracking()
                               join k in db.DocumentKinds.AsNoTracking() on d.DocumentKindId equals k.Id
                               where part.Contains(d.Id) && k.Direction != DocumentDirection.Internal
                               select new
                               {
                                   d.Id,
                                   Party = (from p in db.DocumentParties
                                            join r in db.DocumentPartyRoles on p.PartyRoleId equals r.Id
                                            where p.DocumentId == d.Id && r.Code == (k.Direction == DocumentDirection.Purchase ? "Seller" : "Buyer")
                                            orderby p.Id
                                            select (int?)p.ContractorId).FirstOrDefault()
                               }).ToListAsync(ct)).Where(d => d.Party == x.Row.Id).Select(d => d.Id).ToArray();
            foreach (var entry in await db.KpirEntries.Where(e => main.Contains(e.DocumentId)).ToListAsync(ct))
            {
                if (entry.CounterpartyTaxId != was[entry.DocumentId] || entry.CounterpartyTaxId == number) continue;
                var before = KpirEntryService.Snapshot(entry);
                (entry.CounterpartyTaxId, entry.CounterpartyCountryCode) = (number, country);
                store.Audit("KpirEntry", entry.Id, actor, before, KpirEntryService.Snapshot(entry));
                count++;
            }
            foreach (var entry in await db.RevenueEntries.Where(e => e.DocumentId != null && main.Contains(e.DocumentId.Value)).ToListAsync(ct))
            {
                if (entry.CounterpartyTaxId != was[entry.DocumentId!.Value] || entry.CounterpartyTaxId == number) continue;
                var before = RevenueEntryService.Snapshot(entry);
                (entry.CounterpartyTaxId, entry.CounterpartyCountryCode) = (number, country);
                store.Audit("RevenueEntry", entry.Id, actor, before, RevenueEntryService.Snapshot(entry));
                count++;
            }
        }
        return count;
    }
}
