using System.Globalization;
using System.Text.Json;
using Vatowiec.SharedContracts;

namespace Vatowiec.Core.Application;

public sealed record ContractorChangeEvent(Guid Id, DateTimeOffset At, string Actor, string RecordType, string? BeforeJson, string AfterJson);

// Nazwy pozycji słowników i kontrahentów, na które wskazują identyfikatory w migawkach (nazwy dzisiejsze).
public sealed record ContractorChangeNames(IReadOnlyDictionary<int, string> AddressTypes, IReadOnlyDictionary<int, string> Positions,
    IReadOnlyDictionary<int, string> LegalForms, IReadOnlyDictionary<string, string> PaymentMethods, IReadOnlyDictionary<int, string> Contractors);

// ADR-092 §11.9: opis zdarzeń audit.ContractorChanges po polsku — zmiana daje wiersz na każde zmienione pole, dodanie jeden wiersz
// z najważniejszą treścią. PESEL jest pomijany bez prawa do niego. Nieznany rodzaj rekordu daje sam fakt zmiany, bez kodów i treści.
public static class ContractorChangeText
{
    private static readonly CultureInfo Polish = CultureInfo.GetCultureInfo("pl-PL");

    private static readonly Dictionary<string, (string Key, string Label)[]> Fields = new(StringComparer.Ordinal)
    {
        ["Contractor"] = [("Code", "Kod"), ("Name", "Nazwa"), ("TaxId", "NIP / nr podatkowy"), ("VatEuId", "VAT UE"), ("KsefIdWew", "IDWew (KSeF)"),
            ("Regon", "REGON"), ("Krs", "KRS"), ("Bdo", "BDO"), ("Pesel", "PESEL"), ("CountryCode", "Kraj"), ("LegalFormId", "Forma działalności"),
            ("ParentId", "Nadrzędny"), ("IsRelatedParty", "Podmiot powiązany (TP)"), ("VatByReceipt", "VAT według daty otrzymania"), ("IsActive", "Status")],
        ["ContractorName"] = [("Name", "Nazwa"), ("ValidFrom", "Obowiązuje od")],
        ["ContractorAddress"] = [("AddressTypeId", "Rodzaj adresu"), ("Name", "Nazwa"), ("Street", "Ulica"), ("BuildingNo", "Nr domu"), ("ApartmentNo", "Nr lokalu"),
            ("PostalCode", "Kod pocztowy"), ("City", "Miejscowość"), ("Region", "Województwo / region"), ("CountryCode", "Kraj"), ("ValidFrom", "Obowiązuje od"),
            ("IsDefault", "Preferowany"), ("IsActive", "Status")],
        ["ContractorContact"] = [("FirstName", "Imię"), ("Name", "Nazwisko / nazwa kontaktu"), ("PositionId", "Stanowisko"), ("Email", "E-mail"), ("Phone", "Telefon"),
            ("BirthDate", "Data urodzenia"), ("Street", "Ulica"), ("BuildingNo", "Nr domu"), ("ApartmentNo", "Nr lokalu"), ("PostalCode", "Kod pocztowy"),
            ("City", "Miejscowość"), ("CountryCode", "Kraj"), ("TaxOfficeCode", "Urząd skarbowy (PIT)"), ("TaxId", "NIP właściciela"), ("OwnerTerms", "Udział i opodatkowanie"), ("Notes", "Uwagi")],
        ["ContractorBankAccount"] = [("AccountNumber", "Numer rachunku"), ("CurrencyCode", "Waluta"), ("BankName", "Bank"), ("Bic", "BIC/SWIFT"),
            ("AccountHolderName", "Właściciel"), ("Name", "Nazwa"), ("IsDefault", "Domyślny"), ("IsActive", "Status"), ("Notes", "Uwagi")],
        ["ContractorTradeTerms"] = [("PaymentDays", "Termin płatności (dni)"), ("PaymentMethodCode", "Sposób płatności"), ("CurrencyCode", "Waluta"),
            ("DiscountPercent", "Rabat (%)"), ("Notes", "Uwagi")],
        ["ContractorCreditLimit"] = [("CurrencyCode", "Waluta"), ("Amount", "Kwota limitu"), ("IsActive", "Status")],
        ["ContractorNumberRepair"] = [("Scope", "Zakres"), ("From", "Dokumenty od"), ("Changed", "Zmienione dokumenty"), ("Kept", "Dokumenty z dawnym numerem"), ("Reason", "Ustalenie")]
    };

