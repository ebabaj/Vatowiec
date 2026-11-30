using System.ComponentModel;
using System.Globalization;
using System.Runtime.CompilerServices;
using System.Text;
using Vatowiec.Desktop.Services;
using Vatowiec.SharedContracts;

namespace Vatowiec.Desktop.ViewModels;

public sealed class KsefInvoiceRow(KsefInvoiceItem item) : EditorRow
{
    private bool selected;
    private string? action;
    public KsefInvoiceItem Item { get; } = item;
    public bool Selected { get => selected; set => Set(ref selected, value); }
    public bool InDocuments => Item.DocumentId is not null;
    public string Text
    {
        get
        {
            var pl = CultureInfo.GetCultureInfo("pl-PL");
            var party = Item.Role == "Seller" ? $"{Item.BuyerName} ({Item.BuyerId})" : $"{Item.SellerName} (NIP {Item.SellerNip})";
            var date = Item.Role == "Seller" ? Item.IssueDate?.ToString("yyyy-MM-dd", pl) : Item.AcquisitionAtUtc?.ToLocalTime().ToString("yyyy-MM-dd", pl);
            return $"{Item.InvoiceNumber} · {party} · {date} · {Item.GrossAmount?.ToString("#,##0.00", pl)} {Item.Currency} · {Item.InvoiceType} · KSeF {Item.KsefNumber}";
        }
    }
    public string State => action is { } a ? KsefText.Action(a) : InDocuments ? "w dokumentach" : "brak w dokumentach";
    public void Planned(string? value) { action = value; Notify(nameof(State)); }
}

