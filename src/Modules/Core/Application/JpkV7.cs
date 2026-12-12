using System.Globalization;
using System.Text;
using System.Xml;
using System.Xml.Linq;
using Vatowiec.Core.Domain;
using Vatowiec.SharedContracts;

namespace Vatowiec.Core.Application;

// ADR-075: plik JPK_V7M(3) / JPK_V7K(3) — model, budowa XML i kontrola oficjalnym XSD. Bez EF: dane z bazy składa API.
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
    DateOnly? PaymentDueDate, DateOnly? PaidDate, IReadOnlyList<int> EntryIds)
{
    public bool IsInvoiceToReceipt => Markers.Contains("FP");
}

// Część deklaracyjna: kwoty w zł (TKwotaC), zaznaczenia „1”, tekst P_61 i P_ORDZU.
public sealed record JpkV7Declaration(IReadOnlyDictionary<string, long> Amounts, IReadOnlySet<string> Flags, string? OffsetTaxKind, string? Justification);

public sealed record JpkV7File(string Form, byte Purpose, string? TaxOfficeCode, int Year, int Month, DateTimeOffset CreatedAt, string? SystemName,
    JpkV7Subject Subject, JpkV7Declaration? Declaration, IReadOnlyList<JpkV7Row>? Sales, IReadOnlyList<JpkV7Row>? Purchases)
{
    public bool HasRecords => Sales is not null || Purchases is not null;
}

public sealed record JpkV7Build(byte[]? Content, IReadOnlyList<string> Errors);

public static class JpkV7Writer
{
    // Kolejność oznaczeń w SprzedazWiersz (XSD): GTU, potem procedury.
    private static readonly string[] SaleFlags =
        ["GTU_01", "GTU_02", "GTU_03", "GTU_04", "GTU_05", "GTU_06", "GTU_07", "GTU_08", "GTU_09", "GTU_10", "GTU_11", "GTU_12", "GTU_13",
         "WSTO_EE", "IED", "TP", "TT_WNT", "TT_D", "MR_T", "MR_UZ", "I_42", "I_63", "B_SPV", "B_SPV_DOSTAWA", "B_MPV_PROWIZJA"];
    private static readonly string[] SaleProofs = ["RO", "WEW", "FP"];
    private static readonly string[] PurchaseProofs = ["MK", "VAT_RR", "WEW"];
    private static readonly string[] SaleFields =
        ["K_10", "K_11", "K_12", "K_13", "K_14", "K_15", "K_16", "K_17", "K_18", "K_19", "K_20", "K_21", "K_22", "K_23", "K_24", "K_25", "K_26",
         "K_27", "K_28", "K_29", "K_30", "K_31", "K_32", "K_33", "K_34", "K_35", "K_36", "K_360", JpkV7Fields.SaleMargin];
    private static readonly string[] PurchaseFields = ["K_40", "K_41", "K_42", "K_43", "K_44", "K_45", "K_46", "K_47", JpkV7Fields.PurchaseMargin];
    // Pola występujące w XSD tylko parami (sekwencja obu elementów).
    private static readonly (string, string)[] RowPairs =
        [("K_15", "K_16"), ("K_17", "K_18"), ("K_19", "K_20"), ("K_23", "K_24"), ("K_25", "K_26"), ("K_27", "K_28"), ("K_29", "K_30"),
         ("K_31", "K_32"), ("K_40", "K_41"), ("K_42", "K_43")];

    public const string SystemNamePrefix = "VATowiec";
    // Dane osoby fizycznej (etd:TIdentyfikatorOsobyFizycznej2) są w przestrzeni nazw typów MF, Email i Telefon — wzoru.
    private static readonly XNamespace Etd = JpkV7Schema.TypesNamespace;

