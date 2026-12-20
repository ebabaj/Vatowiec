using Vatowiec.Core.Domain;
using Vatowiec.SharedContracts;

namespace Vatowiec.Core.Application.Legacy;

// Dokument, który już jest w Vatowcu. Number — znormalizowany (wielkie litery, bez spacji), Contractors — strony i autor, Sides — strony z wierszami ewidencji VAT.
public sealed record LegacyKnownDocument(int Id, string Direction, string? Number, DateOnly? IssueDate, string? KsefNumber, IReadOnlySet<int> Contractors, IReadOnlySet<string> Sides);

// Dokument przeniesiony wcześniej. IsChangedHere — po przeniesieniu zmieniono go albo jego ewidencję w Vatowcu, Periods — miesiące jego wierszy ewidencji.
public sealed record LegacyMovedDocument(string Key, int DocumentId, string Hash, bool IsCreated, bool IsChangedHere, IReadOnlyList<int> Periods, bool IsDeletedHere = false);

// Source = null — rekordu nie ma już w starym programie.
public sealed record LegacyDocumentPlan(string Key, LegacyDocument? Source, string State, LegacyDocumentChoice? Choice, LegacyDocumentChoice? Proposal, LegacyDocumentChoice[] Options,
    string? Remark, bool IsDecided, int? DocumentId);

// ADR-080 §4.5 i §4.9: co zrobić z każdym dokumentem starego programu. Bez EF. Do decyzji trafia dokument, który wygląda na obecny już w Vatowcu, i dokument
// zmieniony w obu programach; reszta jest gotowa albo czeka na słowniki, kontrahenta, otwarcie miesiąca VAT.
public static class LegacyDocumentPlanner
{
    private sealed class Item(LegacyDocument source)
    {
        public LegacyDocument Source => source;
        public LegacyMovedDocument? Moved;
        public LegacyDocumentChoice? Choice, Proposal;
        public LegacyDocumentChoice[] Options = [];
        public string State = LegacyDocumentStates.Ready;
        public bool IsDecided, CanSkip;
        public readonly List<string> Reasons = [];
        public bool IsStopped => State is LegacyDocumentStates.Decision or LegacyDocumentStates.Waiting or LegacyDocumentStates.Changed;
    }

    public static string Normalize(string? number) => new([.. (number ?? "").Where(c => !char.IsWhiteSpace(c)).Select(char.ToUpperInvariant)]);

    public static LegacyDocumentPlan[] Plan(LegacyDocument[] sources, LegacyKnownDocument[] known, LegacyMovedDocument[] moved, IReadOnlyDictionary<string, LegacyDocumentChoice> decisions,
        IReadOnlySet<int> closedPeriods, int? startYear)
    {
        var items = sources.Select(x => new Item(x)).ToArray();
        var byKey = items.ToDictionary(x => x.Source.Key, StringComparer.Ordinal);
        var byId = known.ToDictionary(x => x.Id);
        foreach (var row in moved) if (byKey.TryGetValue(row.Key, out var item)) item.Moved = row;
        var taken = moved.Select(x => x.DocumentId).ToHashSet();
        var free = known.Where(x => !taken.Contains(x.Id)).ToArray();
        var numbers = free.Where(x => x.Number is { Length: > 0 }).ToLookup(x => x.Number!, StringComparer.Ordinal);
        var ksef = free.Where(x => x.KsefNumber is not null).ToLookup(x => x.KsefNumber!, StringComparer.Ordinal);

        // Dokument tylko w starym programie: przeniesionego nie da się już pominąć, a bez numeru wewnętrznego nie ma do czego zapisać decyzji.
        foreach (var item in items.Where(x => x.Source.Key.Length > 0 && x.Moved is null or { IsDeletedHere: true })) item.CanSkip = true;
        foreach (var item in items) First(item, numbers, ksef, byId, decisions.GetValueOrDefault(item.Source.Key), startYear);
        // Dwa dokumenty starego programu nie mogą zostać jednym dokumentem Vatowca.
        foreach (var group in items.Where(x => x.Choice?.Action == LegacyDocumentActions.Link).GroupBy(x => x.Choice!.DocumentId).Where(g => g.Count() > 1))
            foreach (var item in group) Ask(item, $"Ten sam dokument Vatowca wskazuje kilka dokumentów starego programu ({string.Join(", ", group.Select(x => x.Source.Key).Take(5))}).", null);
        foreach (var item in items.Where(x => x.State == LegacyDocumentStates.Ready))
            if (Periods(item, byId).Order().Where(closedPeriods.Contains).Cast<int?>().FirstOrDefault() is { } closed)
                Wait(item, $"Miesiąc VAT {closed % 100:00}.{closed / 100} jest zamknięty — otwórz go na czas importu.");
        // Korekta czeka na dokument, którego dotyczy — inaczej nie byłaby z nim powiązana.
        for (var again = true; again;)
        {
            again = false;
            foreach (var item in items.Where(x => x.State == LegacyDocumentStates.Ready && x.Source.CorrectedKey is not null))
                if (byKey.TryGetValue(item.Source.CorrectedKey!, out var original) && original.Moved is null && original.IsStopped)
                { Wait(item, $"Czeka na dokument {original.Source.Key}, którego dotyczy."); again = true; }
        }
        foreach (var item in items.Where(x => x.State == LegacyDocumentStates.Ready && x.Source.CorrectedKey is { } key && byKey.TryGetValue(key, out var original) && original.State == LegacyDocumentStates.Skipped))
            item.Reasons.Add($"Dokumentu {item.Source.CorrectedKey}, którego dotyczy, nie przenosimy — zostanie sam jego numer i data.");
        return [.. items.Select(x => new LegacyDocumentPlan(x.Source.Key, x.Source, x.State, x.State is LegacyDocumentStates.Ready or LegacyDocumentStates.Skipped ? x.Choice : null, x.Proposal, x.Options, Remark(x), x.IsDecided, x.Moved?.DocumentId)),
            .. moved.Where(x => !byKey.ContainsKey(x.Key)).OrderBy(x => x.Key, StringComparer.Ordinal)
                .Select(x => new LegacyDocumentPlan(x.Key, null, LegacyDocumentStates.Missing, null, null, [], "Dokumentu nie ma już w starym programie. Import niczego nie usuwa — sprawdź go w Vatowcu.", false, x.DocumentId))];
    }

