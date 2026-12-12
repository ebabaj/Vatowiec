# ADR-058: kartoteka kontrahentów — tylko kontrahenci z kodem, „Nowy” od NIP

Data: 2026-12-05. **Status: PRZYJĘTY przez właściciela i wdrożony 2026-12-05.**

Źródło: dyktowane ustalenia [docs/ui-kontrahenci-2026-12.md](../ui-kontrahenci-2026-12.md).
Zmienia: ADR-018/019 (kod kontrahenta wymagany), ADR-051 (import zakładał kod `PL`+NIP),
ADR-057 (lista kartoteki). Nie zmienia ADR-050 (historia nazwy i adresów).

## 1. Decyzje właściciela

- **Założenie:** dane kontrahenta można zawsze pobrać aktualne z publicznych rejestrów, więc
  kartoteka nie ma być zbiorem wszystkich kontrahentów z dokumentów. Baza firmy nadal zapisuje
  każdego kontrahenta z każdego dokumentu (dane strony na dzień dokumentu — ADR-050 bez zmian).
- **Widoczność w kartotece = niepusty kod.** Kontrahent z kodem jest w kartotece, bez kodu —
  tylko w bazie (przy dokumentach, rejestrze VAT). Bez osobnego znacznika „w kartotece”.
- **Kod** (nazwa skrócona) jest opcjonalny i nadaje go wyłącznie użytkownik; wpisany musi być
  unikalny. Import i dokumenty kodu nie nadają. Kody `PL`+NIP nadane automatycznie przez
  import rejestru VAT zostają wyczyszczone.
- **Kontrahenci spoza kartoteki:** pole „Pokaż także spoza kartoteki” przy wyszukiwaniu
  kartoteki; NIP wpisany przy „Nowy” przeszukuje wszystkich kontrahentów bazy.
- **„Nowy” zaczyna się od NIP** — jedyne pole na start. Numer VAT UE → VIES zamiast GUS.
  Bez NIP (np. osoba prywatna) — formularz ręczny.
- **„Zapisz w kartotece”** (nadanie kodu) dostępne także w dokumencie, przy stronie dokumentu.

## 2. Model danych

- `core.Contractors.Code` → `nvarchar(64) NULL`, wielkie litery jak dotąd. CHECK: `NULL` albo
  niepusty po przycięciu (pusty tekst API zamienia na `NULL`). Unikalność filtrowanym indeksem
  `IX_Contractors_Code` (`WHERE [Code] IS NOT NULL`) — wielu kontrahentów bez kodu jest
  dozwolonych.
- Migracja bazy firmy `ContractorCodeOptional`:
  - zmienia kolumnę (indeks `IX_Contractors_IsActive_Code` jest usuwany i odtwarzany wokół
    `ALTER COLUMN`);
  - czyści kody nadane przez import (`ContractorCodeOptional.ClearImportCodesSql`): tylko
    kontrahentów zapisanych w `doc.VatRegisterImportContractors`, których kod jest równy
    `VatEuId` albo krajowi+NIP (bez spacji i myślników, wielkimi literami) — także z sufiksem
    `-<liczba>`, którym import rozróżniał duplikaty. Kody wpisane inaczej zostają. Kontrahent 0
    (własna firma) jest pominięty;
  - **nie zapisuje** wpisów `audit.ContractorChanges` — to jednorazowe, świadome cofnięcie
    kodów nadanych przez program, nie zmiana danych przez użytkownika;
  - `Down` nadaje kontrahentom bez kodu kod `K<Id>` (kolumna znów NOT NULL); wyczyszczonych
    kodów nie odtwarza.
- Wdrożenie developerskie 2026-12-05: migracja wykonana na wszystkich sześciu bazach firm
  zarejestrowanych w `Vatowiec_System` (Company_A_Dev, Company_B_Dev, Firma_C, Firma_D,
  Przyklad, Firma_E); w bazie Firma_E wyczyszczono 76 kodów z importu (1 kod użytkownika pozostał).
- `VatRegisterImporter` zakłada kontrahenta bez kodu. Numer wersji bazy (`VatowiecSchema`)
  bez zmian — nie było jeszcze wydania (ADR-056).

## 3. API

- `ContractorSearchRequest.IncludeOutside` (domyślnie `false`). Dotyczy wyłącznie trybu
  tabeli (lista kartoteki, wartości autofiltru): bez niego lista pokazuje tylko kontrahentów
  z kodem, a kontrahenci bez kodu w trybie „pokaż także spoza kartoteki” są na końcu
  domyślnego porządku. Proste wyszukiwanie (wybór kontrahenta w dokumencie, wybór jednostki
  nadrzędnej) przeszukuje wszystkich — strona dokumentu może być spoza kartoteki.
- `ContractorWriteRequest.Code`, `ContractorResponse.Code`, `IdentifierDuplicate.Code` —
  `string?`. Walidacja: kod opcjonalny, najwyżej 64 znaki.
