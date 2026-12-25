using System.Globalization;
using System.Text.RegularExpressions;
using Vatowiec.Core.Domain;
using Vatowiec.SharedContracts;

namespace Vatowiec.Core.Application;

// ADR-096: wiersz ewidencji VAT miesiąca (strona sprzedaży — także podatek należny od nabyć) z numerem VAT UE kontrahenta.
// VatProblem — opis z reguł numeru VAT UE, gdy numer jest błędny. IsTriangular — dokument ma opis transakcji trójstronnej (P_23 faktury).
public sealed record EuSummaryEntry(int DocumentId, string? DocumentNumber, DateOnly? IssueDate, int? ContractorId, string? Name, string? VatEuId,
    string? VatProblem, bool IsTriangular, IReadOnlyCollection<string> Markers, IReadOnlyDictionary<string, decimal> Amounts);

public sealed record EuSummaryChoice(int DocumentId, string Part, bool IsIncluded, string? Reason, string Version);

// Pozycja informacji: jedna na część, kraj, numer i znacznik transakcji trójstronnej.
public readonly record struct EuSummaryKey(string Part, string Country, string Number, bool IsTriangular) : IComparable<EuSummaryKey>
{
    public int CompareTo(EuSummaryKey other)
    {
        var part = Array.IndexOf(EuSummaryParts.All, Part).CompareTo(Array.IndexOf(EuSummaryParts.All, other.Part));
        if (part != 0) return part;
        var country = string.CompareOrdinal(Country, other.Country);
        if (country != 0) return country;
        var number = string.CompareOrdinal(Number, other.Number);
        return number != 0 ? number : IsTriangular.CompareTo(other.IsTriangular);
    }

    public string Text => $"{EuSummaryParts.Label(Part)}, {Country} {Number}{(IsTriangular ? ", trójstronna" : "")}";
}

// Pozycja korekty: „było” (Was) i „jest” (Now); null — brak tej połowy.
public sealed record EuSummaryChange(EuSummaryKey Key, long? Was, long? Now);

public sealed record EuSummaryResult(IReadOnlyList<EuSummaryRow> Rows, IReadOnlyDictionary<EuSummaryKey, long> Positions,
    IReadOnlyList<EuSummaryComparison> Comparison, IReadOnlyList<string> Errors, IReadOnlyList<string> Warnings);

// Wyliczenie informacji z ewidencji VAT (ADR-096 §2–§3). Bez EF; dane składa EuSummaryService.
public static partial class EuSummaryCalculator
{
    private const string Outside = "K_11", Services = "K_12", Supply = "K_21", Acquisition = "K_23", TriangularFirst = "TT_WNT";

    private static readonly CultureInfo Polish = CultureInfo.GetCultureInfo("pl-PL");

    [GeneratedRegex("^[0-9A-Z+*]{1,12}$", RegexOptions.CultureInvariant)]
    private static partial Regex NumberPattern();

    private sealed record Item(EuSummaryEntry Entry, string Part, bool Triangular, decimal Amount, string Field, EuSummaryChoice? Choice)
    {
        public string? Country { get; init; }
        public string? Number { get; init; }
        public string? Problem { get; init; }
        public bool Excluded => Choice is { IsIncluded: false };
        public string State => Excluded ? EuSummaryStates.Excluded : Problem is not null ? EuSummaryStates.Problem : EuSummaryStates.InFile;
    }

