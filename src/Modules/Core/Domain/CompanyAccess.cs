namespace Vatowiec.Core.Domain;

[Flags]
public enum CompanyPermission
{
    None = 0,
    ViewProfile = 1,
    ViewContractors = 2,
    EditContractors = 4,
    AcceptWarnings = 8,
    VerifyRegistries = 16,
    ManageCompanyIntegrations = 32,
    ViewExchangeRates = 64,
    ManageCurrencies = 128,
    // 256 — dawne ImportExchangeRates, wycofane w ADR-048 (kursy pobiera usługa Operations). Bit zarezerwowany.
    ManageContractorPesel = 512,
    ManageCompanyBackups = 1024,
    // ADR-049: dokumenty i ich słowniki.
    ViewDocuments = 2048,
    EditDocuments = 4096,
    // ADR-067: parametry podatkowe firmy (urzędy skarbowe, plik JPK_VAT).
    ManageCompanyTaxSettings = 8192,
    // ADR-076: wysyłka deklaracji przez bramkę JPK MF; nienadawane automatycznie (decyzja właściciela 2026-12-11).
    SubmitDeclarations = 16384,
    // ADR-105: SMS o podatkach do właściciela firmy; nienadawane automatycznie.
    SendSms = 32768
}

public sealed class CompanyAccess : ITrackedEntity
{
    private CompanyAccess() { }

    public CompanyAccess(Guid userId, Guid companyId, CompanyPermission permissions)
    {
        UserId = EntityText.Id(userId, nameof(userId));
        CompanyId = EntityText.Id(companyId, nameof(companyId));
        ChangePermissions(permissions);
    }

    public void ChangePermissions(CompanyPermission permissions)
    {
        var known = Enum.GetValues<CompanyPermission>().Aggregate(CompanyPermission.None, (all, item) => all | item);
        if (permissions == CompanyPermission.None || (permissions & ~known) != 0)
            throw new ArgumentException("Nieprawidłowe uprawnienia firmy.", nameof(permissions));
        Permissions = permissions;
    }

    public Guid UserId { get; private set; }
    public Guid CompanyId { get; private set; }
    public CompanyPermission Permissions { get; private set; }
    public DateTimeOffset CreatedAtUtc { get; private set; }
    public DateTimeOffset UpdatedAtUtc { get; private set; }
    public byte[] RowVersion { get; private set; } = [];
}
