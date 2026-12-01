# ADR-050: historia danych kontrahenta w kartotece

Data: 2026-11-28. **Status: PRZYJĘTY, wdrożony w całości 2026-12-01.**

Wdrażany etapami:

- 2026-11-29, razem z ADR-049: rekord Twojej firmy z `Id = 0` (zawsze
  aktywny) i numer EORI (`EoriNumber`) — ADR-049, pkt 7;
- 2026-11-30, z ADR-052: data „obowiązuje od” adresu (`ValidFrom`);
- 2026-12-01: historia nazwy (`core.ContractorNames`) i dane strony na dzień
  dokumentu — pkt 8.

Powiązane:

- ADR-018 (model kontrahentów) — ten ADR go zmienia w zakresie opisanym
  w sekcji 5;
- ADR-049 (tabele dokumentów, strony dokumentu, pkt 3.6).

## 1. Po co

Tabela stron dokumentu ma tylko dokument, rolę, kontrahenta i udział. Dane
strony program bierze z kartoteki (decyzja właściciela z 2026-11-28).
Faktura z marca ma pokazywać dane kontrahenta z marca, także jeśli
w czerwcu zmienił on nazwę albo adres.

## 2. Decyzje właściciela (2026-11-28)

1. **Wersję danych wybieramy po dacie dokumentu.** Dane mają datę
   „obowiązuje od”, a dokument pokazuje dane obowiązujące w dniu
   wystawienia.
2. **Datę „obowiązuje od” podaje użytkownik.** Domyślnie jest to dzień
   dzisiejszy, ale można wpisać datę wsteczną albo przyszłą.
3. **Historię mają tylko dane, które trafiają na fakturę.** Kontakty
   i rachunki bankowe jej nie mają.
4. **Bieżące dane nie są przechowywane podwójnie.** Kartoteka pokazuje dane
   obowiązujące dziś.
5. **Twoja firma jest kontrahentem o identyfikatorze 0.**
6. **Identyfikatory podatkowe nie mają historii.** Nowy NIP oznacza nowego
   kontrahenta. NIP, numer VAT UE, identyfikator wewnętrzny KSeF i kraj
   nadania zostają w `core.Contractors`.
7. **Numer EORI trafia do kartoteki, bez historii.** To identyfikator celny
   nadawany raz.
8. **Adresy zostają w istniejącej tabeli `core.ContractorAddresses`.** Nie
   kopiujemy ich nigdzie drugi raz.
9. **Pomijamy** numer klienta, status podatnika i numer GLN.

## 3. Zmiany w tabelach

### 3.1. core.Contractors

- Dochodzi **numer EORI** (`EoriNumber`, `nvarchar(256)`, może być pusty).
  Odpowiada polu `NrEORI` w FA(3).
- Pole `Name` przechodzi do historii nazw (pkt 3.2).
- Wszystkie pozostałe pola zostają bez zmian.
- Dochodzi rekord Twojej firmy z `Id = 0`.

### 3.2. core.ContractorNames — historia nazwy (nowa)

1. `Id`, `int IDENTITY`.
2. **Kontrahent** (`ContractorId`, `int`, wymagany).
3. **Obowiązuje od** (`ValidFrom`, `date`, wymagana). Data jest unikalna dla
   danego kontrahenta.
4. **Nazwa** (`Name`, `nvarchar(512)`, wymagana).
   - Dziś jest 256 znaków, a FA(3) dopuszcza 512.
   - Zwiększam, żeby zmieściła się nazwa z każdej faktury.
5. `CreatedAtUtc`, `UpdatedAtUtc`, `RowVersion`.

Nazwa kontrahenta na dany dzień to wpis z największą datą „obowiązuje od”,
która nie jest późniejsza od tego dnia.

### 3.3. core.ContractorAddresses — dochodzi jedna kolumna

- **Obowiązuje od** (`ValidFrom`, `date`, wymagana).
- **Zmiana adresu** to nowy wiersz z nową datą „obowiązuje od”. Poprzedni
  wiersz zostaje i obowiązuje do dnia przed nową datą.
- **Adres na fakturze** to adres rodzaju „rejestrowy” (`Adres` w FA(3))
  i rodzaju „korespondencyjny” (`AdresKoresp` w FA(3)) obowiązujący w dniu
  wystawienia dokumentu.
  - Jeśli tego dnia obowiązuje kilka adresów tego samego rodzaju, program
    bierze domyślny (`IsDefault`).
