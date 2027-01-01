using Vatowiec.SharedContracts;

namespace Vatowiec.Core.Application.Legacy;

public sealed record LegacyKnownContractor(int Id, string? Code, string Name, string? TaxId, string? VatEuId, string? Pesel);
public sealed record LegacyKnownLink(string Key, int ContractorId, string Hash);

// Choice — co zrobi przeniesienie (null, gdy czeka na decyzję albo kraj), Proposal — propozycja do zatwierdzenia, Options — wszystkie możliwości.
public sealed record LegacyContractorPlan(LegacyContractor Source, string State, LegacyContractorChoice? Choice, LegacyContractorChoice? Proposal,
    LegacyContractorChoice[] Options, string? Remark, bool IsDecided, int? MovedTo);

// ADR-080 §4.4 i §9 pkt 3: co zrobić z każdym kontrahentem starego programu. Bez EF. Do decyzji użytkownika trafia tylko to, czego nie rozstrzyga numer:
// kilku kontrahentów o tym samym numerze, ta sama nazwa bez numeru, numer z kraju UE bez prefiksu oraz kod powtórzony albo zajęty. Pozostali są gotowi do przeniesienia.
public static class LegacyContractorPlanner
{
    private sealed class Item(LegacyContractor source)
    {
        public LegacyContractor Source => source;
        public string Name { get; } = LegacyDictionaries.Fold(source.Name);
        public string[] Numbers { get; } = NumbersOf(source);
        public LegacyContractorChoice? Choice, Proposal;
        public LegacyContractorChoice[] Options = [];
        public int? MovedTo;
        public bool IsChanged, IsDecided;
        public string? WaitsFor;
        public readonly List<string> Reasons = [];
        public LegacyContractorChoice? Any => Choice ?? Proposal;
        public bool IsOwn => source.Key == LegacyRows.OwnCompany;
        public bool IsSkipped;
        public bool IsOpen => MovedTo is null && !IsOwn && !IsSkipped && source.CountryCode is not null;
    }

