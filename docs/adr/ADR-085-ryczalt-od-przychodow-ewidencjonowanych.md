# ADR-085 — Ryczałt od przychodów ewidencjonowanych

Status: **PRZYJĘTY** (polecenie właściciela 2026-12-19: „przygotuj projekt ADR dla ryczałtu ewidencjonowanego wdrażaj,
commituj i rób push”).  
Wymagania: RYC-001, RYC-002, RYC-003, RYC-004 (RYC-005, czyli plik PIT-28 — osobno), T-004. Etap 4 planu
[zastąpienia starego VATowca](../plan-zastapienia-starego-vatowca.md).  
Powiązane: [ADR-081](ADR-081-profil-podatkowy-okresy-i-skladki.md) (forma opodatkowania, zamknięte okresy, składki),
[ADR-082](ADR-082-podatkowa-ksiega-przychodow-i-rozchodow.md) (księga — wzorzec ewidencji),
[ADR-083](ADR-083-szablony-wydrukow.md) (wydruki), [ADR-084](ADR-084-zaliczki-na-podatek-dochodowy.md) (podatnicy, udziały, straty).

## 1. Decyzje właściciela (2026-12-19)

1. **Brak stawki na pozycji** — w ustawieniach firmy wybiera się **stawkę podstawową**. Program ją podpowiada, a użytkownik
   zatwierdza pojedynczo albo zbiorczo dla wielu faktur. Bez stawki podstawowej zapis czeka na użytkownika.
2. **Najem prywatny właściciela** — od razu: osobne przychody każdego właściciela i pilnowanie progu 100 000 zł
   (w małżeństwie może to być 200 000 zł).
3. **PIT-28** — **zestawienie roczne** na ekranie i wydruku dla każdego właściciela, do przepisania do PIT-28. Plik PIT-28
   w osobnym etapie.

Pozostałe ustalenia wynikają z ustawy albo z ADR-084; przyjęte domyślnie są oznaczone w §8.

## 2. Podstawa prawna (sprawdzona 2026-12-19)

| Zagadnienie | Źródło |
| --- | --- |
| Ustawa o zryczałtowanym podatku dochodowym („ustawa”) | t.j. Dz.U. 2025 poz. 843; zmiany: Dz.U. 2026 poz. 779, 1098, 1541, **1585** (od 1.01.2027) |
| Stawki | art. 12 ust. 1; od 2027 r. 17% dla najmu własności intelektualnej podmiotowi powiązanemu i 15% ponad 100 000 zł przy najmie podmiotowi powiązanemu |
| Wspólnicy: udział w przychodach według prawa do zysku | art. 12 ust. 5 |
| Najem prywatny: 8,5% do 100 000 zł, 12,5% od nadwyżki; przychód w dniu otrzymania | art. 6 ust. 1a, art. 12 ust. 1 pkt 4 |
| Małżonkowie: całość najmu u jednego po oświadczeniu, próg 200 000 zł | art. 12 ust. 6, 8 i 13 |
| Osobny próg dla działalności i dla najmu prywatnego | art. 12 ust. 14 |
| Strata, składki społeczne i inne odliczenia — od wszystkich przychodów, w stosunku przychodów według stawek | art. 11 ust. 1 i 3 |
| 50% zapłaconej składki zdrowotnej — tylko od przychodów z działalności | art. 11 ust. 1a |
| Niezapłacone faktury (90 dni), po odliczeniach, w podziale na stawki; także w trakcie roku | art. 11 ust. 4–17 i 13a, art. 21 ust. 3f |
| Zmniejszenie większe niż przychód przechodzi na następne okresy | art. 6 ust. 1e |
| Wpłata miesięczna albo kwartalna do 20. dnia następnego miesiąca | art. 21 ust. 1 i 1a |
| Zaliczka (przedpłata) nie jest przychodem; korekta niewynikająca z błędu — w okresie korekty | art. 14 ust. 3 pkt 1 i ust. 1m ustawy o PIT |
| Ewidencja przychodów: kolumny, terminy, dowody, kasy | rozporządzenie Dz.U. 2025 poz. 1294 (od 1.01.2026), art. 15 ustawy |
| Zaokrąglenia: podstawa każdej stawki w pełnych złotych, podatek od stawki z groszami, ryczałt razem w pełnych złotych | schemat PIT-28(25), poz. 195–206, 210–221, 231 |

W ryczałcie **nie ma** zasady „do 1 000 zł można nie wpłacać” ani zaliczek uproszczonych (obie są tylko w ustawie o PIT).

## 3. Ewidencja przychodów

### 3.1 Dane

