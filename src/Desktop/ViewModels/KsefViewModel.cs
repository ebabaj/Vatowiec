using System.Collections.ObjectModel;
using System.ComponentModel;
using System.Globalization;
using System.Runtime.CompilerServices;
using System.Text;
using System.Text.Json;
using Vatowiec.Desktop.Services;
using Vatowiec.SharedContracts;

namespace Vatowiec.Desktop.ViewModels;

// Wiersz skrzynki KSeF: faktura (komórki wspólnej tabeli) i zaznaczenie do „Dodaj do dokumentów”.
public sealed class KsefInvoiceRow(KsefInvoiceItem item) : EditorRow
{
    private bool selected;
    private string? action;
    public KsefInvoiceItem Item { get; } = item;
    public bool Selected { get => selected; set => Set(ref selected, value); }
    public bool InDocuments => Item.DocumentId is not null;
    public string Name => Item.InvoiceNumber ?? Item.KsefNumber;
    public string State => action is { } a ? KsefText.Action(a) : InDocuments ? "w dokumentach" : "brak w dokumentach";
    public void Planned(string? value) { action = value; Notify(nameof(State)); }
}

// ADR-055: DOKUMENTY → Faktury z KSeF. Skrzynkę wypełnia usługa Operations (co ustawioną liczbę minut albo
// „Pobierz teraz”); tu przegląd, podgląd oryginału i świadome „Dodaj do dokumentów”. ADR-057 krok 5: wspólna
// tabela — miesiąc według daty wystawienia albo wpływu do KSeF, sortowanie i autofiltr, porcje przy przewijaniu.
public sealed class KsefViewModel(IVatowiecApiClient api, Guid companyId, bool canImport, Func<Func<Task>, Task> run, Action<string> report,
    string? dateKind = null, Action<string>? dateKindChosen = null, Func<TableSort[]>? sort = null, Func<TableFilter[]>? filters = null, Func<bool>? refuseChange = null,
    Action? sessionLost = null)
    : INotifyPropertyChanged, ICountedTable
{
    public static readonly TimeSpan PollInterval = TimeSpan.FromSeconds(3);
    public static readonly TextChoice[] Roles = [new("Buyer", "Koszty"), new("Seller", "Sprzedaż")];
    // Metadane KSeF nie mają daty operacji — dzielimy według daty wystawienia albo wpływu do KSeF.
    public static readonly string[] DateKinds = [TablePeriods.Issue, TablePeriods.Received];
    public const int Chunk = MainViewModel.TableChunk;
    private TextChoice role = Roles[0];
    private KsefInvoiceRow? current;
    private KsefDownloadItem? download;
    private KsefDocumentsPreview? preview;
    private TablePeriodState? period;
    private string xml = "";
    private string? loadedKey;
    private bool closed, polling, hasMore;

    public event PropertyChangedEventHandler? PropertyChanged;
    public bool CanImport { get; } = canImport;
    public TablePeriodState Period => period ??= new TablePeriodState(DateKinds, dateKind, Show, k => dateKindChosen?.Invoke(k));
    private RefusedChoice? choices;
    private RefusedChoice Choices => choices ??= new(refuseChange, name => Changed(name));
    public TextChoice Role { get => Choices.Shown(role); set { if (value is null || value.Code == role.Code) return; if (Choices.Refuses(value)) return; role = value; Changed(); _ = Show(); } }
    public ObservableCollection<KsefInvoiceRow> Rows { get; } = [];
    // Wiersz wskazany w tabeli — dla „Oryginał XML”.
    public KsefInvoiceRow? Current
    {
        get => current;
        set
        {
            if (value is not null && Linked?.Holds(value.Item.DocumentId, () => Current = Rows.FirstOrDefault(x => x.Item.Id == value.Item.Id)) == true)
            { _ = LinkedDocumentViewModel.Later(() => Changed(nameof(Current))); return; }
            // Oryginał XML zajmuje miejsce szczegółów — dotyczy wiersza, przy którym go otwarto.
            if (value is not null && value.Item.Id != current?.Item.Id && HasXml) { xml = ""; Changed(nameof(Xml)); Changed(nameof(HasXml)); Changed(nameof(ShowsDocument)); }
            current = value; Changed(); Changed(nameof(CanShowXml)); PdfChanged(); Follow();
        }
    }
    // ADR-092 krok 6: pod listą dokument utworzony z faktury; faktura spoza dokumentów ma tylko opis.
    public LinkedDocumentViewModel? Linked { get; init; }
    public int? DocumentToOpen => current?.Item.DocumentId;
    // ADR-092 §11.28: „Poprzedni / Następny dokument” — faktury bez dokumentu są pomijane.
    public DocumentListSource DocumentList => new(() => Rows.Select(x => x.Item.DocumentId),
        id => { if (current?.Item.DocumentId != id && Rows.FirstOrDefault(x => x.Item.DocumentId == id) is { } row) Current = row; }, () => hasMore, LoadMore);
    public bool ShowsDocument => !HasXml;
    private void Follow() => Linked?.Follow(current, DocumentToOpen, $"{role.Code}|{Period.Value}", current?.Name ?? "", current is { } row ? Describe(row.Item) : "");
    private static string Describe(KsefInvoiceItem x) => string.Join(Environment.NewLine, new[]
    {
        "Tej faktury nie ma jeszcze w dokumentach. Zaznacz ją i wybierz „Dodaj do dokumentów”.",
        $"Numer KSeF: {x.KsefNumber}" + (x.IssueDate is { } date ? $"  ·  data wystawienia {DocumentText.Date(date, "")}" : ""),
        x.SellerName is null && x.SellerNip is null ? null : "Sprzedawca: " + string.Join(", NIP ", new[] { x.SellerName, x.SellerNip }.OfType<string>()),
        x.BuyerName is null && x.BuyerId is null ? null : "Nabywca: " + string.Join(", ", new[] { x.BuyerName, x.BuyerId }.OfType<string>()),
        x.GrossAmount is null ? null : $"Wartość netto {DocumentText.Amount(x.NetAmount ?? 0)}  ·  kwota VAT {DocumentText.Amount(x.VatAmount ?? 0)}  ·  wartość brutto {DocumentText.Amount(x.GrossAmount ?? 0)} {x.Currency}"
    }.OfType<string>());

    // ADR-055 §11: faktury, które mają już swój dokument, ale skrzynka go nie wskazuje (np. dokument z FakturaXL albo wpisany ręcznie, ujęty w ewidencji).
    private KsefPending pending = new(0, 0);
    private KsefLinkRow[] unclear = [];
    public Func<string, Task<bool>>? Confirm { get; init; }
    public Func<string, string[], Task<int?>>? Choose { get; init; }
    public Action<KsefPending>? PendingRead { get; init; }
    public bool CanLink => CanImport && pending.Known > 0;
    public string LinkStatus => pending.Known == 0 ? "" : $"Faktury, które są już w dokumentach, ale bez powiązania (sprzedaż i koszty, wszystkie miesiące): {pending.Known}. Wybierz „Powiąż z dokumentami”.";
    public bool HasUnclear => unclear.Length > 0;
    public string UnclearText => "Do sprawdzenia — tych faktur program nie powiązał:" + string.Concat(unclear.Select(x => $"{Environment.NewLine}{x.Number ?? x.KsefNumber}: {x.Problem}"));

    private async Task ReadPending()
    {
        try { pending = await api.KsefPending(companyId); PendingRead?.Invoke(pending); }
        catch (Exception ex) when (ex is ApiException { StatusCode: not 401 } or HttpRequestException or JsonException or OperationCanceledException) { /* Zostaje poprzednia liczba. */ }
    }

    public Task Link() => !CanLink ? Task.CompletedTask : run(async () =>
    {
        var found = (await api.PreviewKsefLinks(companyId)).Rows;
        unclear = [.. found.Where(x => x.Problem is not null)];
        KsefLinkRow[] ready = [.. found.Where(x => x.Problem is null)];
        ChangedAll();
        if (ready.Length == 0) { report("Żadnej faktury program nie powiąże sam — powody są pod listą."); return; }
        if (Confirm is null || !await Confirm(LinkQuestion(ready))) return;
        var linked = 0; var skipped = new List<KsefLinkRow>();
        foreach (var part in ready.Chunk(KsefLinkRequest.MaxNumbers))
        {
            var result = await api.LinkKsefDocuments(companyId, new([.. part.Select(x => new KsefLinkItem(x.InvoiceId, x.DocumentId, x.Agreement))]));
            linked += result.Linked; skipped.AddRange(result.Rows);
        }
        var left = unclear.Concat(skipped).ToArray();
        await ReadInvoices(0);
        unclear = left;
        report($"Powiązano faktury z KSeF z dokumentami: {linked}." + (left.Length > 0 ? $" Do sprawdzenia: {left.Length} — powody są pod listą." : ""));
        ChangedAll();
    });

    // Zgoda dotyczy dokładnie tych dokumentów: numery wymienione, dopóki lista jest czytelna.
    private static string LinkQuestion(KsefLinkRow[] ready)
    {
        KsefLinkRow[] adds = [.. ready.Where(x => x.AddsNumber)];
        var text = new List<string>();
        if (ready.Length > adds.Length) text.Add($"Mają ten sam numer KSeF i zostaną tylko powiązane: {ready.Length - adds.Length}.");
        if (adds.Length > 0)
        {
            text.Add($"Dostaną numer KSeF (ten sam wystawca albo sprzedawca, numer, data i kwota): {adds.Length}");
            text.AddRange(adds.Take(15).Select(x => $"• {x.Number}{(x.Counterparty is { } name ? $" — {name}" : "")}{(x.MissingAuthor ? " (bez wystawcy)" : "")}"));
            if (adds.Length > 15) text.Add($"… i {adds.Length - 15} kolejnych");
        }
        // Dokument wpisany bez wystawcy: zgoda użytkownika potwierdza go; przy samofakturowaniu wystawia nabywca, więc pole zostaje puste.
        if (adds.Count(x => x.AddsAuthor) is > 0 and var authors) text.Add($"Dokumenty bez wystawcy, które dostaną go według faktury w KSeF (sprzedawca): {authors}.");
        if (adds.Count(x => x is { MissingAuthor: true, AddsAuthor: false }) is > 0 and var open)
            text.Add($"Dokumenty, w których wystawca zostanie pusty — KSeF nie rozstrzyga, czy to samofakturowanie: {open}. Uzupełnij go w dokumencie.");
        text.AddRange(adds.SelectMany(x => x.Questions).Distinct());
        text.Add("Pozostała treść dokumentów się nie zmieni. Powiązać?");
        return string.Join(Environment.NewLine, text);
    }

    // Liczby przy miesiącach: faktury niedodane do dokumentów, według wybranej roli i rodzaju daty.
    private MonthCounter? months;
    private MonthCounter Months => months ??= new(() => Period, (from, to) => api.KsefInvoiceMonths(companyId, new(role.Code!, new(Period.Value.DateKind, from, to))), () => Changed(nameof(MonthCounts)));
    public DocumentMonthCount[] MonthCounts => Months.Items;
    public Task MonthCounting => Months.Counting;

    // Powrót z dokumentu otwartego ze skrzynki: ten sam okres, wiersz i ptaszki.
    public async Task Refresh()
    {
        closed = false;
        var ticked = Rows.Where(x => x.Selected).Select(x => x.Item.Id).ToHashSet();
        var (shown, count) = (current?.Item.Id, Rows.Count);
        await Load();
        await LoadUpTo(count);
        if (current is null && Rows.FirstOrDefault(x => x.Item.Id == shown) is { } same) Current = same;
        foreach (var row in Rows) if (ticked.Contains(row.Item.Id)) row.Selected = true;
    }
    // Lista ma po powrocie tyle wierszy co przedtem, więc wiersz z dalszej porcji nadal da się zaznaczyć. Nieudany odczyt przerywa.
    private async Task LoadUpTo(int count) { for (var before = -1; hasMore && Rows.Count < count && Rows.Count > before;) { before = Rows.Count; await LoadMore(); } }
    public bool CanShowXml => current != null;
    // ADR-064: wizualizacja według zaznaczenia; bez zaznaczonych — wskazany wiersz.
    public const int MaxPdf = 20;
    public IReadOnlyList<KsefInvoiceRow> PdfTargets => Rows.Where(x => x.Selected).ToList() is { Count: > 0 } marked ? marked : current is { } c ? [c] : [];
    public bool CanShowPdf => PdfTargets.Count is > 0 and <= MaxPdf;
    public string PdfLabel => PdfTargets.Count is > 1 and var n ? $"Wizualizacja PDF ({n})" : "Wizualizacja PDF";
    private void PdfChanged() { Changed(nameof(CanShowPdf)); Changed(nameof(PdfLabel)); }
    public bool HasMore => hasMore;
    public bool IsDownloading => download?.Status is "Requested" or "Running";
    public bool CanDownload => CanImport && !IsDownloading;
    public bool CanAdd => CanImport && Rows.Any(x => x.Selected);
    public string DownloadStatus => download is not { } d ? "Brak pobrań z KSeF." : d.Status switch
    {
        "Requested" => "Zlecono pobranie — usługa Operations zacznie w ciągu kilku sekund…",
        "Running" => "Trwa pobieranie z KSeF…",
        "Failed" => $"Ostatnie pobranie {When(d.FinishedAtUtc)} nieudane: {d.ErrorText}",
        _ => $"Ostatnie pobranie {When(d.FinishedAtUtc)}: nowych faktur sprzedaży {d.SalesCount ?? 0}, kosztów {d.CostsCount ?? 0}."
    };
    // ADR-079 §10: pod tabelą tylko brak faktur; liczba faktur — na pasku stanu okna.
    public string ListStatus => Rows.Count == 0 ? $"Brak faktur w skrzynce ({Period.Label})."
        : Rows.Where(x => x.Item.HashMatches == false).Select(x => x.Name).ToList() is { Count: > 0 } changed
            ? $"⚠ Plik ma inny skrót niż podany przez KSeF: {string.Join(", ", changed.Take(5))}{(changed.Count > 5 ? "…" : "")}. Porównaj te faktury z Aplikacją Podatnika KSeF." : "";
    private TableCountResponse? count;
    public string CountText => TableCounts.Text("Faktury", count, Rows.Count, hasMore) +
        (Rows.Count(x => x.Selected) is > 0 and var marked ? $" · zaznaczone: {marked}" : "");
    public string CountHint => TableCounts.Hint($"Faktury ({role.Label.ToLowerInvariant()})", $"w okresie {Period.Label}", "autofiltr", count, hasMore) +
        (Rows.Count == 0 ? "" : $"{Environment.NewLine}Wczytane: w dokumentach {Rows.Count(x => x.InDocuments)}, brak w dokumentach {Rows.Count(x => !x.InDocuments)}");
    public bool HasPreview => preview != null;
    public string PreviewText => preview is not { } p ? "" : string.Join(Environment.NewLine, new[]
    {
        $"Nowe dokumenty: {p.Count("New")} · zastąpi treść dokumentu: {p.Count("Replace")}" + (p.Count("Skip") > 0 ? $" · pominięte: {p.Count("Skip")}" : ""),
        ImportQuestions.Note(p.Rows.Count(x => x.Question is not null)),
        $"Nowi kontrahenci: {p.NewContractors}; adresy do dopisania (z datą „obowiązuje od”): {p.Addresses}"
    }.Where(x => x.Length > 0).Concat(p.Warnings.Select(w => "Uwaga: " + w)).Concat(p.Rows.Where(x => x.Attention != null).Select(x => $"{x.Number} — zapisze się z oznaczeniem „Wymaga uwagi”: {x.Attention}"))
        .Concat(p.Rows.Where(x => x.Question != null).Select(x => $"{x.Number}: {x.Question!.Text}")).Concat(p.Rows.Where(x => x.Problem != null).Select(x => $"{x.Number}: {x.Problem}")));
    public string Xml => xml;
    public bool HasXml => xml.Length > 0;

    public Task Load() => run(async () =>
    {
        await ReadDownload();
        await ReadInvoices(0);
        ChangedAll();
        if (IsDownloading && !polling) _ = Poll();
    });

    // Okno zamknięte albo z inną firmą — czekający odczyt listy przestaje czekać (LatestRead).
    public Func<bool>? Abandoned { get; init; }
    private LatestRead? latest;
    public Task Show() => (latest ??= new(run, () => JsonSerializer.Serialize(Request()), async () => { await ReadInvoices(0); ChangedAll(); }, Abandoned)).Run();
    public Task LoadMore() => hasMore ? run(async () => { await ReadInvoices(Rows.Count); ChangedAll(); }) : Task.CompletedTask;

    private async Task ReadDownload() => download = (await api.KsefDownloads(companyId)).FirstOrDefault();

    public KsefInvoiceSearchRequest Request(TableFilter[]? others = null, bool forValues = false)
    {
        var columnFilters = forValues ? others : filters?.Invoke();
        var order = sort?.Invoke();
        return new(role.Code!, Period.Value, Sort: order is { Length: > 0 } ? order : null, Filters: columnFilters is { Length: > 0 } ? columnFilters : null);
    }

    public Task<TableColumnValuesResponse> ColumnValues(string column, string? search, TableFilter[] others) =>
        api.KsefColumnValues(companyId, new(Request(others, true), column, search));

    private readonly TableChunks<KsefInvoiceItem> chunks = new(x => x.Id);
    public bool IsShifted => chunks.Shifted;
    public Task<bool> IsCurrent() => chunks.IsCurrent(Rows.Select(x => x.Item));

    private async Task ReadInvoices(int start)
    {
        var request = Request();
        var key = JsonSerializer.Serialize(request);
        if (key != loadedKey || start != Rows.Count) start = 0;
        Task<KsefInvoiceItem[]> Page(int offset, int limit) => api.SearchKsefInvoices(companyId, request with { Offset = offset, Limit = limit });
        var next = chunks.Accept(await Page(TableChunks.Offset(start), Chunk + 1), start, Rows.Select(x => x.Item), Page);
        if (start == 0) count = await TableCounts.Read(() => api.CountKsefInvoices(companyId, request with { Offset = 0, Limit = 1 }));
        var shown = current?.Item.Id;
        if (start == 0) { await ReadPending(); Rows.Clear(); current = null; preview = null; xml = ""; unclear = []; }
        foreach (var item in next)
        {
            var row = new KsefInvoiceRow(item);
            row.PropertyChanged += (_, e) =>
            {
                if (e.PropertyName != nameof(KsefInvoiceRow.Selected)) return;
                preview = null; Changed(nameof(CanAdd)); Changed(nameof(HasPreview)); Changed(nameof(CountText)); PdfChanged();
            };
            Rows.Add(row);
        }
        hasMore = chunks.More; loadedKey = key;
        if (start > 0) return;
        current = Rows.FirstOrDefault(x => x.Item.Id == shown);
        Follow(); Linked?.Refresh();
        Months.Count();
    }

    public Task RequestDownload() => !CanDownload ? Task.CompletedTask : run(async () =>
    {
        download = await api.RequestKsefDownload(companyId);
        report("Zlecono pobranie faktur z KSeF. Lista odświeży się po zakończeniu.");
        ChangedAll();
        if (!polling) _ = Poll();
    });

    // Postęp pobierania bez blokowania ekranu; po zakończeniu — odświeżenie listy. Błędy odświeżania — BackgroundPolling.
    private async Task Poll()
    {
        polling = true;
        try
        {
            await BackgroundPolling.Run(() => closed, () => IsDownloading, PollInterval, async () =>
            {
                await ReadDownload();
                if (!IsDownloading) await ReadInvoices(0);
                ChangedAll();
            }, report, "pobieranie z KSeF", sessionLost);
        }
        finally { polling = false; ChangedAll(); }
    }

    // Zaznacza wczytane wiersze, których nie ma w dokumentach (kolejne porcje — po przewinięciu).
    public void SelectMissing()
    {
        foreach (var row in Rows) row.Selected = !row.InDocuments;
        ChangedAll();
    }

    private KsefDocumentsRequest Selected() => new([.. Rows.Where(x => x.Selected).Select(x => x.Item.Id)]);

    public Task Preview() => !CanAdd ? Task.CompletedTask : run(async () =>
    {
        preview = await api.PreviewKsefDocuments(companyId, Selected());
        foreach (var row in Rows) row.Planned(preview.Rows.FirstOrDefault(x => x.InvoiceId == row.Item.Id)?.Action);
        ChangedAll();
    });

    public Task Add() => !CanAdd ? Task.CompletedTask : run(async () =>
    {
        // Podgląd od nowa: zgoda dotyczy bieżącego stanu dokumentów.
        ImportReplacement[] found = [.. (await api.PreviewKsefDocuments(companyId, Selected())).Rows.Where(x => x.Question is not null)
            .Select(x => new ImportReplacement(x.Number, x.Counterparty, x.Question!))];
        if (await ImportQuestions.Ask(found, "z KSeF", Choose) is not { } agreements) { report("Nie dodano faktur do dokumentów — nic się nie zmieniło."); return; }
        var result = await api.AddKsefDocuments(companyId, Selected() with { Agreements = agreements });
        var attention = result.Rows.Where(x => x.Attention != null).Select(x => x.Number ?? x.KsefNumber).ToList();
        var problems = result.Rows.Where(x => x.Problem != null).Select(x => $"{x.Number}: {x.Problem}").ToList();
        report($"Dodano do dokumentów: nowe {result.Created}, zastąpione {result.Replaced}" +
            (result.Rows.Count(x => x.Action is "Edited" or "Present") is > 0 and var kept ? $", zostawione bez zmian {kept}" : "") +
            (problems.Count > 0 ? ". Pominięte: " + string.Join("; ", problems) : ".") +
            (CanLink && result.Rows.Any(x => x.Action is "Edited" or "Present") ? " Sam numer KSeF, bez zmiany treści, dopisze „Powiąż z dokumentami”." : "") +
            (attention.Count > 0 ? $" Wymagają uwagi ({attention.Count}): {string.Join(", ", attention.Take(5))}{(attention.Count > 5 ? "…" : "")} — otwórz je w Dokumentach (znak ⚠) i popraw." : ""));
        await ReadInvoices(0);
        ChangedAll();
    });

    public Task ShowXml(KsefInvoiceRow? row = null) => (row ?? current) is not { } target ? Task.CompletedTask : run(async () =>
    {
        xml = Encoding.UTF8.GetString(await api.KsefInvoiceXml(companyId, target.Item.Id));
        ChangedAll();
    });

    public void HideXml() { xml = ""; ChangedAll(); }

    // ADR-064: wizualizacja PDF (generator MF na serwerze) zaznaczonych faktur — każda w osobnym pliku w katalogu
    // tymczasowym tego uruchomienia programu (DocumentTempFiles — sprzątanie razem z danymi firmy), otwieranym
    // domyślnym programem PDF. Błąd jednej faktury nie zatrzymuje pozostałych.
    public Task ShowPdf(Func<string, Task> open) => PdfTargets is not { Count: > 0 and <= MaxPdf } targets ? Task.CompletedTask : run(async () =>
    {
        var problems = new List<string>();
        foreach (var target in targets)
        {
            try { await open(await DocumentTempFiles.Write(target.Item.KsefNumber, await api.KsefInvoicePdf(companyId, target.Item.Id), company: companyId)); }
            catch (ApiException ex) when (ex.StatusCode is not (401 or 403)) { problems.Add($"{target.Name}: {ex.Message}"); }
        }
        if (problems.Count > 0) report("Nie utworzono wizualizacji: " + string.Join("; ", problems));
        else if (targets.Count > 1) report($"Otwarto wizualizacje PDF: {targets.Count}.");
    });

    public void Close() => closed = true;

    private static string When(DateTimeOffset? value) => value?.ToLocalTime().ToString("yyyy-MM-dd HH:mm", CultureInfo.GetCultureInfo("pl-PL")) ?? "—";
    private void Changed([CallerMemberName] string? name = null) => PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(name));
    private void ChangedAll() => Changed(string.Empty);
}
