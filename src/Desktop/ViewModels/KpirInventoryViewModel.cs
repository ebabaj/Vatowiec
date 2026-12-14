using System.ComponentModel;
using System.Globalization;
using System.Net;
using System.Runtime.CompilerServices;
using System.Text;
using System.Text.Json;
using Vatowiec.Desktop.Services;
using Vatowiec.SharedContracts;

namespace Vatowiec.Desktop.ViewModels;

// ADR-082 §8: wiersz listy spisów z natury (TableCatalog.KpirInventories).
public sealed record KpirInventoryRow(KpirInventorySummary Item) : ITableRowValues
{
    public object? Cell(string column) => column switch
    {
        "Date" => Item.Date,
        "Reason" => KpirInventoryReasons.Label(Item.Reason),
        "OwnerName" => Item.OwnerName,
        "ItemCount" => Item.ItemCount,
        "ItemsValue" => Item.ItemsValue,
        "Reductions" => Item.Reductions == 0 ? null : Item.Reductions,
        "Total" => Item.Total,
        "Notes" => Item.Notes,
        _ => null
    };

    public override string ToString() => $"spis z natury z {DocumentText.Date(Item.Date, "")}";
}

// Pozycja arkusza spisu w formularzu — zmiany tylko w szkicu, zapis przyciskiem „Zapisz spis”.
public sealed class KpirInventoryItemRow(KpirInventoryItemDraft item) : EditorRow, ITableRowValues
{
    public int Ordinal { get; set; }
    public KpirInventoryItemDraft Item { get; set; } = item;

    public object? Cell(string column) => column switch
    {
        "Ordinal" => Ordinal,
        "Kind" => KpirInventoryKinds.Label(Item.Kind),
        "Name" => Item.Name,
        "Unit" => Item.Unit,
        "Quantity" => Item.Quantity,
        "UnitPrice" => Item.UnitPrice,
        "Value" => Item.Value,
        "OriginalUnitPrice" => Item.OriginalUnitPrice,
        "IsForeign" => Item.IsForeign,
        "ForeignOwner" => Item.ForeignOwner,
        "Notes" => Item.Notes,
        _ => null
    };
}

// ADR-082 §8: formularz spisu z natury — nagłówek (data, okazja, właściciel, osoby sporządzające, pomniejszenia, uwagi)
// i tabela pozycji z edycją w komórkach (szkic w pamięci). Wartość pozycji i spisu liczy program; braki wobec minimalnej
// treści spisu (§21 ust. 2) są przypomnieniem, nie blokadą. Zapis — cały spis z wersją wiersza (nowy — klucz operacji).
public sealed class KpirInventoryEditor : INotifyPropertyChanged
{
    public const string ItemsTableId = "KpirInventoryItems";
    public static readonly TextChoice[] Reasons = [.. KpirInventoryReasons.All.Select(x => new TextChoice(x, KpirInventoryReasons.Label(x)))];
    private static readonly JsonSerializerOptions Json = new(JsonSerializerDefaults.Web);
    private static readonly string[] Editable = ["Kind", "Name", "Unit", "Quantity", "UnitPrice", "OriginalUnitPrice", "IsForeign", "ForeignOwner", "Notes"];

    private readonly IVatowiecApiClient api;
    private readonly Guid companyId;
    private readonly Func<Func<Task>, Task> run;
    private readonly Action<string> report;
    private readonly Func<string, TableSort[]>? sort;
    private readonly Func<string, TableFilter[]>? filters;
    private readonly List<KpirInventoryItemRow> items = [];
    private KpirInventoryItemRow[] itemRows = [];
    private KpirInventoryItemRow? currentItem;
    private Guid operationId = Guid.NewGuid();
    private string saved;
    private DateTime? date;
    private TextChoice reason;
    private string ownerName, participants, reduction22p, reductionUnpaid, notes, indexText = "";