    public static LegacyContractorPlan[] Plan(LegacyContractor[] sources, LegacyKnownContractor[] known, LegacyKnownLink[] links, IReadOnlyDictionary<string, LegacyContractorChoice> decisions)
    {
        var items = sources.Select(x => new Item(x)).ToArray();
        var byKey = items.ToDictionary(x => x.Source.Key, StringComparer.Ordinal);
        var byId = known.ToDictionary(x => x.Id);
        foreach (var link in links)
            if (byKey.TryGetValue(link.Key, out var item)) (item.MovedTo, item.IsChanged) = (link.ContractorId, link.Hash != Convert.ToHexString(item.Source.Hash));

        // „Nie przenoś” można zdecydować także przed zatwierdzeniem kraju. Pominięty nie zajmuje kodu i nikt nie jest „ten sam co” on.
        var skip = new LegacyContractorChoice(LegacyContractorActions.Skip);
        foreach (var item in items.Where(x => x.MovedTo is null && !x.IsOwn))
        {
            item.Options = [skip];
            if (decisions.GetValueOrDefault(item.Source.Key)?.Action == LegacyContractorActions.Skip) (item.Choice, item.IsDecided, item.IsSkipped) = (skip, true, true);
        }

        var linked = links.Select(x => x.ContractorId).ToHashSet();
        var knownNumbers = known.SelectMany(x => NumbersOf(x).Select(n => (Number: n, Row: x))).ToLookup(x => x.Number, x => x.Row, StringComparer.Ordinal);
        var knownNames = known.Where(x => x.Id != 0).ToLookup(x => LegacyDictionaries.Fold(x.Name), StringComparer.Ordinal);
        var open = items.Where(x => x.IsOpen).ToArray();
        var numbers = open.SelectMany(x => x.Numbers.Select(n => (Number: n, Item: x))).ToLookup(x => x.Number, x => x.Item, StringComparer.Ordinal);
        var names = open.ToLookup(x => x.Name, StringComparer.Ordinal);

        foreach (var own in items.Where(x => x.IsOwn && x.MovedTo is null)) own.Choice = new(LegacyContractorActions.Own, 0);
        foreach (var item in open)
        {
            var same = item.Numbers.SelectMany(n => knownNumbers[n]).DistinctBy(x => x.Id).OrderBy(x => x.Id).ToArray();
            var named = knownNames[item.Name].Except(same).ToArray();
            var others = item.Numbers.SelectMany(n => numbers[n]).Concat(names[item.Name]).Where(x => x != item).Distinct().OrderBy(x => x.Source.Key, StringComparer.Ordinal).ToArray();
            LegacyContractorChoice[] create = item.Source.SuggestedVatEuId is null ? [new(LegacyContractorActions.Create)]
                : [new(LegacyContractorActions.Create, IsVatEu: true), new(LegacyContractorActions.Create, IsVatEu: false)];
            item.Options = [.. create, .. same.Concat(named).Take(20).Select(x => new LegacyContractorChoice(LegacyContractorActions.Link, x.Id)),
                .. others.Take(20).Select(x => new LegacyContractorChoice(LegacyContractorActions.SameAs, SameAsKey: x.Source.Key)), skip];
            if (decisions.TryGetValue(item.Source.Key, out var decision))
            {
                var isValid = decision.Action switch
                {
                    LegacyContractorActions.Create => decision.IsVatEu is null == item.Source.SuggestedVatEuId is null,
                    LegacyContractorActions.Link => byId.ContainsKey(decision.ContractorId ?? -1),
                    LegacyContractorActions.SameAs => decision.SameAsKey != item.Source.Key && byKey.TryGetValue(decision.SameAsKey ?? "", out var target) && !target.IsSkipped
                        && decisions.GetValueOrDefault(target.Source.Key)?.Action != LegacyContractorActions.SameAs,
                    _ => false
                };
                if (isValid) { (item.Choice, item.IsDecided) = (decision, true); continue; }
                item.Reasons.Add("Wcześniejsza decyzja jest nieaktualna.");
            }
            Match(item, same, named, [.. item.Numbers.SelectMany(n => numbers[n])], linked);
        }
        Codes(open, byId);
        // „Ten sam co” czeka, aż wiadomo, co z tamtym kontrahentem.
        foreach (var item in open.Where(x => x.Reasons.Count == 0 && x.Choice?.Action == LegacyContractorActions.SameAs))
            if (byKey[item.Choice!.SameAsKey!] is var target && target.MovedTo is null && !target.IsOwn && (target.Choice is null || target.Reasons.Count > 0)) item.WaitsFor = target.Source.Key;
        return [.. items.Select(x => new LegacyContractorPlan(x.Source, State(x), x.Reasons.Count == 0 ? x.Choice : null, x.Reasons.Count == 0 ? null : x.Any, x.Options, Remark(x, byId), x.IsDecided, x.MovedTo))];
    }

    private static string State(Item x) => x.IsSkipped ? LegacyContractorStates.Skipped : x.MovedTo is not null ? x.IsChanged ? LegacyContractorStates.Changed : LegacyContractorStates.Moved
        : x.WaitsFor is not null || (!x.IsOwn && !x.IsOpen) ? LegacyContractorStates.Waiting
        : x.Reasons.Count > 0 ? LegacyContractorStates.Decision : LegacyContractorStates.Ready;

