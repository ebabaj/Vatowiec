namespace Vatowiec.SharedContracts;

// ADR-092 §5: zapis pojedynczych pól dokumentu z tabeli (PATCH …/documents/{id}/fields) — zmiana dokumentu, ewidencji VAT
// i księgi w jednej transakcji. Wartości są tekstem w postaci kanonicznej: data RRRR-MM-DD, miesiąc RRRRMM, słownik — Id;
// kilka różnych wartości w jednym dokumencie — Id rosnąco po przecinku („3,5”), puste — null.
public static class DocumentFields
{
    public const string Number = "Number", IssueDate = "IssueDate", SaleDate = "SaleDate", ReceivedDate = "ReceivedDate", IssuePlace = "IssuePlace",
        Description = "Description", Notes = "Notes", Attention = "Attention", Counterparty = "CounterpartyName", Kind = "KindSymbol",
        Currency = "CurrencyCode", PaymentMethod = "PaymentMethodName", PaymentDue = "PaymentDueDate", PaidDate = "PaidDate", VatCategory = "VatCategory",
        AccountingCategory = "AccountingCategory", VatRegister = "VatRegister", VatPeriod = "VatPeriod",
        VatRate = "VatRate", NetTotal = "NetTotal", VatTotal = "VatTotal", TotalAmount = "TotalAmount",
        RateVat = "RateVat", RateIncome = "RateIncome", InternalNumber = "InternalNumber",
        ItemName = "ItemName", ItemQuantity = "FirstLineQuantity", ItemPrice = "FirstLineUnitPriceNet";

    // §11.19: stawka i kwoty wpisywane w wierszu listy — dokument z jedną pozycją (DocumentListAmounts).
    public static readonly string[] Amounts = [NetTotal, VatRate, VatTotal, TotalAmount, ItemQuantity, ItemPrice];

    // ADR-095: kurs do VAT i do podatku dochodowego — kwoty w złotych liczy VATowiec, więc także na fakturze z KSeF.
    public static readonly string[] Rates = [RateVat, RateIncome];

    // Treść faktury: przy numerze KSeF jej nie zmieniamy (ADR-092 §4.1).
    public static readonly string[] Content = [Number, IssueDate, SaleDate, ReceivedDate, IssuePlace, Counterparty, Kind, Currency, PaymentMethod, PaymentDue, ItemName, .. Amounts];
    // Klasyfikacja w VATowcu — także na fakturze z KSeF.
    public static readonly string[] Classification = [VatCategory, VatRegister, VatPeriod, AccountingCategory, Description, Notes, Attention, InternalNumber, PaidDate, .. Rates];
    public static readonly string[] All = [.. Content, .. Classification];
    // Pola, które można zmienić w jednej pozycji (Line — miejsce pozycji od 1).
    public static readonly string[] Lines = [VatCategory, AccountingCategory];
    // Pola ewidencji — nie są danymi dokumentu.
    public static readonly string[] Register = [VatRegister, VatPeriod];
    // §4.7 B: „Uzupełnij z kartoteki” — puste pola wszystkich pozycji powiązanych z towarem (bez wartości i bez miejsca pozycji).
    public const string FromCatalog = "FromCatalog";
    // ADR-095 §3.9: „Uzupełnij kurs” — program dobiera brakujące kursy zapisanego dokumentu (bez wartości i bez miejsca pozycji).
    public const string FillRates = "FillRates";
    public static readonly string[] Commands = [FromCatalog, FillRates];
    // Powiązanie pozycji z towarem: klasyfikacja w VATowcu, dozwolona także na fakturze z KSeF; wybór towaru uzupełnia puste pola pozycji.
    public const string Product = DocumentRowFields.LinePrefix + "ProductId";
}

// Seen — wartość, którą widział użytkownik; inna na serwerze oznacza konflikt i niczego nie nadpisuje.
public sealed record DocumentFieldChange(string Field, string? Value, string? Seen, int? Line = null);

// Agreement — zgoda na pokazane pytania (Token z odpowiedzi 409 confirmation_required). RestoreChangeId — „Cofnij” (§4.6):
// dokument wraca do treści sprzed wskazanej zmiany, o ile nikt go później nie zmienił. RowVersion — wersja dokumentu widziana przez
// użytkownika; wymagana przy polach wiersza (Line), bo po cudzej zmianie to samo miejsce może wskazywać inną pozycję.
// OnlyEmpty (§4.7) — uzupełnij tylko puste: wypełniona kategoria (także pojedynczej pozycji) i rejestr zostają bez zmian, bez konfliktu.
public sealed record DocumentFieldsRequest(Guid OperationId, DocumentFieldChange[] Changes, string? Agreement = null, Guid? RestoreChangeId = null, string? RowVersion = null, bool OnlyEmpty = false)
{
    // ADR-092 §11.22: nowy wiersz sprzedaży — serwer uzupełnia puste pola tym, co wynika z ustawień firmy, kontrahenta i wcześniejszych dokumentów.
    public bool Defaults { get; init; }
    // ADR-092 §11.24: numery (Number, InternalNumber), po których zmianie użytkownik kazał przenumerować następne dokumenty; bez nich zostaje luka.
    public string[]? Renumber { get; init; }
}

