# Baza danych starego VATowca (DBF) — analiza na potrzeby zastąpienia i importu

Data: 2026-12-14. Polecenie właściciela: przeanalizować bazę starego programu, opracować plan zastąpienia go
w zakresie KPiR, ryczałtu ewidencjonowanego i środków trwałych oraz pomyśleć o imporcie danych historycznych.

Powiązane: [plan zastąpienia starego VATowca](plan-zastapienia-starego-vatowca.md),
[ADR-080 — import danych ze starego VATowca](adr/ADR-080-import-danych-ze-starego-vatowca.md) (PROPOZYCJA).

## 1. Materiał i sposób analizy

- **Archiwum baz** czterech realnych firm i kopii testowej jednej z nich — na komputerze właściciela (`D:\BR\BAZY`),
  poza repozytorium. Program: VATowiec 4,20 z 2026-09-13 (wg `historia.txt`).
- **Słownik struktur** starego programu — `C:\BR\PROGRAMY\STR_DBF` (`DBF.dbf` — 367 tabel, `FLD.dbf` — 5705 pól
  z opisami, `IDX.dbf` — 892 indeksy).
- Pliki czytano wyłącznie do odczytu, jednorazowym skryptem poza repozytorium. W tym dokumencie **nie ma nazw firm,
  NIP ani innych danych podatników** — firmy oznaczono literami A–D (AGENTS §3 pkt 8). Liczby rekordów i lata nie
  identyfikują podatników.
- Słownik `STR_DBF` i opisy pól są materiałem starego programu (AGENTS §9). Opisujemy znaczenie pól własnymi słowami
  i nie kopiujemy słownika do repozytorium ani do programu.

## 2. Budowa bazy

### 2.1. Pliki i katalogi

| Element | Ustalenie |
|---|---|
| Format | dBase III (bajt wersji `0x03`) z indeksami `.cdx`; bez plików memo (`.fpt`). Obok kopie `.dbk` i pliki `.ini`/`.txt` — bez znaczenia dla importu. |
| Katalog wspólny | Tabele oznaczone w słowniku `WSP` (np. kody pocztowe, banki, kursy walut, KŚT `ST_KL`, stałe roczne `STROK`, definicje XML) leżą w katalogu głównym, wspólne dla wszystkich firm. |
| Katalog firmy | Tabele oznaczone `DBF` — osobny podkatalog na firmę (ok. 300 plików, w tym puste). Firma = katalog. |
| Nazwa pliku | Nazwa pliku = kolumna `TBL` słownika (np. `KD.dbf`, `KP.dbf`, `PD.dbf`, `DK.dbf`). Kolumna `PLIK` to nazwa historyczna (np. `KPIR`) — w katalogach firm jej nie ma. |
| Strona kodowa | Pliki firm: **CP852** (bajt 29 nagłówka = `0x64`). Słownik `STR_DBF`: **CP1250** (`0xC8`). Czytnik musi brać stronę kodową z nagłówka, nie zakładać jednej. |
| Typy danych | Daty jako **tekst** `RRRR.MM.DD`, okresy `RRRR.MM`, znacznik czasu `DT_DOD` jako tekst 19 znaków; logiczne `T`/`F` (także puste); kwoty `N(13,2)`, kursy `N(10,6)`, ceny `N(15,6)`. |
| Usunięte rekordy | Oznaczone `*` w pierwszym bajcie rekordu — pomijać (np. w firmie A 5 z 120 wierszy KD). |
| Moduły | Kolumna `PRG` słownika: `V` — VATowiec (księga, VAT, ŚT), `K` — kadry i płace, `C` — sprawy celne, `S`, `P`, `R`, `B`, `D`, `F` — inne programy pakietu. Jeden katalog firmy zawiera tabele wszystkich modułów. |

### 2.2. Identyfikatory i powiązania

- **`NR_DOK`** — identyfikator dokumentu, 5 znaków w systemie 36-kowym (`0`–`9`, `A`–`Z`), unikalny w firmie.
  Ten sam `NR_DOK` łączy wpis księgi (`KD`), kwoty kategorii (`KP`), rejestr VAT (`RV`), stopkę VAT (`RVV`),
  pozycje (`RVP`), notatki (`ND`), odpisy ŚT (`STP.NR_DOK`). **To naturalny klucz źródłowy importu.**