    private static string? Remark(Item x, Dictionary<int, LegacyKnownContractor> byId)
    {
        if (x.IsSkipped) return "Nie zostanie przeniesiony. Aby go jednak przenieść, kliknij „Cofnij decyzję”.";
        List<string> parts = [.. x.Reasons];
        if (x.IsOwn) parts.Add(byId.TryGetValue(0, out var own) && LegacyDictionaries.Fold(own.Name) != x.Name
            ? "Własna firma — jej karty nie zmieniamy. Nazwa w starym programie jest inna." : "Własna firma — jej karty nie zmieniamy.");
        else if (x.MovedTo is not null) { if (x.IsChanged) parts.Add("Dane zmieniono w starym programie po przeniesieniu. Popraw je na karcie kontrahenta i potwierdź."); }
        else
        {
            if (!x.IsOpen) parts.Add("Najpierw zatwierdź kraj w zakładce „Słowniki”.");
            if (x.WaitsFor is { } key) parts.Add($"Czeka na decyzję o kontrahencie {key}.");
            parts.AddRange(x.Source.Warnings.Concat(x.Source.Remarks));
        }
        return parts.Count == 0 ? null : string.Join(" ", parts);
    }

    // Ten sam podmiot: numer VAT UE albo numer krajowy (w Vatowcu także z prefiksem kraju), a bez numeru — pełny PESEL.
    private static string[] NumbersOf(LegacyContractor x) => x.VatEuId is { } vat ? ["V" + LegacyContractors.Compact(vat)]
        : x.TaxId is { } tax ? ["T" + LegacyContractors.Compact(tax), $"V{(x.CountryCode == "GR" ? "EL" : x.CountryCode)}{LegacyContractors.Compact(tax)}"]
        : x.Pesel is { Length: 11 } pesel ? ["P" + pesel] : [];
    private static string[] NumbersOf(LegacyKnownContractor x)
    {
        string?[] all = [x.TaxId is { Length: > 0 } tax ? "T" + LegacyContractors.Compact(tax) : null, x.VatEuId is { Length: > 0 } vat ? "V" + LegacyContractors.Compact(vat) : null,
            x.Pesel is { Length: 11 } pesel ? "P" + pesel : null];
        return [.. all.OfType<string>()];
    }

    private static void Match(Item item, LegacyKnownContractor[] same, LegacyKnownContractor[] named, Item[] sameInSource, HashSet<int> linked)
    {
        if (same.Length == 1)
        {
            item.Proposal = new(LegacyContractorActions.Link, same[0].Id);
            // Połączony już z innym kontrahentem starego programu pod inną nazwą: ten sam NIP mogą mieć np. jednostki jednej gminy.
            if (linked.Contains(same[0].Id) && LegacyDictionaries.Fold(same[0].Name) != item.Name) item.Reasons.Add("Ten sam numer podatkowy ma kontrahent starego programu przeniesiony wcześniej pod inną nazwą.");
            else item.Choice = item.Proposal;
            return;
        }
        if (same.Length > 1)
        {
            item.Reasons.Add($"W Vatowcu jest kilku kontrahentów z tym numerem ({same.Length}). Wybierz właściwego.");
            return;
        }
        var first = sameInSource.Where(x => string.CompareOrdinal(x.Source.Key, item.Source.Key) < 0 && x.Any?.Action != LegacyContractorActions.SameAs)
            .OrderBy(x => x.Source.Key, StringComparer.Ordinal).FirstOrDefault();
        if (first is not null)
        {
            item.Proposal = new(LegacyContractorActions.SameAs, SameAsKey: first.Source.Key);
            if (first.Name == item.Name) item.Choice = item.Proposal;
            else item.Reasons.Add($"Ten sam numer podatkowy ma kontrahent {first.Source.Key} ({first.Source.Name}).");
            return;
        }
        if (item.Source.Number is null && named.Length > 0)
        {
            item.Reasons.Add("Brak numeru podatkowego, a w Vatowcu jest już kontrahent o tej nazwie.");
            if (named.Length == 1) item.Proposal = new(LegacyContractorActions.Link, named[0].Id);
            return;
        }
        // ADR-112: kraj UE i numer bez prefiksu. Program proponuje numer VAT UE, bo pasuje do wzoru kraju, ale sam tego nie zakłada — może to być krajowy numer podatkowy.
        if (item.Source.SuggestedVatEuId is { } number)
        {
            item.Proposal = new(LegacyContractorActions.Create, IsVatEu: true);
            item.Reasons.Add($"Numer {item.Source.TaxId} nie ma prefiksu kraju ({item.Source.CountryCode}). Wybierz, czy to numer VAT UE ({number}), czy krajowy numer podatkowy.");
            return;
        }
        item.Choice = new(LegacyContractorActions.Create);
    }