`doc.RevenueEntries` — wiersz ewidencji: miesiąc, data wpisu (kolumna 2), data uzyskania przychodu (3), numer KSeF (4), numer
dowodu (5), identyfikator kontrahenta (6), uwagi (17), rodzaj wpisu (zwykły, korekta, ręczny) i dokument. Dokument jest
**opcjonalny** — raport dobowy albo miesięczny kasy i dowód wewnętrzny wpisuje się bez dokumentu. Kwoty według stawek
(kolumny 7–15) są w `doc.RevenueEntryAmounts` (wpis, stawka, kwota), „ogółem” (16) liczy program. Kolumny opisowe to kopia
z chwili wpisu, jak w księdze.

Lp. liczy wyłącznie `RevenueOrder`: od 1 w każdym roku, według miesiąca, daty uzyskania przychodu i kolejności wpisu.

### 3.2 Propozycja „Do ewidencji” (`RevenueEntryCalculator`)

- Dokumenty sprzedaży oraz dokumenty wewnętrzne z kategorią przychodu. Zakup nie trafia do ewidencji przychodów.
- Przychód to kwota **netto** pozycji. Pozycja tylko z kwotą brutto wstrzymuje propozycję, chyba że firma jest zwolniona z VAT.
- Stawka z kategorii księgowej pozycji (`LumpSumRate`); bez niej — stawka podstawowa firmy z uwagą, których pozycji dotyczy.
  Jedna faktura może mieć kilka stawek. Pozycje kategorii bez przychodu są pominięte z wyjaśnieniem.
  Gdy zmiana ujętego dokumentu sprawia, że kolejna pozycja wchodzi według stawki podstawowej, program pyta o zgodę
  (pytanie `ledger_rate`, przegląd `98c977d`, R25, 2026-12-24). Stawek zatwierdzonych wcześniej drugi raz nie zatwierdza się:
  zatwierdzoną pozycję rozpoznaje `DefaultRateConsent` po treści albo po jedynej takiej nazwie, nigdy po miejscu na fakturze.
- Data: data sprzedaży pozycji (P_6A), bez niej — z nagłówka, nie późniejsza niż data wystawienia. Każda data to osobny wiersz.
  Korekta — data wystawienia korekty, z przypomnieniem, że poprawka błędu należy do okresu pierwotnego.
- Propozycję wstrzymują: waluta obca, faktura zaliczkowa, faktura do paragonu (sprzedaż jest w raporcie kasy), stawka 2%
  (osobna ewidencja), brak stawki, brak daty. Użytkownik może wpis poprawić albo wpisać ręcznie.

Nic nie zapisuje się samo. Zapis — `RevenueEntryService`: blokada „Kpir” (wspólna z księgą), wersja wiersza, audyt
`RevenueEntry`, trwały wynik dodania, zamknięty okres PIT, forma „ryczałt” w miesiącu. Dokument jest albo w księdze, albo
w ewidencji. Dokument z wpisem usuwa się razem z nim, po zgodzie użytkownika (od 2026-12-26, ADR-092 §11.24). Wpis zbiorczy — do 500 dokumentów; wynik
podaje, ile zapisano ze stawką podstawową.

Zakres: miesiące od stycznia 2018 r. (od ADR-086; wcześniej od 2026 r.), w układzie wzoru z danego roku. Import historii — ADR-080.

## 4. Rozliczenie ryczałtu

### 4.1 Dane podatnika

Podatnikiem jest właściciel z kartoteki własnej firmy (ADR-084 §5.1). Udział w przychodach — z miesiąca wpisu.

| Tabela | Zawartość |
| --- | --- |
| `core.TaxYearSettings.LumpSumRate` | stawka podstawowa firmy od miesiąca (tylko przy formie „ryczałt”) |
| `core.LumpSumYears` | wybór właściciela na rok: wpłaty miesięczne albo kwartalne (puste — z ustawień), najem całego małżeństwa (próg 200 000 zł) |
| `core.PrivateRentRevenues` | najem prywatny: data otrzymania, kwota, opis, najemca powiązany |
| `core.LumpSumAdjustments` | kwoty wpisywane ręcznie: przychód spoza firmy i dane otwarcia (ze stawką), najem, składki i ryczałt sprzed wdrożenia, niezapłacone faktury, inne odliczenia |
| `tax.LumpSumPayments` | wpłaty ryczałtu za okres |
| `tax.LumpSumCalculations` | zapisane rozliczenia — niezmienne (wyzwalacz), kolejny zapis to nowa wersja |

