# ADR-080: import danych historycznych ze starego VATowca (DBF)

Data: 2026-12-14. **Status: PRZYJĘTY** 2026-12-19 przez właściciela („Akceptuję, wdrażaj ADR-080, rób commity i pushe”);
decyzje w §9. W trakcie wdrażania.

Powiązane: [analiza bazy starego programu](../stary-vatowiec-baza-dbf.md),
[plan zastąpienia starego VATowca](../plan-zastapienia-starego-vatowca.md); ADR-049 (dokumenty), ADR-050 (historia
nazwy i adresu kontrahenta), ADR-051/052 (importy JPK — wzór podglądu i konfliktów), ADR-053/055 (FakturaXL, KSeF —
znakowanie historii, nienadpisywanie zmian ręcznych), ADR-058 (kod kontrahenta nadaje użytkownik), ADR-069 (ewidencja
VAT, blokada „VatRegister”, rodzaj wiersza `Imported`), ADR-073 (baza plików firmy), ADR-078 (idempotencja).

## 1. Kontekst

Polecenie właściciela (2026-12-14): nowy program ma zastąpić stary VATowiec w KPiR, ryczałcie ewidencjonowanym
i środkach trwałych; trzeba „pomyśleć o mechanizmie umożliwiającym import danych historycznych”. Firmy prowadzą
w starym programie wieloletnią historię (w archiwum do 15 lat), a przejście bez niej oznacza:

- brak danych do korekt JPK i deklaracji za poprzednie okresy (do 5 lat wstecz);
- brak ciągłości rozliczeń: zapłaconych zaliczek w trakcie roku, straty z lat ubiegłych, nadwyżki VAT do przeniesienia,
  planów amortyzacji;
- ponowne wpisywanie kartoteki kontrahentów.

Budowę bazy opisuje [analiza](../stary-vatowiec-baza-dbf.md). Najważniejsze: pliki dBase III w CP852, firma = katalog,
dokument = `NR_DOK` łączący księgę (`KD`/`KP`), VAT (`RV`/`RVV`/`RVP`) i odpisy ŚT (`STP`); wiersze sum cząstkowych
do pominięcia; słowniki kategorii firmowe i zmienne w czasie.

## 2. Zasady

1. **Przenosimy zapisy tak, jak je zrobiono w starym programie** — kwoty, okresy, kategorie i numery. Import nie
   przelicza historycznych podatków według nowych reguł i nie „poprawia” danych (zasada integralności z AGENTS.md,
   ADR-049 „dokument jak wystawiono”). Rozbieżności (np. suma `KP` ≠ `KD.KWOTA`) pokazuje raport, nie import.
2. **Nie zgadujemy.** Co nie wynika jednoznacznie z danych, przepisów albo zatwierdzonego mapowania, czeka na decyzję
   operatora: kategoria bez odpowiednika, kontrahent pasujący do kilku rekordów, dokument już istniejący w nowym
   programie (z KSeF, FakturaXL, importu JPK). Pozostała część importu idzie dalej — problem jednego dokumentu nie
   zatrzymuje całości (jak decyzja właściciela przy FakturaXL, 2026-12-13); całość wstrzymuje tylko brak mapowania
   słownika, bez którego nie da się przenieść żadnego dokumentu.
3. **Idempotencja i ślad źródła.** Każdy przeniesiony rekord ma trwałe powiązanie z kluczem źródłowym
   (firma źródłowa, tabela, klucz — np. `KD/001QX`). Ponowny import tej samej paczki nic nie dubluje.
4. **Dowód źródła.** Oryginalne pliki DBF trafiają w całości do bazy plików firmy (ADR-073) z manifestem
   (nazwa, rozmiar, SHA-256). Zawsze można sprawdzić, z czego powstał zapis.
5. **Import moduł po module.** Kontrahenci, dokumenty i VAT można przenieść już teraz; zapisy KPiR, ewidencji
   przychodów, rozliczeń PIT i środków trwałych — po wdrożeniu odpowiednich modułów (plan, etapy 2–5). Dane czekają
   w strefie przejściowej, a mapowania zatwierdzone wcześniej obowiązują dalej.
6. **Bez zmian w starym programie i jego plikach.** Czytamy kopię, nie zapisujemy w katalogu źródłowym.
7. **Testy wyłącznie na fikcyjnych plikach DBF** tworzonych przez testy; próby na plikach właściciela —
   `LocalSampleFact` (bez pliku: pominięte), jak w innych importach.

## 3. Architektura

### 3.1. Kto co robi

| Warstwa | Zadanie |
|---|---|
| Klient (Desktop) | Wybór katalogu firmy starego programu (i opcjonalnie katalogu wspólnego). Klient **wybiera tylko pliki z zakresu** (lista w §5) — tabel kadrowo-płacowych (PESEL, wynagrodzenia pracowników) nie wysyła. Liczy manifest, pakuje i wysyła porcjami. Ekrany: rozpoznanie, mapowania, decyzje, uzgodnienie. Nie interpretuje DBF — jedno miejsce reguł. |
| API | Przyjęcie paczki, zapis do bazy plików (ADR-073), odczyt DBF, strefa przejściowa, mapowania, próba, zapis, raporty. Kod w `Core.Infrastructure/Imports/Legacy`, reguły przekształceń bez EF w `Core.Application` (jak `VatEntryCalculator`). |
| Operations | Bez nowej roli; zakłada tylko roczną bazę plików, gdy jej brak (operacja `FileStore`, jak dziś). |

### 3.2. Czytnik DBF

Własny, mały czytnik dBase III (nagłówek, opisy pól, rekordy, znacznik usunięcia, strona kodowa z bajtu 29:
`0x64` CP852, `0xC8` CP1250, inne — odmowa z komunikatem). Format jest prosty i stały, a własny czytnik nie wnosi
zależności licencyjnej. Pola odczytujemy **po nazwie**; brak pola znanego z nowszej wersji = wartość pusta i uwaga
w rozpoznaniu, nieznane pole = informacja. Liczby przez `decimal` z tekstu (AGENTS §3 pkt 6), daty z tekstu
`RRRR.MM.DD` — nieczytelna data to problem rekordu, nie domysł.

Słownik `STR_DBF` starego programu nie jest kopiowany do programu ani repozytorium (AGENTS §9). Importer zna wyłącznie
pola tabel z zakresu, zapisane własnymi definicjami dla wersji 4,20.

### 3.3. Strefa przejściowa w bazie firmy (schemat `legacy`)

| Tabela | Zawartość |
|---|---|
| `legacy.ImportBatches` | paczka: źródło (nazwa katalogu, wersja programu z plików, znaczniki), skrót manifestu, Id pliku w bazie plików, stan, trwały aktor, czasy |
| `legacy.SourceRecords` | rekord źródłowy: paczka, tabela, klucz źródłowy, skrót treści, treść (JSON wartości tekstowych po dekodowaniu, bez interpretacji), znacznik usunięcia w źródle |
| `legacy.Mappings` | zatwierdzone mapowania słowników: rodzaj słownika, kod źródłowy, okres ważności źródła, cel, aktor, czas |
| `legacy.RecordLinks` | powiązanie: tabela i klucz źródłowy → rodzaj i Id rekordu w nowym programie; stan (przeniesiony, pominięty, konflikt, czeka na moduł), powód, paczka |
| `legacy.Issues` | problemy rekordów: waga (blokuje rekord / informacja), kod, opis po polsku, rekord źródłowy |

Jedna ogólna tabela rekordów zamiast kopii każdej tabeli DBF — przekształcenia czytają treść JSON i są testowane na
fikcyjnych rekordach. Wartości z PESEL nie są pokazywane przez API ze strefy przejściowej; przeniesienie PESEL do
kartoteki wymaga prawa `ManageContractorPesel` (ADR-030), bez niego pole jest pomijane z uwagą.