    // Kod w kartotece: nazwa skrócona. Kodu nadanego już w Vatowcu nie zmieniamy; powtórzony albo zajęty czeka na decyzję.
    private static void Codes(Item[] open, Dictionary<int, LegacyKnownContractor> byId)
    {
        bool TakesCode(Item x) => x.Any is { } c && (c.Action == LegacyContractorActions.Create || (c.Action == LegacyContractorActions.Link && byId[c.ContractorId!.Value].Code is null));
        var taken = byId.Values.Where(x => x.Code is not null).Select(x => x.Code!).ToHashSet(StringComparer.OrdinalIgnoreCase);
        foreach (var item in open.Where(x => !x.IsDecided && TakesCode(x) && x.Source.ShortName.Length is > 0 and <= 64))
        {
            var wanted = item.Any! with { Code = item.Source.ShortName };
            if (item.Choice is not null) item.Choice = wanted;
            if (item.Proposal is not null) item.Proposal = wanted;
        }
        // Kilka starych kart jednego kontrahenta: kod dostaje raz. Ten sam kod nadaje pierwsza karta, a różne kody wybiera użytkownik.
        foreach (var group in open.Where(x => TakesCode(x) && x.Any is { Action: LegacyContractorActions.Link, Code: not null }).GroupBy(x => x.Any!.ContractorId!.Value).Where(x => x.Count() > 1).ToArray())
        {
            var decided = group.Where(x => x.IsDecided).ToArray();
            var keeps = decided.FirstOrDefault() ?? group.FirstOrDefault(x => x.Choice is not null) ?? group.First();
            var differ = decided.Length != 1 && group.Select(x => x.Any!.Code!).Distinct(StringComparer.OrdinalIgnoreCase).Count() > 1;
            var codes = string.Join(", ", group.Select(x => $"{x.Source.Key} — {x.Any!.Code}").Take(5));
            foreach (var item in group.ToArray())
            {
                if (item != keeps)
                {
                    if (item.Proposal is not null || differ) item.Proposal = item.Any! with { Code = null };
                    if (item.Choice is not null) item.Choice = item.Choice with { Code = null };
                }
                if (!differ) continue;
                item.Reasons.Add($"Ten kontrahent ma w starym programie karty z różnymi kodami ({codes}). Wybierz, który kod zostaje.");
                if (item == keeps) item.Proposal = item.Any;
                (item.Choice, item.IsDecided) = (null, false);
            }
        }
        foreach (var group in open.Where(TakesCode).Where(x => x.Any!.Code is not null).GroupBy(x => x.Any!.Code!, StringComparer.OrdinalIgnoreCase).ToArray())
        {
            var isTaken = taken.Contains(group.Key);
            if (!isTaken && group.Count() == 1) continue;
            // Kod z jednej zatwierdzonej decyzji wygrywa z propozycjami; dwie takie decyzje albo kod zajęty w Vatowcu wracają do użytkownika.
            var decided = group.Where(x => x.IsDecided).ToArray();
            var keeps = isTaken || decided.Length > 1 ? null : decided.FirstOrDefault() ?? group.First();
            foreach (var item in group.Where(x => x != keeps || !x.IsDecided))
            {
                item.Reasons.Add(isTaken ? $"Kod {group.Key} jest już zajęty w Vatowcu."
                    : $"Kod {group.Key} powtarza się w starym programie (numery: {string.Join(", ", group.Where(o => o != item).Select(o => o.Source.Key).Take(5))}).");
                item.Proposal = item == keeps ? item.Any : item.Any! with { Code = null };
                (item.Choice, item.IsDecided) = (null, false);
            }
        }
    }
}
