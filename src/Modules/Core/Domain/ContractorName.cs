namespace Vatowiec.Core.Domain;

// ADR-050: historia nazwy kontrahenta. Nazwa na dany dzień to wpis z największą datą
// „obowiązuje od”, która nie jest późniejsza od tego dnia. Bieżącej nazwy nie trzymamy
// drugi raz: core.Contractors.Name jest kolumną wyliczaną funkcją core.ContractorNameOn.
public sealed class ContractorName : ITrackedEntity
{
    // „Od zawsze” — data pierwszej nazwy kontrahenta (także w migracji istniejących danych).
    public static readonly DateOnly Always = new(1900, 1, 1);
    public const int MaxLength = 512;

    private ContractorName() { }

    public ContractorName(int contractorId, DateOnly validFrom, string name)
    {
        if (contractorId < 0) throw new ArgumentException("Brak kontrahenta.", nameof(contractorId));
        ContractorId = contractorId;
        Change(validFrom, name);
    }

    internal ContractorName(DateOnly validFrom, string name) => Change(validFrom, name);

    public int Id { get; private set; }
    public int ContractorId { get; private set; }
    public DateOnly ValidFrom { get; private set; }
    public string Name { get; private set; } = null!;
    public DateTimeOffset CreatedAtUtc { get; private set; }
    public DateTimeOffset UpdatedAtUtc { get; private set; }
    public byte[] RowVersion { get; private set; } = [];

    public void Change(DateOnly validFrom, string name)
    {
        if (validFrom < Always) throw new ArgumentException("Data „obowiązuje od” jest za wczesna.", nameof(validFrom));
        ValidFrom = validFrom;
        Rename(name);
    }

    public void Rename(string name) => Name = EntityText.Required(name, MaxLength, nameof(name));
}

public static class ContractorHistory
{
    private static readonly TimeZoneInfo Warsaw = TimeZoneInfo.FindSystemTimeZoneById(
        OperatingSystem.IsWindows() ? "Central European Standard Time" : "Europe/Warsaw");

    // Dzień kalendarzowy w Polsce — „dziś” kartoteki.
    public static DateOnly Today(DateTimeOffset utcNow) => DateOnly.FromDateTime(TimeZoneInfo.ConvertTime(utcNow, Warsaw).DateTime);

    // Wpis obowiązujący w danym dniu. Gdy dzień jest wcześniejszy od wszystkich wpisów,
    // bierzemy najwcześniejszy (ta sama reguła co funkcja SQL core.ContractorNameOn).
    public static T? On<T>(IEnumerable<T> entries, Func<T, DateOnly> validFrom, DateOnly day) where T : class
    {
        var list = entries.ToArray();
        return list.Where(x => validFrom(x) <= day).OrderByDescending(validFrom).FirstOrDefault()
            ?? list.OrderBy(validFrom).FirstOrDefault();
    }

    public static ContractorName? NameOn(IEnumerable<ContractorName> names, DateOnly day) => On(names, x => x.ValidFrom, day);

    // Wersje nazwy z dokumentów importu (ADR-050 dla kontrahentów zakładanych przez import):
    // nazwy w kolejności dat dokumentu; każda zmiana nazwy to nowa wersja od daty dokumentu.
    // Pierwsza wersja obowiązuje „od zawsze”. Dokument bez daty liczy się jako najwcześniejszy;
    // dwie różne nazwy z tego samego dnia — zostaje pierwsza. Spacje porównujemy po ujednoliceniu.
    public static IReadOnlyList<(DateOnly ValidFrom, string Name)> Versions(IEnumerable<(string? Name, DateOnly? Date)> seen)
    {
        var versions = new List<(DateOnly ValidFrom, string Name)>();
        foreach (var (name, date) in seen.Select((x, i) => (Name: Clean(x.Name), x.Date, i))
                     .Where(x => x.Name is not null).OrderBy(x => x.Date ?? DateOnly.MinValue).ThenBy(x => x.i).Select(x => (x.Name!, x.Date)))
        {
            if (versions.Count == 0) { versions.Add((ContractorName.Always, name)); continue; }
            var from = date ?? ContractorName.Always;
            if (string.Equals(versions[^1].Name, name, StringComparison.Ordinal) || from <= versions[^1].ValidFrom) continue;
            versions.Add((from, name));
        }
        return versions;
    }

    private static string? Clean(string? name)
    {
        if (string.IsNullOrWhiteSpace(name)) return null;
        var text = string.Join(' ', name.Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries));
        return text.Length > ContractorName.MaxLength ? text[..ContractorName.MaxLength] : text;
    }

    // Adres danego rodzaju obowiązujący w dniu (ADR-050 pkt 3.3): najpóźniejsza data
    // „obowiązuje od” nie późniejsza od dnia; adres bez daty obowiązuje od zawsze.
    // Przy kilku adresach z tą samą datą — aktywny, potem domyślny, potem najstarszy.
    public static ContractorAddress? AddressOn(IEnumerable<ContractorAddress> addresses, int addressTypeId, DateOnly day)
    {
        var list = addresses.Where(x => x.AddressTypeId == addressTypeId).ToArray();
        var valid = list.Where(x => (x.ValidFrom ?? ContractorName.Always) <= day).ToArray();
        var source = valid.Length > 0 ? valid : list;
        var date = valid.Length > 0 ? valid.Max(x => x.ValidFrom ?? ContractorName.Always) : list.Select(x => x.ValidFrom ?? ContractorName.Always).DefaultIfEmpty().Min();
        return source.Where(x => (x.ValidFrom ?? ContractorName.Always) == date)
            .OrderByDescending(x => x.IsActive).ThenByDescending(x => x.IsDefault).ThenBy(x => x.Id).FirstOrDefault();
    }
}