- **`DST_KLI`** — kod kontrahenta, 4 znaki. **`0000` to własna firma** (słownik: „Dostawcy, klienci, banki, urzędy
  i MY”); występuje jako strona dowodów wewnętrznych (w firmie B 460 wpisów księgi). Odpowiada kontrahentowi o Id 0
  w nowym programie.
- `NR_ST` — 3-znakowy numer środka trwałego; `NR_OS` — 4-znakowy numer osoby (właściciel, pracownik).
- Korekty: `KD.NR_DOKK` (identyfikator korekty), `KD.NR_DOKZ` (dokument źródłowy), rodzaj korekty `KORDZ`.
  Faktury wewnętrzne: `RV.NR_DOKF` / `RV.NR_DOKW`.

### 2.3. Wiersze techniczne — do pominięcia

W `KD`, `RV` i `RW` program trzyma **wiersze sum cząstkowych** (`historia.txt`: „Aktualizacja pozycji sum
cząstkowych w Księdze i Rejestrach”): `DATA` ma postać `RRRR.MM`, `RRRR.MM___` lub `RRRR======`, blokada `BLK = T`,
kwoty zerowe, brak numeru dowodu. Około 25 takich wierszy na rok w `KD` i 50 w `RV` (także na lata przyszłe, np. 2027).
**Import bierze tylko wiersze z pełną datą `RRRR.MM.DD`.** W firmie B 650 wierszy `RW` to wyłącznie takie sumy.

### 2.4. Wersje struktur

Wszystkie bazy mają te same struktury tabel z zakresu, z jednym wyjątkiem: dwie starsze bazy (firmy A i C) nie mają
pola `KSEF` w `KD` i `RV`. Import musi czytać pola po nazwach i tolerować brak pola dodanego w nowszej wersji
programu (nie po pozycji w rekordzie). Gwarancji obsługi wszystkich historycznych wersji DBF nie dajemy
(SPECYFIKACJA §2.3) — wzorcem jest wersja 4,20.

## 3. Tabele w zakresie zastąpienia

Znaczenie pól opisano w skrócie, tylko tam, gdzie wpływa na import lub na projekt nowych funkcji.

### 3.1. Księga dokumentów — KPiR i ryczałt

Stary program ma **jedną „Księgę Dokumentów”** (`KD`) dla KPiR, ewidencji przychodów (ryczałt) i dowodów bez VAT.
Forma opodatkowania nie zmienia tabeli — zmienia kategorie, w które trafiają kwoty.

| Tabela | Znaczenie | Najważniejsze pola |
|---|---|---|
| `KD` | Nagłówek wpisu księgi (dokument) | `NR_DOK`; `DATA` — data księgowania dla podatku dochodowego; `RD` — rodzaj dokumentu; `NDK` — numer dowodu; `DST_KLI`; `OPIS_ZG` — opis zdarzenia; `ZK` — znacznik S/Z/P/R (sprzedaż, zakup, przychód, rozchód) albo pusty; `KWOTA` — suma (koszt **ze znakiem minus**); `D_WYST`, `D_SP`, `D_OTRZ`, `D_TERMIN`, `D_ZAPLATY`; `WALUTA`, `KURS`; `RE` — wpis jest przychodem ryczałtowym; `UDZIAL` i `PPRC` — procent udziału dokumentu w VAT/PIT (puste = 100%); `KSEF`; `NR_DOKK`/`NR_DOKZ`/`KORDZ` — korekty; `BLOK` — blokada dokumentu; `UZYTK`, `KSIEG`, `DT_DOD`. Ok. 40 pól dotyczy magazynu, sprzedawców i prowizji — poza zakresem. |
| `KP` | Kwoty dokumentu w kategoriach księgi | `NR_DOK`, `KAT_KP` (1 znak), `KWOTA`, `RMD` — okres podatku dochodowego (`RRRR.MM`), `R` — wpis ręczny |
| `KPK` | Kategorie księgi (słownik firmy) | `KAT_KP`; `RM` — od kiedy ważna (pusta = od zawsze); `KP` — rodzaj: P przychód, K koszt, O odliczenie od podatku, C/D przychód/koszt z czynszu, Z składki, R remanent; `RE` — stawka ryczałtu w %; `KPIR` — numer kolumny KPiR; `KPIRS` — kolumna podsumowania; `NDRK`, `KPIRBS` — wyłączenia z wydruku |
| `RD` | Rodzaje dokumentów | `RD` (2 znaki), `ZN` — strona S/Z/R/P; ten sam kod może mieć dwie strony |
| `ROK_KS` | Lata księgowe | używana tylko przy pełnej księgowości (firma C) |

