namespace Vatowiec.SharedContracts;

public sealed record IdentifierCheck(string Field, string? Normalized, string Status, string Message,
    string RuleVersion, bool FormatChecked, bool ChecksumChecked)
{
    public override string ToString() => $"{Field}: {Status} — {Message} [{RuleVersion}]";
}
public sealed record IdentifierDuplicate(string Field, int Id, string? Code, string Name, string RowVersion);
public sealed record IdentifierPreview(IdentifierCheck[] Checks, IdentifierDuplicate[] Duplicates, string WarningHash,
    bool NeedsWarning)
{
    public override string ToString() => string.Join("\n", Checks.Select(x => $"{x.Field}: {(x.Field == "Pesel" ? "(dane chronione)" : x.Normalized ?? "(pusto)")} — {x.Message} [{x.RuleVersion}]")) +
        (Duplicates.Length == 0 ? "" : "\nDuplikaty:\n" + string.Join("\n", Duplicates.Select(x => $"{x.Field}: {x.Code} — {x.Name} (Id {x.Id})")));
}

// ADR-059: TaxId/VatEuId/CountryCode — numery z formularza (także niezapisane); brak (null) = wartości zapisane.
public sealed record VerificationRequest(Guid OperationId, string Operation, string RowVersion,
    int? BankAccountId = null, string? BankRowVersion = null, DateOnly? StateDate = null,
    string? TaxId = null, string? VatEuId = null, string? CountryCode = null);
public sealed record RegistryData(string? Name = null, string? Address = null, string? Regon = null,
    string? VatStatus = null, string? Street = null, string? BuildingNo = null, string? ApartmentNo = null,
    string? PostalCode = null, string? City = null, string? CountryCode = null, DateOnly? ActivityEndDate = null,
    RegistryCandidate[]? Candidates = null,
    // Liczba rachunków w Wykazie podatników VAT; puste — odpowiedź jej nie podała (np. sprawdzenie samego statusu).
    int? AccountCount = null);

// ADR-051: podmiot z GUS, gdy dla jednego NIP jest ich kilka. Type: P/F — siedziba (jednostka
// prawna albo osoba fizyczna), LP/LF — jednostka lokalna. Score — zgodność nazwy z kartoteką (%).
public sealed record RegistryCandidate(string? Name, string? Regon, string? Type, string? Street = null, string? BuildingNo = null,
    string? ApartmentNo = null, string? PostalCode = null, string? City = null, int? Score = null, bool Suggested = false)
{
    [System.Text.Json.Serialization.JsonIgnore] public bool IsMainUnit => Type is "P" or "F";
    [System.Text.Json.Serialization.JsonIgnore] public string TypeLabel => Type switch { "P" or "F" => "siedziba", "LP" or "LF" => "jednostka lokalna", _ => "rodzaj nieznany" };
    [System.Text.Json.Serialization.JsonIgnore]
    public string AddressLabel => string.Join(" ", new[] { Street, BuildingNo + (ApartmentNo is { Length: > 0 } a ? "/" + a : ""), PostalCode, City }
        .Where(x => !string.IsNullOrWhiteSpace(x)));
    public RegistryData Data() => new(Name: Name, Regon: Regon, Street: Street, BuildingNo: BuildingNo, ApartmentNo: ApartmentNo,
        PostalCode: PostalCode, City: City, CountryCode: "PL");
    public override string ToString() => $"{Name} · REGON {Regon} · {TypeLabel} · {AddressLabel}" + (Score is { } s ? $" · zgodność nazwy {s}%" : "");
}

// ADR-051: porównanie nazw odporne na przesunięcia — odległość edycyjna (Levenshtein) po
// sprowadzeniu do wielkich liter i pominięciu znaków innych niż litery, cyfry i pojedyncze spacje.
public static class NameSimilarity
{
    public static string Normalize(string? text)
    {
        var builder = new System.Text.StringBuilder();
        foreach (var c in (text ?? "").ToUpperInvariant())
        {
            if (char.IsLetterOrDigit(c)) builder.Append(c);
            else if (char.IsWhiteSpace(c) && builder.Length > 0 && builder[^1] != ' ') builder.Append(' ');
        }
        return builder.ToString().Trim();
    }

