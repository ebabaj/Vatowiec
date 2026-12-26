using Microsoft.EntityFrameworkCore;
using Vatowiec.Core.Application;
using Vatowiec.Core.Domain;
using Vatowiec.SharedContracts;

namespace Vatowiec.Core.Infrastructure.Persistence;

// ADR-092 §4.2–§4.4: ewidencja VAT zapisywana razem z dokumentem — w transakcji i pod blokadą wywołującego (DocumentWriter).
// Wyliczenia wyłącznie VatEntryCalculator; tu tylko porównanie zapisanych wierszy z wyliczeniem i ich zastąpienie.
public sealed partial class VatEntryService
{
    // Follows — zapisane wiersze są zgodne z wyliczeniem dla treści dokumentu z tej chwili. Accepted — uwagi tego wyliczenia,
    // o których użytkownik już zdecydował, zapisując wiersze. Locked — powód, dla którego rejestru i miesiąca nie zmienia się w tabeli.
    internal sealed record DocumentState(VatEntrySource Source, List<StoredEntry> Entries, bool Follows, string[] Accepted, string? Locked);

    // SetRegister/SetPeriod — wybór użytkownika w komórce; bez niego wiersze tylko nadążają za dokumentem.
    internal sealed record DocumentChoice(bool SetRegister = false, int? RegisterId = null, bool SetPeriod = false, int? Period = null);

    // SentCheck — miesiące, w których zmieniły się wiersze trafiające do JPK.
    internal sealed record DocumentOutcome(HashSet<int> SentCheck, List<string> Messages, List<DocumentQuestion> Questions, bool Changed);

    private static string Month(int period) => ClosedPeriodAreas.Month(period);
    private static string Months(IEnumerable<int> periods) => string.Join(", ", periods.Distinct().Order().Select(Month));

    private static string? LockReason(List<StoredEntry> rows, string? main) => LockReason([.. rows.Select(x => x.Entry)], main);

    // Strona ewidencji pokazywana na liście dokumentów; dokument wewnętrzny — sprzedaż, a bez wierszy sprzedaży zakup.
    internal static string MainSide(string direction, List<VatRegisterEntry> rows) =>
        direction == DocumentDirection.Purchase || direction == DocumentDirection.Internal && rows.All(x => x.Register != VatRegisterKind.Sale)
            ? VatRegisterKind.Purchase : VatRegisterKind.Sale;

    internal static string? LockReason(List<VatRegisterEntry> rows, string? main)
    {
        const string tab = " Zmień ewidencję na zakładce „Rejestr VAT” dokumentu.";
        if (rows.Any(x => VatBadDebtCalculator.Kinds.Contains(x.EventKind))) return "Dokument ma w ewidencji ulgę na złe długi." + tab;
        if (rows.Any(x => x.ImportId is not null || x.EventKind == VatEntryEventKind.Imported || x.ExclusionReason == VatEntryExclusion.Archive))
            return "Wiersze ewidencji tego dokumentu pochodzą z importu." + tab;
        if (rows.Any(x => x.ManualChangedAtUtc is not null)) return "Kwoty wiersza ewidencji poprawiono ręcznie." + tab;
        if (rows.Any(x => x.ExclusionReason == VatEntryExclusion.Manual)) return "Wiersz ewidencji wyłączono z JPK ręcznie." + tab;
        if (rows.Where(x => x.Register == main).Select(x => x.VatRegisterId).Distinct().Count() > 1) return "Dokument jest w kilku rejestrach VAT." + tab;
        return null;
    }

    // Strona, której dotyczy wybór w komórce: sprzedaż albo zakup; dokument wewnętrzny — z wierszy, a bez nich z rodzaju dokumentu.
    private static string? Main(VatEntrySource source, List<StoredEntry> rows) => source.Direction switch
    {
        DocumentDirection.Sale => VatRegisterKind.Sale,
        DocumentDirection.Purchase => VatRegisterKind.Purchase,
        _ => rows.Count > 0 ? (rows.Any(x => x.Entry.Register == VatRegisterKind.Sale) ? VatRegisterKind.Sale : VatRegisterKind.Purchase)
            : source.DefaultSaleRegisterId is not null ? VatRegisterKind.Sale : source.DefaultPurchaseRegisterId is not null ? VatRegisterKind.Purchase : null
    };

