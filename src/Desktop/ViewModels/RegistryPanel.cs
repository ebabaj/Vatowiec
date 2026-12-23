using System.Globalization;
using System.Text;
using Vatowiec.SharedContracts;

namespace Vatowiec.Desktop.ViewModels;

// ADR-092 §11.9: panel „Wynik sprawdzenia w rejestrach” na karcie kontrahenta — ostatni wynik z każdego rejestru, z historii weryfikacji.
// Zielony tylko wtedy, gdy każdy pokazany wynik jest pozytywny, pochodzi z rzeczywistej usługi i dotyczy obecnego numeru kontrahenta.
// Brak odpowiedzi rejestru nigdy nie jest wynikiem negatywnym, a TEST i MOCK nigdy nie są potwierdzeniem.
public enum RegistryTone { Positive, Unconfirmed, Warning, Negative }

public sealed record RegistryLine(string Source, string Text, RegistryTone Tone)
{
    public string Label => Source + ":";
    public string Mark => Tone switch { RegistryTone.Positive => "✓", RegistryTone.Warning => "!", RegistryTone.Negative => "✕", _ => "•" };
    public bool IsPositive => Tone == RegistryTone.Positive;
    public bool IsWarning => Tone == RegistryTone.Warning;
    public bool IsNegative => Tone == RegistryTone.Negative;
}

public sealed record RegistryPanel(string Title, RegistryLine[] Lines, RegistryTone Tone)
{
    public bool IsPositive => Tone == RegistryTone.Positive;
    public bool IsWarning => Tone == RegistryTone.Warning;
    public bool IsNegative => Tone == RegistryTone.Negative;

    // Dane kontrahenta zapisane w kartotece, z którymi porównujemy wynik; Address — adres rejestrowy na dziś.
    public sealed record Card(string? TaxId, string? VatEuId, string? Name, DetailValues? Address);

    public static RegistryPanel? Create(IEnumerable<VerificationResponse> history, Card card)
    {
        var rows = history.OrderByDescending(x => x.StartedAtUtc).ToArray();
        var sources = new (string Label, VerificationResponse[] Rows, Func<VerificationResponse, (string Text, RegistryTone Tone)> Read)[]
        {
            ("Biała lista MF", [.. rows.Where(x => x.Operation is "MfTaxpayer" or "MfStatus")], Mf),
            ("GUS (REGON)", [.. rows.Where(x => x.Operation is "Gus" or "DataPort")], x => Gus(x, card)),
            ("VIES", [.. rows.Where(x => x.Operation == "Vies")], Vies)
        }.Where(x => x.Rows.Length > 0).ToArray();
        if (sources.Length == 0) return null;
        // Wynik do pokazania: ostatni, na który rejestr odpowiedział; bez żadnej odpowiedzi — ostatnia próba.
        var shown = sources.Select(x => x.Rows.FirstOrDefault(Answered) ?? x.Rows[0]).ToArray();
        var latest = shown.Max(x => x.StartedAtUtc).ToLocalTime();
        var lines = sources.Zip(shown, (source, row) => Line(source.Label, row, source.Rows[0], source.Read, card, latest.Date)).ToArray();
        return new($"Wynik sprawdzenia w rejestrach — {latest:dd.MM.yyyy HH:mm}", lines, lines.Max(x => x.Tone));
    }

    private static bool Answered(VerificationResponse x) => x.ServiceStatus is "Completed" or "Ambiguous" or "Mock";

    private static RegistryLine Line(string source, VerificationResponse row, VerificationResponse last,
        Func<VerificationResponse, (string Text, RegistryTone Tone)> read, Card card, DateTime day)
    {
        if (!Answered(row)) return new(source, "nie uzyskano odpowiedzi — " + row.Message, RegistryTone.Unconfirmed);
        var (text, tone) = row.ServiceStatus == "Mock" ? ("nie wykonano zapytania", RegistryTone.Unconfirmed) : read(row);
        var parts = new List<string> { text };
        if (row.Operation == "DataPort") parts.Add("dane z pośrednika DataPort");
        var (asked, current) = row.Operation == "Vies" ? (row.VatEuId, card.VatEuId) : (row.TaxId, card.TaxId);
        if (Number(asked) != Number(current)) { parts.Add($"sprawdzono inny numer niż w kartotece ({asked})"); tone = Worse(tone, RegistryTone.Warning); }
        var date = row.StartedAtUtc.ToLocalTime().Date;
        if (row.StateDate is { } state && state != DateOnly.FromDateTime(date)) parts.Add($"stan na {state:dd.MM.yyyy}");
        if (date != day) parts.Add($"sprawdzono {date:dd.MM.yyyy}");
        if (row.Environment != "Production") { parts.Add($"środowisko {row.Environment.ToUpperInvariant()} — bez potwierdzenia"); tone = Worse(tone, RegistryTone.Unconfirmed); }
        if (!ReferenceEquals(row, last)) parts.Add($"próba {last.StartedAtUtc.ToLocalTime():dd.MM.yyyy HH:mm} bez odpowiedzi");
        return new(source, string.Join(" · ", parts), tone);
    }

    private static RegistryTone Worse(RegistryTone a, RegistryTone b) => a > b ? a : b;