Strefa przejściowa jest robocza: po zakończeniu importu firmy („Zakończ import”) treść rekordów jest usuwana, zostają
powiązania, problemy i oryginał w bazie plików (decyzja — §9 pkt 6).

## 4. Przebieg

### 4.1. Rozpoznanie (bez zapisu)

Raport: strona kodowa, wersja struktur (pola brakujące i nadmiarowe), liczby rekordów i zakres lat na tabelę, formy
opodatkowania w latach (`PD.FD`, `PD.PDLIN`, `PDR.ZALKWRT`), okres VAT (`PVAT.OKR`), funkcje użyte w danych (marża,
metoda kasowa, WNT/WDT, waluty, środki trwałe, korekty), tabele poza zakresem z danymi (informacja, że nie zostaną
przeniesione), wiersze usunięte i sum cząstkowych (pominięte).

### 4.2. Wczytanie do strefy przejściowej

Rekordy z pełną datą, nieusunięte. Ponowne wczytanie: ten sam skrót rekordu — bez zmian; zmieniony rekord — nowa
wersja w strefie i znacznik „zmieniony w źródle” (pozwala pracować w starym programie w okresie przejściowym
i dociągać zmiany).

### 4.3. Mapowania słowników (decyzja operatora)

Program **proponuje**, operator **zatwierdza**. Mapowanie jest okresowe tam, gdzie źródło ma okres (`KPK.RM`, `RVK.RM`).

| Źródło | Cel | Propozycja |
|---|---|---|
| `RD` + strona `ZN` | rodzaj dokumentu (`doc.DocumentKinds`) | po kodzie i opisie, brak → nowy rodzaj po zatwierdzeniu |
| `KPK.KAT_KP` w okresie | kategoria księgowa z kolumną KPiR albo stawką ryczałtu (plan, etapy 2 i 4) | po `KPK.KPIR` i `KPK.RE` |
| `RVK` (`ZRV`, `KAT_RV`) + `SV` | kategoria i stawka VAT, rejestr VAT (ADR-069) | po opisie i stawce; odwrotne obciążenie, WNT, import usług — zawsze decyzja |
| `RVJ`/`RVP.JPK_VAT` | oznaczenia JPK (`doc.VatRegisterMarkers`) | wprost — kody MF |
| `ST.GR`, `ST.KRST`, `ST.MET` | grupa, KŚT, metoda amortyzacji (etap 5) | KŚT po symbolu ze słownika publicznego; metoda — decyzja |
| waluty, kraje | `ref.Currencies`, kody krajów | wprost po kodzie ISO |

Mapowania zapisują się w firmie; drugi import tej samej firmy ich nie powtarza. Kopiowanie mapowań z innej firmy —
później, jeśli okaże się potrzebne.

### 4.4. Kontrahenci

- `DST_KLI = 0000` → kontrahent 0 (własna firma). Danych firmy import nie nadpisuje — różnice pokazuje.
- Pozostali: dopasowanie do istniejącej bazy (także spoza kartoteki — ADR-058) po NIP, numerze VAT UE, a dla osób bez
  NIP po PESEL (z prawem). Jeden wynik → powiązanie bez zmiany istniejących danych; brak → nowy kontrahent; kilka →
  decyzja operatora.
- Nowy kontrahent: nazwa z trzech linii, numery, adres rejestrowy i korespondencyjny, rachunki (`KNTBNK`, `DK.KONTO`),
  historia nazwy i adresów z `DKA` jako wersje z `ValidFrom` (ADR-050). Numery niepoprawne zapisują się
  z ostrzeżeniem i audytem (ADR-021/062). Kod kartoteki — nazwa skrócona (§9 pkt 3).

### 4.5. Dokumenty i ewidencja VAT

- Dokument (`doc.Documents`): rodzaj, numer `NDK`, daty (wystawienie, sprzedaż, otrzymanie, termin), waluta i kurs,
  opis zdarzenia, uwagi i notatki `ND`; strony z `DST_KLI` i `0000` według strony dokumentu; pozycje z `RVP`
  (gdy są), stopka VAT z `RVV`; dokumenty bez VAT (PK, NT, WB, ZUS, wynagrodzenia, odpisy) — dokument bez stopki.
  Korekty — powiązanie z dokumentem korygowanym (`NR_DOKK`/`NR_DOKZ`).
- Wiersze ewidencji VAT (`doc.VatRegisterEntries`) z `RV`/`RVV`: rejestr z mapowania, **miesiąc z `RVV.RMV`**
  (bez niego z `RV.DATA`), kwoty jak w źródle, rodzaj wiersza `Imported` (ADR-069 §13.2 — „nie ustalono” kompletności;
  opis rodzaju „z importu JPK” trzeba wtedy uogólnić albo dodać źródło wiersza).
  Pola K wyliczane z mapy tylko dla okresów, w których mapa działa (od października 2020 — ADR-069 §14.6); wcześniejsze
  okresy — wiersze archiwalne z kwotami według kategorii i stawek, bez pól K (§9 pkt 4).
- **Dokument już w nowym programie** (pobrany z KSeF, FakturaXL, z importu JPK): dopasowanie po NIP kontrahenta,
  numerze i dacie wystawienia. Jedno trafienie → propozycja „połącz” (dokument zostaje, dochodzą zapisy księgi
  i powiązanie), decyzja operatora; kilka trafień → decyzja; wiersze ewidencji VAT wpisane w nowym programie nie są
  zastępowane (jak konflikt importu JPK, ADR-069 krok 5).
- Zapis porcjami po miesiącu, pod blokadą „VatRegister” (ta sama co import JPK); dokument, wiersze ewidencji,
  powiązanie i audyt w jednej transakcji. Historia dokumentu znakowana przedrostkiem `legacy-` (wymóg ADR-055 dla
  importów).

### 4.6. Moduły etapów 2–5 (gdy powstaną)

| Dane źródłowe | Cel | Uwagi |
|---|---|---|
| `KD` + `KP` (`RMD`) | zapisy KPiR | kolumna z mapowania na okres, Lp. jak w starym programie w zaimportowanych latach (§9 pkt 5) |
| `KD.RE` + `KP` (kategorie ryczałtu) | ewidencja przychodów | stawka z mapowania na okres |
| `KP` kategorii remanentu | remanenty (spis z natury) | |
| `PD`, `PDR` | historia rozliczeń okresów (zaliczki, zapłaty, strata) | **zapis archiwalny, tylko do odczytu**, źródło „stary VATowiec”; nowy program liczy dalej od pierwszego okresu po przejściu |
| `PVAT` | historia rozliczeń VAT; nadwyżka do przeniesienia | podpowiedź `P_39` dla pierwszego JPK po przejściu |
| `ST`, `STZ`, `STP` | karty środków, zmiany wartości, wykonane odpisy | odpis powiązany z zaimportowanym dokumentem kosztu (`STP.NR_DOK`) — bez drugiego kosztu; plan od pierwszego miesiąca po przejściu liczy nowy program |

### 4.7. Próba i zapis

„Próba” wykonuje pełne przekształcenie bez trwałego zapisu i daje raport: liczby dokumentów i wpisów, problemy
(blokujące rekord / informacyjne), konflikty z istniejącymi danymi, sumy kontrolne. „Importuj” zapisuje te same wyniki,
o ile od próby nie zmieniły się dane ani mapowania (token planu jak `PlanToken` w imporcie JPK, ADR-069 krok 5).

### 4.8. Uzgodnienie