    public KpirInventoryEditor(IVatowiecApiClient api, Guid companyId, bool canEdit, Func<Func<Task>, Task> run, Action<string> report,
        KpirInventoryResponse? existing, KpirInventoryDraft? fresh = null, Func<string, TableSort[]>? sort = null, Func<string, TableFilter[]>? filters = null)
    {
        this.api = api; this.companyId = companyId; CanEdit = canEdit; this.run = run; this.report = report; this.sort = sort; this.filters = filters;
        var draft = existing?.Inventory ?? fresh ?? new KpirInventoryDraft(null, KpirInventoryReasons.YearEnd);
        Id = existing?.Id; RowVersion = existing?.RowVersion;
        date = draft.Date?.ToDateTime(TimeOnly.MinValue);
        reason = Reasons.FirstOrDefault(x => x.Code == draft.Reason) ?? Reasons[1];
        ownerName = draft.OwnerName ?? ""; participants = draft.Participants ?? ""; notes = draft.Notes ?? "";
        reduction22p = DocumentText.Amount(draft.Reduction22p); reductionUnpaid = DocumentText.Amount(draft.ReductionUnpaid);
        foreach (var item in draft.Items ?? []) items.Add(new KpirInventoryItemRow(item));
        Renumber();
        saved = existing is null ? "" : Snapshot(existing.Inventory);
        ArrangeItems();
    }

    public event PropertyChangedEventHandler? PropertyChanged;
    public bool CanEdit { get; }
    public int? Id { get; private set; }
    public string? RowVersion { get; private set; }
    public bool IsNew => Id is null;
    public string Title => IsNew ? "Nowy spis z natury" : $"Spis z natury z {DocumentText.Date(DateOnly.FromDateTime(date ?? DateTime.Today), "")}";

    public DateTime? Date { get => date; set { date = value; Changed(); HeaderChanged(); } }
    public TextChoice Reason { get => reason; set { reason = value ?? reason; Changed(); HeaderChanged(); } }
    public string OwnerName { get => ownerName; set { ownerName = value ?? ""; Changed(); HeaderChanged(); } }
    public string Participants { get => participants; set { participants = value ?? ""; Changed(); HeaderChanged(); } }
    public string Reduction22p { get => reduction22p; set { reduction22p = value ?? ""; Changed(); HeaderChanged(); } }
    public string ReductionUnpaid { get => reductionUnpaid; set { reductionUnpaid = value ?? ""; Changed(); HeaderChanged(); } }
    public string Notes { get => notes; set { notes = value ?? ""; Changed(); HeaderChanged(); } }
    public bool ShowReductionUnpaid => date is not { } d || DateOnly.FromDateTime(d) >= KpirInventoryRules.Regulation2025From || ReductionUnpaid.Length > 0;

    public KpirInventoryItemRow[] ItemRows => itemRows;
    public int ItemCount => items.Count;
    public KpirInventoryItemRow? CurrentItem { get => currentItem; set { currentItem = value; Changed(); Changed(nameof(CanRemoveItem)); } }
    public bool CanRemoveItem => CanEdit && currentItem is not null;
    public string[] EditableColumns => CanEdit ? Editable : [];
    public string ItemsStatus => items.Count == 0 ? "Spis nie ma pozycji — „Dodaj pozycję” albo wpisz je w tabeli."
        : itemRows.Length == items.Count ? "" : $"Pokazano {itemRows.Length} z {items.Count} pozycji (autofiltr).";

    public string RegulationText => date is { } d
        ? "Podstawa: " + KpirInventoryRules.Regulation(DateOnly.FromDateTime(d)) + ". Wycenę sporządza się najpóźniej w 14 dni od zakończenia spisu."
        : "Podaj datę spisu.";
    public string IndexText { get => indexText; private set { indexText = value; Changed(); } }

    public bool IsChanged
    {
        get
        {
            try { return Snapshot(Draft()) != saved; }
            catch (ArgumentException) { return true; }
        }
    }

    public string TotalsText
    {
        get
        {
            try
            {
                var d = Draft();
                return $"Pozycje: {items.Count} · wartość pozycji {DocumentText.Amount(d.ItemsValue)} zł" +
                    (d.Reductions != 0 ? $" · pomniejszenia {DocumentText.Amount(d.Reductions)} zł" : "") +
                    $" · łączna wartość spisu {DocumentText.Amount(d.Total)} zł · spis zakończono na pozycji {items.Count}";
            }
            catch (ArgumentException error) { return error.Message; }
        }
    }

    public string GapsText
    {
        get
        {
            try { return Draft().Gaps() is { Length: > 0 } gaps ? "Spis niepełny (§21 ust. 2 rozporządzenia): " + string.Join("; ", gaps) + "." : ""; }
            catch (ArgumentException) { return ""; }
        }
    }
    public bool HasGaps => GapsText.Length > 0;

    public KpirInventoryDraft Draft() => new(date is { } d ? DateOnly.FromDateTime(d) : null, reason.Code, DocumentText.Text(ownerName), DocumentText.Text(participants),
        Amount(reduction22p, "Pomniejszenie (art. 22p)"), Amount(reductionUnpaid, "Pomniejszenie o nieuregulowane koszty"), DocumentText.Text(notes),
        [.. items.Select(x => x.Item)]);