Ustalenia z danych:

- **Kategorie mają okres ważności.** W `KPK` te same kody występują dwukrotnie: z `RM = 2007.01` i bez daty, z innymi
  numerami kolumn KPiR (np. kategoria „Wynagrodzenia” — kolumna 13 bez daty i 12 od 2007.01). Mapowanie kategorii na
  kolumnę KPiR **zależy od okresu** — nowy program musi to mieć (wersjonowane reguły, AGENTS §3 pkt 7).
- **Kategorie ryczałtu** to cyfry `1`–`8` ze stawką w `KPK.RE` (w badanych firmach: 3%, 5,5%, 8,5%, 10%, 17%, 20%).
  Firma B na ryczałcie używała kategorii 3%, 5,5% i 8,5%.
- Typowe kategorie KPiR: `S` sprzedaż, `P` pozostałe przychody, `Z` zakup towarów, `U` koszty uboczne,
  `W` wynagrodzenia, `K` pozostałe wydatki, `R` reklama, `B` reprezentacja, `N` bez kosztów, `O` od podatku,
  `Q` składka zdrowotna, `M`/`T` remanent końcowy/początkowy, `E`/`F` różnice kursowe, `X`/`Y` różnice kursowe VAT–PD.
  Zestaw różni się między firmami — **słownik kategorii jest firmowy**.
- `KP.RMD` w badanych danych zawsze równa się miesiącowi `KD.DATA` (pusty w 22 wierszach firmy D). Nie zakładamy tego
  na przyszłość — import bierze okres z `RMD`, a bez niego z `DATA`.
- Suma `KP` dokumentu równa się `KD.KWOTA` (wyjątek: 4 dokumenty firmy D — do pokazania w raporcie importu, nie do
  poprawiania).
- Dokumenty **tylko w księdze, bez VAT** (polecenia księgowania, noty, wyciągi, raporty kasowe, dowody wewnętrzne,
  ZUS): firma B 448, C 145, D 152. Import musi je przenieść jako dowody księgowe bez stopki VAT.

### 3.2. Rozliczenie podatku dochodowego

| Tabela | Znaczenie | Najważniejsze pola |
|---|---|---|
| `PD` | Miesięczne rozliczenie PIT/ryczałtu (wiersz na rok i miesiąc; `MSC = 00` — wiersz otwarcia roku) | przychód, koszt, dochód — miesięcznie i narastająco (osobno najem); `STRATAPOP` — strata z lat ubiegłych; `ZUS`/`ZUSP` — składki nieujęte w kosztach; `PDST_POD`, `PODATEK`, `ZALICZKA`, `OD_PD*` — odliczenia od podatku; `ZAPLATA`, `D_ZAPLATY`, `ODSETKI`; **`FD` — forma (OF, RE, ST, SZ…)**; `PDLIN` — liniowy; `BKW` — bez kwoty wolnej; `BLKOKR` — blokada okresu; pola `P1`…`PZ` (sumy według kategorii); ok. 25 pól płacowych (FUS, FP, FGŚP) — poza zakresem |
| `PDR` | Rok podatkowy | `ZALKWRT` — zaliczki kwartalnie; sumy roczne |
| `STROK` (wspólna) | Stałe roczne: progi, stawki, kwoty, stawki ryczałtu, składki | **nie jest źródłem reguł** — np. dla 2026 r. nadal pięć dawnych stawek ryczałtu |
| `OSOBY` | Osoby; `SO = W` — właściciel, `UDZIAL` — udział | dane kadrowe poza zakresem; potrzebne tylko udziały właścicieli |

