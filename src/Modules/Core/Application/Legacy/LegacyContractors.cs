using System.Security.Cryptography;
using System.Text;
using Vatowiec.SharedContracts;

namespace Vatowiec.Core.Application.Legacy;

public sealed record LegacyName(DateOnly? ValidFrom, string Name);
public sealed record LegacyAddress(bool IsMailing, DateOnly? ValidFrom, string? Street, string? BuildingNo, string? ApartmentNo, string? PostalCode, string? City, string? Region)
{
    public bool IsEmpty => Street is null && BuildingNo is null && ApartmentNo is null && PostalCode is null && City is null;
}
public sealed record LegacyAccount(string Number, string? CurrencyCode);
public sealed record LegacyContact(string Name, string? FirstName, string? Email, string? Phone, string? Notes);

// Numer po sprawdzeniu wspólnymi regułami: wartość do zapisu i ostrzeżenie (numer niepoprawny zapisujemy, ostrzeżenie zostaje — ADR-062).
public delegate (string? Value, string? Warning) LegacyNumberCheck(string field, string? value, string country);

// Kontrahent starego programu przygotowany do zapisu. CountryCode = null — kraj czeka na zatwierdzenie odpowiednika (CountryKey).
public sealed record LegacyContractor(string Key, byte[] Hash, string Name, string ShortName, string? CountryCode, string? CountryKey,
    string? TaxId, string? VatEuId, string? Regon, string? Krs, string? Pesel, bool IsActive,
    LegacyName[] Names, LegacyAddress[] Addresses, LegacyAccount[] Accounts, LegacyContact? Contact, string[] Warnings, string[] Remarks)
{
    public string? Number => VatEuId ?? TaxId;
    // ADR-112: numer zapisany bez prefiksu u kontrahenta z kraju UE, który z prefiksem pasuje do wzoru numeru VAT UE. Czym jest naprawdę, rozstrzyga użytkownik.
    public string? SuggestedVatEuId { get; init; }
}

// ADR-080 §4.4: odczyt kartoteki starego programu (DK, DKA, KNTBNK). Niczego nie poprawia: czego nie da się przenieść wprost, trafia do uwag.
public static class LegacyContractors
{
    private static readonly string[] Lines = ["NAZWA", "NAZWA_CD", "NAZWA_CDD"];
    private static readonly string[] AddressFields = ["ULICA", "NR_DOM", "NR_LOK", "KOD", "MIASTO", "WOJEWODZ"];
    private static readonly string[] Used = [.. Lines, "NAZWA_SKR", "NIP", "NIPBK", "KK", "KRAJ", "REGON", "KRS", "PESEL", "J", .. AddressFields, .. AddressFields.Select(Mailing), "KONTO",
        "TEL", "TELD", "FAX", "E_MAIL", "WWW", "NAZWISKO", "IMIE", "OPIS"];

    // Pola adresu korespondencyjnego mają na końcu K: ULICAK, NR_DOMK, NR_LOKK, KODK, MIASTOK.
    private static string Mailing(string field) => field + "K";

    // Numer podatkowy do porównań: wielkie litery, bez spacji, kresek i kropek (NIPBK, a gdy pusty — NIP).
    public static string Number(DbfRecord x) => Compact(x.Has("NIPBK") ? x["NIPBK"] : x["NIP"]);
    public static string Compact(string? text) => new([.. (text ?? "").Where(c => !char.IsWhiteSpace(c) && !char.IsControl(c) && c is not ('-' or '.')).Select(char.ToUpperInvariant)]);

    public static LegacyContractor[] Read(LegacyPackage package, IReadOnlyDictionary<string, string> countries, LegacyNumberCheck check, Func<string, bool> isAccountValid, bool canPesel,
        IReadOnlyDictionary<string, string> taxOffices)
    {
        var history = package["DKA"].Active.ToLookup(x => x["DST_KLI"], StringComparer.Ordinal);
        var accounts = package["KNTBNK"].Active.ToLookup(x => x["NR"], StringComparer.Ordinal);
        return [.. package["DK"].Active.GroupBy(x => x["DST_KLI"], StringComparer.Ordinal).OrderBy(g => g.Key, StringComparer.Ordinal)
            .Select(g => One(g.Key, g.ToArray(), [.. history[g.Key]], [.. accounts[g.Key]], countries, check, isAccountValid, canPesel, taxOffices))];
    }

