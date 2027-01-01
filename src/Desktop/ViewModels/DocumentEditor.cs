using System.Collections.ObjectModel;
using System.ComponentModel;
using System.Globalization;
using System.Runtime.CompilerServices;
using System.Text.Json;
using Vatowiec.SharedContracts;

namespace Vatowiec.Desktop.ViewModels;

// ADR-049: formularz dokumentu. Edytor trzyma wartości jako tekst/daty i zamienia je na
// DocumentData dopiero przy zapisie. Wymagany jest tylko rodzaj dokumentu; reszta może być
// pusta. Program nie liczy ani nie sprawdza zgodności kwot — dokument wpisujemy jak wystawiono.

// Hint — dymek pozycji listy (np. nazwa rodzaju dokumentu przy samym symbolu, ADR-079 §13).
public sealed record Choice(int? Id, string Label, string? Hint = null)
{
    public override string ToString() => Label;
}

public sealed record TextChoice(string? Code, string Label)
{
    public override string ToString() => Label;
}

public abstract class EditorRow : INotifyPropertyChanged
{
    public event PropertyChangedEventHandler? PropertyChanged;
    protected void Set<T>(ref T field, T value, [CallerMemberName] string? name = null)
    {
        if (EqualityComparer<T>.Default.Equals(field, value)) return;
        field = value; PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(name));
    }
    protected void Notify(string name) => PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(name));
}

public static class DocumentText
{
    private static readonly CultureInfo Polish = CultureInfo.GetCultureInfo("pl-PL");
    public static string? Text(string? value) => string.IsNullOrWhiteSpace(value) ? null : value.Trim();
    public static string Format(decimal? value) => value?.ToString(CultureInfo.InvariantCulture).Replace('.', ',') ?? "";
    public static decimal? Decimal(string? value, string label)
    {
        if (string.IsNullOrWhiteSpace(value)) return null;
        if (UserNumbers.TryDecimal(UserNumbers.WithoutDigitSpaces(value), out var result)) return result;
        throw new ArgumentException($"{label}: wpisz liczbę, np. 1234,56.");
    }
    public static int? Int(string? value, string label)
    {
        if (string.IsNullOrWhiteSpace(value)) return null;
        if (int.TryParse(value.Trim(), NumberStyles.Integer, CultureInfo.InvariantCulture, out var result)) return result;
        throw new ArgumentException($"{label}: wpisz liczbę całkowitą.");
    }
    public static DateOnly? Date(DateTime? value) => value is { } d ? DateOnly.FromDateTime(d) : null;
    public static DateTime? Date(DateOnly? value) => value?.ToDateTime(TimeOnly.MinValue);
    public static string Date(DateOnly? value, string empty) => value?.ToString("dd.MM.yyyy", Polish) ?? empty;
    public static string Amount(decimal? value) => value?.ToString("#,##0.00", Polish) ?? "";
}


// ADR-079 §13 (decyzja właściciela 2026-12-13): ustawienia dokumentów firmy. Miejsca po przecinku ilości i ceny — tylko
// wyświetlanie: co najmniej tyle cyfr, a dłuższa wartość w całości (do granicy wzoru FA(3)), bez zaokrąglania.
public sealed record DocumentDisplaySettings(int QuantityDecimals, int PriceDecimals, IReadOnlySet<string> Hidden)
{
    private static readonly CultureInfo Polish = CultureInfo.GetCultureInfo("pl-PL");
    public static readonly DocumentDisplaySettings Default = new(DocumentHeaderFields.DefaultDecimals, DocumentHeaderFields.DefaultDecimals, new HashSet<string>());
    public static DocumentDisplaySettings From(CompanyDocumentSettingsResponse value) =>
        new(value.QuantityDecimals, value.PriceDecimals, value.HiddenFields.ToHashSet(StringComparer.Ordinal));
    // Format komórek tabeli (z separatorem tysięcy) i tekst pola do edycji (bez separatora).
    public string QuantityFormat => DocumentHeaderFields.NumberFormat(QuantityDecimals, DocumentHeaderFields.MaxQuantityDecimals);
    public string PriceFormat => DocumentHeaderFields.NumberFormat(PriceDecimals, DocumentHeaderFields.MaxPriceDecimals);
    public string Quantity(decimal? value) => Text(value, QuantityDecimals, DocumentHeaderFields.MaxQuantityDecimals);
    public string Price(decimal? value) => Text(value, PriceDecimals, DocumentHeaderFields.MaxPriceDecimals);
    public bool Shows(string field) => !Hidden.Contains(field);
    private static string Text(decimal? value, int decimals, int max)
    {
        if (value is not { } v) return "";
        // Więcej cyfr niż granica wzoru — w całości (program niczego nie obcina).
        var format = "0" + (max == 0 ? "" : "." + new string('0', Math.Clamp(decimals, 0, max)) + new string('#', Math.Max(0, 28 - decimals)));
        return v.ToString(format, Polish);
    }
}
// Listy wyboru wspólne dla całego formularza; wiersze odwołują się do nich przez Choices.
public sealed class DocumentChoices
{
    public static readonly Choice None = new(null, "(brak)");
    public DocumentChoices(DocumentLookups lookups)
    {
        Lookups = lookups;
        static Choice[] List(IEnumerable<(int Id, string Label)> rows) => [None, .. rows.Select(x => new Choice(x.Id, x.Label))];
        static string Label(DocumentLookupItem x) => x.Name is { Length: > 0 } n ? $"{x.Code} — {n}" : x.Code;
        // ADR-079 §13 (uwaga właściciela 2026-12-13): w formularzu sam symbol (FS, FZ…), nazwa w dymku; filtr listy — symbol z nazwą.
        Kinds = lookups.Kinds.Select(x => new Choice(x.Id, x.Symbol, x.Name)).ToArray();
        KindsWithNames = lookups.Kinds.Select(x => new Choice(x.Id, x.Name is { Length: > 0 } n ? $"{x.Symbol} — {n}" : x.Symbol)).ToArray();
        VatCategories = List(lookups.VatCategories.Select(x => (x.Id, Label(x))));
        VatRates = List(lookups.VatRates.Select(x => (x.Id, x.Name is { Length: > 0 } n ? n : x.Code)));
        GtuCodes = List(lookups.GtuCodes.Select(x => (x.Id, x.Code)));
        ProcedureCodes = List(lookups.ProcedureCodes.Select(x => (x.Id, x.Code)));
        AccountingCategories = List(lookups.AccountingCategories.Select(x => (x.Id, Label(x))));
        PartyRoles = lookups.PartyRoles.Select(x => new Choice(x.Id, x.Name ?? x.Code)).ToArray();
        RelationKinds = lookups.RelationKinds.Select(x => new Choice(x.Id, Label(x))).ToArray();
        DescriptionKinds = lookups.DescriptionKinds.Select(x => new Choice(x.Id, Label(x))).ToArray();
        RateKinds = lookups.ExchangeRateKinds.Select(x => new Choice(x.Id, x.Name ?? x.Code)).ToArray();
        PaymentMethods = [new TextChoice(null, "(brak)"), .. lookups.PaymentMethods.Select(x => new TextChoice(x.Code, x.Name))];
        Currencies = [new TextChoice(null, "(brak)"), .. lookups.Currencies.Select(x => new TextChoice(x, x))];
    }
    public DocumentLookups Lookups { get; }
    public Choice[] Kinds { get; }
    public Choice[] KindsWithNames { get; }
    // ADR-079 §13: ustawienia dokumentów firmy (miejsca po przecinku, pola nagłówka) — wczytuje ekran dokumentów.
    public DocumentDisplaySettings Display { get; set; } = DocumentDisplaySettings.Default;
    public Choice[] VatCategories { get; }
    public Choice[] VatRates { get; }
    public Choice[] GtuCodes { get; }
    public Choice[] ProcedureCodes { get; }
    public Choice[] AccountingCategories { get; }
    public Choice[] PartyRoles { get; }
    public Choice[] RelationKinds { get; }
    public Choice[] DescriptionKinds { get; }
    public Choice[] RateKinds { get; }
    public TextChoice[] PaymentMethods { get; }
    public TextChoice[] Currencies { get; }
    public TextChoice[] PaymentKinds { get; } =
        [new("DUE", "Termin płatności"), new("METHOD", "Forma płatności"), new("PAID", "Zapłata przed fakturą"), new("ADVANCE", "Zapłata — faktura zaliczkowa")];
    public TextChoice[] SettlementKinds { get; } =
    [
        new("CHARGE", "Obciążenie"), new("DEDUCTION", "Odliczenie"), new("CHARGE_SUM", "Suma obciążeń"),
        new("DEDUCTION_SUM", "Suma odliczeń"), new("TO_PAY", "Do zapłaty"), new("TO_SETTLE", "Do rozliczenia")
    ];
    public ObservableCollection<Choice> Contractors { get; } = [];
    public ObservableCollection<Choice> LineChoices { get; } = [None];
    public ObservableCollection<Choice> PaymentChoices { get; } = [None];
    public Choice Find(IEnumerable<Choice> list, int? id) => id is null ? None : list.FirstOrDefault(x => x.Id == id) ?? new Choice(id, $"Nr {id} (nieaktywny lub spoza listy)");
    public TextChoice Find(IEnumerable<TextChoice> list, string? code) => list.FirstOrDefault(x => x.Code == code) ?? new TextChoice(code, code ?? "(brak)");
    public Choice Contractor(int id) => Contractor(id, null);
    public Choice Contractor(int id, string? name)
    {
        var found = Contractors.FirstOrDefault(x => x.Id == id);
        if (found != null) return found;
        found = new Choice(id, id == 0 ? "Twoja firma (kontrahent 0)" : string.IsNullOrWhiteSpace(name) ? $"Kontrahent nr {id}" : name);
        Contractors.Add(found); return found;
    }
}