Straty są wspólne z ADR-084 (`core.TaxLosses`). Najem prywatny rozlicza się ryczałtem także wtedy, gdy firma prowadzi KPiR.

### 4.2 Obliczenie okresu (`LumpSumCalculator`)

Wszystkie kwoty są liczone od początku roku; wpłata to różnica. Dzięki temu grudzień jest równy rozliczeniu rocznemu.

1. Przychody według stawek: udział w ewidencji + przychody spoza firmy + dane otwarcia.
2. Najem prywatny: do progu 8,5%, nadwyżka 12,5%, a od 2027 r. 15% od podmiotu powiązanego. O tym, co mieści się w progu,
   decyduje kolejność otrzymania.
3. Strata, składki społeczne i inne odliczenia — od wszystkich przychodów, proporcjonalnie do przychodów według stawek.
4. 50% zapłaconej składki zdrowotnej — proporcjonalnie, tylko od działalności.
5. Niezapłacone faktury — proporcjonalnie, tylko w działalności.
6. Podstawa każdej stawki w pełnych złotych, podatek od stawki z groszami, suma w pełnych złotych.
7. Ryczałt należny za okres = podatek − należny wcześniej (nie mniej niż zero). Do wpłaty = podatek − wpłacono wcześniej.

Proporcja jest liczona dokładnie, ostatnia stawka dostaje resztę z zaokrąglenia; procent z dwoma miejscami służy tylko do pokazania
(w PIT-28 też się go podaje). Stawka z ujemnym przychodem (korekty) ma podstawę zero, a nadwyżka sama przechodzi dalej.

### 4.3 Przykłady wzorcowe (kwoty fikcyjne)

**A. Dwie stawki i składki.** Przychody: 8,5% — 100 000 zł, 5,5% — 50 000 zł. Składki społeczne 15 000 zł, zdrowotna 6 000 zł
(odlicza się 3 000 zł). Społeczne: 10 000 i 5 000 zł; zdrowotna: 2 000 i 1 000 zł. Podstawy: 88 000 i 44 000 zł.
Podatek: 7 480,00 + 2 420,00 = **9 900 zł**.

**B. Najem prywatny ponad próg.** Najem 130 000 zł: 100 000 × 8,5% + 30 000 × 12,5% = 8 500 + 3 750 = **12 250 zł**.
Z progiem małżeńskim: 130 000 × 8,5% = **11 050 zł**. W 2027 r. od podmiotu powiązanego: 8 500 + 30 000 × 15% = **13 000 zł**.

**C. Działalność i najem.** Działalność 3% — 60 000 zł, najem 40 000 zł, składki społeczne 10 000 zł, zdrowotna 4 000 zł.
Społeczne: 6 000 i 4 000 zł; zdrowotna 2 000 zł tylko z działalności. Podstawy: 52 000 i 36 000 zł.
Podatek: 1 560 + 3 060 = **4 620 zł**.

**D. Korekta większa od przychodu.** Styczeń 10 000 zł (12%) — 1 200 zł. Luty korekta −15 000 zł: podatek 0, należny 0.
Marzec 20 000 zł: od początku roku 15 000 zł × 12% = 1 800 zł, należny za marzec **600 zł**.

**E. Dwóch wspólników po połowie.** Przychód 85 001 zł według 17%: udział 42 500,50 zł, podstawa 42 501 zł,
podatek 7 225,17 → **7 225 zł** każdy.

### 4.4 Kiedy program wstrzymuje wynik

Brak reguł roku, podatnika, formy albo sposobu wpłat; zmiana sposobu wpłat w roku; udziały nierówne 100%; składki bez wskazanego
właściciela przy kilku wspólnikach; ewidencja w miesiącach bez ryczałtu; zaliczki uproszczone (w ryczałcie ich nie ma);
niezapłacone faktury bez przychodów, według których można je podzielić.

Zmiana formy w ciągu roku: ryczałt obejmuje składki zapłacone w miesiącach ryczałtu, też te oznaczone „Odliczona gdzie indziej”,
o co prosi ADR-084. Stratę odlicza się wtedy w zaliczkach z księgi.

## 5. Ekrany

- **DOKUMENTY → Ewidencja przychodów** — wpisy miesięcy i „Dokumenty do ujęcia” ze stawkami, które program zaproponuje; wpis
  pojedynczy i zbiorczy, wpis bez dokumentu, edycja w komórkach, wydruk. W formularzu dokumentu — zakładka „Ewidencja przychodów”.
- **DOKUMENTY → Ryczałt** — wybór właściciela i roku; widoki: okresy, stawki (obliczenie okresu i zestawienie roczne), najem
  prywatny, korekty i odliczenia, wpłaty, historia.
