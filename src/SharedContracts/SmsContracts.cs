namespace Vatowiec.SharedContracts;

// ADR-105: SMS o podatkach do zapłaty. Stany wysyłki w tax.TaxNotifications.
public static class SmsStatuses
{
    // Queued — czeka na usługę Operations; Sending — zapytanie wyszło, a odpowiedzi jeszcze nie ma. Unknown — SMS mógł wyjść i program sam go nie powtórzy.
    public const string Queued = "Queued", Sending = "Sending", Accepted = "Accepted", Sent = "Sent", Delivered = "Delivered", Undelivered = "Undelivered", NotSent = "NotSent", Unknown = "Unknown";
    public static readonly string[] All = [Queued, Sending, Accepted, Sent, Delivered, Undelivered, NotSent, Unknown];

    public static bool IsQueued(string status) => status is Queued or Sending;

    public static string Label(string? status) => status switch
    {
        Queued or Sending => "W kolejce",
        Accepted => "Przyjęty",
        Sent => "Wysłany",
        Delivered => "Doręczony",
        Undelivered => "Nie doręczono",
        NotSent => "Nie wysłano",
        Unknown => "Wynik nieustalony",
        _ => status ?? ""
    };
}

public static class SmsSender
{
    public const string Rule = "Nazwa nadawcy ma od 3 do 11 znaków: litery bez polskich znaków, cyfry, spacja, kropka albo myślnik — tak jak w koncie SMS-fly.";

    public static bool IsValid(string? name) => name is { Length: >= 3 and <= 11 } && name.Trim().Length == name.Length && name.Any(char.IsAsciiLetter) &&
        name.All(c => char.IsAsciiLetterOrDigit(c) || c is ' ' or '.' or '-' or '_' or '&');

    private static readonly HashSet<string> General = new(StringComparer.OrdinalIgnoreCase)
        { "Info", "Informacja", "SMS", "SMS Info", "InfoSMS", "Infolinia", "Wiadomosc", "Wiadomosci", "Powiadom", "Alert", "Test" };

    // Pierwsza prawdziwa wysyłka (2026-12-30): SMS-fly przyjął i doręczył SMS od „Info”, a telefon pokazał „Wiadomosc”. Kto podmienił nazwę, nie wiadomo.
    public static string? Warning(string? name) => name is not null && General.Contains(name)
        ? $"Nazwa nadawcy „{name}” jest ogólna. SMS-fly ją przyjmuje, ale telefon odbiorcy może pokazać inną, np. „Wiadomosc”. Zarejestruj w SMS-fly nazwę swojej firmy i wpisz ją w ustawieniach SMS." : null;
}

// --- Ustawienia instalacji: jedno konto SMS-fly (administrator) ---

// Wynik „Sprawdź połączenie”. IsPending — usługa Operations jeszcze nie odpowiedziała. PartPrice — cena jednej części SMS w Polsce.
public sealed record SmsGatewayStatus(bool IsPending, DateTimeOffset? CheckedAtUtc, string? Problem, decimal? Balance, string[] Senders, decimal? PartPrice);

public sealed record SmsInstallationResponse(bool KeyConfigured, DateTimeOffset? KeySavedAtUtc, string? SenderName, bool ServiceReady, SmsGatewayStatus Gateway, string RowVersion);

// ApiKey puste — klucz bez zmian.
public sealed record SaveSmsInstallationRequest(string? ApiKey, string? SenderName, string? RowVersion)
{
    public override string ToString() => nameof(SaveSmsInstallationRequest); // bez klucza
}

public sealed record DeleteSmsKeyRequest(string? RowVersion, bool Confirm);

// --- Ustawienia firmy ---

// InstallationReady — administrator zapisał klucz; DefaultSender — nadawca, gdy firma nie poda własnego.
public sealed record SmsCompanyResponse(Guid CompanyId, bool IsEnabled, string? SenderName, bool InstallationReady, string? DefaultSender, string? RowVersion)
{
    public string DateFormat { get; init; } = SmsDates.Default;
    public SmsItem[] Items { get; init; } = SmsItems.BuiltIn; // najpierw należności programu, potem własne zmienne
    public SmsTemplate[] Templates { get; init; } = [];
    public int DaysBefore { get; init; } = SmsSchedule.DefaultDays; // dni robocze przed terminem
    public TimeOnly SendTime { get; init; } = SmsSchedule.DefaultTime;
}