Raport porównuje — dla każdego miesiąca i roku — nowy program ze starym:

- sumy kolumn KPiR i przychodów według stawek z sumami `KP` źródła;
- VAT należny i naliczony z wierszami `RV`/`RVV` i z `PVAT`;
- przychód, koszt, dochód, zaliczki z `PD` (gdy moduł rozliczeń istnieje);
- liczby dokumentów, kontrahentów, środków i odpisów.

Uzgodnienie VAT obejmuje też miesiące i strony rejestru obecne tylko w Vatowcu (przegląd `98c977d`, R10, 2026-12-24) —
od początku importu do ostatniego miesiąca starego programu. Miesiąca z taką różnicą program nie proponuje do zamknięcia.

Różnice są wymienione z dokumentami, których dotyczą. Program ich nie usuwa sam; operator zapisuje wyjaśnienie albo
poprawia dane świadomie, z audytem.

### 4.9. Ponowny import i okres przejściowy

- Ten sam rekord bez zmian — pominięty.
- Rekord zmieniony w źródle, którego nie zmieniano w nowym programie — aktualizacja z audytem `legacy-`.
- Rekord zmieniony w obu programach — konflikt do decyzji („zostaw z nowego programu” / „zastąp ze starego”).
- Rekord usunięty w źródle — tylko raport; import niczego nie usuwa.

## 5. Zakres plików

| Przenoszone jako dane | Tylko w archiwum (bazie plików) | Klient nie wysyła |
|---|---|---|
| `DK`, `DKA`, `KNTBNK`, `KD`, `KP`, `KPK`, `RD`, `RV`, `RVV`, `RVP`, `RVK`, `RVJ`, `ND`, `PD`, `PDR`, `PVAT`, `ST`, `STP`, `STZ`, `STG`, `STFK`, `ST_NT`, `WYPOSAZ`, `X_STALE` | `LOGZM` (dziennik zmian starego programu), `DKG`, `ODDZIAL`, `DKK`, `DK_NT`, `KTLG` | tabele kadrowo-płacowe (`OSOBY`, `LST*`, `ABS*`, `PLC*`, `ZUS*`, `UZ*`…), rozrachunki, magazyn, FK, sprawy celne — do czasu, gdy powstaną te moduły |

Udziały właścicieli (`OSOBY.UDZIAL`) wpisuje użytkownik w profilu podatkowym — nie przenosimy tabeli osób z danymi
kadrowymi.

## 6. Uprawnienia i bezpieczeństwo

- Import zapisuje dokumenty i kartotekę firmy — wymaga `EditDocuments` i `EditContractors`, bez osobnego
  prawa do importu (§9 pkt 2). Każdy zapis z CSRF, idempotencją (`core.IdempotentOperations`, `OperationKind`
  `Legacy:<krok>`) i audytem.
- Treści rekordów, PESEL i ścieżek nie logujemy; logi — typ wyjątku i miejsce w kodzie (zasada etapu
  stabilizacyjnego 2).
- Pliki z danymi realnych firm nigdy nie trafiają do repozytorium ani testów.

## 7. Wdrożenie krokami

1. Czytnik DBF, paczka, archiwum w bazie plików, strefa przejściowa, raport rozpoznania (bez zapisu danych).
2. Mapowania słowników, kontrahenci.
3. Dokumenty i ewidencja VAT, konflikty z istniejącymi dokumentami, uzgodnienie VAT, przeniesienie nadwyżki.
4. KPiR i ryczałt (po etapach 2 i 4 planu), historia rozliczeń `PD`.
5. Środki trwałe (po etapie 5 planu).

Każdy krok: migracja firmy (schemat `legacy`), testy jednostkowe przekształceń, testy SQL importu na fikcyjnych DBF,
próba `LocalSampleFact` na kopii testowej jednej firmy z archiwum.

## 8. Czego ten ADR nie obejmuje

Rozrachunków, płatności, magazynu, kadr i płac, pełnej księgowości, spraw celnych; importu z innych programów
(mechanizm strefy przejściowej i mapowań można później wykorzystać także dla nich); wersji DBF innych niż 4,20
bez osobnej analizy.

## 9. Decyzje właściciela (2026-12-19)

1. **Zakres lat:** domyślnie cała historia z bazy; osoba importująca może wskazać późniejszy rok początkowy.
2. **Prawo do importu:** wystarczą prawa edycji dokumentów i kontrahentów (`EditDocuments` i `EditContractors`). Bez osobnego prawa.
3. **Kod w kartotece:** nazwa skrócona ze starego programu staje się kodem kontrahenta. To wyjątek od ADR-058, tylko dla tego importu. Nazwa powtórzona
   albo zajęta czeka na decyzję operatora; program nie dopisuje do niej numerów. Kodu nadanego już w nowym programie import nie zmienia.
4. **VAT sprzed października 2020 r.:** przenosimy do wglądu, z kwotami według stawek i kategorii, bez pól K. JPK_V7 z nich nie powstanie.
5. **Numeracja:** w zaimportowanych latach zostają Lp. i numery dowodów ze starego programu. Nowy program numeruje od pierwszego okresu po przejściu.
   Dziś Lp. liczą `KpirOrder` i `RevenueOrder`, więc wpis z importu musi mieć zapisaną dawną Lp., a ekran, wydruk i plik JPK muszą jej użyć.
6. **Strefa przejściowa:** treść rekordów usuwamy po „Zakończ import”. Zostają oryginalne pliki w bazie plików, powiązania i problemy.
7. **Zamknięcie okresów:** po uzgodnieniu program proponuje miesiące do zamknięcia, a użytkownik zatwierdza wszystkie albo wybrane. Sam niczego nie zamyka.

## 10. Stan wdrożenia

### 10.1. Odstępstwa od projektu

Dane największej sprawdzonej firmy mają po spakowaniu kilka megabajtów, więc mechanizm jest prostszy niż w §3:

- **Jedna paczka zamiast porcji.** Klient wysyła cały ZIP w jednym żądaniu (najwyżej 20 MB po spakowaniu, 200 MB po rozpakowaniu).
- **Bez tabeli `legacy.SourceRecords`.** Każdy krok czyta rekordy z oryginalnej paczki w bazie plików. Nie ma kopii danych starego programu w bazie firmy,
  więc nie ma też czego usuwać po zakończeniu (§9 pkt 6 jest spełniony bez czyszczenia).
- **Bez tabeli `legacy.Issues`.** Uwagi są liczone na nowo przy każdym otwarciu paczki.
- **Zmiana rekordu w źródle** — po skrócie treści zapisanym w `legacy.RecordLinks` (krok 2).
- **`KTLG` czytamy, `X_STALE` tylko archiwizujemy** (w §5 jest odwrotnie). Nazwy towarów i usług są potrzebne do pozycji dokumentów, a z ustawień starego programu import nie korzysta.
- Bez paczki z „katalogu wspólnego” starego programu: żadna z używanych tabel w nim nie leży.
- **Dawnych rozliczeń podatku (`PD`) nie kopiujemy do osobnej tabeli.** Zakładka „Uzgodnienie podatku” czyta je z oryginalnej paczki. Nie powstają z nich rozliczenia Vatowca,
  bo zapisanego rozliczenia nie da się zmienić, a tu nie byłoby go z czego odtworzyć. Wpłaty i stratę roku przejścia wpisuje użytkownik.

### 10.2. Krok 1 — wdrożony 2026-12-19

