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
            var next = CanEditContractors ? ContractorFields.Editable.Where(c => c != "Pesel" || CanManagePesel)
                .Concat(ContractorTable.Columns.Select(c => c.Id).Where(OwnColumns.Is)).ToArray() : [];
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
    public void ReportLockedCell(string text) { message = text; MarkMessage(MessageTone.Warning); Changed(nameof(Message)); }

    // ADR-079 §16: samej wartości komunikat nie powtarza — trafia on do zgłoszenia błędu.
    public void ReportCopiedCell(string column, bool copied, bool empty)
    {
        message = !copied ? $"Nie skopiowano wartości z kolumny „{column}” — schowek Windows jest niedostępny, zwykle używa go inny program. Może w nim być wartość skopiowana wcześniej. Spróbuj ponownie."
            : empty ? $"Komórka w kolumnie „{column}” jest pusta — schowek wyczyszczono." : $"Skopiowano wartość z kolumny „{column}”.";
        MarkMessage(copied ? MessageTone.Info : MessageTone.Error);
        Changed(nameof(Message));
    }

    public ContractorFieldConflictView? ContractorFieldConflict { get; private set; }
    public bool HasContractorFieldConflict => ContractorFieldConflict != null;

    public static string CellKey(object row, string column) => row switch
    {
        ContractorResponse c => $"{c.Id}|{column}",
        DocumentListItem d => DocumentCellWriter.Key(d, column),
        DocumentDetailRow r => r.Key(column),
        DictionaryTableRow e => e.Key(column),
        VatEntryTableRowView v => $"VAT:{v.Item.Id}|{column}",
        DeclarationRow r => $"Declaration:{r.Item.Id}|{column}",
        EuSummaryDocumentRow e => $"EuSummary:{e.Key}|{column}",
        TaxReturnTableRow t => $"TaxReturn:{t.Item.Key}|{column}",
        SocialContributionRow s => $"SocialContribution:{s.Item.Id}|{column}",
        IncomeTaxTableRow t => $"IncomeTax:{t.Key}|{column}",
        AssetRow { Item: AssetListItem a } => $"Asset:{a.Id}|{column}",
        TaxRuleRow t => $"TaxRule:{t.Key}|{column}",
        JpkDefinitionRow t => $"JpkDefinition:{t.Key}|{column}",
        KpirEntryRow k => $"Kpir:{k.Item.Id}|{column}",
        RevenueEntryRow r => $"Revenue:{r.Item.Id}|{column}",
        DetailTableRow d => $"{d.Detail.Kind}:{d.Detail.Id}|{column}",
        // Pozycja szkicu dokumentu (ADR-079 §13) — nowa pozycja nie ma jeszcze Id, kluczem jest obiekt wiersza.
        LineRow l => $"Line:{System.Runtime.CompilerServices.RuntimeHelpers.GetHashCode(l)}|{column}",
        _ => ""
    };

    // ADR-079: zapis komórki kontrahenta przez wspólną kolejkę rekordu — kolejna zmiana tego samego kontrahenta
    // wychodzi dopiero po odpowiedzi na poprzednią, z jego aktualną wersją.
    private readonly CellWriteQueue contractorWrites = new();
    private readonly Dictionary<string, string?> contractorOwnWrites = new(StringComparer.Ordinal);

    public Task WriteContractorCell(ContractorResponse row, string column, string? text)
    {
        if (api == null || profile == null || !ContractorEditableColumns.Contains(column, StringComparer.Ordinal)) return Task.CompletedTask;
        var client = api; var companyId = profile.CompanyId;
        if (OwnColumns.Is(column)) return WriteContractorOwnCell(client, companyId, row, column, text);
        var value = string.IsNullOrWhiteSpace(text) ? null : text.Trim();
        var seen = ContractorFields.Value(row, column);
        var key = CellKey(row, column);
        var pending = contractorCellStates.GetValueOrDefault(key) is { Kind: "Saving" };
        if (!pending && value == ContractorFields.Value(contractors.FirstOrDefault(c => c.Id == row.Id) ?? row, column))
        {
            // Wartość jak zapisana — nic do zapisu; powrót do niej kasuje błąd komórki (ostrzeżenie zapisanej wartości zostaje).
            if (TableCells.Failed(contractorCellStates.GetValueOrDefault(key))) SetCellState(key, null);
            return Task.CompletedTask;
        }
        var saving = new TableCellState("Saving", value, "Zapisywanie…");
        SetCellState(key, saving);
        return contractorWrites.Enqueue($"{companyId}|{row.Id}", async () =>
        {
            if (profile?.CompanyId != companyId) return;
            // Wiersz w chwili wysłania: wersja po poprzednich zapisach tego kontrahenta. Gdy poprzedni zapis (nasz)
            // zmienił to samo pole, „widziana” jest wartość z tamtego zapisu, nie sprzed niego.
            var latest = contractors.FirstOrDefault(c => c.Id == row.Id) ?? row;
            var seenNow = contractorOwnWrites.TryGetValue(key, out var own) && ContractorFields.Value(latest, column) == own ? own : seen;
            if (value == ContractorFields.Value(latest, column) && seenNow == value)
            {
                if (ReferenceEquals(contractorCellStates.GetValueOrDefault(key), saving)) SetCellState(key, null);
                return;
            }
            try
            {
                var result = await client.WriteContractorField(companyId, row.Id, new(column, value, seenNow, latest.RowVersion));
                if (profile?.CompanyId != companyId) return;
                contractorOwnWrites[key] = value;
                ReplaceContractor(result.Contractor);
                if (!ReferenceEquals(contractorCellStates.GetValueOrDefault(key), saving)) return; // nowsza zmiana tej komórki
                if (result.Warning != null) SetCellState(key, new("Warning", null, result.Warning));
                else ShowSaved(key);
            }
            catch (Exception failure) when (IsExpected(failure) && profile?.CompanyId == companyId)
            {
                if (failure is ApiException { StatusCode: 401 }) { ResetSession(); return; }
                var error = failure as ApiException;
                var kind = error == null && CellWriteQueue.IsUnknownOutcome(failure) ? "Unknown" : error?.FieldConflict != null ? "Conflict" : "Error";
                SetCellState(key, new(kind, value, kind == "Unknown" ? CellWriteQueue.UnknownMessage : error?.Message ?? "Nie połączono z API. Wartość nie została zapisana."));
                if (error?.FieldConflict is { } conflict)
                {
                    var label = ContractorColumns.FirstOrDefault(c => c.Id == column)?.Label ?? column;
                    var by = conflict.ChangedBy == null ? "" : conflict.ChangedBy +
                        (conflict.ChangedAtUtc is { } at ? ", " + at.ToLocalTime().ToString("dd.MM.yyyy HH:mm", CultureInfo.GetCultureInfo("pl-PL")) : "");
                    ContractorFieldConflict = new(row.Id, column, label, Display(column, seenNow), Display(column, value),
                        Display(column, conflict.Server), by, value, conflict.Current);
                }
                ChangedAll();
            }
        });
    }

    // ADR-089: pole własne w komórce — osobny zapis, bez zmiany wersji kontrahenta; kolejka ta sama, żeby zapisy szły po kolei.
    private Task WriteContractorOwnCell(IVatowiecApiClient client, Guid companyId, ContractorResponse row, string column, string? text)
    {
        if (ContractorTable.Columns.FirstOrDefault(c => c.Id == column) is not { } definition) return Task.CompletedTask;
        var key = CellKey(row, column);
        var saving = new TableCellState("Saving", text, "Zapisywanie…");
        SetCellState(key, saving);
        return contractorWrites.Enqueue($"{companyId}|{row.Id}", async () =>
        {
            if (profile?.CompanyId != companyId) return;
            var latest = contractors.FirstOrDefault(c => c.Id == row.Id) ?? row;
            try
            {
                if (OwnFieldTable.Change(OwnColumns.Field(OwnFieldPlaces.Contractor, definition), latest.OwnValues, text) is not { } change)
                {
                    if (ReferenceEquals(contractorCellStates.GetValueOrDefault(key), saving)) SetCellState(key, null);
                    return;
                }
                var saved = await client.SaveOwnFields(companyId, OwnFieldPlaces.Contractor, row.Id, new([change]));
                if (profile?.CompanyId != companyId) return;
                ReplaceContractor((contractors.FirstOrDefault(c => c.Id == row.Id) ?? latest) with { OwnValues = [.. saved.Values.Select(x => x.Value)] });
                if (ReferenceEquals(contractorCellStates.GetValueOrDefault(key), saving)) ShowSaved(key);
            }
            catch (Exception failure) when (failure is ArgumentException || IsExpected(failure) && profile?.CompanyId == companyId)
            {
                if (failure is ApiException { StatusCode: 401 }) { ResetSession(); return; }
                var known = failure is ApiException or ArgumentException;
                var unknown = !known && CellWriteQueue.IsUnknownOutcome(failure);
                SetCellState(key, new(unknown ? "Unknown" : "Error", text, unknown ? CellWriteQueue.UnknownMessage
                    : known ? failure.Message : "Nie połączono z API. Wartość nie została zapisana."));
                ChangedAll();
            }
        });
    }

    // „Zapisano” — krótko, potem komórka wraca do zwykłego wyglądu (o ile w międzyczasie nic się nie zmieniło).
    private void ShowSaved(string key)
    {
        var saved = new TableCellState("Saved", null, "Zapisano");
        SetCellState(key, saved);
        _ = HideSaved();
        async Task HideSaved()
        {
            await Task.Delay(CellWriteQueue.SavedVisibleFor);
            if (ReferenceEquals(contractorCellStates.GetValueOrDefault(key), saved)) SetCellState(key, null);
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
            OwnValues = fresh.OwnValues ?? old.OwnValues,
            CreatedAtUtc = fresh.CreatedAtUtc ?? old.CreatedAtUtc,
            UpdatedAtUtc = fresh.UpdatedAtUtc ?? old.UpdatedAtUtc
        };
        var selected = selectedContractor?.Id == fresh.Id;
        TableRows.Replace(contractors, index, merged);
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
        contractorWrites.Reset();
        contractorOwnWrites.Clear();
        cellLegalForms = [];
        CompanyDataCleared?.Invoke(this, EventArgs.Empty);
    }

    // Tabele trzymają lokalne stany walidacji komórek — przy zmianie firmy okno je czyści.
    public event EventHandler? CompanyDataCleared;

    // ADR-079: odświeżenie listy nie kasuje wartości odrzuconych (błąd, konflikt, wynik nieustalony) — zostają w komórce
    // do decyzji użytkownika; znikają tylko stany przejściowe.
    private void KeepFailedCellStates()
    {
        var kept = contractorCellStates.Where(s => TableCells.Failed(s.Value)).ToDictionary(s => s.Key, s => s.Value);
        if (kept.Count == contractorCellStates.Count) return;
        contractorCellStates = kept;
        Changed(nameof(ContractorCellStates));
    }

    // ADR-079: edytory komórek tabeli kontrahentów. Forma działalności — wyłącznie pozycja słownika firmy (serwer
    // zamienia nazwę na Id); pozostałe kolumny według typu (tekst, Tak/Nie). Słownik wczytywany razem z listą.
    private ContractorDictionaryItemResponse[] cellLegalForms = [];
    private Func<object, TableColumn, CellEditorSpec?>? contractorCellEditor;
    public Func<object, TableColumn, CellEditorSpec?> ContractorCellEditor => contractorCellEditor ??= (row, column) =>
        column.Id != "LegalForm" ? null : new CellEditorSpec(CellEditorKinds.Choice,
            [new CellChoice(null, "(brak)"), .. cellLegalForms
                .Where(f => f.IsActive || f.Name == (row as ContractorResponse)?.LegalFormName)
                .Select(f => new CellChoice(f.Name, f.Name))]);

    private async Task LoadCellDictionaries(IVatowiecApiClient client, Guid companyId)
    {
        if (!CanEditContractors) return;
        try
        {
            var forms = await client.ContractorDictionary(companyId, ContractorDictionaries.LegalForms);
            if (profile?.CompanyId == companyId) cellLegalForms = forms;
        }
        catch (Exception failure) when (IsExpected(failure)) { /* bez słownika lista formy jest pusta; karta wczyta go sama */ }
    }

    private static string Display(string column, string? value) => value switch
    {
        null => "(puste)",
        "true" when column == "IsActive" => "Aktywny",
        "false" when column == "IsActive" => "Nieaktywny",
        _ => value
    };
}
