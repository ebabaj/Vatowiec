namespace Vatowiec.Core.Domain;

// ADR-083: własny szablon wydruku instalacji (brak wiersza — obowiązuje szablon domyślny programu).
public sealed class PrintTemplate
{
    private PrintTemplate() { }
    public PrintTemplate(string code, string content, DateTimeOffset updatedAtUtc, string updatedBy)
    {
        Code = code; Content = content; UpdatedAtUtc = updatedAtUtc; UpdatedBy = updatedBy;
    }
    public string Code { get; private set; } = "";
    public string Content { get; private set; } = "";
    public DateTimeOffset UpdatedAtUtc { get; private set; }
    public string UpdatedBy { get; private set; } = "";
    public byte[] RowVersion { get; private set; } = [];
    public void Update(string content, DateTimeOffset updatedAtUtc, string updatedBy)
    {
        Content = content; UpdatedAtUtc = updatedAtUtc; UpdatedBy = updatedBy;
    }
}

// Niezmienna historia zmian szablonów: treść przed i po (null — szablon domyślny).
public sealed class PrintTemplateChange
{
    private PrintTemplateChange() { }
    public PrintTemplateChange(string code, Guid actorId, Guid actorIssuerId, string actorName, DateTimeOffset occurredAtUtc,
        string? beforeContent, string? afterContent)
    {
        Code = code; ActorId = actorId; ActorIssuerId = actorIssuerId; ActorName = actorName; OccurredAtUtc = occurredAtUtc;
        BeforeContent = beforeContent; AfterContent = afterContent;
    }
    public long Id { get; private set; }
    public string Code { get; private set; } = "";
    public Guid ActorId { get; private set; }
    public Guid ActorIssuerId { get; private set; }
    public string ActorName { get; private set; } = "";
    public DateTimeOffset OccurredAtUtc { get; private set; }
    public string? BeforeContent { get; private set; }
    public string? AfterContent { get; private set; }
}