    // Dokument wewnętrzny liczy się po stronie rejestru, który wybrał użytkownik.
    private static VatEntrySource ForSide(VatEntrySource source, string? main, int register) => source.Direction != DocumentDirection.Internal ? source
        : main == VatRegisterKind.Sale ? source with { DefaultSaleRegisterId = register } : source with { DefaultSaleRegisterId = null, DefaultPurchaseRegisterId = register };

    // Wybory, z którymi powstały zapisane wiersze: rejestry i daty pozycji inne niż na dokumencie.
    private static VatEntryProposalRequest StoredChoice(VatEntrySource source, List<StoredEntry> rows)
    {
        int? Register(string side) => rows.Where(x => x.Entry.Register == side).Select(x => (int?)x.Entry.VatRegisterId).FirstOrDefault();
        var dates = new List<VatEntryLineDate>();
        if (source.Direction != DocumentDirection.Purchase && !source.IsCorrection)
            foreach (var row in rows.Where(x => x.Entry.Register == VatRegisterKind.Sale && x.Entry.SaleDate is not null))
                foreach (var ordinal in VatEntryRules.Match([.. row.Lines.Select(Stored)], source.Lines).OfType<int>())
                    if ((source.Lines[ordinal - 1].SaleDate ?? source.SaleDate ?? source.IssueDate) != row.Entry.SaleDate)
                        dates.Add(new(ordinal, row.Entry.SaleDate!.Value));
        return new(Register(VatRegisterKind.Sale), Register(VatRegisterKind.Purchase), dates.Count == 0 ? null : [.. dates]);
    }

    private static VatEntryProposalRequest WithPeriods(VatEntryProposalRequest choice, List<StoredEntry> rows)
    {
        int? Single(string side) => rows.Where(x => x.Entry.Register == side).Select(x => x.Entry.Period).Distinct().ToList() is { Count: 1 } one ? one[0] : null;
        return choice with { SalePeriod = Single(VatRegisterKind.Sale), PurchasePeriod = Single(VatRegisterKind.Purchase) };
    }

    private static IEnumerable<VatEntryBaseItem> Bases(StoredEntry x) => x.Bases.Select(b => new VatEntryBaseItem(b.VatCategoryId, b.VatRateId, b.NetAmount, b.VatAmount));

    private static bool SameSet<T>(IEnumerable<T> a, IEnumerable<T> b) => a.ToHashSet() is var x && b.ToHashSet() is var y && x.SetEquals(y);

    private static bool SameAmounts(VatEntryDraft draft, StoredEntry row) =>
        SameSet(draft.Amounts, row.Amounts.Select(a => new VatRegisterAmountItem(a.Field, a.Amount))) && SameSet(draft.Markers, row.Markers) &&
        SameSet(draft.Bases, Bases(row)) && draft.ExportToJpk == row.Entry.ExportToJpk && draft.ExclusionReason == row.Entry.ExclusionReason;

    private static bool Same(VatEntryDraft draft, StoredEntry row) => SameAmounts(draft, row) && draft.Period == row.Entry.Period &&
        draft.VatRegisterId == row.Entry.VatRegisterId && draft.SaleDate == row.Entry.SaleDate && draft.IssueDate == row.Entry.IssueDate &&
        draft.ReceivedDate == row.Entry.ReceivedDate && (draft.EventKind ?? VatEntryEventKind.Regular) == row.Entry.EventKind &&
        draft.DeductionPercent == row.Entry.DeductionPercent && draft.ProportionYear == row.Entry.ProportionYear &&
        draft.ProportionPercent == row.Entry.ProportionPercent && draft.ReduceNetAmount == row.Entry.ReduceNetAmount &&
        draft.ExchangeRate == row.Entry.ExchangeRate && draft.MarginPurchaseValue == row.Entry.MarginPurchaseValue &&
        SameSet(draft.Lines.Select(l => (l.Ordinal, l.NetAmount, l.VatAmount, l.VatCategoryId, l.VatRateId)),
            row.Lines.Select(l => (l.Ordinal, l.NetAmount, l.VatAmount, l.VatCategoryId, l.VatRateId)));