    // Porcja do przeniesienia: najstarsze dokumenty, a dokument korygowany zawsze przed korektą.
    public static LegacyDocumentPlan[] Portion(IEnumerable<LegacyDocumentPlan> plans, int limit)
    {
        var ready = plans.Where(x => x.State == LegacyDocumentStates.Ready).ToDictionary(x => x.Key, StringComparer.Ordinal);
        var result = new List<LegacyDocumentPlan>();
        var seen = new HashSet<string>(StringComparer.Ordinal);
        void Add(LegacyDocumentPlan plan)
        {
            if (!seen.Add(plan.Key)) return;
            if (plan.Source!.CorrectedKey is { } key && ready.TryGetValue(key, out var original)) Add(original);
            result.Add(plan);
        }
        foreach (var plan in ready.Values.OrderBy(x => x.Source!.Date).ThenBy(x => x.Key, StringComparer.Ordinal))
        {
            if (result.Count >= limit) break;
            Add(plan);
        }
        return [.. result];
    }

    private static void First(Item item, ILookup<string, LegacyKnownDocument> numbers, ILookup<string, LegacyKnownDocument> ksef, Dictionary<int, LegacyKnownDocument> byId, LegacyDocumentChoice? decision, int? startYear)
    {
        var source = item.Source;
        LegacyDocumentChoice[] skip = item.CanSkip ? [new(LegacyDocumentActions.Skip)] : [];
        if (item.CanSkip && !(item.Moved is null && source.Year < startYear) && decision?.Action == LegacyDocumentActions.Skip)
        {
            (item.Options, item.Choice, item.IsDecided, item.State) = (skip, decision, true, LegacyDocumentStates.Skipped);
            return;
        }
        item.Options = skip;
        if (item.Moved is { IsDeletedHere: true })
        {
            if (source.Waits.Length > 0) { Wait(item, [.. source.Waits]); return; }
            item.Options = [new(LegacyDocumentActions.Create), .. skip];
            if (!Decided(item, decision)) Ask(item, "Dokument usunięto w Vatowcu po przeniesieniu. Wybierz „Nowy dokument”, gdy ma wrócić, albo „Nie przenoś”.", null);
            return;
        }
        if (item.Moved is { } link)
        {
            if (link.Hash == Convert.ToHexString(source.Hash)) { item.State = LegacyDocumentStates.Moved; return; }
            var keep = new LegacyDocumentChoice(LegacyDocumentActions.Keep);
            if (!link.IsCreated)
            {
                item.Options = [keep];
                if (Decided(item, decision)) return;
                Change(item, "Dokument połączony z istniejącym zmieniono w starym programie. Popraw go w Vatowcu i potwierdź.", keep);
                return;
            }
            item.Options = [new(LegacyDocumentActions.Replace), keep];
            if (source.Waits.Length > 0) { Wait(item, [.. source.Waits]); return; }
            if (Decided(item, decision)) return;
            if (link.IsChangedHere) Change(item, "Dokument zmieniono w starym programie i w Vatowcu. Wybierz, która wersja zostaje.", null);
            else item.Choice = item.Options[0];
            return;
        }
        if (source.Year < startYear) { item.Options = []; item.State = LegacyDocumentStates.Outside; return; }
        if (source.Waits.Length > 0) { Wait(item, [.. source.Waits]); return; }
        var hits = Matches(source, numbers, ksef);
        item.Options = [new(LegacyDocumentActions.Create), .. hits.Take(20).Select(x => new LegacyDocumentChoice(LegacyDocumentActions.Link, x.Id)), .. skip];
        if (Decided(item, decision)) return;
        if (hits.Length == 0) item.Choice = item.Options[0];
        else if (hits.Length == 1) Ask(item, "Taki dokument jest już w Vatowcu — ten sam kontrahent, numer i data.", item.Options[1]);
        else Ask(item, $"W Vatowcu jest kilka takich dokumentów ({hits.Length}). Wybierz właściwy.", null);
    }

