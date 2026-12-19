using System.Globalization;
using Vatowiec.SharedContracts;

namespace Vatowiec.Desktop.ViewModels;

// ADR-080 §4.6, §4.8: krok 4 — zakładki „Księga” (wpisy księgi, ewidencji przychodów i remanenty) i „Uzgodnienie podatku”.
public sealed partial class LegacyImportViewModel
{
    private LegacyLedgerView? ledger;
    private LegacyTaxCheck? taxCheck;

    private void ForgetLedger() => (ledger, taxCheck, assets, closing) = (null, null, null, null);

    private static LegacyImportRow LedgerRow(LegacyLedgerRow x) => new(x, column => column switch
    {
        "State" => LegacyLedgerStates.Label(x.State),
        "Period" => x.Period == 0 ? null : x.Period,
        "Number" => x.Number,
        "Date" => x.Date == default ? null : x.Date,
        "Kind" => x.Kind,
        "ProofNumber" => x.ProofNumber,
        "Contractor" => x.Contractor,
        "Target" => LegacyLedgerTargets.Label(x.Target),
        "Revenue" => x.Revenue,
        "Cost" => x.Cost,
        "Key" => x.Key,
        _ => x.Remark
    });

    private static LegacyImportRow TaxCheckRow(LegacyTaxCheckRow x) => new(x, column => column switch
    {
        "Period" => x.Period,
        "Form" => x.Form is null ? "nie ustalono" : IncomeTaxForms.Label(x.Form),
        "State" => x.IsEqual ? "zgodne" : "różnica",
        "OldRevenue" => x.OldRevenue,
        "NewRevenue" => x.NewRevenue,
        "RevenueDifference" => x.RevenueDifference,
        "OldCost" => x.OldCost,
        "NewCost" => x.NewCost,
        "CostDifference" => x.CostDifference,
        "RevenueYear" => x.NewRevenueYear,
        "CostYear" => x.NewCostYear,
        "OldRevenueYear" => x.Settlement?.Revenue,
        "OldCostYear" => x.Settlement?.Cost,
        "Income" => x.Settlement?.Income,
        "EarlierLoss" => x.Settlement?.EarlierLoss,
        "Contributions" => x.Settlement?.Contributions,
        "TaxBase" => x.Settlement?.TaxBase,
        "Tax" => x.Settlement?.Tax,
        "Advance" => x.Settlement?.Advance,
        "Paid" => x.Settlement?.Paid,
        "PaidOn" => x.Settlement?.PaidOn,
        _ => x.Remark
    });

    private string LedgerFooter => ledger is not { } x ? "" :
        string.Join(" · ", LegacyLedgerStates.All.Select(s => (State: s, Count: x.Rows.Count(r => r.State == s))).Where(s => s.Count > 0).Select(s => $"{LegacyLedgerStates.Label(s.State)}: {Count(s.Count)}"))
        + (x.Forms.Length == 0 ? "" : Environment.NewLine + "Formy opodatkowania w starym programie: " + string.Join(", ", x.Forms.Select(FormText)) + ".");

    private static string FormText(LegacyTaxForm x) => string.Create(CultureInfo.InvariantCulture, $"od {x.Period % 100:00}.{x.Period / 100} {x.Source}")
        + (x.Form is null ? " (nieznany kod — podaj formę w Ustawieniach firmy)" : x.Current is null ? " (w Vatowcu nie ustalono)" : x.Current != x.Form ? $" (w Vatowcu: {IncomeTaxForms.Label(x.Current)})" : "");

    private string TaxCheckFooter => taxCheck is not { } x ? "" : $"Zgodne miesiące: {Count(x.Rows.Count(r => r.IsEqual))} z {Count(x.Rows.Length)}. Dawne rozliczenia podatku są tylko do wglądu.";

    public bool CanAcceptForms => canImport && ledger?.HasMissingForms == true;
    public bool CanMoveLedger => canImport && ledger?.Rows.Any(x => x.State == LegacyLedgerStates.Ready) == true;
    private LegacyLedgerRow? LedgerCurrent => tab == LedgerTab ? current?.Item as LegacyLedgerRow : null;
    public bool CanTakeOldEntry => canImport && LedgerCurrent is { NeedsDecision: true, CanUseOld: true };
    public bool CanKeepNewEntry => canImport && LedgerCurrent is { State: LegacyLedgerStates.Changed };
    public int? LedgerDocumentToOpen => LedgerCurrent?.DocumentId;

    public Task AcceptForms() => !CanAcceptForms || Batch is not { } batch ? Task.CompletedTask : run(async () =>
    {
        ledger = await api.AcceptLegacyTaxForms(companyId, batch.Id, new(ledger!.PlanToken));
        (taxCheck, assets) = (null, null);
        Arrange(current?.Item);
        report("Zapisano formy opodatkowania ze starego programu. Sprawdź je w Ustawieniach firmy → Podatki.");
    });

    public Task TakeOldEntry() => CanTakeOldEntry ? ResolveEntry(true, "Wpis ma znowu treść ze starego programu.") : Task.CompletedTask;
    public Task KeepNewEntry() => CanKeepNewEntry ? ResolveEntry(false, "Zostaje wpis z Vatowca.") : Task.CompletedTask;

    private Task ResolveEntry(bool useOld, string done) => Batch is not { } batch || LedgerCurrent is not { } row || ledger is null ? Task.CompletedTask : run(async () =>
    {
        ledger = await api.ResolveLegacyLedger(companyId, batch.Id, new(ledger!.PlanToken, row.Key, useOld));
        taxCheck = null;
        Arrange(current?.Item);
        report(done);
    });

    public Task MoveLedger() => !CanMoveLedger || Batch is not { } batch ? Task.CompletedTask : run(async () =>
    {
        var (created, replaced, left) = (0, 0, 0);
        do
        {
            var result = await api.MoveLegacyLedger(companyId, batch.Id, new(ledger!.PlanToken));
            (created, replaced, left, ledger, taxCheck) = (created + result.Created, replaced + result.Replaced, result.Left, result.View, null);
            Arrange(current?.Item);
            if (left > 0) report($"Przenoszenie księgi… przeniesiono {Count(created + replaced)}, zostało {Count(left)}.");
        } while (left > 0);
        var open = ledger!.Rows.Count(x => x.State is LegacyLedgerStates.Waiting or LegacyLedgerStates.Changed);
        report($"Przeniesiono księgę. Nowe wpisy: {Count(created)}, odświeżone: {Count(replaced)}." + (open > 0 ? $" Czekają: {Count(open)}." : "") + " Sprawdź zakładkę „Uzgodnienie podatku”.");
    });
}
