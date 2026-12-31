namespace Vatowiec.SharedContracts;

// ADR-092 §11.30: dokument, którego dotyczy importowana faktura, już jest. Text — dlaczego program pyta (np. „zmieniony w VATowcu, jest w rejestrze VAT (02.2026)”);
// Agreement — zgoda na zastąpienie treści dokładnie tego stanu dokumentu, odsyłana przy zapisie.
public sealed record ImportQuestion(string Text, string Agreement);

// Faktura do decyzji w podglądzie importu.
public sealed record ImportReplacement(string? Number, string? Counterparty, ImportQuestion Question);

public sealed record FakturaXlSaveRequest(string[]? Agreements = null);
