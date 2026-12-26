using System.Globalization;
using Vatowiec.SharedContracts;

namespace Vatowiec.Desktop.ViewModels;

// ADR-084 §5.1: wiersz „udział i opodatkowanie właściciela od miesiąca” — zapisywany razem z kontaktem.
public sealed class OwnerTermRow : EditorRow
{
    public static readonly TaxCodeChoice[] Forms = [new(null, "Jak firma"), .. OwnerTaxRules.Forms.Select(x => new TaxCodeChoice(x, IncomeTaxForms.Label(x)))];
    public static readonly TaxCodeChoice[] Advances = [new(null, "Jak firma"), .. AdvancePaymentModes.All.Select(x => new TaxCodeChoice(x, AdvancePaymentModes.Label(x)))];
    private string from = "", share = "";
    private TaxCodeChoice form = Forms[0], advance = Advances[0];
    public OwnerTermRow() { }
    public OwnerTermRow(OwnerTaxTerms value)
    {
        from = ClosedPeriodAreas.Month(value.FromPeriod);
        share = OwnerTaxRules.ShareText(value.ShareNumerator, value.ShareDenominator);
        form = Forms.FirstOrDefault(x => x.Code == value.IncomeTaxForm) ?? Forms[0];
        advance = Advances.FirstOrDefault(x => x.Code == value.AdvancePayments) ?? Advances[0];
    }
    public string From { get => from; set => Set(ref from, value ?? ""); }
    public string Share { get => share; set => Set(ref share, value ?? ""); }
    public TaxCodeChoice Form { get => form; set { if (value is not null) Set(ref form, value); } }
    public TaxCodeChoice Advance { get => advance; set { if (value is not null) Set(ref advance, value); } }

    // Nieczytelny miesiąc albo udział daje 0 — odrzuca go wspólna kontrola (OwnerTaxRules.Validate), nic nie zgadujemy.
    public OwnerTaxTerms Value()
    {
        var (numerator, denominator) = OwnerTaxRules.ParseShare(share) ?? (0, 0);
        return new(CompanyTaxSettingsViewModel.ParseMonth(from) ?? 0, numerator, denominator, form.Code, advance.Code);
    }
}

// ADR-084 §5.1: dodatkowe pola kontaktu „Właściciel” — urząd skarbowy (PIT) oraz udziały i opodatkowanie od miesiąca.
public sealed partial class ContractorCardViewModel
{
    private const int OwnerTaxOfficeLimit = 60;
    private string ownerTaxOfficeSearch = "";
    private TaxOfficeResponse[] ownerTaxOfficeChoices = [TaxOfficeResponse.None];
    private (TaxOfficeResponse[]? Offices, string Search, DetailEditor? Draft) ownerTaxOfficeKey;

    private bool IsOwnerPosition(int? positionId) =>
        positionId is { } id && ContactPositions.Any(x => x.Id == id && x.Code == OwnerTaxRules.OwnerPositionCode);

    // Pola widać przy stanowisku „Właściciel”; po zmianie stanowiska zostają widoczne, dopóki są w nich dane — program
    // ich nie kasuje, a użytkownik musi je widzieć, żeby mógł je usunąć.
    public bool IsOwnerContact => IsContactsTab && detailEditor is { } draft
        && (IsOwnerPosition(draft.PositionId) || draft.TaxOfficeCode is { Length: > 0 } || draft.TaxId is { Length: > 0 } || draft.OwnerTermRows.Count > 0);

    public string OwnerTaxOfficeSearch
    {
        get => ownerTaxOfficeSearch;
        set
        {
            if (ownerTaxOfficeSearch == (value ?? "")) return;
            ownerTaxOfficeSearch = value ?? "";
            Changed(); Changed(nameof(OwnerTaxOfficeChoices)); Changed(nameof(OwnerTaxOffice));
        }
    }

    // Ta sama tablica, dopóki nie zmieni się wyszukiwanie, szkic albo słownik — jak StableChoices (ComboBox nie może
    // dostać nowego źródła w trakcie wyboru, bo odpisuje wtedy poprzednią wartość).
    public TaxOfficeResponse[] OwnerTaxOfficeChoices
    {
        get
        {
            var key = (memory.TaxOffices, ownerTaxOfficeSearch, detailEditor);
            var code = detailEditor?.TaxOfficeCode ?? "";
            if (ownerTaxOfficeKey == key && ownerTaxOfficeChoices.Any(x => x.Code == code)) return ownerTaxOfficeChoices;
            ownerTaxOfficeKey = key;
            return ownerTaxOfficeChoices = CompanyTaxSettingsViewModel.TaxOfficeChoices(memory.TaxOffices, ownerTaxOfficeSearch, OwnerOffice(code), OwnerTaxOfficeLimit);
        }
    }
    public TaxOfficeResponse? OwnerTaxOffice
    {
        get => OwnerTaxOfficeChoices.FirstOrDefault(x => x.Code == (detailEditor?.TaxOfficeCode ?? ""));
        set
        {
            if (detailEditor is null || value is null || value.Code == (detailEditor.TaxOfficeCode ?? "")) return;
            detailEditor.TaxOfficeCode = value.Code.Length == 0 ? null : value.Code;
            host.ChangedAll();
        }
    }
    private TaxOfficeResponse? OwnerOffice(string? code) => string.IsNullOrEmpty(code) ? null
        : memory.TaxOffices.FirstOrDefault(x => x.Code == code) ?? new TaxOfficeResponse(code, "(spoza słownika)", false);

    public void AddOwnerTerm()
    {
        if (busy || !CanEditDetails || detailEditor is not { } draft) return;
        // Pierwszy wpis od stycznia bieżącego roku, kolejny od stycznia następnego — do zmiany; udział wpisuje użytkownik.
        var last = draft.OwnerTermRows.Select(x => CompanyTaxSettingsViewModel.ParseMonth(x.From) ?? 0).DefaultIfEmpty(0).Max();
        var year = last == 0 ? PolishTime.Today(TimeProvider.System).Year : last / 100 + 1;
        draft.OwnerTermRows.Add(new OwnerTermRow { From = "01." + year.ToString(CultureInfo.InvariantCulture) });
        host.ChangedAll();
    }
    public void RemoveOwnerTerm(OwnerTermRow row)
    {
        if (busy || !CanEditDetails || detailEditor is null) return;
        detailEditor.OwnerTermRows.Remove(row);
        host.ChangedAll();
    }

    // Suma udziałów wspólników własnej firmy (zapisane kontakty) — uwaga pod tabelą, bez blokady zapisu.
    public string OwnerSharesWarning => !IsContactsTab || editor is not { IsNew: false, Id: 0 } ? ""
        : OwnerTaxRules.ShareWarning([.. DetailRows.Where(x => IsOwnerPosition(x.Data.PositionId)).Select(x => x.Data.OwnerTerms)]) ?? "";

    private string? OwnerShareText(OwnerTaxTerms[]? terms)
    {
        var today = PolishTime.Today(TimeProvider.System);
        return OwnerTaxRules.EffectiveFor(terms, today.Year * 100 + today.Month) is { } now ? OwnerTaxRules.ShareText(now.ShareNumerator, now.ShareDenominator) : null;
    }
}