public sealed partial class LineRow(DocumentChoices choices) : EditorRow, ITableRowValues, IDefaultedValues
{
    private string lineNumber = "", name = "", unit = "", quantity = "", priceNet = "", priceGross = "", net = "", vat = "", gross = "";
    private string uid = "", index = "", gtin = "", pkwiu = "", cn = "", pkob = "", discount = "", oss = "", excise = "";
    private Choice category = DocumentChoices.None, rate = DocumentChoices.None, accounting = DocumentChoices.None, gtu = DocumentChoices.None, procedure = DocumentChoices.None, product = DocumentChoices.None;
    private DateTime? saleDate; private bool annex15, before;
    public DocumentChoices Choices { get; } = choices;
    // ADR-092 §11.11: pozycja liczona od ceny brutto (ostatnio wpisano cenę brutto albo wartość brutto). Nie jest polem dokumentu.
    public bool FromGross { get; set; }
    // ADR-092 §11.13: pusta data pozycji to data z nagłówka (P_6, a bez niej P_1) — tabela ją pokazuje, dokument jej nie dostaje.
    public Func<DateTime?>? HeaderDate { get; set; }
    public bool IsDefault(string column) => column == nameof(LineSaleDate) && LineSaleDate is null;
    public void HeaderDateChanged() => Notify(nameof(LineSaleDate));
    public string LineNumber { get => lineNumber; set => Set(ref lineNumber, value); }
    public string Name { get => name; set { Set(ref name, value); Notify(nameof(CanSaveAsProduct)); } }
    public string Unit { get => unit; set => Set(ref unit, value); }
    // ADR-052: pozycja trafia do kartoteki towarów tylko jawnie, przyciskiem przy pozycji.
    public bool CanSaveAsProduct => product.Id is null && !string.IsNullOrWhiteSpace(name);
    public string Quantity { get => quantity; set => Set(ref quantity, value); }
    public string UnitPriceNet { get => priceNet; set => Set(ref priceNet, value); }
    public string UnitPriceGross { get => priceGross; set => Set(ref priceGross, value); }
    public string NetAmount { get => net; set => Set(ref net, value); }
    public string VatAmount { get => vat; set => Set(ref vat, value); }
    public string GrossAmount { get => gross; set => Set(ref gross, value); }
    public Choice VatCategory { get => category; set => Set(ref category, value ?? DocumentChoices.None); }
    public Choice VatRate { get => rate; set => Set(ref rate, value ?? DocumentChoices.None); }
    public Choice AccountingCategory { get => accounting; set => Set(ref accounting, value ?? DocumentChoices.None); }
    public Choice GtuCode { get => gtu; set => Set(ref gtu, value ?? DocumentChoices.None); }
    public Choice ProcedureCode { get => procedure; set => Set(ref procedure, value ?? DocumentChoices.None); }
    // ADR-092 §4.7 B: towar z kartoteki — wybierany z wyszukiwaniem, w bazie jego numer.
    public Choice Product { get => product; set { Set(ref product, value ?? DocumentChoices.None); Notify(nameof(ProductText)); Notify(nameof(CanSaveAsProduct)); } }
    public string ProductText => Label(product) ?? "";
    public string LineUid { get => uid; set => Set(ref uid, value); }
    public DateTime? LineSaleDate { get => saleDate; set => Set(ref saleDate, value); }
    public string ProductIndex { get => index; set => Set(ref index, value); }
    public string Gtin { get => gtin; set => Set(ref gtin, value); }
    public string Pkwiu { get => pkwiu; set => Set(ref pkwiu, value); }
    public string Cn { get => cn; set => Set(ref cn, value); }
    public string Pkob { get => pkob; set => Set(ref pkob, value); }
    public string Discount { get => discount; set => Set(ref discount, value); }
    public string OssVatRate { get => oss; set => Set(ref oss, value); }
    public bool Annex15 { get => annex15; set => Set(ref annex15, value); }
    public string ExciseAmount { get => excise; set => Set(ref excise, value); }
    public bool IsBeforeCorrection { get => before; set => Set(ref before, value); }
    // Tabela pozycji formularza: zaznaczona pozycja ma szczegóły pod tabelą.
    private bool selected;
    public bool IsSelected { get => selected; set => Set(ref selected, value); }


    // ADR-079 §13: wartości komórek tabeli pozycji (typy jak kolumny katalogu — sortowanie i autofiltr liczbowo i po dacie).
    // Tekst, którego nie da się odczytać jako liczby, pokazuje się taki, jak go wpisano.
    public object? Cell(string column) => column switch
    {
        "LineNumber" => int.TryParse(LineNumber, NumberStyles.Integer, CultureInfo.InvariantCulture, out var n) ? n : Blank(LineNumber),
        "LineSaleDate" => (LineSaleDate ?? HeaderDate?.Invoke()) is { } d ? DateOnly.FromDateTime(d) : null,
        "Name" => Blank(Name),
        "Quantity" => Number(Quantity),
        "Unit" => Blank(Unit),
        "UnitPriceNet" => Number(UnitPriceNet),
        "UnitPriceGross" => Number(UnitPriceGross),
        "VatRate" => Label(VatRate),
        "NetAmount" => Number(NetAmount),
        "VatAmount" => Number(VatAmount),
        "GrossAmount" => Number(GrossAmount),
        "VatCategory" => Label(VatCategory),
        "AccountingCategory" => Label(AccountingCategory),
        "GtuCode" => Label(GtuCode),
        "ProcedureCode" => Label(ProcedureCode),
        "Discount" => Number(Discount),
        "ProductIndex" => Blank(ProductIndex),
        "Gtin" => Blank(Gtin),
        "Pkwiu" => Blank(Pkwiu),
        "Cn" => Blank(Cn),
        "Pkob" => Blank(Pkob),
        "OssVatRate" => Number(OssVatRate),
        "ExciseAmount" => Number(ExciseAmount),
        "Annex15" => Annex15,
        "IsBeforeCorrection" => IsBeforeCorrection,
        "LineUid" => Blank(LineUid),
        "ProductId" => Label(Product),
        _ when OwnColumns.Is(column) => OwnColumns.Cell(OwnValues, column),
        _ => null
    };
    private static string? Blank(string text) => string.IsNullOrWhiteSpace(text) ? null : text.Trim();
    private static object? Number(string text) => string.IsNullOrWhiteSpace(text) ? null
        : UserNumbers.TryDecimal(UserNumbers.WithoutDigitSpaces(text), out var value) ? value : text.Trim();
    private static string? Label(Choice choice) => choice.Id is null ? null : choice.Label;
    // Id — identyfikator pozycji w bazie (pasek stanu); zapis dokumentu tworzy pozycje od nowa, więc po zapisie jest nowy.
    public int? Id { get; init; }

    public static LineRow From(DocumentChoices c, DocumentLineData x, int? id = null, DocumentProductView[]? products = null) => new(c)
    {
        Id = id,
        LineNumber = x.LineNumber?.ToString(CultureInfo.InvariantCulture) ?? "",
        Name = x.Name ?? "",
        Unit = x.Unit ?? "",
        Quantity = c.Display.Quantity(x.Quantity),
        UnitPriceNet = c.Display.Price(x.UnitPriceNet),
        UnitPriceGross = c.Display.Price(x.UnitPriceGross),
        NetAmount = DocumentText.Format(x.NetAmount),
        VatAmount = DocumentText.Format(x.VatAmount),
        GrossAmount = DocumentText.Format(x.GrossAmount),
        VatCategory = c.Find(c.VatCategories, x.VatCategoryId),
        VatRate = c.Find(c.VatRates, x.VatRateId),
        AccountingCategory = c.Find(c.AccountingCategories, x.AccountingCategoryId),
        GtuCode = c.Find(c.GtuCodes, x.GtuCodeId),
        ProcedureCode = c.Find(c.ProcedureCodes, x.ProcedureCodeId),
        Product = x.ProductId is { } p ? new Choice(p, products?.FirstOrDefault(v => v.Id == p)?.Label ?? $"Nr {p}") : DocumentChoices.None,
        LineUid = x.LineUid ?? "",
        LineSaleDate = DocumentText.Date(x.LineSaleDate),
        ProductIndex = x.ProductIndex ?? "",
        Gtin = x.Gtin ?? "",
        Pkwiu = x.Pkwiu ?? "",
        Cn = x.Cn ?? "",
        Pkob = x.Pkob ?? "",
        Discount = DocumentText.Format(x.Discount),
        OssVatRate = DocumentText.Format(x.OssVatRate),
        Annex15 = x.Annex15,
        ExciseAmount = DocumentText.Format(x.ExciseAmount),
        IsBeforeCorrection = x.IsBeforeCorrection,
        FromGross = x.UnitPriceNet is null && (x.UnitPriceGross is not null || x.NetAmount is null && x.GrossAmount is not null)
    };

    public DocumentLineData Data(int row)
    {
        var p = $"Pozycja {row + 1}, ";
        return new(DocumentText.Int(LineNumber, p + "numer"), Product.Id, DocumentText.Text(Name), DocumentText.Text(Unit),
            DocumentText.Decimal(Quantity, p + "ilość"), DocumentText.Decimal(UnitPriceNet, p + "cena jednostkowa netto"), DocumentText.Decimal(UnitPriceGross, p + "cena jednostkowa brutto"),
            VatCategory.Id, VatRate.Id, AccountingCategory.Id, DocumentText.Decimal(NetAmount, p + "wartość netto"), DocumentText.Decimal(VatAmount, p + "kwota VAT"),
            DocumentText.Decimal(GrossAmount, p + "wartość brutto"), DocumentText.Text(LineUid), DocumentText.Date(LineSaleDate), DocumentText.Text(ProductIndex),
            DocumentText.Text(Gtin), DocumentText.Text(Pkwiu), DocumentText.Text(Cn), DocumentText.Text(Pkob), DocumentText.Decimal(Discount, p + "rabat"),
            DocumentText.Decimal(OssVatRate, p + "stawka OSS"), Annex15, DocumentText.Decimal(ExciseAmount, p + "akcyza"), GtuCode.Id, ProcedureCode.Id, IsBeforeCorrection);
    }
}

public sealed class VatSummaryRow(DocumentChoices choices) : EditorRow
{
    private Choice category = DocumentChoices.None, rate = DocumentChoices.None; private string net = "", vat = "", vatPln = "";
    public DocumentChoices Choices { get; } = choices;
    public Choice VatCategory { get => category; set => Set(ref category, value ?? DocumentChoices.None); }
    public Choice VatRate { get => rate; set => Set(ref rate, value ?? DocumentChoices.None); }
    public string NetAmount { get => net; set => Set(ref net, value); }
    public string VatAmount { get => vat; set => Set(ref vat, value); }
    public string VatAmountPLN { get => vatPln; set => Set(ref vatPln, value); }
    public static VatSummaryRow From(DocumentChoices c, DocumentVatSummaryData x) => new(c)
    {
        VatCategory = c.Find(c.VatCategories, x.VatCategoryId),
        VatRate = c.Find(c.VatRates, x.VatRateId),
        NetAmount = DocumentText.Format(x.NetAmount),
        VatAmount = DocumentText.Format(x.VatAmount),
        VatAmountPLN = DocumentText.Format(x.VatAmountPLN)
    };
    public DocumentVatSummaryData Data(int row)
    {
        var p = $"Stopka VAT, wiersz {row + 1}: ";
        return new(VatCategory.Id ?? throw new ArgumentException(p + "wybierz kategorię VAT."), VatRate.Id,
            DocumentText.Decimal(NetAmount, p + "wartość netto"), DocumentText.Decimal(VatAmount, p + "kwota VAT"), DocumentText.Decimal(VatAmountPLN, p + "kwota VAT w zł"));
    }
}

public sealed class PartyRow(DocumentChoices choices) : EditorRow
{
    private Choice? role, contractor; private string share = "";
    public DocumentChoices Choices { get; } = choices;
    public Choice? Role { get => role; set => Set(ref role, value); }
    public Choice? Contractor { get => contractor; set => Set(ref contractor, value); }
    public string Share { get => share; set => Set(ref share, value); }
    public static PartyRow From(DocumentChoices c, DocumentPartyData x) => new(c)
    { Role = c.Find(c.PartyRoles, x.PartyRoleId), Contractor = c.Contractor(x.ContractorId), Share = DocumentText.Format(x.Share) };
    public DocumentPartyData Data(int row)
    {
        var p = $"Strony, wiersz {row + 1}: ";
        return new(Role?.Id ?? throw new ArgumentException(p + "wybierz rolę."), Contractor?.Id ?? throw new ArgumentException(p + "wybierz kontrahenta."),
            DocumentText.Decimal(Share, p + "udział"));
    }
}