| Element | Miejsce |
|---|---|
| Lista plików i kontrakt | `LegacyImportContracts` (SharedContracts) — jedyna lista tabel dla klienta i serwera |
| Czytnik dBase, paczka, rozpoznanie | `Core.Application/Legacy`: `DbfReader`, `LegacyPackage`, `LegacyScanner` |
| Baza firmy | schemat `legacy`, tabela `ImportBatches`, migracja `LegacyImportAdr080` |
| Zapis i API | `LegacyImportService`, `…/legacy-import` (`scan`, przyjęcie, lista, ponowne rozpoznanie) |
| Ekran | IMPORTY → „Import ze starego VATowca” (`LegacyImportViewModel`, `LegacyFolder`) |

- Rozpoznanie niczego nie zapisuje. Przyjęcie zapisuje samą paczkę; ta sama treść przyjęta drugi raz daje tę samą paczkę.
- **Dane innej firmy są odrzucane:** NIP kontrahenta `0000` musi być taki sam jak NIP firmy w Vatowcu. Bez NIP w Vatowcu danych nie można przyjąć.
- Wiersz z datą w innej postaci niż `RRRR.MM.DD` to suma cząstkowa i jest pomijany. Gdy ma numer dowodu, kontrahenta i kwotę, jest wykazany jako dokument z nieczytelną datą.
- Forma opodatkowania w latach pochodzi z `PD.FD` (`RE` — ryczałt, `OF` i `SC` — skala albo liniowy według `PDLIN`). Innych kodów program nie tłumaczy.
- Próba na pięciu katalogach właściciela (tylko odczyt): wszystkie dały się odczytać bez uwag wstrzymujących.

### 10.3. Krok 2 — wdrożony 2026-12-19

| Element | Miejsce |
|---|---|
| Odpowiedniki słowników | `LegacyDictionaries` (użyte pozycje i propozycje), `LegacyMappingService`, tabela `legacy.Mappings` |
| Kontrahenci | `LegacyContractors` (odczyt), `LegacyContractorPlanner` (plan), `LegacyContractorService` (decyzje i zapis), tabela `legacy.ContractorDecisions` |
| Powiązania rekordów | `legacy.RecordLinks` — numer i skrót rekordu źródłowego, rekord Vatowca, czy założył go import |
| Baza firmy | migracja `LegacyMappingsAdr080` |
| API | `…/legacy-import/{paczka}/mappings`, `…/contractors`, `…/contractors/decisions` |
| Ekran | zakładki „Słowniki” i „Kontrahenci”, decyzja w panelu pod tabelą (`LegacyStepEditors`) |

**Słowniki**

- Na liście są tylko pozycje, których dane używają. Zapisuje się wyłącznie to, co zatwierdził użytkownik. Brak kategorii księgowej i brak rejestru VAT to też decyzja.
- Kategoria księgi ma odpowiednik na okres (`KPK.RM`). Kwoty VAT nie mają okresu, bo `RVK.RM` jest w sprawdzonych danych zawsze puste.
- Skrót rodzaju używany po dwóch stronach (np. sprzedaż i zakup) nie ma propozycji, bo symbol rodzaju w Vatowcu jest jeden.
- Bez propozycji zostają m.in. odwrotne obciążenie, środki trwałe w rejestrze VAT (Vatowiec nie ma takiego rejestru na start) i kraj wpisany samą nazwą.

**Kontrahenci**

- Do decyzji trafiają: ten sam numer albo nazwa u kilku kontrahentów oraz kod powtórzony lub zajęty. Pozostali są gotowi od razu. „Czeka” oznacza kraj bez zatwierdzonego odpowiednika.
- Użytkownik wybiera z listy: nowy, istniejący w Vatowcu albo ten sam co inny kontrahent starego programu.
- Istniejącej karty import nie zmienia. Jedyny wyjątek to kod, gdy karta go nie ma.
- Kilka starych kart może wskazywać jedną kartę Vatowca bez kodu. Kod nadaje wtedy tylko jedna z nich. Gdy kody są różne, karty wracają do decyzji z podanymi numerami i kodami (2026-12-24).
- Zapis sprawdza skrót planu pokazanego użytkownikowi (`PlanToken`), więc powtórzone żądanie niczego nie zakłada drugi raz. Osobny klucz operacji nie jest potrzebny.
- Historia nazwy i adresu przechodzi tylko wtedy, gdy daty w `DKA` są jednoznaczne, a ostatnia wersja zgadza się z bieżącą kartą. W przeciwnym razie przechodzą bieżące dane, z uwagą.
- Numer kontrahenta z innego kraju UE jest numerem VAT UE tylko wtedy, gdy ma prefiks kraju. Bez prefiksu zostaje numerem krajowym.
- Rachunki zapisują się jako niedomyślne. Rachunek o niepoprawnym numerze jest pomijany, z uwagą.
- Telefon, e-mail, strona i opis tworzą jeden kontakt.
- **Pole `PESEL` przy urzędzie skarbowym to kod urzędu** (ustalenie właściciela 2026-12-19: „Naczelnik US, PESEL to kod US”). Wartość ze słownika urzędów MF nie staje się numerem PESEL i nie łączy kart.
  Kod z nazwą urzędu trafia do uwag kontaktu. Osoby porównujemy tylko po pełnym, 11-cyfrowym numerze PESEL.
- Nie przechodzą: termin i forma zapłaty, rabat, waluta kontrahenta, gmina i powiat.
- Kontrahent poprawiony w starym programie po przeniesieniu jest tylko wykazany. Użytkownik poprawia kartę sam i oznacza zmianę jako uwzględnioną (odstępstwo od §4.9).

**Próba na pięciu katalogach właściciela** (tylko odczyt, firma tymczasowa, zatwierdzone wszystkie propozycje):

| Katalog | Kontrahenci | Gotowi od razu | Do decyzji | Czekają na kraj | Słowniki do decyzji |
|---|---|---|---|---|---|
| A | 24 | 23 | 0 | 1 | 4 |
| B | 574 | 548 | 25 | 1 | 11 |
| C | 387 | 375 | 11 | 1 | 11 |
| D | 58 | 58 | 0 | 0 | 0 |
| E | 22 | 22 | 0 | 0 | 14 |

Każdy kontrahent „do decyzji” miał propozycję. Przeniesienie największej kartoteki trwało około 2 sekund.

### 10.4. Krok 3 — wdrożony 2026-12-19

| Element | Miejsce |
|---|---|
| Odczyt | `LegacyDocuments` — dokument i wiersze ewidencji z `KD`, `RV`, `RVV`, `RVP`, `RVJ`, `ND`; bez EF |
| Plan i porcje | `LegacyDocumentPlanner` |
| Zapis | `LegacyDocumentService`; `DocumentStore.AddChildren` zapisuje też wiele dokumentów naraz |
| Uzgodnienie VAT | `LegacyVatComparison` |
| Baza firmy | `legacy.DocumentDecisions`, `legacy.VatSettlements`, `legacy.ImportBatches.StartYear`, powód `Archive` w ewidencji VAT; migracja `LegacyDocumentsAdr080` |
| API | `…/documents`, `…/documents/decisions`, `…/start-year`, `…/vat-check` |
| Ekran | zakładki „Dokumenty” i „Uzgodnienie VAT” |

**Dokumenty**

- Przeniesienie idzie porcjami po 400 dokumentów. Każda porcja to jedna transakcja: dokumenty, ewidencja VAT, powiązania i historia. Klient powtarza żądanie, dopóki są dokumenty gotowe.
- Zapis sprawdza skrót planu, a skrót obejmuje także treść do zapisu. Zmiana odpowiednika słownika po pokazaniu listy daje odmowę.
- Ten sam dokument rozpoznajemy po stronie, numerze, kontrahencie i dacie wystawienia albo po numerze KSeF. Jedno trafienie jest propozycją, a nie decyzją.
- Dokument połączony z istniejącym zachowuje treść. Dochodzą tylko wiersze ewidencji po stronie, po której ich nie miał.
- Dokument zmieniony tylko w starym programie jest zastępowany. Gdy zmieniono go też w Vatowcu (dokument albo ewidencję), wybiera użytkownik.
- Dokument usunięty w Vatowcu nie wraca sam.
- Korekta idzie po dokumencie, którego dotyczy, i czeka razem z nim.
- Zamknięty miesiąc VAT wstrzymuje dokumenty tego miesiąca.