// Undo — gotowe żądanie cofnięcia tej zmiany (bez klucza operacji); null — nic się nie zmieniło.
public sealed record DocumentFieldsResponse(DocumentListItem Item, string[] Messages, DocumentUndo? Undo)
{
    // ADR-092 §11.24: wolny numer do zaproponowania zamiast nadanego; Renumbered — inne dokumenty, które dostały nowe numery.
    public DocumentFreeNumber[]? FreeNumbers { get; init; }
    public int[]? Renumbered { get; init; }
}

// Field — Number albo InternalNumber. Note — zastrzeżenie, np. o późniejszej dacie dokumentu.
public sealed record DocumentFreeNumber(string Field, string Current, string Free, string? Note = null);
public sealed record DocumentNumberChange(int DocumentId, string From, string To);
public sealed record DocumentSeriesGaps(string Field, string[] Missing);

public sealed record DocumentUndo(Guid? RestoreChangeId, DocumentFieldChange[] Changes);

// Zapis hurtowy (§4.7): dokument po dokumencie, każdy tak jak pojedynczy zapis pól i z własnym kluczem operacji — problem jednego nie
// zatrzymuje pozostałych. Preview liczy te same skutki bez zapisu; na pytania z podglądu odpowiada Request.Agreement przy zapisie.
public sealed record DocumentBatchItem(int DocumentId, DocumentFieldsRequest Request);
public sealed record DocumentBatchRequest(DocumentBatchItem[] Items, bool Preview = false)
{
    public const int MaxItems = 50;
}

// Saved z Undo null — nic się nie zmieniło. Questions — nie zapisano, wymaga zgody. Code i Message — nie zapisano, z powodem.
public sealed record DocumentBatchResult(int DocumentId, DocumentFieldsResponse? Saved = null, DocumentConfirmation? Questions = null, string? Code = null, string? Message = null);

// Pytanie przed zapisem (§4.3–4.4). Code: vat_sent (miesiąc wysłany), vat_period (inny miesiąc), vat_left (ewidencja zostaje
// bez zmian), vat_out (dokument wypada z ewidencji), vat_recalculated, ledger_period, ledger_left, ledger_out, mixed_values, document_removal, document_sent, number_gap.
public sealed record DocumentQuestion(string Code, string Message)
{
    public const string NumberGap = "number_gap", Sent = "document_sent", Imported = "document_imported";
    // Tylko document_removal: z dokumentem znikną jego wpisy w rejestrze VAT, księdze albo ewidencji przychodów.
    public bool InRegisters { get; init; }
    // ADR-092 §11.24, tylko number_gap: numer, którego dotyczy luka, i zmiany, które ją usuną (null — nie da się albo nie ma czego przenumerować).
    public string? Field { get; init; }
    public DocumentNumberChange[]? Renumber { get; init; }
}

// ADR-092 §11.29: usunięcie wielu dokumentów, każdy w osobnej transakcji. Preview niczego nie usuwa: przy każdym dokumencie podaje pytania ze znacznikiem
// zgody (Agreement przy usuwaniu) albo powód odmowy. Together — wszystkie dokumenty usuwane razem, także z innych porcji (tylko Preview).
public sealed record DocumentRemovalItem(int DocumentId, string RowVersion, string? Agreement = null);
public sealed record DocumentRemovalRequest(DocumentRemovalItem[] Items, bool Preview = false, int[]? Together = null);
public sealed record DocumentRemovalResult(int DocumentId, bool Removed = false, DocumentConfirmation? Questions = null, string? Code = null, string? Message = null);

// Odpowiedź na pytania: zgoda i numery, dla których następne dokumenty mają być przenumerowane.
public sealed record DocumentAgreement(string Token, string[] Renumber);

// Treść odpowiedzi 409 confirmation_required; ponów to samo żądanie z Agreement = Token.
public sealed record DocumentConfirmation(string Token, DocumentQuestion[] Questions)
{
    public const string Code = "confirmation_required";
}

// Liczby przy zakładkach miesięcy (§3.4): wszystkie i „do uzupełnienia” (§4.5); Period null — dokumenty bez daty.
public sealed record DocumentMonthsRequest(string DateKind, int From, int To);
public sealed record DocumentMonthCount(int? Period, int Total, int Incomplete);
