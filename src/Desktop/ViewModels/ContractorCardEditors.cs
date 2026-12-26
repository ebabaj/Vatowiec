using System.Text.Json;
using Vatowiec.Desktop.Services;
using Vatowiec.SharedContracts;

namespace Vatowiec.Desktop.ViewModels;

// Szkice karty kontrahenta: dane główne (ContractorEditor) i pozycja — adres, kontakt, rachunek (DetailEditor).
public sealed class ContractorEditor : System.ComponentModel.INotifyPropertyChanged
{
    public event System.ComponentModel.PropertyChangedEventHandler? PropertyChanged;
    public ContractorEditor() { }
    public ContractorEditor(ContractorResponse row)
    {
        Id = row.Id;
        ParentId = row.ParentId;
        Code = row.Code ?? "";
        Name = row.Name;
        TaxId = row.TaxId ?? "";
        VatEuId = row.VatEuId ?? "";
        KsefIdWew = row.KsefIdWew ?? "";
        Regon = row.Regon ?? ""; Krs = row.Krs ?? ""; Bdo = row.Bdo ?? ""; Pesel = row.Pesel ?? "";
        CountryCode = row.CountryCode;
        IsActive = row.IsActive;
        IsRelatedParty = row.IsRelatedParty;
        VatByReceipt = row.VatByReceipt;
        LegalFormId = row.LegalFormId;
        RowVersion = row.RowVersion;
        IsNew = false;
        HasDocuments = row.HasDocuments;
        original = System.Text.Json.JsonSerializer.Serialize(Request());
    }
    public int Id { get; }
    public Guid OperationId { get; } = Guid.NewGuid();
    public int? ParentId { get; set; }
    public string Code { get; set; } = "";
    public string Name { get; set; } = "";
    private string taxId = "", vatEuId = "", ksefIdWew = "";
    private string regon = "", krs = "", bdo = "", pesel = "";
    public string Regon { get => regon; set { regon = value; PropertyChanged?.Invoke(this, new(nameof(Regon))); } }
    public string Krs { get => krs; set { krs = value; PropertyChanged?.Invoke(this, new(nameof(Krs))); } }
    public string Bdo { get => bdo; set { bdo = value; PropertyChanged?.Invoke(this, new(nameof(Bdo))); } }
    public string Pesel { get => pesel; set { pesel = value; PropertyChanged?.Invoke(this, new(nameof(Pesel))); } }
    public string TaxId { get => taxId; set { taxId = value; PropertyChanged?.Invoke(this, new(nameof(TaxId))); } }
    public string VatEuId { get => vatEuId; set { vatEuId = value; PropertyChanged?.Invoke(this, new(nameof(VatEuId))); } }
    public string KsefIdWew { get => ksefIdWew; set { ksefIdWew = value; PropertyChanged?.Invoke(this, new(nameof(KsefIdWew))); } }
    private string countryCode = "PL";
    public string CountryCode { get => countryCode; set { countryCode = value; PropertyChanged?.Invoke(this, new(nameof(CountryCode))); } }
    public bool IsActive { get; set; } = true;
    // ADR-067: podmiot powiązany (TP) i forma działalności ze słownika firmy.
    public bool IsRelatedParty { get; set; }
    public bool VatByReceipt { get; set; }
    private int? legalFormId;
    public int? LegalFormId { get => legalFormId; set { legalFormId = value; PropertyChanged?.Invoke(this, new(nameof(LegalFormId))); } }
    public bool IsNew { get; } = true;
    // ADR-062: kontrahent występuje na dokumentach — numerów tożsamości nie zmienia się (nowy podmiot).
    public bool HasDocuments { get; }
    public string? RowVersion { get; set; }
    private string? original;
    public bool IsDirty => original is null ? Code.Length != 0 || Name.Length != 0 || TaxId.Length != 0 || VatEuId.Length != 0 || KsefIdWew.Length != 0 || Regon.Length != 0 || Krs.Length != 0 || Bdo.Length != 0 || Pesel.Length != 0 || ParentId.HasValue || CountryCode != "PL" || !IsActive || IsRelatedParty || VatByReceipt || LegalFormId.HasValue
        : original != System.Text.Json.JsonSerializer.Serialize(Request());
    public string CodeError { get; private set; } = "";
    public string NameError { get; private set; } = "";
    public string CountryError { get; private set; } = "";
    public string ParentError { get; private set; } = "";
    public string TaxIdError { get; private set; } = "";
    public string VatEuIdError { get; private set; } = "";
    public string KsefIdWewError { get; private set; } = "";
    public string StandardIdentifierErrors { get; private set; } = "";
    public void SetErrors(Dictionary<string, string[]> errors)
    {
        StandardIdentifierErrors = string.Join(" ", new[] { "Regon", "Krs", "Bdo", "Pesel" }.Where(errors.ContainsKey).SelectMany(x => errors[x]));
        PropertyChanged?.Invoke(this, new(nameof(StandardIdentifierErrors)));
        CodeError = errors.TryGetValue("Code", out var code) ? string.Join(" ", code) : "";
        NameError = errors.TryGetValue("Name", out var name) ? string.Join(" ", name) : "";
        CountryError = errors.TryGetValue("CountryCode", out var country) ? string.Join(" ", country) : "";
        ParentError = errors.TryGetValue("ParentId", out var parent) ? string.Join(" ", parent) : "";
        TaxIdError = errors.TryGetValue("TaxId", out var tax) ? string.Join(" ", tax) : "";
        VatEuIdError = errors.TryGetValue("VatEuId", out var vat) ? string.Join(" ", vat) : "";
        KsefIdWewError = errors.TryGetValue("KsefIdWew", out var ksef) ? string.Join(" ", ksef) : "";
        PropertyChanged?.Invoke(this, new(nameof(TaxIdError)));
        PropertyChanged?.Invoke(this, new(nameof(VatEuIdError)));
        PropertyChanged?.Invoke(this, new(nameof(KsefIdWewError)));
        PropertyChanged?.Invoke(this, new(nameof(CodeError)));
        PropertyChanged?.Invoke(this, new(nameof(NameError)));
        PropertyChanged?.Invoke(this, new(nameof(CountryError)));
        PropertyChanged?.Invoke(this, new(nameof(ParentError)));
    }
    public void SetImportedName(string name) { Name = name; PropertyChanged?.Invoke(this, new(nameof(Name))); }
    public ContractorWriteRequest Request() => new(Id, Code, Name, CountryCode, IsActive, RowVersion, IsNew ? OperationId : null, ParentId, TaxId, VatEuId, KsefIdWew,
        Regon: Regon, Krs: Krs, Bdo: Bdo, Pesel: string.IsNullOrEmpty(Pesel) ? null : Pesel, IsRelatedParty: IsRelatedParty, LegalFormId: LegalFormId, VatByReceipt: VatByReceipt);
}