    public static EuSummaryResult Calculate(IEnumerable<EuSummaryEntry> source, IEnumerable<EuSummaryChoice> choices, IReadOnlyDictionary<EuSummaryKey, long>? filed = null)
    {
        // Faktura do paragonu (FP) nie wchodzi do sum JPK, więc też nie do informacji.
        var entries = source.Where(x => !x.Markers.Contains(JpkV7Fields.InvoiceToReceipt)).ToList();
        var chosen = choices.ToDictionary(x => (x.DocumentId, x.Part));
        var items = entries.SelectMany(x => Split(x).Select(p => (Entry: x, p.Part, p.Triangular, p.Field, p.Amount)))
            .GroupBy(x => (x.Entry.DocumentId, x.Part, x.Triangular))
            .Select(g => (g.First().Entry, g.Key.Part, g.Key.Triangular, g.First().Field, Amount: g.Sum(x => x.Amount)))
            .Where(x => x.Amount != 0)
            .Select(x => Check(new Item(x.Entry, x.Part, x.Triangular, x.Amount, x.Field, chosen.GetValueOrDefault((x.Entry.DocumentId, x.Part))))).ToList();

        var positions = new SortedDictionary<EuSummaryKey, long>();
        var (rows, warnings) = (new List<EuSummaryRow>(), new List<string>());
        filed ??= new Dictionary<EuSummaryKey, long>();
        foreach (var group in items.GroupBy(x => (x.Part, x.Triangular, Who: x.Number is null ? $"?{x.Entry.ContractorId?.ToString() ?? "-"}|{x.Entry.VatEuId}" : $"{x.Country}{x.Number}")))
        {
            var first = group.First();
            var included = group.Where(x => x.State == EuSummaryStates.InFile).ToList();
            var exact = included.Sum(x => x.Amount);
            long? amount = null, before = null;
            if (first.Number is { } number && first.Country is { } country)
            {
                var key = new EuSummaryKey(group.Key.Part, country, number, group.Key.Triangular);
                if (filed.TryGetValue(key, out var was)) before = was;
                // Suma na kontrahenta co do grosza, zaokrąglona raz (§3 pkt 1). Pozycja bez kwoty nie wchodzi do pliku.
                if (included.Count > 0 && JpkV7DeclarationCalculator.Round(exact) is var rounded && rounded != 0) positions[key] = (amount = rounded).Value;
            }
            var problem = group.Where(x => x.State == EuSummaryStates.Problem).Select(x => x.Problem).Distinct().ToArray();
            var state = problem.Length > 0 ? EuSummaryStates.Problem : included.Count == 0 ? EuSummaryStates.Excluded
                : amount is null ? EuSummaryStates.Zero : EuSummaryStates.InFile;
            var name = string.Join(" / ", group.OrderByDescending(x => x.Entry.IssueDate).Select(x => x.Entry.Name).OfType<string>().Distinct().Take(2));
            rows.Add(new($"{group.Key.Part}|{group.Key.Who}|{group.Key.Triangular}", group.Key.Part, first.Country, first.Number ?? first.Entry.VatEuId, group.Key.Triangular,
                first.Entry.ContractorId, name.Length == 0 ? null : name, exact, amount, before, state, problem.Length == 0 ? null : string.Join(" ", problem),
                [.. group.OrderBy(x => x.Entry.IssueDate).ThenBy(x => x.Entry.DocumentId).Select(x => new EuSummaryDocument(x.Entry.DocumentId, x.Part, x.Entry.DocumentNumber,
                    x.Entry.IssueDate, x.Amount, x.State, x.Excluded ? null : x.Problem, x.Choice?.IsIncluded, x.Choice?.Reason, x.Choice?.Version))]));
            if (state == EuSummaryStates.Zero)
                warnings.Add($"{(name.Length == 0 ? "Kontrahent" : name)} — {EuSummaryParts.Label(group.Key.Part)}: kwota w pełnych złotych to 0, więc pozycji nie ma w pliku.");
        }
        foreach (var (key, was) in filed.Where(x => !rows.Any(r => r.Part == x.Key.Part && r.CountryCode == x.Key.Country && r.Number == x.Key.Number && r.IsTriangular == x.Key.IsTriangular)))
            rows.Add(new($"{key.Part}|{key.Country}{key.Number}|{key.IsTriangular}", key.Part, key.Country, key.Number, key.IsTriangular, null, null, 0, null, was, EuSummaryStates.Removed, null, []));

        rows.Sort((a, b) => Order(a).CompareTo(Order(b)));
        var errors = items.Where(x => x.State == EuSummaryStates.Problem).OrderBy(x => x.Entry.DocumentId)
            .Select(x => $"{x.Entry.Name ?? "Dokument bez kontrahenta"}, dokument {Name(x.Entry)}: {x.Problem}").Distinct().ToList();
        warnings.AddRange(Notes(entries));
        return new(rows, positions, Compare(entries, items, positions), errors, warnings);
    }

    private static EuSummaryKey Order(EuSummaryRow x) => new(x.Part, x.CountryCode ?? "", x.Number ?? "", x.IsTriangular);
    private static string Name(EuSummaryEntry x) => x.DocumentNumber ?? $"bez numeru (ID {x.DocumentId})";
    private static decimal Amount(EuSummaryEntry x, string field) => x.Amounts.GetValueOrDefault(field);

