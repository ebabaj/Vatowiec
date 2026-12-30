using System.ComponentModel;
using System.Runtime.CompilerServices;
using Vatowiec.SharedContracts;

namespace Vatowiec.Desktop.ViewModels;

// Pole własne do wyboru; Name = null — „nie przenoś”.
public sealed record LegacyOwnPick(string? Name, string Text) { public override string ToString() => Text; }

// Pozycja listy wyboru. Id = null — świadomy brak odpowiednika (np. „bez ujęcia w księdze”) albo nowy rodzaj dokumentu.
public sealed record LegacyPick(int? Id, string Text) { public override string ToString() => Text; }

// ADR-080 §4.3: odpowiednik zaznaczonej pozycji słownika — panel pod tabelą. Zaczyna od zatwierdzonego odpowiednika albo propozycji programu.
public sealed class LegacyMappingEditor : INotifyPropertyChanged
{
    public const string NewKindText = "Nowy rodzaj…", NoEntryText = "— bez ujęcia w księdze —", NoRateText = "— bez stawki —", NoRegisterText = "— poza ewidencją VAT —", NoOwnFieldText = "— nie przenoś —";
    private LegacyPick? kind, category, vatCategory, vatRate, vatRegister;
    private LegacyOwnPick? ownField;
    private string newSymbol = "", country = "";
    private bool isReceiptInvoice;
    public event PropertyChangedEventHandler? PropertyChanged;

    public LegacyMappingEditor(LegacyMappingRow row, LegacyMappingView view)
    {
        Row = row;
        static LegacyPick[] All(IEnumerable<LegacyOption> options) => [.. options.Select(x => new LegacyPick(x.Id, x.Text))];
        Kinds = [new(null, NewKindText), .. All(view.DocumentKinds)];
        Categories = [new(null, NoEntryText), .. All(view.Categories)];
        VatCategories = All(view.VatCategories);
        VatRates = [new(null, NoRateText), .. All(view.VatRates)];
        VatRegisters = [new(null, NoRegisterText), .. All(view.VatRegisters)];
        OwnFields = [new(null, NoOwnFieldText), .. view.OwnFields.Where(x => x.Key == row.Key).Select(x => new LegacyOwnPick(x.Name, x.Text))];
        if ((row.Target ?? row.Proposal) is not { } start) return;
        kind = start.NewSymbol is null ? Kinds.FirstOrDefault(x => x.Id is not null && x.Id == start.DocumentKindId) : Kinds[0];
        newSymbol = start.NewSymbol ?? "";
        category = Categories.FirstOrDefault(x => x.Id == start.AccountingCategoryId);
        vatCategory = VatCategories.FirstOrDefault(x => x.Id == start.VatCategoryId);
        vatRate = VatRates.FirstOrDefault(x => x.Id == start.VatRateId);
        vatRegister = VatRegisters.FirstOrDefault(x => x.Id == start.VatRegisterId);
        ownField = IsOwnField ? OwnFields.FirstOrDefault(x => x.Name == start.OwnField) : null;
        country = start.CountryCode ?? "";
        isReceiptInvoice = start.IsReceiptInvoice;
    }

    public LegacyMappingRow Row { get; }
    public LegacyPick[] Kinds { get; }
    public LegacyPick[] Categories { get; }
    public LegacyPick[] VatCategories { get; }
    public LegacyPick[] VatRates { get; }
    public LegacyPick[] VatRegisters { get; }
    public LegacyOwnPick[] OwnFields { get; }
    public bool IsKind => Row.Kind == LegacyMappingKinds.DocumentKind;
    public bool IsCategory => Row.Kind == LegacyMappingKinds.Category;
    public bool IsVat => Row.Kind == LegacyMappingKinds.Vat;
    public bool IsCountry => Row.Kind == LegacyMappingKinds.Country;
    public bool IsOwnField => Row.Kind == LegacyMappingKinds.OwnField;
    // Pola typu „tekst” dla tego miejsca nie ma: dodaje je administrator instalacji.
    public bool HasNoOwnFields => IsOwnField && OwnFields.Length == 1;
    public bool IsNewKind => IsKind && kind is { Id: null };
    public string Title => $"{LegacyMappingKinds.Label(Row.Kind)} {Row.Source}{(Row.Description.Length > 0 ? ": " + Row.Description : "")}";
    // Po numerze wewnętrznym i dacie dokument znajduje się w starym programie.
    public string UsesText => Row.Examples.Length == 0 ? "" : (Row.IsOfContractor ? "Kontrahenci: " : "Dokumenty w starym programie: ")
        + string.Join("; ", Row.Examples.Select(x => Row.IsOfContractor ? $"nr {x.Key} {x.Text}".TrimEnd()
            : $"nr wewnętrzny {x.Key}{(x.Date is { } d ? $" z {d:dd.MM.yyyy}" : "")} ({(x.Text.Length > 0 ? x.Text : "bez numeru dokumentu")})"))
        + (Row.Records.Length > Row.Examples.Length ? $" i jeszcze {Row.Records.Length - Row.Examples.Length}." : ".");
    public string? Remark => Row.Remark;

