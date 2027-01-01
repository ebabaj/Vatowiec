namespace Vatowiec.Core.Domain;

// ADR-080 §4.3: zatwierdzony odpowiednik pozycji słownika starego programu. Wiersz istnieje = użytkownik zatwierdził; puste pole docelowe też jest decyzją
// (np. kategoria bez ujęcia w księdze).
public sealed class LegacyMapping : ITrackedEntity
{
    public int Id { get; private set; }
    public string Kind { get; set; } = "";
    public string SourceKey { get; set; } = "";
    public int? DocumentKindId { get; set; }
    // Faktury do paragonów — dokumenty tego rodzaju dostają oznaczenie FP.
    public bool IsReceiptInvoice { get; set; }
    public int? AccountingCategoryId { get; set; }
    public int? VatCategoryId { get; set; }
    public int? VatRateId { get; set; }
    public int? VatRegisterId { get; set; }
    public string? CountryCode { get; set; }
    // Nazwa pola własnego (ADR-089); puste — „nie przenoś”.
    public string? OwnFieldName { get; set; }
    public DateTimeOffset CreatedAtUtc { get; private set; }
    public DateTimeOffset UpdatedAtUtc { get; private set; }
    public byte[] RowVersion { get; private set; } = [];
}

// ADR-080 §4.4: decyzja użytkownika o kontrahencie starego programu, zanim zostanie przeniesiony.
public sealed class LegacyContractorDecision : ITrackedEntity
{
    public int Id { get; private set; }
    public string SourceKey { get; set; } = "";
    public string Action { get; set; } = "";
    public int? ContractorId { get; set; }
    public string? SameAsKey { get; set; }
    public string? Code { get; set; }
    // ADR-112: numer z kraju UE bez prefiksu — true: numer VAT UE, false: krajowy numer podatkowy; null — pytanie nie dotyczy kontrahenta.
    public bool? IsVatEu { get; set; }
    public DateTimeOffset CreatedAtUtc { get; private set; }
    public DateTimeOffset UpdatedAtUtc { get; private set; }
    public byte[] RowVersion { get; private set; } = [];
}

// ADR-080 §4.5 i §4.9: decyzja o dokumencie starego programu — do przeniesienia, potem wiersz znika. DocumentId bez klucza obcego: usunięcie dokumentu
// unieważnia decyzję, a nie jest przez nią blokowane.
public sealed class LegacyDocumentDecision : ITrackedEntity
{
    public int Id { get; private set; }
    public string SourceKey { get; set; } = "";
    public string Action { get; set; } = "";
    public int? DocumentId { get; set; }
    public DateTimeOffset CreatedAtUtc { get; private set; }
    public DateTimeOffset UpdatedAtUtc { get; private set; }
    public byte[] RowVersion { get; private set; } = [];
}

// ADR-080 §4.6: historia rozliczeń VAT starego programu (PVAT) — tylko do wglądu i jako podpowiedź nadwyżki pierwszej deklaracji po przejściu (P_39).
// Period — miesiąc albo ostatni miesiąc kwartału (IsQuarterly).
public sealed class LegacyVatSettlement : ITrackedEntity
{
    public int Id { get; private set; }
    public int Period { get; set; }
    public bool IsQuarterly { get; set; }
    public decimal OutputTax { get; set; }
    public decimal InputTax { get; set; }
    public decimal CarryForward { get; set; }
    public int ImportBatchId { get; set; }
    public DateTimeOffset CreatedAtUtc { get; private set; }
    public DateTimeOffset UpdatedAtUtc { get; private set; }
    public byte[] RowVersion { get; private set; } = [];
}

// ADR-080 §2 pkt 3: trwałe powiązanie rekordu starego programu z rekordem Vatowca. SourceHash — skrót przeniesionych pól: inny skrót przy kolejnej paczce
// znaczy, że rekord zmieniono w starym programie. IsCreated — rekord założył import (false — połączono z istniejącym).
public sealed class LegacyRecordLink : ITrackedEntity
{
    public int Id { get; private set; }
    public string SourceTable { get; set; } = "";
    public string SourceKey { get; set; } = "";
    public byte[] SourceHash { get; set; } = [];
    public string TargetType { get; set; } = "";
    public int TargetId { get; set; }
    public bool IsCreated { get; set; }
    public int ImportBatchId { get; set; }
    public DateTimeOffset CreatedAtUtc { get; private set; }
    public DateTimeOffset UpdatedAtUtc { get; private set; }
    public byte[] RowVersion { get; private set; } = [];
}