    private static decimal? Amount(string text, string label) => DocumentText.Decimal(text, label) is { } v && v != 0 ? v : null;

    private static string Snapshot(KpirInventoryDraft draft) => JsonSerializer.Serialize(draft with
    {
        OwnerName = DocumentText.Text(draft.OwnerName),
        Participants = DocumentText.Text(draft.Participants),
        Notes = DocumentText.Text(draft.Notes),
        Items = [.. (draft.Items ?? []).Select(x => x with { Name = x.Name?.Trim(), Unit = DocumentText.Text(x.Unit), ForeignOwner = DocumentText.Text(x.ForeignOwner), Notes = DocumentText.Text(x.Notes) })]
    }, Json);

    // Edytor komórki „Rodzaj składnika” — tylko pozycja z listy (§20 ust. 1).
    private Func<object, TableColumn, CellEditorSpec?>? cellEditor;
    public Func<object, TableColumn, CellEditorSpec?> CellEditor => cellEditor ??= (_, column) => column.Id == "Kind"
        ? new CellEditorSpec(CellEditorKinds.Choice, [.. KpirInventoryKinds.All.Select(x => new CellChoice(x, KpirInventoryKinds.Label(x)))])
        : null;

    public void AddItem()
    {
        if (!CanEdit) return;
        var kind = currentItem?.Item.Kind ?? items.LastOrDefault()?.Item.Kind ?? KpirInventoryKinds.TradeGoods;
        var row = new KpirInventoryItemRow(new KpirInventoryItemDraft(kind));
        var index = currentItem is { } c ? items.IndexOf(c) + 1 : items.Count;
        items.Insert(index, row);
        Renumber();
        ArrangeItems();
        CurrentItem = row;
        ItemsChanged();
    }

    public void RemoveItem()
    {
        if (!CanRemoveItem || currentItem is not { } row) return;
        var index = items.IndexOf(row);
        items.Remove(row);
        Renumber();
        ArrangeItems();
        CurrentItem = items.Count == 0 ? null : items[Math.Min(index, items.Count - 1)];
        ItemsChanged();
    }

    // Wartość zatwierdzona w komórce (postać kanoniczna: liczby z kropką, wybór — kod rodzaju, znacznik — true/false).
    public void SetCell(KpirInventoryItemRow row, string column, string? text)
    {
        if (!CanEdit || !items.Contains(row) || !Editable.Contains(column)) return;
        decimal? Number() => string.IsNullOrWhiteSpace(text) ? null : decimal.Parse(text, NumberStyles.Number, CultureInfo.InvariantCulture);
        var value = DocumentText.Text(text);
        row.Item = column switch
        {
            "Kind" => row.Item with { Kind = KpirInventoryKinds.Code(value) ?? row.Item.Kind },
            "Name" => row.Item with { Name = value },
            "Unit" => row.Item with { Unit = value },
            "Quantity" => row.Item with { Quantity = Number() },
            "UnitPrice" => row.Item with { UnitPrice = Number() },
            "OriginalUnitPrice" => row.Item with { OriginalUnitPrice = Number() },
            "IsForeign" => row.Item with { IsForeign = string.Equals(value, "true", StringComparison.OrdinalIgnoreCase) },
            "ForeignOwner" => row.Item with { ForeignOwner = value },
            _ => row.Item with { Notes = value }
        };
        ArrangeItems();
        CurrentItem = row;
        ItemsChanged();
    }

    public void ArrangeItems()
    {
        itemRows = LocalTable.Apply(items, TableCatalog.KpirInventoryItems, sort?.Invoke(ItemsTableId) ?? [], filters?.Invoke(ItemsTableId) ?? [],
            (row, column) => row.Cell(column));
        Changed(nameof(ItemRows)); Changed(nameof(ItemsStatus));
    }

    public TableColumnValuesResponse ItemColumnValues(string column, string? search, TableFilter[] others) =>
        LocalTable.Values(items, TableCatalog.KpirInventoryItems, column, others, search, (row, id) => row.Cell(id));

    private void Renumber()
    {
        for (var i = 0; i < items.Count; i++) items[i].Ordinal = i + 1;
    }