    // Wiersz ↔ wyliczenie: ta sama strona i data części; jedyny pozostały wiersz strony odpowiada jedynemu pozostałemu wyliczeniu.
    private static List<(StoredEntry? Row, VatEntryDraft? Draft)> Pair(List<StoredEntry> rows, VatEntryDraft[] drafts)
    {
        var result = new List<(StoredEntry?, VatEntryDraft?)>();
        foreach (var side in new[] { VatRegisterKind.Sale, VatRegisterKind.Purchase })
        {
            var left = rows.Where(x => x.Entry.Register == side).ToList();
            var open = new List<VatEntryDraft>();
            foreach (var draft in drafts.Where(x => x.Register == side))
                if (left.FirstOrDefault(x => x.Entry.SaleDate == draft.SaleDate) is { } same) { left.Remove(same); result.Add((same, draft)); }
                else open.Add(draft);
            if (left.Count == 1 && open.Count == 1) result.Add((left[0], open[0]));
            else { result.AddRange(left.Select(x => ((StoredEntry?)x, (VatEntryDraft?)null))); result.AddRange(open.Select(x => ((StoredEntry?)null, (VatEntryDraft?)x))); }
        }
        return result;
    }

    // Czy ewidencja zapisanego dokumentu różni się od niego — do porównania z listą (test zgodności obu zapisów reguły).
    public async Task<bool> Differs(int documentId, CancellationToken ct) =>
        await Source(documentId, ct) is { } found && Differs(found.Source, await Stored(documentId, ct));

    // Ta sama reguła co znak „ewidencja różni się od dokumentu” na liście (DocumentTableQuery): daty wiersza oraz kategorie, stawki i kwoty
    // objętych części stopki. Część jeszcze nieujęta (stopka bez wiersza) nie jest różnicą.
    private static bool Differs(VatEntrySource source, List<StoredEntry> rows)
    {
        var own = rows.Where(x => x.Entry.ImportId is null && x.Entry.EventKind is VatEntryEventKind.Regular or VatEntryEventKind.Correction &&
            x.Entry.ExclusionReason != VatEntryExclusion.Archive).ToList();
        if (own.Any(x => x.Entry.IssueDate != source.IssueDate || x.Entry.ReceivedDate != source.ReceivedDate)) return true;
        return own.SelectMany(x => x.Bases.Select(b => (x.Entry.Register, b.VatCategoryId, b.VatRateId, b.NetAmount, b.VatAmount)))
            .GroupBy(x => (x.Register, x.VatCategoryId, x.VatRateId)).Any(g =>
            {
                var part = source.Summaries.Where(s => s.CategoryId == g.Key.VatCategoryId && s.RateId == g.Key.VatRateId).ToList();
                // Grupa bez kwot w stopce jest liczona z pozycji (VatEntryCalculator) — wystarczy, że pozycje ją mają.
                if (part.Count == 0) return source.Lines.All(l => l.CategoryId != g.Key.VatCategoryId || l.RateId != g.Key.VatRateId);
                return part.All(x => x.Net is not null) && part.Sum(x => x.Net) != g.Sum(x => x.NetAmount) ||
                    part.All(x => x.Vat is not null) && part.Sum(x => x.Vat) != g.Sum(x => x.VatAmount);
            });
    }

    // Rejestry i miesiące strony pokazywanej w komórkach listy — postać kanoniczna (DocumentFields).
    internal static (string? Register, string? Period) Shown(DocumentState state)
    {
        var main = Main(state.Source, state.Entries);
        var own = state.Entries.Where(x => x.Entry.Register == main).ToList();
        return (DocumentFieldEdits.Join(own.Select(x => (int?)x.Entry.VatRegisterId)), DocumentFieldEdits.Join(own.Select(x => (int?)x.Entry.Period)));
    }

    internal static IEnumerable<int> Exported(DocumentState state) => state.Entries.Where(x => x.Entry.ExportToJpk).Select(x => x.Entry.Period);

    // Treść wierszy do skrótu zgody (identyfikatory nowych wierszy różnią się po każdym cofnięciu transakcji).
    internal async Task<object> Snapshot(int documentId, CancellationToken ct) =>
        (await Read(documentId, ct)).Entries.Select(x => Snapshot(x with { Id = 0, DocumentId = 0, RelatedEntryId = null })).Order(StringComparer.Ordinal).ToArray();

