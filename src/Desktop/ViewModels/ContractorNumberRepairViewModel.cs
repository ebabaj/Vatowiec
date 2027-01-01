using System.ComponentModel;
using System.Runtime.CompilerServices;
using Vatowiec.Desktop.Services;
using Vatowiec.SharedContracts;

namespace Vatowiec.Desktop.ViewModels;

public sealed record NumberRepairScopeChoice(string Code, string Name) { public override string ToString() => Name; }

// ADR-112: zakładka „Naprawa numeru” karty kontrahenta. Zapis jest możliwy dopiero po podglądzie skutków dla dokładnie tych samych numerów i zakresu;
// każda zmiana pola wymaga nowego podglądu. Co wolno zmienić, rozstrzyga serwer (ContractorNumberRepairService).
public sealed class ContractorNumberRepairViewModel(IVatowiecApiClient api, Guid companyId, int contractorId, string rowVersion, ScreenHost host, Func<ContractorNumberRepairResult, Task> repaired) : INotifyPropertyChanged
{
    private static readonly NumberRepairScopeChoice[] AllScopes =
    [
        new(NumberRepairScopes.Card, "Tylko kartoteka — dokumenty zostają przy dawnym numerze"),
        new(NumberRepairScopes.All, "Kartoteka i wszystkie dokumenty, które można poprawić"),
        new(NumberRepairScopes.FromDate, "Kartoteka i dokumenty wystawione od wskazanego dnia")
    ];

    private ContractorNumberRepairStart? start;
    private ContractorNumberRepairPreview? preview;
    private string taxId = "", vatEuId = "", reason = "";
    private NumberRepairScopeChoice scope = AllScopes[1];
    private DateTime? from;
    private bool sameEntity, acceptWarnings;
    private Guid operationId = Guid.NewGuid();

    public event PropertyChangedEventHandler? PropertyChanged;
    public string TaxId { get => taxId; set => SetPlan(ref taxId, value ?? ""); }
    public string VatEuId { get => vatEuId; set => SetPlan(ref vatEuId, value ?? ""); }
    public NumberRepairScopeChoice[] Scopes => AllScopes;
    // Lista wyboru przy ponownym wczytaniu potrafi podać null — wybór zostaje.
    public NumberRepairScopeChoice? Scope { get => scope; set { if (value is not null && value != scope) { SetPlan(ref scope, value); Changed(nameof(IsFromDate)); } } }
    public bool IsFromDate => scope.Code == NumberRepairScopes.FromDate;
    public DateTime? From { get => from; set => SetPlan(ref from, value); }
    public bool SameEntity { get => sameEntity; set { sameEntity = value; Changed(); } }
    public string Reason { get => reason; set { reason = value ?? ""; Changed(); } }
    public bool AcceptWarnings { get => acceptWarnings; set { acceptWarnings = value; Changed(); } }

    public string CurrentText => start is null ? "" : $"Na karcie jest teraz: {Numbers(start.TaxId, start.VatEuId)}. Dokumenty kontrahenta: {start.Documents}"
        + (start.Kept > 0 ? $", w tym {start.Kept} z dawnym numerem po wcześniejszej naprawie." : ".");
    public string SuggestionText => start is not null && start.SuggestedVatEuId != start.VatEuId
        ? $"Program proponuje przeniesienie numeru do pola VAT UE: {start.SuggestedVatEuId}. Sprawdź, czy to na pewno numer VAT UE tego kontrahenta, np. w VIES." : "";
    public bool HasPreview => preview is not null;
    public string ChangeText => preview is null ? "" : $"{Numbers(preview.OldTaxId, preview.OldVatEuId)}  →  {Numbers(preview.NewTaxId, preview.NewVatEuId)}";
    public string KindText => preview?.Kind switch
    {
        NumberRepairKinds.Classification => "Ten sam numer, zapisany w innym polu albo z prefiksem kraju.",
        NumberRepairKinds.Identifier => "Numer jest inny niż dotychczasowy. Poprawia się tak tylko błąd w numerze tego samego podmiotu; inny podmiot to nowy kontrahent.",
        _ => ""
    };
    public bool NeedsConfirmation => preview?.Kind == NumberRepairKinds.Identifier;
    public string CountText => preview is null ? "" : $"Dokumenty z nowym numerem: {preview.Changed}. Dokumenty, które zostaną przy dawnym numerze: {preview.Kept}.";
    public string[] Consequences => preview?.Consequences ?? [];
    public string WarningText => preview is { Warnings.Length: > 0 } x ? string.Join(Environment.NewLine, x.Warnings) : "";
    public bool HasWarnings => preview is { Warnings.Length: > 0 };
    public string[] Documents => preview is null ? [] : [.. preview.Documents.Select(x => string.Join(" · ", new[] { x.Symbol, x.Number ?? "bez numeru", x.IssueDate?.ToString("dd.MM.yyyy"),
        x.Now ?? "bez numeru podatkowego", x.Changes ? "→ nowy numer" : x.Why }.Where(t => !string.IsNullOrEmpty(t)))), .. Hidden is > 0 and var more ? new[] { $"… i {more} kolejnych dokumentów" } : []];
    private int Hidden => preview is null || start is null || preview.Documents.Length == 0 ? 0 : start.Documents - preview.Documents.Length;
    public bool HasDocuments => Documents.Length > 0;
    public bool CanSave => preview is not null;
    public bool IsDirty => start is not null && (preview is not null || taxId != (start.SuggestedTaxId ?? "") || vatEuId != (start.SuggestedVatEuId ?? "") || reason.Length > 0);