    public LegacyPick? Kind { get => kind; set => Set(ref kind, value); }
    public string NewSymbol { get => newSymbol; set => Set(ref newSymbol, value ?? ""); }
    public bool IsReceiptInvoice { get => isReceiptInvoice; set => Set(ref isReceiptInvoice, value); }
    public LegacyPick? Category { get => category; set => Set(ref category, value); }
    public LegacyPick? VatCategory { get => vatCategory; set => Set(ref vatCategory, value); }
    public LegacyPick? VatRate { get => vatRate; set => Set(ref vatRate, value); }
    public LegacyPick? VatRegister { get => vatRegister; set => Set(ref vatRegister, value); }
    public LegacyOwnPick? OwnField { get => ownField; set => Set(ref ownField, value); }
    public string Country { get => country; set => Set(ref country, value ?? ""); }

    // null — użytkownik jeszcze nie wybrał odpowiednika.
    public LegacyTarget? Target => Row.Kind switch
    {
        LegacyMappingKinds.DocumentKind => kind is null || (IsNewKind && newSymbol.Trim().Length == 0) ? null : new(IsNewKind ? null : kind.Id, IsNewKind ? newSymbol.Trim() : null, IsReceiptInvoice: isReceiptInvoice && Row.CanBeReceiptInvoice),
        LegacyMappingKinds.Category => category is null ? null : new(AccountingCategoryId: category.Id),
        LegacyMappingKinds.Vat => vatCategory is null || vatRate is null || vatRegister is null ? null : new(VatCategoryId: vatCategory.Id, VatRateId: vatRate.Id, VatRegisterId: vatRegister.Id),
        LegacyMappingKinds.OwnField => ownField is null ? null : new(OwnField: ownField.Name),
        _ => country.Trim().Length == 2 ? new(CountryCode: country.Trim().ToUpperInvariant()) : null
    };
    public bool CanApprove => Target is { } target && target != Row.Target;

    private void Set<T>(ref T field, T value, [CallerMemberName] string? name = null)
    {
        if (EqualityComparer<T>.Default.Equals(field, value)) return;
        field = value;
        foreach (var changed in new[] { name, nameof(IsNewKind), nameof(Target), nameof(CanApprove) }) PropertyChanged?.Invoke(this, new(changed));
    }
}

public sealed record LegacyContractorPick(LegacyContractorChoice Choice, string Text) { public override string ToString() => Text; }

// ADR-080 §4.4: decyzja o zaznaczonym kontrahencie — nowy, istniejący albo ten sam co inny kontrahent starego programu, i kod w kartotece.
public sealed class LegacyContractorEditor : INotifyPropertyChanged
{
    private LegacyContractorPick? choice;
    private string code, country = "";
    public event PropertyChangedEventHandler? PropertyChanged;

    public LegacyContractorEditor(LegacyContractorRow row)
    {
        Row = row;
        Options = [.. row.Options.Select(x => new LegacyContractorPick(x.Choice, x.Text))];
        var start = row.Choice ?? row.Proposal;
        choice = start is null ? null : Options.FirstOrDefault(x => x.Choice == start with { Code = null });
        code = start?.Code ?? "";
    }

    public LegacyContractorRow Row { get; }
    public LegacyContractorPick[] Options { get; }
    public string Title => $"{Row.Key} — {Row.Name}";
    public string? Remark => Row.Remark;
    public bool CanEdit => Row.State is LegacyContractorStates.Ready or LegacyContractorStates.Decision or LegacyContractorStates.Waiting && Options.Length > 0;
    public bool HasCode => CanEdit && choice?.Choice.Action is LegacyContractorActions.Create or LegacyContractorActions.Link;
    public LegacyContractorPick? Choice { get => choice; set { if (value == choice) return; choice = value; Changed(nameof(Choice)); } }
    public string Code { get => code; set { if ((value ?? "") == code) return; code = value ?? ""; Changed(nameof(Code)); } }
    public LegacyContractorChoice? Decision => choice is null ? null : choice.Choice with { Code = HasCode && code.Trim().Length > 0 ? code.Trim().ToUpperInvariant() : null };
    public bool CanApprove => CanEdit && Decision is { } decision && decision != Row.Choice;