    internal async Task<DocumentState> State(int documentId, CancellationToken ct)
    {
        var source = (await Source(documentId, ct) ?? throw Error(404, "document_not_found", "Nie znaleziono dokumentu.")).Source;
        var rows = await Stored(documentId, ct);
        if (rows.Count == 0) return new(source, rows, true, [], null);
        var main = Main(source, rows);
        if (LockReason(rows, main) is { } locked) return new(source, rows, false, [], locked);
        // Wiersze tylko po drugiej stronie (np. sam VAT należny nabycia) — nie ma czego porównać z wyborem rejestru.
        if (rows.FirstOrDefault(x => x.Entry.Register == main) is not { } own) return new(source, rows, false, [], null);
        var calculation = VatEntryCalculator.Propose(ForSide(source, main, own.Entry.VatRegisterId),
            await Context(source, [], ct), StoredChoice(source, rows));
        var follows = calculation.Entries.Length == rows.Count && Pair(rows, calculation.Entries).All(x => x is { Row: { } r, Draft: { } d } && Same(d, r));
        return new(source, rows, follows, calculation.Blocking, null);
    }

    /// <summary>Doprowadza ewidencję do zapisanej właśnie treści dokumentu i wyboru użytkownika. Pytania zwraca — decyduje wywołujący.</summary>
    internal async Task<DocumentOutcome> Follow(int documentId, DocumentState before, DocumentChoice choice, VatEntryActor actor, CancellationToken ct)
    {
        var outcome = new DocumentOutcome([], [], [], false);
        var source = (await Source(documentId, ct))!.Value.Source;
        var rows = before.Entries;
        if (choice.SetRegister && choice.RegisterId is null) return await Leave(source, rows, before.Locked, outcome, actor, ct);
        if ((choice.SetRegister || choice.SetPeriod) && before.Locked is { } locked) throw Error(409, "vat_entry_locked", locked);
        if (choice.SetPeriod && !choice.SetRegister && rows.Count == 0) throw Error(409, "vat_register_required", "Dokument nie jest w ewidencji VAT — najpierw wybierz rejestr VAT.");
        if (choice.SetPeriod && (choice.Period is not { } wanted || !VatEntryRules.ValidPeriod(wanted)))
            throw new VatEntryException(400, "validation_failed", "Miesiąc w postaci RRRRMM.", new() { ["Period"] = ["Miesiąc w postaci RRRRMM."] });
        if (!choice.SetRegister && rows.Count == 0) return outcome;
        VatEntryDraft[] drafts;
        if (choice.SetRegister) drafts = await Chosen(source, before, choice, outcome, ct);
        else if (!before.Follows || source.Direction != before.Source.Direction)
        {
            // Wiersze poprawione przez użytkownika zostają (§4.3); samą zmianę miesiąca robi niżej.
            if (Differs(source, rows) && !Differs(before.Source, rows))
                outcome.Messages.Add("Ewidencja VAT zostaje bez zmian i różni się od dokumentu — sprawdź zakładkę „Rejestr VAT”.");
            else if (source.DocumentRate != before.Source.DocumentRate)
                outcome.Messages.Add("Ewidencja VAT zostaje z dotychczasowymi kwotami w złotych, bo różni się od wyliczenia — sprawdź zakładkę „Rejestr VAT”.");
            drafts = [];
            if (!choice.SetPeriod) return outcome;
        }
        else if (await Recalculated(source, before, outcome, ct) is { } calculated) drafts = calculated;
        else return outcome;
        var pairs = drafts.Length == 0 && rows.Count > 0 && !choice.SetRegister && !before.Follows
            ? [.. rows.Select(x => ((StoredEntry?)x, (VatEntryDraft?)null))] : Pair(rows, drafts);
        var keep = drafts.Length == 0 && choice.SetPeriod && !before.Follows;
        if (choice.SetPeriod) CheckPeriodChoice(source, rows, drafts, choice.Period!.Value);
        return await Write(source, pairs, keep, choice, outcome, actor, ct);
    }

    // „Poza ewidencją”: wszystkie wiersze dokumentu; ślad zostaje w historii.
    private async Task<DocumentOutcome> Leave(VatEntrySource source, List<StoredEntry> rows, string? locked, DocumentOutcome outcome, VatEntryActor actor, CancellationToken ct)
    {
        if (rows.Count == 0) return outcome;
        if (locked is not null) throw Error(409, "vat_entry_locked", locked);
        await EnsureOpen(rows.Select(x => x.Entry.Period), ct);
        var items = (await Read(source, ct)).Entries;
        foreach (var row in rows)
        {
            if (row.Entry.ExportToJpk) outcome.SentCheck.Add(row.Entry.Period);
            await Remove(await db.VatRegisterEntries.SingleAsync(x => x.Id == row.Entry.Id, ct), items.Single(x => x.Id == row.Entry.Id), actor, ct);
        }
        outcome.Messages.Add($"Wycofano z ewidencji VAT za {Months(rows.Select(x => x.Entry.Period))}.");
        return outcome with { Changed = true };
    }

