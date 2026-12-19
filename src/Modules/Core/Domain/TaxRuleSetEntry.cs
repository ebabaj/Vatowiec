namespace Vatowiec.Core.Domain;

// ADR-086 §4: własny zestaw reguł podatkowych instalacji — szkic albo zestaw zatwierdzony. Treść (SharedContracts.TaxRuleSet) w ContentJson;
// forma i okresy są powtórzone do wyszukiwania. Reguły programu są w kodzie i do bazy nie trafiają.
public sealed class TaxRuleSetEntry
{
    public const string Draft = "Draft";
    public const string Approved = "Approved";

    private TaxRuleSetEntry() { }

    public TaxRuleSetEntry(string form, int fromPeriod, int toPeriod, string name, string contentJson, int? replacesId, DateTimeOffset updatedAtUtc, string updatedBy)
    {
        ReplacesId = replacesId;
        Change(form, fromPeriod, toPeriod, name, contentJson, updatedAtUtc, updatedBy);
    }

    public int Id { get; private set; }
    public string Status { get; private set; } = Draft;
    public string Form { get; private set; } = "";
    public int FromPeriod { get; private set; }
    public int ToPeriod { get; private set; }
    public string Name { get; private set; } = "";
    public string ContentJson { get; private set; } = "";
    // Zatwierdzony zestaw, z którego powstał szkic — zatwierdzenie szkicu go zastępuje.
    public int? ReplacesId { get; private set; }
    public DateTimeOffset UpdatedAtUtc { get; private set; }
    public string UpdatedBy { get; private set; } = "";
    public byte[] RowVersion { get; private set; } = [];

    public void Change(string form, int fromPeriod, int toPeriod, string name, string contentJson, DateTimeOffset updatedAtUtc, string updatedBy)
    {
        if (Status != Draft) throw new InvalidOperationException("Zatwierdzonego zestawu reguł nie zmienia się — poprawia się jego kopię.");
        (Form, FromPeriod, ToPeriod, Name, ContentJson, UpdatedAtUtc, UpdatedBy) = (form, fromPeriod, toPeriod, name, contentJson, updatedAtUtc, updatedBy);
    }

    public void Approve(DateTimeOffset updatedAtUtc, string updatedBy) => (Status, ReplacesId, UpdatedAtUtc, UpdatedBy) = (Approved, null, updatedAtUtc, updatedBy);
}

// Niezmienna historia zestawów: treść przed i po (null — zestawu nie było albo go usunięto).
public sealed class TaxRuleSetChange
{
    private TaxRuleSetChange() { }

    public TaxRuleSetChange(int setId, string operation, Guid actorId, Guid actorIssuerId, string actorName, DateTimeOffset occurredAtUtc, string? beforeJson, string? afterJson)
    {
        SetId = setId; Operation = operation; ActorId = actorId; ActorIssuerId = actorIssuerId; ActorName = actorName; OccurredAtUtc = occurredAtUtc;
        BeforeJson = beforeJson; AfterJson = afterJson;
    }

    public long Id { get; private set; }
    public int SetId { get; private set; }
    public string Operation { get; private set; } = "";
    public Guid ActorId { get; private set; }
    public Guid ActorIssuerId { get; private set; }
    public string ActorName { get; private set; } = "";
    public DateTimeOffset OccurredAtUtc { get; private set; }
    public string? BeforeJson { get; private set; }
    public string? AfterJson { get; private set; }
}