- Edycja w komórce (`ContractorFieldWriter`, pole `Code`): pusty tekst = `NULL`, czyli
  wyjęcie z kartoteki; duplikat kodu odrzuca indeks unikalny jak dotąd.

## 4. Klient

- Kartoteka: pole „Pokaż także spoza kartoteki” (zmiana wartości odświeża listę i wartości
  autofiltru). Etykieta kodu w formularzu: „Kod — nazwa skrócona (pusty: poza kartoteką)”;
  zapis bez kodu kończy się komunikatem, że kontrahent jest w bazie, ale nie w kartotece.
- **„Nowy”** otwiera panel „Nowy kontrahent” nad listą: pole „NIP lub numer VAT UE”,
  przyciski „Dalej”, „Bez NIP — wpisz ręcznie”, „Anuluj” (Enter = Dalej, Escape = Anuluj).
  `MainViewModel.ParseNewContractorNumber` rozpoznaje polski NIP (10 cyfr, z `PL` albo bez,
  ze spacjami/myślnikami/kropkami) i numer VAT UE z prefiksem kraju (`EL` → kraj `GR`,
  `XI` → `GB`). „Dalej”:
  1. szuka w bazie firmy, z `IncludeOutside`: NIP po kolumnie `TaxId`, a gdy brak — po
     `VatEuId` (`PL`+NIP); numer VAT UE tylko po `VatEuId`;
  2. **znaleziony** — otwiera go (przy kilku: najpierw z kodem, potem najniższe Id; komunikat
     podaje ich liczbę) i sprawdza w GUS/VIES; dane rejestru są tylko do porównania na
     zakładce Weryfikacje, zmiany przenosi użytkownik;
  3. **nieznany** — sprawdza numer (`ValidateIdentifiers`). Ostrzeżenie (błędna suma,
     duplikat) → formularz ręczny z numerem i pokazanym ostrzeżeniem. Bez ostrzeżeń →
     **zapisuje kontrahenta spoza kartoteki** (bez kodu, nazwa robocza „Kontrahent <numer>”),
     otwiera go i pobiera dane z GUS: jednoznaczny wynik trafia od razu do szkicu (nazwa,
     adres; REGON tylko do pustego pola), przy kilku podmiotach wybiera użytkownik. Z VIES
     do szkicu trafia nazwa. Użytkownik sprawdza szkic, nadaje kod i zapisuje.
  Zapis przed zapytaniem do rejestru jest potrzebny, bo sprawdzenie w rejestrze dotyczy
  zapisanego kontrahenta (`audit.ExternalVerifications` wskazuje `ContractorId`). Rekord bez
  kodu nie jest widoczny w kartotece, więc przerwanie w tym miejscu nie zaśmieca kartoteki;
  ponowne „Nowy” z tym samym NIP znajdzie go w bazie. Bez prawa `VerifyRegistries` dane
  uzupełnia się ręcznie; niedostępny rejestr nie blokuje zapisu.
- „Bez NIP — wpisz ręcznie” otwiera dotychczasowy formularz nowego kontrahenta (kod pusty).
- **Dokumenty:** przy stronie dokumentu przycisk „Zapisz w kartotece…” (z prawem
  `EditContractors`) rozwija pole kodu i „Zapisz”. Program czyta kontrahenta; jeśli ma już
  kod, tylko o tym informuje. Inaczej zapisuje kod jednym zapisem pola
  (`PATCH …/contractors/{id}/fields`, z wersją wiersza i konfliktem pola jak w ADR-057).
  **Zmienione przez ADR-061 (2026-12-05):** zamiast pola kodu w wierszu strony „Zapisz w kartotece…”
  otwiera kartę kontrahenta w miejscu dokumentu, w edycji, z kursorem w polu Kod i wymaganym kodem;
  Esc wraca do tego samego dokumentu.

## 5. Testy

- `CompanyModelTests` — kontrahent bez kodu w domenie, lista migracji (ostatnia
  `ContractorCodeOptional`).
- `ContractorRegisterSqlTests` (SQL, transakcja wycofywana) — czyszczenie tylko kodów
  kraj+NIP / VAT UE / z sufiksem liczbowym kontrahentów z importu; kody użytkownika i
  kontrahenci spoza importu zostają; wielu kontrahentów bez kodu; duplikat kodu odrzucony.
- `ContractorIntegrationTests.ContractorWithoutCode_IsOutsideRegisterUntilUserGivesCode` —
  lista i wartości autofiltru z `IncludeOutside` i bez, lista wyboru (wszyscy kontrahenci),
  nadanie kodu zapisem kontrahenta.
- `NewContractorTests` — rozpoznawanie numeru, nieznany NIP (zapis bez kodu, szkic z GUS),
  znany NIP (bez zapisu, tylko porównanie), wpis ręczny bez kodu; `DocumentPartyRegisterTests`
  — nadanie kodu ze strony dokumentu.
- `VatRegisterImportSqlTests` — import zakłada kontrahenta bez kodu.
- `WorkspaceUiTests` (natywne okno) — panel „Nowy”, fokus w polu NIP, Escape zamyka panel.