    // §2: z których pól ewidencji powstają części informacji. Usługi (K_12) są w JPK częścią K_11, dlatego dostawa trójstronna to reszta K_11.
    private static IEnumerable<(string Part, bool Triangular, string Field, decimal Amount)> Split(EuSummaryEntry x)
    {
        if (x.Amounts.ContainsKey(Supply)) yield return (EuSummaryParts.Supply, false, Supply, Amount(x, Supply));
        if (x.Markers.Contains(JpkV7Fields.TriangularSecond)) yield return (EuSummaryParts.Supply, true, Outside, Amount(x, Outside) - Amount(x, Services));
        if (x.Amounts.ContainsKey(Acquisition)) yield return (EuSummaryParts.Acquisition, x.Markers.Contains(TriangularFirst), Acquisition, Amount(x, Acquisition));
        if (x.Amounts.ContainsKey(Services)) yield return (EuSummaryParts.Service, false, Services, Amount(x, Services));
    }

    private static Item Check(Item x)
    {
        var id = string.Concat((x.Entry.VatEuId ?? "").Where(c => !char.IsWhiteSpace(c) && c is not ('-' or '.'))).ToUpperInvariant();
        if (id.Length == 0)
            return x with { Problem = x.Entry.ContractorId is null ? "dokument nie ma kontrahenta." : "kontrahent nie ma numeru VAT UE. Wpisz go na karcie kontrahenta." };
        if (x.Entry.VatProblem is { } reason) return x with { Problem = $"numer VAT UE {id} jest błędny. {reason}" };
        var (country, number) = id.Length > 2 ? (id[..2], id[2..]) : (id, "");
        if (country == "PL") return x with { Problem = "kontrahent ma polski numer VAT UE, a informacja obejmuje tylko kontrahentów z innych państw." };
        if (!TaxSchemeSeed.VatEuPrefixes.Contains(country) || !NumberPattern().IsMatch(number)) return x with { Problem = $"numer {id} nie jest numerem VAT UE." };
        x = x with { Country = country, Number = number };
        if (x.Part == EuSummaryParts.Service && country == "XI")
            return x with { Problem = "usług dla kontrahenta z Irlandii Północnej (XI) nie wykazuje się w VAT-UE. Popraw numer albo wybierz „Nie wykazuj” i podaj powód." };
        // §4: objaśnienia do wzoru nie mówią wprost, czy ostatni podatnik w transakcji trójstronnej wykazuje nabycie w części D — rozstrzyga użytkownik.
        if (x is { Part: EuSummaryParts.Acquisition, Triangular: false, Entry.IsTriangular: true, Choice: null })
            return x with { Problem = "nabycie w transakcji trójstronnej, w której firma jest ostatnim nabywcą. Wybierz „Wykaż” albo „Nie wykazuj”." };
        return x;
    }

    private static IEnumerable<string> Notes(List<EuSummaryEntry> entries)
    {
        static string List(IEnumerable<EuSummaryEntry> x) => string.Join(", ", x.Select(Name).Distinct().Take(10)) + (x.Select(e => e.DocumentId).Distinct().Count() > 10 ? "…" : "");
        var outside = entries.Where(x => Amount(x, Outside) - Amount(x, Services) != 0 && !x.Markers.Contains(JpkV7Fields.TriangularSecond)).ToList();
        if (outside.Where(x => x.IsTriangular).ToList() is { Count: > 0 } triangular)
            yield return "Dokument ma opis transakcji trójstronnej, a jego wiersz ewidencji nie ma oznaczenia TT_D, więc dostawy nie ma w części C. Sprawdź: " + List(triangular) + ".";
        if (outside.Where(x => !x.IsTriangular && x.VatProblem is null && x.VatEuId?.Trim() is { Length: > 2 } id && !id.StartsWith("PL", StringComparison.OrdinalIgnoreCase)).ToList() is { Count: > 0 } services)
            yield return "Sprzedaż poza krajem dla kontrahentów z numerem VAT UE, której ewidencja nie zalicza do usług z art. 100 ustawy, więc nie ma jej w VAT-UE. Sprawdź kategorię VAT: " + List(services) + ".";
        if (entries.Where(x => x.Markers.Contains(JpkV7Fields.TriangularSecond) && Amount(x, Outside) - Amount(x, Services) == 0).ToList() is { Count: > 0 } empty)
            yield return "Wiersz ewidencji ma oznaczenie TT_D bez kwoty dostawy poza krajem. Sprawdź: " + List(empty) + ".";
    }