Ustalenia z danych:

- **Forma opodatkowania zmienia się w czasie** i jest zapisana per miesiąc w `PD.FD`: firma B — KPiR (OF) 2015–2018,
  ryczałt (RE) od 2018; firma D — KPiR 2012–2026; firma C — stowarzyszenie z pełną rachunkowością (FK) — poza zakresem.
- Pola `P1`…`PZ` **nie zgadzają się** z sumami `KP` (żadne z 1534 porównań w firmach B i D). `PD` to wynik obliczeń
  starego programu, przeliczany na żądanie — przy imporcie jest **wartością odniesienia do uzgodnienia**, nie danymi
  źródłowymi.
- `ZALICZKA`, `ZAPLATA`, `D_ZAPLATY` i `STRATAPOP` są potrzebne do kontynuacji rozliczenia w trakcie roku
  i w kolejnym roku (strata z lat ubiegłych).

### 3.3. Ewidencja VAT (zakres już obsługiwany przez nowy program)

| Tabela | Znaczenie | Najważniejsze pola |
|---|---|---|
| `RV` | Wiersz rejestru VAT dokumentu (strona `ZRV` S/Z) | `DATA` — data dla VAT; `NDK`, `PRZEDMIOT`, `NETTO`, `VAT`, `VPRC` — procent odliczenia; `D_SP`; `MARZA`, `MPP`, `ZVAT`/`MP` — metoda kasowa, `VATUE`, `KSEF`, `VATP` — VAT przeciwstawny |
| `RVV` | Stopka VAT | `KAT_RV`, `SV` (stawka: `23`, `8`, `5`, `0`, `ZW`, `NP`, `OO`, `-`), `NETTO`, `VAT`, **`KAT_KP`** — kategoria księgi, `RMV` — okres VAT, `RMD` — okres PIT |
| `RVP` | Pozycje dokumentu | towar, ilość, cena, netto/brutto (także po korekcie), `SV`, `KAT_RV`, `KAT_KP`, `JPK_VAT` (GTU, procedury), ok. 30 pól magazynowych |
| `RVK` | Kategorie rejestru VAT z okresem ważności | np. S/A sprzedaż opodatkowana, S/W WDT, S/E eksport, Z/A zakup, Z/C środki trwałe, Z/O samochody osobowe, Z/U import usług, Z/W WNT, Z/Z odwrotne obciążenie; `KAT_KP` — domyślna kategoria księgi; `NBZ` — kosztem jest netto/brutto/nic; `PVP` — VAT przeciwstawny (należny z zakupu) |
| `RVJ`, `RVD` | Oznaczenia JPK_VAT dokumentu i ich definicje | kody MF (`GTU_01`…`GTU_13`, `TP`, `MPP`, `RO`, `WEW`, `FP`, `IMP`, `MR_T`…) — przenoszone wprost |
| `PVAT` | Rozliczenie VAT okresu | `OKR` M/K; należny, naliczony, **`PRZENIES` — nadwyżka do przeniesienia**, `KASY`, `ZAPLATA`, `BLKOKR` |

Ustalenia z danych:

- W badanych danych jeden wiersz `RV` na dokument (struktura pozwala na obie strony — odwrotne obciążenie).
- Okres VAT różni się od okresu PIT w części dokumentów (miesiąc `RV.DATA` ≠ miesiąc `KD.DATA`: A 6, B 43, C 5) —
  import przenosi **oba okresy osobno**.
- Pole `KSEF` jest puste we wszystkich bazach — dopasowanie do faktur z KSeF tylko po NIP, numerze i dacie.
- Dokumenty tylko w VAT, bez księgi: firma B — 8.
- Przeniesienie nadwyżki VAT z ostatniego okresu starego programu (`PVAT.PRZENIES`) jest potrzebne do pierwszego
  pliku JPK_V7 w nowym programie (`P_39` podpowiadane z `P_62` poprzedniej deklaracji — ADR-075).

### 3.4. Środki trwałe

