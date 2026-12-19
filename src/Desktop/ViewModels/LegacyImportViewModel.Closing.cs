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
        Arrange(current?.Item);
        report(months.Length == 1 ? $"Zamknięto {ClosedPeriodAreas.Month(months[0].Period)}." : $"Zamknięto miesiące: {Count(months.Length)}.");
    });

    public async Task Complete()
    {
        if (!CanComplete || closing is not { } x || Confirm is not { } ask) return;
        if (await ask("Zakończyć import ze starego programu? Przeniesione dane i kopia plików zostają, a kroki importu będą wstrzymane. Import można wznowić."
            + (x.OpenWork.Length == 0 ? "" : $" Nie wszystko przeniesiono — {OpenWorkText(x)}."))) await SetCompleted(true, "Import zakończony.");
    }

    public Task Resume() => CanResume ? SetCompleted(false, "Import wznowiony.") : Task.CompletedTask;

    private Task SetCompleted(bool completed, string done) => Batch is not { } batch || closing is null ? Task.CompletedTask : run(async () =>
    {
        closing = await api.CompleteLegacyImport(companyId, batch.Id, new(closing!.PlanToken, completed));
        batches = await api.LegacyBatches(companyId);
        SetChoices(batch.Id);
        Arrange(current?.Item);
        report(done);
    });
}
