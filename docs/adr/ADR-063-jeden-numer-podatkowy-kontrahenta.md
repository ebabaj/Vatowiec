# ADR-063: jeden numer podatkowy kontrahenta i znacznik rejestracji do VAT UE

Data: 2026-12-05. **Status: PROPOZYCJA** — wymaga akceptacji właściciela przed migracją bazy.
Właściciel wstępnie skłania się do wariantu B (2026-12-05).

Źródło: życzenie właściciela — „Chciałbym mieć jedno uniwersalne pole taxID, które działa w zależności od
kontekstu: dla klienta polskiego NIP, dla europejskiego VAT UE, a dla Białorusina po prostu tax ID — zmienia
się, to mamy nowy podmiot.” Doprecyzowanie: „Numeru VAT UE polskiego kontrahenta nie wyliczamy z NIP — nie
wiadomo, czy polski podatnik VAT jest zarejestrowany do VAT UE.” — „Przychylam się do rozwiązania B.
Niepotrzebnie to pole dodaliśmy do bazy.”

Zmienia (po przyjęciu): ADR-021 (osobne `TaxId` i `VatEuId`), ADR-062 pkt 1.1 (VAT UE jako tożsamość
kontrahenta spoza Polski).

## 1. Stan dzisiejszy

`core.Contractors` ma `TaxId` (krajowy numer, bez prefiksu) i `VatEuId` (pełny numer VAT UE z prefiksem),
oba opcjonalne, `nvarchar(100)`, oraz `CountryCode`. Kontrahent unijny ma zwykle tylko `VatEuId`, polski —
`TaxId`, czasem oba. Dwa pola z podobną treścią są mylące; numer VAT UE polskiego kontrahenta bywa wpisywany
mechanicznie jako PL+NIP, choć nie wiadomo, czy podatnik jest zarejestrowany do VAT UE.

## 2. Co mówi wzór FA(3) (sprawdzone w oficjalnym XSD)

Źródło: `https://crd.gov.pl/wzor/2025/06/25/13775/schemat.xsd` (FA (3), wersja schematu 1-0E) i typy
`StrukturyDanych_v10-0E.xsd` / `ElementarneTypyDanych_v10-0E.xsd` (crd.gov.pl). Sprawdzone 2026-12-05:

- **Podmiot1** (sprzedawca): `NIP` (wymagany) i opcjonalny `PrefiksPodatnika` (stała `PL`, „kod (prefiks)
  podatnika VAT UE” w przypadkach art. 97 ust. 10 pkt 2 i 3).
- **Podmiot2** (nabywca): wybór dokładnie jednego: `NIP` | `KodUE` + `NrVatUE` | (`KodKraju`?) + `NrID` |
  `BrakID`. Brak IDWew.
- **Podmiot3** (podmiot trzeci): wybór: `NIP` | `IDWew` | `KodUE` + `NrVatUE` | (`KodKraju`?) + `NrID` |
  `BrakID`. `IDWew` ma wzorzec `NIP-5 cyfr`.
- `NrVatUE` **nie zawiera prefiksu kraju** (wzorzec `(\d|[A-Z]|\+|\*){1,12}`); kraj jest w osobnym `KodUE`
  (wyliczenie kodów UE, Grecja `EL`, Irlandia Płn. `XI`). `NrID` — dowolny tekst 1–50 znaków.

Wniosek: FA(3) i tak przechowuje **jeden numer i jego rodzaj** (NIP / VAT UE z kodem / inny nr z krajem).
Wariant B odpowiada tej budowie.

JPK_V7: importer (ADR-051) czyta `KodKrajuNadaniaTIN` i `NrKontrahenta` / `NrDostawcy` (kraj osobno od
numeru). **Nie zweryfikowano jeszcze z obowiązującym XSD JPK_V7M/V7K**, czy numer unijny podaje się z
prefiksem czy bez — do sprawdzenia przed wdrożeniem (oficjalny schemat z crd.gov.pl).

