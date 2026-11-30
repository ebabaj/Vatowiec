using System.ComponentModel;
using System.Globalization;
using System.Runtime.CompilerServices;
using Vatowiec.Desktop.Services;
using Vatowiec.SharedContracts;

namespace Vatowiec.Desktop.ViewModels;

public sealed record VatImportRow(VatImportItem Item)
{
    public string Period => Item.IsInvoiceFile && Item.DateFrom is { } from && Item.DateTo is { } to
        ? $"JPK_FA {from:yyyy-MM-dd} – {to:yyyy-MM-dd}" : VatRegisterText.Period(Item.Period);
    public string File => Item.FileName ?? "(bez nazwy)";
    public string Summary => $"{Item.ImportedAtUtc.ToLocalTime():yyyy-MM-dd HH:mm} · {Item.ActorName} · " + (Item.IsInvoiceFile
        ? $"faktury {Item.SaleRows} · nowe dokumenty {Item.DocumentsCreated}, uzupełnione {Item.DocumentsCompleted}, nowi kontrahenci {Item.ContractorsCreated}"
        : $"sprzedaż {Item.SaleRows}, zakup {Item.PurchaseRows} · nowe dokumenty {Item.DocumentsCreated}, nowi kontrahenci {Item.ContractorsCreated}")
        + (Item.ReplacedByImportId is { } r ? $" · zastąpiony importem nr {r}" : "");
    public string Gus => !Item.EnrichFromGus ? "" : Item.Gus switch
    {
        { Running: true } g => $"GUS: trwa — uzupełniono {g.Done}, w kolejce {g.Pending}" + Rest(g),
        { StopReason: { } reason } g => $"GUS: zatrzymane — {reason} (uzupełniono {g.Done}, w kolejce {g.Pending})" + Rest(g),
        { Pending: > 0 } g => $"GUS: wstrzymane — w kolejce {g.Pending}; uzupełniono {g.Done}" + Rest(g),
        var g => $"GUS: zakończone — uzupełniono {g.Done}" + Rest(g)
    } + (HasProblems ? " · zaznacz import, aby zobaczyć szczegóły" : "");
    private static string Rest(VatImportGusProgress g) =>
        (g.Choice > 0 ? $", do wyboru podmiotu {g.Choice}" : "") + (g.NotFound > 0 ? $", nieznany NIP {g.NotFound}" : "") + (g.Failed > 0 ? $", błędy {g.Failed}" : "");
    public bool CanResumeGus => Item.EnrichFromGus && !Item.Gus.Running && (Item.Gus.Pending > 0 || Item.Gus.Failed > 0);
    public bool HasProblems => Item.Gus.Failed + Item.Gus.NotFound + Item.Gus.Choice > 0;
    public override string ToString() => $"Nr {Item.Id} · {Period} · {File}";
}

// ADR-051: kontrahent nieuzupełniony z GUS — przyczyna słowami i, przy kilku podmiotach, wybór.
public sealed class VatImportProblemRow(VatImportProblem problem) : EditorRow
{
    private RegistryCandidate? candidate;
    public VatImportProblem Problem { get; } = problem;
    public string Title => $"{Problem.Name} · NIP {Problem.TaxId} · kod {Problem.Code}";
    public string Message => Problem.Message;
    public RegistryCandidate[] Candidates => Problem.Candidates;
    public bool HasCandidates => Candidates.Length > 0;
    public RegistryCandidate? Candidate { get => candidate; set { Set(ref candidate, value); Notify(nameof(CanChoose)); } }
    public bool CanChoose => candidate is not null;
}