public sealed class RelationRow(DocumentChoices choices) : EditorRow
{
    private Choice? kind; private string related = "", number = "", ksef = "", reason = "", effect = "", period = "", fixedNumber = "", before = "";
    private DateTime? issueDate;
    public DocumentChoices Choices { get; } = choices;
    public Choice? Kind { get => kind; set => Set(ref kind, value); }
    public string RelatedDocumentId { get => related; set => Set(ref related, value); }
    public string RelatedNumber { get => number; set => Set(ref number, value); }
    public DateTime? RelatedIssueDate { get => issueDate; set => Set(ref issueDate, value); }
    public string RelatedKsefNumber { get => ksef; set => Set(ref ksef, value); }
    public string CorrectionReason { get => reason; set => Set(ref reason, value); }
    public string CorrectionEffect { get => effect; set => Set(ref effect, value); }
    public string CorrectedPeriod { get => period; set => Set(ref period, value); }
    public string CorrectedNumberFixed { get => fixedNumber; set => Set(ref fixedNumber, value); }
    public string TotalAmountBeforeCorrection { get => before; set => Set(ref before, value); }
    public static RelationRow From(DocumentChoices c, DocumentRelationData x) => new(c)
    {
        Kind = c.Find(c.RelationKinds, x.RelationKindId),
        RelatedDocumentId = x.RelatedDocumentId?.ToString(CultureInfo.InvariantCulture) ?? "",
        RelatedNumber = x.RelatedNumber ?? "",
        RelatedIssueDate = DocumentText.Date(x.RelatedIssueDate),
        RelatedKsefNumber = x.RelatedKsefNumber ?? "",
        CorrectionReason = x.CorrectionReason ?? "",
        CorrectionEffect = x.CorrectionEffect?.ToString(CultureInfo.InvariantCulture) ?? "",
        CorrectedPeriod = x.CorrectedPeriod ?? "",
        CorrectedNumberFixed = x.CorrectedNumberFixed ?? "",
        TotalAmountBeforeCorrection = DocumentText.Format(x.TotalAmountBeforeCorrection)
    };
    public DocumentRelationData Data(int row)
    {
        var p = $"Powiązania, wiersz {row + 1}: ";
        var effectValue = DocumentText.Int(CorrectionEffect, p + "typ skutku korekty");
        if (effectValue is < 0 or > 255) throw new ArgumentException(p + "typ skutku korekty: liczba 0–255.");
        return new(Kind?.Id ?? throw new ArgumentException(p + "wybierz rodzaj powiązania."), DocumentText.Int(RelatedDocumentId, p + "dokument powiązany"),
            DocumentText.Text(RelatedNumber), DocumentText.Date(RelatedIssueDate), DocumentText.Text(RelatedKsefNumber), DocumentText.Text(CorrectionReason),
            (byte?)effectValue, DocumentText.Text(CorrectedPeriod), DocumentText.Text(CorrectedNumberFixed),
            DocumentText.Decimal(TotalAmountBeforeCorrection, p + "kwota przed korektą"));
    }
}

public sealed class DescriptionRow(DocumentChoices choices) : EditorRow
{
    private Choice? kind; private Choice line = DocumentChoices.None; private string key = "", value = ""; private DateTime? date;
    public DocumentChoices Choices { get; } = choices;
    public Choice? Kind { get => kind; set => Set(ref kind, value); }
    public Choice Line { get => line; set => Set(ref line, value ?? DocumentChoices.None); }
    public string Key { get => key; set => Set(ref key, value); }
    public string Value { get => value; set => Set(ref this.value, value); }
    public DateTime? ReferenceDate { get => date; set => Set(ref date, value); }
    public static DescriptionRow From(DocumentChoices c, DocumentDescriptionData x) => new(c)
    {
        Kind = c.Find(c.DescriptionKinds, x.DescriptionKindId),
        Line = c.Find(c.LineChoices, x.LineIndex),
        Key = x.Key ?? "",
        Value = x.Value ?? "",
        ReferenceDate = DocumentText.Date(x.ReferenceDate)
    };
    public DocumentDescriptionData Data(int row) => new(Kind?.Id ?? throw new ArgumentException($"Opisy, wiersz {row + 1}: wybierz rodzaj opisu."),
        Line.Id, DocumentText.Text(Key), string.IsNullOrEmpty(Value) ? null : Value, DocumentText.Date(ReferenceDate));
}

public sealed class BankAccountRow(DocumentChoices choices) : EditorRow
{
    private Choice? contractor, account; private bool factor; private Choice[] accounts = [];
    public DocumentChoices Choices { get; } = choices;
    public Choice? Contractor { get => contractor; set => Set(ref contractor, value); }
    public Choice[] Accounts { get => accounts; set => Set(ref accounts, value); }
    public Choice? Account { get => account; set => Set(ref account, value); }
    public bool IsFactorAccount { get => factor; set => Set(ref factor, value); }
    // Stabilizacja 2, A14: numer i kontrahent z aktualnych danych kartoteki (DocumentResponse.BankAccountViews); bez nich
    // (np. rachunek usunięty z kartoteki) — sam numer porządkowy rachunku.
    public static BankAccountRow From(DocumentChoices c, DocumentBankAccountData x, DocumentBankAccountView? view = null)
    {
        var current = new Choice(x.ContractorBankAccountId, view is null ? $"Zapisany rachunek (ID {x.ContractorBankAccountId})"
            : DocumentEditor.AccountLabel(view.AccountNumber, view.BankName, view.Name));
        return new(c)
        {
            Contractor = view is null ? null : c.Contractor(view.ContractorId, view.ContractorName),
            Accounts = [current],
            Account = current,
            IsFactorAccount = x.IsFactorAccount
        };
    }
    public DocumentBankAccountData Data(int row) =>
        new(Account?.Id ?? throw new ArgumentException($"Rachunki, wiersz {row + 1}: wybierz rachunek kontrahenta."), IsFactorAccount);
}

public sealed class PaymentRow(DocumentChoices choices) : EditorRow
{
    private TextChoice? kind; private TextChoice? method; private DateTime? date; private string amount = "", count = "", unit = "", @event = "";
    public DocumentChoices Choices { get; } = choices;
    public TextChoice? Kind { get => kind; set => Set(ref kind, value); }
    public DateTime? Date { get => date; set => Set(ref date, value); }
    public string Amount { get => amount; set => Set(ref amount, value); }
    public TextChoice Method { get => method ?? Choices.PaymentMethods[0]; set => Set(ref method, value ?? Choices.PaymentMethods[0]); }
    public string TermCount { get => count; set => Set(ref count, value); }
    public string TermUnit { get => unit; set => Set(ref unit, value); }
    public string TermEvent { get => @event; set => Set(ref @event, value); }
    public static PaymentRow From(DocumentChoices c, DocumentPaymentData x) => new(c)
    {
        Kind = c.Find(c.PaymentKinds, x.PaymentKind),
        Date = DocumentText.Date(x.Date),
        Amount = DocumentText.Format(x.Amount),
        Method = c.Find(c.PaymentMethods, x.PaymentMethodCode),
        TermCount = x.TermCount?.ToString(CultureInfo.InvariantCulture) ?? "",
        TermUnit = x.TermUnit ?? "",
        TermEvent = x.TermEvent ?? ""
    };
    public DocumentPaymentData Data(int row)
    {
        var p = $"Płatności, wiersz {row + 1}: ";
        return new(Kind?.Code ?? throw new ArgumentException(p + "wybierz rodzaj wiersza."), DocumentText.Date(Date), DocumentText.Decimal(Amount, p + "kwota"),
            Method.Code, DocumentText.Int(TermCount, p + "liczba"), DocumentText.Text(TermUnit), DocumentText.Text(TermEvent));
    }
}

public sealed class SettlementRow(DocumentChoices choices) : EditorRow
{
    private TextChoice? kind; private string amount = "", reason = "";
    public DocumentChoices Choices { get; } = choices;
    public TextChoice? Kind { get => kind; set => Set(ref kind, value); }
    public string Amount { get => amount; set => Set(ref amount, value); }
    public string Reason { get => reason; set => Set(ref reason, value); }
    public static SettlementRow From(DocumentChoices c, DocumentSettlementData x) => new(c)
    { Kind = c.Find(c.SettlementKinds, x.SettlementKind), Amount = DocumentText.Format(x.Amount), Reason = x.Reason ?? "" };
    public DocumentSettlementData Data(int row)
    {
        var p = $"Rozliczenie, wiersz {row + 1}: ";
        return new(Kind?.Code ?? throw new ArgumentException(p + "wybierz rodzaj."), DocumentText.Decimal(Amount, p + "kwota"), DocumentText.Text(Reason));
    }
}

public sealed class RateRow(DocumentChoices choices) : EditorRow
{
    private Choice? kind; private Choice line = DocumentChoices.None, payment = DocumentChoices.None; private string rate = "", table = ""; private DateTime? date;
    // ADR-095: kurs wpisany przez program — oznaczenie zostaje tylko przy niezmienionym wierszu.
    private DocumentExchangeRateData? automatic;
    public bool IsAutomatic => automatic is not null;
    public DocumentChoices Choices { get; } = choices;
    public Choice? Kind { get => kind; set => Set(ref kind, value); }
    public string Rate { get => rate; set => Set(ref rate, value); }
    public Choice Line { get => line; set => Set(ref line, value ?? DocumentChoices.None); }
    public Choice Payment { get => payment; set => Set(ref payment, value ?? DocumentChoices.None); }
    public DateTime? RateDate { get => date; set => Set(ref date, value); }
    public string RateTable { get => table; set => Set(ref table, value); }
    public static RateRow From(DocumentChoices c, DocumentExchangeRateData x) => new(c)
    {
        Kind = c.Find(c.RateKinds, x.ExchangeRateKindId),
        Rate = DocumentText.Format(x.Rate),
        Line = c.Find(c.LineChoices, x.LineIndex),
        Payment = c.Find(c.PaymentChoices, x.PaymentIndex),
        RateDate = DocumentText.Date(x.RateDate),
        RateTable = x.RateTable ?? "",
        automatic = x.IsAutomatic ? x : null
    };
    public DocumentExchangeRateData Data(int row)
    {
        var p = $"Kursy, wiersz {row + 1}: ";
        var data = new DocumentExchangeRateData(Kind?.Id ?? throw new ArgumentException(p + "wybierz rodzaj kursu."), DocumentText.Decimal(Rate, p + "kurs"), Line.Id, Payment.Id,
            DocumentText.Date(RateDate), DocumentText.Text(RateTable));
        return automatic is { } own && own with { IsAutomatic = false } == data ? own : data;
    }
}