public sealed class DetailEditor : System.ComponentModel.INotifyPropertyChanged
{
    public event System.ComponentModel.PropertyChangedEventHandler? PropertyChanged;
    public DetailEditor(string kind) { Kind = kind; original = JsonSerializer.Serialize(Values()); }
    public DetailEditor(DetailResponse row)
    {
        Id = row.Id;
        Kind = row.Kind;
        RowVersion = row.RowVersion;
        foreach (var property in typeof(DetailValues).GetProperties()) GetType().GetProperty(property.Name)!.SetValue(this, property.GetValue(row.Data));
        storedPhone = row.Data.Phone;
        if (Kind == "contacts") Phone = PhoneNumberService.FormatForDisplay(storedPhone);
        original = JsonSerializer.Serialize(Values());
    }
    private readonly string original;
    private readonly string? storedPhone;
    public string Kind { get; }
    public int Id { get; }
    public Guid OperationId { get; } = Guid.NewGuid();
    public string? RowVersion { get; set; }
    public int AddressTypeId { get; set; } = 1;
    public string? Name { get; set; }
    public string? Street { get; set; }
    public string? BuildingNo { get; set; }
    public string? ApartmentNo { get; set; }
    public string? PostalCode { get; set; }
    public string? City { get; set; }
    public string? Region { get; set; }
    // ADR-050/052: data „obowiązuje od” adresu; ValidFromDate obsługuje kontrolkę kalendarza.
    public DateOnly? ValidFrom { get; set; }
    public DateTime? ValidFromDate
    {
        get => ValidFrom?.ToDateTime(TimeOnly.MinValue);
        set => ValidFrom = value is { } v ? DateOnly.FromDateTime(v.Date) : null;
    }
    public string? CountryCode { get; set; }
    public bool IsDefault { get; set; }
    public bool IsActive { get; set; } = true;
    // ADR-067: stanowisko ze słownika, imię i data urodzenia kontaktu (BirthDateValue — kontrolka kalendarza).
    public int? PositionId { get; set; }
    public string? FirstName { get; set; }
    public DateOnly? BirthDate { get; set; }
    public DateTime? BirthDateValue
    {
        get => BirthDate?.ToDateTime(TimeOnly.MinValue);
        set => BirthDate = value is { } v ? DateOnly.FromDateTime(v.Date) : null;
    }
    // ADR-084 §5.1: urząd skarbowy i udziały właściciela; OwnerTerms — wartość wierszy formularza (kopiowana jak inne pola).
    public string? TaxOfficeCode { get; set; }
    public string? TaxId { get; set; }
    public System.Collections.ObjectModel.ObservableCollection<OwnerTermRow> OwnerTermRows { get; } = [];
    public OwnerTaxTerms[]? OwnerTerms
    {
        get => OwnerTermRows.Count == 0 ? null : [.. OwnerTermRows.Select(x => x.Value())];
        set { OwnerTermRows.Clear(); foreach (var term in value ?? []) OwnerTermRows.Add(new OwnerTermRow(term)); }
    }
    public string? Email { get; set; }
    public string? Phone { get; set; }
    public string? Notes { get; set; }
    private string? accountNumber;
    public string? AccountNumber
    {
        get => accountNumber;
        set { if (accountNumber == value) return; accountNumber = value; PropertyChanged?.Invoke(this, new(nameof(AccountNumber))); }
    }
    private string? bankName;
    public string? BankName
    {
        get => bankName;
        set { if (bankName == value) return; bankName = value; PropertyChanged?.Invoke(this, new(nameof(BankName))); }
    }
    private string? bic;
    public string? Bic
    {
        get => bic;
        set { if (bic == value) return; bic = value; PropertyChanged?.Invoke(this, new(nameof(Bic))); }
    }
    public string? CurrencyCode { get; set; }
    public string? AccountHolderName { get; set; }
    public Dictionary<string, string> Errors { get; private set; } = typeof(DetailValues).GetProperties().ToDictionary(x => x.Name, _ => "");
    public bool HasErrors => Errors.Values.Any(x => x.Length != 0);
    public void SetErrors(Dictionary<string, string[]> errors)
    {
        Errors = Errors.Keys.ToDictionary(key => key, key => errors.TryGetValue(key, out var messages) ? string.Join(" ", messages) : "");
        PropertyChanged?.Invoke(this, new(nameof(Errors)));
    }
    public bool IsDirty => original != JsonSerializer.Serialize(Values());
    public DetailValues Values()
    {
        var values = new DetailValues();
        foreach (var property in typeof(DetailValues).GetProperties()) property.SetValue(values, GetType().GetProperty(property.Name)!.GetValue(this));
        return values;
    }
    public Dictionary<string, string[]> Validate() => DetailValidation.Validate(Kind, Values(), Id == 0 ? null : new() { Phone = storedPhone });
    public DetailWriteRequest Request()
    {
        var data = Values();
        if (Kind == "contacts") data = data with
        {
            Phone = Id == 0
            ? PhoneNumberService.NormalizeForStorage(Phone) : PhoneNumberService.NormalizeForUpdate(Phone, storedPhone)
        };
        return new(Id, data, RowVersion, Id == 0 ? OperationId : null);
    }
    public string Summary() => $"Nazwa: {Name}\nAdres: {Street} {BuildingNo}/{ApartmentNo}, {PostalCode} {City}, {Region} {CountryCode}\nRodzaj: {AddressTypeId}; preferowany: {IsDefault}; aktywny: {IsActive}\nKontakt: {FirstName} {Name} · stanowisko {PositionId} · {Email} · {Phone}\nWłaściciel: NIP {TaxId} · urząd {TaxOfficeCode} · udział {string.Join("; ", OwnerTermRows.Select(x => $"od {x.From} — {x.Share}, {x.Form.Label}, {x.Advance.Label}"))}\nRachunek: {AccountNumber} · {BankName} · {Bic} · {CurrencyCode ?? "bez waluty"} · {AccountHolderName}\nUwagi: {Notes}";
}
