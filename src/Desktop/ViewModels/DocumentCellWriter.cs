using System.Globalization;
using Vatowiec.Desktop.Services;
using Vatowiec.SharedContracts;

namespace Vatowiec.Desktop.ViewModels;

// ADR-079: edycja komórek tabeli dokumentów. API dokumentów ma tylko zapis całego dokumentu z wersją (PUT), więc zapis
// pola przebiega tak: odczyt aktualnego dokumentu z serwera → porównanie pola z wartością widzianą na liście (inna —
// konflikt, nic nie nadpisujemy) → zmiana tylko tego pola w odczytanym dokumencie → PUT z jego wersją. Gdy w międzyczasie
// ktoś zapisał dokument (409), zapis powtarza się raz na świeżej wersji, jeśli to pole nadal ma widzianą wartość.
// Serwer nie zmienia wersji ani historii, gdy dokument się nie zmienił.
//
// Granice (macierz edytowalności, raport etapu 4.1–4.2): opis, uwagi i „Wymaga uwagi” — zawsze (bez skutków podatkowych); miejsce
// wystawienia — bez numeru KSeF (ADR-079 §9); numer, daty
// i kontrahent — tylko dokumenty bez numeru KSeF (treść faktury z KSeF jest ostateczna, błąd wystawcy poprawia korekta)
// i bez wierszy ewidencji VAT (wiersz ewidencji ma własne dane — zmiana przez formularz i zakładkę „Rejestr VAT”).
// Rodzaj, waluta, kwota ogółem, numer ewidencyjny i numer KSeF — tylko w formularzu (do decyzji właściciela).
public sealed class DocumentCellWriter(IVatowiecApiClient api, Guid companyId, bool canEdit, bool canSearchContractors, Action<string> report)
{
    public const string Counterparty = "CounterpartyName";
    private static readonly string[] TaxColumns = ["Number", "IssueDate", "SaleDate", "ReceivedDate", Counterparty];
    // Treść faktury bez skutku w ewidencji VAT — blokuje ją tylko numer KSeF (ADR-079 §9: miejsce wystawienia).
    private static readonly string[] KsefColumns = [.. TaxColumns, "IssuePlace"];
    public const string KsefLockMessage = "Faktura ma numer KSeF — jej treść jest w KSeF i tu zmienić można tylko krótki opis i uwagi. Błąd wystawcy poprawia korekta.";
    public const string RegisterMessage = "Dokument jest w ewidencji VAT — numer, daty i kontrahenta zmień w formularzu dokumentu (zakładka „Rejestr VAT” pokaże skutki dla ewidencji).";

    private readonly CellWriteQueue queue = new();
    private IReadOnlyDictionary<string, TableCellState> states = new Dictionary<string, TableCellState>();
    private readonly CancellationTokenSource lifetime = new();

    public event Action? StatesChanged;
    public event Action<DocumentListItem, DocumentListItem>? RowReplaced;

    public string[] EditableColumns { get; } = canEdit
        ? canSearchContractors ? ["Number", "IssueDate", "SaleDate", "ReceivedDate", Counterparty, "Description", "IssuePlace", "Notes", "Attention"]
            : ["Number", "IssueDate", "SaleDate", "ReceivedDate", "Description", "IssuePlace", "Notes", "Attention"]
        : [];
    public IReadOnlyDictionary<string, TableCellState> States => states;

    public Func<object, string, string?> CellLock { get; } = static (row, column) =>
        row is DocumentListItem { KsefNumber.Length: > 0 } && KsefColumns.Contains(column, StringComparer.Ordinal) ? KsefLockMessage : null;

    // ADR-055 §10: znak ⚠ przy numerze dokumentu, który wymaga uwagi (widoczny także przy ukrytej kolumnie „Wymaga uwagi”).
    public Func<object, string, string?> CellWarning { get; } = static (row, column) =>
        column == "Number" && row is DocumentListItem { Attention.Length: > 0 } d ? "Wymaga uwagi: " + d.Attention : null;

    public Func<object, TableColumn, CellEditorSpec?> CellEditor => editor ??= (_, column) => column.Id == Counterparty
        ? new CellEditorSpec(CellEditorKinds.Lookup, Search: SearchContractors) : null;
    private Func<object, TableColumn, CellEditorSpec?>? editor;

    public static string Key(DocumentListItem row, string column) => $"Doc:{row.Id}|{column}";

    // Odświeżenie listy: wartości odrzucone zostają w komórkach (klucz to dokument i kolumna), stany przejściowe znikają.
    public void KeepFailed()
    {
        var kept = states.Where(s => TableCells.Failed(s.Value)).ToDictionary(s => s.Key, s => s.Value);
        if (kept.Count != states.Count) { states = kept; StatesChanged?.Invoke(); }
    }