- **Ustawienia firmy → Podatki** — stawka podstawowa przy formie opodatkowania.

Prawa jak w ADR-084: odczyt `ViewDocuments`, zapis `EditDocuments`, stawka podstawowa — parametry podatkowe firmy.

### 5.1 Wszyscy podatnicy w jednej tabeli (2026-12-31)

Polecenie właściciela („Tak, wdrażaj w ryczałcie”) po analizie z [ADR-084 §11.8](ADR-084-zaliczki-na-podatek-dochodowy.md). Zasady wyboru, zaznaczenia, wpłat w komórkach i powrotów
z widoków są te same co w zaliczkach i pochodzą ze wspólnej klasy `TaxYearViewModel`. Kalkulator liczy bez zmian, migracji nie ma. Instrukcja: [docs/ryczalt.md](../ryczalt.md).

- **Odczyt.** `GET …/lump-sum/{rok}/all` zwraca tablicę tych samych odpowiedzi co odczyt jednej osoby. Ewidencję przychodów, składki i ustawienia firmy `LumpSumService` czyta raz.
- **Tabela.** Osobny układ `LumpSumEveryone` z kolumnami „Podatnik”, „Udział”, „Wpłaty” i „Sposób liczenia”. Kwartał ma tu nazwę („1. kwartał 2027”), bo stoi obok miesięcy innych osób.
  Widok jednej osoby się nie zmienił.
- **Przychody samego okresu.** Kwoty z obliczenia są od początku roku, ale u osoby, która liczy każdy okres osobno, tylko za okres. Tej samej kolumny nie wolno więc między osobami porównywać
  ani sumować. Dlatego doszły „Przychody za okres” i „Najem prywatny za okres”, znaczące u wszystkich to samo. Liczy je `LumpSumCalculator.RevenueOf` jako różnicę sum od początku roku:
  okresy dają razem dokładnie kwotę roku, co do grosza. Do obliczenia ryczałtu te kwoty nie wchodzą.
- **Sumy.** „Razem” w arkuszu sumuje tylko te dwie kolumny. Każda osoba ma wyłącznie własne okresy rozliczenia (miesiące albo kwartały), więc nic nie liczy się drugi raz.
- **Najem całego małżeństwa** jest w całości u osoby, która go rozlicza. Nie zależy od udziału i nie przechodzi na innych właścicieli.
- **Ustawienia roku** należą do osoby, dla której je otwarto. Zaznaczenie wiersza kogoś innego ich nie przenosi; panel ma w tytule nazwisko.
- **Stawki i zestawienie do PIT-28** pokazują jedną osobę. Inna osoba wybrana w tym widoku zostaje wskazana po powrocie, w tym samym okresie.
- **Osoba bez rozliczenia** (np. firma na skali, a najem ma tylko jeden wspólnik) nie ma wierszy, więc nie da się jej zaznaczyć. Pod tabelą jest przyczyna z nazwiskiem i wskazówka, że jej dane
  wpisuje się po wybraniu jej z listy.
- Testy: `LumpSumEveryoneTests`, `LumpSumEveryoneSqlTests` (trzech wspólników, udziały zmienione w maju, wpłaty miesięczne i kwartalne, dwa sposoby liczenia, najem jednej osoby — porównanie
  z odczytem pojedynczym i sumą ewidencji), `LumpSum_EveryTaxpayerInOneTable_InRealWindow`.

### 5.2 Cała firma (2027-01-01)

Ten sam widok co w zaliczkach ([ADR-084 §11.9](ADR-084-zaliczki-na-podatek-dochodowy.md)), ze wspólnymi klasami `CompanyTaxYear` i `CompanyTaxService` (`GET …/lump-sum/{rok}/company`).
Różnice:

- Przychody są wprost z ewidencji przychodów, pod tabelą z podziałem na stawki. Kosztów i dochodu nie ma, bo ryczałt ich nie zna.
- Najem prywatny wspólników nie jest przychodem firmy. Wchodzi tylko do sumy ryczałtu i program o tym pisze.
- Pod tabelą są dwa limity: ksiąg rachunkowych i ryczałtu. Limit ryczałtu to 2 000 000 euro przychodów z działalności w poprzednim roku, w spółce razem wszystkich wspólników (art. 6 ust. 4
  ustawy o ryczałcie, Dz.U. 2025 poz. 843), przeliczone kursem z pierwszego dnia roboczego października (art. 4 ust. 2). Parametr reguł: `limit_ryczaltu_euro`. Ten limit się przekracza,
  a limit ksiąg wystarczy osiągnąć.
