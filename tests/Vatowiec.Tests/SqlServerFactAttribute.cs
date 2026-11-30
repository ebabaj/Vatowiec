namespace Vatowiec.Tests;

public sealed class SqlServerFactAttribute : FactAttribute
{
    public SqlServerFactAttribute()
    {
        if (SqlServerTestGate.SkipReason is { } reason) Skip = reason;
    }
}

public sealed class SqlServerTheoryAttribute : TheoryAttribute
{
    public SqlServerTheoryAttribute()
    {
        if (SqlServerTestGate.SkipReason is { } reason) Skip = reason;
    }
}

internal static class SqlServerTestGate
{
    public static string? SkipReason =>
        Environment.GetEnvironmentVariable("VATOWIEC_DATABASE_PER_COMPANY_SQL") != "1" ||
        Environment.GetEnvironmentVariable("VATOWIEC_DEMO_RESET_AUTHORIZED") != "1"
            ? "Wymaga tymczasowych baz testowych tworzonych przez DatabaseTools test (docs/database-per-company.md). Test SQL nie został wykonany."
            : null;
}
