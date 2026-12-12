namespace Vatowiec.Core.Domain;

// Idempotencja zapisów (ADR-018, ADR-078): trwały i niezmienny wynik operacji dla klucza żądania (GUID) i rodzaju
// operacji (`OperationKind`: kontrahent, pozycje karty, słowniki, dokumenty, ewidencja VAT, deklaracje i ich wysyłka).
// Ponowione żądanie z tym samym kluczem dostaje zapisany wynik zamiast drugiego zapisu.
public sealed class IdempotentOperation
{
    private IdempotentOperation() { }
    public IdempotentOperation(Guid operationId, Guid actorId, Guid actorIssuerId,
        string requestHash, int? contractorId, string responseJson, string operationKind = "Contractor")
    {
        OperationId = EntityText.Id(operationId, nameof(operationId));
        ActorId = EntityText.Id(actorId, nameof(actorId));
        ActorIssuerId = EntityText.Id(actorIssuerId, nameof(actorIssuerId));
        RequestHash = requestHash;
        ContractorId = contractorId;
        ResponseJson = responseJson;
        OperationKind = operationKind;
    }
    public Guid OperationId { get; private set; }
    public Guid ActorId { get; private set; }
    public Guid ActorIssuerId { get; private set; }
    public string RequestHash { get; private set; } = null!;
    public int? ContractorId { get; private set; }
    public string OperationKind { get; private set; } = "Contractor";
    public string ResponseJson { get; private set; } = null!;
}