- Jeżeli w roku zmieniła się forma opodatkowania, do limitów wchodzą przychody z księgi i z ewidencji razem.
- „Pokaż ewidencję” otwiera zaznaczony miesiąc, kwartał albo rok.

## 6. Wydruki (ADR-083)

`revenue-records` — ewidencja przychodów według wzoru od 2026 r. (podsumowanie strony, przeniesienie, suma od początku miesiąca).
`lump-sum` — rozliczenie ryczałtu właściciela z zestawieniem rocznym do PIT-28.

## 7. Poza zakresem

Plik PIT-28 (RYC-005); przesyłanie ewidencji do urzędu jako JPK (art. 15 ust. 12); osobna ewidencja sprzedaży ze stawką 2%;
kasowy PIT; działalność w spadku; import historii (ADR-080). **Podpowiedzi niezapłaconych faktur** — tu wpis ręczny, lista jak
w ADR-084 §9 krok 5 w kolejnym kroku.

## 8. Przyjęte domyślnie — do ewentualnej zmiany przez właściciela

1. Obliczenie od początku roku, a nie osobno dla każdego miesiąca. Sprostowanie 2026-12-19: różnica nie kończy się na kilku złotych.
   Gdy składki miesiąca przekraczają jego przychód, sięga kilkuset złotych (pomiar w [ADR-086](ADR-086-konfigurowalne-reguly-podatku-dochodowego.md) §7).
2. Proporcja odliczeń bez zaokrąglania procentu. PIT-28 podaje procenty z dwoma miejscami, więc kwoty przy stawkach mogą się różnić
   o ułamek promila.
3. Próg 100 000 zł **w działalności** (art. 12 ust. 1 pkt 4, np. najem w ramach firmy) nie jest pilnowany: po samej stawce 8,5%
   program nie odróżni go od usług z pkt 5. Nadwyżkę użytkownik ujmuje kategorią ze stawką 12,5%.
4. Nie sprawdzamy limitu 2 000 000 euro ani prawa do wpłat kwartalnych (200 000 euro) — obie decyzje należą do podatnika.

## 9. Wdrożenie

Wszystkie kroki wdrożone 2026-12-19:

1. Reguły roku, propozycja wpisu, kalkulator — testy przykładów z §4.3.
2. Migracja firmy `LumpSumAdr085`, usługi i API, testy SQL. Migracja tylko dodaje tabele i kolumny.
3. Ekrany „Ewidencja przychodów (ryczałt)” i „Ryczałt” oraz zakładka „Ewidencja przychodów” w formularzu dokumentu.
4. Wydruki `revenue-records` i `lump-sum`.

Ustalenia z wdrożenia:

- Właściciel, który rozlicza ryczałtem tylko najem prywatny, musi wybrać sposób wpłat w ustawieniach roku. Program go nie zakłada.
- Faktury zaliczkowe i faktury do paragonów (FP) zostają na liście „do ujęcia” z podanym powodem; zbiorczy wpis ich nie obejmuje.
- Na wydruku ewidencji każdy miesiąc zaczyna nową stronę, bo wzór sumuje przychody od początku miesiąca.
- Po odświeżeniu tabeli zaznaczony okres zostaje zaznaczony. Wcześniej obliczenie znikało z ekranu; błąd dotyczył też
  „Zaliczek na podatek dochodowy” i „Księgi”, więc poprawiono wszystkie trzy ekrany.
- Nie ma listy podpowiedzi korekt za niezapłacone faktury (jest w zaliczkach, ADR-084). Przy ryczałcie korektę wpisuje się ręcznie.
- Obliczenie sprawdzono na przykładach z §4.3 i danych fikcyjnych. Porównania z rozliczeniem rzeczywistej firmy jeszcze nie było.

Poprawki po przeglądzie 98c977d (2026-12-24):

- Podział odliczenia między stawki nie daje części o przeciwnym znaku; ostatnia stawka dostaje tylko to, co zostało.
- Wpis zbiorczy porównuje wersję dokumentu i stawki, które użytkownik widział na liście. Przy różnicy albo braku
  tych danych dokument jest pominięty z opisem.
- Po zmianie daty pozycji jej wpis zachowuje uwagi i datę wpisu. Wpisy dopasowuje się po dacie, potem po kwotach, na końcu w kolejności dat.
- Gdy po zmianie dokumentu wpisów jest mniej, a wycofywany miał uwagi albo datę wpisu, której nie ma żaden pozostały, program
  pokazuje te dane i pyta o zgodę (pytanie `ledger_merged`).
