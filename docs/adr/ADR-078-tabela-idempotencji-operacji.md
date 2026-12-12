# ADR-078: Tabela idempotencji operacji — `core.IdempotentOperations`

Status: PRZYJĘTY (2026-12-12, decyzja właściciela: „zmień nazwę tabeli”) — wdrożony 2026-12-12 (§4)
Powiązane: [raport etapu stabilizacyjnego 3](../stabilizacja-etap-3.md) §6.3, §11 pkt 6 i §13.6; ADR-018 i ADR-019
(idempotencja tworzenia kontrahenta), ADR-031, ADR-049 pkt 7.1, ADR-069, ADR-072, ADR-076 (kolejne rodzaje operacji).

## 1. Kontekst

ADR-019 wprowadził tabelę `core.ContractorCreateOperations` w bazie każdej firmy: trwały, niezmienny wynik operacji
utworzenia kontrahenta dla klucza żądania (GUID), aktora i instalacji — po utracie odpowiedzi ponowione żądanie dostaje
zapisany wynik zamiast drugiego rekordu. Kolumna `OperationKind` pozwoliła używać tej samej tabeli dla kolejnych zapisów:
pozycji karty kontrahenta, rodzajów adresu, słowników kontrahentów i dokumentów, finansów kontrahenta, historii nazwy,
dokumentów, importu i ewidencji VAT, deklaracji i ich wysyłki. Nazwa sugerowała tylko tworzenie kontrahenta — przegląd
kodu i raport etapu 3 (§6.3) wskazały ją jako mylącą. Etap 3 wykluczał zmiany schematu, więc sprawę przekazano
właścicielowi (§11 pkt 6).

## 2. Decyzja

- Tabela nazywa się **`core.IdempotentOperations`**, encja `IdempotentOperation`, zbiór `CompanyDbContext.IdempotentOperations`.
- Kolumny, klucz główny (`ActorIssuerId`, `ActorId`, `OperationKind`, `OperationId`), wartości `OperationKind`, niezmienność
  wierszy (kontrola w `CompanyDbContext.SaveChanges`) i sposób użycia — bez zmian.
- Migracja firmy `IdempotentOperationsRename` zmienia nazwy (`sp_rename`) tabeli, klucza głównego, klucza obcego do
  `core.Contractors` i indeksu; **zachowuje wszystkie wiersze**. EF wygenerował usunięcie i utworzenie tabeli — zastąpione
  ręcznie, bo zgubiłoby zapisane wyniki (ponowione żądanie po migracji utworzyłoby drugi rekord).

## 3. Konsekwencje

- Wszystkie bazy firm (Network i Personal) wymagają migracji; API odrzuca bazę firmy z niezgodną historią migracji
  (`company_schema_incompatible`), więc migrację wykonuje się przed uruchomieniem nowej wersji API. Nowe firmy dostają
  ją przy zakładaniu (usługa Operations), starsze kopie — przy odtworzeniu (migracja w bazie roboczej).
- Migracja jest w jednej transakcji EF; `Down` przywraca dawne nazwy bez utraty danych.
- Dawne ADR (019, 020, 031, 069) i raporty zostają z historyczną nazwą; dokumenty bieżące (AGENTS.md, SPECYFIKACJA.md,
  mapa modułów, `database-per-company.md`, `contractor-finance.md`) podają nową nazwę z odnośnikiem do dawnej.
- Archiwalne migracje (`LegacyCompanyMigrations`) i wcześniejsze migracje firmy zachowują dawną nazwę — opisują historię
  schematu.

## 4. Wdrożenie (2026-12-12)

- Kod: encja `Vatowiec.Core.Domain.IdempotentOperation`, konfiguracja `IdempotentOperationConfiguration`, wszystkie
  endpointy i usługi zapisu, narzędzie `DatabaseTools` (lista tabel schematu), testy.
- Migracja firmy `20261212184918_IdempotentOperationsRename`; `has-pending-model-changes` — brak różnic modelu.
- Developerskie bazy firm z katalogu `Vatowiec_System` zmigrowane jawnie (AGENTS.md: bazy developerskie); liczba wierszy
  tabeli przed i po migracji porównana dla każdej bazy.