**Ewidencja VAT**

- Wiersze mają zdarzenie `Imported` i kwoty ze starego programu. Odliczenia nie liczymy ponownie: stary program dzielił zakup z odliczeniem 50% na dwie kategorie.
- Okresy sprzed października 2020 r. mają powód `Archive`: kwoty według stawek, bez pól K i bez JPK.
- Lp. ze starego programu zostaje w `LineNumber`.
- Kwota w walucie przechodzi tylko wtedy, gdy wynika z danych na pewno (jedna stawka bez VAT). W przeciwnym razie ewidencja ma złote, a dokument uwagę.
- Procedura marży i dokument z kwotami w kilku miesiącach wstrzymują się — import ich nie obsługuje.

**Poza importem doszło**

- W „Rejestrach VAT” kolumny „Netto według stawek” i „VAT według stawek”, te same kwoty na wydruku rejestru (tylko gdy są wiersze bez pól JPK) i jako nowe zmienne szablonu.
- Podpowiedź `P_39`: bez złożonej deklaracji za poprzedni okres — nadwyżka z rozliczenia starego programu.

**Próba na pięciu katalogach właściciela** (tylko odczyt, firma tymczasowa, zatwierdzone wszystkie propozycje):

| Katalog | Dokumenty | Przeniesione | Czekają na słowniki | Miesiące VAT zgodne | Miesiące z różnicą |
|---|---|---|---|---|---|
| A | 40 | 34 | 6 | 2 | 4 |
| B | 2036 | 1943 | 93 | 164 | 58 |
| C | 1438 | 1356 | 82 | 113 | 49 |
| D | 210 | 210 | 0 | 38 | 0 |
| E | 244 | 144 | 100 | 25 | 13 |

„Miesiąc” to miesiąc i strona rejestru. Jedynym powodem różnic były dokumenty czekające na decyzję o słownikach; żaden przeniesiony dokument nie miał innej kwoty.
Największy katalog przeniósł się w około 7 sekund.

### 10.5. Krok 4 — wdrożony 2026-12-19

| Element | Miejsce |
|---|---|
| Plan, formy opodatkowania, uzgodnienie | `LegacyLedger` (Core.Application/Legacy, bez EF) |
| Zapis | `LegacyLedgerService`, blokada „Kpir” |
| Dawna Lp. | `doc.KpirEntries.LegacyNumber`, `doc.RevenueEntries.LegacyNumber`; migracja `LegacyLedgerAdr080`; kolejność i Lp. nadal tylko w `KpirOrder` i `RevenueOrder` |
| API | `…/ledger`, `…/ledger/forms`, `…/ledger/resolve`, `…/tax-check` |
| Ekran | zakładki „Księga” i „Uzgodnienie podatku” |

**Dokąd trafia dokument**

- Decyduje forma opodatkowania miesiąca ustalona w Vatowcu: skala i podatek liniowy — księga, ryczałt — ewidencja przychodów. Przy innych formach wpisu nie ma.
- Formy ze starego programu (`PD.FD`, `PDLIN`, `PELNARACH`) zapisuje przycisk „Przyjmij formy podatku”, tylko dla miesięcy bez ustalonej formy. Wymaga prawa do parametrów podatkowych firmy.
- Wpis formy obowiązuje aż do następnego. Gdy stary program zmienił formę, a w Vatowcu nikt jej od tego miesiąca nie ustalił, wpisy czekają. To samo dotyczy kodu, którego program nie tłumaczy.
- Kolumnę albo stawkę daje zatwierdzona kategoria. Kategoria ze stawką ryczałtu w miesiącu księgi i przychód bez stawki na ryczałcie czekają na użytkownika.
- Kosztów z miesięcy ryczałtu nie przenosimy — w ewidencji przychodów ich nie ma.

**Wpis**

- Jeden dokument to jeden wpis z kwotami wszystkich jego kategorii. Koszt ma w starym programie znak minus, w Vatowcu plus. Koszt działalności badawczo-rozwojowej trafia też do jej kolumny.
- Dane kontrahenta pochodzą z kartoteki na dzień wystawienia dokumentu.
- Dokument musi być wcześniej przeniesiony (krok 3). Dokument, który ma już wpis w Vatowcu, zostaje bez zmian.
- Remanent ma w starym programie tylko wartość, więc powstaje spis z jedną pozycją o tej wartości. Daty inne niż 1 stycznia i 31 grudnia czekają.
- Zamknięty miesiąc podatku dochodowego wstrzymuje zapis.

**Lp.**

- Stary program liczył Lp. od nowa w każdym miesiącu i czasem jej nie nadawał. `LegacyNumber`: numer, `0` — wpis przeniesiony bez Lp., puste — wpis Vatowca.
- W miesiącu najpierw stoją wpisy z dawną Lp., potem przeniesione bez Lp., na końcu wpisy Vatowca. Wpis Vatowca dostaje kolejny numer w roku.
- Ekran i wydruk pokazują dawną Lp. albo puste pole. Plik JPK wymaga numeru w każdym wierszu, więc gdy którejś brakuje, wiersze pliku są numerowane po kolei i program o tym pisze.
- Przeniesienie wpisu do innego miesiąca usuwa dawną Lp.

**Ponowny import**

- Skrót obejmuje gotowy wpis, dlatego odświeża go także zmiana kategorii na zakładce „Słowniki”.
- Wpis zmieniony w obu programach i wpis wycofany w Vatowcu nie zmieniają się same. Użytkownik wybiera „Weź ze starego” albo „Zostaw z Vatowca”.

**Uzgodnienie podatku**

- Miesiąc po miesiącu: przychód i koszt starego programu oraz wpisy Vatowca. Obok dawne rozliczenie `PD`, od początku roku.
- Dawne rozliczenie porównujemy z dawną księgą, a nie z tym, co już przeniesiono. Uwaga o różnicy mówi więc o starym programie, a nie o brakach importu.

**Próba na pięciu katalogach właściciela** (tylko odczyt, firma tymczasowa, zatwierdzone wszystkie propozycje i formy podatku):

| Katalog | Wpisy księgi | Wpisy ewidencji przychodów | Spisy | Czekają | Miesiące zgodne | Miesiące z różnicą |
|---|---|---|---|---|---|---|
| A | 34 | 0 | 0 | 5 | 1 | 3 |
| B | 392 | 173 | 1 | 26 | 77 | 23 |
| C | 587 | 88 | 1 | 31 | 53 | 24 |
| D | 0 | 0 | 0 | 39 | 20 | 0 |
| E | 102 | 0 | 0 | 23 | 10 | 14 |

- Wszystkie różnice wynikają z dokumentów, które czekają na decyzję w słownikach. Żaden przeniesiony wpis nie miał innej kwoty.
- Katalog D: od 2019 r. stary program ma kod formy, którego nie tłumaczymy, dlatego 39 dokumentów czeka na formę opodatkowania. Miesiące „zgodne” nie mają tam jeszcze żadnych kwot.
- Największy katalog przeniósł się w około 2 sekundy.

### 10.6. Krok 5 — wdrożony 2026-12-19

