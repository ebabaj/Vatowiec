using System.ComponentModel;
using System.Runtime.CompilerServices;
using Vatowiec.Desktop.Services;
using Vatowiec.SharedContracts;

namespace Vatowiec.Desktop.ViewModels;

// ADR-092 §4.7 A: „Przypisz kategorie” dla kilku zaznaczonych dokumentów — w miejscu szczegółów. Najpierw sprawdzenie bez zapisu (ile się
// zmieni, co zostanie pominięte i dlaczego, o co pyta serwer), potem zapis dokument po dokumencie. Skutki liczy wyłącznie serwer.
public sealed class DocumentAssignmentViewModel(IVatowiecApiClient api, Guid companyId, bool canEdit, Func<string, string, CellChoice[]> choices,
    Func<Func<Task>, Task> run, Action<string> report, Func<string, Task<bool>> confirm, Func<bool> cellsSaving) : INotifyPropertyChanged
{
    public const string TabLabel = "Przypisz kategorie";
    public const int ShownReasons = 200;
    public static readonly CellChoice Keep = new(null, "(bez zmian)");
    private const string AlreadyFilled = "pola są już wypełnione", NoDifference = "ma już te wartości";

    private sealed record Planned(DocumentListItem Row, DocumentFieldsRequest Request);

    private DocumentListItem[] rows = [];
    private Planned[]? ready;
    private DocumentQuestion[] questions = [];
    private readonly HashSet<int> written = [];
    private bool replace, resuming;
    private string status = "";
    private CellChoice vatCategory = Keep, saleRegister = Keep, purchaseRegister = Keep, saleAccounting = Keep, purchaseAccounting = Keep;

    public event PropertyChangedEventHandler? PropertyChanged;
    // Kursor: pierwsze pole panelu albo „Zapisz” po sprawdzeniu.
    public event Action? FieldsFocusRequested;
    public event Action? SaveFocusRequested;
    // Zapisany dokument — nowy wiersz listy; na końcu wpisy do „Cofnij” i dokumenty pominięte.
    public Action<DocumentListItem>? Saved { get; init; }
    public Action<DocumentUndoEntry[], int[]>? Finished { get; init; }

    public DocumentListItem[] Rows => rows;
    public bool CanEdit => canEdit;
    public bool HasSale => rows.Any(x => Side(x) == VatRegisterSides.Sale);
    public bool HasPurchase => rows.Any(x => Side(x) == VatRegisterSides.Purchase);
    public string Title => $"Zaznaczono: {Documents(rows.Length)}" + (HasSale && HasPurchase ? $" (sprzedaż: {rows.Count(x => Side(x) == VatRegisterSides.Sale)}, zakup: {rows.Count(x => Side(x) == VatRegisterSides.Purchase)})" : "");

    public CellChoice[] VatCategories { get; private set; } = [Keep];
    public CellChoice[] SaleRegisters { get; private set; } = [Keep];
    public CellChoice[] PurchaseRegisters { get; private set; } = [Keep];
    public CellChoice[] AccountingCategories { get; private set; } = [Keep];
    public CellChoice VatCategory { get => vatCategory; set => Set(ref vatCategory, value); }
    public CellChoice SaleRegister { get => saleRegister; set => Set(ref saleRegister, value); }
    public CellChoice PurchaseRegister { get => purchaseRegister; set => Set(ref purchaseRegister, value); }
    public CellChoice SaleAccounting { get => saleAccounting; set => Set(ref saleAccounting, value); }
    public CellChoice PurchaseAccounting { get => purchaseAccounting; set => Set(ref purchaseAccounting, value); }
    // Domyślnie uzupełniamy tylko puste pola.
    public bool Replace { get => replace; set { if (replace == value) return; replace = value; Forget(); Changed(); } }

    public string Status { get => status; private set { status = value; Changed(); Changed(nameof(HasStatus)); } }
    public bool HasStatus => status.Length > 0;
    public string[] Notes { get; private set; } = [];
    public string[] Reasons { get; private set; } = [];
    public bool HasReasons => Reasons.Length > 0;
    public bool CanCheck => canEdit && rows.Length > 1 && !resuming && Chosen().Any();
    public bool CanSave => canEdit && ready is { Length: > 0 };

    public static string Side(DocumentListItem row) => row.Direction == VatRegisterSides.Purchase ? VatRegisterSides.Purchase : VatRegisterSides.Sale;
    public static string Documents(int count) => $"{count} {(count == 1 ? "dokument" : count % 10 is 2 or 3 or 4 && count % 100 is not (12 or 13 or 14) ? "dokumenty" : "dokumentów")}";
    private static string Name(DocumentListItem row) => row.Number is { Length: > 0 } number ? number : $"nr {row.Id}";

    // Zaznaczone dokumenty. Te same (np. odświeżone po zapisie) nie kasują wybranych wartości.
    public void Show(IEnumerable<DocumentListItem> documents)
    {
        var next = documents.ToArray();
        var same = next.Select(x => x.Id).SequenceEqual(rows.Select(x => x.Id));
        // Zupełnie inne dokumenty: poprzedni wybór nie przechodzi na nie po cichu.
        if (!next.Select(x => x.Id).Intersect(rows.Select(x => x.Id)).Any()) { vatCategory = saleRegister = purchaseRegister = saleAccounting = purchaseAccounting = Keep; replace = false; }
        rows = next;
        if (same && next.Length > 0) { Changed(nameof(Rows)); return; }
        VatCategories = [Keep, .. choices(DocumentFields.VatCategory, VatRegisterSides.Sale)];
        SaleRegisters = [Keep, .. choices(DocumentFields.VatRegister, VatRegisterSides.Sale)];
        PurchaseRegisters = [Keep, .. choices(DocumentFields.VatRegister, VatRegisterSides.Purchase)];
        AccountingCategories = [Keep, .. choices(DocumentFields.AccountingCategory, VatRegisterSides.Sale)];
        Forget();
        ChangedAll();
    }

    // „Przypisz kategorie…” z kolumny operacji.
    public void Focus() => FieldsFocusRequested?.Invoke();

    // Ctrl+Enter w komórce: wybrana wartość dla wszystkich zaznaczonych; rejestr i kategoria księgowa — dla strony tego dokumentu.
    public async Task Fill(string column, string side, string value)
    {
        if (resuming) { report("Najpierw dokończ przerwany zapis — naciśnij „Zapisz” w panelu „Przypisz kategorie”."); return; }
        var purchase = side == VatRegisterSides.Purchase;
        CellChoice Pick(CellChoice[] list, bool wanted) => wanted ? list.FirstOrDefault(x => x.Value == value) ?? Keep : Keep;
        vatCategory = Pick(VatCategories, column == DocumentFields.VatCategory);
        saleRegister = Pick(SaleRegisters, column == DocumentFields.VatRegister && !purchase);
        purchaseRegister = Pick(PurchaseRegisters, column == DocumentFields.VatRegister && purchase);
        saleAccounting = Pick(AccountingCategories, column == DocumentFields.AccountingCategory && !purchase);
        purchaseAccounting = Pick(AccountingCategories, column == DocumentFields.AccountingCategory && purchase);
        Forget();
        ChangedAll();
        await Check();
    }

    private void Set(ref CellChoice field, CellChoice? value, [CallerMemberName] string? name = null)
    {
        // Lista wyboru zgłasza null przy podmianie pozycji — to nie jest wybór użytkownika.
        if (value is null || value == field) return;
        field = value; Forget(); Changed(name);
    }

    // Zmiana wyboru albo zaznaczenia: poprzednie sprawdzenie nie opisuje już tego, co zostałoby zapisane.
    private void Forget()
    {
        ready = null; resuming = false; questions = []; Notes = []; Reasons = []; written.Clear();
        Status = "";
        ChangedResult();
    }

    private IEnumerable<string> Chosen()
    {
        if (vatCategory.Value is { } category) yield return category;
        if (HasSale) foreach (var x in new[] { saleRegister, saleAccounting }) if (x.Value is { } value) yield return value;
        if (HasPurchase) foreach (var x in new[] { purchaseRegister, purchaseAccounting }) if (x.Value is { } value) yield return value;
    }

    private DocumentFieldsRequest? Request(DocumentListItem row)
    {
        var purchase = Side(row) == VatRegisterSides.Purchase;
        List<DocumentFieldChange> changes = [];
        void Add(string field, CellChoice choice, string? seen) { if (choice.Value is { } value) changes.Add(new(field, value, seen)); }
        Add(DocumentFields.VatCategory, vatCategory, row.VatCategoryIds);
        Add(DocumentFields.AccountingCategory, purchase ? purchaseAccounting : saleAccounting, row.AccountingCategoryIds);
        Add(DocumentFields.VatRegister, purchase ? purchaseRegister : saleRegister, row.VatRegisterIds);
        return changes.Count == 0 ? null : new(Guid.NewGuid(), [.. changes], OnlyEmpty: !replace);
    }

    public Task Check() => !CanCheck ? Task.CompletedTask : run(async () =>
    {
        if (cellsSaving()) { Status = "Trwa zapis komórki — sprawdź ponownie za chwilę."; return; }
        List<Planned> change = [];
        List<string> skipped = [];
        List<DocumentQuestion> asked = [];
        List<Planned> planned = [];
        foreach (var row in rows)
            if (Request(row) is { } request) planned.Add(new(row, request)); else skipped.Add($"{Name(row)} — nie wybrano nic dla tej strony");
        var done = 0;
        foreach (var part in planned.Chunk(DocumentBatchRequest.MaxItems))
        {
            Status = $"Sprawdzanie {done} z {planned.Count}…";
            var results = (await api.BatchDocuments(companyId, new([.. part.Select(x => new DocumentBatchItem(x.Row.Id, x.Request))], Preview: true))).ToDictionary(x => x.DocumentId);
            foreach (var item in part)
                switch (results.GetValueOrDefault(item.Row.Id))
                {
                    case { Questions: { } question }:
                        asked.AddRange(question.Questions);
                        change.Add(item with { Request = item.Request with { Agreement = question.Token } });
                        break;
                    case { Saved.Undo: not null }: change.Add(item); break;
                    case { Saved: not null }: skipped.Add($"{Name(item.Row)} — {(replace ? NoDifference : AlreadyFilled)}"); break;
                    case { Message: { } message }: skipped.Add($"{Name(item.Row)} — {message}"); break;
                    default: skipped.Add($"{Name(item.Row)} — brak odpowiedzi o tym dokumencie"); break;
                }
            done += part.Length;
        }
        ready = [.. change]; questions = [.. asked];
        Notes = Grouped(questions);
        Reasons = Limited(skipped);
        Status = change.Count == 0 ? "Żaden z zaznaczonych dokumentów się nie zmieni." : $"Zmieni się: {Documents(change.Count)}." + (skipped.Count > 0 ? $" Pominięte: {skipped.Count}." : "");
        ChangedResult();
        if (change.Count > 0) SaveFocusRequested?.Invoke();
    });

    // To samo pytanie dla wielu dokumentów (np. miesiąc wysłany) — jeden wiersz z liczbą dokumentów.
    private static string[] Grouped(DocumentQuestion[] list) => [.. list.GroupBy(x => x.Message).OrderByDescending(x => x.Count()).Select(x => x.Count() == 1 ? x.Key : $"{x.Key} ({Documents(x.Count())})")];
    private static string[] Limited(List<string> list) => list.Count <= ShownReasons ? [.. list] : [.. list.Take(ShownReasons), $"… i {list.Count - ShownReasons} więcej"];

    public Task Save() => !CanSave ? Task.CompletedTask : run(async () =>
    {
        if (cellsSaving()) { Status = "Trwa zapis komórki — zapisz ponownie za chwilę."; return; }
        if (questions.Length > 0 && !resuming)
        {
            var notes = Grouped(questions);
            var text = string.Join(Environment.NewLine + Environment.NewLine, [$"Zmieni się: {Documents(ready!.Length)}.", .. notes.Take(8), .. notes.Length > 8 ? new[] { $"… i {notes.Length - 8} innych pytań — pełna lista jest w panelu." } : []]);
            if (!await confirm(text)) { Status = "Nie zapisano — dokumenty są bez zmian."; return; }
        }
        var left = new Queue<Planned[]>(ready!.Chunk(DocumentBatchRequest.MaxItems));
        var all = ready!.Length;
        List<DocumentUndoEntry> undo = [];
        List<string> refused = [];
        var (resumed, saved) = (resuming, 0);
        if (!resuming) written.Clear();
        try
        {
            while (left.TryPeek(out var part))
            {
                Status = $"Zapisywanie {saved + refused.Count} z {all}…";
                var results = (await api.BatchDocuments(companyId, new([.. part.Select(x => new DocumentBatchItem(x.Row.Id, x.Request))]))).ToDictionary(x => x.DocumentId);
                left.Dequeue();
                foreach (var item in part)
                    switch (results.GetValueOrDefault(item.Row.Id))
                    {
                        case { Saved: { } response }:
                            saved++; written.Add(item.Row.Id);
                            if (response.Undo is { } back) undo.Add(new(item.Row.Id, response.Item.Number, back));
                            Saved?.Invoke(response.Item);
                            break;
                        case { Questions: not null }: refused.Add($"{Name(item.Row)} — skutki zmieniły się od sprawdzenia, sprawdź ponownie"); break;
                        case { } failure: refused.Add($"{Name(item.Row)} — {failure.Message ?? "nie zapisano"}"); break;
                        default: refused.Add($"{Name(item.Row)} — brak odpowiedzi o tym dokumencie"); break;
                    }
            }
        }
        catch (Exception error) when (CellWriteQueue.IsUnknownOutcome(error) || error is ApiException { StatusCode: >= 500 })
        {
            // Ta sama porcja z tymi samymi kluczami operacji: to, co serwer zdążył zapisać, nie zapisze się drugi raz.
            ready = [.. left.SelectMany(x => x)]; resuming = true;
            Finished?.Invoke([.. undo], []);
            Status = $"Przerwano: zapisano na pewno {saved} z {all}, o {ready.Length} serwer nie odpowiedział. Naciśnij „Zapisz”, żeby dokończyć — nic nie zapisze się dwa razy.";
            ChangedResult();
            report(Status);
            return;
        }
        catch { Finished?.Invoke([.. undo], []); throw; }
        ready = null; resuming = false; questions = [];
        var skipped = rows.Where(x => !written.Contains(x.Id)).Select(x => x.Id).ToArray();
        var summary = $"Zapisano: {Documents(written.Count)}." + (skipped.Length > 0 ? $" Pominięte: {skipped.Length}" + (refused.Count == 1 ? $" — {refused[0].TrimEnd('.')}." : ".") : "") +
            (undo.Count > 0 && !resumed ? " „Cofnij” (Ctrl+Z) cofa całą operację." : "");
        // Pominięte zostają zaznaczone — z powodami w panelu; te już sprawdzone jako pominięte mają powód ze sprawdzenia.
        string[] reasons = [.. refused.Take(ShownReasons), .. Reasons];
        Finished?.Invoke([.. undo], skipped);
        Reasons = reasons; Notes = [];
        Status = summary;
        ChangedResult();
        report(summary);
    });

    private void ChangedResult()
    {
        Changed(nameof(Notes)); Changed(nameof(Reasons)); Changed(nameof(HasReasons)); Changed(nameof(CanCheck)); Changed(nameof(CanSave));
    }
    private void Changed([CallerMemberName] string? name = null) => PropertyChanged?.Invoke(this, new(name));
    private void ChangedAll() => Changed(string.Empty);
}
