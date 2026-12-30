using System.Globalization;
using Vatowiec.Desktop.Services;
using Vatowiec.SharedContracts;

namespace Vatowiec.Desktop.ViewModels;

// ADR-092 §4: edycja komórek dokumentu — na liście i w szczegółach pod nią. Zapis pojedynczego pola (PATCH …/documents/{id}/fields)
// zmienia w jednej transakcji dokument, ewidencję VAT i księgę; konflikty, blokady i skutki rozstrzyga serwer. Klient wysyła wartość
// widzianą przez użytkownika (inna na serwerze — konflikt, nic nie nadpisujemy), a na pytania serwera odpowiada użytkownik.
// Zapisy jednego dokumentu idą po kolei; odrzucona wartość zostaje w komórce z wyjaśnieniem.
public sealed class DocumentCellWriter(IVatowiecApiClient api, Guid companyId, bool canEdit, bool canSearchContractors, Action<string> report,
    Func<DocumentChoices?>? choices = null, Func<string, Task<bool>>? confirm = null)
{
    public const string Counterparty = DocumentFields.Counterparty;
    public const string KsefLockMessage = "Faktura ma numer KSeF — jej treść jest w KSeF. Tu zmienisz tylko kategorie, towar z kartoteki, rejestr i miesiąc VAT, kurs, opis i uwagi. Błąd wystawcy poprawia korekta.";
    public const string NoRegisterMessage = "Dokument jest poza ewidencją VAT — najpierw wybierz rejestr VAT.";
    public const string NotAgreed = "Nie zapisano zmiany — wartość w komórce została bez zmian.";
    public const string ManyLinesMessage = "Dokument ma kilka pozycji — kwoty i stawki zmień w pozycjach pod listą.";
    public const string NoRateMessage = "Dokument nie jest w walucie obcej, więc nie ma kursu.";
    public const string OutsideRegister = "poza ewidencją";

    // Zapis w toku: kolejna zmiana tej samej komórki widziała już jego wartość.
    private sealed class Pending(string? value, Func<string?> seen)
    {
        public bool Saved { get; set; }
        public string? Result => Saved ? value : seen();
    }

    private readonly CellWriteQueue queue = new();
    private readonly Dictionary<string, Pending> pending = new(StringComparer.Ordinal);
    // Wersje dokumentów po własnych zapisach — dla zapisu, który czekał w kolejce, gdy zaznaczono już inny dokument.
    private readonly Dictionary<int, string> written = [];
    private IReadOnlyDictionary<string, TableCellState> states = new Dictionary<string, TableCellState>();
    private readonly CancellationTokenSource lifetime = new();
    private readonly SemaphoreSlim asking = new(1, 1);

    public event Action? StatesChanged;
    public event Action<DocumentListItem, DocumentListItem>? RowReplaced;
    // Po zapisie albo konflikcie, jeszcze w kolejce dokumentu — szczegóły odczytują treść i wersję przed następnym zapisem.
    public Func<int, Task>? AfterWrite { get; set; }
    public event Action<DocumentUndoEntry>? Undoable;
    // ADR-092 §11.22: niedokończona sprzedaż albo jej nowa pozycja (true) — serwer uzupełnia puste pola (DocumentsViewModel).
    public Func<DocumentListItem, bool, bool>? UsesDefaults { get; init; }
    // ADR-092 §11.24: pytanie o lukę w numeracji (trzy odpowiedzi), wolny numer do zaproponowania i dokumenty, które dostały nowe numery.
    public Func<string, string[], Task<int?>>? Choose { get; init; }
    public event Action<int, DocumentFreeNumber[]>? NumberOffered;
    public event Action<int[]>? Renumbered;

    // ADR-089 §12: kolumny pól własnych listy dokumentów (widok tabeli z serwera).
    public Func<TableColumn[]>? OwnTable { get; init; }
    private readonly string[] documentColumns = canEdit ? [.. DocumentFields.All.Where(x => canSearchContractors || x != Counterparty)] : [];
    private string[] editable = [];
    public string[] EditableColumns
    {
        get
        {
            string[] next = canEdit && OwnTable?.Invoke() is { Length: > 0 } own ? [.. documentColumns, .. own.Select(x => x.Id)] : documentColumns;
            return next.SequenceEqual(editable) ? editable : editable = next;
        }
    }
    public IReadOnlyDictionary<string, TableCellState> States => states;
    // Rejestry VAT (słownik firmy) — wczytuje ekran dokumentów.
    public DocumentDictionaryRow[] Registers { get; set; } = [];

    public Func<object, string, string?> CellLock { get; } = static (row, column) => row switch
    {
        DocumentDetailRow detail => detail.Lock(column),
        DocumentListItem { KsefNumber.Length: > 0 } when DocumentFields.Content.Contains(column) => KsefLockMessage,
        DocumentListItem { LineCount: > 1 } when DocumentFields.Amounts.Contains(column) || column == DocumentFields.ItemName => ManyLinesMessage,
        DocumentListItem d when DocumentFields.Rates.Contains(column) && !DocumentRatesViewModel.Foreign(d) => NoRateMessage,
        DocumentListItem { VatLock: { } locked } when DocumentFields.Register.Contains(column) => locked,
        DocumentListItem { VatRegisterIds: null } when column == DocumentFields.VatPeriod => NoRegisterMessage,
        _ => null
    };

    // ADR-055 §10: znak ⚠ przy numerze dokumentu, który wymaga uwagi (widoczny także przy ukrytej kolumnie „Wymaga uwagi”).
    // ADR-092 §4.3: ⚠ przy rejestrze VAT, gdy wiersze ewidencji różnią się od dokumentu.
    // §11.26: ⚠ przy miesiącu VAT, gdy jest inny niż miesiąc dokumentu na liście — tylko informacja, bo bywa prawidłowy.
    public Func<object, string, string?> CellWarning => warning ??= (row, column) => row is not DocumentListItem d ? null
        : column == DocumentFields.Number && d.Attention is { Length: > 0 } attention ? "Wymaga uwagi: " + attention
        : column == DocumentFields.VatRegister && d.Gaps.Contains(DocumentGaps.VatDiffers) ? "Ewidencja VAT różni się od dokumentu — sprawdź zakładkę „Rejestr VAT”."
        : column == DocumentFields.VatPeriod ? OtherMonth(d, DateKind?.Invoke() ?? TablePeriods.Issue) : null;
    private Func<object, string, string?>? warning;
    // Rodzaj daty, według której lista dzieli dokumenty na miesiące.
    public Func<string>? DateKind { get; init; }

    private static string? OtherMonth(DocumentListItem row, string dateKind) => row.OtherVatPeriods(dateKind) is not { Length: > 0 } other ? null
        : $"Miesiąc VAT ({string.Join(", ", other.Select(TablePeriods.MonthLabel))}) jest inny niż miesiąc dokumentu ({TablePeriods.MonthLabel(TablePeriods.Of(row.PeriodDate(dateKind)!.Value))}, {TablePeriods.KindLabel(dateKind)}). Sprawdź, czy tak ma być.";

    // ADR-092 §4.1, §4.5: braki dokumentu „do uzupełnienia”; regułę ma wyłącznie serwer.
    public Func<object, string, string?> CellMissing { get; } = static (row, column) => row switch
    {
        DocumentDetailRow detail => detail.Missing(column),
        DocumentListItem d => Missing(d.Gaps, column),
        _ => null
    };
    internal static string? Missing(string[] gaps, string column) => column switch
    {
        DocumentFields.VatCategory when gaps.Contains(DocumentGaps.VatCategory) => "Do uzupełnienia: kategoria VAT.",
        DocumentFields.VatRegister when gaps.Contains(DocumentGaps.VatRegister) => "Do uzupełnienia: dokument jest poza ewidencją VAT. Wybór rejestru od razu go wpisze.",
        DocumentFields.AccountingCategory when gaps.Contains(DocumentGaps.AccountingCategory) => "Do uzupełnienia: kategoria księgowa.",
        _ => null
    };

    private Func<object, TableColumn, CellEditorSpec?>? editor;
    public Func<object, TableColumn, CellEditorSpec?> CellEditor => editor ??= (row, column) => row switch
    {
        DocumentListItem d => ListEditor(d, column.Id),
        DocumentDetailRow { } r => LineEditor(r, column.Id),
        _ => null
    };

    private CellEditorSpec? ListEditor(DocumentListItem row, string column) => (column, choices?.Invoke()?.Lookups) switch
    {
        (Counterparty, _) => new(CellEditorKinds.Lookup, Search: SearchContractors),
        (DocumentFields.VatPeriod, _) => new(CellEditorKinds.Month),
        (DocumentFields.VatRegister, _) => Registry(row),
        (DocumentFields.Kind, { } x) => List(x.Kinds.Select(k => (Text(k.Id), k.Name is { Length: > 0 } n ? $"{k.Symbol} — {n}" : k.Symbol, k.IsActive)), Text(row.DocumentKindId), false),
        (DocumentFields.Currency, { } x) => List(x.Currencies.Select(c => ((string?)c, c, true)), row.CurrencyCode),
        (DocumentFields.PaymentMethod, { } x) => List(x.PaymentMethods.Select(m => ((string?)m.Code, m.Name, m.IsActive)), row.PaymentMethodCode),
        (DocumentFields.VatRate, { } x) => List(Rates(x), row.VatRateIds),
        (DocumentFields.VatCategory, { } x) => List(Items(x.VatCategories), row.VatCategoryIds),
        (DocumentFields.AccountingCategory, { } x) => List(Items(x.AccountingCategories), row.AccountingCategoryIds),
        _ => null
    };

    private CellEditorSpec? LineEditor(DocumentDetailRow row, string column) => (column, choices?.Invoke()?.Lookups) switch
    {
        (ProductSearch.Column, _) => new(CellEditorKinds.Lookup, Search: SearchProducts),
        ("VatRate", { } x) => List(Rates(x), row.Seen(column)),
        ("VatCategory", { } x) => List(Items(x.VatCategories), row.Seen(column), !row.IsSummary),
        ("AccountingCategory", { } x) => List(Items(x.AccountingCategories), row.Seen(column)),
        ("GtuCode", { } x) => List(x.GtuCodes.Select(g => (Text(g.Id), g.Code, g.IsActive)), row.Seen(column)),
        ("ProcedureCode", { } x) => List(x.ProcedureCodes.Select(p => (Text(p.Id), p.Code, p.IsActive)), row.Seen(column)),
        _ => null
    };

    private static IEnumerable<(string?, string, bool)> Rates(DocumentLookups lookups) => lookups.VatRates.Select(r => (Text(r.Id), r.Name is { Length: > 0 } n ? n : r.Code, r.IsActive));
    private static string? Text(int id) => id.ToString(CultureInfo.InvariantCulture);
    private static IEnumerable<(string?, string, bool)> Items(DocumentLookupItem[] list) => list.Select(x => (Text(x.Id), x.Name is { Length: > 0 } n ? $"{x.Code} — {n}" : x.Code, x.IsActive));
    // Pozycje aktywne i ta, która jest zapisana.
    private static CellEditorSpec List(IEnumerable<(string? Value, string Label, bool Active)> items, string? selected, bool empty = true, string none = "(brak)") =>
        new(CellEditorKinds.Choice, [.. empty ? new[] { new CellChoice(null, none) } : [], .. items.Where(x => x.Active || x.Value == selected).Select(x => new CellChoice(x.Value, x.Label))], Selected: selected);

    // Pozycje do wyboru dla wielu dokumentów naraz (§4.7) — tylko aktywne, bez pustej.
    public CellChoice[] Active(string column, string side) => (column switch
    {
        DocumentFields.VatRegister => RegistersOf(side, null),
        DocumentFields.VatCategory when choices?.Invoke()?.Lookups is { } x => List(Items(x.VatCategories), null),
        DocumentFields.AccountingCategory when choices?.Invoke()?.Lookups is { } x => List(Items(x.AccountingCategories), null),
        _ => null
    })?.Choices?.Where(x => x.Value is not null).ToArray() ?? [];

    // Rejestry strony dokumentu: zakup — rejestry zakupu, sprzedaż i dokumenty wewnętrzne — rejestry sprzedaży.
    private CellEditorSpec Registry(DocumentListItem row) => RegistersOf(DocumentAssignmentViewModel.Side(row), row.VatRegisterIds);
    private CellEditorSpec RegistersOf(string side, string? selected) =>
        List(Registers.Where(x => x.Values.GetValueOrDefault("Kind") == side).Select(x => (Text(x.Id),
            x.Values.GetValueOrDefault("Name") is { Length: > 0 } name ? name : x.Values.GetValueOrDefault("Code") ?? $"Nr {x.Id}", x.Values.GetValueOrDefault("IsActive") != "false")),
            selected, none: OutsideRegister);

    public static string Key(DocumentListItem row, string column) => Key(row.Id, column);
    public static string Key(int documentId, string column) => $"Doc:{documentId}|{column}";

    // Odświeżenie listy: wartości odrzucone zostają w komórkach (klucz to dokument i kolumna), stany przejściowe znikają.
    public void KeepFailed() => Keep(s => TableCells.Failed(s.Value));
    // Rezygnacja z wartości odrzuconych w szczegółach dokumentu.
    public void DropDetails(int documentId) => Keep(s => !s.Key.StartsWith(DocumentDetailRow.KeyPrefix(documentId), StringComparison.Ordinal));
    public void DropFailed() => Keep(s => !TableCells.Failed(s.Value));
    public bool HasFailedDetails(int documentId) => states.Any(s => TableCells.Failed(s.Value) && s.Key.StartsWith(DocumentDetailRow.KeyPrefix(documentId), StringComparison.Ordinal));
    private void Keep(Func<KeyValuePair<string, TableCellState>, bool> which)
    {
        var kept = states.Where(which).ToDictionary(s => s.Key, s => s.Value);
        if (kept.Count != states.Count) { states = kept; StatesChanged?.Invoke(); }
    }

    public bool HasSaving => states.Values.Any(s => s.Kind == "Saving");

    public void Stop() { lifetime.Cancel(); queue.Reset(); }

    public async Task<IReadOnlyList<CellChoice>> SearchProducts(string text, CancellationToken token)
    {
        try { return await ProductSearch.Find(api, companyId, text, token); }
        catch (Exception error) when (!token.IsCancellationRequested && (error is ApiException || CellWriteQueue.IsUnknownOutcome(error)))
        {
            report("Nie wyszukano towarów: " + (error is ApiException refused ? refused.Message : "brak odpowiedzi serwera."));
            return [];
        }
    }

    // Tekst wpisany bez wybrania towaru z listy nie jest powiązaniem; bez zmiany tekstu nic się nie dzieje.
    private bool NotPicked(DocumentDetailRow row, string column, string? text, CellChoice? choice)
    {
        if (row.IsSummary || column != ProductSearch.Column || choice is not null || string.IsNullOrWhiteSpace(text)) return false;
        Set(row.Key(column), text == row.Cell(column) as string ? null : new("Validation", text, ProductSearch.PickMessage));
        return true;
    }

    public async Task<IReadOnlyList<CellChoice>> SearchContractors(string text, CancellationToken token)
    {
        if (!canSearchContractors || text.Trim().Length < 2) return [];
        using var linked = CancellationTokenSource.CreateLinkedTokenSource(token, lifetime.Token);
        var found = await api.SearchContractors(companyId, new ContractorSearchRequest(text.Trim(), Limit: 20, IncludeOutside: true), linked.Token);
        return found.Select(c => new CellChoice(c.Id.ToString(CultureInfo.InvariantCulture),
            c.Name + (c.TaxId is { Length: > 0 } nip ? " · " + nip : "") + (c.Code is { Length: > 0 } code ? " · " + code : ""))).ToArray();
    }

    // Wartość pola na liście (to, co widział użytkownik) w postaci kanonicznej (DocumentFields).
    private static string? Seen(DocumentListItem row, string column) => column switch
    {
        Counterparty => row.CounterpartyId?.ToString(CultureInfo.InvariantCulture),
        DocumentFields.Kind => Text(row.DocumentKindId),
        DocumentFields.PaymentMethod => row.PaymentMethodCode,
        DocumentFields.VatRate => row.VatRateIds,
        DocumentFields.NetTotal => Amount(row.NetTotal),
        DocumentFields.VatTotal => Amount(row.VatTotal),
        DocumentFields.TotalAmount => Amount(row.TotalAmount),
        DocumentFields.ItemQuantity => Amount(row.FirstLineQuantity),
        DocumentFields.ItemPrice => Amount(row.FirstLineUnitPriceNet),
        DocumentFields.RateVat => Amount(row.RateVat),
        DocumentFields.RateIncome => Amount(row.RateIncome),
        DocumentFields.VatCategory => row.VatCategoryIds,
        DocumentFields.VatRegister => row.VatRegisterIds,
        DocumentFields.VatPeriod => row.VatPeriods,
        DocumentFields.AccountingCategory => row.AccountingCategoryIds,
        _ => TableFilters.Canonical(TableCells.Cell(row, column))
    };

    private static string? Amount(decimal? value) => value?.ToString("0.#############################", CultureInfo.InvariantCulture);

    private static string Kind(string column, string? type) => column == DocumentFields.VatPeriod ? CellEditorKinds.Month
        : type is "Date" or "Decimal" or "Integer" or "Boolean" ? type : CellEditorKinds.Text;

    public Task Write(DocumentListItem row, string column, string? text, CellChoice? choice, Func<DocumentListItem?> current)
    {
        if (!EditableColumns.Contains(column, StringComparer.Ordinal)) return Task.CompletedTask;
        if (OwnColumns.Is(column)) return OwnTable!().FirstOrDefault(x => x.Id == column) is { } own ? WriteOwn(row, own, text, current) : Task.CompletedTask;
        if (column == Counterparty && choice == null && text == row.CounterpartyName) return Task.CompletedTask;
        var key = Key(row, column);
        // Miesiąc jest pusty także wtedy, gdy dokument ma ich kilka — pusta wartość niczego nie zmienia.
        if (column == DocumentFields.VatPeriod && string.IsNullOrWhiteSpace(text)) { Set(key, null); return Task.CompletedTask; }
        var type = TableCatalog.Documents.Columns.FirstOrDefault(x => x.Id == column)?.DataType;
        if (Value(key, CellLock(row, column), Kind(column, type), text) is not { } entered) return Task.CompletedTask;
        if (column == Counterparty && entered.Value != null && choice == null) { Set(key, new("Validation", entered.Value, "Wybierz kontrahenta z listy podpowiedzi.")); return Task.CompletedTask; }
        if (column == Counterparty && entered.Value == null) { Set(key, new("Validation", null, "Dokument musi zachować kontrahenta — wybierz innego z listy podpowiedzi albo zmień strony w formularzu.")); return Task.CompletedTask; }
        return Send(key, row, column, null, entered.Value, Seen(row, column), choice, null, current, false);
    }

    // Komórka pozycji albo podsumowania VAT pod listą: miejsce wiersza jest ważne tylko z wersją dokumentu, z której pochodzi.
    public Task Write(DocumentDetailRow row, string column, string? text, CellChoice? choice, DocumentListItem document, Func<string?> version, Func<DocumentListItem?> current)
    {
        if (!canEdit || row.DocumentId != document.Id || NotPicked(row, column, text, choice)) return Task.CompletedTask;
        var key = row.Key(column);
        var type = (row.IsSummary ? TableCatalog.DocumentVatSummaries : TableCatalog.DocumentLines).Columns.FirstOrDefault(x => x.Id == column)?.DataType;
        if (Value(key, row.Lock(column), Kind(column, type), text) is not { } entered) return Task.CompletedTask;
        return Send(key, document, row.Field(column), row.Place, entered.Value, row.Seen(column), choice, version, current, row is { IsNew: true, IsSummary: false });
    }

    // ADR-089 §12: pole własne dokumentu — osobny zapis w kolejce tego dokumentu; jego treść, wersja i ewidencje się nie zmieniają.
    private Task WriteOwn(DocumentListItem row, TableColumn column, string? text, Func<DocumentListItem?> current) =>
        SaveOwn(Key(row, column.Id), row.Id, OwnFieldPlaces.Document, column, text, () => Task.FromResult((row.Id, (current() ?? row).OwnValues)), values =>
        {
            if (current() is { } now) RowReplaced?.Invoke(now, now with { OwnValues = values });
            return Task.CompletedTask;
        });

    // Pole własne pozycji, także kilku zaznaczonych (Ctrl+Enter); inną wartość zastępuje się tylko za zgodą.
    public async Task WriteOwn(IReadOnlyList<DocumentDetailRow> rows, DocumentDetailRow edited, TableColumn column, string? text)
    {
        if (!canEdit) return;
        if (edited.Lock(column.Id) is { } locked) { Set(edited.Key(column.Id), new("Error", text, locked)); return; }
        var open = rows.Where(x => x is { IsNew: false, IsSummary: false } && x.DocumentId == edited.DocumentId).ToArray();
        var value = OwnValueInput.Read(OwnColumns.Field(OwnFieldPlaces.DocumentLine, column), text, out _);
        var filled = open.Where(x => x != edited && OwnColumns.Cell(x.OwnValues, column.Id) is not null && !value.Same(x.OwnValues!.First(v => v.Name == value.Name))).ToArray();
        if (filled.Length > 0 && !(confirm is not null && await confirm($"Inną wartość w tym polu ma już {filled.Length} z zaznaczonych pozycji. Zastąpić? „Anuluj” zostawi je bez zmian i uzupełni tylko puste.")))
            open = [.. open.Except(filled)];
        await Task.WhenAll(open.Select(x => SaveOwn(x.Key(column.Id), x.DocumentId, OwnFieldPlaces.DocumentLine, column, text, Line(x), values =>
        {
            x.ShowOwn(values);
            return Task.CompletedTask;
        })));
    }

    // Każdy zapis treści dokumentu zakłada pozycje od nowa, więc numer pozycji ustala się dopiero w kolejce; po własnej zmianie
    // dokumentu — z serwera, i tylko wtedy, gdy nikt inny go potem nie zmienił. Wartość nigdy nie trafia do innej pozycji.
    private Func<Task<(int, OwnValue[]?)>> Line(DocumentDetailRow row)
    {
        var before = written.GetValueOrDefault(row.DocumentId);
        return async () =>
        {
            if (written.GetValueOrDefault(row.DocumentId) == before && row.Id is { } shown) return (shown, row.OwnValues);
            var fresh = await api.Document(companyId, row.DocumentId);
            if (fresh.RowVersion != written.GetValueOrDefault(row.DocumentId) || row.Place > fresh.LineIds.Length)
                throw new ArgumentException("Dokument zmienił się w tym czasie. Otwórz go ponownie i wpisz wartość jeszcze raz.");
            return (fresh.LineIds[row.Place - 1], row.OwnValues);
        };
    }

    private Task SaveOwn(string key, int documentId, string place, TableColumn column, string? text, Func<Task<(int Id, OwnValue[]? Seen)>> record, Func<OwnValue[], Task> accept)
    {
        var saving = new TableCellState("Saving", text, "Zapisywanie…");
        Set(key, saving);
        return Queue(documentId, async () =>
        {
            void Finish(TableCellState? state) { if (ReferenceEquals(states.GetValueOrDefault(key), saving)) Set(key, state); }
            try
            {
                var (id, seen) = await record();
                if (await OwnFieldTable.Write(api, companyId, place, id, column, seen, text) is not { } values) { Finish(null); return; }
                await accept(values);
                if (ReferenceEquals(states.GetValueOrDefault(key), saving)) Show(key);
            }
            catch (ArgumentException wrong) { Finish(new("Validation", text, wrong.Message)); }
            catch (ApiException failure) { Finish(new(failure.Code == OwnFieldTable.ConflictCode ? "Conflict" : "Error", text, failure.Message)); }
            catch (Exception failure) when (CellWriteQueue.IsUnknownOutcome(failure)) { Finish(new("Unknown", text, CellWriteQueue.UnknownMessage)); }
            catch (NotSupportedException) { Finish(new("Error", text, "Ta wersja serwera nie zapisuje pól własnych.")); }
        });
    }

    // Ctrl+Enter dla kilku pozycji (§4.7): jedna wartość i jeden zapis. Pozycje, które mają już inną wartość, zmienia się tylko za zgodą.
    public async Task Fill(IReadOnlyList<DocumentDetailRow> rows, DocumentDetailRow edited, string column, string? text, CellChoice? choice, DocumentListItem document, Func<string?> version, Func<DocumentListItem?> current)
    {
        if (!canEdit || NotPicked(edited, column, text, choice)) return;
        version = Latest(document.Id, version);
        var type = (edited.IsSummary ? TableCatalog.DocumentVatSummaries : TableCatalog.DocumentLines).Columns.FirstOrDefault(x => x.Id == column)?.DataType;
        if (Value(edited.Key(column), edited.Lock(column), Kind(column, type), text) is not { } entered) return;
        var open = rows.Where(x => x.DocumentId == document.Id && !x.IsNew && x.Lock(column) is null && x.Seen(column) != entered.Value).ToArray();
        var filled = open.Where(x => x != edited && x.Seen(column) is not null).ToArray();
        if (filled.Length > 0 && !(confirm is not null && await confirm($"Inną wartość w tym polu ma już {filled.Length} z zaznaczonych pozycji. Zastąpić? „Anuluj” zostawi je bez zmian i uzupełni tylko puste.")))
            open = [.. open.Except(filled)];
        if (open.Length == 0) return;
        var saving = new TableCellState("Saving", choice?.Label ?? entered.Value, "Zapisywanie…");
        var changes = open.Select(x => new DocumentFieldChange(x.Field(column), entered.Value, x.Seen(column), x.Place)).ToArray();
        var keys = open.Select(x => x.Key(column)).ToArray();
        foreach (var key in keys) Set(key, saving);
        var operation = Guid.NewGuid();
        await Queue(document.Id, async () =>
        {
            void All(TableCellState? state) { foreach (var key in keys) if (ReferenceEquals(states.GetValueOrDefault(key), saving)) Set(key, state); }
            try
            {
                if (await Ask(document.Id, new(operation, changes, RowVersion: version()), UsesDefaults?.Invoke(current() ?? document, false) == true) is not { } saved) { All(null); report(NotAgreed); return; }
                await Accept(document, saved, current);
                if (saved.Undo is { } undo) Undoable?.Invoke(new(document.Id, saved.Item.Number, undo));
                foreach (var key in keys) if (ReferenceEquals(states.GetValueOrDefault(key), saving)) Show(key);
            }
            catch (ApiException failure)
            {
                var conflict = failure.StatusCode == 409 && failure.Code == "document_field_conflict";
                All(new(conflict ? "Conflict" : "Error", saving.Text, failure.Message));
                if (conflict) await Refresh(document, current);
            }
            catch (Exception failure) when (CellWriteQueue.IsUnknownOutcome(failure)) { All(new("Unknown", saving.Text, CellWriteQueue.UnknownMessage)); }
            catch (NotSupportedException) { All(new("Error", saving.Text, "Ta wersja serwera nie pozwala zmienić dokumentu w tabeli — użyj formularza dokumentu.")); }
        });
    }

    // Wersja dokumentu dla zapisu: ze szczegółów; gdy pokazują już inny dokument — z ostatniego zapisu w tej kolejce, a bez niego wersja z chwili
    // wpisania wartości.
    private Func<string?> Latest(int documentId, Func<string?> version)
    {
        var (entered, before) = (version(), written.GetValueOrDefault(documentId));
        return () => version() ?? (written.GetValueOrDefault(documentId) is { } now && now != before ? now : entered ?? before);
    }

    // Wartość w postaci kanonicznej; null — nie nadaje się do zapisu, wyjaśnienie jest w stanie komórki.
    private (string? Value, bool Ok)? Value(string key, string? locked, string kind, string? text)
    {
        if (locked is not null) { Set(key, new("Error", text, locked)); return null; }
        var (value, error) = CellValues.Normalize(kind, text);
        if (error is not null) { Set(key, new("Validation", value, error)); return null; }
        if (kind == CellEditorKinds.Decimal && value is not null) value = decimal.Parse(value, TableFilters.NumberStyle, CultureInfo.InvariantCulture).ToString("0.#############################", CultureInfo.InvariantCulture);
        return (value, true);
    }

    private Task Send(string key, DocumentListItem row, string field, int? line, string? value, string? shownBefore, CellChoice? choice, Func<string?>? version, Func<DocumentListItem?> current, bool newLine)
    {
        var previous = pending.GetValueOrDefault(key);
        if (value == shownBefore && previous is null) { if (states.ContainsKey(key)) Set(key, null); return Task.CompletedTask; }
        string? Seen() => previous is null ? shownBefore : previous.Result;
        var mine = pending[key] = new Pending(value, Seen);
        var shown = choice?.Label ?? value;
        var saving = new TableCellState("Saving", shown, "Zapisywanie…");
        Set(key, saving);
        var operation = Guid.NewGuid();
        if (version is not null) version = Latest(row.Id, version);
        return Queue(row.Id, async () =>
        {
            try
            {
                var request = new DocumentFieldsRequest(operation, [new(field, value, Seen(), line)], RowVersion: version?.Invoke());
                if (await Ask(row.Id, request, UsesDefaults?.Invoke(current() ?? row, newLine) == true) is not { } saved)
                {
                    if (ReferenceEquals(states.GetValueOrDefault(key), saving)) Set(key, null);
                    report(NotAgreed);
                    return;
                }
                mine.Saved = true;
                await Accept(row, saved, current);
                if (saved.Undo is { } undo) Undoable?.Invoke(new(row.Id, saved.Item.Number, undo));
                if (ReferenceEquals(states.GetValueOrDefault(key), saving)) Show(key);
            }
            catch (ApiException failure)
            {
                var conflict = failure.StatusCode == 409 && failure.Code == "document_field_conflict";
                Set(key, new(conflict ? "Conflict" : "Error", shown, failure.Message));
                // Po konflikcie lista pokazuje obecną wartość z serwera (odrzucona zostaje w komórce) — następna zmiana może się zapisać.
                if (conflict) await Refresh(row, current);
            }
            catch (Exception failure) when (CellWriteQueue.IsUnknownOutcome(failure)) { Set(key, new("Unknown", shown, CellWriteQueue.UnknownMessage)); }
            catch (NotSupportedException) { Set(key, new("Error", shown, "Ta wersja serwera nie pozwala zmienić dokumentu w tabeli — użyj formularza dokumentu.")); }
            finally { if (ReferenceEquals(pending.GetValueOrDefault(key), mine)) pending.Remove(key); }
        });
    }

    private Task Queue(int documentId, Func<Task> write) => queue.Enqueue($"{companyId}|{documentId}", write);

    // Pytania kilku zapisów pokazują się po kolei.
    private async Task<DocumentFieldsResponse?> Ask(int documentId, DocumentFieldsRequest request, bool defaults)
    {
        if (!defaults) return await Send(documentId, request);
        string reason;
        try
        {
            var numberAsked = false;
            if (await Send(documentId, request with { Defaults = true }, () => numberAsked = true) is { } saved) return saved;
            // Rezygnacja przy pytaniu o numerację dotyczy samej wpisanej wartości, nie uzupełniania pól.
            if (numberAsked) return null;
            reason = "nie było zgody";
        }
        catch (ApiException refused) when (refused.StatusCode is 400 or 409 && refused.Code != "document_field_conflict") { reason = refused.Message; }
        // Uzupełnianie nie może zatrzymać wartości, którą wpisał użytkownik: zapisujemy ją samą i mówimy, czego nie uzupełniono.
        var plain = await Send(documentId, request with { OperationId = Guid.NewGuid() });
        return plain is null ? null : plain with { Messages = [.. plain.Messages, $"Pozostałych pól program nie uzupełnił ({reason.TrimEnd('.')})."] };
    }

    private Task<DocumentFieldsResponse?> Send(int documentId, DocumentFieldsRequest request, Action? numberAsked = null) =>
        DocumentNumberQuestions.Ask(async agreement =>
        {
            try { return await api.PatchDocument(companyId, documentId, request with { Agreement = agreement?.Token, Renumber = agreement?.Renumber }); }
            catch (ApiException question) when (question.Confirmation is { } asked)
            {
                if (asked.Questions.Any(x => x.Code == DocumentQuestion.NumberGap)) numberAsked?.Invoke();
                throw;
            }
        }, confirm is null ? null : text => Asked(() => confirm(text)), Choose is not { } choose ? null : (text, answers) => Asked(() => choose(text, answers)));

    private async Task<T> Asked<T>(Func<Task<T>> ask)
    {
        await asking.WaitAsync(lifetime.Token);
        try { return await ask(); }
        finally { asking.Release(); }
    }

    /// <summary>Wolny numer zamiast nadanego (§11.24) — po zgodzie użytkownika, w kolejce zapisów dokumentu.</summary>
    public Task TakeNumber(DocumentListItem row, DocumentFreeNumber free, Func<DocumentListItem?> current) => Queue(row.Id, async () =>
    {
        try
        {
            if (await Send(row.Id, DocumentNumberQuestions.Take(free)) is not { } saved) return;
            await Accept(row, saved with { Messages = [$"Dokument ma teraz numer {free.Free}.", .. saved.Messages] }, current);
        }
        catch (ApiException failure) { report("Nie zmieniono numeru: " + failure.Message); }
        catch (Exception failure) when (CellWriteQueue.IsUnknownOutcome(failure)) { report("Brak odpowiedzi serwera — sprawdź numer dokumentu po odświeżeniu listy."); }
    });

    private async Task Accept(DocumentListItem row, DocumentFieldsResponse saved, Func<DocumentListItem?> current)
    {
        written[row.Id] = saved.Item.RowVersion;
        RowReplaced?.Invoke(current() ?? row, saved.Item);
        if (saved.Messages.Length > 0) report(string.Join(" ", saved.Messages));
        if (saved.Renumbered is { Length: > 0 } others) Renumbered?.Invoke(others);
        if (saved.FreeNumbers is { Length: > 0 } free) NumberOffered?.Invoke(row.Id, free);
        if (AfterWrite is { } after) await after(row.Id);
    }

    private async Task Refresh(DocumentListItem row, Func<DocumentListItem?> current)
    {
        try { RowReplaced?.Invoke(current() ?? row, await api.DocumentRow(companyId, row.Id)); }
        catch (Exception error) when (error is ApiException or NotSupportedException || CellWriteQueue.IsUnknownOutcome(error)) { }
        if (AfterWrite is { } after) await after(row.Id);
    }

    // „Cofnij” (§4.6): gotowe żądanie z odpowiedzi na zapis; ten sam klucz operacji przy ponowieniu. Zwraca false, gdy cofnięcie można powtórzyć.
    public async Task<bool> Undo(DocumentUndoEntry entry, Func<DocumentListItem?> current)
    {
        var done = true;
        await Queue(entry.DocumentId, async () =>
        {
            try
            {
                var request = new DocumentFieldsRequest(entry.OperationId, entry.Undo.Changes, RestoreChangeId: entry.Undo.RestoreChangeId);
                if (await Ask(entry.DocumentId, request, false) is not { } saved) { done = false; report("Nie cofnięto zmiany."); return; }
                await Accept(saved.Item, saved with { Messages = [$"Cofnięto zmianę dokumentu {saved.Item.Number ?? $"nr {saved.Item.Id}"}.", .. saved.Messages] }, current);
            }
            catch (ApiException failure) { done = failure.StatusCode is 404 or 409; report("Nie cofnięto zmiany: " + failure.Message); }
            catch (Exception failure) when (CellWriteQueue.IsUnknownOutcome(failure)) { done = false; report("Brak odpowiedzi serwera — nie wiadomo, czy zmianę cofnięto. Użyj „Cofnij” ponownie, żeby to sprawdzić."); }
            catch (NotSupportedException) { report("Ta wersja serwera nie pozwala cofnąć zmiany."); }
        });
        return done;
    }

    private void Show(string key)
    {
        var done = new TableCellState("Saved", null, "Zapisano");
        Set(key, done);
        _ = Hide();
        async Task Hide()
        {
            await Task.Delay(CellWriteQueue.SavedVisibleFor);
            if (ReferenceEquals(states.GetValueOrDefault(key), done)) Set(key, null);
        }
    }

    private void Set(string key, TableCellState? state)
    {
        var next = new Dictionary<string, TableCellState>(states);
        if (state == null) next.Remove(key); else next[key] = state;
        states = next;
        StatesChanged?.Invoke();
        if (state is { Kind: "Error" or "Conflict" or "Unknown" or "Validation" } && state.Message is { } message) report(message);
    }
}

// Zmiana, którą można cofnąć; OperationId — klucz cofnięcia (powtórzone żądanie nie cofa drugi raz).
public sealed record DocumentUndoEntry(int DocumentId, string? Number, DocumentUndo Undo)
{
    public Guid OperationId { get; } = Guid.NewGuid();
}
