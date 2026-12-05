using Vatowiec.Desktop.Services;
using Vatowiec.SharedContracts;

namespace Vatowiec.Desktop.ViewModels;

// ADR-057: wspólne tabele — powiększenie i widoczność kolumn z menu nagłówka.
public sealed partial class MainViewModel
{
    private int tableZoom = TableZoomLevels.Default;

    // Zapamiętane w lokalnych preferencjach (osobno dla adresu API i loginu), bez danych firmy.
    public double TableZoom
    {
        get => tableZoom;
        set
        {
            var zoom = TableZoomLevels.Normalize(value);
            if (zoom == tableZoom) return;
            tableZoom = zoom; Changed();
            if (signedInLoginTarget is { } target && session != null)
                try { SaveLoginProfile(ProfileFor(target) with { TableZoom = zoom }); }
                catch (LocalLoginStorageException) { /* Powiększenie działa do końca sesji okna. */ }
        }
    }

    private void ApplyTableZoomPreference(LoginTarget target)
    {
        tableZoom = loginPreferences.Find(target)?.TableZoom is { } zoom && TableZoomLevels.Valid(zoom) ? zoom : TableZoomLevels.Default;
        Changed(nameof(TableZoom));
    }

    public Task ChangeColumnVisibility(string tableId, string columnId, bool visible)
    {
        if (!IsWorkspace || busy || api == null || profile == null) return Task.CompletedTask;
        var view = View(tableId);
        if (view.Columns.FirstOrDefault(c => c.Id == columnId) is not { } column || (!visible && !column.CanHide)) return Task.CompletedTask;
        var shown = view.VisibleColumns.ToHashSet(StringComparer.Ordinal);
        if (!(visible ? shown.Add(columnId) : shown.Remove(columnId)) || shown.Count == 0) return Task.CompletedTask;
        var order = view.ColumnOrder ?? view.Columns.OrderBy(c => c.Order).Select(c => c.Id).ToArray();
        tableViews[tableId] = view with { VisibleColumns = order.Where(shown.Contains).ToArray() };
        layoutRevisions[tableId] = layoutRevisions.GetValueOrDefault(tableId) + 1;
        NotifyTableLayout(tableId);
        // Filtr ukrytej kolumny czeka — po zmianie jej widoczności wyniki liczymy od nowa.
        var filtered = tableFilters.GetValueOrDefault(tableId)?.Any(f => f.Column == columnId) == true;
        if (filtered) NotifyTableState();
        return QueueTableLayoutSave(tableId, reloadContractors: tableId == "Contractors" && SearchText.Trim().Length > 0, reload: filtered);
    }

    private async Task QueueTableLayoutSave(string tableId, bool reloadContractors = false, bool reload = false)
    {
        pendingTableLayouts[tableId] = (layoutRevisions.GetValueOrDefault(tableId), View(tableId));
        if (message is "Zapisano widok tabeli." or "Zresetowano wybrany zakres widoku.") { message = ""; Changed(nameof(Message)); }
        Changed(nameof(HasUnsavedChanges));
        await SavePendingTableLayouts();
        // Wyszukiwanie obejmuje widoczne kolumny — po zmianie zestawu wyniki liczymy od nowa.
        if (reload) await ReloadTable(tableId);
        else if (reloadContractors && CanBrowse) await LoadPage(0);
    }
}

// ADR-057 krok 5: data podziału list DOKUMENTY i Faktury z KSeF — zapamiętana dla API/loginu.
public sealed partial class MainViewModel
{
    private string? DateKindPreference(string tableId) => signedInLoginTarget is { } target && loginPreferences.Find(target) is { } saved
        ? tableId == "Documents" ? saved.DocumentDateKind : saved.KsefDateKind : null;

    private void SaveDateKind(string tableId, string kind)
    {
        if (signedInLoginTarget is not { } target || session == null || !TablePeriods.DateKinds.Contains(kind, StringComparer.Ordinal)) return;
        var current = ProfileFor(target);
        try { SaveLoginProfile(tableId == "Documents" ? current with { DocumentDateKind = kind } : current with { KsefDateKind = kind }); }
        catch (LocalLoginStorageException) { /* Wybór działa do końca sesji okna. */ }
    }
}