    private static LegacyContractor One(string key, DbfRecord[] rows, DbfRecord[] history, DbfRecord[] accounts, IReadOnlyDictionary<string, string> countries,
        LegacyNumberCheck check, Func<string, bool> isAccountValid, bool canPesel, IReadOnlyDictionary<string, string> taxOffices)
    {
        var x = rows[0];
        List<string> warnings = [], remarks = [];
        if (rows.Length > 1) remarks.Add($"W starym programie jest {rows.Length} kontrahentów o tym numerze — użyto pierwszego.");
        var (country, countryKey) = LegacyDictionaries.Country(x);
        if (country is null && countries.TryGetValue(countryKey!, out var approved)) country = approved;

        string? Checked(string field, string? value)
        {
            if (string.IsNullOrWhiteSpace(value)) return null;
            var (result, warning) = check(field, Text(value), country ?? "PL");
            if (warning is not null) warnings.Add(warning);
            return result;
        }
        // Polska — NIP; kraj UE — numer VAT UE, gdy ma prefiks kraju; bez prefiksu nie wiadomo, czy to numer VAT UE, więc pyta o to plan (ADR-112); pozostałe — numer krajowy.
        var number = x.Has("NIPBK") ? x["NIPBK"] : x["NIP"];
        var compact = Compact(number);
        var prefix = country == "GR" ? "EL" : country;
        var isVatEu = country is not (null or "PL") && TaxSchemeSeed.VatEuPrefixes.Contains(prefix!) && compact.StartsWith(prefix!, StringComparison.Ordinal);
        var taxId = isVatEu ? null : Checked("TaxId", number);
        var vatEuId = isVatEu ? Checked("VatEuId", compact) : null;
        var suggested = !isVatEu && taxId is not null && ContractorNumberRepair.WithVatEuPrefix(country, number) is { } prefixed
            && check("VatEuId", prefixed, country!) is { Item1: { } valid, Item2: null } ? valid : null;
        // Przy urzędzie skarbowym stary program trzyma w polu PESEL czterocyfrowy kod urzędu (ustalenie właściciela 2026-12-19) — to nie jest numer osoby.
        var office = taxOffices.TryGetValue(x["PESEL"], out var officeName) ? $"Kod urzędu skarbowego: {x["PESEL"]} ({officeName})" : null;
        if (office is not null) remarks.Add($"W polu PESEL jest kod urzędu skarbowego {x["PESEL"]} — zapisze się w uwagach kontaktu, a nie jako PESEL.");
        else if (x.Has("PESEL") && !canPesel) remarks.Add("PESEL pominięty — brak prawa do numerów PESEL.");
        var pesel = canPesel && office is null ? Checked("Pesel", x["PESEL"]) : null;

        var name = Name(x);
        if (name.Length == 0)
        {
            name = Join(x["NAZWISKO"], x["IMIE"]) is { Length: > 0 } person ? person : x["NAZWA_SKR"].Length > 0 ? Text(x["NAZWA_SKR"])! : $"Kontrahent {key}";
            remarks.Add("W starym programie brak pełnej nazwy — sprawdź nazwę na karcie.");
        }
        var current = Address(x, false, null);
        var (names, addresses) = History(history, name, current, remarks);
        var mailing = Address(x, true, null);
        if (!mailing.IsEmpty && mailing with { IsMailing = false, Region = current.Region } != current) addresses.Add(mailing);

        var bank = new List<LegacyAccount>();
        foreach (var (text, currency) in accounts.Select(a => (a["KONTO"], a["WALUTA"])).Prepend((x["KONTO"], "")))
        {
            var account = BankAccountPreparation.Normalize(text);
            if (account.Length == 0 || bank.Any(b => b.Number == account)) continue;
            if (isAccountValid(account)) bank.Add(new(account, currency.Length == 3 && currency.All(char.IsAsciiLetter) ? currency.ToUpperInvariant() : null));
            else remarks.Add("Rachunek bankowy o niepoprawnym numerze pominięto.");
        }
        return new(key, Hash(x, history, accounts), name, Text(x["NAZWA_SKR"])?.ToUpperInvariant() ?? "", country, country is null ? countryKey : null,
            taxId, vatEuId, Checked("Regon", x["REGON"]), Checked("Krs", x["KRS"]), pesel, x["J"] != "N", names, [.. addresses], [.. bank], Contact(x, office), [.. warnings.Distinct()], [.. remarks.Distinct()])
        { SuggestedVatEuId = suggested };
    }