    public void Stop() { lifetime.Cancel(); queue.Reset(); }

    private async Task<IReadOnlyList<CellChoice>> SearchContractors(string text, CancellationToken token)
    {
        if (!canSearchContractors || text.Trim().Length < 2) return [];
        using var linked = CancellationTokenSource.CreateLinkedTokenSource(token, lifetime.Token);
        var found = await api.SearchContractors(companyId, new ContractorSearchRequest(text.Trim(), Limit: 20, IncludeOutside: true), linked.Token);
        return found.Select(c => new CellChoice(c.Id.ToString(CultureInfo.InvariantCulture),
            c.Name + (c.TaxId is { Length: > 0 } nip ? " · " + nip : "") + (c.Code is { Length: > 0 } code ? " · " + code : ""))).ToArray();
    }

    // Wartość pola na liście (to, co widział użytkownik) w postaci kanonicznej.
    private static string? Seen(DocumentListItem row, string column) => column switch
    {
        Counterparty => row.CounterpartyId?.ToString(CultureInfo.InvariantCulture),
        _ => TableFilters.Canonical(TableCells.Cell(row, column))
    };

    private static string? Server(DocumentResponse document, DocumentListItem row, string column)
    {
        var h = document.Data.Header;
        return column switch
        {
            "Number" => h.Number,
            "IssueDate" => Date(h.IssueDate),
            "SaleDate" => Date(h.SaleDate),
            "ReceivedDate" => Date(h.ReceivedDate),
            "Description" => h.Description,
            "IssuePlace" => h.IssuePlace,
            "Notes" => h.Notes,
            "Attention" => h.Attention,
            Counterparty => (document.Data.Parties ?? []).Any(p => p.ContractorId == row.CounterpartyId) ? row.CounterpartyId?.ToString(CultureInfo.InvariantCulture) : null,
            _ => throw new ArgumentOutOfRangeException(nameof(column))
        };
    }

