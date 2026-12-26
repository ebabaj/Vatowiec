namespace Vatowiec.Core.Domain;

public sealed class CompanyProfile : ICompanyEntity
{
    private CompanyProfile() { }

    public CompanyProfile(Guid companyId, string name, string? nip = null, string? regon = null)
    {
        CompanyId = EntityText.Id(companyId, nameof(companyId));
        Rename(name);
        Nip = EntityText.Optional(nip, 32, nameof(nip));
        Regon = EntityText.Optional(regon, 14, nameof(regon));
    }

    // PK i CHECK w SQL dopuszczają najwyżej jeden profil w fizycznej bazie.
    public byte SingletonKey { get; private set; } = 1;
    public Guid CompanyId { get; private set; }
    public string Name { get; private set; } = null!;
    public string? Nip { get; private set; }
    public string? Regon { get; private set; }
    public DateTimeOffset CreatedAtUtc { get; private set; }
    public DateTimeOffset UpdatedAtUtc { get; private set; }
    public byte[] RowVersion { get; private set; } = [];

    // ADR-067: parametry podatkowe firmy — kopie kodów US ze słownika System (bez FK między bazami)
    // i rodzaj pliku JPK_VAT (jedno ustawienie, historia w audit.CompanyProfileChanges).
    public string? VatTaxOfficeCode { get; private set; }
    public string? IncomeTaxOfficeCode { get; private set; }
    public JpkVatForm? JpkVatForm { get; private set; }
    // ADR-069 §7.6: łączenie zwykłych wierszy ewidencji jednego dokumentu w miesiącu w jeden wiersz pliku JPK.
    public bool JpkMergeEntryParts { get; private set; } = true;

    // ADR-079 §13 (decyzja właściciela 2026-12-13): ustawienia dokumentów firmy — liczba miejsc po przecinku wyświetlana
    // dla ilości i ceny pozycji (wartości dłuższe pokazują się w całości, program niczego nie zaokrągla) oraz pola
    // nagłówka formularza ukryte w nagłówku (są wtedy na zakładce „Szczegóły”).
    public byte DocumentQuantityDecimals { get; private set; } = 2;
    public byte DocumentPriceDecimals { get; private set; } = 2;
    public string? DocumentHiddenFields { get; private set; }

    // ADR-092 §11.24: stawka VAT podpowiadana przy zakupie, gdy nie wynika z kartoteki towarów i usług; null — podstawowa (kod „23”).
    public int? DefaultPurchaseVatRateId { get; set; }

    public void SetDocumentSettings(int quantityDecimals, int priceDecimals, IEnumerable<string> hiddenFields)
    {
        if (quantityDecimals is < 0 or > MaxQuantityDecimals) throw new ArgumentOutOfRangeException(nameof(quantityDecimals));
        if (priceDecimals is < 0 or > MaxPriceDecimals) throw new ArgumentOutOfRangeException(nameof(priceDecimals));
        var hidden = hiddenFields.Select(x => x.Trim()).Where(x => x.Length > 0).Distinct(StringComparer.Ordinal).Order(StringComparer.Ordinal).ToArray();
        if (hidden.Any(x => x.Length > 40 || !x.All(char.IsAsciiLetterOrDigit))) throw new ArgumentException("Nieprawidłowy identyfikator pola.", nameof(hiddenFields));
        var text = string.Join(",", hidden);
        if (text.Length > 400) throw new ArgumentException("Za dużo pól.", nameof(hiddenFields));
        DocumentQuantityDecimals = (byte)quantityDecimals;
        DocumentPriceDecimals = (byte)priceDecimals;
        DocumentHiddenFields = text.Length == 0 ? null : text;
    }

    // FA(3): ilość (TIlosci) ma do 6 miejsc po przecinku, cena (TKwotowy2) do 8.
    public const int MaxQuantityDecimals = 6, MaxPriceDecimals = 8;

    public void Rename(string name) => Name = EntityText.Required(name, 256, nameof(name));

    public void SetJpkMergeEntryParts(bool value) => JpkMergeEntryParts = value;

    public void SetTaxSettings(string? vatTaxOfficeCode, string? incomeTaxOfficeCode, JpkVatForm? jpkVatForm)
    {
        VatTaxOfficeCode = TaxOfficeCode(vatTaxOfficeCode, nameof(vatTaxOfficeCode));
        IncomeTaxOfficeCode = TaxOfficeCode(incomeTaxOfficeCode, nameof(incomeTaxOfficeCode));
        if (jpkVatForm is not null && !Enum.IsDefined(jpkVatForm.Value))
            throw new ArgumentException("Nieznany rodzaj pliku JPK_VAT.", nameof(jpkVatForm));
        JpkVatForm = jpkVatForm;
    }

    private static string? TaxOfficeCode(string? code, string parameter)
    {
        if (string.IsNullOrWhiteSpace(code)) return null;
        code = code.Trim();
        return code.Length == 4 && code.All(char.IsAsciiDigit) ? code : throw new ArgumentException("Kod urzędu skarbowego ma 4 cyfry.", parameter);
    }
}

// ADR-067: rodzaj pliku JPK_VAT firmy (wartości zapisywane w bazie — nie zmieniaj liczb).
public enum JpkVatForm : byte
{
    NotApplicable = 0,
    Monthly = 1,   // JPK_V7M
    Quarterly = 2  // JPK_V7K
}

// ADR-067: niezmienna historia zmian parametrów firmy (audit.CompanyProfileChanges).
public sealed class CompanyProfileChange
{
    private CompanyProfileChange() { }

    public CompanyProfileChange(Guid actorId, Guid actorIssuerId, string actorName, DateTimeOffset occurredAtUtc,
        string correlationId, string beforeJson, string afterJson)
    {
        Id = Guid.NewGuid();
        ActorId = EntityText.Id(actorId, nameof(actorId));
        ActorIssuerId = EntityText.Id(actorIssuerId, nameof(actorIssuerId));
        ActorName = EntityText.Required(actorName, 256, nameof(actorName));
        OccurredAtUtc = occurredAtUtc;
        CorrelationId = EntityText.Required(correlationId, 128, nameof(correlationId));
        BeforeJson = EntityText.Required(beforeJson, int.MaxValue, nameof(beforeJson));
        AfterJson = EntityText.Required(afterJson, int.MaxValue, nameof(afterJson));
    }

    public Guid Id { get; private set; }
    public Guid ActorId { get; private set; }
    public Guid ActorIssuerId { get; private set; }
    public string ActorName { get; private set; } = "";
    public DateTimeOffset OccurredAtUtc { get; private set; }
    public string CorrelationId { get; private set; } = "";
    public string BeforeJson { get; private set; } = "";
    public string AfterJson { get; private set; } = "";
}
