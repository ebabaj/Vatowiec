using System.Xml.Linq;
using Vatowiec.Core.Domain;
using Vatowiec.SharedContracts;

namespace Vatowiec.Core.Application;

// ADR-075: plik JPK_V7M(3) / JPK_V7K(3) — model i sprawdzenia przed budową; pola pliku opisuje JpkDefinitionDefaults (ADR-089). Bez EF: dane z bazy składa API.
// Kolejność elementów, pary pól i wzory — według XSD crd.gov.pl/wzor/2025/12/19/14090 (V7M) i …/14089 (V7K) oraz broszury
// MF „JPK_VAT z deklaracją od 1 lutego 2026 r.” (s. 4–6, 14–15, 42, 49–67, 69–75).
public static class JpkV7Forms
{
    public const string Monthly = "JPK_V7M", Quarterly = "JPK_V7K";
    public static bool IsKnown(string? form) => form is Monthly or Quarterly;
    // Forma JPK firmy (core.CompanyProfile.JpkVatForm, ADR-067): 1 — V7M, 2 — V7K, 0/brak — nie dotyczy.
    public static string? FromProfile(byte? value) => value switch { 1 => Monthly, 2 => Quarterly, _ => null };
}

// Dane podatnika (Podmiot1, ADR-067 §3.4).
public sealed record JpkV7Subject(string? TaxId, bool IsNaturalPerson, string? FullName, string? FirstName, string? LastName,
    DateOnly? BirthDate, string? Email, string? Phone);

// Wiersz pliku (SprzedazWiersz / ZakupWiersz) — po złożeniu wierszy ewidencji o wspólnej Lp. KsefMarker: numer KSeF
// albo OFF / BFK / DI. SecondDate: DataSprzedazy (sprzedaż) albo DataWplywu (zakup) — pomijana, gdy równa dacie wystawienia.
public sealed record JpkV7Row(string Register, int Lp, string? CountryCode, string Number, string Name, string DocumentNumber,
    DateOnly IssueDate, DateOnly? SecondDate, string KsefMarker, IReadOnlySet<string> Markers, IReadOnlyDictionary<string, decimal> Amounts,
    DateOnly? PaymentDueDate, DateOnly? PaidDate, IReadOnlyList<int> EntryIds, int? ContractorId = null)
{
    public bool IsInvoiceToReceipt => Markers.Contains(JpkV7Fields.InvoiceToReceipt);
}

// Część deklaracyjna: kwoty w zł (TKwotaC), zaznaczenia „1”, tekst P_61 i P_ORDZU.
public sealed record JpkV7Declaration(IReadOnlyDictionary<string, long> Amounts, IReadOnlySet<string> Flags, string? OffsetTaxKind, string? Justification);

public sealed record JpkV7File(string Form, byte Purpose, string? TaxOfficeCode, int Year, int Month, DateTimeOffset CreatedAt, string? SystemName,
    JpkV7Subject Subject, JpkV7Declaration? Declaration, IReadOnlyList<JpkV7Row>? Sales, IReadOnlyList<JpkV7Row>? Purchases)
{
    public bool HasRecords => Sales is not null || Purchases is not null;
}

public sealed record JpkV7Build(byte[]? Content, IReadOnlyList<string> Errors, XDocument? Document = null, IReadOnlyList<string>? Warnings = null);

public static class JpkV7Writer
{
    public const string SystemNamePrefix = "VATowiec";

    // Sprawdzenia programu, a potem budowa według definicji (ADR-089): własnej albo programu.
    public static JpkV7Build Build(JpkV7File file, JpkReadyDefinition? definition = null, IReadOnlyList<OwnField>? own = null, JpkFileData? data = null)
    {
        var errors = Check(file);
        if (errors.Count > 0) return new(null, errors);
        definition ??= JpkDefinitionBook.Program(file.Form, file.Year * 100 + file.Month)!.File;
        var build = definition.Build(data ?? JpkVatData.Create(file), own);
        string Text(JpkLedgerRemark x) => x.Subject is null ? x.Text : $"{x.Subject}: {x.Text}";
        return new(build.Content, [.. build.Remarks.Where(x => x.IsBlocking).Select(Text)], build.Document, [.. build.Remarks.Where(x => !x.IsBlocking).Select(Text)]);
    }

