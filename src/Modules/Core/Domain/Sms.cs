namespace Vatowiec.Core.Domain;

// ADR-105 §4: jedno konto SMS-fly na instalację (baza System). Klucz zaszyfrowany kluczem publicznym usługi Operations; API go nie odczyta.
public sealed class SmsConfiguration
{
    public int Id { get; private set; } = 1;
    public byte[]? ProtectedApiKey { get; set; }
    // Zostaje po usunięciu klucza: usługa musi jeszcze zakończyć zlecenia, które na niego czekały.
    public DateTimeOffset? KeySavedAtUtc { get; set; }
    public string? SenderName { get; set; }
    public byte[] RowVersion { get; private set; } = [];
}

// Zlecenie „Sprawdź połączenie” (API ustawia RequestedAtUtc) i jego wynik (zapisuje usługa Operations).
public sealed class SmsGatewayState
{
    public int Id { get; private set; } = 1;
    public DateTimeOffset? RequestedAtUtc { get; set; }
    public DateTimeOffset? CheckedAtUtc { get; set; }
    public string? Problem { get; set; }
    public decimal? Balance { get; set; }
    public string? SenderNames { get; set; } // po jednej w wierszu
    public decimal? PartPrice { get; set; }
}

// Baza firmy: włącznik, domyślnie wyłączony.
public sealed class SmsSettings
{
    public int Id { get; private set; } = 1;
    public bool IsEnabled { get; set; }
    public string? SenderName { get; set; }
    public byte[] RowVersion { get; private set; } = [];
}

// ADR-104 §5 pkt 9, ADR-105 §3.3: SMS o podatkach do jednego właściciela. Odbiorcy, treści i autora nie zmienia się po zapisaniu (wyzwalacz) — zmienia się tylko
// przebieg wysyłki. ContactId bez FK: usunięcie kontaktu nie może zależeć od dawnych wiadomości.
public sealed class TaxNotification
{
    public int Id { get; private set; }
    public int ContactId { get; set; }
    public string Recipient { get; set; } = "";
    public string PhoneNumber { get; set; } = "";
    public string Text { get; set; } = "";
    public byte Parts { get; set; }
    public string Provider { get; set; } = "";
    public string SenderName { get; set; } = "";
    public DateTimeOffset CreatedAtUtc { get; set; }
    public Guid ActorId { get; set; }
    public Guid ActorIssuerId { get; set; }
    public string ActorName { get; set; } = "";
    public List<TaxNotificationDeadline> Deadlines { get; private set; } = [];

    public string Status { get; set; } = "Queued"; // SharedContracts.SmsStatuses
    public string? StatusCode { get; set; } // dosłowny kod serwisu
    public string? StatusText { get; set; }
    public DateTimeOffset StatusAtUtc { get; set; }
    public string? ProviderMessageId { get; set; }
    public decimal? Cost { get; set; }
    // Zapisane przed pierwszą próbą: powtórzyć wolno tylko to samo zapytanie i tylko przez krótki czas (ADR-105 §3.1).
    public byte[]? RequestHash { get; set; }
    public DateTimeOffset? FirstAttemptAtUtc { get; set; }
    public DateTimeOffset? LastAttemptAtUtc { get; set; }
    public DateTimeOffset? AcceptedAtUtc { get; set; }
    public DateTimeOffset? NextAttemptAtUtc { get; set; }
    public byte[] RowVersion { get; private set; } = [];
}

// Termin i kwota podane w wiadomości. TaxpayerId — właściciel, którego to podatek; puste — podatek firmy (VAT).
public sealed class TaxNotificationDeadline
{
    public int Id { get; private set; }
    public int NotificationId { get; private set; }
    public string Kind { get; set; } = "";
    public int Period { get; set; }
    public int? TaxpayerId { get; set; }
    public DateOnly Date { get; set; }
    public decimal Amount { get; set; }
}