    private static string? Date(DateOnly? value) => value?.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture);
    private static DateOnly? ParseDate(string? value) => value == null ? null : DateOnly.ParseExact(value, "yyyy-MM-dd", CultureInfo.InvariantCulture);

    public Task Write(DocumentListItem row, string column, string? text, CellChoice? choice, Func<DocumentListItem?> current)
    {
        if (!EditableColumns.Contains(column, StringComparer.Ordinal)) return Task.CompletedTask;
        var key = Key(row, column);
        if (CellLock(row, column) is { } locked) { Set(key, new("Error", text, locked)); return Task.CompletedTask; }
        var value = string.IsNullOrWhiteSpace(text) ? null : text.Trim();
        if (column is "IssueDate" or "SaleDate" or "ReceivedDate")
        {
            var (normalized, error) = CellValues.Normalize(CellEditorKinds.Date, value);
            if (error != null) { Set(key, new("Validation", value, error)); return Task.CompletedTask; }
            value = normalized;
        }
        if (column == Counterparty && value != null && choice == null) { Set(key, new("Validation", value, "Wybierz kontrahenta z listy podpowiedzi.")); return Task.CompletedTask; }
        if (column == Counterparty && value == null) { Set(key, new("Validation", null, "Dokument musi zachować kontrahenta — wybierz innego z listy podpowiedzi albo zmień strony w formularzu.")); return Task.CompletedTask; }
        var seen = Seen(row, column);
        if (value == seen) { if (states.ContainsKey(key)) Set(key, null); return Task.CompletedTask; }
        var shown = column == Counterparty ? choice?.Label : value;
        var saving = new TableCellState("Saving", shown, "Zapisywanie…");
        Set(key, saving);
        return queue.Enqueue($"{companyId}|{row.Id}", async () =>
        {
            try
            {
                for (var attempt = 0; ; attempt++)
                {
                    var fresh = await api.Document(companyId, row.Id);
                    var server = Server(fresh, row, column);
                    if (server != seen)
                    {
                        if (server == value) { Done(key, saving, fresh, row, column, value, choice, current); return; }
                        Set(key, new("Conflict", shown, $"Inna osoba zmieniła to pole (teraz: {Display(column, server, fresh)}). Odśwież listę i wpisz wartość ponownie, jeśli nadal jest potrzebna."));
                        return;
                    }
                    if (KsefColumns.Contains(column, StringComparer.Ordinal) && fresh.Data.Header.KsefNumber is { Length: > 0 }) { Set(key, new("Error", shown, KsefLockMessage)); return; }
                    if (TaxColumns.Contains(column, StringComparer.Ordinal))
                    {
                        if ((await api.VatEntryState(companyId, row.Id)).Entries.Length > 0) { Set(key, new("Error", shown, RegisterMessage)); return; }
                    }
                    if (Change(fresh.Data, row, column, value) is not { } data)
                    {
                        Set(key, new("Error", shown, "Kontrahent występuje na dokumencie w kilku rolach albo nie ma go na dokumencie — zmień strony w formularzu dokumentu."));
                        return;
                    }
                    try
                    {
                        var saved = await api.SaveDocument(companyId, row.Id, new DocumentWriteRequest(data, fresh.RowVersion));
                        Done(key, saving, saved, row, column, value, choice, current);
                        return;
                    }
                    catch (ApiException conflict) when (conflict.StatusCode == 409 && attempt == 0) { /* ktoś zapisał dokument — jeszcze raz na świeżej wersji */ }
                }
            }
            catch (ApiException failure)
            {
                Set(key, new(failure.StatusCode == 409 ? "Conflict" : "Error", shown, failure.Message));
            }
            catch (Exception failure) when (CellWriteQueue.IsUnknownOutcome(failure))
            {
                Set(key, new("Unknown", shown, CellWriteQueue.UnknownMessage));
            }
            catch (NotSupportedException)
            {
                Set(key, new("Error", shown, "Ta wersja serwera nie pozwala zmienić dokumentu w tabeli — użyj formularza dokumentu."));
            }
        });
    }

    // Zmiana jednego pola w dokumencie odczytanym z serwera; reszta dokumentu dokładnie taka, jak na serwerze.
    private static DocumentData? Change(DocumentData data, DocumentListItem row, string column, string? value)
    {
        var h = data.Header;
        switch (column)
        {
            case "Number": return data with { Header = h with { Number = value } };
            case "IssueDate": return data with { Header = h with { IssueDate = ParseDate(value) } };
            case "SaleDate": return data with { Header = h with { SaleDate = ParseDate(value) } };
            case "ReceivedDate": return data with { Header = h with { ReceivedDate = ParseDate(value) } };
            case "Description": return data with { Header = h with { Description = value } };
            case "IssuePlace": return data with { Header = h with { IssuePlace = value } };
            case "Notes": return data with { Header = h with { Notes = value } };
            case "Attention": return data with { Header = h with { Attention = value } };
            case Counterparty:
                var parties = data.Parties ?? [];
                var matching = parties.Where(p => p.ContractorId == row.CounterpartyId).ToArray();
                if (matching.Length != 1 || value == null) return null;
                var contractor = int.Parse(value, CultureInfo.InvariantCulture);
                return data with { Parties = parties.Select(p => ReferenceEquals(p, matching[0]) ? p with { ContractorId = contractor } : p).ToArray() };
            default: return null;
        }
    }

    private void Done(string key, TableCellState saving, DocumentResponse saved, DocumentListItem row, string column, string? value, CellChoice? choice,
        Func<DocumentListItem?> current)
    {
        var latest = current() ?? row;
        var h = saved.Data.Header;
        var updated = latest with
        {
            Number = h.Number,
            IssueDate = h.IssueDate,
            SaleDate = h.SaleDate,
            ReceivedDate = h.ReceivedDate,
            Description = h.Description,
            IssuePlace = h.IssuePlace,
            Notes = h.Notes,
            Attention = h.Attention,
            UpdatedAtUtc = saved.UpdatedAtUtc,
            RowVersion = saved.RowVersion
        };
        if (column == Counterparty && value != null)
        {
            var id = int.Parse(value, CultureInfo.InvariantCulture);
            updated = updated with { CounterpartyId = id, CounterpartyName = saved.PartyViews.FirstOrDefault(p => p.ContractorId == id)?.Name ?? choice?.Label };
        }
        RowReplaced?.Invoke(latest, updated);
        if (!ReferenceEquals(states.GetValueOrDefault(key), saving)) return;
        var done = new TableCellState("Saved", null, "Zapisano");
        Set(key, done);
        _ = Hide();
        async Task Hide()
        {
            await Task.Delay(CellWriteQueue.SavedVisibleFor);
            if (ReferenceEquals(states.GetValueOrDefault(key), done)) Set(key, null);
        }
    }

    private static string Display(string column, string? value, DocumentResponse document) => value == null ? "(puste)" : column switch
    {
        "IssueDate" or "SaleDate" or "ReceivedDate" => CellValues.EditText(CellEditorKinds.Date, value),
        Counterparty => document.PartyViews.FirstOrDefault(p => p.ContractorId.ToString(CultureInfo.InvariantCulture) == value)?.Name ?? value,
        _ => value
    };

    private void Set(string key, TableCellState? state)
    {
        var next = new Dictionary<string, TableCellState>(states);
        if (state == null) next.Remove(key); else next[key] = state;
        states = next;
        StatesChanged?.Invoke();
        if (state is { Kind: "Error" or "Conflict" or "Unknown" } && state.Message is { } message) report(message);
    }
}
