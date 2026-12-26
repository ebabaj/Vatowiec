# ADR-097 — dokumenty i historia kontaktów na karcie kontrahenta

Status: **PROPOZYCJA, ODŁOŻONA** 2026-12-26 (właściciel: „zostawiamy na później”), nic nie wdrożono. Podstawa: decyzje właściciela 2026-12-25 („historia kontaktów — na pewno
w kartotece kontrahentów”) i 2026-12-26 („notatki z datą, rodzaj kontaktu i przypomnienie o terminie. Przede wszystkim chcę mieć wszystkie dokumenty
kontrahenta”).
Powiązane: ADR-059, ADR-060 i ADR-062 (karta kontrahenta), ADR-067 (słowniki kartoteki), ADR-092 §11.9 i §11.21 (układ karty, „Dokumenty kontrahenta”).

## 1. Dokumenty kontrahenta

Przycisk „Dokumenty kontrahenta” w kartotece i na karcie już działa (ADR-092 §11.21): otwiera listę dokumentów ze wszystkich okresów. Nowe jest to,
że dokumenty widać **od razu na karcie**, bez przechodzenia na inny ekran.

1. **Zakładka „Dokumenty” jest pierwsza** i otwiera się razem z podglądem karty (dziś otwierają się „Adresy”). Lista obejmuje wszystkie okresy,
   od najnowszych, doczytywana przy przewijaniu. Liczba dokumentów jest na pasku stanu.
2. Kryterium jest to samo co przycisku: kontrahent jest stroną w dowolnej roli albo wystawcą (`DocumentSearchRequest.ContractorId`).
3. Kolumny, sortowanie, autofiltr i edycja w komórkach są te same co na liście dokumentów. Ctrl+O otwiera dokument, a „Zamknij” wraca na kartę.
4. Zakładkę widać tylko z prawem odczytu dokumentów. Karta otwarta z dokumentu (ADR-061) jej nie ma, tak jak nie ma przycisku.
5. Przycisk zostaje: daje pełny ekran ze szczegółami dokumentu pod listą.

Dokumenty jednostek podrzędnych nie wchodzą na listę jednostki nadrzędnej: `ParentId` służy tylko grupowaniu (ADR-018).

## 2. Historia kontaktów

Zakładka **„Historia kontaktów”**, zaraz po „Dokumenty”: tabela od najnowszych wpisów, z edycją w komórkach i operacją „Nowy wpis”. Dotychczasowa
zakładka „Kontakty” (osoby, telefony, adresy e-mail) zostaje bez zmian.

Tabela `core.ContractorNotes` w bazie firmy:

| Kolumna | Typ | Znaczenie |
|---|---|---|
| `Id` | `int IDENTITY` | klucz |
| `ContractorId` | `int NOT NULL` | kontrahent |
| `NoteDate` | `date NOT NULL` | data kontaktu, program wpisuje dzisiejszą, można ją zmienić |
| `KindId` | `int NULL` | rodzaj kontaktu ze słownika |
| `Text` | `nvarchar(4000) NULL` | treść notatki |
| `ReminderDate` | `date NULL` | termin przypomnienia |
| `ReminderDoneAt` | `datetimeoffset NULL` | kiedy załatwione, puste — nadal przypomina |
| `AuthorId`, `AuthorName` | jak w audycie | kto dodał wpis, bez powiązania z kontem centralnym |
| `RowVersion` | `rowversion` | wykrywanie zmian innego użytkownika |

- **Rodzaje kontaktu** to otwarty słownik `ref.ContactKinds`, jak stanowiska kontaktów (ADR-067). Na start: Telefon, E-mail, Spotkanie, List, Inne.
- **Prawa:** odczyt `ViewContractors`, zapis `EditContractors`. Nowego prawa nie ma.
- **Zmiany i usuwanie:** wpis wolno poprawić i usunąć po potwierdzeniu. Każda zmiana, także usunięta treść, zostaje w „Historii zmian” kontrahenta.
- Treść notatek nie trafia do logów, zgłoszeń błędów ani usług zewnętrznych.

## 3. Przypomnienia

1. **Na pulpicie firmy** lista „Przypomnienia”: zaległe i dzisiejsze, od najstarszego. Pokazuje termin, kontrahenta, rodzaj, treść i autora.
2. Operacje: „Załatwione”, „Przełóż termin” i przejście do karty kontrahenta.
3. **Liczba przy pozycji „Kontrahenci” w menu** (`SideMenu.Badge`, jak przy fakturach z KSeF). Bez przypomnień liczby nie ma.
4. Przypomnienie znika dopiero po „Załatwione”, zmianie terminu albo usunięciu wpisu. Program nie uznaje go za załatwione sam.
5. Program czyta przypomnienia przy otwarciu firmy, powrocie na pulpit i po zmianie wpisu, bez odpytywania w tle. Gdy jest zamknięty, nie przypomina.
6. **Przypomnienia widzą wszyscy użytkownicy firmy z dostępem do kontrahentów**, nie tylko autor. Dzięki temu sprawa nie przepada, gdy autora nie ma.

## 4. Czego nie robimy

Godziny przypomnienia, powiadomień Windows, e-maili, powtarzania, załączników, przypisywania zadań osobom i windykacji (rozrachunki są na później).
Notatek ze starego VATowca (`DK_NT`) na razie nie importujemy.

## 5. Wdrożenie po akceptacji

1. Zakładka „Dokumenty” na karcie — bez zmian w bazie.
2. Migracja firmy, API i zakładka „Historia kontaktów”.
3. Przypomnienia na pulpicie i liczba w menu.

Migracja tylko dodaje dwie tabele, istniejących danych nie zmienia. Przy wydaniu trzeba zwiększyć `VatowiecSchema`.

**Kryteria akceptacji:** lista na karcie ma te same dokumenty co przycisk „Dokumenty kontrahenta”; wpis zmieniony przez dwie osoby naraz nie ginie;
przypomnienie na dziś i zaległe widać po otwarciu firmy, a przyszłego i załatwionego nie widać; bez prawa `EditContractors` nie da się zapisać wpisu.
