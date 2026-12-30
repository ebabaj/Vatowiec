using Vatowiec.SharedContracts;

namespace Vatowiec.Desktop.ViewModels;

// ADR-092 §11.18: prosty formularz dokumentu — ten sam szkic co pełny formularz, tylko bez zakładek. Przełączenie niczego nie gubi.
// Kontrahenta wybiera się jednym polem w obu formularzach; drugą stroną (sprzedawcą albo nabywcą) jest wtedy własna firma.
public sealed partial class DocumentEditor
{
    private static readonly DocumentLineData Blank = new();
    private bool isSimple;

    public bool IsFull => !isSimple;
    public bool IsSimple
    {
        get => isSimple;
        set
        {
            if (isSimple == value) return;
            isSimple = value;
            if (!value) DropBlankLines();
            else if (IsNew && Lines.Count == 0) { AddLine(); SelectedLine = null; }
            foreach (var name in new[] { nameof(IsSimple), nameof(IsFull), nameof(HiddenNotice), nameof(HasHiddenNotice) }) Notify(name);
        }
    }

    // Niewypełniony wiersz prostego formularza nie jest pozycją dokumentu (wiersz z nieczytelną wartością jest — „Zapisz” wskaże błąd).
    // Pozycja już zapisana zostaje zawsze, także pusta: usuwa ją tylko użytkownik.
    private static bool IsBlank(LineRow row)
    {
        if (row.Id is not null || row.OwnValues.Length > 0) return false;
        try { return row.Data(0) with { LineNumber = null } == Blank; }
        catch (ArgumentException) { return false; }
    }
    public void DropBlankLines() { foreach (var row in Lines.Where(IsBlank).ToArray()) RemoveLine(row); }

    // Czego prosty formularz nie pokazuje, a dokument to ma.
    public string HiddenNotice
    {
        get
        {
            if (!isSimple) return "";
            static bool Extra(LineRow row)
            {
                try
                {
                    var x = row.Data(0);
                    return new DocumentLineData(Name: x.Name, VatCategoryId: x.VatCategoryId, VatRateId: x.VatRateId, AccountingCategoryId: x.AccountingCategoryId,
                        NetAmount: x.NetAmount, VatAmount: x.VatAmount, GrossAmount: x.GrossAmount) != x with { LineNumber = null };
                }
                catch (ArgumentException) { return true; }
            }
            var list = new List<string>();
            if (Lines.Any(Extra)) list.Add("szczegóły pozycji");
            if (Parties.Count > new[] { Seller, Buyer }.Count(x => x.HasContractor)) list.Add("dodatkowe strony");
            // Widać termin i formę płatności (z wiersza terminu albo z własnego); kwota i opis terminu (np. „14 dni od dostawy”) są tylko na zakładce.
            if (Payments.Any(x => (x != DueRow && (x != MethodRow || x.Date is not null)) || x is not { Amount: "", TermCount: "", TermUnit: "", TermEvent: "" })) list.Add("płatności");
            if (BankAccounts.Count > 0) list.Add("rachunki bankowe");
            if (Descriptions.Count > 0) list.Add("opisy");
            if (Settlements.Count > 0) list.Add("rozliczenie");
            if (Relations.Count > 0) list.Add("powiązania");
            if (ExchangeRates.Any(x => !x.IsAutomatic)) list.Add("kursy");
            if (Notes.Length > 0) list.Add("uwagi");
            if (Lines.Any(x => x.OwnValues.Length > 0)) list.Add("pola własne pozycji");
            list.AddRange(HiddenHeader());
            return list.Count == 0 ? "" : $"Dokument ma też: {string.Join(", ", list)}. Zobaczysz je po wybraniu „Wszystkie pola”.";
        }
    }
    // Pola nagłówka, których prosty formularz nie ma, oraz te, które firma ukryła w ustawieniach dokumentów.
    private IEnumerable<string> HiddenHeader()
    {
        if (Author.Id is not null) yield return "wystawcę";
        if (IssuePlace.Length > 0) yield return "miejsce wystawienia";
        if (PeriodFrom is not null || PeriodTo is not null) yield return "okres";
        if (KsefNumber.Length > 0) yield return "numer KSeF";
        if (KsefAssignedAt.Length > 0) yield return "datę nadania numeru KSeF";
        if (!ShowInternalNumber && InternalNumber.Length > 0) yield return "numer ewidencyjny";
        if (!ShowNumber && Number.Length > 0) yield return "numer faktury";
        if (!ShowIssueDate && IssueDate is not null) yield return "datę wystawienia";
        if (!ShowSaleDate && SaleDate is not null) yield return "datę operacji";
        if (!ShowReceivedDate && ReceivedDate is not null) yield return "datę otrzymania";
        if (!ShowCurrency && Currency.Code is { } currency && currency != "PLN") yield return "walutę";
        if (!ShowPaymentMethod && HeaderMethod.Code is not null) yield return "formę płatności";
        if (!ShowDueDate && HeaderDueDate is not null) yield return "termin płatności";
    }
    public bool HasHiddenNotice => HiddenNotice.Length > 0;

