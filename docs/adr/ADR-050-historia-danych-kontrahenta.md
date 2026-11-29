# ADR-050: historia danych kontrahenta w kartotece

Data: 2026-11-28. **Status: PROPOZYCJA — do oceny właściciela.**

Wdrożone 2026-11-29 razem z ADR-049 (decyzja właściciela):

- rekord Twojej firmy z `Id = 0`, zawsze aktywny;
- numer EORI (`EoriNumber`).

Szczegóły są w ADR-049, pkt 7. Historia nazwy (`core.ContractorNames`)
i adresów (`ValidFrom`) nie jest jeszcze wdrożona.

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
