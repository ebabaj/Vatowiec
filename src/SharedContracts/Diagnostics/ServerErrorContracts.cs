namespace Vatowiec.SharedContracts.Diagnostics;

/// <summary>Nagłówki odpowiedzi API potrzebne do opisu błędu (ADR-090). Wartości nie zawierają danych firmy.</summary>
public static class ApiDiagnosticHeaders
{
    /// <summary>Identyfikator żądania — ten sam, który zapisuje audyt.</summary>
    public const string CorrelationId = "X-Vatowiec-Correlation-Id";
    /// <summary>Metoda i wzorzec trasy, np. <c>POST /api/v1/companies/{companyId}/kpir</c> — bez wartości parametrów.</summary>
    public const string Operation = "X-Vatowiec-Operation";
    /// <summary>Wersja serwera, tylko dla zalogowanego (<see cref="ProductVersionInfo.ToHeader"/>).</summary>
    public const string ServerVersion = "X-Vatowiec-Server-Version";
}

/// <summary>Opis nieoczekiwanego błędu serwera dla użytkownika, którego żądanie się nie powiodło. Bez treści wyjątku.</summary>
public sealed record ServerErrorResponse(string CorrelationId, DateTimeOffset OccurredAtUtc, string? Operation,
    string[] ExceptionTypes, int? SqlNumber, StackFrameInfo[] Frames);
