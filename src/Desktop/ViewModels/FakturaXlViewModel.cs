using System.ComponentModel;
using System.Globalization;
using System.Runtime.CompilerServices;
using Vatowiec.Desktop.Services;
using Vatowiec.SharedContracts;

namespace Vatowiec.Desktop.ViewModels;

public sealed record FakturaXlRow(FakturaXlPreviewRow Row)
{
    public string Text => $"{(Row.IsCost ? "Koszt" : "Przychód")} · {Row.Number} · {Row.Counterparty} · {Row.Date:yyyy-MM-dd} · " +
        $"{Row.Gross?.ToString("#,##0.00", CultureInfo.GetCultureInfo("pl-PL"))} {Row.Currency} — {FakturaXlText.Action(Row.Action)}" +
        (Row.Problem is { } p ? $" ({p})" : "") + (Row.Question is { } q ? $" ({q.Text})" : "");
}

// Faktura z KSeF czekająca w FakturaXL na dodanie do kosztów; rodzaj kosztu KPiR wybierany przy każdej.
public sealed class FakturaXlKsefRow(FakturaXlKsefInvoice invoice) : EditorRow
{
    public static readonly TextChoice[] KpirKinds = [new("1", "Pozostałe wydatki"), new("0", "Towary handlowe")];
    private TextChoice kpir = KpirKinds[0];
    private bool added;
    public FakturaXlKsefInvoice Invoice { get; } = invoice;
    public string Text => $"{Invoice.Number} · {Invoice.SellerName} (NIP {Invoice.SellerTaxId}) · {Invoice.IssueDate:yyyy-MM-dd} · " +
        $"{Invoice.Gross?.ToString("#,##0.00", CultureInfo.GetCultureInfo("pl-PL"))} {Invoice.Currency} · KSeF {Invoice.KsefNumber}";
    public TextChoice Kpir { get => kpir; set => Set(ref kpir, value ?? KpirKinds[0]); }
    public bool Added { get => added; set { Set(ref added, value); Notify(nameof(CanAdd)); } }
    public bool CanAdd => !added;
}

