using System.Globalization;
using Vatowiec.Desktop.Services;
using Vatowiec.SharedContracts;

namespace Vatowiec.Desktop.ViewModels;

// ADR-057 krok 4: stan komórki tabeli. Saving — zapis w toku, Error — wartość odrzucona (zostaje
// w komórce z komunikatem), Warning — zapisano mimo ostrzeżenia (trójkącik i dymek).
public sealed record TableCellState(string Kind, string? Text, string? Message);

// Okno porównania przy konflikcie pola: Pole / Przed zmianą / Moja / Serwer, kto i kiedy.
public sealed record ContractorFieldConflictView(int ContractorId, string Column, string Field, string Before, string Mine,
    string Server, string ChangedBy, string? MineValue, ContractorResponse Current);

public sealed partial class MainViewModel
{
    private IReadOnlyDictionary<string, TableCellState> contractorCellStates = new Dictionary<string, TableCellState>();
    private string[] contractorEditableColumns = [];

    public IReadOnlyDictionary<string, TableCellState> ContractorCellStates => contractorCellStates;

    // Kolumny edytowalne w komórce: tylko z prawem edycji kartoteki, PESEL — z osobnym prawem.
    public string[] ContractorEditableColumns
    {
        get
        {
            var next = CanEditContractors ? ContractorFields.Editable.Where(c => c != "Pesel" || CanManagePesel).ToArray() : [];
            if (!next.SequenceEqual(contractorEditableColumns, StringComparer.Ordinal)) contractorEditableColumns = next;
            return contractorEditableColumns;
        }
    }

    // ADR-062: numer tożsamości kontrahenta z dokumentami — komórka zablokowana z wyjaśnieniem, co zrobić.
    public Func<object, string, string?> ContractorCellLock { get; } = static (row, column) =>
        row is ContractorResponse { HasDocuments: true } c && ContractorIdentity.IsIdentityField(column, c.CountryCode)
            ? ContractorIdentity.LockedMessage([column]) : null;

    // ADR-062: stałe ostrzeżenie zapisanego numeru (np. błędna suma kontrolna NIP) — z odpowiedzi API.
    public Func<object, string, string?> ContractorCellWarning { get; } = static (row, column) =>
        row is ContractorResponse { IdentifierWarnings: { } warnings } && warnings.TryGetValue(column, out var text)
            ? text : null;

    // Próba edycji zablokowanej komórki — komunikat w pasku stanu.
    public void ReportLockedCell(string text) { message = text; Changed(nameof(Message)); }

    public ContractorFieldConflictView? ContractorFieldConflict { get; private set; }
    public bool HasContractorFieldConflict => ContractorFieldConflict != null;

    public static string CellKey(object row, string column) => row switch
    {
        ContractorResponse c => $"{c.Id}|{column}",
        VatEntryTableRowView v => $"VAT:{v.Item.Id}|{column}",
        DeclarationRow r => $"Declaration:{r.Item.Id}|{column}",
        DetailTableRow d => $"{d.Detail.Kind}:{d.Detail.Id}|{column}",
        _ => ""
    };

    public async Task WriteContractorCell(ContractorResponse row, string column, string? text)
    {
        if (api == null || profile == null || !ContractorEditableColumns.Contains(column, StringComparer.Ordinal)) return;
        var client = api; var companyId = profile.CompanyId;
        var value = string.IsNullOrWhiteSpace(text) ? null : text.Trim();
        var seen = ContractorFields.Value(row, column);
        var key = CellKey(row, column);
        if (value == seen)
        {
            // Powrót do zapisanej wartości kasuje błąd komórki — nic do zapisu.
            if (contractorCellStates.ContainsKey(key)) SetCellState(key, null);
            return;
        }
        SetCellState(key, new("Saving", value, "Zapisywanie…"));
        try
        {
            var result = await client.WriteContractorField(companyId, row.Id, new(column, value, seen, row.RowVersion));
            if (profile?.CompanyId != companyId) return;
            ReplaceContractor(result.Contractor);
            SetCellState(key, result.Warning == null ? null : new("Warning", null, result.Warning));
        }
        catch (Exception failure) when (IsExpected(failure) && profile?.CompanyId == companyId)
        {
            if (failure is ApiException { StatusCode: 401 }) { ResetSession(); return; }
            var error = failure as ApiException;
            SetCellState(key, new("Error", value, error?.Message ?? "Nie połączono z API. Wartość nie została zapisana."));
            if (error?.FieldConflict is { } conflict)
            {
                var label = ContractorColumns.FirstOrDefault(c => c.Id == column)?.Label ?? column;
                var by = conflict.ChangedBy == null ? "" : conflict.ChangedBy +
                    (conflict.ChangedAtUtc is { } at ? ", " + at.ToLocalTime().ToString("dd.MM.yyyy HH:mm", CultureInfo.GetCultureInfo("pl-PL")) : "");
                ContractorFieldConflict = new(row.Id, column, label, Display(column, seen), Display(column, value),
                    Display(column, conflict.Server), by, value, conflict.Current);
            }
            ChangedAll();
        }
    }

    // „Zapisz moją”: świadoma decyzja — wartość z serwera staje się „widzianą”, zapis z bieżącą wersją.
    public Task KeepMineFieldValue()
    {
        if (ContractorFieldConflict is not { } conflict) return Task.CompletedTask;
        ContractorFieldConflict = null;
        var current = ReplaceContractor(conflict.Current) ?? conflict.Current;
        ChangedAll();
        return WriteContractorCell(current, conflict.Column, conflict.MineValue);
    }

    // „Zostaw z serwera”: komórka pokazuje wartość serwera, moja zmiana przepada.
    public void KeepServerFieldValue()
    {
        if (ContractorFieldConflict is not { } conflict) return;
        ContractorFieldConflict = null;
        ReplaceContractor(conflict.Current);
        SetCellState($"{conflict.ContractorId}|{conflict.Column}", null);
        ChangedAll();
    }

    private ContractorResponse? ReplaceContractor(ContractorResponse fresh)
    {
        var index = -1;
        for (var i = 0; i < contractors.Count; i++) if (contractors[i].Id == fresh.Id) { index = i; break; }
        if (index < 0) return null;
        var old = contractors[index];
        // Nazwa nadrzędnego i daty pochodzą z listy; adres rejestrowy — z odpowiedzi (ADR-062: komórki adresu).
        var merged = fresh with
        {
            RegisteredAddress = fresh.RegisteredAddress ?? old.RegisteredAddress,
            ParentName = old.ParentName,
            CreatedAtUtc = fresh.CreatedAtUtc ?? old.CreatedAtUtc,
            UpdatedAtUtc = fresh.UpdatedAtUtc ?? old.UpdatedAtUtc
        };
        var selected = selectedContractor?.Id == fresh.Id;
        contractors[index] = merged;
        if (selected) selectedContractor = merged;
        ChangedAll();
        return merged;
    }

    private void SetCellState(string key, TableCellState? state)
    {
        var next = new Dictionary<string, TableCellState>(contractorCellStates);
        if (state == null) next.Remove(key); else next[key] = state;
        contractorCellStates = next;
        Changed(nameof(ContractorCellStates));
    }

    private void ResetCellEditing()
    {
        contractorCellStates = new Dictionary<string, TableCellState>();
        ContractorFieldConflict = null;
    }

    private static string Display(string column, string? value) => value switch
    {
        null => "(puste)",
        "true" when column == "IsActive" => "Aktywny",
        "false" when column == "IsActive" => "Nieaktywny",
        _ => value
    };
}