    private static (string, RegistryTone) Mf(VerificationResponse x)
    {
        if (x.Outcome == "Negative") return ("podmiotu nie ma w wykazie", RegistryTone.Negative);
        var accounts = x.Data.AccountCount switch
        {
            null => "",
            0 => " · bez rachunków na wykazie",
            { } count => $" · {Count(count, "rachunek", "rachunki", "rachunków")} na wykazie"
        };
        return x.Data.VatStatus switch
        {
            "Czynny" => ("podatnik VAT czynny" + accounts, RegistryTone.Positive),
            "Zwolniony" => ("podatnik VAT zwolniony" + accounts, RegistryTone.Warning),
            "Niezarejestrowany" => ("niezarejestrowany jako podatnik VAT", RegistryTone.Negative),
            _ => (x.Message, RegistryTone.Warning)
        };
    }

    private static (string, RegistryTone) Vies(VerificationResponse x) => x.Outcome switch
    {
        "Positive" => ($"numer {x.VatEuId} aktywny w VAT UE", RegistryTone.Positive),
        "Negative" => ($"numer {x.VatEuId} nieaktywny w VAT UE", RegistryTone.Negative),
        _ => (x.Message, RegistryTone.Warning)
    };

    private static (string, RegistryTone) Gus(VerificationResponse x, Card card)
    {
        if (x.ServiceStatus == "Ambiguous") return ("kilka podmiotów dla tego NIP — wskaż właściwy w zakładce Weryfikacje", RegistryTone.Warning);
        if (x.Outcome == "Negative") return ("nie znaleziono podmiotu dla tego NIP", RegistryTone.Negative);
        if (x.Data.ActivityEndDate is { } end && end <= DateOnly.FromDateTime(x.StartedAtUtc.ToLocalTime().Date)) return ($"działalność zakończona {end:dd.MM.yyyy}", RegistryTone.Negative);
        var data = x.Data;
        var hasName = !string.IsNullOrWhiteSpace(data.Name);
        var hasAddress = !string.IsNullOrWhiteSpace(data.City);
        var sameName = SameName(data.Name, card.Name);
        if (hasName && sameName && hasAddress && card.Address is { } saved && SameAddress(data, saved)) return ("nazwa i adres zgodne z kartoteką", RegistryTone.Positive);
        var name = !hasName ? "rejestr nie podał nazwy" : sameName ? "nazwa zgodna z kartoteką" : $"inna nazwa: {data.Name}";
        var address = !hasAddress ? "rejestr nie podał adresu" : card.Address is null ? "w kartotece brak adresu rejestrowego"
            : SameAddress(data, card.Address) ? "adres zgodny z kartoteką" : "inny adres: " + ContractorCardViewModel.AddressText(new DetailValues
            { Street = data.Street, BuildingNo = data.BuildingNo, ApartmentNo = data.ApartmentNo, PostalCode = data.PostalCode, City = data.City, CountryCode = "PL" });
        return ($"{name} · {address}", RegistryTone.Warning);
    }

    private static readonly (string Full, string Short)[] Forms =
    [
        ("SPÓŁKA Z OGRANICZONĄ ODPOWIEDZIALNOŚCIĄ", "SP Z O O"), ("SPÓŁKA KOMANDYTOWO AKCYJNA", "S K A"), ("SPÓŁKA KOMANDYTOWA", "SP K"),
        ("SPÓŁKA AKCYJNA", "S A"), ("SPÓŁKA JAWNA", "SP J"), ("SPÓŁKA CYWILNA", "S C")
    ];

    // Ta sama nazwa mimo różnego zapisu formy prawnej, wielkości liter, odstępów i znaków przestankowych.
    public static bool SameName(string? first, string? second)
    {
        static string Key(string? text) => Forms.Aggregate(Words(text), (name, form) => name.Replace(form.Full, form.Short, StringComparison.Ordinal)).Replace(" ", "", StringComparison.Ordinal);
        return Key(first) is { Length: > 0 } key && key == Key(second);
    }

    private static bool SameAddress(RegistryData data, DetailValues saved)
    {
        static string Street(string? text)
        {
            var words = Words(text);
            foreach (var prefix in new[] { "UL ", "ULICA " }) if (words.StartsWith(prefix, StringComparison.Ordinal)) return words[prefix.Length..];
            return words;
        }
        return Street(data.Street) == Street(saved.Street) && Number(data.BuildingNo) == Number(saved.BuildingNo) && Number(data.ApartmentNo) == Number(saved.ApartmentNo)
            && Number(data.PostalCode) == Number(saved.PostalCode) && Words(data.City) == Words(saved.City);
    }

    private static string Number(string? text) => string.Concat((text ?? "").Where(char.IsLetterOrDigit)).ToUpperInvariant();
    private static string Words(string? text)
    {
        var builder = new StringBuilder();
        foreach (var c in (text ?? "").ToUpper(CultureInfo.InvariantCulture))
            if (char.IsLetterOrDigit(c)) builder.Append(c);
            else if (builder.Length > 0 && builder[^1] != ' ') builder.Append(' ');
        return builder.ToString().Trim();
    }

    // Liczba z rzeczownikiem w odpowiedniej formie: 1 dokument, 2 dokumenty, 5 dokumentów, 22 dokumenty.
    public static string Count(int count, string one, string few, string many) => string.Create(CultureInfo.GetCultureInfo("pl-PL"),
        $"{count:N0} {(count == 1 ? one : count % 10 is >= 2 and <= 4 && count % 100 is not (>= 12 and <= 14) ? few : many)}");
}