// ADR-053: DOKUMENTY → FakturaXL. Pobieranie miesiąca trwa w tle na serwerze (limity FakturaXL),
// ekran odświeża postęp co kilka sekund; potem podgląd i zapis. Obok — faktury z KSeF do dodania do kosztów.
public sealed class FakturaXlViewModel(IVatowiecApiClient api, Guid companyId, bool canImport, Func<Func<Task>, Task> run, Action<string> report,
    Action? sessionLost = null)
    : INotifyPropertyChanged
{
    public static readonly TimeSpan PollInterval = TimeSpan.FromSeconds(3);
    private string month = DateTime.Today.AddMonths(-1).ToString("yyyy-MM", CultureInfo.InvariantCulture);
    private bool receipts, closed, polling;
    private FakturaXlFetchItem? fetch;
    private FakturaXlPreview? preview;
    private FakturaXlRow[] rows = [];
    private FakturaXlKsefRow[] ksef = [];
    private string ksefStatus = "";

    public event PropertyChangedEventHandler? PropertyChanged;
    public Func<string, string[], Task<int?>>? Choose { get; init; }
    public bool CanImport { get; } = canImport;
    public string Month { get => month; set { month = value; Changed(); } }
    public bool IncludeReceipts { get => receipts; set { receipts = value; Changed(); } }
    public bool IsRunning => fetch?.Status == "Running";
    public bool CanFetch => CanImport && !IsRunning;
    public bool CanSave => CanImport && preview != null && fetch?.Status == "Ready" && preview.Rows.Any(x => x.Question is not null || x.Action is "New" or "Fill" or "Update" or "Account");
    public string FetchStatus => fetch is not { } f ? "" : f.Status switch
    {
        "Running" => f.Total == 0 ? "Pobieranie list dokumentów z FakturaXL…" : $"Pobieranie dokumentów: {f.Done} z {f.Total} (około sekundy na dokument)…",
        "Failed" => "Pobieranie przerwane: " + f.Error,
        "Saved" => "Zapisano w kartotece dokumentów.",
        _ => $"Pobrano {f.Total} dokumentów za {Period(f.Period)}."
    };
    public bool HasPreview => preview != null;
    public string PreviewText => preview is not { } p ? "" : string.Join(Environment.NewLine, new[]
    {
        $"Miesiąc {Period(p.Period)}: przychody {p.Sales}, koszty {p.Costs}",
        $"Nowe: {p.Count("New")} · do uzupełnienia (są bez pozycji): {p.Count("Fill")} · zmienione w FakturaXL: {p.Count("Update")}",
        $"Bez zmian: {p.Count("Same")} · dopisanie rachunku: {p.Count("Account")}" + (p.Count("Skip") > 0 ? $" · pominięte: {p.Count("Skip")}" : ""),
        ImportQuestions.Note(p.Rows.Count(x => x.Question is not null)),
        $"Nowi kontrahenci: {p.NewContractors}; adresy do dopisania (z datą „obowiązuje od”): {p.Addresses}",
    }.Where(x => x.Length > 0).Concat(p.Warnings.Select(w => "Uwaga: " + w)));
    public FakturaXlRow[] Rows => rows;
    public FakturaXlKsefRow[] Ksef => ksef;
    public string KsefStatus => ksefStatus;

    public Task Load() => run(async () =>
    {
        var fetches = await api.FakturaXlFetches(companyId);
        // Ostatnie pobranie przerwane (np. restart serwera) — pokazujemy to, zamiast udawać, że nic nie było.
        fetch = fetches.FirstOrDefault(x => x.Status is "Running" or "Ready") ?? fetches.FirstOrDefault(x => x == fetches[0] && x.Status == "Failed");
        if (fetch is { Status: "Ready" }) await ReadPreview();
        ChangedAll();
        if (IsRunning && !polling) _ = Poll();
    });

    private int? ParsedPeriod() => DateTime.TryParseExact(month.Trim(), "yyyy-MM", CultureInfo.InvariantCulture, DateTimeStyles.None, out var d) ? d.Year * 100 + d.Month : null;

    public Task Fetch() => !CanFetch ? Task.CompletedTask : run(async () =>
    {
        if (ParsedPeriod() is not { } period) throw new ArgumentException("Podaj miesiąc w postaci RRRR-MM, np. 2026-10.");
        preview = null; rows = [];
        fetch = await api.StartFakturaXlFetch(companyId, new FakturaXlFetchRequest(period, receipts));
        report($"Rozpoczęto pobieranie z FakturaXL za {Period(period)}. Może to potrwać kilka minut.");
        ChangedAll();
        if (!polling) _ = Poll();
    });

    private async Task ReadPreview()
    {
        preview = await api.FakturaXlPreview(companyId, fetch!.Id);
        rows = [.. preview.Rows.Select(x => new FakturaXlRow(x))];
    }

    // Odświeżanie postępu bez blokowania ekranu; po zakończeniu — podgląd. Błędy odświeżania — BackgroundPolling.
    private async Task Poll()
    {
        polling = true;
        try
        {
            await BackgroundPolling.Run(() => closed, () => IsRunning, PollInterval, async () =>
            {
                fetch = (await api.FakturaXlFetches(companyId)).FirstOrDefault(x => x.Id == fetch!.Id) ?? fetch;
                if (fetch?.Status == "Ready") await ReadPreview();
                ChangedAll();
            }, report, "pobieranie z FakturaXL", sessionLost);
        }
        finally { polling = false; ChangedAll(); }
    }

    public Task Refresh() => run(async () =>
    {
        if (fetch is null) return;
        fetch = (await api.FakturaXlFetches(companyId)).FirstOrDefault(x => x.Id == fetch.Id) ?? fetch;
        if (fetch.Status == "Ready") await ReadPreview();
        ChangedAll();
        if (IsRunning && !polling) _ = Poll(); // wznowienie odświeżania zatrzymanego po błędzie
    });

    public Task Save() => !CanSave ? Task.CompletedTask : run(async () =>
    {
        ImportReplacement[] found = [.. preview!.Rows.Where(x => x.Question is not null).Select(x => new ImportReplacement(x.Number, x.Counterparty, x.Question!))];
        if (await ImportQuestions.Ask(found, "z FakturaXL", Choose) is not { } agreements) { report("Nie zapisano dokumentów z FakturaXL — nic się nie zmieniło."); return; }
        var result = await api.SaveFakturaXlFetch(companyId, fetch!.Id, agreements);
        report($"Zapisano dokumenty z FakturaXL: nowe {result.DocumentsCreated}, uzupełnione i zaktualizowane {result.DocumentsCompleted}, " +
            $"nowi kontrahenci {result.ContractorsCreated}." + (found.Length > 0 && agreements.Length == 0 ? $" Bez zmian zostały dokumenty, które już były: {found.Length}." : ""));
        fetch = fetch with { Status = "Saved" }; preview = null; rows = [];
        ChangedAll();
    });

    public Task LoadKsef() => run(async () =>
    {
        if (ParsedPeriod() is not { } period) throw new ArgumentException("Podaj miesiąc w postaci RRRR-MM, np. 2026-10.");
        ksef = [.. (await api.FakturaXlKsef(companyId, period)).Select(x => new FakturaXlKsefRow(x))];
        ksefStatus = ksef.Length == 0 ? $"Brak faktur z KSeF czekających w FakturaXL na dodanie do kosztów ({Period(period)})."
            : $"Faktury z KSeF czekające na dodanie do kosztów ({Period(period)}): {ksef.Length}";
        ChangedAll();
    });

    public Task AddToCosts(FakturaXlKsefRow row) => !CanImport || row.Added ? Task.CompletedTask : run(async () =>
    {
        var result = await api.AddFakturaXlToCosts(companyId, row.Invoice.Id, new FakturaXlAddToCostsRequest(int.Parse(row.Kpir.Code!, CultureInfo.InvariantCulture)));
        row.Added = true;
        report($"Dodano do kosztów w FakturaXL i zapisano w Vatowcu fakturę {result.Number ?? row.Invoice.Number} ({row.Kpir.Label.ToLowerInvariant()}).");
    });

    public void Close() => closed = true;

    private static string Period(int period) => $"{period / 100:0000}-{period % 100:00}";
    private void Changed([CallerMemberName] string? name = null) => PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(name));
    private void ChangedAll() => Changed(string.Empty);
}