- **Pozostałe rodzaje adresów**, np. adres dostawy, działają jak dziś. Data
  „obowiązuje od” mówi tylko, od kiedy adres jest aktualny.
- Dwie linie adresu FA(3) program składa z pól szczegółowych przy budowie
  pliku XML.

## 4. Jak to działa

- **Dane na dzień:** dla dokumentu liczy się dzień wystawienia, a dla
  kartoteki dzień dzisiejszy.
- **Zmiana nazwy albo adresu** dopisuje nowy wpis, a poprzedni zostaje.
  Poprawka literówki to edycja istniejącego wpisu, bez nowej daty.
  O tym, czy poprawić wpis, czy dodać nowy, decyduje użytkownik.
- **Skutek zmiany wstecznej:** wpis z datą wsteczną zmienia dane stron
  pokazywane z kartoteki dla dokumentów z tego okresu.
  - Nie zmienia treści faktury wysłanej do KSeF albo z niego pobranej.
    Rozstrzyga jej plik XML, zapisany w tabelach integracji z KSeF
    (ADR-049 pkt 1).
  - Program powinien przed zapisem pokazać listę dokumentów, których dotyczy
    zmiana. To działanie programu, do ustalenia przy implementacji.
- **Historia zmian:** każda zmiana trafia do `audit.ContractorChanges`
  w tej samej transakcji, jak dziś.

## 5. Zmiany względem ADR-018

1. Nazwa przechodzi z `core.Contractors` do nowej tabeli
   `core.ContractorNames` i wydłuża się do 512 znaków.
2. `core.ContractorAddresses` dostaje kolumnę „obowiązuje od”.
3. `core.Contractors` dostaje numer EORI.
4. Dochodzi rekord własnej firmy z `Id = 0`.

## 6. Migracja istniejących danych (dla programistów)

- Dla każdego kontrahenta powstaje wpis w `core.ContractorNames` z bieżącą
  nazwą i `ValidFrom = 1900-01-01`, co oznacza „od zawsze”.
- Istniejące adresy dostają `ValidFrom = 1900-01-01`.
- Rekord firmy (`Id = 0`) wstawiamy przez `SET IDENTITY_INSERT`. Danych firmy
  nie ma w profilu, więc nazwę i adres firmy uzupełnia użytkownik.
- Rekordu 0 nie można usunąć ani wyłączyć. Pilnuje tego CHECK
  i zabezpieczenie w usłudze.

## 7. Technicznie

- Indeksy:
  - unikalny `core.ContractorNames (ContractorId, ValidFrom)`;
  - `core.ContractorAddresses (ContractorId, AddressTypeId, ValidFrom)`.
- Wyszukiwanie:
  - po NIP i innych identyfikatorach — w `core.Contractors`, bez zmian;
  - po nazwie — w nazwie obowiązującej dziś, a w historii tylko na żądanie.
- Do zmiany są obecne endpointy, usługi i ekrany kartoteki (ADR-046). Zakres
  ustalimy przy implementacji.

## 8. Wdrożenie (2026-12-01)

Właściciel zlecił 2026-12-01 dokończenie ADR-050 („zrób wszystkie kroki”).
Rozstrzygnięcia techniczne podjęte przy implementacji są opisane niżej.

### 8.1. Baza

Migracja firmy `ContractorNameHistory`:

- nowa tabela `core.ContractorNames` jak w pkt 3.2 (unikalne
  `ContractorId` + `ValidFrom`, nazwa do 512 znaków, bez kaskad);
- każda istniejąca nazwa przechodzi do historii z datą 1900-01-01
  („od zawsze”);
- `core.Contractors.Name` przestaje być zwykłą kolumną. Jest kolumną
  wyliczaną funkcją `core.ContractorNameOn(Id, NULL)`, czyli nazwą
  obowiązującą dziś (czas polski). Spełnia to decyzję 4: bieżącej nazwy nie
  przechowujemy drugi raz. Przy okazji nie ma ryzyka, że zapisana „nazwa
  bieżąca” się zestarzeje, gdy nadejdzie data wpisu z przyszłości;
