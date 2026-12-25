# ADR-095 — kurs waluty dokumentu: VAT, księga i ewidencja przychodów

Status: **PRZYJĘTY** 2026-12-25 („Akceptuję ADR-095, wdrażaj, rób commity i pushe”), wdrożony tego samego dnia (§7). Podstawa: decyzja właściciela 2026-12-25 „zaczynamy od kursów walut i VAT-UE”; wymaganie `DOC-006`, test `T-008`
(„dokument walutowy i dwa różne kursy do różnych celów”).

## 1. Stan przed wdrożeniem

- Kursy NBP są w bazie systemowej i pobierają się same ([ADR-048](ADR-048-publiczne-dane-referencyjne-w-bazie-systemowej.md)), ale dokument ich nie używa.
- Ewidencja VAT liczy złote tylko z kursu wpisanego ręcznie w pełnym formularzu albo podanego w fakturze.
- Księga i ewidencja przychodów wstrzymują każdy dokument w walucie, także z wpisanym kursem.

## 2. Przepisy

Sprawdzone 2026-12-25 w tekstach ujednoliconych: [VAT](https://api.sejm.gov.pl/eli/acts/DU/2004/535/text/U/D20040535Lj.pdf),
[PIT](https://api.sejm.gov.pl/eli/acts/DU/1991/350/text/U/D19910350Lj.pdf), [ryczałt](https://api.sejm.gov.pl/eli/acts/DU/1998/930/text/U/D19980930Lj.pdf).
We wszystkich wierszach kurs jest średnim kursem NBP z ostatniego dnia roboczego **przed** wskazanym dniem.

| Cel | Dzień | Przepis |
|---|---|---|
| VAT, sprzedaż | powstanie obowiązku podatkowego, a gdy fakturę wystawiono wcześniej — dzień jej wystawienia | art. 31a ust. 1 i 2 |
| VAT, WDT i WNT | wystawienie faktury, nie później niż 15. dzień miesiąca po dostawie | art. 20 ust. 1 i 5, art. 31a |
| VAT, import usług | wykonanie usługi albo wcześniejsza zapłata; data faktury dostawcy nie ma znaczenia | art. 19a, art. 31a ust. 1 |
| VAT, zakup krajowy | VAT w złotych podaje faktura sprzedawcy, program go nie przelicza | art. 106e ust. 11 |
| VAT, korekta | kurs z faktury pierwotnej | art. 31b ust. 1 |
| PIT, przychód | dzień uzyskania przychodu | art. 11a ust. 1, art. 14 ust. 1c |
| PIT, koszt w księdze | dzień wystawienia faktury | art. 11a ust. 2, art. 22 ust. 6b |

Kurs do VAT i kurs do podatku dochodowego mogą być różne dla tej samej faktury, np. przy imporcie usług albo WNT.

**Nie w pełni potwierdzone:**

- Import usług z fakturą wystawioną przed wykonaniem: wyrok NSA I FSK 1358/15 i stanowisko MF znamy tylko z omówień.
- Ustawa o ryczałcie nie odsyła wprost do art. 11a ustawy o PIT. Ten sam sposób liczenia to wniosek zgodny z praktyką.
- Kurs korekty w podatku dochodowym jest sporny. Przeważa kurs pierwotny.
- Waluty tylko z tabeli B (środy): przyjmujemy ostatnią tabelę B sprzed dnia zdarzenia.

## 3. Rozwiązanie

1. **Dwa kursy dokumentu:** do VAT (dzisiejszy `DOCUMENT`) i do podatku dochodowego (nowy rodzaj `INCOME`). Oba są kopią: wartość, numer i data
   tabeli (ADR-048). Zmiana kursu w NBP nie zmienia zapisanego dokumentu.
2. **Program wpisuje kurs sam, gdy przepis wskazuje go jednoznacznie:** zwykła sprzedaż i koszt, WDT i WNT z kompletem dat. Pokazuje przy tym numer
   i datę tabeli oraz dzień, od którego liczył. Kurs można zmienić w komórce tabeli, a kursu wpisanego przez użytkownika program nie zastępuje.
3. **Kurs z faktury ma pierwszeństwo w VAT.** Dotyczy to kursu z KSeF i z FakturaXL. Do podatku dochodowego program i tak dobiera kurs osobno.
4. **Program pyta, zamiast wpisywać**, gdy: brakuje daty; korekta nie wskazuje faktury pierwotnej w programie; import usług nie ma daty wykonania; faktura
   ma kilka dat sprzedaży z różnymi kursami, a nie podaje kursów pozycji. Import towarów zostaje ręczny (kurs celny, art. 31a ust. 3).
5. **Brak tabeli to nie dzień wolny.** Gdy kursy nie są pobrane do dnia poprzedzającego zdarzenie, program czeka z kursem i mówi dlaczego. Nie cofa się
   po cichu do starszej tabeli.
6. **Księga i ewidencja przychodów** przestają wstrzymywać walutę. Liczą złote kursem `INCOME`: każdą pozycję osobno, z zaokrągleniem do grosza, a różnicę
   zaokrągleń dostaje największa pozycja. VAT nieodliczony wchodzi do kosztu w złotych z ewidencji VAT.
7. **Nowe kolumny listy dokumentów:** „Kurs VAT”, „Kurs PIT” i „Wartość brutto w zł”.
8. **Zmiana daty albo waluty** dobiera kurs od nowa, ale tylko wtedy, gdy wpisał go program. Skutki w ewidencjach idą dotychczasową drogą, z pytaniem
   przy miesiącu z wysłanym plikiem (ADR-092 §4.4).
9. **Dokumenty już zapisane** nie zmieniają się same. Kurs dostają na polecenie „Uzupełnij kurs” dla zaznaczonych.

## 4. Czego nie obejmuje

- Różnic kursowych od zapłat (art. 24c ustawy o PIT) — razem z rozrachunkami.
- Kursów Europejskiego Banku Centralnego (art. 31a ust. 1 zdanie drugie).
- Wyboru „VAT według zasad podatku dochodowego” na co najmniej 12 miesięcy (art. 31a ust. 2a–2d). Kurs można wtedy wpisać ręcznie.

## 5. Dla wdrożenia

- Jedno miejsce reguł: `ExchangeRateRules` (Core.Application, bez bazy) — z dat, kierunku i kategorii VAT podaje dzień i powód.
- Kursy czyta się z bazy systemowej osobnym odczytem (`IExchangeRateReader.Before`), bez łączenia z bazą firmy.
- `VatEntryService` bierze dziś pierwszy kurs bez pozycji i płatności. Musi brać wyłącznie rodzaj `DOCUMENT`, inaczej weźmie kurs `INCOME`.
- Migracja bazy firmy dodaje tylko pozycję słownika rodzajów kursów i oznaczenie „wpisany przez program”.

## 6. Przykłady do testów

Numery i daty tabel sprawdzone w API NBP 2026-12-25.

| Zdarzenie | Tabela |
|---|---|
| poniedziałek 2026-05-04, po święcie | 083/A z 2026-04-30 |
| czwartek 2026-11-12, po święcie | 219/A z 2026-11-10 |
| piątek 2026-01-02, przełom roku | 251/A/NBP/2025 z 2025-12-31 |
| poniedziałek 2025-12-29, po Wigilii i świętach | 248/A z 2025-12-23 |
| WDT: dostawa w październiku, faktura 2026-11-18, obowiązek 2026-11-15 | 221/A z 2026-11-13 |
| import usług: faktura 2026-04-29, wykonanie 2026-05-04 | VAT 083/A z 2026-04-30, koszt 081/A z 2026-04-28 |
| waluta z tabeli B, środa 2026-12-23 | 050/B z 2026-12-16 |

## 7. Wdrożenie (2026-12-25)

- **Reguły:** dzień i powód podaje wyłącznie `ExchangeRateRules`, przelicza na złote wyłącznie `LedgerCurrency` (Core.Application, bez bazy). Kursy
  wpisuje `DocumentRates`: przy zapisie w `DocumentWriter`, w imporcie z KSeF, FakturaXL i JPK_FA oraz na polecenie `FillRates` („Uzupełnij kurs”).
- **Kiedy program dobiera kurs:** przy nowym dokumencie, przy zmianie danych, od których kurs zależy (waluta, daty, rodzaj, kategorie VAT, zapłata,
  powiązanie korekty), i na polecenie. Kursu z faktury i wpisanego przez użytkownika nie zastępuje. Własny kurs, który przestał pasować, a nowego nie ma,
  usuwa i mówi dlaczego. „Cofnij” przywraca poprzedni kurs. Wyczyszczona komórka zostaje pusta do następnej zmiany danych.
- **Faktura zaliczkowa z KSeF** ma własny kurs (`ADVANCE`) i to on służy do VAT. Zaliczka na poczet dostawy nie jest przychodem, więc kursu PIT nie dostaje.
- **Brakujące tabele:** dzień bez tabeli jest dniem wolnym dopiero wtedy, gdy usługa Operations sprawdziła już ten dzień (`CheckedThrough`). Kurs starszy
  niż 10 dni (tabela A) albo 14 dni (tabela B) program odrzuca, bo NBP mógł przestać ogłaszać tę walutę.
- **VAT w koszcie:** nieodliczony VAT wchodzi do księgi w złotych z ewidencji VAT, a nie kursem PIT. Tak samo przy imporcie usług bez VAT na fakturze:
  kosztem jest netto po kursie PIT, bez różnicy między kursami. Gdy firma odlicza tylko część VAT, który sama nalicza, wpis czeka na użytkownika.
- **Uzupełnienie kursu PIT** dokumentu, który ma już kategorie księgowe, od razu tworzy wpis w księdze (tak jak uzupełnienie daty, ADR-092 §11.19).
- **Baza firmy:** migracja `DocumentRatesAdr095` dodaje rodzaj kursu `INCOME`, oznaczenie `IsAutomatic` i zapisuje kursy z 8 miejscami po przecinku
  (waluty takie jak VND). Zapisanych dokumentów nie zmienia.
- **Lista dokumentów:** „Kurs VAT” i „Kurs PIT” są domyślnie widoczne i można je wpisywać, także na fakturze z KSeF. „Wartość brutto w zł” liczy się
  po kursie VAT, a bez niego po kursie PIT.
- **Testy:** `ExchangeRateRulesTests` (przykłady §6 i przeliczenie), `DocumentRatesSqlTests` (zapis, ewidencja, księga, korekta, cofnięcie).
