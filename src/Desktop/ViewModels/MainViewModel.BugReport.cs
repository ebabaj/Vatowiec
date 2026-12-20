using System.Text.Json;
using Vatowiec.Desktop.Services;
using Vatowiec.SharedContracts;
using Vatowiec.SharedContracts.BugReports;
using Vatowiec.SharedContracts.Diagnostics;

namespace Vatowiec.Desktop.ViewModels;

// ADR-090: ostatni błąd, który może być winą programu — tylko w pamięci i tylko dopóki jego komunikat jest na ekranie.
// Z wyjątku od razu zostają bezpieczne dane (typy, kody, stos); jego treść nie jest przechowywana.
public sealed record CapturedError(string Message, BugReportError Details);

public sealed partial class MainViewModel
{
    private CapturedError? capturedError;
    private ProductVersionInfo? lastServerVersion;
    // Bez adresu usługi w kompilacji formularz tylko kopiuje zgłoszenie.
    private static readonly Lazy<IBugReportSender?> ReportSender = new(() => BugReportSender.Of(typeof(MainViewModel).Assembly));

    // Przycisk przy komunikacie: nieoczekiwany wyjątek, odpowiedź API 5xx albo nieczytelna odpowiedź.
    public bool CanReportError => capturedError is { } captured && captured.Message == message;

    private void CaptureForReport(Exception error, bool unexpected = false)
    {
        var api = error as ApiException;
        if (!unexpected && error is not JsonException && api is not { StatusCode: >= 500 }) return;
        capturedError = new(message, new(BugReportContract.FormatUtc(clock.GetUtcNow()), api?.Code, api?.StatusCode, null, api?.Operation, api?.CorrelationId,
            SafeStackTrace.Types(error), SafeStackTrace.Frames(error), null));
    }

    // Klucz ekranu z kodu programu — bez nazwy firmy, kontrahenta ani dokumentu.
    private string ReportScreen => IsLogin ? "Login" : IsCompanySelection ? "CompanySelection" : IsEditing ? "ContractorCard" : Current()?.Key ?? screen.ToString();

    /// <param name="fromMessage">Otwarte przyciskiem przy komunikacie — zgłoszenie dostaje opis tego błędu.</param>
    public BugReportViewModel CreateBugReport(bool fromMessage)
    {
        var captured = fromMessage && CanReportError ? capturedError : null;
        return new(new(ProductVersionInfo.Of(typeof(MainViewModel).Assembly), ReportScreen, captured, KnownReportValues(),
            api?.ServerVersion ?? lastServerVersion, () => ReadReportServer(captured?.Details.CorrelationId), ReportSender.Value));
    }

    // Wartości, które program zna i usuwa z tekstu użytkownika. Porównanie odbywa się tylko na tym komputerze.
    private string[] KnownReportValues() =>
        [.. companies.Select(x => x.Name).Concat([profile?.Name, selectedCompany?.Name, session?.UserName, UserName, Environment.UserName, Environment.MachineName,
            Uri.TryCreate(ApiAddress, UriKind.Absolute, out var address) ? address.Host : null]).OfType<string>().Distinct()];

    // Serwer może nie odpowiadać — wtedy zgłoszenie ma ostatnią znaną wersję i tyle, ile wie sam program.
    private async Task<BugReportServerInfo> ReadReportServer(string? correlationId)
    {
        if (api is not { } client || session is null) return new();
        var about = Optional(client.About);
        var company = profile?.CompanyId is { } id ? Optional(() => client.CompanyAbout(id)) : Task.FromResult<CompanyDatabaseVersionResponse?>(null);
        var error = correlationId is null ? Task.FromResult<ServerErrorResponse?>(null) : Optional(() => client.ServerError(correlationId));
        return new(await about, (await company)?.CompanyMigration, await error);
    }

    private static async Task<T?> Optional<T>(Func<Task<T>> read) where T : class
    {
        try { return await read().WaitAsync(TimeSpan.FromSeconds(5)); }
        catch (Exception error) when (IsExpected(error) || error is NotSupportedException or TimeoutException or ObjectDisposedException) { return null; }
    }
}