    public static ContractorChangeItem[] Rows(ContractorChangeEvent change, ContractorChangeNames names, bool withPesel)
    {
        var after = Parse(change.AfterJson);
        var before = change.BeforeJson is null ? default : Parse(change.BeforeJson);
        var subject = Subject(change.RecordType, after, names);
        ContractorChangeItem Row(string field, string? was, string? now) => new(change.Id, change.At, change.Actor, subject, field, was, now);
        if (!Fields.TryGetValue(change.RecordType, out var fields)) return [Row(change.BeforeJson is null ? "Dodano" : "Zmieniono", null, null)];
        if (change.BeforeJson is null) return [Row("Dodano", null, Content(change.RecordType, after, fields, names))];
        return [.. fields.Where(x => withPesel || x.Key != "Pesel")
            .Select(x => (x.Label, Was: Value(before, x.Key, names), Now: Value(after, x.Key, names)))
            .Where(x => !string.Equals(x.Was, x.Now, StringComparison.Ordinal)).Select(x => Row(x.Label, x.Was, x.Now))];
    }

    // Kontrahenci nadrzędni z migawek — do odczytania ich nazw jednym zapytaniem.
    public static int[] ParentIds(IEnumerable<ContractorChangeEvent> changes) => [.. changes.Where(x => x.RecordType == "Contractor")
        .SelectMany(x => new[] { x.BeforeJson, x.AfterJson }).OfType<string>().Select(x => Int(Parse(x), "ParentId")).OfType<int>().Distinct()];

    private static string Subject(string type, JsonElement data, ContractorChangeNames names)
    {
        string With(string label, string? detail) => string.IsNullOrEmpty(detail) ? label : $"{label} — {detail}";
        return type switch
        {
            "Contractor" => "Dane główne",
            "ContractorName" => "Historia nazwy",
            "ContractorNumberRepair" => "Naprawa numeru",
            "ContractorAddress" => With("Adres", Value(data, "AddressTypeId", names)),
            "ContractorContact" => With("Kontakt", Join(" ", Value(data, "FirstName", names), Value(data, "Name", names))),
            "ContractorBankAccount" => With("Rachunek", Value(data, "AccountNumber", names)),
            "ContractorTradeTerms" => With("Warunki płatności", Direction(data)),
            "ContractorCreditLimit" => With("Limit kupiecki", Join(", ", Direction(data), Value(data, "CurrencyCode", names))),
            _ => "Inne dane"
        };
    }

    private static string? Content(string type, JsonElement data, (string Key, string Label)[] fields, ContractorChangeNames names)
    {
        string? Of(string key) => Value(data, key, names);
        var number = Join("/", Of("BuildingNo"), Of("ApartmentNo"));
        return type switch
        {
            "Contractor" => Join(", ", Of("Name"), Of("TaxId") is { } id ? "NIP / nr podatkowy " + id : null),
            "ContractorName" => Join(", obowiązuje od: ", Of("Name"), Of("ValidFrom")),
            "ContractorAddress" => Join(", ", Join(" ", Of("Street"), number), Join(" ", Of("PostalCode"), Of("City"))),
            "ContractorContact" => Join(", ", Of("PositionId"), Of("Email"), Of("Phone")),
            "ContractorBankAccount" => Join(", ", Of("CurrencyCode"), Of("BankName")),
            _ => Join(", ", [.. fields.Where(x => x.Key != "IsActive").Select(x => Of(x.Key) is { } value ? $"{x.Label}: {value}" : null)])
        };
    }