    public static JpkV7Build Build(JpkV7File file)
    {
        var errors = Check(file);
        if (errors.Count > 0) return new(null, errors);
        var document = WriteValidated(file);
        var schema = JpkV7Schema.Validate(document, file.Form);
        if (schema.Count > 0) return new(null, schema);
        using var stream = new MemoryStream();
        using (var writer = XmlWriter.Create(stream, new XmlWriterSettings { Encoding = new UTF8Encoding(false), Indent = true }))
            document.Save(writer);
        return new(stream.ToArray(), []);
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
        var s = file.Subject;
        if (s.TaxId is not { Length: 10 } nip || !nip.All(char.IsAsciiDigit)) errors.Add("NIP firmy (kontrahent 0) musi mieć 10 cyfr.");
        if (s.IsNaturalPerson)
        {
            if (string.IsNullOrWhiteSpace(s.FirstName)) errors.Add("Brak imienia w kontakcie „Właściciel” firmy.");
            if (string.IsNullOrWhiteSpace(s.LastName)) errors.Add("Brak nazwiska w kontakcie „Właściciel” firmy.");
            if (s.BirthDate is null) errors.Add("Brak daty urodzenia w kontakcie „Właściciel” firmy.");
        }
        else if (string.IsNullOrWhiteSpace(s.FullName)) errors.Add("Brak nazwy firmy (kontrahent 0).");
        else if (s.FullName.Trim().Length > 240) errors.Add("Nazwa firmy ma więcej niż 240 znaków (limit Podmiot1/PelnaNazwa).");
        if (s.Email is not { } email || email.Trim().Length is < 3 or > 255 || email.IndexOf('@', StringComparison.Ordinal) is <= 0 || email.Trim().EndsWith('@'))
            errors.Add("Brak adresu e-mail do JPK (kontakt „Dla JPK” firmy).");
        if (s.Phone is { Length: > 16 }) errors.Add("Telefon do JPK ma więcej niż 16 znaków.");
        foreach (var row in (file.Sales ?? []).Concat(file.Purchases ?? []))
        {
            var label = $"Wiersz {row.Lp} ({Side(row)})";
            if (string.IsNullOrWhiteSpace(row.DocumentNumber)) errors.Add($"{label} — brak numeru dowodu.");
            else if (row.DocumentNumber.Length > 256) errors.Add($"{label} — numer dowodu ma więcej niż 256 znaków.");
            if (row.Number.Length > 50) errors.Add($"{label} — numer podatkowy kontrahenta przekracza 50 znaków.");
            if (row.Name.Length > 512) errors.Add($"{label} — nazwa kontrahenta przekracza 512 znaków.");
            if (row.Amounts.Values.Any(x => decimal.Round(x, 2) != x)) errors.Add($"{label} — kwota ma więcej niż dwa miejsca dziesiętne.");
            if (row.Register == VatRegisterKind.Sale && ReliefError(row.Markers.Contains("KorektaPodstawyOpodt"),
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

    public static XDocument Write(JpkV7File file)
    {
        var errors = Check(file);
        if (errors.Count > 0) throw new InvalidOperationException(string.Join(Environment.NewLine, errors));
        return WriteValidated(file);
    }

    private static XDocument WriteValidated(JpkV7File file)
    {
        XNamespace t = JpkV7Schema.Namespace(file.Form);
        var monthly = file.Form == JpkV7Forms.Monthly;
        var header = new XElement(t + "Naglowek",
            new XElement(t + "KodFormularza", new XAttribute("kodSystemowy", monthly ? "JPK_V7M (3)" : "JPK_V7K (3)"), new XAttribute("wersjaSchemy", "1-0E"), "JPK_VAT"),
            new XElement(t + "WariantFormularza", 3),
            new XElement(t + "DataWytworzeniaJPK", file.CreatedAt.ToUniversalTime().ToString("yyyy-MM-dd'T'HH:mm:ss'Z'", CultureInfo.InvariantCulture)),
            string.IsNullOrWhiteSpace(file.SystemName) ? null : new XElement(t + "NazwaSystemu", file.SystemName.Trim()),
            new XElement(t + "CelZlozenia", new XAttribute("poz", "P_7"), file.Purpose),
            new XElement(t + "KodUrzedu", file.TaxOfficeCode),
            new XElement(t + "Rok", file.Year),
            new XElement(t + "Miesiac", file.Month));
        var s = file.Subject;
        var person = s.IsNaturalPerson
            ? new XElement(t + "OsobaFizyczna",
                new XElement(Etd + "NIP", s.TaxId), new XElement(Etd + "ImiePierwsze", FirstWord(s.FirstName)), new XElement(Etd + "Nazwisko", s.LastName!.Trim()),
                new XElement(Etd + "DataUrodzenia", Date(s.BirthDate!.Value)), new XElement(t + "Email", s.Email!.Trim()),
                string.IsNullOrWhiteSpace(s.Phone) ? null : new XElement(t + "Telefon", s.Phone.Trim()))
            : new XElement(t + "OsobaNiefizyczna",
                new XElement(t + "NIP", s.TaxId), new XElement(t + "PelnaNazwa", s.FullName!.Trim()), new XElement(t + "Email", s.Email!.Trim()),
                string.IsNullOrWhiteSpace(s.Phone) ? null : new XElement(t + "Telefon", s.Phone.Trim()));
        // Przestrzeń nazw wzoru (zależna od formy) jako domyślna — elementy bez prefiksu, jak w plikach przyjmowanych przez MF;
        // typy MF z prefiksem etd. Atrybuty (kodSystemowy, poz, rola) są bez przestrzeni nazw, więc domyślna ich nie dotyczy.
        var root = new XElement(t + "JPK", new XAttribute("xmlns", t.NamespaceName), new XAttribute(XNamespace.Xmlns + "etd", Etd.NamespaceName),
            header, new XElement(t + "Podmiot1", new XAttribute("rola", "Podatnik"), person));
        if (file.Declaration is { } declaration) root.Add(Declaration(t, file, declaration));
        if (file.HasRecords) root.Add(Records(t, file.Sales ?? [], file.Purchases ?? []));
        return new XDocument(new XDeclaration("1.0", "UTF-8", null), root);
    }

    private static string FirstWord(string? text) => (text ?? "").Trim().Split(' ', StringSplitOptions.RemoveEmptyEntries).FirstOrDefault() ?? "";

    private static XElement Declaration(XNamespace t, JpkV7File file, JpkV7Declaration d)
    {
        var monthly = file.Form == JpkV7Forms.Monthly;
        var header = new XElement(t + "Naglowek",
            new XElement(t + "KodFormularzaDekl", new XAttribute("kodSystemowy", monthly ? "VAT-7 (23)" : "VAT-7K (17)"), new XAttribute("kodPodatku", "VAT"),
                new XAttribute("rodzajZobowiazania", "Z"), new XAttribute("wersjaSchemy", "1-0E"), monthly ? "VAT-7" : "VAT-7K"),
            new XElement(t + "WariantFormularzaDekl", monthly ? 23 : 17),
            monthly ? null : new XElement(t + "Kwartal", (file.Month - 1) / 3 + 1));
        var positions = new XElement(t + "PozycjeSzczegolowe");
        foreach (var field in JpkV7DeclarationCalculator.Order)
        {
            if (d.Amounts.TryGetValue(field, out var amount)) positions.Add(new XElement(t + field, amount.ToString(CultureInfo.InvariantCulture)));
            else if (d.Flags.Contains(field)) positions.Add(new XElement(t + field, 1));
            else if (field == "P_61" && d.OffsetTaxKind is { } kind) positions.Add(new XElement(t + field, kind));
            else if (field == "P_ORDZU" && d.Justification is { } text) positions.Add(new XElement(t + field, text));
        }
        return new XElement(t + "Deklaracja", header, positions, new XElement(t + "Pouczenia", 1));
    }

    private static XElement Records(XNamespace t, IReadOnlyList<JpkV7Row> sales, IReadOnlyList<JpkV7Row> purchases)
    {
        var records = new XElement(t + "Ewidencja");
        foreach (var row in sales)
        {
            var element = new XElement(t + "SprzedazWiersz", new XElement(t + "LpSprzedazy", row.Lp));
            Counterparty(t, element, row, "NrKontrahenta", "NazwaKontrahenta");
            element.Add(new XElement(t + "DowodSprzedazy", row.DocumentNumber), new XElement(t + "DataWystawienia", Date(row.IssueDate)));
            if (row.SecondDate is { } sale && sale != row.IssueDate) element.Add(new XElement(t + "DataSprzedazy", Date(sale)));
            element.Add(Ksef(t, row.KsefMarker));
            if (SaleProofs.FirstOrDefault(row.Markers.Contains) is { } proof) element.Add(new XElement(t + "TypDokumentu", proof));
            foreach (var flag in SaleFlags.Where(row.Markers.Contains)) element.Add(new XElement(t + flag, 1));
            if (row.Markers.Contains("KorektaPodstawyOpodt"))
                element.Add(new XElement(t + "KorektaPodstawyOpodt", 1), row.PaidDate is { } paid
                    ? new XElement(t + "DataZaplaty", Date(paid)) : new XElement(t + "TerminPlatnosci", Date(row.PaymentDueDate!.Value)));
            Amounts(t, element, row, SaleFields);
            records.Add(element);
        }
        records.Add(new XElement(t + "SprzedazCtrl", new XElement(t + "LiczbaWierszySprzedazy", sales.Count),
            new XElement(t + "PodatekNalezny", Money(OutputTax(sales)))));
        foreach (var row in purchases)
        {
            var element = new XElement(t + "ZakupWiersz", new XElement(t + "LpZakupu", row.Lp));
            Counterparty(t, element, row, "NrDostawcy", "NazwaDostawcy");
            element.Add(new XElement(t + "DowodZakupu", row.DocumentNumber), new XElement(t + "DataZakupu", Date(row.IssueDate)));
            if (row.SecondDate is { } received && received != row.IssueDate) element.Add(new XElement(t + "DataWplywu", Date(received)));
            element.Add(Ksef(t, row.KsefMarker));
            if (PurchaseProofs.FirstOrDefault(row.Markers.Contains) is { } proof) element.Add(new XElement(t + "DokumentZakupu", proof));
            if (row.Markers.Contains("IMP")) element.Add(new XElement(t + "IMP", 1));
            Amounts(t, element, row, PurchaseFields);
            records.Add(element);
        }
        records.Add(new XElement(t + "ZakupCtrl", new XElement(t + "LiczbaWierszyZakupow", purchases.Count),
            new XElement(t + "PodatekNaliczony", Money(InputTax(purchases)))));
        return records;
    }

    // Sumy kontrolne (opisy PodatekNalezny / PodatekNaliczony w XSD): należny bez wierszy FP.
    public static decimal OutputTax(IEnumerable<JpkV7Row> sales) => sales.Where(x => !x.IsInvoiceToReceipt)
        .Sum(x => JpkV7Fields.SaleTaxPlus.Sum(f => A(x, f)) - JpkV7Fields.SaleTaxMinus.Sum(f => A(x, f)));
    public static decimal InputTax(IEnumerable<JpkV7Row> purchases) => purchases.Sum(x => JpkV7Fields.PurchaseTax.Sum(f => A(x, f)));

    private static decimal A(JpkV7Row row, string field) => row.Amounts.TryGetValue(field, out var value) ? value : 0m;

    private static void Counterparty(XNamespace t, XElement element, JpkV7Row row, string number, string name)
    {
        if (row.CountryCode is { Length: > 0 } country) element.Add(new XElement(t + "KodKrajuNadaniaTIN", country));
        element.Add(new XElement(t + number, Text(row.Number)), new XElement(t + name, Text(row.Name)));
    }

    private static XElement Ksef(XNamespace t, string marker) =>
        JpkV7Fields.KsefMarkers.Contains(marker) ? new XElement(t + marker, 1) : new XElement(t + "NrKSeF", marker);

    private static void Amounts(XNamespace t, XElement element, JpkV7Row row, string[] fields)
    {
        var present = new HashSet<string>(row.Amounts.Where(x => x.Value != 0m).Select(x => x.Key), StringComparer.Ordinal);
        foreach (var (first, second) in RowPairs)
            if (row.Amounts.ContainsKey(first) || row.Amounts.ContainsKey(second)) { present.Add(first); present.Add(second); }
        foreach (var field in fields.Where(present.Contains)) element.Add(new XElement(t + field, Money(A(row, field))));
    }

    private static string Text(string? value)
    {
        var text = string.Join(' ', (value ?? "").Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries));
        return text.Length == 0 ? "BRAK" : text;
    }

    private static string Date(DateOnly date) => date.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture);
    private static string Money(decimal value) => value.ToString("0.00", CultureInfo.InvariantCulture);
}
