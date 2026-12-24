using Vatowiec.SharedContracts;

namespace Vatowiec.Desktop.ViewModels;

// ADR-080 §9 pkt 6–7: zakładka „Zakończenie” — miesiące do zamknięcia i zakończenie importu.
public sealed partial class LegacyImportViewModel
{
    private LegacyClosingView? closing;
    private string? closingNotes;
    public Func<string, Task<bool>>? Confirm { get; set; }

    private static LegacyImportRow ClosingRow(LegacyClosingRow x) => new(x, column => column switch
    {
        "Period" => x.Period,
        "Area" => ClosedPeriodAreas.Label(x.Area),
        "State" => LegacyClosingStates.Label(x.State),
        "Difference" => x.Difference,
        "Remark" => x.Remark,
        "Notes" => x.Notes,
        _ => x.ActorName
    });

    private string ClosingFooter => closing is not { } x ? "" : (x.IsCompleted ? "Import jest zakończony. " : "")
        + string.Join(" · ", LegacyClosingStates.All.Select(s => (State: s, Count: x.Rows.Count(r => r.State == s))).Where(s => s.Count > 0).Select(s => $"{LegacyClosingStates.Label(s.State)}: {Count(s.Count)}"))
        + (x.OpenWork.Length == 0 ? "" : Environment.NewLine + "Nieprzeniesione pozycje — " + OpenWorkText(x) + ".");
    private static string OpenWorkText(LegacyClosingView x) => string.Join(", ", x.OpenWork.Select(o => $"{o.Step}: {Count(o.Count)}"));

    private LegacyClosingRow? ClosingCurrent => tab == ClosingTab ? current?.Item as LegacyClosingRow : null;
    // Tak jak zatwierdzanie propozycji: wiersze widoczne w tabeli, więc autofiltr pozwala zamknąć np. jeden rok.
    private LegacyClosingMonth[] ProposedMonths => tab != ClosingTab ? [] : [.. rows.Select(x => x.Item).OfType<LegacyClosingRow>().Where(x => x.State == LegacyClosingStates.Proposed).Select(x => new LegacyClosingMonth(x.Area, x.Period))];
    public bool AsksClosingNotes => canImport && ClosingCurrent is { State: LegacyClosingStates.Differs };
    public string? ClosingNotes { get => closingNotes; set { if (value == closingNotes) return; closingNotes = value; ChangedAll(); } }
    public bool CanCloseMonth => canImport && ClosingCurrent is { CanClose: true } && (!AsksClosingNotes || !string.IsNullOrWhiteSpace(closingNotes));
    public bool CanCloseMonths => canImport && ProposedMonths.Length > 0;
    public bool CanComplete => canImport && closing is { IsCompleted: false } && Confirm is not null;
    public bool CanResume => mayImport && closing is { IsCompleted: true };

    public Task CloseMonth() => CanCloseMonth && ClosingCurrent is { } x ? CloseMonths([new(x.Area, x.Period)], AsksClosingNotes ? closingNotes : null) : Task.CompletedTask;

    public async Task CloseMonths()
    {
        if (ProposedMonths is not { Length: > 0 } months || Confirm is not { } ask) return;
        if (await ask($"Zamknąć zgodne miesiące widoczne w tabeli ({Count(months.Length)})? Zapis w nich zostanie wstrzymany. Okres można otworzyć w Ustawieniach firmy → Podatki.")) await CloseMonths(months, null);
    }

    private Task CloseMonths(LegacyClosingMonth[] months, string? notes) => Batch is not { } batch || closing is null ? Task.CompletedTask : run(async () =>
    {
        closing = await api.CloseLegacyMonths(companyId, batch.Id, new(closing!.PlanToken, months, notes));
        closingNotes = null;
        Arrange(MarkedItems);
        report(months.Length == 1 ? $"Zamknięto {ClosedPeriodAreas.Month(months[0].Period)}." : $"Zamknięto miesiące: {Count(months.Length)}.");
    });

    public async Task Complete()
    {
        if (!CanComplete || closing is not { } x || Confirm is not { } ask) return;
        if (await ask("Zakończyć import ze starego programu? Przeniesione dane i kopia plików zostają, a kroki importu będą wstrzymane. Import można wznowić."
            + (x.OpenWork.Length == 0 ? "" : $" Nie wszystko przeniesiono — {OpenWorkText(x)}."))) await SetCompleted(true, "Import zakończony.");
    }