public sealed partial class DocumentEditor : EditorRow
{
    private static readonly JsonSerializerOptions Json = new(JsonSerializerDefaults.Web);
    private Choice? kind; private TextChoice currency; private Choice author = DocumentChoices.None;
    private string ksef = "", place = "", number = "", total = "", ksefAt = "", notes = "", description = "", internalNumber = "";
    private DateTime? issueDate, saleDate, periodFrom, periodTo, receivedDate;
    private string original;

    // ADR-092 §11.12: kopia zapisanego dokumentu — nowy dokument (bez Response) z treścią według DocumentCopy.
    public static DocumentEditor Copy(DocumentChoices choices, DocumentResponse source) => new(choices, null, null, source);

    public DocumentEditor(DocumentChoices choices, DocumentResponse? response, int? defaultKindId = null, DocumentResponse? copyOf = null)
    {
        Choices = choices; Response = response;
        currency = choices.Currencies[0];
        var from = response ?? copyOf;
        var data = response?.Data ?? (copyOf is null ? new DocumentData(new DocumentHeaderData(defaultKindId ?? 0)) : DocumentCopy.Of(copyOf.Data));
        var h = data.Header;
        var lineIds = response?.LineIds ?? [];
        foreach (var (line, i) in (data.Lines ?? []).Select((x, i) => (x, i))) Lines.Add(LineRow.From(choices, line, i < lineIds.Length ? lineIds[i] : null, from?.Products));
        RefreshLineChoices();
        foreach (var payment in data.Payments ?? []) Payments.Add(PaymentRow.From(choices, payment));
        RefreshPaymentChoices();
        Kind = h.DocumentKindId > 0 ? choices.Find(choices.Kinds, h.DocumentKindId) : choices.Kinds.FirstOrDefault();
        KsefNumber = h.KsefNumber ?? ""; Currency = choices.Find(choices.Currencies, h.CurrencyCode);
        Author = h.AuthorContractorId is { } a ? choices.Contractor(a) : DocumentChoices.None;
        IssueDate = DocumentText.Date(h.IssueDate); IssuePlace = h.IssuePlace ?? ""; Number = h.Number ?? ""; SaleDate = DocumentText.Date(h.SaleDate);
        PeriodFrom = DocumentText.Date(h.PeriodFrom); PeriodTo = DocumentText.Date(h.PeriodTo); TotalAmount = DocumentText.Format(h.TotalAmount);
        KsefAssignedAt = h.KsefAssignedAt?.ToString("O", CultureInfo.InvariantCulture) ?? "";
        ReceivedDate = DocumentText.Date(h.ReceivedDate); Notes = h.Notes ?? ""; Description = h.Description ?? ""; InternalNumber = h.InternalNumber ?? ""; attention = h.Attention;
        foreach (var x in data.VatSummaries ?? []) VatSummaries.Add(VatSummaryRow.From(choices, x));
        foreach (var x in data.Parties ?? []) Parties.Add(PartyRow.From(choices, x));
        foreach (var x in data.Relations ?? []) Relations.Add(RelationRow.From(choices, x));
        foreach (var x in data.Descriptions ?? []) Descriptions.Add(DescriptionRow.From(choices, x));
        foreach (var x in data.BankAccounts ?? [])
            BankAccounts.Add(BankAccountRow.From(choices, x, from?.BankAccountViews.FirstOrDefault(v => v.ContractorBankAccountId == x.ContractorBankAccountId)));
        foreach (var x in data.Settlements ?? []) Settlements.Add(SettlementRow.From(choices, x));
        foreach (var x in data.ExchangeRates ?? []) ExchangeRates.Add(RateRow.From(choices, x));
        WatchParties(from);
        WatchBankAccounts();
        WatchLines();
        ArrangeLines();
        WatchPayments();
        followed = LineSummaries();
        void SummaryChanged(object? sender, PropertyChangedEventArgs e) => NotifyAmounts();
        foreach (var row in VatSummaries) row.PropertyChanged += SummaryChanged;
        VatSummaries.CollectionChanged += (_, e) =>
        {
            foreach (var row in e.NewItems?.OfType<VatSummaryRow>() ?? []) row.PropertyChanged += SummaryChanged;
            foreach (var row in e.OldItems?.OfType<VatSummaryRow>() ?? []) row.PropertyChanged -= SummaryChanged;
            NotifyAmounts();
        };
        // Kopia jest zmianą od początku — zamknięcie bez zapisu pyta o porzucenie.
        original = copyOf is null ? Snapshot() : "";
        if (copyOf is not null)
            CopyNotice = $"Kopia dokumentu {copyOf.Data.Header.Number ?? copyOf.Data.Header.InternalNumber ?? $"nr {copyOf.Id}"}. Wpisz numer i sprawdź daty"
                + (copyOf.Data.Header.Number is null ? "" : $" ({DocumentText.Date(copyOf.Data.Header.IssueDate, "bez daty wystawienia")})")
                + ", potem zapisz. Zapłaty, kursy walut, powiązania z innymi dokumentami i numer KSeF nie zostały skopiowane.";
    }

    public DocumentChoices Choices { get; }
    public DocumentResponse? Response { get; }
    // ADR-050: dane stron na dzień wystawienia zapisanego dokumentu (z historii kartoteki).
    public DocumentPartyView[] PartyViews => Response?.PartyViews ?? [];
    public bool HasPartyViews => PartyViews.Length > 0;
    public string PartyViewsTitle => Response?.Data.Header.IssueDate is { } d
        ? $"Dane stron na dzień wystawienia {d:yyyy-MM-dd} (z historii kartoteki, stan zapisanego dokumentu):"
        : "Dane stron na dziś — dokument nie ma daty wystawienia (z historii kartoteki, stan zapisanego dokumentu):";
    public bool IsNew => Response is null;
    public string CopyNotice { get; } = "";
    public bool HasCopyNotice => CopyNotice.Length > 0;
    public string Title => IsNew ? "Nowy dokument" : "Dokument " + (Response!.Data.Header.InternalNumber ?? Response.Data.Header.Number ?? $"nr {Response.Id}");
    public string Technical => Response is null ? "Numer ewidencyjny nada program przy zapisie, jeśli rodzaj ma serię numeracji, a pole jest puste."
        : $"Utworzono {Response.CreatedAtUtc.ToLocalTime():yyyy-MM-dd HH:mm}, zmieniono {Response.UpdatedAtUtc.ToLocalTime():yyyy-MM-dd HH:mm}" +
          (Response.NumberNormalized is { } n ? $". Numer do wyszukiwania duplikatów: {n}" : "");
    public Guid OperationId { get; } = Guid.NewGuid();
    // Polecenie właściciela 2026-12-14: ostrzeżenie o niepełnych danych własnej firmy w nowym dokumencie (OwnCompanyData).
    private string companyDataNotice = "";
    public string CompanyDataNotice { get => companyDataNotice; set { companyDataNotice = value; Notify(nameof(CompanyDataNotice)); Notify(nameof(HasCompanyDataNotice)); } }
    public bool HasCompanyDataNotice => companyDataNotice.Length > 0;

    // ADR-055 §10: opis problemu z importu; usunięcie oznaczenia zapisuje się razem z dokumentem.
    private string? attention;
    public string? Attention { get => attention; private set { Set(ref attention, value); Notify(nameof(AttentionNotice)); Notify(nameof(HasAttention)); } }
    public bool HasAttention => attention is { Length: > 0 };
    public string AttentionNotice => HasAttention ? "⚠ Wymaga uwagi: " + attention : "";
    public void ClearAttention() => Attention = null;

    public Choice? Kind { get => kind; set { var before = KindDirection; Set(ref kind, value); KindChanged(before); Notify(nameof(IsPurchase)); Notify(nameof(KindHint)); Notify(nameof(ShowReceivedDate)); Notify(nameof(DetailReceivedDate)); } }
    public string KsefNumber { get => ksef; set => Set(ref ksef, value); }
    public TextChoice Currency
    {
        get => currency;
        set { var old = currency; Set(ref currency, value ?? Choices.Currencies[0]); if (old != currency) DefaultAccountTriggered(); }
    }
    public Choice Author { get => author; set => Set(ref author, value ?? DocumentChoices.None); }
    public DateTime? IssueDate { get => issueDate; set { Set(ref issueDate, value); PartiesChanged(); HeaderDateChanged(); } }
    public string IssuePlace { get => place; set => Set(ref place, value); }
    public string Number { get => number; set => Set(ref number, value); }
    public DateTime? SaleDate { get => saleDate; set { Set(ref saleDate, value); HeaderDateChanged(); } }
    private void HeaderDateChanged() { foreach (var row in Lines.Where(x => x.LineSaleDate is null)) row.HeaderDateChanged(); }
    public DateTime? PeriodFrom { get => periodFrom; set => Set(ref periodFrom, value); }
    public DateTime? PeriodTo { get => periodTo; set => Set(ref periodTo, value); }
    public string TotalAmount { get => total; set { Set(ref total, value); NotifyAmounts(); } }
    public string KsefAssignedAt { get => ksefAt; set => Set(ref ksefAt, value); }
    public DateTime? ReceivedDate { get => receivedDate; set => Set(ref receivedDate, value); }
    public string Notes { get => notes; set => Set(ref notes, value); }
    public string Description { get => description; set => Set(ref description, value); }
    public string InternalNumber { get => internalNumber; set => Set(ref internalNumber, value); }

    public ObservableCollection<LineRow> Lines { get; } = [];
    public ObservableCollection<VatSummaryRow> VatSummaries { get; } = [];
    public ObservableCollection<PartyRow> Parties { get; } = [];
    public ObservableCollection<RelationRow> Relations { get; } = [];
    public ObservableCollection<DescriptionRow> Descriptions { get; } = [];
    public ObservableCollection<BankAccountRow> BankAccounts { get; } = [];
    public ObservableCollection<PaymentRow> Payments { get; } = [];
    public ObservableCollection<SettlementRow> Settlements { get; } = [];
    public ObservableCollection<RateRow> ExchangeRates { get; } = [];
    public Choice[] AuthorChoices => [DocumentChoices.None, .. Choices.Contractors];