    // Kontrole przed budową — braki opisane po polsku (XSD podałby tylko nazwę elementu).
    public static List<string> Check(JpkV7File file)
    {
        var errors = new List<string>();
        if (!JpkV7Forms.IsKnown(file.Form)) errors.Add("Forma JPK firmy nie jest ustawiona (Ustawienia firmy → Podatki: JPK_V7M albo JPK_V7K).");
        if (file.Year * 100 + file.Month < JpkV7Fields.FirstPeriod)
            errors.Add("Wzór JPK_V7(3) dotyczy okresów od lutego 2026; wcześniejszych okresów program nie wytwarza.");
        if (file.Purpose is not (1 or 2)) errors.Add("Nieznany cel złożenia.");
        if (file.TaxOfficeCode is not { Length: 4 } office || !office.All(char.IsAsciiDigit))
            errors.Add("Brak kodu urzędu skarbowego (VAT) w parametrach firmy.");
        if (file.Declaration is null && !file.HasRecords) errors.Add("Plik musi zawierać ewidencję albo deklarację.");
        if (file.Form == JpkV7Forms.Quarterly && file.Declaration is not null && file.Month % 3 != 0)
            errors.Add("W JPK_V7K deklaracja za kwartał jest tylko w pliku za trzeci miesiąc kwartału.");
        errors.AddRange(JpkSubject.Errors(file.Subject, emailRequired: true));
        foreach (var row in (file.Sales ?? []).Concat(file.Purchases ?? []))
        {
            var label = $"Wiersz {row.Lp} ({Side(row)})";
            if (string.IsNullOrWhiteSpace(row.DocumentNumber)) errors.Add($"{label} — brak numeru dowodu.");
            else if (row.DocumentNumber.Length > 256) errors.Add($"{label} — numer dowodu ma więcej niż 256 znaków.");
            if (row.Number.Length > 50) errors.Add($"{label} — numer podatkowy kontrahenta przekracza 50 znaków.");
            if (row.Name.Length > 512) errors.Add($"{label} — nazwa kontrahenta przekracza 512 znaków.");
            if (row.Amounts.Values.Any(x => decimal.Round(x, 2) != x)) errors.Add($"{label} — kwota ma więcej niż dwa miejsca dziesiętne.");
            if (row.Register == VatRegisterKind.Sale && ReliefError(row.Markers.Contains(JpkV7Fields.BasisCorrection),
                row.PaymentDueDate, row.PaidDate, row.Amounts.Values) is { } problem) errors.Add($"{label} — {problem}");
            if (string.IsNullOrEmpty(row.KsefMarker)) errors.Add($"Wiersz {row.Lp} ({Side(row)}): brak numeru KSeF albo oznaczenia OFF / BFK / DI.");
        }
        return errors;
    }

    private static string Side(JpkV7Row row) => row.Register == VatRegisterKind.Purchase ? "zakup" : "sprzedaż";

    public static string? ReliefError(bool marked, DateOnly? due, DateOnly? paid, IEnumerable<decimal> amounts)
    {
        if (!marked) return due.HasValue || paid.HasValue ? "Data ulgi bez oznaczenia KorektaPodstawyOpodt." : null;
        if (due.HasValue == paid.HasValue) return "KorektaPodstawyOpodt wymaga dokładnie jednej daty (TerminPlatnosci albo DataZaplaty).";
        if (!amounts.Any(x => x != 0) || amounts.Any(x => due.HasValue ? x > 0 : x < 0))
            return "Zmniejszenie z terminem płatności wymaga kwot ujemnych, zwiększenie po zapłacie dodatnich.";
        return null;
    }

    // Sumy kontrolne (opisy PodatekNalezny / PodatekNaliczony w XSD): należny bez wierszy FP.
    public static decimal OutputTax(IEnumerable<JpkV7Row> sales) => sales.Where(x => !x.IsInvoiceToReceipt)
        .Sum(x => JpkV7Fields.SaleTaxPlus.Sum(f => A(x, f)) - JpkV7Fields.SaleTaxMinus.Sum(f => A(x, f)));
    public static decimal InputTax(IEnumerable<JpkV7Row> purchases) => purchases.Sum(x => JpkV7Fields.PurchaseTax.Sum(f => A(x, f)));

    private static decimal A(JpkV7Row row, string field) => row.Amounts.TryGetValue(field, out var value) ? value : 0m;
}
