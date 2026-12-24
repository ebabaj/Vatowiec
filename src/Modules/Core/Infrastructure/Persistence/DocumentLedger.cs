using Microsoft.EntityFrameworkCore;
using Vatowiec.Core.Application;
using Vatowiec.Core.Domain;
using Vatowiec.SharedContracts;

namespace Vatowiec.Core.Infrastructure.Persistence;

// ADR-092 §9 pkt 1: księga (KPiR) i ewidencja przychodów zapisywane razem z dokumentem — w transakcji i pod blokadą „Kpir” wywołującego
// (DocumentWriter). Wyliczenia wyłącznie KpirEntryCalculator i RevenueEntryCalculator, zapis metodami usług księgi i ewidencji.
internal sealed class DocumentLedger(CompanyDbContext db, TimeProvider clock, TaxRuleBook rules)
{
    private readonly KpirEntryService _kpir = new(db, clock);
    private readonly RevenueEntryService _revenue = new(db, clock, rules);

    // Follows — wpis zgodny z wyliczeniem dla treści dokumentu z tej chwili; taki nadąża za dokumentem, inny zostaje bez zmian.
    internal sealed record LedgerState(KpirEntryDraft[] Kpir, RevenueEntryDraft[] Revenue, bool Follows, string[] Accepted, object? Calculated)
    {
        // Pozycje dokumentu i te z nich, które policzono stawką podstawową firmy, a użytkownik zatwierdził razem z zapisanym wpisem.
        public IReadOnlyList<KpirSourceLine> Lines { get; init; } = [];
        public IReadOnlyCollection<(int Line, decimal Rate)> Defaulted { get; init; } = [];
        public bool Empty => Kpir.Length == 0 && Revenue.Length == 0;
        public IEnumerable<int> Periods => Kpir.Select(x => x.Period).Concat(Revenue.Select(x => x.Period));
    }

    // Enter — użytkownik wybrał kategorię księgową albo wpisał dokument do ewidencji VAT; Cleared — usunął kategorię; VatRemoved — wycofał z ewidencji VAT.
    internal sealed record LedgerChoice(bool Enter = false, bool Cleared = false, bool VatRemoved = false);

    private static string Months(IEnumerable<int> periods) => string.Join(", ", periods.Distinct().Order().Select(ClosedPeriodAreas.Month));

    private static bool Same(KpirEntryDraft a, KpirEntryDraft b) => a with { Notes = null } == b with { Notes = null };

    private static bool Same(RevenueEntryDraft a, RevenueEntryDraft b) =>
        a with { Notes = null, EntryDate = null, Amounts = null } == b with { Notes = null, EntryDate = null, Amounts = null } &&
        (a.Amounts ?? []).ToHashSet().SetEquals(b.Amounts ?? []);

    private static bool Same(RevenueEntryDraft[] a, RevenueEntryDraft[] b)
    {
        static IEnumerable<RevenueEntryDraft> Order(RevenueEntryDraft[] list) => list.OrderBy(x => x.Period).ThenBy(x => x.RevenueDate);
        return a.Length == b.Length && Order(a).Zip(Order(b)).All(x => Same(x.First, x.Second));
    }

    internal async Task<LedgerState> State(int documentId, CancellationToken ct)
    {
        var kpir = await db.KpirEntries.AsNoTracking().Where(x => x.DocumentId == documentId).OrderBy(x => x.Id).ToListAsync(ct);
        var revenue = await db.RevenueEntries.AsNoTracking().Where(x => x.DocumentId == documentId).OrderBy(x => x.Id).ToListAsync(ct);
        KpirEntryDraft[] book = [.. kpir.Select(KpirEntryService.Draft)];
        RevenueEntryDraft[] records = [.. revenue.Select(RevenueEntryService.Draft)];
        if (kpir.Count == 0 && revenue.Count == 0) return new(book, records, true, [], null);
        var source = (await _kpir.Source(documentId, ct))!.Value.Source;
        if (kpir.Count > 0)
        {
            var result = KpirEntryCalculator.Propose(source, await _kpir.Context(ct));
            var calculated = Normal(result.Entries);
            return new(book, records, revenue.Count == 0 && kpir is [{ LegacyNumber: null }] && calculated is [{ } one] && Same(one, book[0]), result.Blocking, calculated);
        }
        var proposal = RevenueEntryCalculator.Propose(source, await _revenue.Context(ct));
        return new(book, records, revenue.All(x => x.LegacyNumber is null) && Same(proposal.Entries, records), proposal.Blocking, proposal.Entries)
        { Lines = source.Lines, Defaulted = proposal.Defaulted };
    }

    // Propozycja w postaci po zapisie (obcięte odstępy, kod kraju); bez daty nie da się jej zapisać.
    private static KpirEntryDraft[] Normal(KpirEntryDraft[] entries) =>
        [.. entries.Where(x => x.EventDate is not null).Select(x => KpirEntryService.Draft(KpirEntryService.Unsaved(x)))];

