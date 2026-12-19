using Vatowiec.SharedContracts;

namespace Vatowiec.Desktop.ViewModels;

// ADR-080 §4.6: krok 5 — zakładka „Środki trwałe”: karty, dotychczasowe odpisy i wyposażenie starego programu.
public sealed partial class LegacyImportViewModel
{
    private LegacyAssetView? assets;
    private string? endKind;

    private static LegacyImportRow AssetRow(LegacyAssetRow x) => new(x, column => column switch
    {
        "State" => LegacyAssetStates.Label(x.State),
        "Status" => x.Status.Length == 0 ? "" : AssetStatuses.Label(x.Status),
        "InventoryNumber" => x.InventoryNumber,
        "Name" => x.Name,
        "Symbol" => x.Symbol,
        "EnteredOn" => x.EnteredOn,
        "Value" => x.Value,
        "Rate" => x.Rate,
        "WriteOffs" => x.WriteOffs,
        "LastPeriod" => x.LastPeriod,
        "Written" => x.Written,
        "WrittenCost" => x.WrittenCost,
        "Net" => x.Net,
        "EndedOn" => x.EndedOn,
        "EndReason" => x.EndReason,
        _ => x.Remark
    });

    private string AssetsFooter => assets is not { } x ? "" : x.Rows.Length == 0 ? "W starym programie nie ma środków trwałych ani wyposażenia."
        : string.Join(" · ", LegacyLedgerStates.All.Select(s => (State: s, Count: x.Rows.Count(r => r.State == s))).Where(s => s.Count > 0).Select(s => $"{LegacyAssetStates.Label(s.State)}: {Count(s.Count)}"));

    // Powód stanu zaznaczonego wiersza: kolumna „Uwaga” jest ostatnia i zwykle poza widocznym obszarem.
    public string? CurrentRemark => current?.Item switch
    {
        LegacyLedgerRow x when tab == LedgerTab => x.Remark,
        LegacyTaxCheckRow x when tab == TaxCheckTab => x.Remark,
        LegacyAssetRow x when tab == AssetsTab => x.Remark,
        LegacyClosingRow x when tab == ClosingTab => string.Join(" ", new[] { x.Difference is null ? null : $"Różnica: {x.Difference}.", x.Remark }.OfType<string>()) is { Length: > 0 } text ? text : null,
        _ => null
    };
    public bool HasRemarkPanel => CurrentRemark is not null || AsksEndKind || AsksClosingNotes;

    private LegacyAssetRow? AssetCurrent => tab == AssetsTab ? current?.Item as LegacyAssetRow : null;
    public bool AsksEndKind => canImport && AssetCurrent is { NeedsDecision: true, NeedsEndKind: true, CanUseOld: true };
    // Stałe napisy — lista wyboru nie gubi zaznaczenia przy odświeżeniu.
    public static string[] EndKinds { get; } = [.. AssetEventKinds.Ends.Select(AssetEventKinds.Label)];
    public string? EndKind { get => endKind; set { if (value == endKind) return; endKind = value; ChangedAll(); } }

    public bool CanMoveAssets => canImport && assets?.Rows.Any(x => x.State == LegacyLedgerStates.Ready) == true;
    public bool CanTakeOldAsset => canImport && AssetCurrent is { NeedsDecision: true, CanUseOld: true } && (!AsksEndKind || endKind is not null);
    public bool CanKeepNewAsset => canImport && AssetCurrent is { State: LegacyLedgerStates.Changed };

    public Task MoveAssets() => !CanMoveAssets || Batch is not { } batch ? Task.CompletedTask : run(async () =>
    {
        var result = await api.MoveLegacyAssets(companyId, batch.Id, new(assets!.PlanToken));
        assets = result.View;
        Arrange(current?.Item);
        var open = assets.Rows.Count(x => x.State is LegacyLedgerStates.Waiting or LegacyLedgerStates.Changed);
        report($"Przeniesiono środki trwałe. Nowe karty: {Count(result.Created)}, odświeżone: {Count(result.Replaced)}." + (open > 0 ? $" Czekają: {Count(open)}." : "") + " Sprawdź karty w DOKUMENTY → Środki trwałe.");
    });

    public Task TakeOldAsset() => CanTakeOldAsset
        ? ResolveAsset(true, AsksEndKind ? AssetEventKinds.Ends.First(x => AssetEventKinds.Label(x) == endKind) : null, "Karta ma treść ze starego programu.") : Task.CompletedTask;
    public Task KeepNewAsset() => CanKeepNewAsset ? ResolveAsset(false, null, "Zostaje karta z Vatowca.") : Task.CompletedTask;

    private Task ResolveAsset(bool useOld, string? kind, string done) => Batch is not { } batch || AssetCurrent is not { } row || assets is null ? Task.CompletedTask : run(async () =>
    {
        assets = await api.ResolveLegacyAsset(companyId, batch.Id, new(assets!.PlanToken, row.Key, useOld, kind));
        endKind = null;
        Arrange(current?.Item);
        report(done);
    });
}