| Element | Miejsce |
|---|---|
| Plan kart, odpisów i wyposażenia | `LegacyAssets` (Core.Application/Legacy, bez EF) |
| Zapis | `LegacyAssetService`; karty zapisuje `AssetService`, blokada „Kpir” |
| Dokument odpisu | `asset.AssetWriteOffs.DocumentId`, tylko odpisy sprzed prowadzenia kartoteki; migracja `LegacyAssetsAdr080` |
| API | `…/assets`, `…/assets/resolve` |
| Ekran | zakładka „Środki trwałe” |

**Odpisy**

- Stary program zapisuje cały plan odpisów z góry, już przy założeniu karty. Wykonany jest tylko odpis z numerem dokumentu kosztu i tylko taki przenosimy, jako dotychczasowy odpis karty.
- Koszt odpisu to kwota z księgi starego programu. Może być mniejsza od odpisu, np. przez limit samochodu. W miesiącu bez księgi koszt wynosi 0,00. Gdy kwoty kosztu nie da się ustalić, karta czeka.
- Karta wskazuje dokumenty odpisów przeniesione w kroku 3. Nowych dokumentów ani wpisów księgi ten krok nie tworzy, więc koszt nie powstaje drugi raz. Dokumentu odpisu nie można usunąć, dopóki wskazuje go karta.
- Dalsze odpisy Vatowiec liczy sam i zatwierdza się je jako „Odpisy miesiąca”.

**Karta**

- Metoda liniowa jest wpisywana tylko wtedy, gdy potwierdzają ją wszystkie zapisane odpisy (podstawa × stawka / 12). Inaczej karta nie ma metody i dalszych odpisów nie będzie, dopóki użytkownik jej nie wybierze.
- `STZ` podaje nową wartość środka, a karta — różnicę, jako korektę wartości. Stary program nie mówi, czy to było ulepszenie.
- Symbol KŚT spoza obecnej klasyfikacji zostaje pusty, z uwagą. Powtórzony numer inwentarzowy dostaje dopisek z numerem komputerowym starego programu.
- Przyczyna wykreślenia jest w starym programie dowolnym tekstem, więc rodzaj wykreślenia wybiera użytkownik. Niezamortyzowana wartość nie staje się kosztem w Vatowcu.
- Wyposażenie to ta sama kartoteka ze statusem „wyposażenie”. Nazwa pochodzi z katalogu towarów, wartość to cena razy ilość.
- Środek wykreślony przed rokiem, od którego przenosimy, zostaje poza importem. Numer inwentarzowy zajęty w Vatowcu oznacza, że środek już tu jest.

**Ponowny import**

- Nowe odpisy dopisują się także do karty uzupełnionej w Vatowcu. Inna zmiana po obu stronach czeka na wybór użytkownika.
- Karty z odpisami zatwierdzonymi w Vatowcu import nie zastępuje.

**Próba na pięciu katalogach właściciela** (tylko odczyt, firma tymczasowa). Środki trwałe są w dwóch, po jednym; wyposażenia nie ma w żadnym.

| Katalog | Wykonane odpisy | Suma odpisów | W tym koszt | Zaplanowane, nieprzeniesione | Koniec planu Vatowca |
|---|---|---|---|---|---|
| B | 70 | 10 657,50 | 0,00 (cały okres na ryczałcie) | od 05.2025 | 08.2026, wartość netto 0,00 |
| C | 70 | 10 657,50 | 1 827,00 (2022 r. na skali) | od 05.2025 | 08.2026, wartość netto 0,00 |

Oba środki dostały metodę liniową, a plan Vatowca nie ma różnicy z przeniesionymi odpisami.

### 10.7. Zakończenie — wdrożone 2026-12-19

| Element | Miejsce |
|---|---|
| Propozycja miesięcy | `LegacyClosing` (Core.Application/Legacy, bez EF) |
| Zapis | `LegacyClosingService`; okresy zamyka wyłącznie `ClosedPeriodGuard.Close`, wspólne z Ustawieniami firmy |
| API | `…/closing`, `…/completion` |
| Ekran | zakładka „Zakończenie” |

- Propozycją jest miesiąc, w którym kwoty obu programów są równe i uzgodnienie nie ma uwag. Osobno dla VAT i dla podatku dochodowego. Bieżącego miesiąca nie można tu zamknąć.
- Miesiąc z różnicą albo uwagą zamyka się pojedynczo, z wyjaśnieniem. Wyjaśnienie zostaje przy zamkniętym okresie i w historii. Zastępuje to osobną tabelę wyjaśnień z §4.8.
- Zamykanie wymaga prawa do parametrów podatkowych firmy, tak jak w Ustawieniach firmy.
- „Zakończ import” obejmuje wszystkie paczki firmy i wstrzymuje zapisy kroków (409 `legacy_import_completed`). Niczego nie usuwa i można go cofnąć przyciskiem „Wznów import”.
- Przyjęcie nowej paczki po zakończeniu jest świadomym wznowieniem dla tej paczki.

### 10.8. Dojście do rekordu i „Nie przenoś” — wdrożone 2026-12-20

Uwagi właściciela po próbie na danych firmy: „user [ma być] w stanie szybko zidentyfikować ten dokument w starym Vatowcu i go zobaczyć” oraz „A jak oznaczyć
kontrahenta «nie przenoś»?”.

| Element | Miejsce |
|---|---|
| Rekordy pozycji słownika | `LegacyDictionaryItem.Records`, przykłady `LegacyDictionaries.Examples` |
| Zapis dokumentu w starym programie | `LegacySource` (Core.Application/Legacy, bez EF), `GET …/documents/source?key=` |
| Decyzja „Nie przenoś” | akcja `Skip` w `legacy.ContractorDecisions` i `legacy.DocumentDecisions`, migracja firmy `LegacySkipAdr080` |
| Ekran | „Pokaż dokumenty”, „Zapis w starym programie”, „Nie przenoś”, „Pomiń bez dokumentów” (przywracanie — „Przenoś”, §10.9) |

**Dojście do rekordu**

- Pozycja słownika podaje numery wewnętrzne i daty pierwszych dokumentów. „Pokaż dokumenty” zawęża listę dokumentów do tej pozycji, dla krajów — listę kontrahentów.
- Numer wewnętrzny jest domyślnie widoczny na liście dokumentów, bo po nim i po dacie znajduje się dokument w starym programie.
- Zapis pokazuje pola z polskimi nazwami, także puste. Niczego nie zapisuje.

**„Nie przenoś”**

- Decyduje wyłącznie użytkownik. Program nie pomija niczego sam; zbiorczo proponuje tylko kontrahentów bez żadnego dokumentu i pyta o zgodę.
- Decyzja jest w historii zmian i można ją cofnąć. Pominięte rekordy nie są „niedokończoną pracą” przy zakończeniu importu.
- Nie da się pominąć własnej firmy ani rekordu już przeniesionego. Dokument usunięty w Vatowcu po przeniesieniu można.
- Pominięty kontrahent nie zajmuje kodu i nikt nie może być „ten sam co” on. Jego dokumenty czekają z wyjaśnieniem, żeby nie trafiły do Vatowca bez kontrahenta.
- Pominięty dokument nie ma wpisu w księdze (stan „pominięty”). Uzgodnienie VAT i podatku liczy go dalej po stronie starego programu, więc pokazuje różnicę i powód;
  taki miesiąc zamyka się z wyjaśnieniem.
- Korekta pominiętego dokumentu przechodzi z jego numerem i datą, bez powiązania. Odpis środka trwałego przechodzi bez wskazania dokumentu kosztu. Oba przypadki mają uwagę.

### 10.9. Jedna decyzja dla wielu zaznaczonych — wdrożone 2026-12-20