    private static string Numbers(string? tax, string? vat) => string.Join(", ", new[] { string.IsNullOrEmpty(tax) ? null : $"NIP / nr podatkowy {tax}", string.IsNullOrEmpty(vat) ? null : $"VAT UE {vat}" }.OfType<string>()) is { Length: > 0 } x ? x : "brak numeru";

    public Task Load() => host.Run(async () =>
    {
        start = await api.NumberRepairStart(companyId, contractorId);
        (taxId, vatEuId) = (start.SuggestedTaxId ?? "", start.SuggestedVatEuId ?? "");
        ChangedAll();
    });

    private ContractorNumberRepairRequest Request() => new(Empty(taxId), Empty(vatEuId), scope.Code, IsFromDate && from is { } day ? DateOnly.FromDateTime(day) : null);
    private static string? Empty(string text) => string.IsNullOrWhiteSpace(text) ? null : text.Trim();

    public Task Preview() => host.Run(async () =>
    {
        if (Empty(taxId) is null && Empty(vatEuId) is null) throw new ArgumentException("Podaj numer podatkowy albo numer VAT UE.");
        if (IsFromDate && from is null) throw new ArgumentException("Podaj dzień, od którego poprawić dokumenty.");
        ResetPreview();
        preview = await api.NumberRepairPreview(companyId, contractorId, Request());
        operationId = Guid.NewGuid();
        ChangedAll();
        host.Report("Obejrzyj skutki. Niczego jeszcze nie zapisano.");
    });

    public Task Save() => host.Run(async () =>
    {
        if (preview is not { } seen) throw new ArgumentException("Najpierw obejrzyj skutki.");
        if (NeedsConfirmation && (!sameEntity || Empty(reason) is null)) throw new ArgumentException("Potwierdź, że to ten sam podmiot, i napisz, skąd to wiadomo.");
        if (HasWarnings && !acceptWarnings) throw new ArgumentException("Przeczytaj ostrzeżenia i zaznacz zgodę na zapis mimo nich.");
        var result = await api.RepairNumber(companyId, contractorId, Request() with
        {
            PlanToken = seen.PlanToken,
            OperationId = operationId,
            SameEntity = sameEntity,
            Reason = Empty(reason),
            AcceptWarnings = acceptWarnings
        });
        await repaired(result);
    });

    // Sprawdzenie wpisanego numeru przed zapisem; wynik trafia do historii sprawdzeń kontrahenta i do podglądu skutków.
    public Task CheckVies() => host.Run(async () =>
    {
        if (Empty(vatEuId) is not { } number) throw new ArgumentException("Wpisz numer VAT UE do sprawdzenia.");
        var result = await api.Verify(companyId, contractorId, new VerificationRequest(Guid.NewGuid(), "Vies", rowVersion, VatEuId: number));
        ResetPreview();
        host.Report($"VIES ({result.Environment}): {result.Message}{(result.Data.Name is { Length: > 0 } name && name != "---" ? $" Nazwa: {name}." : "")}");
    });

    private void SetPlan<T>(ref T field, T value, [CallerMemberName] string? name = null)
    {
        if (EqualityComparer<T>.Default.Equals(field, value)) return;
        field = value;
        Changed(name);
        ResetPreview();
    }

    private void ResetPreview()
    {
        if (preview is null) return;
        preview = null; sameEntity = false; acceptWarnings = false;
        ChangedAll();
        host.ChangedAll();
    }

    private void Changed([CallerMemberName] string? name = null) => PropertyChanged?.Invoke(this, new(name));
    private void ChangedAll() => PropertyChanged?.Invoke(this, new(string.Empty));
}