    // Objaśnienia do wzoru księgi pkt 21: wskaźnik kosztów ubocznych zakupu z księgi od początku roku do dnia spisu.
    public Task LoadIndex() => date is not { } d ? Task.CompletedTask : run(async () =>
    {
        var index = await api.KpirIncidentalIndex(companyId, DateOnly.FromDateTime(d));
        IndexText = index.Rate is { } rate
            ? $"Wskaźnik kosztów ubocznych zakupu ({index.Year}, do {ClosedPeriodAreas.Month(index.ToPeriod)}): {rate.ToString("0.00", CultureInfo.GetCultureInfo("pl-PL"))}% " +
              $"(koszty uboczne {DocumentText.Amount(index.IncidentalCosts)} zł / zakup towarów i materiałów {DocumentText.Amount(index.PurchaseGoods)} zł). " +
              "O wskaźnik można podwyższyć ceny zakupu towarów i materiałów albo wycenić je według cen zakupu bez wskaźnika — decyzja podatnika."
            : $"Brak zakupu towarów i materiałów w księdze {index.Year} r. do {ClosedPeriodAreas.Month(index.ToPeriod)} — wskaźnika kosztów ubocznych nie da się ustalić.";
    });

    public Task Save() => !CanEdit ? Task.CompletedTask : run(async () =>
    {
        KpirInventoryDraft draft;
        try { draft = Draft(); }
        catch (ArgumentException error) { report(error.Message); return; }
        if (draft.Validate() is { Count: > 0 } errors) { report(errors.Values.First()[0]); return; }
        var response = await api.SaveKpirInventory(companyId, Id, new KpirInventoryWriteRequest(IsNew ? operationId : null, RowVersion, draft));
        Id = response.Id; RowVersion = response.RowVersion;
        saved = Snapshot(response.Inventory);
        operationId = Guid.NewGuid();
        report("Zapisano spis z natury" + (draft.Gaps().Length > 0 ? " — spis jest jeszcze niepełny (uwagi pod tabelą)." : "."));
        Changed(nameof(Title)); Changed(nameof(IsNew)); Changed(nameof(IsChanged));
    });

    private void HeaderChanged()
    {
        Changed(nameof(IsChanged)); Changed(nameof(TotalsText)); Changed(nameof(GapsText)); Changed(nameof(HasGaps)); Changed(nameof(RegulationText));
        Changed(nameof(ShowReductionUnpaid)); Changed(nameof(Title));
    }

    private void ItemsChanged()
    {
        Changed(nameof(ItemCount)); HeaderChanged();
    }

    private void Changed([CallerMemberName] string? name = null) => PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(name));
}

// ADR-082 §8: arkusz spisu z natury do wydruku i podpisu (§21 ust. 1–2: dane właściciela, data, pozycje z jednostką,
// ilością, ceną i wartością, łączna wartość, klauzula „Spis zakończono na pozycji …”, podpisy). HTML w katalogu raportów
// firmy; drukuje się go z przeglądarki.
public static class KpirInventoryPrint
{
    public const string FolderName = "Spisy z natury";
    private static readonly CultureInfo Polish = CultureInfo.GetCultureInfo("pl-PL");