Uwaga właściciela: „daj możliwość zaznaczenia wielu, np. z shiftem i kliknąć nie przenoś, przenoś itd.”. Powód: „Pomiń bez dokumentów” zostawiał kontrahentów
zatwierdzonych wcześniej zbiorczo, a pominąć dało się ich tylko pojedynczo.

- Zakładki „Kontrahenci” i „Dokumenty” mają wybór wielu wierszy: Shift, Ctrl, Shift+strzałki, Ctrl+A. Pozostałe zakładki — jeden wiersz.
- Wspólny mechanizm tabel: `RowSelection` (`Rows`, `IsMany`) zamiast `SelectedItem`; zakres to jedna zmiana w modelu. Decyzje: `LegacyImportViewModel.Marks.cs`.
- „Nie przenoś”, „Przenoś” i „Cofnij decyzję” obejmują wszystkie zaznaczone wiersze, także zatwierdzone wcześniej. Komunikat podaje liczbę wierszy bez zmian.
- „Przenoś” usuwa „Nie przenoś” i przyjmuje propozycje „do decyzji”. Propozycji dla wiersza dopiero przywróconego nie zatwierdza sam, bo użytkownik jej jeszcze nie widział.
- „Zatwierdź propozycje” i „Pomiń bez dokumentów” przy wielu zaznaczonych działają tylko na nich, inaczej na widocznych w tabeli.
- Przycisk „Przywróć pominiętych” usunięto — zastępuje go „Przenoś”. Serwer bez zmian: przyjmował już listę decyzji.

### 10.10. Rok początkowy nad zakładkami — wdrożone 2026-12-20

Zgłoszenie #2. Właściciel: „nie wiem jak w rozpoczętym imporcie zmienić i zaimportować od roku 2025”. Rok dało się zmienić, ale tylko w zakładce „Dokumenty”,
a słowniki i kontrahenci wymagali pracy dla całej historii. Pomijanie dowolnych lat właściciel odrzucił jako zbędne.

- Pole „Importuj od roku” jest nad zakładkami przez cały import, od przyjęcia danych. Rok podaje `LegacyBatch.StartYear`. Baza danych bez zmian.
- Zakres słowników i kontrahentów wyznacza wyłącznie `LegacyScope`: dokumenty od wybranego roku i przeniesione wcześniej, ich kontrahenci oraz własna firma.
- Kategoria księgi zostaje na liście także wtedy, gdy wpis dokumentu z poprzedniego roku należy do miesiąca z zakresu.
- Kontrahenta spoza zakresu nie ma na liście, nawet z zapisaną decyzją. Decyzja wraca po zmianie roku. Przeniesieni wcześniej zostają na liście.
- Zmiana roku niczego nie usuwa. Wycofanie importu — §10.11.

### 10.11. Wycofanie importu — wdrożone 2026-12-24

Uwaga użytkownika wydania 0.1.5: „czy można usunąć importowane dane albo od nowa importować całą firmę? Bo być może coś sobie źle zatwierdziłam”. Polecenie
właściciela 2026-12-24: „przygotuj Wycofaj import, następnie wdróż”.

| Element | Miejsce |
|---|---|
| Reguła — co usunąć, co zostaje i dlaczego | `LegacyRollback` (Core.Application/Legacy, bez EF) |
| Dane i zapis | `LegacyRollbackService` |
| API | `GET …/legacy-import/rollback` (podgląd), `POST …/legacy-import/rollback` |
| Ekran | zakładka „Zakończenie”, operacja „Wycofaj import” |

**Co usuwa.** Dokumenty, wiersze ewidencji VAT, wpisy księgi i ewidencji przychodów, remanenty i karty środków trwałych. Usuwane są tylko te, które według
`legacy.RecordLinks` założył import (`IsCreated`) i których od przeniesienia nikt w Vatowcu nie zmienił. Zmiana to wpis historii bez znacznika `legacy-`, a dla wiersza
ewidencji także ręczna zmiana. Środek z odpisami zatwierdzonymi w Vatowcu też zostaje. Obejmuje wszystkie paczki firmy.

**Co zostaje.** Reguła liczy zależności do ustalenia się wyniku:

- Dokument zmieniony w Vatowcu zostaje w całości, z ewidencją VAT i księgą, oraz z powiązaniem z rekordem starego programu.
- Zostaje też dokument, który:
  - ma wpis spoza importu albo zmieniony,
  - jest wskazany w danych Vatowca: środek trwały założony w Vatowcu, zestawienie odpisów, korekta podatku, źródło marży, „rozpatrzono w całości”, FakturaXL,
  - jest celem dokumentu, który zostaje.
- Zostaje też wpis księgi, ewidencji przychodów albo środek trwały z wartościami pól własnych (ADR-089). Wpisał je użytkownik, a usunęłyby się razem z rekordem.
- Wiersz ewidencji wskazany przez wiersz, który zostaje (np. zapłata po uldze na złe długi), też zostaje.

Podgląd wymienia, co zostaje i dlaczego. Usunięcie nie jest zakazane w żadnym z tych przypadków. Program nie usuwa jednak pracy użytkownika ani zapisów, od których ona zależy.

**Kontrahenci zostają zawsze.** Historia zmian kontrahenta (`audit.ContractorChanges`) ma klucz obcy do karty, a historii nie usuwamy. Kartoteka nie jest też
zapisem księgowym. Powiązania kontrahentów zostają, więc ponowne przeniesienie używa tych samych kart. Odpowiedniki słowników, decyzje, paczki, rok początkowy,
historia rozliczeń VAT (`legacy.VatSettlements`), formy opodatkowania i rodzaje dokumentów założone przez import też zostają.

**Zamknięte miesiące.** Usuwane zapisy mogą leżeć w zamkniętym okresie (VAT albo podatek dochodowy). Wtedy podgląd wymienia ten okres, a wycofanie go otwiera
tylko za zgodą (`ReopenPeriods`; bez niej 409 `confirmation_required`). Otwiera też tylko osoba z prawem do parametrów podatkowych firmy
(`TaxSettingsEndpoints.CanEdit`), z wpisem historii, tak jak w Ustawieniach firmy. Zapisane deklaracje JPK_V7 tych miesięcy zostają bez zmian, a podgląd je wymienia.

**Zapis.** Wycofanie to jedna transakcja. Blokady idą w kolejności `LegacyImport` → `DocumentCreate` → `VatRegister` → `Kpir` → `CompanyProfile` →
`DocumentDictionaries` (towary, §10.12).

- Podgląd ma skrót. Inny skrót przy zapisie daje 409 `legacy_plan_stale`.
- Każde usunięcie ma wpis historii ze znacznikiem `legacy-`. Treść usuniętego dokumentu jest w historii z przeniesienia — od tamtej pory się nie zmieniła.
- Powiązania usuniętych rekordów znikają, więc rekordy wracają na listy importu jako „gotowe”.
- Faktura KSeF traci tylko powiązanie z dokumentem.
- Zakończony import zostaje wznowiony.

### 10.12. Osobny import kontrahentów oraz towarów i usług — wdrożone 2026-12-24

Polecenie właściciela 2026-12-24: „ja bym wolał, że by każdy z tych słowników można było importować niezależnie. Ktoś może nie chcieć starego śmietnika, ale chce
sobie zaimportować towary albo usługi, albo wybrane towary/usługi. Tak samo kontrahenci”. Oraz: „daj jakąś możliwość zrobienia tegoż uzgodnienia, bo […] obecnie
import się po prostu blokuje”.