// Pola puste (null) zostają bez zmian. Templates — cała lista: szablon, którego w niej nie ma, zostaje usunięty.
public sealed record SaveSmsCompanyRequest(bool IsEnabled, string? SenderName, string? RowVersion)
{
    public string? DateFormat { get; init; }
    public SmsItem[]? Items { get; init; }
    public SmsTemplate[]? Templates { get; init; }
    public int? DaysBefore { get; init; }
    public TimeOnly? SendTime { get; init; }
}

// --- Wysyłka z ekranu „Terminy podatkowe” ---

// Termin w wiadomości. Date i Amount — to, co widział użytkownik; serwer sprawdza je z kalendarzem przed zapisem.
public sealed record TaxSmsDeadline(string? Kind, int Period, int? ContactId, DateOnly Date, decimal? Amount, string? Title = null)
{
    // Kwota w zapisie wybranym dla tej należności — panel sprawdza, czy treść ją podaje.
    public string? AmountText { get; init; }

    public static TaxSmsDeadline Of(TaxDeadline x) => new(x.Kind, x.Period, x.ContactId, x.Date, x.Amount, x.Title);
}

// Jedna wiadomość do jednego właściciela. Own — jego podatek dochodowy, Vat — wpłata VAT firmy; każdą treść podaje serwer, a użytkownik może ją poprawić.
public sealed record TaxSmsDraft(int ContactId, string Recipient, string? Phone, string? Problem, TaxSmsDeadline[] Own, string? OwnText, TaxSmsDeadline[] Vat, string? VatText, TaxSmsItem[] Previous);

// Wartość własnej zmiennej wpisana przez operatora przy przygotowaniu wiadomości; pole według rodzaju zmiennej.
public sealed record TaxSmsValue(string? Code, decimal? Amount = null, string? Text = null, DateOnly? Date = null);

// TemplateId puste — szablon domyślny firmy, 0 — szablon programu.
public sealed record TaxSmsPreviewRequest(TaxSmsDeadline[]? Deadlines, int? TemplateId = null, TaxSmsValue[]? Values = null);

public sealed record TaxSmsPreview(string? Problem, string[] Notes, string? SenderName, decimal? PartPrice, TaxSmsDraft[] Drafts)
{
    public SmsTemplate[] Templates { get; init; } = []; // do wyboru, bez treści
    public int TemplateId { get; init; }
    public SmsItem[] Fields { get; init; } = []; // własne zmienne użyte w tym szablonie
    // Propozycja wysyłki z ustawień firmy.
    public int DaysBefore { get; init; } = SmsSchedule.DefaultDays;
    public TimeOnly SendTime { get; init; } = SmsSchedule.DefaultTime;
}

public sealed record TaxSmsMessage(int ContactId, string? Phone, string? Text, TaxSmsDeadline[]? Deadlines, bool Repeat = false)
{
    public DateTimeOffset? SendAt { get; init; } // puste — wyślij teraz
}

public sealed record TaxSmsRequest(Guid OperationId, TaxSmsMessage[]? Messages)
{
    public const int MaxDeadlines = 24, MaxMessages = 20;
}

public sealed record TaxSmsItem(int Id, int ContactId, string Recipient, string Status, string? StatusText, DateTimeOffset CreatedAtUtc, DateTimeOffset StatusAtUtc, int Parts, decimal? Cost, string Author)
{
    public DateTimeOffset? ScheduledAt { get; init; } // puste — wysłany od razu
    public bool IsPlanned { get; init; } // przekazany do serwisu, a zaplanowana chwila jeszcze nie nadeszła
}

// SMS przy terminie: najnowszy do każdego odbiorcy, z kwotą, o której go powiadomiono.
public sealed record TaxDeadlineSms(TaxSmsItem Message, decimal Amount);