    private static bool Decided(Item item, LegacyDocumentChoice? decision)
    {
        if (decision is null) return false;
        if (!item.Options.Contains(decision)) { item.Reasons.Add("Wcześniejsza decyzja jest nieaktualna."); return false; }
        (item.Choice, item.IsDecided) = (decision, true);
        return true;
    }

    // Ten sam dokument: ta sama strona, numer i kontrahent, a daty wystawienia równe albo jednej z nich brak. Numer KSeF rozstrzyga sam.
    private static LegacyKnownDocument[] Matches(LegacyDocument source, ILookup<string, LegacyKnownDocument> numbers, ILookup<string, LegacyKnownDocument> ksef)
    {
        var data = source.Data!;
        if (data.Header.KsefNumber is { } number && ksef[number].ToArray() is { Length: > 0 } same) return same;
        var own = (data.Parties ?? []).Select(x => x.ContractorId).Where(x => x != 0).Cast<int?>().FirstOrDefault();
        return [.. numbers[Normalize(source.Number)].Where(x => x.Direction == source.Direction && (own is null || x.Contractors.Contains(own.Value))
            && (x.IssueDate is null || data.Header.IssueDate is null || x.IssueDate == data.Header.IssueDate)).OrderBy(x => x.Id)];
    }

    // Miesiące, w których przeniesienie zmieni ewidencję VAT.
    private static IEnumerable<int> Periods(Item item, Dictionary<int, LegacyKnownDocument> byId) => item.Choice!.Action switch
    {
        LegacyDocumentActions.Create => item.Source.Entries.Select(x => x.Period),
        LegacyDocumentActions.Replace => item.Source.Entries.Select(x => x.Period).Concat(item.Moved!.Periods),
        LegacyDocumentActions.Link => item.Source.Entries.Where(x => !byId[item.Choice.DocumentId!.Value].Sides.Contains(x.Register)).Select(x => x.Period),
        _ => []
    };

    private static void Stop(Item item, string state, string[] reasons, LegacyDocumentChoice? proposal)
    {
        (item.State, item.Proposal, item.Choice, item.IsDecided) = (state, proposal, null, state == LegacyDocumentStates.Waiting && item.IsDecided);
        item.Reasons.AddRange(reasons);
    }
    private static void Wait(Item item, params string[] reasons) => Stop(item, LegacyDocumentStates.Waiting, reasons, null);
    private static void Ask(Item item, string reason, LegacyDocumentChoice? proposal) => Stop(item, LegacyDocumentStates.Decision, [reason], proposal);
    private static void Change(Item item, string reason, LegacyDocumentChoice? proposal) => Stop(item, LegacyDocumentStates.Changed, [reason], proposal);

    private static string? Remark(Item x)
    {
        string[] parts = x.State == LegacyDocumentStates.Outside ? [] : x.State == LegacyDocumentStates.Skipped ? ["Zostaje tylko w starym programie. Aby go jednak przenieść, kliknij „Cofnij decyzję”."] : [.. x.Reasons, .. x.Choice?.Action == LegacyDocumentActions.Replace ? ["Zmieniony w starym programie — treść zostanie odświeżona."] : Array.Empty<string>(), .. x.Source.Remarks];
        return parts.Length == 0 ? null : string.Join(" ", parts);
    }
}