| Element | Miejsce |
|---|---|
| Plan towarów i usług (KTLG) — odczyt, propozycja, pytania | `LegacyProducts` (Core.Application/Legacy, bez EF) |
| Zapis do kartoteki towarów i usług | `LegacyProductService` |
| API | `GET`/`POST …/legacy-import/{batchId}/products`; `GET …/contractors?all=true`, `LegacyContractorMove.Keys` i `AllYears` |
| Menu | IMPORTY → „Kontrahenci ze starego VATowca”, „Towary i usługi ze starego VATowca” |
| Ekran | ten sam `LegacyImportViewModel` w trybie kartoteki (`Catalog`): zakładki „Uwagi” i kartoteka, bez roku początkowego |

**Niezależnie od reszty importu.** Obie pozycje menu otwierają ten sam import (ta sama paczka w bazie plików, te same powiązania `legacy.RecordLinks`), ale pokazują
tylko jedną kartotekę: wszystkie rekordy starego programu, bez zakresu lat (`AllYears`). Pełny import zakładką „Towary i usługi” i „Kontrahenci” robi to samo.
Rekord przeniesiony osobno pełny import uznaje za przeniesiony i używa tej samej karty — niczego nie zakłada drugi raz.

**Tylko zaznaczone.** Na starcie nic nie jest zaznaczone; „Przenieś zaznaczone” (towary) i „Przenieś zaznaczonych” (kontrahenci) przenoszą tylko wskazane wiersze
(Ctrl+A — wszystkie). Kontrahent „ten sam co” przenosi się tylko razem ze swoim celem albo po nim. Istniejących kart program nie zmienia.

**Uzgodnienie na miejscu, bez blokady.** Pytanie programu nie wstrzymuje innych wierszy i rozstrzyga się pod tabelą:

- Towar „do decyzji” — pod tabelą jest cała pozycja kartoteki (nazwa, symbol, rodzaj, jednostka, stawka, kategorie VAT i księgowe, GTU, PKWiU, GTIN, CN, PKOB).
  „Zatwierdź” zapamiętuje treść, a „Przenieś zaznaczone” zapisuje ją razem z gotowymi. Serwer przyjmuje „do decyzji” tylko z treścią podaną przez użytkownika
  i sprawdza ją według słowników firmy (`LegacyProducts.Check`).
- Kontrahent bez kraju — kod kraju wpisuje się pod tabelą („Zatwierdź kraj”). Zapis jest odpowiednikiem kraju z zakładki „Słowniki” i dotyczy wszystkich
  kontrahentów z tym samym krajem w starym programie.

**Co program proponuje, a o co pyta (towary).** Pytania zamiast zgadywania: rodzaj „M” (marża) i nieznany, stawka spoza słownika, kategoria rejestru VAT albo księgi
bez zatwierdzonego odpowiednika (§10.3), kilka kodów GTU albo kod spoza słownika, ta sama nazwa albo symbol w kartotece. Pole puste w starym programie zostaje puste.
Wpisy zastępcze (nazwa od „!”) nie są towarami — nie ma ich na liście. Oznaczenia JPK inne niż GTU (procedury) i dawny KWIU program tylko opisuje w uwadze.

**Historia i wycofanie.** Nowa pozycja kartoteki ma wpis historii jak zapis ze słownika (`DocumentDictionaryValues`, znacznik `legacy-`) i powiązanie `KTLG` →
`Product`. „Wycofaj import” (§10.11) usuwa też towary i usługi założone przez import, chyba że ktoś je zmienił albo użył w pozycji dokumentu.

**Zakończony import.** Jak pozostałe kroki — zakończony import wstrzymuje też osobne przenoszenie kartotek; „Wznów import” na zakładce „Zakończenie” pełnego importu.

### 10.13. Faktury do paragonów — wdrożone 2026-12-24

Polecenie właściciela 2026-12-24: import ma przypisywać oznaczenie `FP` według rodzaju dokumentu, bo dotąd przenosił tylko oznaczenia zapisane w starym programie (`RVJ`, `RVP`).

- Odpowiednik rodzaju dokumentu sprzedaży ma znacznik „Faktury do paragonów” (`legacy.Mappings.IsReceiptInvoice`, `LegacyTarget.IsReceiptInvoice`). Program proponuje go dla skrótu
  `FP` i opisu „… do paragon…”, z rodzajem `FS`; zatwierdza użytkownik. Przy zakupie i dokumencie wewnętrznym znacznika nie ma.
- Dokument takiego rodzaju dostaje opis `FP`, a jego wiersz sprzedaży — oznaczenie `FP`. Kwoty zostają bez zmian; z sum rejestru, deklaracji i wydruków wyłącza je oznaczenie (ADR-069 §7.10).
- Oznaczenie `FP` zapisane w starym programie też trafia teraz do dokumentu, nie tylko do wiersza ewidencji — inaczej dokument i ewidencja różniłyby się po „Pobierz z dokumentu”.
- Zmiana znacznika działa dla dokumentów jeszcze nieprzeniesionych. Dokumenty przeniesione wcześniej zostają bez zmian (można je poprawić w Vatowcu albo wycofać import i przenieść jeszcze raz).

### 10.14. Forma zapłaty — wdrożone 2026-12-29

Import dokumentów czyta `KD.ZAPLATA` (np. „przelew”, „gotówka”), także gdy dokument nie ma terminu ani daty zapłaty. Nazwa spoza słownika „Sposoby płatności” (np. „przedpłata”,
„pobranie”) zostaje w uwagach dokumentu. Dokumenty przeniesione wcześniej zostają bez zmian. Reguła: ADR-049 §7.3.

### 10.15. Cel i miejsce w polach własnych — wdrożone 2026-12-30

Polecenie właściciela 2026-12-30: „Zapewnij import pól CEL i MIEJSCE ze starego VATowca”. Vatowiec nie ma takich pól, więc trafiają do pól własnych administratora (ADR-089 §12).

| Pole starego programu | Miejsce pola własnego |
| --- | --- |
| `KD.CEL`, `KD.MIEJSCE` | dokument |
| `RVP.MIEJSCE` | pozycja dokumentu |
| `DK.CEL` | kontrahent |

- Na zakładce „Słowniki” jest wtedy pozycja rodzaju „Pole własne”. Użytkownik wybiera pole typu „tekst” z właściwego miejsca albo „nie przenoś”. Program proponuje tylko pole o tej samej
  nazwie, gdy jest jedno.
- Brak decyzji **nie wstrzymuje** dokumentów ani kontrahentów; dokument ma uwagę. Pole wskazane później uzupełnia rekordy przeniesione wcześniej.
- Tekst przechodzi bez zmian. Wartości, która już jest w Vatowcu, import nie zastępuje — chyba że użytkownik zastępuje cały dokument treścią ze starego programu. Kart i dokumentów tylko
  powiązanych z istniejącymi import nie zmienia.
- Miejsce pozycji, której import nie przenosi (bez nazwy albo bez kwoty), jest podane w uwadze dokumentu.
- Dokument przeniesiony przed tą zmianą nie staje się „zmieniony w starym programie” przez same te pola.
- „Miejsce” środka trwałego trafia jak dotąd do zwykłego pola karty środka.

### 10.16. Numer z kraju UE bez prefiksu — wdrożone 2027-01-01

Numer kontrahenta z UE zapisany w starym programie bez prefiksu kraju trafiał do pola „NIP / nr podatkowy”. Gdy po dodaniu prefiksu pasuje do wzoru numeru VAT UE, kontrahent jest teraz
„do decyzji” z propozycją „numer VAT UE”; zatwierdza ją użytkownik (`legacy.ContractorDecisions.IsVatEu`). Kontrahentów przeniesionych wcześniej poprawia się na karcie. Reguła:
[ADR-112](ADR-112-naprawa-numeru-kontrahenta.md).