    // Makieta formularza (właściciel 2026-12-13): nagłówek w jednym rzędzie — forma i termin płatności z wiersza „Termin
    // płatności” (pierwszy wiersz DUE na zakładce Płatności; brak — wpisanie tu go tworzy), przy zakupie także data otrzymania.
    public bool IsPurchase => Kind?.Id is { } id && Choices.Lookups.Kinds.FirstOrDefault(x => x.Id == id)?.Direction == "Purchase";
    // Kontrahent dokumentu (operacja „Karta kontrahenta”): przy zakupie sprzedawca, inaczej nabywca.
    public int? CounterpartyId => IsPurchase ? Seller.ContractorId : Buyer.ContractorId;
    private PaymentRow? DueRow => Payments.FirstOrDefault(x => x.Kind?.Code == "DUE");
    private PaymentRow EnsureDueRow()
    {
        if (DueRow is { } row) return row;
        AddPayment();
        return Payments[^1];
    }
    // Forma płatności bez terminu (np. z KSeF) ma własny wiersz „Forma płatności” — nagłówek zmienia ją tam, gdzie jest.
    private PaymentRow? MethodRow => DueRow is { Method.Code: not null } ? null : Payments.FirstOrDefault(x => x.Kind?.Code == "METHOD" && x.Method.Code is not null);
    public TextChoice HeaderMethod
    {
        get => DueRow is { Method.Code: not null } due ? due.Method
            : (MethodRow ?? Payments.FirstOrDefault(x => x.Method.Code is not null))?.Method ?? Choices.PaymentMethods[0];
        set
        {
            if (value is null || value == HeaderMethod) return;
            if (MethodRow is { } row)
            {
                if (value.Code is null && row is { Date: null, Amount: "", TermCount: "", TermUnit: "", TermEvent: "" }) RemovePayment(row);
                else row.Method = value;
            }
            else if (value.Code is not null || DueRow is not null) EnsureDueRow().Method = value;
        }
    }
    public DateTime? HeaderDueDate
    {
        get => DueRow?.Date;
        set
        {
            if (value == HeaderDueDate || value is null && DueRow is null) return;
            EnsureDueRow().Date = value;
        }
    }

    // ADR-079 §13 (uwaga właściciela 2026-12-13): pola nagłówka ukryte w Ustawieniach firmy → Dokumenty są na zakładce
    // „Szczegóły” (dane nie znikają). Data otrzymania — w nagłówku tylko przy zakupie.
    private bool Shows(string field) => Choices.Display.Shows(field);
    public bool ShowInternalNumber => Shows("InternalNumber");
    public bool ShowNumber => Shows("Number");
    public bool ShowIssueDate => Shows("IssueDate");
    public bool ShowSaleDate => Shows("SaleDate");
    public bool ShowReceivedDate => IsPurchase && Shows("ReceivedDate");
    public bool ShowCurrency => Shows("Currency");
    public bool ShowPaymentMethod => Shows("PaymentMethod");
    public bool ShowDueDate => Shows("DueDate");
    public bool DetailInternalNumber => !ShowInternalNumber;
    public bool DetailNumber => !ShowNumber;
    public bool DetailIssueDate => !ShowIssueDate;
    public bool DetailSaleDate => !ShowSaleDate;
    public bool DetailReceivedDate => !ShowReceivedDate;
    public bool DetailCurrency => !ShowCurrency;
    public bool DetailPaymentMethod => !ShowPaymentMethod;
    public bool DetailDueDate => !ShowDueDate;
    // Rodzaj dokumentu: w polu sam symbol (FS, FZ…), nazwa w dymku.
    public string? KindHint => Kind?.Hint is { Length: > 0 } name ? $"{Kind.Label} — {name}" : Kind?.Label;

    // Tabela pozycji: zaznaczona pozycja ma szczegóły pod tabelą; wiersz „Razem” sumuje kwoty pozycji (stan przed korektą
    // ze znakiem minus — przy korekcie razem to zmiana). Tylko do pokazania: program nie sprawdza zgodności kwot (ADR-049).
    private LineRow? selectedLine;
    public LineRow? SelectedLine
    {
        get => selectedLine;
        set
        {
            if (selectedLine == value) return;
            if (selectedLine is not null) selectedLine.IsSelected = false;
            selectedLine = value;
            if (value is not null) value.IsSelected = true;
            Notify(nameof(SelectedLine)); Notify(nameof(HasSelectedLine));
        }
    }
    public bool HasSelectedLine => selectedLine is not null;
    public bool HasCorrectionLines => Lines.Any(x => x.IsBeforeCorrection);
    public string TotalLabel => HasCorrectionLines ? "Razem (zmiana)" : "Razem";
    public string NetTotal => Total(x => x.NetAmount);
    public string VatTotal => Total(x => x.VatAmount);
    public string GrossTotal => Total(x => x.GrossAmount);

    private string Total(Func<LineRow, string> amount)
    {
        var sum = 0m;
        foreach (var line in Lines)
        {
            var text = amount(line);
            if (string.IsNullOrWhiteSpace(text)) continue;
            if (!UserNumbers.TryDecimal(UserNumbers.WithoutDigitSpaces(text), out var value)) return "—";
            sum += line.IsBeforeCorrection ? -value : value;
        }
        return DocumentText.Amount(sum);
    }


    // ADR-079 §13: tabela pozycji na wspólnej tabeli. Kolejność wierszy według sortowania i autofiltru tabeli (w pamięci);
    // układa się przy dodaniu/usunięciu pozycji i zmianie sortowania lub filtru — nie przy każdej zmianie wartości,
    // żeby wiersz nie uciekał spod kursora w trakcie wpisywania. Lp. i kolejność pozycji w dokumencie się nie zmieniają.
    private Func<TableSort[]> lineSort = () => [];
    private Func<TableFilter[]> lineFilters = () => [];
    private LineRow[] lineTableRows = [];
    public LineRow[] LineTableRows => lineTableRows;
    public string LineRowsStatus => Lines.Count == 0 ? "Brak pozycji — „Dodaj pozycję” w kolumnie po prawej."
        : lineTableRows.Length == Lines.Count ? "" : $"Pokazano {lineTableRows.Length} z {Lines.Count} pozycji (autofiltr).";
    public void UseLineTable(Func<TableSort[]> sort, Func<TableFilter[]> filters)
    {
        lineSort = sort; lineFilters = filters;
        ArrangeLines();
    }
    public void ArrangeLines()
    {
        lineTableRows = LocalTable.Apply(Lines, LineTable, lineSort(), lineFilters(), (row, column) => row.Cell(column));
        Notify(nameof(LineTableRows)); Notify(nameof(LineRowsStatus));
    }
    public TableColumnValuesResponse LineColumnValues(string columnId, string? search, TableFilter[] others) =>
        LocalTable.Values(Lines, LineTable, columnId, others, search, (row, column) => row.Cell(column));

    // Edytory komórek: słowniki (stawka, kategorie, GTU, procedura) — wyłącznie pozycja z listy.
    private Func<object, TableColumn, CellEditorSpec?>? lineCellEditor;
    public Func<object, TableColumn, CellEditorSpec?> LineCellEditor => lineCellEditor ??= (_, column) => column.Id == ProductSearch.Column && searchProducts is { } search
        ? new CellEditorSpec(CellEditorKinds.Lookup, Search: search) : LineChoiceList(column.Id) is { } list
        ? new CellEditorSpec(CellEditorKinds.Choice, [.. list.Select(x => new CellChoice(x.Id?.ToString(CultureInfo.InvariantCulture), x.Label))])
        : null;
    private Choice[]? LineChoiceList(string column) => column switch
    {
        "VatRate" => Choices.VatRates,
        "VatCategory" => Choices.VatCategories,
        "AccountingCategory" => Choices.AccountingCategories,
        "GtuCode" => Choices.GtuCodes,
        "ProcedureCode" => Choices.ProcedureCodes,
        _ => null
    };

    // ADR-092 §4.7 B: wybór towaru uzupełnia puste pola pozycji według tej samej reguły co serwer (ProductFill). Pozycja dokumentu, który
    // ma kategorie tylko w podsumowaniu VAT, nie dostaje własnej.
    private Func<string, CancellationToken, Task<IReadOnlyList<CellChoice>>>? searchProducts;
    private Func<int, Task<ProductDefaults?>>? loadProduct;
    public Func<string, CancellationToken, Task<IReadOnlyList<CellChoice>>>? ProductLookup => searchProducts;
    public Task ProductLoading { get; private set; } = Task.CompletedTask;
    public void UseProducts(Func<string, CancellationToken, Task<IReadOnlyList<CellChoice>>> search, Func<int, Task<ProductDefaults?>> load) { searchProducts = search; loadProduct = load; }

    private async Task FillFromProduct(LineRow row, int id)
    {
        if (loadProduct is null || await loadProduct(id) is not { } product || row.Product.Id != id || !Lines.Contains(row)) return;
        DocumentLineData line;
        // Kwota, której nie da się odczytać: pola zostają puste, a „Zapisz” wskaże ten błąd.
        try { line = row.Data(Lines.IndexOf(row)); }
        catch (ArgumentException) { return; }
        var direction = Choices.Lookups.Kinds.FirstOrDefault(x => x.Id == Kind?.Id)?.Direction;
        var filled = ProductFill.Line(line, product, direction, KsefNumber.Length > 0, VatSummaries.Count == 0);
        var onlySummary = VatSummaries.Count > 0 && Lines.All(x => x.VatCategory.Id is null);
        if (!onlySummary) filled = filled with { VatCategoryId = filled.VatCategoryId ?? product.VatCategoryId };
        foreach (var column in DocumentRowFields.LineColumns.Where(x => x != ProductSearch.Column))
            if (DocumentRowFields.Get(filled, column) is { } value && value != DocumentRowFields.Get(line, column)) SetLineCell(row, column, value);
        if (filled.VatCategoryId != line.VatCategoryId) row.VatCategory = Choices.Find(Choices.VatCategories, filled.VatCategoryId);
        if (filled.AccountingCategoryId != line.AccountingCategoryId) row.AccountingCategory = Choices.Find(Choices.AccountingCategories, filled.AccountingCategoryId);
    }

