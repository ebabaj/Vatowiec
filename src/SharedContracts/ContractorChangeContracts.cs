namespace Vatowiec.SharedContracts;

// ADR-092 §11.9: historia zmian kontrahenta (audit.ContractorChanges) do odczytu na karcie — wiersz na każde zmienione pole.
// Before/After to wartości opisane po polsku; „Dodano” ma tylko After. PESEL trafia tu wyłącznie z prawem ManageContractorPesel.
public sealed record ContractorChangeItem(Guid ChangeId, DateTimeOffset At, string Actor, string Subject, string Field, string? Before, string? After);

// Offset i Limit liczą zdarzenia (zapisy), nie wiersze; HasMore — są starsze zdarzenia.
public sealed record ContractorChangesResponse(int ContractorId, ContractorChangeItem[] Rows, bool HasMore);