    private static string? Value(JsonElement data, string key, ContractorChangeNames names)
    {
        if (!Has(data, key, out var value)) return key is "IsDefault" or "IsRelatedParty" or "VatByReceipt" ? "nie" : null;
        string Named(IReadOnlyDictionary<int, string> source) => value.TryGetInt32(out var id) && source.TryGetValue(id, out var name) ? name : "(pozycja usunięta ze słownika)";
        return key switch
        {
            "AddressTypeId" => Named(names.AddressTypes),
            "PositionId" => Named(names.Positions),
            "LegalFormId" => Named(names.LegalForms),
            "ParentId" => value.TryGetInt32(out var parent) && names.Contractors.TryGetValue(parent, out var contractor) ? contractor : "(kontrahent spoza kartoteki)",
            "PaymentMethodCode" => names.PaymentMethods.GetValueOrDefault(value.GetString() ?? "") ?? "(pozycja usunięta ze słownika)",
            "IsActive" => value.ValueKind == JsonValueKind.True ? "aktywny" : "nieaktywny",
            "IsDefault" or "IsRelatedParty" or "VatByReceipt" => value.ValueKind == JsonValueKind.True ? "tak" : "nie",
            "Scope" => NumberRepairScopes.Label(value.GetString()),
            "ValidFrom" or "BirthDate" or "From" => DateOnly.TryParseExact(value.GetString(), "yyyy-MM-dd", CultureInfo.InvariantCulture, DateTimeStyles.None, out var day)
                ? day == ContractorNameItem.Always ? "od zawsze" : day.ToString("dd.MM.yyyy", CultureInfo.InvariantCulture) : value.GetString(),
            "Phone" => PhoneNumberService.FormatForDisplay(value.GetString()),
            "OwnerTerms" => Terms(value),
            _ => value.ValueKind switch
            {
                JsonValueKind.Number => value.GetDecimal().ToString("#,##0.########", Polish),
                JsonValueKind.String => string.IsNullOrWhiteSpace(value.GetString()) ? null : value.GetString(),
                _ => null
            }
        };
    }

    private static string? Terms(JsonElement value)
    {
        var terms = value.Deserialize<OwnerTaxTerms[]>() ?? [];
        return Join("; ", [.. terms.OrderBy(x => x.FromPeriod).Select(x => $"od {x.FromPeriod % 100:00}.{x.FromPeriod / 100}: " + Join(", ",
            OwnerTaxRules.ShareText(x.ShareNumerator, x.ShareDenominator), x.IncomeTaxForm is { } form ? IncomeTaxForms.Label(form) : null,
            x.AdvancePayments is { } mode ? "zaliczki: " + AdvancePaymentModes.Label(mode).ToLower(Polish) : null))]);
    }

    private static string? Direction(JsonElement data) => !Has(data, "Direction", out var value) ? null : value.GetString() switch { "Sale" => "sprzedaż", "Purchase" => "zakup", _ => null };
    private static int? Int(JsonElement data, string key) => Has(data, key, out var value) && value.TryGetInt32(out var number) ? number : null;
    private static bool Has(JsonElement data, string key, out JsonElement value)
    {
        value = default;
        return data.ValueKind == JsonValueKind.Object && data.TryGetProperty(key, out value) && value.ValueKind != JsonValueKind.Null;
    }
    private static JsonElement Parse(string json) { using var document = JsonDocument.Parse(json); return document.RootElement.Clone(); }
    private static string? Join(string separator, params string?[] parts)
    {
        var text = string.Join(separator, parts.Where(x => !string.IsNullOrWhiteSpace(x)));
        return text.Length == 0 ? null : text;
    }
}