    // Wartość zatwierdzona w komórce (postać kanoniczna: data yyyy-MM-dd, liczba z kropką, słownik — Id pozycji) trafia do
    // szkicu dokumentu jak wpis w formularzu; zapis w bazie — „Zapisz” dokumentu.
    public void SetLineCell(LineRow row, string column, string? text, CellChoice? choice = null)
    {
        if (!Lines.Contains(row)) return;
        if (ownLineColumns.FirstOrDefault(x => x.Id == column) is { } own) { row.SetOwn(OwnValueInput.Read(OwnColumns.Field(OwnFieldPlaces.DocumentLine, own), text, out _)); return; }
        decimal? Number() => text is null ? null : decimal.Parse(text, NumberStyles.Number, CultureInfo.InvariantCulture);
        if (LineChoiceList(column) is { } list)
        {
            var id = text is null ? (int?)null : int.Parse(text, CultureInfo.InvariantCulture);
            var chosen = Choices.Find(list, id);
            switch (column)
            {
                case "VatRate": row.VatRate = chosen; break;
                case "VatCategory": row.VatCategory = chosen; break;
                case "AccountingCategory": row.AccountingCategory = chosen; break;
                case "GtuCode": row.GtuCode = chosen; break;
                default: row.ProcedureCode = chosen; break;
            }
            return;
        }
        switch (column)
        {
            case "LineNumber": row.LineNumber = text ?? ""; break;
            case "LineSaleDate": row.LineSaleDate = text is null ? null : DateOnly.ParseExact(text, "yyyy-MM-dd", CultureInfo.InvariantCulture).ToDateTime(TimeOnly.MinValue); break;
            case "Name": row.Name = text ?? ""; RefreshLineChoices(); break;
            case "Quantity": row.Quantity = Choices.Display.Quantity(Number()); break;
            case "Unit": row.Unit = text ?? ""; break;
            case "UnitPriceNet": row.UnitPriceNet = Choices.Display.Price(Number()); break;
            case "UnitPriceGross": row.UnitPriceGross = Choices.Display.Price(Number()); break;
            case "NetAmount": row.NetAmount = DocumentText.Format(Number()); break;
            case "VatAmount": row.VatAmount = DocumentText.Format(Number()); break;
            case "GrossAmount": row.GrossAmount = DocumentText.Format(Number()); break;
            case "Discount": row.Discount = DocumentText.Format(Number()); break;
            case "OssVatRate": row.OssVatRate = DocumentText.Format(Number()); break;
            case "ExciseAmount": row.ExciseAmount = DocumentText.Format(Number()); break;
            case "ProductIndex": row.ProductIndex = text ?? ""; break;
            case "Gtin": row.Gtin = text ?? ""; break;
            case "Pkwiu": row.Pkwiu = text ?? ""; break;
            case "Cn": row.Cn = text ?? ""; break;
            case "Pkob": row.Pkob = text ?? ""; break;
            case "LineUid": row.LineUid = text ?? ""; break;
            case ProductSearch.Column:
                if (text is null) row.Product = DocumentChoices.None;
                else if (choice is not null && int.TryParse(text, NumberStyles.None, CultureInfo.InvariantCulture, out var product))
                {
                    row.Product = new Choice(product, choice.Label);
                    ProductLoading = FillFromProduct(row, product);
                }
                break;
            case "Annex15": row.Annex15 = text == "true"; break;
            case "IsBeforeCorrection": row.IsBeforeCorrection = text == "true"; break;
        }
    }
    private void WatchLines()
    {
        foreach (var row in Lines) { row.PropertyChanged += LineChanged; row.HeaderDate = () => SaleDate ?? IssueDate; }
        Lines.CollectionChanged += (_, e) =>
        {
            foreach (var row in e.NewItems?.OfType<LineRow>() ?? []) { row.PropertyChanged += LineChanged; row.HeaderDate = () => SaleDate ?? IssueDate; }
            foreach (var row in e.OldItems?.OfType<LineRow>() ?? []) row.PropertyChanged -= LineChanged;
            if (selectedLine is not null && !Lines.Contains(selectedLine)) SelectedLine = null;
            ArrangeLines();
            LinesChanged();
        };
    }

    private void LineChanged(object? sender, PropertyChangedEventArgs e)
    {
        if (computing) return;
        if (sender is LineRow row && e.PropertyName is nameof(LineRow.Quantity) or nameof(LineRow.UnitPriceNet) or nameof(LineRow.UnitPriceGross) or nameof(LineRow.VatRate)
                or nameof(LineRow.Discount) or nameof(LineRow.NetAmount) or nameof(LineRow.VatAmount) or nameof(LineRow.GrossAmount))
        {
            computing = true;
            try { Compute(row, e.PropertyName!); }
            finally { computing = false; }
        }
        if (e.PropertyName is nameof(LineRow.NetAmount) or nameof(LineRow.VatAmount) or nameof(LineRow.GrossAmount) or nameof(LineRow.IsBeforeCorrection)
            or nameof(LineRow.Quantity) or nameof(LineRow.UnitPriceNet) or nameof(LineRow.UnitPriceGross) or nameof(LineRow.VatRate) or nameof(LineRow.VatCategory) or nameof(LineRow.Discount))
            LinesChanged();
    }

    private void LinesChanged()
    {
        FollowLines();
        Notify(nameof(NetTotal)); Notify(nameof(VatTotal)); Notify(nameof(GrossTotal));
        Notify(nameof(HasCorrectionLines)); Notify(nameof(TotalLabel));
    }

    // --- ADR-092 §11.11: kwoty liczone przy wpisywaniu ---
    // Program liczy tylko w odpowiedzi na zmianę wpisaną przez użytkownika, nigdy przy odczycie dokumentu. Pole, które użytkownik właśnie wpisał,
    // zostaje takie, jak je wpisał; zmieniają się pola z niego wynikające.
    private bool computing;
    private DocumentAmounts.Summary[]? followed;

    private static string Money(decimal value) => value.ToString("0.00", CultureInfo.InvariantCulture).Replace('.', ',');
    private static decimal? Read(string text) => string.IsNullOrWhiteSpace(text) ? null
        : UserNumbers.TryDecimal(UserNumbers.WithoutDigitSpaces(text), out var value) ? value : null;
    private IReadOnlyDictionary<int, decimal?> Percents => Choices.Lookups.VatRates.ToDictionary(x => x.Id, x => x.Rate);

    private void Compute(LineRow row, string field)
    {
        var percents = Percents;
        var known = row.VatRate.Id is { } rate && percents.ContainsKey(rate);
        var percent = known ? percents[row.VatRate.Id!.Value] : null;
        // Rabat (P_10) to kwota na pozycję; nieczytelnego program nie zgaduje — wartości z ceny nie przelicza.
        if (Read(row.Discount) is null && !string.IsNullOrWhiteSpace(row.Discount) && field is not (nameof(LineRow.NetAmount) or nameof(LineRow.VatAmount) or nameof(LineRow.GrossAmount))) return;
        var before = new DocumentAmounts.LineValues(Read(row.Quantity), Read(row.UnitPriceNet), Read(row.UnitPriceGross), Read(row.Discount),
            Read(row.NetAmount), Read(row.VatAmount), Read(row.GrossAmount), row.FromGross);
        var after = DocumentAmounts.Follow(before, field, known, percent);
        row.FromGross = after.FromGross;
        if (after.PriceNet != before.PriceNet) row.UnitPriceNet = Choices.Display.Price(after.PriceNet);
        if (after.PriceGross != before.PriceGross) row.UnitPriceGross = Choices.Display.Price(after.PriceGross);
        if (after.Net != before.Net) row.NetAmount = Money(after.Net!.Value);
        if (after.Vat != before.Vat) row.VatAmount = Money(after.Vat!.Value);
        if (after.Gross != before.Gross) row.GrossAmount = Money(after.Gross!.Value);
    }

    private DocumentAmounts.Summary[]? LineSummaries() => DocumentAmounts.Summaries([.. Lines.Select(x => new DocumentAmounts.Line(x.VatCategory.Id, x.VatRate.Id,
        Read(x.NetAmount), Read(x.VatAmount), Read(x.GrossAmount), x.FromGross, x.IsBeforeCorrection))], Percents);

    // Podsumowanie VAT w formularzu (bez kwoty w złotych) — null, gdy wiersza nie da się odczytać.
    private DocumentAmounts.Summary[]? Footer()
    {
        var rows = new List<DocumentAmounts.Summary>();
        foreach (var x in VatSummaries)
        {
            if (x.VatCategory.Id is not { } category || Read(x.NetAmount) is not { } net || Read(x.VatAmount) is not { } vat) return null;
            rows.Add(new(category, x.VatRate.Id, net, vat));
        }
        return [.. rows.OrderBy(x => x.CategoryId).ThenBy(x => x.RateId)];
    }

    private static bool Same(DocumentAmounts.Summary[]? a, DocumentAmounts.Summary[]? b) => a is not null && b is not null && a.SequenceEqual(b);

    // Podsumowanie VAT i kwota ogółem idą za pozycjami, dopóki się z nimi zgadzały (albo są puste). Poprawione ręcznie zostają — wtedy
    // „Przelicz podsumowanie” zastępuje je na żądanie.
    private void FollowLines()
    {
        if (computing) return;
        if (LineSummaries() is not { } now) { NotifyAmounts(); return; }
        var footer = Footer();
        if (VatSummaries.Count == 0 || Same(footer, followed)) Replace(now, followed);
        followed = now;
        NotifyAmounts();
    }

    private void Replace(DocumentAmounts.Summary[] now, DocumentAmounts.Summary[]? before)
    {
        var total = Read(TotalAmount);
        var pln = VatSummaries.Where(x => x.VatCategory.Id is not null).GroupBy(x => (x.VatCategory.Id, x.VatRate.Id)).ToDictionary(g => g.Key, g => g.First().VatAmountPLN);
        VatSummaries.Clear();
        foreach (var x in now)
            VatSummaries.Add(new VatSummaryRow(Choices)
            {
                VatCategory = Choices.Find(Choices.VatCategories, x.CategoryId),
                VatRate = Choices.Find(Choices.VatRates, x.RateId),
                NetAmount = Money(x.Net),
                VatAmount = Money(x.Vat),
                VatAmountPLN = pln.GetValueOrDefault((x.CategoryId, x.RateId)) ?? ""
            });
        if (string.IsNullOrWhiteSpace(TotalAmount) || before is not null && total == DocumentAmounts.Total(before)) TotalAmount = Money(DocumentAmounts.Total(now));
    }

    // §11.22: dokument zapisany bez podsumowania VAT i wartości brutto — program dolicza brakujące kwoty w szkicu, a zapis zostawia użytkownikowi.
    // Wpisanych kwot nie zmienia; faktury z KSeF nie dotyka.
    public bool CompleteAmounts()
    {
        if (IsNew || !string.IsNullOrWhiteSpace(KsefNumber) || VatSummaries.Count > 0 || !string.IsNullOrWhiteSpace(TotalAmount)) return false;
        computing = true;
        try
        {
            foreach (var row in Lines)
                if (Read(row.VatAmount) is null) Compute(row, nameof(LineRow.VatRate));
                else if (Read(row.GrossAmount) is null) Compute(row, nameof(LineRow.VatAmount));
        }
        finally { computing = false; }
        LinesChanged();
        return IsDirty;
    }

    public bool CanRecalculate => LineSummaries() is { } now && (!Same(Footer(), now) || Read(TotalAmount) != DocumentAmounts.Total(now));
    public void Recalculate()
    {
        if (LineSummaries() is not { } now) return;
        Replace(now, null);
        TotalAmount = Money(DocumentAmounts.Total(now));
        followed = now;
        NotifyAmounts();
    }

    public string AmountsNotice
    {
        get
        {
            var used = Lines.Where(x => Read(x.NetAmount) is not null || Read(x.GrossAmount) is not null).ToArray();
            if (used.Length > 0 && used.Any(x => x.VatCategory.Id is null) && VatSummaries.Count == 0)
                return "Wybierz kategorię VAT pozycji — wtedy program policzy podsumowanie VAT i wartość brutto dokumentu.";
            return CanRecalculate ? "Podsumowanie VAT albo wartość brutto dokumentu różni się od pozycji. „Przelicz podsumowanie” policzy je z pozycji." : "";
        }
    }
    public bool HasAmountsNotice => AmountsNotice.Length > 0;
    private void NotifyAmounts() { Notify(nameof(AmountsNotice)); Notify(nameof(HasAmountsNotice)); Notify(nameof(CanRecalculate)); }