- funkcja `core.ContractorNameOn(kontrahent, dzień)` zwraca wpis
  z największą datą nie późniejszą od dnia. Gdy dzień jest wcześniejszy od
  wszystkich wpisów, zwraca najwcześniejszy wpis. Ta sama reguła jest
  w kodzie (`ContractorHistory.NameOn`).

Migracja jest wykonana na bazach `Vatowiec_Company_A_Dev`,
`Vatowiec_Company_B_Dev`, `Vatowiec_Tenjin`, `Vatowiec_DSS_Serwis`,
`Vatowiec_DSS_Polska` i `Vatowiec_APO`, po kopiach COPY_ONLY.

### 8.2. Kartoteka i API

- Zakładka **Historia nazwy** w karcie kontrahenta: lista wpisów, „Nowa nazwa
  od daty” i „Popraw wpis”. Wpisów się nie usuwa.
- Pole „Pełna nazwa” w danych głównych zmienia nazwę **obowiązującą dziś** —
  jak poprawka literówki, bez nowego wpisu. Tak samo działa uzupełnianie
  nazwy z GUS i nadanie nazwy firmy przy jej tworzeniu.
- Endpointy `/api/v1/companies/{id}/contractors/{kontrahent}/names`:
  `GET` (lista), `POST /impact` (podgląd skutków), `POST` (nowy wpis,
  z kluczem operacji), `PUT /{wpis}` (poprawka, z wersją wiersza). Prawa jak
  w kartotece: odczyt — `ViewContractors`, zapis — także `EditContractors`.
- **Lista dokumentów przed zapisem** (pkt 4, „do ustalenia przy
  implementacji”): program porównuje nazwę na dzień wystawienia każdego
  dokumentu, na którym kontrahent jest stroną albo autorem, przed zmianą
  i po niej. Jeśli coś się zmienia, pokazuje listę (do 200 pozycji z liczbą
  wszystkich), a zapis wymaga zaznaczenia potwierdzenia. API pilnuje tego
  samo (kod `documents_affected`).
- Każdy zapis wpisu trafia do `audit.ContractorChanges` (`RecordType =
  ContractorName`) w tej samej transakcji. Zapis zmienia też wersję
  kontrahenta, więc otwarty formularz danych głównych ze starą nazwą dostaje
  konflikt zamiast nadpisać nową nazwę.
- Nazwa kontrahenta może mieć 512 znaków (było 256).

### 8.3. Dokumenty i importy

- **Lista dokumentów** pokazuje kontrahenta pod nazwą z dnia wystawienia.
  Dokument bez daty wystawienia — pod nazwą z dziś.
- **Formularz dokumentu → Strony** pokazuje nazwę oraz adres rejestrowy
  i korespondencyjny każdej strony i autora na dzień wystawienia.
  - Adres na dzień: najpóźniejsza data „obowiązuje od” nie późniejsza od
    dnia. Adres bez daty obowiązuje od zawsze.
  - Przy kilku adresach z tą samą datą: aktywny, potem domyślny, potem
    najstarszy.
  - Gdy dzień jest wcześniejszy od wszystkich adresów, bierzemy
    najwcześniejszy.
- **Importy** (JPK_V7, JPK_FA, FakturaXL, KSeF) zakładają nowego kontrahenta
  z wersjami nazwy z dat dokumentów: pierwsza nazwa „od zawsze”, każda
  zmiana nazwy — nowy wpis od daty wystawienia dokumentu. Różnice w samych
  spacjach nie tworzą wersji. Nazw istniejących kontrahentów import nie
  zmienia (tak jak adresów — ADR-052).
- Treści faktury z KSeF to nie zmienia; rozstrzyga oryginalny plik XML
  (`ksef.Invoices`).

### 8.4. Testy

- Bez SQL: `ContractorNameHistoryTests` (reguły nazwy i adresu na dzień,
  walidacja, przebieg zakładki z podglądem i potwierdzeniem),
  `ContractorNameDocumentTests` (wersje nazwy z importu, opis strony).
- SQL: `ContractorNameHistorySqlTests` (kolumna wyliczana, nowy wpis,
  podgląd i potwierdzenie, poprawka, zmiana z formularza, idempotencja,
  konflikt daty i wersji, prawa) oraz `ContractorNameDocumentSqlTests`
  (lista i formularz dokumentu na dzień wystawienia, wersje nazwy
  z importu).