    public static string Html(KpirInventoryDraft draft, string companyName)
    {
        static string E(string? text) => WebUtility.HtmlEncode(text ?? "");
        string A(decimal? value) => value?.ToString("#,##0.00", Polish) ?? "";
        string Q(decimal? value) => value?.ToString("#,##0.####", Polish) ?? "";
        var date = draft.Date is { } d ? d.ToString("dd.MM.yyyy", Polish) : "";
        var items = draft.Items ?? [];
        var signatures = draft.Date is { } s && s < KpirInventoryRules.Regulation2025From
            ? "<p>Podpisy osób uczestniczących w spisie (sporządzających spis): ______________________________</p><p>Podpis właściciela zakładu (wspólników): ______________________________</p>"
            : "<p>Podpis właściciela zakładu (wspólników): ______________________________</p>";
        var html = new StringBuilder();
        html.Append("<!DOCTYPE html><html lang=\"pl\"><head><meta charset=\"utf-8\"><title>Spis z natury ").Append(E(date)).Append("</title><style>")
            .Append("body{font-family:Segoe UI,Arial,sans-serif;font-size:10pt;margin:16mm}h1{font-size:14pt;margin:0 0 6pt}table{border-collapse:collapse;width:100%}")
            .Append("th,td{border:1px solid #444;padding:2pt 4pt;vertical-align:top}th{background:#eee}td.n{text-align:right;white-space:nowrap}")
            .Append(".meta td{border:none;padding:1pt 8pt 1pt 0}.sum td{font-weight:bold}p{margin:6pt 0}@media print{body{margin:10mm}}</style></head><body>");
        html.Append("<h1>Spis z natury</h1><table class=\"meta\">")
            .Append("<tr><td>Właściciel zakładu (firma):</td><td><b>").Append(E(draft.OwnerName ?? companyName)).Append("</b></td></tr>")
            .Append("<tr><td>Data sporządzenia spisu:</td><td><b>").Append(E(date)).Append("</b></td></tr>")
            .Append("<tr><td>Okazja:</td><td>").Append(E(KpirInventoryReasons.Label(draft.Reason))).Append("</td></tr>");
        if (!string.IsNullOrWhiteSpace(draft.Participants)) html.Append("<tr><td>Spis sporządzili:</td><td>").Append(E(draft.Participants)).Append("</td></tr>");
        html.Append("</table><p></p><table><thead><tr><th>Lp.</th><th>Rodzaj składnika</th><th>Szczegółowe określenie składnika</th><th>J.m.</th>")
            .Append("<th>Ilość</th><th>Cena (zł)</th><th>Wartość (zł)</th><th>Uwagi</th></tr></thead><tbody>");
        for (var i = 0; i < items.Length; i++)
        {
            var item = items[i];
            var remarks = new List<string>();
            if (item.IsForeign) remarks.Add("towar obcy — własność: " + (item.ForeignOwner ?? "?"));
            if (item.OriginalUnitPrice is { } original) remarks.Add("cena zakupu (koszt wytworzenia): " + A(original));
            if (!string.IsNullOrWhiteSpace(item.Notes)) remarks.Add(item.Notes!);
            html.Append("<tr><td class=\"n\">").Append(i + 1).Append("</td><td>").Append(E(KpirInventoryKinds.Label(item.Kind))).Append("</td><td>").Append(E(item.Name))
                .Append("</td><td>").Append(E(item.Unit)).Append("</td><td class=\"n\">").Append(Q(item.Quantity)).Append("</td><td class=\"n\">")
                .Append(item.IsForeign ? "" : A(item.UnitPrice)).Append("</td><td class=\"n\">").Append(A(item.Value)).Append("</td><td>")
                .Append(E(string.Join("; ", remarks))).Append("</td></tr>");
        }
        html.Append("</tbody><tfoot><tr class=\"sum\"><td colspan=\"6\">Wartość pozycji</td><td class=\"n\">").Append(A(draft.ItemsValue)).Append("</td><td></td></tr>");
        if (draft.Reduction22p is { } r1 && r1 != 0)
            html.Append("<tr><td colspan=\"6\">Pomniejszenie (art. 22p ustawy o podatku dochodowym od osób fizycznych)</td><td class=\"n\">").Append(A(r1)).Append("</td><td></td></tr>");
        if (draft.ReductionUnpaid is { } r2 && r2 != 0)
            html.Append("<tr><td colspan=\"6\">Pomniejszenie o koszty nieuregulowane (art. 22 ust. 4a–4b)</td><td class=\"n\">").Append(A(r2)).Append("</td><td></td></tr>");
        html.Append("<tr class=\"sum\"><td colspan=\"6\">Łączna wartość spisu z natury</td><td class=\"n\">").Append(A(draft.Total)).Append("</td><td></td></tr></tfoot></table>");
        html.Append("<p><b>Spis zakończono na pozycji ").Append(items.Length).Append(".</b></p>");
        if (!string.IsNullOrWhiteSpace(draft.Notes)) html.Append("<p>Uwagi: ").Append(E(draft.Notes)).Append("</p>");
        html.Append(signatures);
        if (draft.Date is { } r) html.Append("<p style=\"font-size:8pt;color:#666\">").Append(E(KpirInventoryRules.Regulation(r))).Append(". Wydruk z programu VATowiec.</p>");
        return html.Append("</body></html>").ToString();
    }

    // Plik w Dokumenty\[Firma]\Raporty\Spisy z natury — nazwa z daty spisu; istniejący plik tej daty jest zastępowany.
    public static async Task<string> Save(KpirInventoryDraft draft, string companyName)
    {
        var folder = Directory.CreateDirectory(Path.Combine(ReportFolders.Reports(companyName), FolderName)).FullName;
        var path = Path.Combine(folder, $"Spis_z_natury_{draft.Date:yyyy-MM-dd}.html");
        await File.WriteAllTextAsync(path, Html(draft, companyName), new UTF8Encoding(true));
        return path;
    }
}