// ADR-051: DOKUMENTY → Import rejestru VAT (JPK). Najpierw podgląd (bez zapisu), potem import.
// Postęp uzupełniania z GUS odświeżamy co kilka sekund, dopóki serwer go prowadzi.
public sealed class VatImportViewModel(IVatowiecApiClient api, Guid companyId, bool canImport, bool canGus,
    Func<Func<Task>, Task> run, Action<string> report) : INotifyPropertyChanged
{
    public static readonly TimeSpan PollInterval = TimeSpan.FromSeconds(5);
    private string? fileName;
    private byte[]? content;
    private bool enrich;
    private VatImportPreview? preview;
    private string previewError = "";
    private VatImportRow[] imports = [];
    private VatImportRow? selected;
    private Guid operationId = Guid.NewGuid();
    private bool closed, polling;

    public event PropertyChangedEventHandler? PropertyChanged;
    public bool CanImportRights { get; } = canImport;
    public bool CanGus { get; } = canImport && canGus;
    public string FileLabel => fileName ?? "Nie wybrano pliku.";
    public bool EnrichFromGus { get => enrich && CanGus; set { enrich = value; Changed(); } }
    public bool HasPreview => preview != null;
    public bool CanImport => CanImportRights && content != null && preview != null;
    public string PreviewError => previewError;
    public string PreviewText => preview is not { } p ? "" : p.IsInvoiceFile ? InvoicePreview(p) : string.Join(Environment.NewLine, new[]
    {
        $"Okres: {VatRegisterText.Period(p.Period)} · {p.FormCode} ({VatRegisterText.Purpose(p.Purpose)})" + (p.SystemName is { } s ? $" · program: {s}" : ""),
        $"Wiersze: sprzedaż {p.SaleRows}, zakup {p.PurchaseRows}",
        $"Dokumenty: nowe {p.NewDocuments}, już w kartotece {p.ExistingDocuments}",
        $"Nowi kontrahenci: {p.NewContractors}" + (p.GusCandidates > 0 ? $", w tym z polskim NIP (do uzupełnienia z GUS): {p.GusCandidates}" : ""),
        p.PreviousImports.Length == 0 ? "Ten okres nie był jeszcze importowany."
            : $"Ten okres był już importowany ({string.Join(", ", p.PreviousImports.Select(x => $"nr {x.Id} z {x.ImportedAtUtc.ToLocalTime():yyyy-MM-dd HH:mm}"))}). " +
              $"Import zastąpi {p.ReplacedEntries.ToString(CultureInfo.InvariantCulture)} wierszy rejestru z poprzedniego importu; dokumenty i kontrahenci zostaną.",
    }.Concat(p.Warnings.Select(w => "Uwaga: " + w)));
    // ADR-052: podgląd pliku JPK_FA — faktury sprzedaży z pozycjami, bez rejestru VAT.
    private static string InvoicePreview(VatImportPreview p) => string.Join(Environment.NewLine, new[]
    {
        $"Faktury sprzedaży (JPK_FA): {p.DateFrom:yyyy-MM-dd} – {p.DateTo:yyyy-MM-dd} · {p.FormCode} ({VatRegisterText.Purpose(p.Purpose)})",
        $"Faktury: {p.SaleRows}, pozycje: {p.Lines}",
        $"Dokumenty: nowe {p.NewDocuments}, do uzupełnienia (są w kartotece bez pozycji) {p.DocumentsToComplete}, kompletne — bez zmian {p.ExistingDocuments}",
        $"Nowi kontrahenci: {p.NewContractors}; adresy z faktur do dopisania (z datą „obowiązuje od”): {p.Addresses}",
        "Ten import nie tworzy wierszy rejestru VAT — rejestr pochodzi z JPK_V7.",
    }.Concat(p.Warnings.Select(w => "Uwaga: " + w)));

    public VatImportRow[] Imports => imports;
    public VatImportRow? Selected
    {
        get => selected;
        set
        {
            if (value?.Item.Id == selected?.Item.Id && value is not null) { selected = value; return; }
            selected = value; problems = []; ChangedAll();
            if (value?.HasProblems == true) _ = run(ReadProblems);
        }
    }
    private VatImportProblemRow[] problems = [];
    public VatImportProblemRow[] Problems => problems;
    public bool HasProblemRows => problems.Length > 0;
    public string ProblemsTitle => $"Kontrahenci nieuzupełnieni z GUS w imporcie nr {selected?.Item.Id}: {problems.Length}";

    private async Task ReadProblems()
    {
        if (selected is not { } row) return;
        problems = [.. (await api.VatImportProblems(companyId, row.Item.Id)).Select(x => new VatImportProblemRow(x))];
        ChangedAll();
    }

    public Task Choose(VatImportProblemRow row) => !CanGus || row.Candidate?.Regon is not { } regon || selected is not { } import ? Task.CompletedTask : run(async () =>
    {
        await api.ChooseVatImportGus(companyId, import.Item.Id, row.Problem.ContractorId, regon);
        report($"Uzupełniono kontrahenta danymi wybranego podmiotu z GUS: {row.Candidate.Name}.");
        await ReadImports();
        await ReadProblems();
    });
    public bool CanResumeGus => CanGus && selected?.CanResumeGus == true;
    public string Status => imports.Length == 0 ? "Brak importów." : $"Importy: {imports.Length}";

    public Task Load() => run(ReadImports);

    public Task SetFile(string name, byte[] bytes)
    {
        fileName = name; content = bytes; preview = null; previewError = ""; operationId = Guid.NewGuid();
        ChangedAll();
        return Preview();
    }

    public void Reject(string message)
    {
        fileName = null; content = null; preview = null; previewError = message;
        ChangedAll();
    }

    public Task Preview() => content is null ? Task.CompletedTask : run(async () =>
    {
        try
        {
            preview = await api.PreviewVatImport(companyId, Request());
            previewError = "";
        }
        catch (ApiException error) when (error.StatusCode is 400 or 403)
        {
            preview = null; previewError = error.Message;
        }
        ChangedAll();
    });

    public Task Import() => !CanImport ? Task.CompletedTask : run(async () =>
    {
        var result = await api.ImportVatRegister(companyId, Request());
        report((result.IsInvoiceFile
            ? $"Zaimportowano faktury z JPK_FA: nowe dokumenty {result.DocumentsCreated}, uzupełnione {result.DocumentsCompleted}, "
            : $"Zaimportowano rejestr VAT za {VatRegisterText.Period(result.Period)}: nowe dokumenty {result.DocumentsCreated}, ") +
            $"nowi kontrahenci {result.ContractorsCreated}." + (result.EnrichFromGus ? " Adresy z GUS są uzupełniane w tle." : ""));
        fileName = null; content = null; preview = null; previewError = ""; operationId = Guid.NewGuid();
        await ReadImports();
        selected = imports.FirstOrDefault(x => x.Item.Id == result.Id);
        ChangedAll();
    });

    public Task ResumeGus() => selected is not { } row || !CanResumeGus ? Task.CompletedTask : run(async () =>
    {
        await api.ResumeVatImportGus(companyId, row.Item.Id);
        report("Wznowiono uzupełnianie adresów z GUS.");
        await ReadImports();
    });

    public Task Refresh() => run(ReadImports);

    public void Close() => closed = true;

    private VatImportRequest Request() => new(fileName ?? "", Convert.ToBase64String(content!), EnrichFromGus, operationId);

    private async Task ReadImports()
    {
        var id = selected?.Item.Id;
        imports = [.. (await api.VatImports(companyId)).Select(x => new VatImportRow(x))];
        selected = imports.FirstOrDefault(x => x.Item.Id == id);
        ChangedAll();
        if (imports.Any(x => x.Item.Gus.Running) && !polling) _ = Poll();
    }

    // Odświeżanie bez blokowania ekranu; błąd sieci kończy odświeżanie (zostaje przycisk „Odśwież”).
    private async Task Poll()
    {
        polling = true;
        try
        {
            while (!closed && imports.Any(x => x.Item.Gus.Running))
            {
                await Task.Delay(PollInterval);
                if (closed) break;
                var id = selected?.Item.Id;
                imports = [.. (await api.VatImports(companyId)).Select(x => new VatImportRow(x))];
                selected = imports.FirstOrDefault(x => x.Item.Id == id);
                ChangedAll();
            }
        }
        catch (ApiException) { }
        catch (HttpRequestException) { }
        finally { polling = false; }
    }

    private void Changed([CallerMemberName] string? name = null) => PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(name));
    private void ChangedAll() => Changed(string.Empty);
}