    // Wybór rejestru: nowy wpis albo przeliczenie. Miesiąc zapisanych wierszy zostaje; uwagi, o których użytkownik już zdecydował, nie wstrzymują.
    private async Task<VatEntryDraft[]> Chosen(VatEntrySource source, DocumentState before, DocumentChoice choice, DocumentOutcome outcome, CancellationToken ct)
    {
        var rows = before.Entries;
        var registers = await Registers(ct);
        if (!registers.TryGetValue(choice.RegisterId!.Value, out var register)) throw Error(400, "validation_failed", "Nie ma takiego rejestru VAT.");
        var main = Main(source, rows) ?? register.Kind;
        if (register.Kind != main)
            throw Error(400, "validation_failed", main == VatRegisterKind.Sale ? "Wybierz rejestr sprzedaży." : "Wybierz rejestr zakupu.");
        var sided = ForSide(source, main, register.Id);
        var context = await Context(sided, [], ct);
        var stored = WithPeriods(StoredChoice(source, rows), rows);
        var accepted = new HashSet<string>();
        if (rows.Count > 0)
        {
            var own = VatEntryCalculator.Propose(sided, context, stored);
            accepted.UnionWith(own.Blocking);
            var amounts = own.Entries.Length == rows.Count && Pair(rows, own.Entries).All(x => x is { Row: { } r, Draft: { } d } && SameAmounts(d, r));
            // Kryterium ADR-092: kwot poprawionych ręcznie nie zmienia żadna ścieżka. Dokument zmieniony po wpisie — użytkownik potwierdza przeliczenie.
            if (!amounts && !Differs(source, rows))
                throw Error(409, "vat_entry_locked", "Kwoty albo oznaczenia wiersza ewidencji różnią się od wyliczenia (poprawione ręcznie albo zmieniono ustawienia). Zmień ewidencję na zakładce „Rejestr VAT” dokumentu.");
            if (!amounts) outcome.Questions.Add(new("vat_recalculated", "Dokument zmienił się po wpisie do ewidencji VAT. Kwoty wierszy zostaną wyliczone od nowa z obecnej treści dokumentu. Przeliczyć?"));
        }
        var request = main == VatRegisterKind.Sale ? stored with { SaleRegisterId = register.Id } : stored with { PurchaseRegisterId = register.Id };
        if (choice.SetPeriod) request = main == VatRegisterKind.Sale ? request with { SalePeriod = choice.Period } : request with { PurchasePeriod = choice.Period };
        var result = VatEntryCalculator.Propose(sided, context, request);
        var window = choice.SetPeriod ? WindowWarnings(sided, choice.Period!.Value, context.JpkVatForm) : [];
        var blocking = result.Blocking.Where(x => !accepted.Contains(x) && !window.Contains(x)).ToList();
        if (blocking.Count > 0) throw Error(409, "vat_entry_blocked", string.Join(" ", blocking));
        if (result.Entries.Length == 0) throw Error(409, "vat_entry_blocked", result.Warnings.FirstOrDefault() ?? "Dokument nie ma kwot do ewidencji VAT.");
        outcome.Messages.AddRange(window);
        return result.Entries;
    }

    private static List<string> WindowWarnings(VatEntrySource source, int period, string? form)
    {
        var list = new List<string>();
        if (source.Direction == DocumentDirection.Purchase && VatEntryCalculator.DeductionPeriod(source) is { } right)
            VatEntryCalculator.DeductionWindow(right, period, form, list.Add);
        return list;
    }