    private void WatchPayments()
    {
        watchedTransfer = IsTransfer;
        void Changed()
        {
            Notify(nameof(HeaderMethod)); Notify(nameof(HeaderDueDate));
            if (IsTransfer != watchedTransfer) { watchedTransfer = IsTransfer; DefaultAccountTriggered(); }
        }
        void RowChanged(object? sender, PropertyChangedEventArgs e) => Changed();
        foreach (var row in Payments) row.PropertyChanged += RowChanged;
        Payments.CollectionChanged += (_, e) =>
        {
            foreach (var row in e.NewItems?.OfType<PaymentRow>() ?? []) row.PropertyChanged += RowChanged;
            foreach (var row in e.OldItems?.OfType<PaymentRow>() ?? []) row.PropertyChanged -= RowChanged;
            Changed();
        };
    }

    public bool IsDirty
    {
        get => IsContentChanged || IsOwnChanged;
    }

    private string Snapshot() => JsonSerializer.Serialize(Data(), Json);

    public DocumentData Data()
    {
        var at = KsefAssignedAt.Trim();
        DateTimeOffset? assigned = null;
        if (at.Length > 0)
        {
            if (at.Length >= 17 && (at.EndsWith('Z') || at[^6] is '+' or '-' && at[^3] == ':') &&
                DateTimeOffset.TryParseExact(at.Replace(' ', 'T'), ["yyyy-MM-dd'T'HH:mm:ss.FFFFFFFK", "yyyy-MM-dd'T'HH:mmK"],
                    CultureInfo.InvariantCulture, DateTimeStyles.None, out var instant)) assigned = instant;
            else if (DateTime.TryParseExact(at.Replace(' ', 'T'), ["yyyy-MM-dd'T'HH:mm:ss", "yyyy-MM-dd'T'HH:mm"],
                         CultureInfo.InvariantCulture, DateTimeStyles.None, out var local))
            {
                if (PolishTime.IsAmbiguous(local))
                    throw new ArgumentException("Niejednoznaczna lub nieistniejąca godzina w Polsce. Podaj czas z przesunięciem UTC.");
                assigned = PolishTime.FromLocal(local);
            }
            else throw new ArgumentException("Data nadania numeru KSeF — wpisz polską datę i godzinę rrrr-mm-dd gg:mm:ss lub czas ISO z przesunięciem UTC.");
        }
        return new DocumentData(
            new DocumentHeaderData(Kind?.Id ?? throw new ArgumentException("Wybierz rodzaj dokumentu."), DocumentText.Text(KsefNumber), Currency.Code,
                Author.Id, DocumentText.Date(IssueDate), DocumentText.Text(IssuePlace), DocumentText.Text(Number), DocumentText.Date(SaleDate),
                DocumentText.Date(PeriodFrom), DocumentText.Date(PeriodTo), DocumentText.Decimal(TotalAmount, "Wartość brutto"), assigned,
                DocumentText.Date(ReceivedDate), DocumentText.Text(Notes), DocumentText.Text(Description), DocumentText.Text(InternalNumber), attention),
            Lines.Where(x => !isSimple || !IsBlank(x)).Select((x, i) => x.Data(i)).ToArray(), VatSummaries.Select((x, i) => x.Data(i)).ToArray(), Parties.Select((x, i) => x.Data(i)).ToArray(),
            Relations.Select((x, i) => x.Data(i)).ToArray(), Descriptions.Select((x, i) => x.Data(i)).ToArray(),
            BankAccounts.Select((x, i) => x.Data(i)).ToArray(), Payments.Select((x, i) => x.Data(i)).ToArray(),
            Settlements.Select((x, i) => x.Data(i)).ToArray(), ExchangeRates.Select((x, i) => x.Data(i)).ToArray());
    }

    public void AddLine()
    {
        var row = new LineRow(Choices) { LineNumber = (Lines.Count + 1).ToString(CultureInfo.InvariantCulture) };
        Lines.Add(row); RefreshLineChoices();
        SelectedLine = row;
    }
    public void RemoveLine(LineRow row)
    {
        var index = Lines.IndexOf(row);
        if (index < 0) return;
        Lines.RemoveAt(index);
        // Opisy i kursy wskazują pozycję przez indeks: wskazanie usuniętej znika, dalsze się przesuwają.
        RefreshLineChoices(index);
    }
    public void AddPayment() { Payments.Add(new PaymentRow(Choices) { Kind = Choices.PaymentKinds[0] }); RefreshPaymentChoices(); }
    public void RemovePayment(PaymentRow row)
    {
        var index = Payments.IndexOf(row);
        if (index < 0) return;
        Payments.RemoveAt(index);
        RefreshPaymentChoices(index);
    }

    private static int? Shift(int? id, int? removed) => id is not { } i || removed is not { } gone ? id : i == gone ? null : i > gone ? i - 1 : i;

    // Lista wyboru na ekranie po wymianie pozycji gubi zaznaczenie i zapisuje „(brak)” w wierszu — wskazania zapamiętujemy przed zmianą listy
    // i przywracamy po niej. removed — indeks usuniętej pozycji.
    private void RefreshLineChoices(int? removed = null)
    {
        var descriptions = Descriptions.Select(x => (Row: x, Id: Shift(x.Line.Id, removed))).ToArray();
        var rates = ExchangeRates.Select(x => (Row: x, Id: Shift(x.Line.Id, removed))).ToArray();
        Replace(Choices.LineChoices, [.. Lines.Select((x, i) => new Choice(i, $"Pozycja {i + 1}" + (x.Name is { Length: > 0 } n ? $" — {n}" : "")))]);
        foreach (var (row, id) in descriptions) row.Line = Choices.Find(Choices.LineChoices, id);
        foreach (var (row, id) in rates) row.Line = Choices.Find(Choices.LineChoices, id);
    }
    private void RefreshPaymentChoices(int? removed = null)
    {
        var rates = ExchangeRates.Select(x => (Row: x, Id: Shift(x.Payment.Id, removed))).ToArray();
        Replace(Choices.PaymentChoices, [.. Payments.Select((_, i) => new Choice(i, $"Płatność {i + 1}"))]);
        foreach (var (row, id) in rates) row.Payment = Choices.Find(Choices.PaymentChoices, id);
    }
    // Zmienia tylko różniące się pozycje listy; pierwszą jest zawsze „(brak)”.
    private static void Replace(ObservableCollection<Choice> list, Choice[] items)
    {
        while (list.Count > items.Length + 1) list.RemoveAt(list.Count - 1);
        for (var i = 0; i < items.Length; i++)
            if (i + 1 == list.Count) list.Add(items[i]);
            else if (list[i + 1] != items[i]) list[i + 1] = items[i];
    }
    public void ContractorsChanged() => Notify(nameof(AuthorChoices));

    // ADR-061: okienka „Sprzedawca” i „Nabywca” — pierwsza strona w danej roli, dane z kartoteki na dzień
    // wystawienia. Zapisany dokument startuje z danymi z odpowiedzi; zmiana strony lub daty doczytuje je z API.
    public DocumentPartyBox Seller { get; } = new("Sprzedawca");
    public DocumentPartyBox Buyer { get; } = new("Nabywca");
    private readonly Dictionary<int, DocumentPartyView> partyViews = [];
    private DateOnly? partyViewsDate;
    private Func<DocumentPartyViewsRequest, Task<DocumentPartyView[]>>? partyLoader;
    private int partyVersion;

    private void WatchParties(DocumentResponse? response)
    {
        foreach (var view in response?.PartyViews ?? []) partyViews[view.ContractorId] = view;
        partyViewsDate = response?.Data.Header.IssueDate;
        (watchedSeller, watchedBuyer) = (PartyChoices().Seller?.Id, PartyChoices().Buyer?.Id);
        foreach (var row in Parties) row.PropertyChanged += PartyRowChanged;
        Parties.CollectionChanged += (_, e) =>
        {
            foreach (var row in e.NewItems?.OfType<PartyRow>() ?? []) row.PropertyChanged += PartyRowChanged;
            foreach (var row in e.OldItems?.OfType<PartyRow>() ?? []) row.PropertyChanged -= PartyRowChanged;
            PartiesChanged();
        };
        ShowPartyBoxes();
    }

    private void PartyRowChanged(object? sender, PropertyChangedEventArgs e)
    {
        if (e.PropertyName is nameof(PartyRow.Role) or nameof(PartyRow.Contractor)) PartiesChanged();
    }

    private (Choice? Seller, Choice? Buyer) PartyChoices()
    {
        Choice? Pick(string code)
        {
            if (Choices.Lookups.PartyRoles.FirstOrDefault(x => x.Code == code) is not { } role) return null;
            var parties = Parties.Where(p => p.Role?.Id == role.Id && p.Contractor?.Id is not null).ToArray();
            return parties.Length == 1 ? parties[0].Contractor : null;
        }
        return (Pick("Seller"), Pick("Buyer"));
    }

    private void ShowPartyBoxes()
    {
        var (seller, buyer) = PartyChoices();
        DocumentPartyView? View(Choice? c) => c?.Id is { } id && partyViews.TryGetValue(id, out var v) ? v : null;
        Seller.Show(seller?.Id, seller?.Label, View(seller));
        Buyer.Show(buyer?.Id, buyer?.Label, View(buyer));
    }

    public void UsePartyLoader(Func<DocumentPartyViewsRequest, Task<DocumentPartyView[]>> loader)
    {
        partyLoader = loader;
        _ = RefreshPartyBoxes(false);
    }

    private void PartiesChanged()
    {
        CounterpartyChanged();
        var (seller, buyer) = PartyChoices();
        if (seller?.Id != watchedSeller || buyer?.Id != watchedBuyer)
        {
            (watchedSeller, watchedBuyer) = (seller?.Id, buyer?.Id);
            DefaultAccountTriggered();
        }
        if (partyLoader is null) return;
        ShowPartyBoxes();
        _ = RefreshPartyBoxes(false);
    }

    // force: po zmianach w kartotece (np. nadany kod) — dane doczytujemy, nawet jeśli są w pamięci.
    public async Task RefreshPartyBoxes(bool force)
    {
        if (partyLoader is null) return;
        var (seller, buyer) = PartyChoices();
        var date = DocumentText.Date(IssueDate);
        if (date != partyViewsDate) { partyViews.Clear(); partyViewsDate = date; }
        var ids = new[] { seller?.Id, buyer?.Id }.OfType<int>().Distinct().Where(id => force || !partyViews.ContainsKey(id)).ToArray();
        if (ids.Length == 0) { ShowPartyBoxes(); return; }
        var version = ++partyVersion;
        try
        {
            var found = await partyLoader(new DocumentPartyViewsRequest(ids, date));
            if (version != partyVersion || date != partyViewsDate) return;
            foreach (var view in found) partyViews[view.ContractorId] = view;
        }
        // Okienka są pomocnicze: błąd odczytu nie blokuje formularza (zostaje nazwa z listy wyboru).
        catch (Services.ApiException) { }
        catch (HttpRequestException) { }
        catch (NotSupportedException) { }
        ShowPartyBoxes();
    }

