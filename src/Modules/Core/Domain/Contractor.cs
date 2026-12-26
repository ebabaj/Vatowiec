namespace Vatowiec.Core.Domain;

public sealed class Contractor : ITrackedEntity
{
    // ADR-049/050: Twoja firma jest kontrahentem o Id 0. Rekord zakłada migracja; nazwę
    // zastępczą provisioning zamienia na nazwę firmy. Rekordu 0 nie można wyłączyć.
    public const int OwnCompanyId = 0;
    public const string OwnCompanyPlaceholderName = "Moja firma";

    private Contractor() { }

    // Kod (nazwa skrócona) jest opcjonalny: nadaje go wyłącznie użytkownik, a kontrahent z kodem jest
    // w kartotece (ADR-058). Bez kodu — tylko w bazie, przy dokumentach.
    public Contractor(string? code, string name, string countryCode, string? taxId = null,
        string? vatEuId = null, string? ksefIdWew = null, int? parentId = null)
    {
        Code = EntityText.Optional(code, 64, nameof(code))?.ToUpperInvariant();
        Rename(name);
        // ADR-050: pierwsza nazwa nowego kontrahenta obowiązuje „od zawsze”.
        names.Add(new ContractorName(ContractorName.Always, Name));
        CountryCode = EntityText.Required(countryCode, 2, nameof(countryCode)).ToUpperInvariant();
        if (CountryCode.Length != 2 || CountryCode.Any(c => c is < 'A' or > 'Z'))
        {
            throw new ArgumentException("Kod kraju musi zawierać dwie litery ASCII.", nameof(countryCode));
        }

        TaxId = EntityText.Optional(taxId, 100, nameof(taxId));
        VatEuId = EntityText.Optional(vatEuId, 100, nameof(vatEuId));
        KsefIdWew = EntityText.Optional(ksefIdWew, 100, nameof(ksefIdWew));
        SetParent(parentId);
    }

    public int Id { get; private set; }
    public int? ParentId { get; private set; }
    public string? Code { get; private set; }
    public string CountryCode { get; private set; } = null!;
    public string? TaxId { get; private set; }
    public string? VatEuId { get; private set; }
    public string? KsefIdWew { get; private set; }
    public string? Regon { get; private set; }
    public string? Krs { get; private set; }
    public string? Bdo { get; private set; }
    public string? Pesel { get; private set; }
    // ADR-050: numer EORI (pole NrEORI w FA(3)), bez historii.
    public string? EoriNumber { get; private set; }
    // ADR-067: podmiot powiązany (TP) — bez dat obowiązywania, historia tylko w audycie; forma działalności ze słownika firmy.
    public bool IsRelatedParty { get; private set; }
    // ADR-069 §7.3: zakupy z obowiązkiem podatkowym z chwilą wystawienia faktury (art. 19a ust. 5 pkt 4) — telefon, internet, prąd, najem, leasing.
    public bool VatByReceipt { get; private set; }
    public int? LegalFormId { get; private set; }
    public bool IsActive { get; private set; } = true;
    public DateTimeOffset CreatedAtUtc { get; private set; }
    public DateTimeOffset UpdatedAtUtc { get; private set; }
    public byte[] RowVersion { get; private set; } = [];

    // ADR-050: nazwa obowiązująca dziś. W bazie to kolumna wyliczana z core.ContractorNames;
    // zmiana Name zapisanego kontrahenta poprawia wpis obowiązujący dziś (CompanyDbContext),
    // a nowy wpis z datą dodaje się osobno (ContractorName).
    public string Name { get; private set; } = null!;
    private readonly List<ContractorName> names = [];
    public IReadOnlyCollection<ContractorName> Names => names;

    public void Rename(string name)
    {
        Name = EntityText.Required(name, ContractorName.MaxLength, nameof(name));
        foreach (var pending in names.Where(x => x.Id == 0)) pending.Rename(Name);
    }

    public void SetParent(int? parentId)
    {
        if (parentId is <= 0 || (Id > 0 && parentId == Id))
            throw new ArgumentException("Nieprawidłowy rekord nadrzędny.", nameof(parentId));
        ParentId = parentId;
    }

    public void SetIdentifiers(string? taxId, string? vatEuId, string? ksefIdWew)
    {
        var tax = EntityText.Optional(taxId, 100, nameof(taxId));
        var vat = EntityText.Optional(vatEuId, 100, nameof(vatEuId));
        var ksef = EntityText.Optional(ksefIdWew, 100, nameof(ksefIdWew));
        TaxId = tax; VatEuId = vat; KsefIdWew = ksef;
    }

    public void SetStandardIdentifiers(string? regon, string? krs, string? bdo, string? pesel)
    {
        var r = EntityText.Optional(regon, 100, nameof(regon));
        var k = EntityText.Optional(krs, 100, nameof(krs));
        var b = EntityText.Optional(bdo, 100, nameof(bdo));
        var p = EntityText.Optional(pesel, 100, nameof(pesel));
        Regon = r; Krs = k; Bdo = b; Pesel = p;
    }

    public void SetEoriNumber(string? eoriNumber) => EoriNumber = EntityText.Optional(eoriNumber, 256, nameof(eoriNumber));

    public void SetTaxProfile(bool isRelatedParty, int? legalFormId)
    {
        if (legalFormId is <= 0) throw new ArgumentException("Nieprawidłowa forma działalności.", nameof(legalFormId));
        IsRelatedParty = isRelatedParty;
        LegalFormId = legalFormId;
    }

    public void SetVatByReceipt(bool value) => VatByReceipt = value;

    public void Update(string? code, string name, string countryCode, bool isActive)
    {
        // Waliduj całość przed zmianą stanu encji.
        var valid = new Contractor(code, name, countryCode);
        Code = valid.Code;
        Name = valid.Name;
        CountryCode = valid.CountryCode;
        IsActive = isActive;
    }
}