| Tabela | Znaczenie | Najważniejsze pola |
|---|---|---|
| `ST` | Karta środka trwałego | `NR_ST`, `GR` — grupa, `NR_INW`, `OPIS`, `KRST` — symbol KŚT, `DATA` — przyjęcie, `STAWKA`, `MET` — metoda, `WAR_POCZ`, `PODSTAWA`, `MIEJSCE`, `DST_KLI` i `NR_DOK` — dokument zakupu, `KAT_KP` — kategoria księgi dla odpisów, `DATA_LIK`, `PRZYCZ_LIK` |
| `STP` | Odpisy (wiersz na środek i miesiąc) | `RM`, `PODSTAWA`, `STAWKA`, `ODPIS`, `ODPIS_ROK`, `WAR_POCZ`/`WAR_KONC`, **`NR_DOK` — dokument kosztu w księdze**, `R` — wpis ręczny |
| `STZ` | Zmiany wartości (ulepszenia) | `DATA`, `WARTOSC`, `RM` — od którego odpisu, dokument podstawy |
| `STG`, `ST_KL`, `STFK`, `ST_NT` | grupy, KŚT (wspólna, 67 pozycji — niepełna), konta FK i kategorie księgi w czasie, notatki | |
| `WYPOSAZ` | Ewidencja wyposażenia | pusta we wszystkich firmach |

Ustalenia z danych: środki trwałe ma tylko firma B — jeden środek, 86 odpisów miesięcznych (2019.07–2026.08),
70 z nich z dokumentem kosztu w księdze. Odpisy są **zapisywane jako dokumenty księgi** — przy imporcie trzeba
powiązać odpis z wpisem KPiR, a nie tworzyć kosztu drugi raz. Kody metod amortyzacji (`MET`) — do potwierdzenia
(w danych pole puste, co zapewne oznacza liniową).

### 3.5. Kontrahenci

| Tabela | Znaczenie | Uwagi |
|---|---|---|
| `DK` | Kartoteka (120 pól) | nazwa w trzech liniach i nazwa skrócona; `NIP` (z kreskami) i `NIPBK` (bez); `PESEL` (przy urzędach skarbowych — czterocyfrowy kod urzędu), `REGON`, `KRS`; adres rejestrowy i korespondencyjny w polach rekordu; `KK` — kod kraju (pusty zwykle oznacza Polskę, do potwierdzenia); `TDK` — typ (K klient, D dostawca, U urząd, B bank…); `FD` — forma działalności; `KONTO` — domyślny rachunek; `J` — aktywny |
| `DKA` | Adresy (i nazwy) od daty `DATAOD` | odpowiada historii nazwy i adresu z ADR-050 |
| `KNTBNK` | Rachunki od daty, z walutą | |
| `DKG`, `ODDZIAL`, `DKK`, `DK_NT` | grupy, oddziały, osoby kontaktowe, notatki | |

Liczba kontrahentów: A 24, B 574, C 58, D 22. W firmie B 15 nieaktywnych. Ok. 40 pól (komunikatory, kartki
świąteczne, prowizje, koncesje) nie ma odpowiednika i nie jest potrzebne.

### 3.6. Pozostałe tabele pomocnicze

- `ND` — notatki do dokumentów (treść i treść drukowana) → opisy/uwagi dokumentu.
- `LOGZM` — dziennik zmian pól (tabela, klucz, pole, wartość stara/nowa, użytkownik, stanowisko, czas):
  A 471, B 3284, C 1253, D 999 wpisów. Wartości ucięte do 40 znaków — **archiwum**, nie historia audytu nowego
  programu.
- `X_STALE` — parametry programu (np. numeracja księgi w skali roku, kwartalny wydruk rejestru, od kiedy odpisy
  ŚT trafiają do księgi) — pomocne przy rozpoznaniu ustawień firmy.
- `RW`/`RWV` — rejestr operacji walutowych; `SD` — sprzedaż detaliczna; `EP`/`EKP`/`EPP` — pojazdy i ewidencja
  przebiegu — w badanych firmach puste albo same sumy.

## 4. Tabele poza zakresem (na przyszłość)