    // Historia z DKA: wpisy z datą to kolejne wersje, a ostatni musi zgadzać się z bieżącą kartą. Inaczej nie wiadomo, od kiedy co obowiązywało — zostaje sama karta.
    private static (LegacyName[] Names, List<LegacyAddress> Addresses) History(DbfRecord[] history, string name, LegacyAddress current, List<string> remarks)
    {
        (LegacyName[], List<LegacyAddress>) single = ([new(null, name)], current.IsEmpty ? [] : [current]);
        var rows = history.OrderBy(x => x["DATAOD"], StringComparer.Ordinal).Select(x => (Text: x["DATAOD"], From: x.Date("DATAOD"), Name: Name(x), Address: Address(x, false, x.Date("DATAOD")))).ToArray();
        var known = rows.All(x => x.Text.Length == 0 || x.From is not null) && rows.Count(x => x.Text.Length == 0) <= 1 && rows.Select(x => x.Text).Distinct().Count() == rows.Length;
        if (!rows.Any(x => x.From is not null) || !known || Same(rows[^1].Address) != Same(current) || rows[^1].Name != name)
        {
            if (rows.Any(x => (x.Name.Length > 0 && x.Name != name) || (!x.Address.IsEmpty && Same(x.Address) != Same(current))))
                remarks.Add("Dawna nazwa albo adres bez jednoznacznej daty — przeniesiono tylko bieżące dane.");
            return single;
        }
        var names = new List<LegacyName>();
        var addresses = new List<LegacyAddress>();
        foreach (var row in rows)
        {
            if (row.Name.Length > 0 && (names.Count == 0 || names[^1].Name != row.Name)) names.Add(new(names.Count == 0 ? null : row.From, row.Name));
            if (!row.Address.IsEmpty && (addresses.Count == 0 || Same(addresses[^1]) != Same(row.Address))) addresses.Add(row.Address);
        }
        return ([.. names], addresses);
        static LegacyAddress Same(LegacyAddress x) => x with { ValidFrom = null, Region = null };
    }

    internal static string Name(DbfRecord x) => Join([.. Lines.Select(f => x[f])]);
    private static string Join(params string[] parts) => string.Join(' ', parts.Select(Text).Where(x => x is not null));

    private static LegacyAddress Address(DbfRecord x, bool mailing, DateOnly? from)
    {
        string? Field(string name) => Text(x[mailing ? Mailing(name) : name]);
        return new(mailing, from, Field("ULICA"), Field("NR_DOM"), Field("NR_LOK"), Field("KOD")?.Replace(" ", "", StringComparison.Ordinal), Field("MIASTO"), Field("WOJEWODZ"));
    }

    // Telefon i e-mail zapisujemy w polach tylko wtedy, gdy są jednym poprawnym numerem albo adresem; pozostałe dane kontaktowe — w uwagach kontaktu.
    private static LegacyContact? Contact(DbfRecord x, string? office)
    {
        List<string> notes = office is null ? [] : [office];
        string? phone = null, email = null;
        foreach (var field in new[] { "TEL", "TELD" })
        {
            if (Text(x[field]) is not { } text) continue;
            if (phone is null && PhoneNumberService.Validate(text) is { E164: { } number }) phone = number; else notes.Add($"Telefon: {text}");
        }
        if (Text(x["E_MAIL"]) is { } address)
            if (address.Count(c => c == '@') == 1 && address.All(c => !char.IsWhiteSpace(c) && c is not (',' or ';')) && address.Length <= 256) email = address; else notes.Add($"E-mail: {address}");
        foreach (var (field, label) in new[] { ("FAX", "Faks"), ("WWW", "WWW"), ("OPIS", "Opis") }) if (Text(x[field]) is { } text) notes.Add($"{label}: {text}");
        var surname = Text(x["NAZWISKO"]);
        var first = surname is null ? null : Text(x["IMIE"]);
        return phone is null && email is null && notes.Count == 0 && surname is null ? null : new(surname ?? "Kontakt", first, email, phone, notes.Count == 0 ? null : string.Join(Environment.NewLine, notes));
    }

    // Znaki sterujące wewnątrz pola (np. przeniesienie wiersza w kodzie pocztowym) to pozostałość starego ekranu, nie treść.
    private static string? Text(string? value)
    {
        var text = string.Join(' ', new string([.. (value ?? "").Where(c => !char.IsControl(c))]).Split(' ', StringSplitOptions.RemoveEmptyEntries));
        return text.Length == 0 ? null : text;
    }

    private static byte[] Hash(DbfRecord x, DbfRecord[] history, DbfRecord[] accounts)
    {
        var text = new StringBuilder();
        void Add(DbfRecord row, IEnumerable<string> fields) { foreach (var field in fields.Where(row.Has)) text.Append(field).Append('=').Append(row[field]).Append('\n'); text.Append('\n'); }
        Add(x, Used);
        foreach (var row in history.OrderBy(r => r["DATAOD"], StringComparer.Ordinal)) Add(row, ["DATAOD", .. Lines, .. AddressFields]);
        foreach (var row in accounts.OrderBy(r => r["KONTO"], StringComparer.Ordinal)) Add(row, ["KONTO", "WALUTA"]);
        return SHA256.HashData(Encoding.UTF8.GetBytes(text.ToString()));
    }
}
