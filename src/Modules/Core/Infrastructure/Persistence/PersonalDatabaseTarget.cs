using Microsoft.Data.SqlClient;
using Vatowiec.SharedContracts;

namespace Vatowiec.Core.Infrastructure.Persistence;

// A target belongs to one installation, never a wildcard LocalDB/SQL Express profile.
public sealed class PersonalDatabaseTarget(Guid installationId)
{
    public const string Edition = "Personal";
    public Guid InstallationId { get; } = installationId != Guid.Empty ? installationId : throw new ArgumentException("Brak identyfikatora instalacji.");
    public string Instance => "VatowiecPersonal_" + InstallationId.ToString("N");
    public string Server => @"(localdb)\" + Instance;
    public string System => "Vatowiec_Personal_" + InstallationId.ToString("N") + "_System";
    // Nazwa bazy pierwszej firmy w instalacjach 0.1.x; ADR-091: nowe firmy mają nazwy jak w sieci (CompanyDatabaseNames).
    public string LegacyCompany => "Vatowiec_Personal_" + InstallationId.ToString("N") + "_Company";
    // Prywatna instancja należy w całości do tej instalacji, więc ograniczamy nazwy do baz VATowca, bez bazy systemowej.
    public bool IsCompany(string? database) => database == LegacyCompany || CompanyDatabaseNames.IsProjectDatabase(database);
    public void Validate(string? value, bool system)
    {
        var c = new SqlConnectionStringBuilder(value);
        if (!OperatingSystem.IsWindows() || !string.Equals(c.DataSource, Server, StringComparison.OrdinalIgnoreCase) ||
            !(system ? c.InitialCatalog == System : IsCompany(c.InitialCatalog)) ||
            !c.IntegratedSecurity || c.UserID.Length != 0 || c.Password.Length != 0 || c.AttachDBFilename.Length != 0 ||
            c.Encrypt == SqlConnectionEncryptOption.Optional)
            throw new InvalidOperationException("Nieprawidłowy cel prywatnej instalacji Personal.");
    }
    // Pula połączeń tylko dla pracującego serwera; kreator i aktualizacja otwierają i zamykają połączenia od razu.
    public string Connection(string database, bool pooling = false)
    {
        if (database != System && database != "master" && !IsCompany(database)) throw new InvalidOperationException("Niedozwolona baza Personal.");
        return new SqlConnectionStringBuilder
        {
            DataSource = Server,
            InitialCatalog = database,
            IntegratedSecurity = true,
            Encrypt = SqlConnectionEncryptOption.Mandatory,
            TrustServerCertificate = true,
            Pooling = pooling,
            ConnectTimeout = 60 // Pierwsze połączenie uruchamia silnik LocalDB, na wolnym komputerze dłużej niż 15 s.
        }.ConnectionString;
    }
}