    // Zmiana dokumentu, którego wiersze są zgodne z wyliczeniem. Null — wiersze zostają (pytanie już dodane).
    private async Task<VatEntryDraft[]?> Recalculated(VatEntrySource source, DocumentState before, DocumentOutcome outcome, CancellationToken ct)
    {
        var rows = before.Entries;
        var choice = StoredChoice(before.Source, rows);
        var main = Main(source, rows);
        // Daty nadane pozycjom przez użytkownika wskazują miejsce pozycji — po dodaniu albo usunięciu pozycji nie wiadomo, której dotyczą.
        // Zapis dokumentu układa pozycje według numeru, więc daty idą za pozycją na jej nowe miejsce.
        var order = before.Source.Lines.OrderBy(x => x.LineNumber ?? int.MinValue).ThenBy(x => x.Ordinal).ToList();
        var lost = choice.LineDates is not null && !order.Select(x => (x.LineNumber, x.LineUid, x.Name)).SequenceEqual(source.Lines.Select(x => (x.LineNumber, x.LineUid, x.Name)));
        if (choice.LineDates is { } dates && !lost)
            choice = choice with { LineDates = [.. dates.Select(d => d with { Ordinal = order.FindIndex(x => x.Ordinal == d.Ordinal) + 1 })] };
        var result = VatEntryCalculator.Propose(ForSide(source, main, rows.First(x => x.Entry.Register == main).Entry.VatRegisterId), await Context(source, [], ct), choice);
        var reason = lost ? "daty nadane pozycjom w ewidencji nie pasują do nowej listy pozycji" : result.Blocking.FirstOrDefault(x => !before.Accepted.Contains(x));
        if (reason is not null)
        {
            outcome.Questions.Add(new("vat_left", $"Po tej zmianie nie da się wyliczyć ewidencji VAT: {reason.TrimEnd('.')}. " +
                "Zapisać dokument, a wiersze ewidencji zostawić bez zmian? Dokument dostanie znak „ewidencja różni się od dokumentu”."));
            return null;
        }
        if (result.Entries.Length == 0)
            outcome.Questions.Add(new("vat_out", $"Po tej zmianie dokument nie ma kwot do ewidencji VAT — wiersze za {Months(rows.Select(x => x.Entry.Period))} zostaną wycofane. Zapisać?"));
        else
        {
            var moved = Pair(rows, result.Entries).Where(x => x is { Row: { } r, Draft: { } d } && r.Entry.Period != d.Period).ToList();
            if (moved.Count > 0)
                outcome.Questions.Add(new("vat_period", $"Ewidencja VAT dokumentu przejdzie z {Months(moved.Select(x => x.Row!.Entry.Period))} do {Months(moved.Select(x => x.Draft!.Period))}. Zapisać?"));
        }
        return result.Entries;
    }

    private static void CheckPeriodChoice(VatEntrySource source, List<StoredEntry> rows, VatEntryDraft[] drafts, int period)
    {
        var main = Main(source, rows);
        if (rows.Where(x => x.Entry.Register == main).Select(x => x.Entry.Period).Distinct().Count() > 1 && drafts.Where(x => x.Register == main).Select(x => x.Period).Distinct().Count() != 1)
            throw Error(409, "vat_entry_locked", "Dokument jest w ewidencji VAT w kilku miesiącach. Zmień miesiące na zakładce „Rejestr VAT” dokumentu.");
        foreach (var amount in rows.SelectMany(x => x.Amounts).Select(x => x.Field).Distinct())
            if (JpkV7Fields.MissingField(amount, period) is { } missing) throw Error(400, "validation_failed", missing);
    }