    /// <summary>Doprowadza księgę albo ewidencję przychodów do zapisanej właśnie treści dokumentu i ewidencji VAT.</summary>
    internal async Task Follow(int documentId, LedgerState before, LedgerChoice choice, List<string> messages, List<DocumentQuestion> questions, VatEntryActor actor, CancellationToken ct)
    {
        if (before.Empty)
        {
            if (choice.Enter) await Enter(documentId, messages, actor, ct);
            return;
        }
        var source = (await _kpir.Source(documentId, ct))!.Value.Source;
        var book = before.Kpir.Length > 0;
        var name = book ? "księdze" : "ewidencji przychodów";
        KpirEntryDraft[] kpir = [];
        RevenueEntryDraft[] revenue = [];
        string[] blocking;
        (int Line, decimal Rate)[] defaulted = [];
        if (book)
        {
            var result = KpirEntryCalculator.Propose(source, await _kpir.Context(ct));
            (kpir, blocking) = (Normal(result.Entries), result.Blocking);
        }
        else
        {
            var result = RevenueEntryCalculator.Propose(source, await _revenue.Context(ct));
            (revenue, blocking) = (result.Entries, result.Blocking);
            defaulted = DefaultRateConsent.Missing(before.Lines, before.Defaulted, source.Lines, result.Defaulted);
        }
        if (!before.Follows)
        {
            // Wpis poprawiony przez użytkownika (albo z importu) zostaje; mówimy o tym tylko wtedy, gdy zmiana dokumentu dotyczy księgi.
            var changed = book ? !((KpirEntryDraft[])before.Calculated!).SequenceEqual(kpir) : !Same((RevenueEntryDraft[])before.Calculated!, revenue);
            if (changed) messages.Add($"Wpis w {name} zostaje bez zmian, bo różni się od wyliczenia — sprawdź zakładkę „{(book ? "Księga" : "Ewidencja przychodów")}”.");
            return;
        }
        if (book ? kpir is [{ } only] && Same(only, before.Kpir[0]) : Same(revenue, before.Revenue)) return;
        var problem = blocking.FirstOrDefault(x => !before.Accepted.Contains(x));
        var empty = book ? kpir.Length != 1 : revenue.Length == 0;
        if (problem is not null || empty)
        {
            if (!choice.Cleared && !choice.VatRemoved)
            {
                questions.Add(new("ledger_left", $"Po tej zmianie nie da się wyliczyć wpisu w {name}: {(problem ?? "brak kwot").TrimEnd('.')}. Zapisać dokument, a wpis za {Months(before.Periods)} zostawić bez zmian?"));
                return;
            }
            if (choice.VatRemoved && !choice.Cleared)
                questions.Add(new("ledger_out", $"Bez ewidencji VAT nie da się wyliczyć kwoty wpisu w {name} — wpis za {Months(before.Periods)} zostanie wycofany. Zapisać?"));
            await EnsureOpen(before.Periods, ct);
            if (book) await _kpir.WithdrawDocument(documentId, actor, ct);
            else await _revenue.Replace(documentId, [], actor, ct);
            messages.Add(book ? $"Wycofano z księgi za {Months(before.Periods)}." : $"Wycofano z ewidencji przychodów za {Months(before.Periods)}.");
            return;
        }
        // Sam opis dokumentu nie może zatrzymać się na zamkniętym miesiącu księgi — wpis zostaje, jaki był.
        if (book && Same(kpir[0] with { Description = null }, before.Kpir[0] with { Description = null }) && await Closed(before.Periods, ct) is { } closed)
        {
            messages.Add($"Opis wpisu w księdze zostaje bez zmian. {closed}");
            return;
        }
        var periods = book ? kpir.Select(x => x.Period) : revenue.Select(x => x.Period);
        if (!before.Periods.ToHashSet().SetEquals(periods))
            questions.Add(new("ledger_period", $"Wpis w {name} przejdzie z {Months(before.Periods)} do {Months(periods)}. Zapisać?"));
        // ADR-085: stawkę podstawową zatwierdza użytkownik — także wtedy, gdy zmiana dokumentu dopiero teraz obejmuje nią kolejną pozycję.
        if (defaulted.Length > 0)
            questions.Add(new("ledger_rate", $"Pozycje bez stawki ryczałtu ({KpirEntryCalculator.Names(defaulted.Select(x => source.Lines[x.Line]))}) wejdą do ewidencji przychodów " +
                $"według stawki podstawowej firmy {RevenueRecordRules.RatesText(defaulted.Select(x => x.Rate))}. Zapisać?"));
        if (book) await _kpir.Overwrite(documentId, kpir[0], actor, ct);
        else
        {
            // Połączenie dat zostawia jeden wpis: uwagi i daty wpisu pozostałych wpisał użytkownik, więc nie znikają bez jego zgody.
            foreach (var lost in await _revenue.Replace(documentId, revenue, actor, ct))
                questions.Add(new("ledger_merged", $"Z ewidencji przychodów zniknie wpis z datą przychodu {lost.RevenueDate:dd.MM.yyyy}, bo dokument nie ma już osobnej kwoty z tej daty. " +
                    $"Data wpisu: {lost.EntryDate:dd.MM.yyyy}{(string.IsNullOrWhiteSpace(lost.Notes) ? "" : $", uwagi: „{lost.Notes}”")}. Jeśli są potrzebne, przenieś je najpierw do wpisu, który zostaje. Zapisać?"));
        }
        messages.Add(book ? $"Przeliczono wpis w księdze za {Months(periods)}." : $"Przeliczono wpis w ewidencji przychodów za {Months(periods)}.");
    }

