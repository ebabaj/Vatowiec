namespace Vatowiec.Core.Domain;

// ADR-067: otwarte słowniki kartoteki kontrahentów w bazie firmy — stanowisko/funkcja kontaktu i forma działalności.
// Pozycje programu mają stały Code (rozpoznanie po kodzie, nie po nazwie) i są nieusuwalne; pozostałe
// pozycje dodaje użytkownik i może usunąć nieużywaną. Nazwy unikalne bez względu na wielkość liter (indeks w bazie).
public abstract class ContractorDictionaryItem
{
    public const int NameMaxLength = 100;

    protected ContractorDictionaryItem() { }
    protected ContractorDictionaryItem(string name) => Update(name, true);

    public int Id { get; private set; }
    public string? Code { get; private set; }
    public string Name { get; private set; } = "";
    public bool IsActive { get; private set; } = true;
    public byte[] RowVersion { get; private set; } = [];
    public bool IsSystem => Code is not null;

    public void Update(string name, bool isActive)
    {
        Name = EntityText.Required(name, NameMaxLength, nameof(name));
        IsActive = isActive;
    }
}

public sealed class ContactPosition : ContractorDictionaryItem
{
    private ContactPosition() { }
    public ContactPosition(string name) : base(name) { }

    public const string OwnerCode = "OWNER";
    public const string JpkContactCode = "JPK_CONTACT";
    // Stałe Id pozycji programu (wstawiane przez migrację) — filtrowany indeks „jeden kontakt Dla JPK” używa Id.
    public const int OwnerId = 1;
    public const int JpkContactId = 2;
}

public sealed class LegalForm : ContractorDictionaryItem
{
    private LegalForm() { }
    public LegalForm(string name) : base(name) { }

    public const string NaturalPersonCode = "PERSON";
    public const int NaturalPersonId = 1;
}