    // --- Kontrahent jednym polem ---
    private string? KindDirection => Choices.Lookups.Kinds.FirstOrDefault(x => x.Id == Kind?.Id)?.Direction;
    private DocumentPartyBox CounterpartyBox => IsPurchase ? Seller : Buyer;
    private Choice? RoleOf(string code) => Choices.Lookups.PartyRoles.FirstOrDefault(x => x.Code == code) is { } role ? Choices.PartyRoles.FirstOrDefault(x => x.Id == role.Id) : null;
    private PartyRow[] RowsOf(string code) => RoleOf(code) is { } role ? [.. Parties.Where(x => x.Role?.Id == role.Id)] : [];
    private string CounterpartyRole => IsPurchase ? "Seller" : "Buyer";
    private string OwnRole => IsPurchase ? "Buyer" : "Seller";

    // Dokument wewnętrzny nie ma kontrahenta, a kilku nabywców wpisuje się na zakładce „Strony”.
    public bool PicksCounterparty => KindDirection is "Sale" or "Purchase" && RoleOf(CounterpartyRole) is not null && RowsOf(CounterpartyRole).Length <= 1;
    public string CounterpartyLabel => IsPurchase ? "Kontrahent (sprzedawca)" : "Kontrahent (nabywca)";

    private string? counterpartyTyped;
    // Opis z listy podpowiedzi należy do wybranego kontrahenta; po zmianie strony na zakładce „Strony” pole pokazuje nowego.
    private (int Id, string Label)? counterpartyPicked;
    private bool counterpartyChosen;
    private string CounterpartyName => RowsOf(CounterpartyRole).FirstOrDefault()?.Contractor is { Id: not null } chosen ? counterpartyPicked is { } picked && picked.Id == chosen.Id ? picked.Label : chosen.Label : "";

    // Tekst wpisany bez wybrania z listy nie jest kontrahentem: zostaje w polu, a „Zapisz” prosi o wybór. Puste pole usuwa kontrahenta.
    public string CounterpartyText
    {
        get => counterpartyTyped ?? CounterpartyName;
        set
        {
            var text = value ?? "";
            if (text == CounterpartyText) return;
            if (string.IsNullOrWhiteSpace(text)) { SetCounterparty(null, null); return; }
            counterpartyTyped = text == CounterpartyName ? null : text;
            CounterpartyChanged();
        }
    }
    public bool IsCounterpartyPending => counterpartyTyped is not null;
    public const string PendingNotice = "Wybierz kontrahenta z listy podpowiedzi albo załóż go przyciskiem „Nowy kontrahent”.";

    public void SetCounterparty(int? id, string? label)
    {
        counterpartyTyped = null; counterpartyPicked = id is { } known && label is not null ? (known, label) : null;
        var rows = RowsOf(CounterpartyRole);
        if (PicksCounterparty)
        {
            if (id is not { } contractor) { foreach (var row in rows) Parties.Remove(row); }
            else
            {
                var choice = Choices.Contractor(contractor, label);
                if (rows.Length == 0) Parties.Add(new PartyRow(Choices) { Role = RoleOf(CounterpartyRole), Contractor = choice });
                else rows[0].Contractor = choice;
                AddOwnCompany();
                counterpartyChosen = true;
            }
        }
        CounterpartyChanged();
    }

