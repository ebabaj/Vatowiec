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
        return QueueTableLayoutSave(tableId, reloadContractors: tableId == "Contractors" && SearchText.Trim().Length > 0);
    }

    private async Task QueueTableLayoutSave(string tableId, bool reloadContractors = false)
    {
        pendingTableLayouts[tableId] = (layoutRevisions.GetValueOrDefault(tableId), View(tableId));
        if (message is "Zapisano widok tabeli." or "Zresetowano wybrany zakres widoku.") { message = ""; Changed(nameof(Message)); }
        Changed(nameof(HasUnsavedChanges));
        await SavePendingTableLayouts();
        // Wyszukiwanie obejmuje widoczne kolumny — po zmianie zestawu wyniki liczymy od nowa.
        if (reloadContractors && CanBrowse) await LoadPage(0);
    }
}