    // §3 pkt 3: każda różnica między deklaracją a informacją ma wyjaśnienie.
    private static List<EuSummaryComparison> Compare(List<EuSummaryEntry> entries, List<Item> items, IReadOnlyDictionary<EuSummaryKey, long> positions)
    {
        var result = new List<EuSummaryComparison>();
        void Add(string field, string label, decimal declared, string part, bool? triangular)
        {
            var own = items.Where(x => x.Part == part && (triangular is null || x.Triangular == triangular)).ToList();
            var reported = positions.Where(x => x.Key.Part == part && (triangular is null || x.Key.IsTriangular == triangular)).Sum(x => x.Value);
            var total = JpkV7DeclarationCalculator.Round(declared);
            var reasons = new List<string>();
            if (Sum(own, EuSummaryStates.Excluded) is { Length: > 0 } excluded) reasons.Add("nie wykazano: " + excluded);
            if (Sum(own, EuSummaryStates.Problem) is { Length: > 0 } waiting) reasons.Add("do poprawy: " + waiting);
            var left = total - reported - own.Where(x => x.State != EuSummaryStates.InFile).Sum(x => x.Amount);
            if (total != reported && Math.Abs(left) >= 0.01m) reasons.Add("zaokrąglenie każdego kontrahenta osobno");
            if (total == 0 && reported == 0 && own.Count == 0) return;
            result.Add(new(field, label, total, reported, total == reported || reasons.Count == 0 ? null : string.Join("; ", reasons)));
        }
        static string Sum(List<Item> items, string state) => items.Where(x => x.State == state).ToList() is { Count: > 0 } some
            ? string.Join(", ", some.Select(x => Name(x.Entry)).Distinct().Take(5)) + (some.Count > 5 ? "…" : "") + string.Create(Polish, $" ({some.Sum(x => x.Amount):N2} zł)") : "";
        Add(Supply, "Dostawa towarów do UE", entries.Sum(x => Amount(x, Supply)), EuSummaryParts.Supply, false);
        Add(Outside, "Dostawa trójstronna (drugi w kolejności)", entries.Where(x => x.Markers.Contains(JpkV7Fields.TriangularSecond)).Sum(x => Amount(x, Outside) - Amount(x, Services)), EuSummaryParts.Supply, true);
        Add(Acquisition, "Nabycie towarów z UE", entries.Sum(x => Amount(x, Acquisition)), EuSummaryParts.Acquisition, null);
        Add(Services, "Usługi dla podatników z UE", entries.Sum(x => Amount(x, Services)), EuSummaryParts.Service, null);
        return result;
    }

    // §3 pkt 5: korekta zawiera tylko pozycje, które się zmieniły. Pozycja, której już nie ma, ma samo „było”, nowa — samo „jest”.
    public static IReadOnlyList<EuSummaryChange> Changes(IReadOnlyDictionary<EuSummaryKey, long> filed, IReadOnlyDictionary<EuSummaryKey, long> now) =>
        [.. filed.Keys.Union(now.Keys).Order().Select(x => new EuSummaryChange(x, filed.TryGetValue(x, out var was) ? was : null, now.TryGetValue(x, out var current) ? current : null))
            .Where(x => x.Was != x.Now)];

    // Stan po złożonej informacji i kolejnych korektach. Korekta, której „było” nie zgadza się ze stanem, wstrzymuje wyliczenie — program nie zgaduje kolejności.
    public static (SortedDictionary<EuSummaryKey, long> Positions, string? Error) Filed(IEnumerable<(string? Number, EuSummaryContent Content)> files)
    {
        var state = new SortedDictionary<EuSummaryKey, long>();
        foreach (var (number, content) in files)
        {
            foreach (var x in content.Changes)
                if (x.Was is { } was && (!state.TryGetValue(x.Key, out var known) || known != was))
                    return (state, $"Korekta {number} poprawia pozycję „{x.Key.Text}” z kwoty {was} zł, a z wcześniejszych plików wynika {(state.TryGetValue(x.Key, out known) ? $"{known} zł" : "brak tej pozycji")}. " +
                        "Sprawdź w Deklaracjach statusy i daty wysłania plików za ten miesiąc.");
            foreach (var x in content.Changes.Where(x => x.Was is not null)) state.Remove(x.Key);
            foreach (var x in content.Changes)
                if (x.Now is { } now && !state.TryAdd(x.Key, now))
                    return (state, $"Plik {number} dodaje pozycję „{x.Key.Text}”, która była już wcześniej złożona. Sprawdź w Deklaracjach statusy i daty wysłania plików za ten miesiąc.");
        }
        return (state, null);
    }
}