    // §10.12: kraj bez odpowiednika zatwierdza się od razu tutaj, bez przechodzenia do zakładki „Słowniki”.
    public bool AsksCountry => Row.CountryCode is null && Row.CountryKey is not null && Row.State != LegacyContractorStates.Moved;
    public string CountryHint => $"Kraj w starym programie: {Row.CountryText}. Podaj dwuliterowy kod (np. PL, DE) — dotyczy wszystkich kontrahentów z tym krajem.";
    public string Country { get => country; set { if ((value ?? "") == country) return; country = value ?? ""; Changed(nameof(Country)); } }
    public string? CountryDecision => AsksCountry && country.Trim().ToUpperInvariant() is { Length: 2 } x && x.All(char.IsAsciiLetterUpper) ? x : null;

    private void Changed(string name)
    {
        foreach (var changed in new[] { name, nameof(HasCode), nameof(Decision), nameof(CountryDecision), nameof(CanApprove) }) PropertyChanged?.Invoke(this, new(changed));
    }
}

// ADR-080 §10.12: pozycja kartoteki towarów i usług, która powstanie z zaznaczonej pozycji starego programu — panel pod tabelą. Zaczyna od zatwierdzonej treści
// albo propozycji programu; pytania programu są nad polami.
public sealed class LegacyProductEditor : INotifyPropertyChanged
{
    public const string NoneText = "— puste —";
    private string name, code, unit, pkwiu, gtin, cn, pkob;
    private LegacyPick? type, vatRate, vatCategory, saleCategory, purchaseCategory, gtu;
    private bool isActive;
    public event PropertyChangedEventHandler? PropertyChanged;

    public LegacyProductEditor(LegacyProductRow row, LegacyProductView view, LegacyProductTarget? approved)
    {
        (Row, Approved) = (row, approved);
        static LegacyPick[] All(IEnumerable<LegacyOption> options) => [new(null, NoneText), .. options.Select(x => new LegacyPick(x.Id, x.Text))];
        Types = [new(null, NoneText), new(1, "towar"), new(2, "usługa")];
        (VatRates, VatCategories, Categories, GtuCodes) = (All(view.VatRates), All(view.VatCategories), All(view.Categories), All(view.GtuCodes));
        var x = approved ?? row.Proposal;
        (name, code, unit, pkwiu, gtin, cn, pkob, isActive) = (x.Name, x.Code ?? "", x.Unit ?? "", x.Pkwiu ?? "", x.Gtin ?? "", x.Cn ?? "", x.Pkob ?? "", x.IsActive);
        type = Types[x.Type switch { "Goods" => 1, "Service" => 2, _ => 0 }];
        static LegacyPick Pick(LegacyPick[] options, int? id) => options.FirstOrDefault(o => o.Id == id) ?? options[0];
        (vatRate, vatCategory, saleCategory, purchaseCategory, gtu) = (Pick(VatRates, x.VatRateId), Pick(VatCategories, x.VatCategoryId), Pick(Categories, x.SaleCategoryId),
            Pick(Categories, x.PurchaseCategoryId), Pick(GtuCodes, x.GtuCodeId));
    }

    public LegacyProductRow Row { get; }
    public LegacyProductTarget? Approved { get; }
    public LegacyPick[] Types { get; }
    public LegacyPick[] VatRates { get; }
    public LegacyPick[] VatCategories { get; }
    public LegacyPick[] Categories { get; }
    public LegacyPick[] GtuCodes { get; }
    public bool CanEdit => Row.State != LegacyProductStates.Moved;
    public string Title => $"{Row.Key} — {Row.Name}" + (Row.State == LegacyProductStates.Moved ? " · przeniesiony do kartoteki" : "");
    // Pytania programu, uwagi i wartości ze starego programu, które nie mają pola w kartotece wprost.
    public string? Remark => string.Join(" ", Row.Questions.Select(q => q.Text).Append(Row.Remark).OfType<string>()) is { Length: > 0 } text ? text : null;
    public string Old => $"W starym programie: stawka {Row.OldRate ?? "(brak)"}, rodzaj {Row.OldType ?? "(brak)"}, jednostka {Row.Unit ?? "(brak)"}" + (Row.OldGtu is { } g ? $", JPK {g}" : "") + (Row.IsActive ? "." : ", nieużywany.");

