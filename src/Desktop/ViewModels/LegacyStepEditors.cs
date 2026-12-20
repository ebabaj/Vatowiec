using System.ComponentModel;
using System.Runtime.CompilerServices;
using Vatowiec.SharedContracts;

namespace Vatowiec.Desktop.ViewModels;

// Pozycja listy wyboru. Id = null — świadomy brak odpowiednika (np. „bez ujęcia w księdze”) albo nowy rodzaj dokumentu.
public sealed record LegacyPick(int? Id, string Text) { public override string ToString() => Text; }

// ADR-080 §4.3: odpowiednik zaznaczonej pozycji słownika — panel pod tabelą. Zaczyna od zatwierdzonego odpowiednika albo propozycji programu.
public sealed class LegacyMappingEditor : INotifyPropertyChanged
{
    public const string NewKindText = "Nowy rodzaj…", NoEntryText = "— bez ujęcia w księdze —", NoRateText = "— bez stawki —", NoRegisterText = "— poza ewidencją VAT —";
    private LegacyPick? kind, category, vatCategory, vatRate, vatRegister;
    private string newSymbol = "", country = "";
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
        if ((row.Target ?? row.Proposal) is not { } start) return;
        kind = start.NewSymbol is null ? Kinds.FirstOrDefault(x => x.Id is not null && x.Id == start.DocumentKindId) : Kinds[0];
        newSymbol = start.NewSymbol ?? "";
        category = Categories.FirstOrDefault(x => x.Id == start.AccountingCategoryId);
        vatCategory = VatCategories.FirstOrDefault(x => x.Id == start.VatCategoryId);
        vatRate = VatRates.FirstOrDefault(x => x.Id == start.VatRateId);
        vatRegister = VatRegisters.FirstOrDefault(x => x.Id == start.VatRegisterId);
        country = start.CountryCode ?? "";
    }

    public LegacyMappingRow Row { get; }
    public LegacyPick[] Kinds { get; }
    public LegacyPick[] Categories { get; }
    public LegacyPick[] VatCategories { get; }
    public LegacyPick[] VatRates { get; }
    public LegacyPick[] VatRegisters { get; }
    public bool IsKind => Row.Kind == LegacyMappingKinds.DocumentKind;
    public bool IsCategory => Row.Kind == LegacyMappingKinds.Category;
    public bool IsVat => Row.Kind == LegacyMappingKinds.Vat;
    public bool IsCountry => Row.Kind == LegacyMappingKinds.Country;
    public bool IsNewKind => IsKind && kind is { Id: null };
    public string Title => $"{LegacyMappingKinds.Label(Row.Kind)} {Row.Source}{(Row.Description.Length > 0 ? ": " + Row.Description : "")}";
    // Po numerze wewnętrznym i dacie dokument znajduje się w starym programie.
    public string UsesText => Row.Examples.Length == 0 ? "" : (IsCountry ? "Kontrahenci: " : "Dokumenty w starym programie: ")
        + string.Join("; ", Row.Examples.Select(x => IsCountry ? $"nr {x.Key} {x.Text}".TrimEnd()
            : $"nr wewnętrzny {x.Key}{(x.Date is { } d ? $" z {d:dd.MM.yyyy}" : "")} ({(x.Text.Length > 0 ? x.Text : "bez numeru dokumentu")})"))
        + (Row.Records.Length > Row.Examples.Length ? $" i jeszcze {Row.Records.Length - Row.Examples.Length}." : ".");
    public string? Remark => Row.Remark;

    public LegacyPick? Kind { get => kind; set => Set(ref kind, value); }
    public string NewSymbol { get => newSymbol; set => Set(ref newSymbol, value ?? ""); }
    public LegacyPick? Category { get => category; set => Set(ref category, value); }
    public LegacyPick? VatCategory { get => vatCategory; set => Set(ref vatCategory, value); }
    public LegacyPick? VatRate { get => vatRate; set => Set(ref vatRate, value); }
    public LegacyPick? VatRegister { get => vatRegister; set => Set(ref vatRegister, value); }
    public string Country { get => country; set => Set(ref country, value ?? ""); }

    // null — użytkownik jeszcze nie wybrał odpowiednika.
    public LegacyTarget? Target => Row.Kind switch
    {
        LegacyMappingKinds.DocumentKind => kind is null || (IsNewKind && newSymbol.Trim().Length == 0) ? null : IsNewKind ? new(NewSymbol: newSymbol.Trim()) : new(DocumentKindId: kind.Id),
        LegacyMappingKinds.Category => category is null ? null : new(AccountingCategoryId: category.Id),
        LegacyMappingKinds.Vat => vatCategory is null || vatRate is null || vatRegister is null ? null : new(VatCategoryId: vatCategory.Id, VatRateId: vatRate.Id, VatRegisterId: vatRegister.Id),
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
    private string code;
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

    private void Changed(string name)
    {
        foreach (var changed in new[] { name, nameof(HasCode), nameof(Decision), nameof(CanApprove) }) PropertyChanged?.Invoke(this, new(changed));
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
