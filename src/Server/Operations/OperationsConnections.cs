using Microsoft.Data.SqlClient;
using Vatowiec.Core.Domain;
using Vatowiec.Core.Infrastructure.Persistence;
using Vatowiec.SharedContracts;

namespace Vatowiec.Operations;

// Błąd operacji z kodem bez treści SQL i sekretów. Reconcile = stan fizyczny niezgodny z planem.
public sealed class OperationFailure(string code, bool reconcile) : Exception(code)
{
    public string Code { get; } = code;
    public bool Reconcile { get; } = reconcile;
}

// Połączenia procesu technicznego: osobne profile OperationsConnections:{klucz} z tożsamością DDL.
// Konto zwykłego API (CompanyConnections) nie ma tych uprawnień.
public sealed class OperationsConnections(IConfiguration configuration, IHostEnvironment environment)
{
    public string Master(CompanyOperation operation)
    {
        var connection = Build(operation);
        connection.InitialCatalog = "master";
        return connection.ConnectionString;
    }

    public string Company(CompanyOperation operation) => Database(operation, operation.DatabaseName);

    // Konkretna baza na serwerze operacji (np. robocza baza odtworzenia), zawsze przez politykę połączeń.
    public string Database(CompanyOperation operation, string database)
    {
        if (!CompanyDatabaseNames.IsSafeIdentifier(database))
            throw new OperationFailure("database_name_invalid", reconcile: true);
        var connection = Build(operation);
        connection.InitialCatalog = database;
        try { DatabaseConnectionPolicy.ValidateCompany(connection.ConnectionString, environment.IsDevelopment()); }
        catch (InvalidOperationException) { throw new OperationFailure("server_profile_policy", reconcile: false); }
        return connection.ConnectionString;
    }

    // ADR-055: baza zarejestrowanej firmy (zadania cykliczne, np. pobieranie z KSeF) — ta sama polityka połączeń.
    public string Company(CompanyDatabaseRegistration registration)
    {
        if (!CompanyDatabaseNames.IsSafeIdentifier(registration.DatabaseName))
            throw new OperationFailure("database_name_invalid", reconcile: false);
        var connection = Build(registration.ConnectionProfileKey, registration.ServerName);
        connection.InitialCatalog = registration.DatabaseName;
        try { DatabaseConnectionPolicy.ValidateCompany(connection.ConnectionString, environment.IsDevelopment()); }
        catch (InvalidOperationException) { throw new OperationFailure("server_profile_policy", reconcile: false); }
        return connection.ConnectionString;
    }

    private SqlConnectionStringBuilder Build(CompanyOperation operation) => Build(operation.ConnectionProfileKey, operation.ServerName);

    private SqlConnectionStringBuilder Build(string profileKey, string serverName)
    {
        var raw = configuration[$"OperationsConnections:{profileKey}"];
        if (string.IsNullOrWhiteSpace(raw)) throw new OperationFailure("server_profile_missing", reconcile: false);
        SqlConnectionStringBuilder connection;
        try { connection = new SqlConnectionStringBuilder(raw); }
        catch (ArgumentException) { throw new OperationFailure("server_profile_invalid", reconcile: false); }
        if (!string.Equals(connection.DataSource, serverName, StringComparison.OrdinalIgnoreCase))
            throw new OperationFailure("server_profile_mismatch", reconcile: false);
        if (connection.Encrypt == SqlConnectionEncryptOption.Optional || connection.AttachDBFilename.Length != 0)
            throw new OperationFailure("server_profile_policy", reconcile: false);
        return connection;
    }
}