    public string Name { get => name; set => Set(ref name, value ?? ""); }
    public string Code { get => code; set => Set(ref code, value ?? ""); }
    public string Unit { get => unit; set => Set(ref unit, value ?? ""); }
    public string Pkwiu { get => pkwiu; set => Set(ref pkwiu, value ?? ""); }
    public string Gtin { get => gtin; set => Set(ref gtin, value ?? ""); }
    public string Cn { get => cn; set => Set(ref cn, value ?? ""); }
    public string Pkob { get => pkob; set => Set(ref pkob, value ?? ""); }
    public bool IsActive { get => isActive; set => Set(ref isActive, value); }
    public LegacyPick? Type { get => type; set => Set(ref type, value); }
    public LegacyPick? VatRate { get => vatRate; set => Set(ref vatRate, value); }
    public LegacyPick? VatCategory { get => vatCategory; set => Set(ref vatCategory, value); }
    public LegacyPick? SaleCategory { get => saleCategory; set => Set(ref saleCategory, value); }
    public LegacyPick? PurchaseCategory { get => purchaseCategory; set => Set(ref purchaseCategory, value); }
    public LegacyPick? Gtu { get => gtu; set => Set(ref gtu, value); }

    private static string? Blank(string text) => text.Trim() is { Length: > 0 } x ? x : null;
    public LegacyProductTarget Target => new(name.Trim(), Blank(code), type?.Id switch { 1 => "Goods", 2 => "Service", _ => null }, Blank(unit), vatRate?.Id, vatCategory?.Id,
        saleCategory?.Id, purchaseCategory?.Id, gtu?.Id, Blank(pkwiu), Blank(gtin), Blank(pkob), Blank(cn), isActive);
    // Zatwierdzić trzeba pozycję z pytaniami, a każdą inną — gdy treść różni się od propozycji albo poprzedniego zatwierdzenia.
    public bool CanApprove => CanEdit && name.Trim().Length > 0 && (Target != (Approved ?? Row.Proposal) || (Approved is null && Row.Questions.Length > 0));

    private void Set<T>(ref T field, T value, [CallerMemberName] string? property = null)
    {
        if (EqualityComparer<T>.Default.Equals(field, value)) return;
        field = value;
        foreach (var changed in new[] { property, nameof(Target), nameof(CanApprove) }) PropertyChanged?.Invoke(this, new(changed));
    }
}

public sealed record LegacyDocumentPick(LegacyDocumentChoice Choice, string Text) { public override string ToString() => Text; }

// Wybór roku, od którego przenosimy dokumenty. Year = null — cała historia.
public sealed record LegacyYearPick(int? Year, string Text) { public override string ToString() => Text; }

// ADR-080 §4.5: decyzja o zaznaczonym dokumencie — nowy, ten sam co istniejący albo która wersja zostaje.
public sealed class LegacyDocumentEditor : INotifyPropertyChanged
{
    private LegacyDocumentPick? choice;
    public event PropertyChangedEventHandler? PropertyChanged;

    public LegacyDocumentEditor(LegacyDocumentRow row)
    {
        Row = row;
        Options = [.. row.Options.Select(x => new LegacyDocumentPick(x.Choice, x.Text))];
        choice = (row.Choice ?? row.Proposal) is { } start ? Options.FirstOrDefault(x => x.Choice == start) : null;
    }

    public LegacyDocumentRow Row { get; }
    public LegacyDocumentPick[] Options { get; }
    public string Title => $"{(Row.Kind.Length > 0 ? Row.Kind : "Bez rodzaju,")} {(Row.Number.Length > 0 ? Row.Number : "bez numeru")}{(Row.Date is { } d ? $" z {d:dd.MM.yyyy}" : "")}, nr wewnętrzny {Row.Key} — {Row.Contractor}".TrimEnd(' ', '—');
    public string? Remark => Row.Remark;
    public bool CanEdit => Options.Length > 0 && Row.State is LegacyDocumentStates.Ready or LegacyDocumentStates.Decision or LegacyDocumentStates.Changed or LegacyDocumentStates.Waiting;
    public LegacyDocumentPick? Choice
    {
        get => choice;
        set
        {
            if (value == choice) return;
            choice = value;
            foreach (var changed in new[] { nameof(Choice), nameof(CanApprove) }) PropertyChanged?.Invoke(this, new(changed));
        }
    }
    public bool CanApprove => CanEdit && choice is not null && choice.Choice != Row.Choice;
}
