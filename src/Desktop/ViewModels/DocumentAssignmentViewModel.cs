using System.Runtime.CompilerServices;
using Vatowiec.Desktop.Services;
using Vatowiec.SharedContracts;

namespace Vatowiec.Desktop.ViewModels;

// ADR-092 §4.7 A: „Przypisz kategorie” dla kilku zaznaczonych dokumentów — w miejscu szczegółów (przebieg: DocumentBatchViewModel).
public sealed class DocumentAssignmentViewModel(IVatowiecApiClient api, Guid companyId, bool canEdit, Func<string, string, CellChoice[]> choices,
    Func<Func<Task>, Task> run, Action<string> report, Func<string, Task<bool>> confirm, Func<bool> cellsSaving)
    : DocumentBatchViewModel(api, companyId, canEdit, run, report, confirm, cellsSaving)
{
    public const string TabLabel = "Przypisz kategorie";
    public static readonly CellChoice Keep = new(null, "(bez zmian)");

    private bool replace;
    // Opis (§11.15): pusty — bez zmian; opisu nie czyści się hurtowo.
    private string description = "";
    private CellChoice vatCategory = Keep, saleRegister = Keep, purchaseRegister = Keep, saleAccounting = Keep, purchaseAccounting = Keep;

    // Kursor: pierwsze pole panelu.
    public event Action? FieldsFocusRequested;

    public bool HasSale => Rows.Any(x => Side(x) == VatRegisterSides.Sale);
    public bool HasPurchase => Rows.Any(x => Side(x) == VatRegisterSides.Purchase);
    public string Title => $"Zaznaczono: {Documents(Rows.Length)}" + (HasSale && HasPurchase ? $" (sprzedaż: {Rows.Count(x => Side(x) == VatRegisterSides.Sale)}, zakup: {Rows.Count(x => Side(x) == VatRegisterSides.Purchase)})" : "");

    public CellChoice[] VatCategories { get; private set; } = [Keep];
    public CellChoice[] SaleRegisters { get; private set; } = [Keep];
    public CellChoice[] PurchaseRegisters { get; private set; } = [Keep];
    public CellChoice[] AccountingCategories { get; private set; } = [Keep];
    public CellChoice VatCategory { get => vatCategory; set => Set(ref vatCategory, value); }
    public CellChoice SaleRegister { get => saleRegister; set => Set(ref saleRegister, value); }
    public CellChoice PurchaseRegister { get => purchaseRegister; set => Set(ref purchaseRegister, value); }
    public CellChoice SaleAccounting { get => saleAccounting; set => Set(ref saleAccounting, value); }
    public CellChoice PurchaseAccounting { get => purchaseAccounting; set => Set(ref purchaseAccounting, value); }
    public string Description { get => description; set { value ??= ""; if (description == value) return; description = value; Forget(); Changed(); } }
    // Domyślnie uzupełniamy tylko puste pola.
    public bool Replace { get => replace; set { if (replace == value) return; replace = value; Forget(); Changed(); } }

    protected override int Least => 2;
    protected override bool HasChoice => Chosen().Any();
    protected override string NothingChosen => "nie wybrano nic dla tej strony";
    protected override string Unchanged => replace ? "ma już te wartości" : "pola są już wypełnione";

    // Zaznaczone dokumenty. Te same (np. odświeżone po zapisie) nie kasują wybranych wartości.
    public void Show(IEnumerable<DocumentListItem> documents)
    {
        var next = documents.ToArray();
        var same = next.Select(x => x.Id).SequenceEqual(Rows.Select(x => x.Id));
        // Zupełnie inne dokumenty: poprzedni wybór nie przechodzi na nie po cichu.
        if (!next.Select(x => x.Id).Intersect(Rows.Select(x => x.Id)).Any()) { vatCategory = saleRegister = purchaseRegister = saleAccounting = purchaseAccounting = Keep; description = ""; replace = false; }
        Rows = next;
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

    // Ctrl+Enter w komórce: wybrana wartość dla wszystkich zaznaczonych; rejestr i kategoria księgowa — dla strony tego dokumentu, opis — wpisany tekst.
    public async Task Fill(string column, string side, string value)
    {
        if (IsResuming) { Report("Najpierw dokończ przerwany zapis — naciśnij „Zapisz” w panelu „Przypisz kategorie”."); return; }
        var purchase = side == VatRegisterSides.Purchase;
        CellChoice Pick(CellChoice[] list, bool wanted) => wanted ? list.FirstOrDefault(x => x.Value == value) ?? Keep : Keep;
        vatCategory = Pick(VatCategories, column == DocumentFields.VatCategory);
        saleRegister = Pick(SaleRegisters, column == DocumentFields.VatRegister && !purchase);
        purchaseRegister = Pick(PurchaseRegisters, column == DocumentFields.VatRegister && purchase);
        saleAccounting = Pick(AccountingCategories, column == DocumentFields.AccountingCategory && !purchase);
        purchaseAccounting = Pick(AccountingCategories, column == DocumentFields.AccountingCategory && purchase);
        description = column == DocumentFields.Description ? value : "";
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

    private string? Text => string.IsNullOrWhiteSpace(description) ? null : description.Trim();

    private IEnumerable<string> Chosen()
    {
        if (vatCategory.Value is { } category) yield return category;
        if (Text is { } text) yield return text;
        if (HasSale) foreach (var x in new[] { saleRegister, saleAccounting }) if (x.Value is { } value) yield return value;
        if (HasPurchase) foreach (var x in new[] { purchaseRegister, purchaseAccounting }) if (x.Value is { } value) yield return value;
    }

    protected override DocumentFieldsRequest? Request(DocumentListItem row)
    {
        var purchase = Side(row) == VatRegisterSides.Purchase;
        List<DocumentFieldChange> changes = [];
        void Add(string field, CellChoice choice, string? seen) { if (choice.Value is { } value) changes.Add(new(field, value, seen)); }
        Add(DocumentFields.VatCategory, vatCategory, row.VatCategoryIds);
        Add(DocumentFields.AccountingCategory, purchase ? purchaseAccounting : saleAccounting, row.AccountingCategoryIds);
        Add(DocumentFields.VatRegister, purchase ? purchaseRegister : saleRegister, row.VatRegisterIds);
        if (Text is { } text) changes.Add(new(DocumentFields.Description, text, row.Description));
        return changes.Count == 0 ? null : new(Guid.NewGuid(), [.. changes], OnlyEmpty: !replace);
    }
}
