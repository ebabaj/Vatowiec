using System.Globalization;
using System.Text.Json;
using System.Text.Json.Nodes;
using System.Text.Json.Serialization;
using Vatowiec.SharedContracts.Diagnostics;

namespace Vatowiec.SharedContracts.BugReports;

// ADR-090: zgłoszenie błędu według kontraktu contracts/bug-reports/v1 (wspólnego z usługą zgłoszeń w PHP). Reguły anonimizacji
// i schemat są danymi kontraktu, wbudowanymi w program — nie powtarzaj ich w kodzie.
public static class BugReportContract
{
    public const string Version = "vatowiec-report/1";

    private static readonly JsonSerializerOptions Json = new(JsonSerializerDefaults.Web) { DefaultIgnoreCondition = JsonIgnoreCondition.WhenWritingNull };

    internal static string Resource(string name)
    {
        using var stream = typeof(BugReportContract).Assembly.GetManifestResourceStream("Vatowiec.BugReports." + name)
            ?? throw new InvalidOperationException("Brak wbudowanego pliku kontraktu zgłoszeń.");
        using var reader = new StreamReader(stream);
        return reader.ReadToEnd();
    }

    /// <summary>Informacje diagnostyczne ograniczone do pól i wzorów kontraktu; wartości niezgodne są pomijane.</summary>
    public static JsonObject ToJson(BugReportDiagnostics diagnostics) =>
        BugReportSchema.KeepAllowed(JsonSerializer.SerializeToNode(diagnostics, Json)!.AsObject());

    public static string FormatUtc(DateTimeOffset value) => value.UtcDateTime.ToString("yyyy-MM-dd'T'HH:mm:ss'Z'", CultureInfo.InvariantCulture);
}

public sealed record BugReportDiagnostics(BugReportProgram? Client = null, BugReportProgram? Server = null, BugReportDatabase? Database = null,
    BugReportSystem? System = null, string? Screen = null, string? Place = null, string? OpenedFrom = null, BugReportError? Error = null);

/// <summary>Skąd użytkownik otworzył formularz.</summary>
public static class BugReportOrigins
{
    public const string Menu = "menu";
    public const string Login = "login";
    public const string Message = "message";
}

public sealed record BugReportProgram(string? Version, string? Commit, string? Build, string? Source = null)
{
    public const string Current = "current";
    public const string LastKnown = "last-known";
}

public sealed record BugReportDatabase(int? Schema, string? SystemMigration, string? CompanyMigration);

public sealed record BugReportSystem(string? Os, string? Architecture, string? Runtime);

public sealed record BugReportError(string? OccurredAtUtc, string? Code, int? HttpStatus, int? SqlNumber, string? Operation, string? CorrelationId,
    string[]? ExceptionTypes, StackFrameInfo[]? ClientFrames, StackFrameInfo[]? ServerFrames);