## 3. Propozycja (wariant B)

1. **Jedno pole numeru** `TaxId` (nazwa kolumny bez zmian), znaczenie zależne od `CountryCode`:
   - `PL` — NIP (10 cyfr, suma kontrolna);
   - państwo UE (i `XI`) — numer VAT UE **bez prefiksu** (prefiks = kod kraju UE kontrahenta, z wyjątkiem
     Grecji `EL`); walidacja według reguł VAT UE danego kraju (`TaxIdentifierSchemes`);
   - pozostałe kraje — numer podatkowy, bez reguł (status Unknown).
2. **Znacznik `IsVatEuRegistered`** (bit, NULL = nie wiadomo) tylko dla polskiego kontrahenta: „zarejestrowany
   do VAT UE”, ustawiany ręcznie albo po sprawdzeniu w VIES (wynik zapisany w historii weryfikacji). Numer
   PL+NIP pokazuje i wysyła program **tylko przy znaczniku = tak**; bez znacznika numeru VAT UE nie ma.
3. **Kolumna `VatEuId` znika** po migracji danych (krok 5). Tożsamość kontrahenta (ADR-062) to `TaxId` +
   `CountryCode` + IDWew; zmiana numeru lub kraju przy kontrahencie z dokumentami — nowy kontrahent.
4. Etykieta pola w programie zależy od kraju: „NIP”, „Numer VAT UE”, „Nr podatkowy”; jedna kolumna tabeli.
5. **Migracja danych** (addytywna, potem usunięcie kolumny w osobnym kroku):
   - `PL`: `TaxId` zostaje; `VatEuId` = `PL`+`TaxId` → `IsVatEuRegistered = 1`; inny niepusty `VatEuId` —
     raport do decyzji (nie zgadujemy);
   - kraj UE: pusty `TaxId` i `VatEuId` z prefiksem kraju → `TaxId` = numer bez prefiksu; oba wypełnione
     i różne — raport do decyzji;
   - spoza UE: `TaxId` bez zmian; niepusty `VatEuId` — raport.
   - Audyt: migawki historii (SnapshotVersion 3) zostają bez przepisywania; nowe zmiany — SnapshotVersion 4
     z polem znacznika.
6. **Budowa FA(3)** (gdy powstanie): `PL` → `NIP`; UE → `KodUE` = kraj (GR → `EL`), `NrVatUE` = `TaxId`;
   inne → `KodKraju` + `NrID`; brak numeru → `BrakID`. Sprzedawca: `PrefiksPodatnika` według ustawień firmy
   (osobna decyzja).
7. Wyszukiwanie po numerze VAT UE z prefiksem (np. „DE123…”) dalej znajduje kontrahenta (prefiks + `TaxId`).

## 4. Wariant A (odrzucany wstępnie)

Zostawić dwa pola i tylko inaczej je pokazywać. Prostsze (bez migracji), ale nie usuwa dublowania danych
i niejednoznaczności PL+NIP.

## 5. Do decyzji właściciela

1. Przyjęcie wariantu B i nazwy znacznika („Zarejestrowany do VAT UE”: tak / nie / nie wiadomo).
2. Czy sprawdzenie VIES z wynikiem „aktywny” ma samo ustawiać znacznik w szkicu edycji (jak GUS w ADR-059),
   czy tylko proponować.
3. Postępowanie z niejednoznacznymi danymi z kroku 5 (raport i ręczna decyzja — propozycja).

## 6. Przed wdrożeniem

Sprawdzić obowiązujący XSD JPK_V7M/V7K (pola kontrahenta, prefiks), zaktualizować `TaxIdentifierSchemes`
(numer VAT UE bez prefiksu), importy JPK/FakturaXL/KSeF (mapowanie na jedno pole), wyszukiwanie, kartę
i tabelę, testy migracji na kopii danych developerskich.