    public static int Percent(string? first, string? second)
    {
        var a = Normalize(first); var b = Normalize(second);
        if (a.Length == 0 || b.Length == 0) return 0;
        var previous = new int[b.Length + 1]; var current = new int[b.Length + 1];
        for (var j = 0; j <= b.Length; j++) previous[j] = j;
        for (var i = 1; i <= a.Length; i++)
        {
            current[0] = i;
            for (var j = 1; j <= b.Length; j++)
                current[j] = Math.Min(Math.Min(current[j - 1] + 1, previous[j] + 1), previous[j - 1] + (a[i - 1] == b[j - 1] ? 0 : 1));
            (previous, current) = (current, previous);
        }
        return (int)Math.Round(100m * (1m - (decimal)previous[b.Length] / Math.Max(a.Length, b.Length)), MidpointRounding.AwayFromZero);
    }

    // Wskazanie podmiotu: dokładnie jeden z nazwą zgodną co najmniej w progu; przy kilku takich —
    // jedyna siedziba wśród nich (jednostki lokalne zwykle mają tę samą nazwę co siedziba).
    public static RegistryData Rank(RegistryData data, string? name, int threshold)
    {
        if (data.Candidates is not { Length: > 0 } candidates) return data;
        var scored = candidates.Select(x => x with { Score = Percent(name, x.Name), Suggested = false }).ToArray();
        var matching = scored.Where(x => x.Score >= threshold).ToArray();
        var pick = matching.Length == 1 ? matching[0] : matching.Where(x => x.IsMainUnit).ToArray() is { Length: 1 } main ? main[0] : null;
        return data with { Candidates = [.. scored.Select(x => ReferenceEquals(x, pick) ? x with { Suggested = true } : x)] };
    }

    public static RegistryCandidate? Suggested(RegistryData data) => data.Candidates?.SingleOrDefault(x => x.Suggested);
}
public sealed record VerificationResponse(Guid Id, Guid CompanyId, int ContractorId, int? BankAccountId,
    string Source, string Operation, string Environment, string? TaxId, string? VatEuId, string? AccountNumber,
    DateOnly? StateDate, DateTimeOffset StartedAtUtc, DateTimeOffset CompletedAtUtc, string Outcome,
    string ServiceStatus, string? ErrorCode, string Message, string? OfficeReference, RegistryData Data,
    string AdapterVersion, string RuleVersion, bool Executed)
{
    public override string ToString() => $"{StartedAtUtc.ToLocalTime():yyyy-MM-dd HH:mm:ss} · {Source}/{Operation} · {Environment}\n{Message}\n{TaxId ?? VatEuId} {AccountNumber}";
}
public sealed record RegistryEnvironmentResponse(string Mf, string Gus, string Vies)
{
    public string Label => $"MF: {Mf} · GUS: {Gus} · VIES: {Vies}. TEST/MOCK nie są urzędowym potwierdzeniem produkcyjnym.";
}

// Uwaga właściciela 2026-12-13: „przed sporządzeniem JPK chciałbym odpytać MF o status VAT wszystkich dostawców”.
// Dostawca = sprzedawca dokumentu z wierszem rejestru zakupu w miesiącach okresu. Operation — sprawdzenie, które da się
// wykonać: MfStatus (Wykaz podatników VAT MF, polski NIP z 10 cyfr) albo Vies (numer VAT UE spoza Polski); brak — Note
// mówi dlaczego. LastCheck — ostatnie takie sprawdzenie z historii kontrahenta (audit.ExternalVerifications).
public sealed record VatSupplierItem(int ContractorId, string? Code, string Name, string CountryCode, string? TaxId, string? VatEuId,
    string RowVersion, int Entries, string? Operation, string? Note, VerificationResponse? LastCheck);
