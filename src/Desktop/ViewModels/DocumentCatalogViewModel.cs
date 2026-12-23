using System.ComponentModel;
using Vatowiec.Desktop.Services;
using Vatowiec.SharedContracts;

namespace Vatowiec.Desktop.ViewModels;

// Propozycja powiązania pozycji z towarem — wspólna dla wszystkich pozycji o tej samej nazwie; zatwierdza ją użytkownik.
public sealed class CatalogProposal(DocumentCatalogLine[] lines, string text, Action changed) : INotifyPropertyChanged
{
    private bool accepted;
    public event PropertyChangedEventHandler? PropertyChanged;
    public DocumentCatalogLine[] Lines { get; } = lines;
    public string Text { get; } = text;
    public bool IsAccepted { get => accepted; set { if (Set(value)) changed(); } }
    public bool Set(bool value)
    {
        if (accepted == value) return false;
        accepted = value;
        PropertyChanged?.Invoke(this, new(nameof(IsAccepted)));
        return true;
    }
}

// ADR-092 §4.7 B: „Uzupełnij z kartoteki” dla zaznaczonych dokumentów. Pozycje powiązane z towarem dostają puste pola z kartoteki;
// niepowiązane program tylko proponuje powiązać (zgodny GTIN albo cała nazwa). Inną stawkę niż w kartotece pokazuje, nie zmienia jej.
public sealed class DocumentCatalogViewModel(IVatowiecApiClient api, Guid companyId, bool canEdit, Func<Func<Task>, Task> run, Action<string> report,
    Func<string, Task<bool>> confirm, Func<bool> cellsSaving) : DocumentBatchViewModel(api, companyId, canEdit, run, report, confirm, cellsSaving)
{
    public const string TabLabel = "Uzupełnij z kartoteki";
    private DocumentCatalogLine[] lines = [];
    private bool changingAll;

    public string Title => $"Uzupełnij z kartoteki — {Documents(Rows.Length)}";
    public CatalogProposal[] Proposals { get; private set; } = [];
    public bool HasProposals => Proposals.Length > 0;
    public string[] Differences { get; private set; } = [];
    public bool HasDifferences => Differences.Length > 0;
    public bool AllAccepted
    {
        get => HasProposals && Proposals.All(x => x.IsAccepted);
        set
        {
            if (changingAll || value == AllAccepted) return;
            changingAll = true;
            foreach (var proposal in Proposals) proposal.Set(value);
            changingAll = false;
            Chosen();
        }
    }

    protected override bool HasChoice => lines.Any(x => x.Match is null) || Proposals.Any(x => x.IsAccepted);
    protected override string NothingChosen => "nie ma pozycji powiązanych z kartoteką";
    protected override string Unchanged => "kartoteka nie ma czego uzupełnić";
    protected override string[] Explained(DocumentFieldsResponse response) => [.. response.Messages.Where(x => x.StartsWith(ProductFill.NotePrefix, StringComparison.Ordinal))];

    // Te same dokumenty po odświeżeniu listy: wczytane propozycje zostają.
    public void Show(IEnumerable<DocumentListItem> documents) { Rows = [.. documents]; Changed(nameof(Title)); }

    public async Task Load()
    {
        lines = []; Proposals = []; Differences = [];
        Forget(); ChangedAll();
        await Run(async () =>
        {
            List<DocumentCatalogLine> found = [];
            var done = 0;
            foreach (var part in Rows.Chunk(DocumentCatalogRequest.MaxDocuments))
            {
                Status = $"Odczyt pozycji: {done} z {Documents(Rows.Length)}…";
                found.AddRange(await Api.DocumentCatalog(CompanyId, new([.. part.Select(x => x.Id)])));
                done += part.Length;
            }
            lines = [.. found];
            Proposals = [.. lines.Where(x => x.Match is not null).GroupBy(x => (Name: x.Name?.Trim(), x.ProductId, x.Match)).OrderByDescending(x => x.Count())
                .Select(x => new CatalogProposal([.. x], $"„{x.Key.Name ?? "pozycja bez nazwy"}” → {x.First().Product} ({(x.Key.Match == ProductMatches.Gtin ? "ten sam GTIN" : "ta sama nazwa")}, {Places([.. x])})", Chosen))];
            Differences = [.. lines.Where(x => x.Rate is not null).GroupBy(x => (Name: x.Name?.Trim(), x.Product, x.Rate, x.ProductRate)).OrderByDescending(x => x.Count()).Take(ShownReasons)
                .Select(x => $"„{x.Key.Name ?? x.Key.Product}”: na dokumencie {x.Key.Rate}, w kartotece {x.Key.ProductRate} ({Places([.. x])})")];
            var linked = lines.Count(x => x.Match is null);
            Status = lines.Length == 0 ? "Żadna pozycja nie jest powiązana z kartoteką i żadna nie ma w niej jednoznacznego odpowiednika."
                : $"Pozycje powiązane z kartoteką: {linked}." + (HasProposals ? " Zaznacz propozycje powiązań, które są właściwe, i naciśnij „Sprawdź”." : "");
        });
        ChangedAll();
        // Bez propozycji nie ma czego wybierać.
        if (!HasProposals) await Check();
    }

    private string Places(DocumentCatalogLine[] list)
    {
        var numbers = list.Select(x => x.DocumentId).Distinct().Select(id => Rows.FirstOrDefault(r => r.Id == id) is { } row ? Name(row) : $"nr {id}").ToArray();
        return $"pozycje: {list.Length}; {string.Join(", ", numbers.Take(3))}{(numbers.Length > 3 ? $" i {numbers.Length - 3} innych" : "")}";
    }

    private void Chosen()
    {
        if (changingAll) return;
        Forget();
        Changed(nameof(AllAccepted));
    }

    protected override DocumentFieldsRequest? Request(DocumentListItem row)
    {
        var accepted = Proposals.Where(x => x.IsAccepted).SelectMany(x => x.Lines).Where(x => x.DocumentId == row.Id).ToArray();
        List<DocumentFieldChange> changes = [.. accepted.Select(x => new DocumentFieldChange(DocumentFields.Product, x.ProductId.ToString(System.Globalization.CultureInfo.InvariantCulture), null, x.Line))];
        if (lines.Any(x => x.DocumentId == row.Id && x.Match is null)) changes.Add(new(DocumentFields.FromCatalog, null, null));
        return changes.Count == 0 ? null : new(Guid.NewGuid(), [.. changes], RowVersion: accepted.FirstOrDefault()?.RowVersion);
    }

    protected override void Done() { lines = []; Proposals = []; Differences = []; ChangedAll(); }
}