// ADR-055: DOKUMENTY → Faktury z KSeF. Skrzynkę wypełnia usługa Operations (co ustawioną liczbę minut albo
// „Pobierz teraz”); tu przegląd miesiąca, podgląd oryginału i świadome „Dodaj do dokumentów”.
public sealed class KsefViewModel(IVatowiecApiClient api, Guid companyId, bool canImport, Func<Func<Task>, Task> run, Action<string> report)
    : INotifyPropertyChanged
{
    public static readonly TimeSpan PollInterval = TimeSpan.FromSeconds(3);
    public static readonly TextChoice[] Roles = [new("Buyer", "Koszty (data otrzymania)"), new("Seller", "Sprzedaż (data wystawienia)")];
    private string month = DateTime.Today.ToString("yyyy-MM", CultureInfo.InvariantCulture);
    private TextChoice role = Roles[0];
    private KsefInvoiceRow[] rows = [];
    private KsefDownloadItem? download;
    private KsefDocumentsPreview? preview;
    private string xml = "";
    private bool closed, polling;

    public event PropertyChangedEventHandler? PropertyChanged;
    public bool CanImport { get; } = canImport;
    public string Month { get => month; set { month = value; Changed(); } }
    public TextChoice Role { get => role; set { role = value ?? Roles[0]; Changed(); } }
    public KsefInvoiceRow[] Rows => rows;
    public bool IsDownloading => download?.Status is "Requested" or "Running";
    public bool CanDownload => CanImport && !IsDownloading;
    public bool CanAdd => CanImport && rows.Any(x => x.Selected);
    public string DownloadStatus => download is not { } d ? "Brak pobrań z KSeF." : d.Status switch
    {
        "Requested" => "Zlecono pobranie — usługa Operations zacznie w ciągu kilku sekund…",
        "Running" => "Trwa pobieranie z KSeF…",
        "Failed" => $"Ostatnie pobranie {When(d.FinishedAtUtc)} nieudane: {d.ErrorText}",
        _ => $"Ostatnie pobranie {When(d.FinishedAtUtc)}: nowych faktur sprzedaży {d.SalesCount ?? 0}, kosztów {d.CostsCount ?? 0}."
    };
    public string ListStatus => rows.Length == 0 ? "Brak faktur w skrzynce dla wybranego miesiąca."
        : $"Faktur: {rows.Length} · w dokumentach: {rows.Count(x => x.InDocuments)} · brak w dokumentach: {rows.Count(x => !x.InDocuments)}";
    public bool HasPreview => preview != null;
    public string PreviewText => preview is not { } p ? "" : string.Join(Environment.NewLine, new[]
    {
        $"Nowe dokumenty: {p.Count("New")} · zastąpi treść dokumentu: {p.Count("Replace")} · poprawione ręcznie w Vatowcu (zostają): {p.Count("Edited")}" +
            (p.Count("Skip") > 0 ? $" · pominięte: {p.Count("Skip")}" : ""),
        $"Nowi kontrahenci: {p.NewContractors}; adresy do dopisania (z datą „obowiązuje od”): {p.Addresses}"
    }.Concat(p.Warnings.Select(w => "Uwaga: " + w)).Concat(p.Rows.Where(x => x.Problem != null).Select(x => $"{x.Number}: {x.Problem}")));
    public string Xml => xml;
    public bool HasXml => xml.Length > 0;

    private int? ParsedPeriod() => DateTime.TryParseExact(month.Trim(), "yyyy-MM", CultureInfo.InvariantCulture, DateTimeStyles.None, out var d) ? d.Year * 100 + d.Month : null;

    public Task Load() => run(async () =>
    {
        await ReadDownload();
        await ReadInvoices();
        ChangedAll();
        if (IsDownloading && !polling) _ = Poll();
    });

    public Task Show() => run(async () => { await ReadInvoices(); ChangedAll(); });

    private async Task ReadDownload() => download = (await api.KsefDownloads(companyId)).FirstOrDefault();

    private async Task ReadInvoices()
    {
        if (ParsedPeriod() is not { } period) throw new ArgumentException("Podaj miesiąc w postaci RRRR-MM, np. 2026-11.");
        rows = [.. (await api.KsefInvoices(companyId, period, role.Code!)).Select(x => new KsefInvoiceRow(x))];
        foreach (var row in rows) row.PropertyChanged += (_, e) => { if (e.PropertyName == nameof(KsefInvoiceRow.Selected)) { preview = null; Changed(nameof(CanAdd)); Changed(nameof(HasPreview)); } };
        preview = null; xml = "";
    }

    public Task RequestDownload() => !CanDownload ? Task.CompletedTask : run(async () =>
    {
        download = await api.RequestKsefDownload(companyId);
        report("Zlecono pobranie faktur z KSeF. Lista odświeży się po zakończeniu.");
        ChangedAll();
        if (!polling) _ = Poll();
    });

    // Postęp pobierania bez blokowania ekranu; po zakończeniu — odświeżenie listy.
    private async Task Poll()
    {
        polling = true;
        try
        {
            while (!closed && IsDownloading)
            {
                await Task.Delay(PollInterval);
                if (closed) break;
                await ReadDownload();
                if (!IsDownloading) await ReadInvoices();
                ChangedAll();
            }
        }
        catch (ApiException) { }
        catch (HttpRequestException) { }
        catch (ArgumentException) { }
        finally { polling = false; }
    }

    public void SelectMissing()
    {
        foreach (var row in rows) row.Selected = !row.InDocuments;
        ChangedAll();
    }

    private KsefDocumentsRequest Selected() => new([.. rows.Where(x => x.Selected).Select(x => x.Item.Id)]);

    public Task Preview() => !CanAdd ? Task.CompletedTask : run(async () =>
    {
        preview = await api.PreviewKsefDocuments(companyId, Selected());
        foreach (var row in rows) row.Planned(preview.Rows.FirstOrDefault(x => x.InvoiceId == row.Item.Id)?.Action);
        ChangedAll();
    });

    public Task Add() => !CanAdd ? Task.CompletedTask : run(async () =>
    {
        var result = await api.AddKsefDocuments(companyId, Selected());
        var problems = result.Rows.Where(x => x.Problem != null).Select(x => $"{x.Number}: {x.Problem}").ToList();
        report($"Dodano do dokumentów: nowe {result.Created}, zastąpione {result.Replaced}" +
            (result.Rows.Count(x => x.Action == "Edited") is > 0 and var edited ? $", poprawione ręcznie (bez zmian) {edited}" : "") +
            (problems.Count > 0 ? ". Pominięte: " + string.Join("; ", problems) : "."));
        await ReadInvoices();
        ChangedAll();
    });

    public Task ShowXml(KsefInvoiceRow row) => run(async () =>
    {
        xml = Encoding.UTF8.GetString(await api.KsefInvoiceXml(companyId, row.Item.Id));
        ChangedAll();
    });

    public void HideXml() { xml = ""; ChangedAll(); }

    public void Close() => closed = true;

    private static string When(DateTimeOffset? value) => value?.ToLocalTime().ToString("yyyy-MM-dd HH:mm", CultureInfo.GetCultureInfo("pl-PL")) ?? "—";
    private void Changed([CallerMemberName] string? name = null) => PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(name));
    private void ChangedAll() => Changed(string.Empty);
}