    private async Task<DocumentOutcome> Write(VatEntrySource source, List<(StoredEntry? Row, VatEntryDraft? Draft)> pairs, bool keep, DocumentChoice choice,
        DocumentOutcome outcome, VatEntryActor actor, CancellationToken ct)
    {
        var rows = pairs.Select(x => x.Row).OfType<StoredEntry>().ToList();
        var main = Main(source, rows) ?? pairs.Select(x => x.Draft?.Register).FirstOrDefault(x => x is not null);
        var mainPeriods = rows.Where(x => x.Entry.Register == main).Select(x => x.Entry.Period).ToHashSet();
        // Miesiąc: wybrany; przy zmianie rejestru — dotychczasowy; inaczej z wyliczenia. Drugi wiersz nabycia (VAT należny) idzie razem, gdy był w tym samym miesiącu.
        int Target(StoredEntry? row, VatEntryDraft? draft)
        {
            var side = row?.Entry.Register ?? draft!.Register;
            if (choice.SetPeriod && (side == main || row is not null && mainPeriods.Contains(row.Entry.Period))) return choice.Period!.Value;
            return row is not null && (choice.SetRegister || draft is null) ? row.Entry.Period : draft!.Period;
        }
        var work = new List<(StoredEntry? Row, VatEntryDraft? Draft)>();
        foreach (var (row, draft) in pairs)
        {
            if (keep) { if (Target(row, null) != row!.Entry.Period) work.Add((row, null)); continue; }
            var target = draft is null ? null : draft with { Period = Target(row, draft), Notes = row?.Entry.Notes, MarginNote = row?.Entry.MarginNote ?? draft.MarginNote };
            if (row is null || target is null || !Same(target, row)) work.Add((row, target));
        }
        if (work.Count == 0) return outcome;
        var registers = await Registers(ct);
        foreach (var draft in work.Select(x => x.Draft).OfType<VatEntryDraft>())
            if (VatEntryRules.Validate(draft, registers.GetValueOrDefault(draft.VatRegisterId)) is { Count: > 0 } errors)
                throw new VatEntryException(400, "validation_failed", errors.Values.First()[0], errors);
        int New(StoredEntry? row, VatEntryDraft? draft) => draft?.Period ?? (keep ? choice.Period!.Value : row!.Entry.Period);
        await EnsureOpen(work.SelectMany(x => new[] { x.Row?.Entry.Period, New(x.Row, x.Draft) }).OfType<int>(), ct);
        foreach (var (row, draft) in work)
        {
            if (row?.Entry.ExportToJpk == true) outcome.SentCheck.Add(row.Entry.Period);
            if (draft?.ExportToJpk ?? (keep && row!.Entry.ExportToJpk)) outcome.SentCheck.Add(New(row, draft));
        }
        var before = (await Read(source, ct)).Entries.ToDictionary(x => x.Id);
        var updated = new List<int>();
        foreach (var (row, draft) in work.Where(x => x.Row is not null))
        {
            var entry = await db.VatRegisterEntries.SingleAsync(x => x.Id == row!.Entry.Id, ct);
            if (draft is null && !keep) { await Remove(entry, before[entry.Id], actor, ct); continue; }
            entry.Period = New(row, draft);
            db.Entry(entry).Property(x => x.UpdatedAtUtc).IsModified = true;
            if (draft is not null)
            {
                entry.VatRegisterId = draft.VatRegisterId;
                entry.SaleDate = draft.SaleDate;
                entry.IssueDate = draft.IssueDate;
                entry.ReceivedDate = draft.ReceivedDate;
                entry.EventKind = draft.EventKind ?? VatEntryEventKind.Regular;
                entry.ExportToJpk = draft.ExportToJpk;
                entry.ExclusionReason = draft.ExclusionReason;
                entry.DeductionPercent = draft.DeductionPercent;
                entry.ProportionYear = draft.ProportionYear;
                entry.ProportionPercent = draft.ProportionPercent;
                entry.ReduceNetAmount = draft.ReduceNetAmount;
                entry.ExchangeRate = draft.ExchangeRate;
                await DeleteCalculated(entry.Id, ct);
                AddChildren(entry.Id, draft.Amounts, draft.Markers, draft.Bases, draft.Lines);
            }
            await db.SaveChangesAsync(ct);
            updated.Add(entry.Id);
        }
        var added = work.Where(x => x.Row is null).Select(x => x.Draft!).ToArray();
        var created = added.Length == 0 ? [] : await Insert(source, added, ct);
        var after = await Read(source, ct);
        AuditCreated(created, after, actor);
        foreach (var id in updated)
            db.DocumentChanges.Add(new DocumentChange("VatRegisterEntry", id, actor.Id, actor.Issuer, actor.Name, clock.GetUtcNow(), actor.CorrelationId,
                Snapshot(before[id]), Snapshot(after.Entries.Single(x => x.Id == id))));
        await db.SaveChangesAsync(ct);
        var months = Months(after.Entries.Select(x => x.Period));
        outcome.Messages.Insert(0, rows.Count == 0 ? $"Wpisano do ewidencji VAT za {months}."
            : after.Entries.Length == 0 ? "Wycofano z ewidencji VAT."
            : keep || choice is { SetPeriod: true, SetRegister: false } ? $"Miesiąc ewidencji VAT: {months}." : $"Przeliczono ewidencję VAT za {months}.");
        return outcome with { Changed = true };
    }
}
