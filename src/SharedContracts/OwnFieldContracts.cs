namespace Vatowiec.SharedContracts;

// ADR-089 §5 i §12: pola własne — dane, których program nie zna. Miejsce: plik JPK (wartość podawana przy wytwarzaniu) albo rekord firmy.
// Nowe miejsce: stała tutaj, tabela w OwnColumns.PlaceOf, kolumna rekordu w core.OwnFieldValues (OwnFieldRecords) i ograniczenie CK_OwnFields_Place.
public static class OwnFieldPlaces
{
    public const string File = "File";
    public const string Kpir = "Kpir";
    public const string Revenue = "Revenue";
    public const string Asset = "Asset";
    public const string Contractor = "Contractor";
    public const string Address = "Address";
    public const string Contact = "Contact";
    public const string BankAccount = "BankAccount";
    public const string Product = "Product";
    public const string ProductGroup = "ProductGroup";
    public const string Document = "Document";
    public const string DocumentLine = "DocumentLine";
    public const string VatEntry = "VatEntry";
    public const string Inventory = "Inventory";
    // Kolejność na listach: dokumenty, kartoteki, ewidencje, plik JPK.
    public static readonly string[] All = [Document, DocumentLine, Contractor, Address, Contact, BankAccount, Product, ProductGroup, Asset, Kpir, Revenue, VatEntry, Inventory, File];
    // Dane kontrahentów mają prawa kartoteki, pozostałe miejsca — prawa dokumentów.
    public static bool IsContractor(string? place) => place is Contractor or Address or Contact or BankAccount;
    // Miejsca, których wartości mogą trafić do pliku JPK (JpkDataCatalog.IsIn).
    public static bool IsInJpk(string? place) => place is File or Kpir or Revenue or Asset or Contractor;
    public static string Label(string? x) => x switch
    {
        File => "plik JPK",
        Kpir => "wpis księgi",
        Revenue => "wpis ewidencji przychodów",
        Asset => "środek trwały",
        Contractor => "kontrahent",
        Address => "adres kontrahenta",
        Contact => "kontakt kontrahenta",
        BankAccount => "rachunek bankowy kontrahenta",
        Product => "towar lub usługa",
        ProductGroup => "grupa towarów",
        Document => "dokument",
        DocumentLine => "pozycja dokumentu",
        VatEntry => "wpis ewidencji VAT",
        Inventory => "spis z natury",
        _ => x ?? ""
    };
}

public static class OwnFieldKinds
{
    public const string Amount = "Amount";
    public const string Text = "Text";
    public const string Date = "Date";
    public const string Choice = "Choice";
    public static readonly string[] All = [Amount, Text, Date, Choice];
    public static string Label(string? x) => x switch { Amount => "kwota", Text => "tekst", Date => "data", Choice => "wybór z listy", _ => x ?? "" };
    public static JpkValueKind ValueKind(string? x) => x switch { Amount => JpkValueKind.Number, Date => JpkValueKind.Date, _ => JpkValueKind.Text };
}

// Name — nazwa w formułach (małe litery, cyfry i podkreślenia), Label — nazwa na ekranach, Options — pozycje listy wyboru.
public sealed record OwnField(string Place, string Name, string Label, string Kind, string[]? Options = null)
{
    public const int MaxText = 2000;

    // Uwagi do definicji pola; null — pole poprawne.
    public string? Problem()
    {
        if (!OwnFieldPlaces.All.Contains(Place)) return "Wybierz miejsce pola.";
        if (!OwnFieldKinds.All.Contains(Kind)) return "Wybierz rodzaj pola.";
        if (string.IsNullOrWhiteSpace(Label) || Label.Length > 100) return "Podaj nazwę pola na ekranach (najwyżej 100 znaków).";
        if (Name.Length is 0 or > 64 || !char.IsAsciiLetterLower(Name[0]) || !Name.All(x => char.IsAsciiLetterLower(x) || char.IsAsciiDigit(x) || x == '_'))
            return "Nazwa w formułach: małe litery bez polskich znaków, cyfry i podkreślenia, najwyżej 64 znaki, na początku litera.";
        if (Kind != OwnFieldKinds.Choice) return Options is { Length: > 0 } ? "Listę wartości ma tylko pole „wybór z listy”." : null;
        if (Options is not { Length: > 0 and <= 200 } list || list.Any(x => string.IsNullOrWhiteSpace(x) || x.Length > 200)) return "Podaj wartości listy (najwyżej 200, każda do 200 znaków).";
        return list.Distinct(StringComparer.Ordinal).Count() < list.Length ? "Wartości listy się powtarzają." : null;
    }

    // Uwaga do wartości; null — wartość pasuje do pola.
    public string? Problem(OwnValue value) => Kind switch
    {
        _ when value.IsEmpty => null,
        OwnFieldKinds.Amount => value.Amount is not { } x || value.Text is not null || value.Date is not null ? $"{Label}: podaj kwotę."
            : Math.Abs(x) >= 1_000_000_000_000_000m || decimal.Round(x, 8) != x ? $"{Label}: kwota jest za duża albo ma więcej niż osiem miejsc po przecinku." : null,
        OwnFieldKinds.Date => value.Date is not { Year: >= 1900 } || value.Text is not null || value.Amount is not null ? $"{Label}: podaj datę." : null,
        _ => value.Text is not { } text || value.Amount is not null || value.Date is not null ? $"{Label}: podaj tekst."
            : text.Length > MaxText ? $"{Label}: najwyżej {MaxText} znaków."
            : Kind == OwnFieldKinds.Choice && Options?.Contains(text.Trim()) != true ? $"{Label}: wybierz wartość z listy." : null
    };
}

// Wartość pola własnego; wypełniona jest część właściwa dla rodzaju pola (wybór z listy to tekst).
public sealed record OwnValue(string Name, decimal? Amount = null, string? Text = null, DateOnly? Date = null)
{
    public object? Value(string kind) => kind switch { OwnFieldKinds.Amount => Amount, OwnFieldKinds.Date => Date, _ => string.IsNullOrWhiteSpace(Text) ? null : Text.Trim() };
    public bool IsEmpty => Amount is null && Date is null && string.IsNullOrWhiteSpace(Text);
    public bool Same(OwnValue? other) => Amount == other?.Amount && Date == other?.Date && (Text ?? "") == (other?.Text ?? "");
}

// Wartości przy rekordach jednego miejsca. Fields — pola włączone przez administratora.
public sealed record OwnRecordValue(int RecordId, OwnValue Value);
public sealed record OwnFieldsResponse(OwnField[] Fields, OwnRecordValue[] Values);
// Zmiana jednego pola rekordu. Seen — wartość, którą widział użytkownik: konflikt tylko, gdy ktoś zmienił to samo pole.
public sealed record OwnValueChange(string Name, OwnValue? Seen, OwnValue? Value);
public sealed record OwnValuesRequest(OwnValueChange[] Changes);