    // ADR-066, zmiana decyzji właściciela 2026-12-12: program NIE wpisuje rachunku do dokumentu. Rachunek do zapłaty wybiera
    // użytkownik — albo nie wybiera, wtedy dokument nie ma rachunku. Bez wybranego rachunku formularz tylko POKAZUJE domyślny
    // rachunek sprzedawcy z kartoteki w walucie dokumentu (PLN albo brak waluty — także domyślny rachunek bez waluty). To
    // informacja z kartoteki na dziś, nie dane dokumentu: nie trafia do zapisu. Przy przelewie ten sam rachunek (ta sama reguła
    // BankAccountDefaults) podaje serwer w pliku FA(3) i wizualizacji PDF — ADR-066 §7.
    private readonly Dictionary<int, DetailResponse[]> contractorAccounts = [];
    private Func<int, Task<DetailResponse[]>>? accountLoader;
    private int accountVersion;
    private int? watchedSeller;
    private string? defaultAccountText;
    public string? DefaultAccountText
    {
        get => defaultAccountText;
        private set { Set(ref defaultAccountText, value); Notify(nameof(HasDefaultAccountText)); }
    }
    public bool HasDefaultAccountText => !string.IsNullOrEmpty(defaultAccountText);
    public Task DefaultAccountLoading { get; private set; } = Task.CompletedTask;

    public void UseBankAccountLoader(Func<int, Task<DetailResponse[]>> loader)
    {
        accountLoader = loader;
        contractorAccounts.Clear();
        DefaultAccountTriggered();
    }

    private void WatchBankAccounts()
    {
        foreach (var row in BankAccounts) row.PropertyChanged += BankAccountRowChanged;
        BankAccounts.CollectionChanged += (_, e) =>
        {
            foreach (var row in e.NewItems?.OfType<BankAccountRow>() ?? []) row.PropertyChanged += BankAccountRowChanged;
            foreach (var row in e.OldItems?.OfType<BankAccountRow>() ?? []) row.PropertyChanged -= BankAccountRowChanged;
            DefaultAccountTriggered();
        };
    }

    private void BankAccountRowChanged(object? sender, PropertyChangedEventArgs e)
    {
        if (e.PropertyName == nameof(BankAccountRow.Account)) DefaultAccountTriggered();
    }

    private void DefaultAccountTriggered()
    {
        var version = ++accountVersion;
        DefaultAccountText = null;
        var chosen = BankAccounts.Where(x => x.Account is not null && !x.IsFactorAccount).Select(x => x.Account!.Label).ToList();
        Seller.AccountText = chosen.Count > 0 ? "Rachunek: " + string.Join("; ", chosen) : null;
        Buyer.AccountText = null;
        DefaultAccountLoading = accountLoader is null ? Task.CompletedTask : ShowAccounts(version, chosen.Count == 0);
    }

    // Polecenie właściciela 2026-12-13: rachunek w okienku sprzedawcy (wybrany w dokumencie, a bez wyboru — domyślny z kartoteki
    // jako informacja), w okienku nabywcy — przy przelewie domyślny rachunek nabywcy z kartoteki. Tylko do pokazania, nie do zapisu.
    private async Task ShowAccounts(int version, bool sellerDefault)
    {
        if (sellerDefault) await ShowDefaultAccount(version);
        if (version != accountVersion || !IsTransfer || watchedBuyer is not { } buyer) return;
        var accounts = await LoadAccounts(buyer, version);
        if (version != accountVersion || accounts is null) return;
        var found = BankAccountDefaults.Choose(accounts, x => x.Data.IsActive && x.Data.IsDefault, x => x.Data.CurrencyCode, Currency.Code);
        Buyer.AccountText = found is null ? null : $"Rachunek z kartoteki: {AccountLabel(found)}";
    }

    // Forma płatności „przelew” — pozycja słownika z formą FA(3) 6 (ADR-066 §7).
    public bool IsTransfer => HeaderMethod.Code is { } code &&
        Choices.Lookups.PaymentMethods.FirstOrDefault(x => x.Code == code)?.FaPaymentForm == 6;
    private bool watchedTransfer;
    private int? watchedBuyer;

    private async Task<DetailResponse[]?> LoadAccounts(int contractor, int version)
    {
        if (contractorAccounts.TryGetValue(contractor, out var accounts)) return accounts;
        try
        {
            accounts = await accountLoader!(contractor);
            if (version != accountVersion) return null;
            if (accounts is null || accounts.Any(x => x?.Data is null || x.Id <= 0 || x.ContractorId != contractor ||
                x.Kind != "bank-accounts" || string.IsNullOrWhiteSpace(x.Data.AccountNumber)) ||
                accounts.Select(x => x.Id).Distinct().Count() != accounts.Length ||
                accounts.Where(x => x.Data.IsActive && x.Data.IsDefault)
                    .GroupBy(x => x.Data.CurrencyCode, StringComparer.OrdinalIgnoreCase).Any(x => x.Count() > 1))
                throw new System.Text.Json.JsonException();
            contractorAccounts[contractor] = accounts;
            return accounts;
        }
        catch (Exception ex) when (ex is Services.ApiException or HttpRequestException or NotSupportedException or
            OperationCanceledException or TimeoutException or System.Text.Json.JsonException or InvalidDataException)
        {
            throw new InvalidDataException(null, ex);
        }
    }

    private async Task ShowDefaultAccount(int version)
    {
        bool Current() => version == accountVersion;
        if (watchedSeller is not { } seller)
        {
            DefaultAccountText = "Nie wybrano rachunku do zapłaty. Domyślny rachunek z kartoteki program pokaże po wskazaniu jednego sprzedawcy.";
            return;
        }
        DetailResponse[]? accounts;
        try { accounts = await LoadAccounts(seller, version); }
        catch (InvalidDataException)
        {
            if (Current()) DefaultAccountText = "Nie wybrano rachunku do zapłaty. Nie udało się odczytać domyślnego rachunku sprzedawcy z kartoteki.";
            return;
        }
        if (!Current() || accounts is null) return;
        var chosen = BankAccountDefaults.Choose(accounts, x => x.Data.IsActive && x.Data.IsDefault, x => x.Data.CurrencyCode, Currency.Code);
        Seller.AccountText = chosen is null ? null : $"Rachunek domyślny z kartoteki (nie zapisany w dokumencie): {AccountLabel(chosen)}";
        DefaultAccountText = chosen is null
            ? "Nie wybrano rachunku do zapłaty. Sprzedawca nie ma w kartotece domyślnego rachunku w walucie dokumentu."
            : $"Nie wybrano rachunku do zapłaty — domyślny rachunek sprzedawcy z kartoteki: {AccountLabel(chosen)}. Nie jest zapisany w dokumencie; przy przelewie program poda go w pliku FA(3) i wizualizacji PDF.";
    }

    public static string AccountLabel(DetailResponse x) => AccountLabel(x.Data.AccountNumber!, x.Data.BankName, x.Data.Name);
    public static string AccountLabel(string number, string? bankName, string? name) => $"{number} · {bankName ?? name ?? "rachunek"}";

    // ADR-051: wiersze rejestru VAT dokumentu — tylko do odczytu, ładowane osobno.
    private string[] vatRegister = [];
    public string[] VatRegister => vatRegister;
    public bool HasVatRegister => vatRegister.Length > 0;
    public void SetVatRegister(IEnumerable<VatRegisterEntryItem> entries)
    {
        vatRegister = [.. entries.Select(Describe)];
        Notify(nameof(VatRegister)); Notify(nameof(HasVatRegister));
    }

    // ADR-069: zakładka „Rejestr VAT” z działaniami (gdy API je udostępnia).
    private DocumentVatRegisterViewModel? vatPanel;
    public DocumentVatRegisterViewModel? VatPanel { get => vatPanel; set { vatPanel = value; Notify(nameof(VatPanel)); Notify(nameof(HasVatPanel)); } }
    public bool HasVatPanel => vatPanel is not null;
    // Propozycja wpisu na zakładce ewidencji, której jeszcze nie zapisano.
    public bool HasProposal => vatPanel?.HasProposal == true || kpirPanel?.HasProposal == true || revenuePanel?.HasProposal == true;
    // ADR-082 §4: zakładka „Księga” — wpisy księgi dokumentu i wpis pojedynczy (brak — starsze API albo nowy dokument).
    private DocumentKpirViewModel? kpirPanel;
    public DocumentKpirViewModel? KpirPanel { get => kpirPanel; set { kpirPanel = value; Notify(nameof(KpirPanel)); Notify(nameof(HasKpirPanel)); } }
    // Firma na ryczałcie ma w tym miejscu „Ewidencję przychodów”; wpis księgi, jeżeli jest, pozostaje widoczny.
    public bool HasKpirPanel => kpirPanel is { } panel && (panel.HasEntries || revenuePanel is not { KeepsRecords: true });
    // ADR-085 §3.2: zakładka „Ewidencja przychodów” — tylko przy ryczałcie w miesiącu dokumentu albo gdy wpis już jest.
    private DocumentRevenueViewModel? revenuePanel;
    public DocumentRevenueViewModel? RevenuePanel { get => revenuePanel; set { revenuePanel = value; Notify(nameof(RevenuePanel)); Notify(nameof(HasRevenuePanel)); Notify(nameof(HasKpirPanel)); } }
    public bool HasRevenuePanel => revenuePanel is { } panel && (panel.KeepsRecords || panel.HasEntries);

    internal static string Describe(VatRegisterEntryItem x) =>
        $"{VatRegisterText.Register(x.Register)} · okres {VatRegisterText.Period(x.Period)}" +
        (x.EventKind is VatEntryEventKinds.Regular or VatEntryEventKinds.Imported ? "" : $" · {VatEntryEventKinds.Label(x.EventKind)}") +
        (x.LineNumber is { } lp ? $" · wiersz {lp}" + (x.ImportId is { } i ? $" importu nr {i}" : "") : x.ImportId is { } j ? $" · import nr {j}" : " · wpis ręczny") +
        (x.VatRegisterName is { } name ? $" · rejestr {name}" : "") + (x.SaleDate is { } sale ? $" · data {DocumentText.Date(sale, "")}" : "") +
        (x.ExportToJpk ? "" : " · poza JPK (" + VatEntryText.Exclusion(x.ExclusionReason) + ")") +
        (x.ManualChangedAtUtc is null ? "" : " · zmieniony ręcznie") + (x.UnmatchedLines > 0 ? $" · ewidencja różni się od dokumentu ({x.UnmatchedLines} poz.)" : "") +
        Environment.NewLine + (x.Amounts.Length == 0 ? "bez kwot" : string.Join("   ", x.Amounts.Select(a => $"{VatEntryTable.Label(a.Field)}: {DocumentText.Amount(a.Amount)}"))) +
        (x.Markers.Length == 0 ? "" : Environment.NewLine + "Oznaczenia: " + string.Join(", ", x.Markers)) +
        (x.PaymentDueDate is { } due ? $"{Environment.NewLine}Termin płatności: {DocumentText.Date(due, "")}" : "") +
        (x.PaidDate is { } paid ? $"{Environment.NewLine}Data zapłaty: {DocumentText.Date(paid, "")}" : "") +
        (x.MarginPurchaseValue is { } bought ? $"{Environment.NewLine}Wartość nabycia (marża): {DocumentText.Amount(bought)}" + (x.MarginNote is { } how ? $" — {how}" : "") : "");
}