    public Task Resume() => CanResume ? SetCompleted(false, "Import wznowiony.") : Task.CompletedTask;

    // ADR-080 §10.11: wycofanie importu — najpierw podgląd z serwera, potem jedno pytanie z tym, co zniknie i co zostaje.
    public bool CanRollback => mayImport && Batch is not null && Confirm is not null;

    public async Task Rollback()
    {
        if (!CanRollback || Batch is not { } batch || Confirm is not { } ask) return;
        LegacyRollbackView? view = null;
        await run(async () => view = await api.LegacyRollback(companyId));
        if (view is null) return;
        if (view.IsEmpty) { report("Nie ma nic do wycofania: w Vatowcu nie ma dokumentów, wpisów ani środków założonych przez import i niezmienionych od tamtej pory."); return; }
        if (!await ask(RollbackQuestion(view))) return;
        await run(async () =>
        {
            var done = await api.RollbackLegacyImport(companyId, new(view.PlanToken, view.ClosedPeriods.Length > 0));
            Forget();
            closing = null;
            batches = await api.LegacyBatches(companyId);
            SetChoices(batch.Id);
            Arrange([]);
            report("Import wycofany — usunięto: " + RemovedText(done) + ". Dane można przenieść jeszcze raz.");
        });
    }

    private static string RemovedText(LegacyRollbackView x) => string.Join(", ", new (string Label, int Count)[]
    {
        ("dokumenty", x.Documents), ("wiersze ewidencji VAT", x.VatEntries), ("wpisy w księdze", x.LedgerEntries), ("wpisy w ewidencji przychodów", x.RevenueEntries),
        ("remanenty", x.Inventories), ("środki trwałe", x.Assets)
    }.Where(c => c.Count > 0).Select(c => $"{c.Label}: {Count(c.Count)}"));

    private static string RollbackQuestion(LegacyRollbackView x)
    {
        const int Shown = 8;
        var text = new System.Text.StringBuilder("Wycofać import ze starego programu? Z Vatowca zostaną usunięte zapisy założone przez import — " + RemovedText(x) + ".");
        if (x.Contractors > 0) text.Append($" Kontrahenci założeni przez import ({Count(x.Contractors)}) zostają w kartotece.");
        if (x.Kept.Length > 0)
        {
            text.Append($" Zostaje to, co zmieniono albo wskazano w Vatowcu ({Count(x.Kept.Length)}{(x.Kept.Length >= LegacyRollbackView.MaxKept ? " i więcej" : "")}): ");
            text.Append(string.Join("; ", x.Kept.Take(Shown).Select(k => $"{k.Label} — {k.Reason}")));
            text.Append(x.Kept.Length > Shown ? "; …" : "").Append('.');
        }
        if (x.ClosedPeriods.Length > 0)
            text.Append(" Zamknięte miesiące z usuwanymi zapisami zostaną otwarte: ")
                .Append(string.Join(", ", x.ClosedPeriods.GroupBy(m => m.Area).Select(g => $"{(g.Key == ClosedPeriodAreas.Vat ? "VAT" : "podatek dochodowy")} {string.Join(", ", g.Select(m => ClosedPeriodAreas.Month(m.Period)))}"))).Append('.');
        if (x.DeclaredPeriods.Length > 0)
            text.Append(" Deklaracje JPK_V7 zapisane za ").Append(string.Join(", ", x.DeclaredPeriods.Select(ClosedPeriodAreas.Month))).Append(" zostają bez zmian.");
        return text.Append(" Odpowiedniki słowników, decyzje i kopia plików starego programu zostają, więc import można powtórzyć.").ToString();
    }

    private Task SetCompleted(bool completed, string done) => Batch is not { } batch || closing is null ? Task.CompletedTask : run(async () =>
    {
        closing = await api.CompleteLegacyImport(companyId, batch.Id, new(closing!.PlanToken, completed));
        batches = await api.LegacyBatches(companyId);
        SetChoices(batch.Id);
        Arrange(MarkedItems);
        report(done);
    });
}