    private Task<string?> Closed(IEnumerable<int> periods, CancellationToken ct) => ClosedPeriodGuard.Problem(db, ClosedPeriodAreas.Pit, periods, ct);

    private async Task EnsureOpen(IEnumerable<int> periods, CancellationToken ct)
    {
        if (await Closed(periods, ct) is { } closed) throw new VatEntryException(409, ClosedPeriodGuard.Code, closed);
    }

    // Nowy wpis: wszystkie pozycje mają kategorię, forma opodatkowania miesiąca jest ustalona i wyliczenie nie ma uwag. Przeszkoda nie
    // zatrzymuje zapisu dokumentu — program mówi, dlaczego wpis nie powstał.
    private async Task Enter(int documentId, List<string> messages, VatEntryActor actor, CancellationToken ct)
    {
        var (source, version) = (await _kpir.Source(documentId, ct))!.Value;
        if (source.Lines.Count == 0 || source.Lines.Any(x => x.CategoryId is null)) return;
        var date = source.Direction == DocumentDirection.Purchase ? source.ReceivedDate ?? source.IssueDate
            : new[] { source.SaleDate, source.IssueDate }.Where(x => x is not null).Min();
        if (date is not { } day) { messages.Add("Dokument nie trafił do księgi: uzupełnij datę wystawienia."); return; }
        var context = await _kpir.Context(ct);
        var form = context.IncomeTaxFormFor(day.Year * 100 + day.Month);
        var row = Convert.ToBase64String(version);
        if (form is null)
            messages.Add($"Dokument nie trafił do księgi: nie ustalono formy opodatkowania na {ClosedPeriodAreas.Month(day.Year * 100 + day.Month)} (Ustawienia firmy → Podatki).");
        else if (IncomeTaxForms.KeepsKpir(form))
        {
            var result = KpirEntryCalculator.Propose(source, context);
            if (result.Blocking.Length > 0 && source.DeductedVat is null && source.Direction == DocumentDirection.Purchase &&
                KpirEntryCalculator.Propose(source with { DeductedVat = 0m }, context).Blocking.Length == 0)
                messages.Add("Wpis do księgi powstanie po wybraniu rejestru VAT.");
            else if ((result.Blocking.FirstOrDefault() ?? await Closed(result.Entries.Select(x => x.Period), ct)) is { } problem)
                messages.Add("Dokument nie trafił do księgi. " + problem);
            else if (result.Entries.Length > 0)
            {
                await _kpir.Insert(documentId, row, result.Entries, actor, ct);
                messages.Add($"Wpisano do księgi za {Months(result.Entries.Select(x => x.Period))}.");
            }
        }
        else if (RevenueRecordRules.KeepsRecords(form) && source.Direction != DocumentDirection.Purchase)
        {
            var result = RevenueEntryCalculator.Propose(source, await _revenue.Context(ct));
            if ((result.Blocking.FirstOrDefault() ?? await Closed(result.Entries.Select(x => x.Period), ct)) is { } problem)
                messages.Add("Dokument nie trafił do ewidencji przychodów. " + problem);
            // ADR-085: stawkę podstawową firmy zatwierdza użytkownik, nie program.
            else if (result.DefaultRate is not null)
                messages.Add("Dokument nie trafił do ewidencji przychodów: kategoria nie ma stawki ryczałtu. Zatwierdź stawkę podstawową na zakładce „Ewidencja przychodów”.");
            else if (result.Entries.Length > 0)
            {
                await _revenue.Insert(documentId, row, result.Entries, actor, ct);
                messages.Add($"Wpisano do ewidencji przychodów za {Months(result.Entries.Select(x => x.Period))}.");
            }
        }
    }

    // Treść wpisów do skrótu zgody i porównań (bez identyfikatorów i wersji).
    internal async Task<object> Snapshot(int documentId, CancellationToken ct) => new
    {
        Kpir = (await db.KpirEntries.AsNoTracking().Where(x => x.DocumentId == documentId).OrderBy(x => x.Id).ToListAsync(ct)).Select(KpirEntryService.Draft).ToArray(),
        Revenue = (await db.RevenueEntries.AsNoTracking().Where(x => x.DocumentId == documentId).OrderBy(x => x.Id).ToListAsync(ct)).Select(RevenueEntryService.Draft).ToArray()
    };
}