| Obszar | Tabele |
|---|---|
| Rozrachunki i płatności | `NALZOB`, `NALZOBZ`, `FORSA*`, `PRZEL*`, `TERMIN`, `NON`/`NOP`, pola sald w `KD` i `DK` |
| Magazyn | `GM*`, `MG*`, `KTLG_*` (ceny, zamienniki), `ZAM*`, `PRD*`, `OPAKZWR*`, `LIMZAL`, pola magazynowe `KD`/`RVP` |
| Kadry i płace | `OSOBY` (poza udziałem właściciela), `LST*`, `ABS*`, `PLC*`, `ZUS*`, `UZ*`, `KRTPR*`, `RCP*`, `KZP*` |
| Pełna księgowość (FK) | `PLN_KNT*`, `RST_FK*`, `ZF*`, `ADEKRET`, `ASUM*`, `ZKBO` (używa jej tylko firma C) |
| Sprawy celne, spedycja, transport | `SAD*`, `NCTS*`, `CELINA*`, `ECS*`, `ISTAT*`, `TARCEL*`, `ZLEC*`, `LK*` |

## 5. Zestawienie firm z archiwum (bez danych identyfikujących)

| Firma | Lata zapisów księgi | Wpisy KD | Wiersze RV | Kontrahenci | Forma opodatkowania wg `PD.FD` | Inne |
|---|---|---|---|---|---|---|
| A | 2022 | 40 | 40 | 24 | KPiR (OF) | dokumenty w walutach obcych |
| B | 2016–2026 | 2028 | 1588 | 574 | KPiR 2015–2018, ryczałt od 2018 | 1 środek trwały, płace, rozrachunki 2017–2018 |
| C | 2017–2021 | 210 | 65 | 58 | stowarzyszenie, pełna rachunkowość | FK — poza zakresem |
| D | 2012–2026 | 244 | 92 | 22 | KPiR | mały magazyn 2016–2017 |

Piąty katalog to kopia testowa firmy B — do prób importu, nie do przenoszenia.

## 6. Wnioski dla nowego programu

1. **Jedno źródło wpisu, kilka ewidencji.** Stary `KD`+`KP` to dokładnie projekcja „dokument → zapisy PIT”, a `RV`+`RVV`
   → „dokument → ewidencja VAT”. Nowy program ma już drugą część (ADR-069); brakuje pierwszej (KPiR/ryczałt).
2. **Okres PIT i okres VAT są osobne** i oba zapisane przy kwotach (`KP.RMD`, `RVV.RMV`, `RVV.RMD`).
3. **Kategoria księgi jest na pozycji, w stopce i w nagłówku** (`RVP.KAT_KP`, `RVV.KAT_KP`, `KP`). Nowy program ma
   `AccountingCategoryId` na pozycji dokumentu (ADR-049) — trzeba mu nadać znaczenie: kolumna KPiR albo stawka
   ryczałtu, z okresem ważności.
4. **Dowody bez VAT** (ZUS, wynagrodzenia, odpisy, PK) są pełnoprawnymi wpisami księgi.
5. **Wyniki obliczeń (`PD`, `PVAT`) są pochodne** — import ich nie zastępuje własnymi obliczeniami ani odwrotnie;
   służą do uzgodnienia i do kontynuacji (zapłacone zaliczki, strata, nadwyżka VAT).
6. **Słowniki są firmowe i zmienne w czasie** (`KPK`, `RVK` z `RM`) — import wymaga mapowania zatwierdzanego przez
   operatora, nie wbudowanej tabeli przekodowań.

## 7. Czego analiza nie przesądza

- Znaczenie części pól (wiersz `PD` z `MSC = 00`, kody `ST.MET`, puste `DK.KK`, `PD.P1`…`PZ`) — do potwierdzenia
  na danych właściciela i w instrukcji starego programu przy wdrażaniu odpowiedniego kroku importu.
- Moduły innych programów pakietu nie były analizowane.
- Analiza objęła cztery firmy; inne bazy mogą używać funkcji, których tu nie ma (np. WNT, marża, sprzedaż
  detaliczna, wyposażenie). Rozpoznanie bazy w imporcie (ADR-080 §4.1) ma to wykazać przed przeniesieniem danych.