    // Nowy dokument sprzedaży i zakupu od razu ma własną firmę jako drugą stronę — bez czekania na wybór kontrahenta.
    private PartyRow? ownCompany;
    private bool startsWithOwnCompany;
    public void StartWithOwnCompany()
    {
        startsWithOwnCompany = true;
        if (KindDirection is "Sale" or "Purchase") AddOwnCompany();
        original = Snapshot(); // to jeszcze nie jest zmiana użytkownika
    }
    private void AddOwnCompany()
    {
        if (RowsOf(OwnRole).Length > 0 || RoleOf(OwnRole) is not { } role) return;
        ownCompany = new PartyRow(Choices) { Role = role, Contractor = Choices.Contractor(OwnCompanyData.ContractorId) };
        Parties.Add(ownCompany);
    }
    // Dokument wewnętrzny nie ma stron; strony wpisane ręcznie zostają bez zmian.
    private void OwnCompanyFollowsKind()
    {
        if (!startsWithOwnCompany || Parties.Any(x => !ReferenceEquals(x, ownCompany))) return;
        if (Parties.Count > 0 && ownCompany!.Contractor?.Id != OwnCompanyData.ContractorId) return;
        if (KindDirection is not ("Sale" or "Purchase")) Parties.Clear();
        else if (Parties.Count == 0) AddOwnCompany();
        else ownCompany!.Role = RoleOf(OwnRole);
    }

    // Zmiana rodzaju ze sprzedaży na zakup (albo odwrotnie): kontrahent wybrany w tym polu zostaje kontrahentem, więc strony się zamieniają.
    private void KindChanged(string? before)
    {
        var now = KindDirection;
        if (before != now)
        {
            if (counterpartyChosen && before is "Sale" or "Purchase" && now is "Sale" or "Purchase" && RoleOf("Seller") is { } seller && RoleOf("Buyer") is { } buyer)
                foreach (var row in Parties.Where(x => x.Role?.Id == seller.Id || x.Role?.Id == buyer.Id).ToArray()) row.Role = row.Role!.Id == seller.Id ? buyer : seller;
            OwnCompanyFollowsKind();
            entryRegister = NoRegister;
            Notify(nameof(EntryRegisters)); Notify(nameof(EntryRegister));
        }
        CounterpartyChanged();
    }

    private void CounterpartyChanged()
    {
        foreach (var name in new[] { nameof(PicksCounterparty), nameof(CounterpartyLabel), nameof(CounterpartyText), nameof(IsCounterpartyPending) }) Notify(name);
    }

    // --- Ewidencje przy zapisie nowego dokumentu ---
    public static readonly Choice NoRegister = new(null, "(nie teraz)");
    private (string Side, Choice Choice)[] registers = [];
    private Choice entryRegister = NoRegister;
    public void UseRegisters(IEnumerable<DocumentDictionaryRow> rows)
    {
        registers = [.. rows.Where(x => x.Values.GetValueOrDefault("IsActive") != "false").Select(x => (x.Values.GetValueOrDefault("Kind") ?? "", new Choice(x.Id,
            x.Values.GetValueOrDefault("Name") is { Length: > 0 } name ? name : x.Values.GetValueOrDefault("Code") ?? $"Nr {x.Id}")))];
        Notify(nameof(EntryRegisters));
    }
    // Zakup — rejestry zakupu, sprzedaż i dokumenty wewnętrzne — rejestry sprzedaży (jak w tabeli dokumentów).
    public Choice[] EntryRegisters => [NoRegister, .. registers.Where(x => x.Side == (IsPurchase ? VatRegisterSides.Purchase : VatRegisterSides.Sale)).Select(x => x.Choice)];
    public Choice EntryRegister { get => entryRegister; set => Set(ref entryRegister, value ?? NoRegister); }

    /// <summary>Wybór ewidencji do zapisu nowego dokumentu; <c>null</c> — sam dokument (pełny formularz ma do tego zakładki).</summary>
    public DocumentEntryChoice? Entry => IsNew && isSimple && (EntryRegister.Id is not null || Lines.Any(x => x.AccountingCategory.Id is not null)) ? new(EntryRegister.Id) : null;
}
