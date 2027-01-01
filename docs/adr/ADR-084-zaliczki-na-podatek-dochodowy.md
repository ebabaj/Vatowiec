# ADR-084: Zaliczki na podatek dochodowy — skala i podatek liniowy (etap 3)

- **Status:** PRZYJĘTY przez właściciela 2026-12-19 („Akceptuję, wdrażaj ADR-084, rób commity i pushe”). Kroki
  1–5 z §9 wdrożone 2026-12-19; stan w §11.
- **Data:** 2026-12-19. Polecenie właściciela: „Przygotuj projekt etapu 3 — zaliczki PIT”.
- **Powiązane:** [plan zastąpienia starego VATowca](../plan-zastapienia-starego-vatowca.md) — etap 3,
  [ADR-081](ADR-081-profil-podatkowy-okresy-i-skladki.md) (forma opodatkowania, zamknięte okresy, składki),
  [ADR-082](ADR-082-podatkowa-ksiega-przychodow-i-rozchodow.md) (księga, spis z natury),
  [ADR-083](ADR-083-szablony-wydrukow.md) (wydruki), ADR-080 (import), SPECYFIKACJA §6.3 (PIT-003…PIT-007), §8
  (`TaxCalculation`).

## 1. Kontekst

Księga jest wdrożona, ale program nie liczy podatku. Firma na skali albo podatku liniowym musi co miesiąc (albo co
kwartał) ustalić zaliczkę narastająco od początku roku. Stary program robi to w tabeli `PD`.

Najważniejsza cecha rozliczenia: **podatnikiem jest człowiek, nie firma**. Przy jednoosobowej działalności to jedno
i to samo. Spółka cywilna ma jedną księgę, ale każdy wspólnik liczy własną zaliczkę od swojego udziału, z własnymi
składkami i własną stratą z lat ubiegłych.

## 2. Źródła (sprawdzone 2026-12-19 w tekstach z Dziennika Ustaw, api.sejm.gov.pl)

Ustawa o PIT — t.j. **Dz.U. 2026 poz. 592** i zmiany ogłoszone po nim (poz. 779, 846, 1079, 1098, 1123, 1287, 1347,
1354, 1371, 1541, 1585, 1586); Ordynacja podatkowa — t.j. **Dz.U. 2026 poz. 622** ze zmianą poz. 846.

| Reguła | Przepis | Treść |
|---|---|---|
| Skala | art. 27 ust. 1 | do 120 000 zł: 12 % minus 3 600 zł; ponad: 10 800 zł + 32 % nadwyżki |
| Podatek liniowy | art. 30c ust. 1 | 19 % podstawy |
| Dochód do zaliczki | art. 44 ust. 2 | przychód minus koszty z księgi; gdy na koniec miesiąca sporządzono remanent — według art. 24 ust. 2 |
| Zaliczka — skala | art. 44 ust. 3 | od miesiąca, w którym dochód przekroczył 30 000 zł (3 600 / 12 %); dalej podatek od początku roku minus suma zaliczek za miesiące poprzednie |
| Zaliczka — liniowy | art. 44 ust. 3f | podatek od początku roku minus suma należnych zaliczek za poprzednie miesiące |
| Zaliczki kwartalne | art. 44 ust. 3g, 3h | mały podatnik i rozpoczynający działalność; ta sama zasada na kwartały |
| Zaliczki uproszczone | art. 44 ust. 6b–6j | co miesiąc 1/12 podatku od dochodu z wcześniejszego zeznania (§4.1) |
| Termin | art. 44 ust. 6 | do 20. dnia następnego miesiąca (po kwartale); za ostatni okres roku — do 20 stycznia |
| Próg 1 000 zł | art. 44 ust. 15 | można nie wpłacać, gdy podatek od początku roku minus zaliczki **wpłacone** nie przekracza 1 000 zł; po przekroczeniu wpłaca się całą różnicę |
| Składki społeczne | art. 26 ust. 1 pkt 2 lit. a, art. 30c ust. 2 pkt 1 | zapłacone w roku, własne i osób współpracujących, o ile nie są w kosztach |
| Składka zdrowotna — skala | — | ustawa nie przewiduje odliczenia |
| Składka zdrowotna — liniowy | art. 30c ust. 2 pkt 2, art. 23 ust. 1 pkt 58 | odliczenie od dochodu albo koszt, łącznie do rocznego limitu |
| Limit składki zdrowotnej | M.P. 2025 poz. 1274; M.P. 2026 poz. 1163 | **14 100 zł w 2026 r., 15 100 zł w 2027 r.** |
| Strata z lat ubiegłych | art. 9 ust. 3 | przez 5 kolejnych lat, najwyżej 50 % straty w roku, albo jednorazowo do 5 000 000 zł (reszta w pozostałych latach, do 50 % rocznie) |
| Wspólnicy | art. 8 ust. 1 i 2 | przychody, koszty i straty proporcjonalnie do prawa do udziału w zysku; bez dowodu przeciwnego udziały są równe |
| Wybór liniowego | art. 9a ust. 5 | dotyczy wszystkich działalności i spółek danego podatnika |
| Niezapłacone faktury (90 dni) | art. 44 ust. 17–26, art. 26i | wierzyciel **może** zmniejszyć dochód; dłużnik **musi** go zwiększyć; odwrócenie po zapłacie |
| Zaokrąglenia | Ordynacja art. 63 § 1 | podstawa i podatek do pełnych złotych, od 50 gr w górę |

**Rok 2027 — skala bez zmian.** Ustawa z 5.11.2026 (druk 3293: próg 130 000 zł, stawka 24 % do 150 000 zł) została
zawetowana; przebieg procesu w API Sejmu ma etap „Wniosek Prezydenta (weto)” i skierowanie z 1.12.2026, bez ogłoszenia
w Dzienniku Ustaw. Wcześniejsza wersja (druk 3147) też nie została ogłoszona. Stan sprawdzony ponownie przed
wdrożeniem 2026-12-19: bez zmian.

**Remanent w zaliczce za grudzień.** Przepis nie rozstrzyga wprost, czy roczny spis na 31 grudnia wchodzi do zaliczki.
Według opracowań prasowych MF (odpowiedź z 30.01.2017) i NSA (II FSK 2958/14) zostawiają wybór podatnikowi. Oryginałów
tych dokumentów nie udało się znaleźć (próby 2026-12-19), więc źródło pozostaje **niepotwierdzone**. Program nie opiera na nim
wyniku: pokazuje oba warianty, a wybiera użytkownik. Jedno z opracowań ([Bankier](https://www.bankier.pl/wiadomosc/Kiedy-nie-trzeba-placic-ostatniej-zaliczki-3259373.html))
podaje węższą regułę: kto liczył remanenty w ciągu roku, robi to także w grudniu, a kto nie liczył — nie robi.

## 3. Zasady

1. **Program liczy, użytkownik zatwierdza.** Obliczenie na ekranie zawsze wynika z bieżącej księgi; zapis rozliczenia
   to świadoma czynność. Program sam nie zapisuje ani nie zamyka miesiąca.
2. **Zapisane rozliczenie jest zamrożone** (SPECYFIKACJA §8): kwoty wejściowe, wersja reguł, wynik, kto i kiedy.
   Ponowny zapis tworzy kolejną wersję. Zmiana księgi po zapisie niczego nie nadpisuje — ekran pokazuje różnicę.
3. **Nie zgadujemy.** Brak formy opodatkowania, reguł danego roku, właściciela składki albo udziałów wstrzymuje
   zapis z wyjaśnieniem, co uzupełnić.
4. **Reguły w kodzie** (`IncomeTaxRules`): skala, stawka liniowa i limit składki zdrowotnej na każdy rok, ze źródłem —
   rozstrzygnięcie otwartej kwestii z ADR-081 §2.4. Kwoty zmieniają się najwyżej raz w roku, a nowa skala może wymagać
   nowej logiki (jak trzeci próg z zawetowanej ustawy). Brak reguł roku = brak obliczenia, nigdy kwoty z poprzedniego roku.
   **Zmienione 2026-12-19:** reguły są w zestawach, które administrator instalacji może zmienić ([ADR-086](ADR-086-konfigurowalne-reguly-podatku-dochodowego.md)).
5. Zakres lat: ~~od 2026 r.~~ od 2018 r. (ADR-086). Rozliczenia starego programu przyjdą z importu jako zapis archiwalny (ADR-080 §4.6).

## 4. Obliczenie

Liczy wyłącznie `IncomeTaxCalculator` (Core.Application, bez EF) — dla podatnika i roku, narastająco, miesiąc po
miesiącu albo kwartał po kwartale:

| Krok | Kwota od początku roku | Uwagi |
|---|---|---|
| 1 | Przychody i koszty z księgi × udział | udział z miesiąca wpisu; suma zaokrąglana raz, do grosza |
| 2 | + działalność poza tą firmą i dane otwarcia | wpisuje użytkownik (§5.3) |
| 3 | ± różnica remanentów | tylko okres zakończony spisem (niżej) |
| 4 | = dochód albo strata | |
| 5 | − strata z lat ubiegłych | kwota wybrana na ten rok, najwyżej do wysokości dochodu |
| 6 | − składki społeczne zapłacone do końca okresu | według daty zapłaty, najwyżej do wysokości dochodu |
| 7 | − składka zdrowotna (tylko liniowy) | według daty zapłaty, do rocznego limitu pomniejszonego o składki ujęte w kosztach |
| 8 | − inne odliczenia | wpisuje użytkownik z opisem |
| 9 | + niezapłacone zobowiązania, − nieotrzymane należności | art. 44 ust. 17; nadwyżka zmniejszenia przechodzi na kolejne okresy roku |
| 10 | = podstawa | nie mniej niż 0, pełne złote |
| 11 | podatek | skala albo 19 %, nie mniej niż 0, pełne złote |
| 12 | **zaliczka należna** = podatek − suma należnych za poprzednie okresy | nie mniej niż 0; spadek dochodu nie tworzy zwrotu w ciągu roku |
| 13 | **do wpłaty** = podatek − suma wpłaconych | do 1 000 zł: „można nie wpłacać” |

Przy stracie (krok 4 ujemny) kroki 5–8 nic nie odejmują, a zwiększenie z kroku 9 najpierw zmniejsza stratę
(odpowiednio do art. 26i ust. 2 i 4).

**Zaliczki poprzednich okresów** liczymy od nowa z bieżącej księgi. Późniejsza zmiana w styczniu zmienia więc zaliczkę
stycznia, a nie lutego; ekran pokazuje „zapisano / teraz wynosi”. Odsetek od zaległości program nie liczy.

**Remanent.** Spis na koniec miesiąca (`Monthly`, `TaxOffice`) włącza art. 24 ust. 2 dla okresu, który się nim kończy:
dochód + (spis końcowy − spis na początek roku). Następny okres bez spisu wraca do różnicy z księgi. Spis na 31 grudnia
domyślnie nie wchodzi do zaliczki za ostatni okres roku; program pokazuje obie kwoty i użytkownik może wybrać wariant ze
spisem (decyzja właściciela 2026-12-19). Wybór jest zapisany w rozliczeniu. Brak spisu na początek roku przy spisie końcowym wstrzymuje zapis.

**Zmiana formy w trakcie roku.** Po utracie prawa do ryczałtu okres na skali zaczyna się od miesiąca zmiany. Składek
odliczonych wcześniej od ryczałtu nie wolno odliczyć drugi raz, a program nie wie, które to były — w takim roku
składki zapłacone przed zmianą wskazuje użytkownik. Przejście między skalą a liniowym w środku roku program traktuje
jako błąd ustawienia i wstrzymuje obliczenie.

**Wpisy księgi w miesiącach innej formy** (np. ryczałtu) wstrzymują zapis i są wymienione z nazwy miesiąca, tak samo jak wpisy
w miesiącach bez ustalonej formy (2026-12-24).

**Niepełny spis z natury** (decyzja właściciela 2026-12-24): pozycja bez ceny albo ilości liczy się jako 0 zł, a program tylko ostrzega.

**PIT kasowy** (art. 14c) nie wymaga osobnego obliczenia: o miesiącu przychodu decyduje miesiąc wpisu w księdze,
który ustala użytkownik. Osobnego ustawienia teraz nie dodajemy.

### 4.1. Zaliczki uproszczone

Decyzja właściciela z 2026-12-19: w pierwszej wersji, bo korzystają z nich jego firmy. Kwota nie zależy od bieżącej
księgi, więc kroki 1–13 jej nie dotyczą.

- **Podstawa:** dochód z działalności wykazany w zeznaniu złożonym **w roku poprzednim** (dla 2027 r. — zeznanie za 2025 r.
  złożone w 2026 r.). Gdy nie było tam dochodu albo nie przekroczył on 30 000 zł — zeznanie złożone rok wcześniej (za 2024 r.).
  Gdy i tam nie przekroczył — zaliczki uproszczone są niedostępne (ust. 6b).
- **Skala:** 1/12 podatku według skali **roku, za który płaci się zaliczki**. **Liniowy:** 1/12 z 19 % dochodu; można ją obniżyć
  o 19 % składki zdrowotnej zapłaconej w danym miesiącu, w ramach rocznego limitu (ust. 6h, 6j).
- Tylko miesięcznie i przez cały rok (ust. 6c). Niedostępne dla osób, które po raz pierwszy podjęły działalność w tym albo
  poprzednim roku (ust. 6e) — program tego nie wie, więc tylko przypomina.
- **Korekta zeznania** (ust. 6f): złożona do końca poprzedniego roku zmienia zaliczki od stycznia, złożona w trakcie roku — od
  miesiąca po jej złożeniu, późniejsza nic nie zmienia.
- Progu 1 000 zł (ust. 15) ani korekt za niezapłacone faktury (ust. 17) nie stosuje się: oba przepisy wymieniają tylko
  zaliczki z ust. 3 i 3f–3h.
- Ekran obok zaliczki uproszczonej pokazuje informacyjnie podatek wynikający z księgi, żeby było widać, ile zabraknie albo
  zostanie w zeznaniu rocznym.

Dochód z zeznania wpisuje użytkownik; program nie ma zeznań rocznych.

## 5. Dane — migracja bazy firmy (tylko nowe tabele i kolumny)

### 5.1. Podatnik = kontakt „Właściciel” (wdrożone 2026-12-19)

Decyzja właściciela z 2026-12-19: „Od razu spółka cywilna ze wspólnikami i udziałami. Rozszerz kartotekę kontakty, a dla
kontaktu Właściciel wyświetl dodatkowe pola, kod urzędu, udział itp.” Osobnej tabeli podatników nie ma: podatnikami są
kontakty własnej firmy (kontrahent 0) ze stanowiskiem „Właściciel” (ADR-067).

- `core.ContractorContacts.TaxOfficeCode char(4) NULL` — urząd skarbowy właściciela (PIT), wybierany po nazwie ze słownika
  MF. Wspólnicy mogą mieć różne urzędy, dlatego nie wystarcza urząd z parametrów firmy.
- `core.ContactOwnerTerms` — udział i opodatkowanie **od miesiąca**; klucz `ContactId` + `FromPeriod` (RRRRMM):

| Kolumna | Znaczenie |
|---|---|
| `ShareNumerator`, `ShareDenominator` | udział w zysku jako ułamek, żeby 1/3 była dokładna; 0 — od tego miesiąca nie jest wspólnikiem |
| `IncomeTaxForm` | skala albo podatek liniowy; puste — jak firma (ADR-081) |
| `AdvancePayments` | miesięcznie albo kwartalnie; puste — jak firma |

Data „od miesiąca” jest konieczna: zaliczka liczy się narastająco od stycznia, więc zmiana udziału w lipcu nie może
zmienić pierwszego półrocza, a wybór formy dotyczy roku.

Udział wpisuje się jako ułamek (`1/3`) albo procent (`50%`). Samo `50` program odrzuca, bo nie wiadomo, co znaczy. Wpisy
zapisują się razem z kontaktem: ta sama wersja, ten sam audyt, prawo `EditContractors`. Jeden właściciel bez wpisu ma całość.
Przy kilku właścicielach brak udziału albo suma inna niż 100 % daje uwagę pod tabelą kontaktów własnej firmy; zapisu
kontaktu to nie wstrzymuje (wspólników wpisuje się po kolei), wstrzyma dopiero rozliczenie. Równych części program nie
zakłada sam, choć art. 8 ust. 1 przewiduje je przy braku dowodu.

### 5.2. `core.TaxLosses` i `core.TaxLossDeductions` — straty z lat ubiegłych

Strata: `ContactId`, `Year`, `Amount`, `DeductedBefore` (odliczono przed przejściem do Vatowca), `OneTimeUsed`.
Odliczenie: `LossId`, `Year`, `Amount`, `Kind` (`Half` — do 50 %, `OneTime` — jednorazowe). Kwotę na rok wybiera
użytkownik; program pokazuje najwyższą dozwoloną i wstrzymuje zapis kwoty ponad limit z art. 9 ust. 3 albo po pięciu latach.

### 5.3. `core.TaxAdjustments` — kwoty wpisywane ręcznie

`ContactId`, `Period`, `Kind`, `Amount`, `DocumentId` (opcjonalnie), `Description`, `Notes`. Kwota dotyczy okresu i wchodzi
do sumy narastającej. Rodzaje:

- przychody i koszty z działalności poza tą firmą (druga działalność, udział w innej spółce);
- dane otwarcia przy przejściu w trakcie roku: przychody, koszty, składki społeczne, składka zdrowotna, zaliczki należne
  (zaliczki wpłacone wpisuje się jako wpłaty);
- zwiększenie o niezapłacone zobowiązanie i jego cofnięcie po zapłacie; zmniejszenie o nieotrzymaną należność
  i jego cofnięcie;
- inne odliczenie od dochodu (opis wymagany).

### 5.3a. `core.TaxSimplifiedBases` — podstawa zaliczek uproszczonych

`ContactId`, `FromPeriod` (RRRRMM — styczeń albo miesiąc po korekcie), `ReturnYear` (rok, za który złożono zeznanie), `Income`,
`Notes`. Sposób „uproszczone” (`Simplified`) dochodzi do listy zaliczek firmy (ADR-081) i właściciela (§5.1).

### 5.4. `tax.IncomeTaxCalculations` — zapisane rozliczenia

`ContactId`, `Period` (ostatni miesiąc okresu), `Version`, `Mode` (miesięcznie/kwartalnie), `RulesVersion`, kwoty kroków 1–13
jako kolumny, `InputJson` (komplet danych wejściowych do odtworzenia obliczenia), aktor i czas. Wiersz niezmienny (wyzwalacz,
jak `ksef.Invoices`); obowiązuje najwyższa wersja.

### 5.5. `tax.IncomeTaxPayments` — wpłaty zaliczek

`ContactId`, `Period`, `PaidOn`, `Amount`, `Notes`. Wpisuje użytkownik; rozrachunków nie budujemy.

### 5.6. `core.SocialContributions` — dwie nowe kolumny

`ContactId` (puste dozwolone) i `Treatment` (`Deduct` — do odliczenia, domyślne; `InCosts` — ujęta w kosztach księgi: nie
odejmuje się drugi raz, a zdrowotna zużywa limit; `Elsewhere` — odliczona gdzie indziej, np. od ryczałtu przed zmianą formy). Istniejące wpisy dostają `Deduct`. Przy jednym podatniku składka bez
wskazania należy do niego; przy kilku wstrzymuje zapis. `PersonName` zostaje (np. osoba współpracująca).

## 6. Zapis, prawa, zamknięte okresy

- Serwis `IncomeTaxService` (Core.Infrastructure), blokada „Kpir” — ta sama co księga, więc rozliczenie nie powstaje
  w trakcie zmiany księgi. Idempotencja w `core.IdempotentOperations`, audyt w `audit.DocumentChanges`.
- Odczyt `ViewDocuments`; zapis rozliczenia, korekt i wpłat `EditDocuments`; straty
  `ManageCompanyTaxSettings` albo administrator instalacji; udziały i urząd — jak cały kontakt, `EditContractors`.
  Bez nowego prawa.
- Zamknięty okres PIT wstrzymuje zapis rozliczenia i korekt tego miesiąca (409 `period_closed`, `ClosedPeriodGuard`).
  **Wpłaty zaliczki nie wstrzymuje**: płaci się do 20. dnia następnego miesiąca, zwykle po zamknięciu.
- Przy zapisie serwer liczy od nowa; gdy wynik różni się od pokazanego, 409 i świeże obliczenie (jak `PlanToken` w ADR-069).

## 7. Ekran i wydruk

**DOKUMENTY → „Zaliczki na podatek dochodowy”**, według standardu ADR-079:

- nad tabelą: rok i podatnik (wybór widoczny tylko przy kilku; pierwsze pozycje „Wszyscy podatnicy” — §11.8 i „Cała firma” — §11.9);
- tabela roku — zawsze 12 miesięcy, a przy zaliczkach kwartalnych także podsumowania kwartałów (§11.7): przychody, koszty, dochód, strata z lat ubiegłych, składki społeczne,
  składka zdrowotna, podstawa, podatek, zaliczka należna, wpłacono, data wpłaty, do wpłaty, termin, stan („nie zapisano”,
  „zapisano”, „zmieniło się po zapisie”). Komórki edytowalne: wpłacono, data wpłaty, uwagi; reszta jest wyliczana;
- pod tabelą obliczenie zaznaczonego okresu krok po kroku oraz uwagi — wstrzymujące pomarańczowe, informacje zielone;
- operacje: „Zapisz rozliczenie”, „Historia wersji”, „Korekty i odliczenia”, „Straty z lat ubiegłych”, „Pokaż księgę”,
  „Drukuj (HTML)”, „Kolumny”, „Zamknij”.

Podatnicy i udziały — karta własnej firmy → Kontakty (§5.1). Termin przypadający w sobotę, niedzielę albo święto
przesuwa się na najbliższy dzień roboczy (Ordynacja art. 12 § 5; święta — od ADR-100).

Wydruk: rodzaj `income-tax` w `PrintKinds` — rozliczenie roku z obliczeniem okresów, szablon edytowany jak inne (ADR-083).

## 8. Przykłady wzorcowe (do testów)

**A. Skala 2026, miesięcznie** (kwoty narastająco):

| Miesiąc | Dochód | Składki społeczne | Podstawa | Podatek | Zaliczka należna |
|---|---|---|---|---|---|
| 01 | 20 000 | 1 500 | 18 500 | 0 | 0 |
| 02 | 45 000 | 3 000 | 42 000 | 1 440 | 1 440 |
| 03 | 130 000 | 4 500 | 125 500 | 12 560 | 11 120 |
| 04 | 120 000 | 6 000 | 114 000 | 10 080 | 0 (podatek spadł) |
| 05 | 150 000 | 7 500 | 142 500 | 18 000 | 5 440 |

**B. Próg 1 000 zł:** podatek od początku roku 900 zł, nic nie wpłacono — można nie wpłacać; za następny miesiąc
podatek 1 500 zł — do wpłaty całe 1 500 zł, choć zaliczka należna za ten miesiąc to 600 zł.

**C. Liniowy, grudzień 2027:** dochód 400 000 zł, składki społeczne 24 000 zł, zdrowotna zapłacona 19 600 zł —
odlicza się 15 100 zł; podstawa 360 900 zł, podatek 68 571 zł.

**D. Strata 40 000 zł z 2025 r. na skali:** odliczenie 20 000 zł (50 %), dochód do czerwca 100 000 zł, składki 9 000 zł —
podstawa 71 000 zł, podatek 4 920 zł.

**E. Remanent w grudniu:** dochód z księgi 100 000 zł, składki 18 000 zł, spis początkowy 45 000 zł, końcowy 30 000 zł —
bez remanentu podatek 6 240 zł, z remanentem 4 440 zł.

**F. Niezapłacone faktury:** dochód 80 000 zł, składki 12 000 zł, nieotrzymana należność 10 000 zł, niezapłacone
zobowiązanie 4 000 zł — podstawa 62 000 zł, podatek 3 840 zł.

**G. Trzech wspólników po 1/3:** dochód spółki 100 000,00 zł — po 33 333,33 zł; różnica 1 grosza zostaje i jest widoczna.

**H. Zaliczki uproszczone 2027, dochód 150 000 zł z zeznania za 2025 r.:** skala — podatek 20 400 zł, zaliczka 1 700 zł
miesięcznie; liniowy — podatek 28 500 zł, zaliczka 2 375 zł, a po zapłacie 1 000 zł składki zdrowotnej w miesiącu 2 185 zł.
Po korekcie zeznania do 90 000 zł złożonej w maju: skala — od czerwca 600 zł.

Kryteria akceptacji: przykłady A–H; zapis po zmianie księgi tworzy nową wersję, a poprzednia się nie zmienia; rok bez
reguł nie daje wyniku; zamknięty okres odrzuca rozliczenie, a przyjmuje wpłatę; dwie równoczesne próby zapisu dają jedną
wersję; porównanie jednego roku firmy właściciela ze starym programem — lokalnie, bez danych w repozytorium.

## 9. Kroki wdrożenia i zakres

1. Reguły 2026–2027, `IncomeTaxCalculator`, przykłady A–H w testach — bez bazy.
2. Migracja, `IncomeTaxService`, API; straty w Ustawieniach firmy; kolumny składek.
3. Ekran, wpłaty, korekty, historia wersji.
4. Wydruk na szablonie.
5. Lista podpowiedzi „Niezapłacone faktury (90 dni)” z terminów płatności dokumentów, wzorem listy złych długów VAT.

Po kroku 3 można prowadzić zaliczki od stycznia 2027 r.; pierwszy termin wpłaty to 20 lutego 2027 r. (sobota, więc 22 lutego).

**Poza zakresem:** zeznania PIT-36/PIT-36L i rozliczenie z małżonkiem (ADR-009), danina solidarnościowa (rozliczana
rocznie, art. 30h), ulgi rozliczane w zeznaniu (B+R, IP Box, IKZE przy liniowym), obliczanie składki zdrowotnej, odsetki
od zaległości, przelewy i mikrorachunek, zwolnienie z art. 44 ust. 7a, przedsiębiorstwo w spadku, dochody zagraniczne.

**Ryczałt ewidencjonowany** jest potrzebny firmom właściciela (2026-12-19). Ma własną ewidencję przychodów i własne zasady, więc
dostanie osobny ADR (etap 4) zaraz po tym, przed importem danych. Ma użyć tych samych danych wspólników, składek i wpłat.

## 10. Pytania do właściciela (pojedynczo)

1. ~~Wspólnicy od razu czy później?~~ — **od razu spółka cywilna ze wspólnikami i udziałami**, dane w kontakcie
   „Właściciel” (decyzja właściciela 2026-12-19, §5.1).
2. ~~Zaliczki uproszczone~~ — **tak, w pierwszej wersji** (decyzja właściciela 2026-12-19, §4.1).
3. ~~Remanent w zaliczce za grudzień~~ — **domyślnie bez remanentu**; program pokazuje obie kwoty, a użytkownik może przy
   rozliczeniu grudnia wybrać wariant z remanentem (decyzja właściciela 2026-12-19).
4. ~~Opcja „bez kwoty wolnej” ze starego programu~~ — **rezygnujemy** (decyzja właściciela 2026-12-19). Na skali zawsze
   odejmuje się kwotę zmniejszającą 3 600 zł; wyższą wpłatę użytkownik może wpisać sam.
5. ~~Niezapłacone faktury~~ — **najpierw kwoty wpisywane ręcznie (krok 3), potem lista podpowiedzi (krok 5)**, bo program nie
   wie, co zapłacono (decyzja właściciela 2026-12-19, razem z akceptacją całego ADR).

## 11. Stan wdrożenia

### 11.1. Dane wspólników (2026-12-19)

- Migracja firmy `ContactOwnerTaxAdr084`: nowa kolumna i nowa tabela; istniejących danych nie zmienia.
- `OwnerTaxRules` (SharedContracts) — jedyne miejsce zapisu udziału, wyboru wpisu dla miesiąca i sumy udziałów; kalkulator
  zaliczek ma z niego korzystać.
- Karta kontrahenta → Kontakty: przy stanowisku „Właściciel” formularz pokazuje urząd i wiersze „od miesiąca, udział, forma,
  zaliczki”. Po zmianie stanowiska pola zostają widoczne, dopóki są w nich dane — program ich nie kasuje.
- Tabela kontaktów ma dwie nowe kolumny (domyślnie ukryte): „Udział właściciela” (na dziś) i „Urząd skarbowy (PIT)”.
  Nie edytuje się ich w komórce: urząd to lista wyboru, a udział ma datę.
- Pola widać przy stanowisku „Właściciel” u każdego kontrahenta; do rozliczeń posłużą tylko kontakty własnej firmy.

### 11.2. Krok 1 — reguły i kalkulator (2026-12-19)

- (Od ADR-086 zastąpione zestawami `TaxRuleDefaults`.) `IncomeTaxRules.TaxYears` (2026, 2027) ze źródłem i oznaczeniem wersji; inny rok nie daje wyniku.
- `IncomeTaxCalculator` (Core.Application) liczy z samych danych wejściowych (`IncomeTaxInput`), bez bazy i bieżącej daty.
  Uwaga wstrzymująca okres wstrzymuje też późniejsze, bo każda zaliczka zależy od sumy wcześniejszych.
- „Do wpłaty” to podatek minus wpłaty za **wcześniejsze** okresy; wpłaty za ten okres pokazuje osobno i z nich liczy, ile brakuje.
  Przy zaliczkach uproszczonych „do wpłaty” obejmuje także niezapłacone zaliczki za wcześniejsze miesiące.
- Różnica remanentów przy udziale zmienionym w trakcie roku wstrzymuje okres: program nie wie, jak ją podzielić.
- Limity odliczenia straty — `TaxLossRules`. Przykłady A–H są w `IncomeTaxCalculatorTests`.

### 11.3. Krok 2 — baza, serwis i API (2026-12-19)

- Migracja firmy `IncomeTaxAdr084`: tabele strat, korekt, podstaw uproszczonych, wpłat i zapisanych rozliczeń oraz kolumny
  `ContactId` i `Treatment` składek. Istniejące składki dostają „Odlicz w zaliczkach” i pozostają bez właściciela. Wiersze
  `tax.IncomeTaxCalculations` chroni wyzwalacz (51084) — zmiany i usunięcia odrzuca także poza programem.
- `IncomeTaxSetup` (Core.Application) składa dane podatnika z ustawień, księgi, składek i spisów. Wstrzymuje cały rok, gdy
  brakuje formy albo sposobu zaliczek, albo gdy zmieniają się w trakcie roku (skala ↔ liniowy, miesięczne ↔ kwartalne).
  Wstrzymuje od danego miesiąca, gdy udziały nie dają razem 100%, składka przy kilku wspólnikach nie ma właściciela albo
  księga ma wpisy w miesiącach bez ustalonej formy.
- Po ryczałcie w tym samym roku program przypomina o składkach zapłaconych wcześniej: odliczone od ryczałtu oznacza się jako
  „Odliczona gdzie indziej”.
- Do zaliczki wchodzi spis na ostatni dzień miesiąca (miesięczny albo roczny). Spis przy likwidacji, zmianie wspólnika lub
  udziału daje tylko uwagę. Bez spisu na początek roku początkowym jest spis na dzień rozpoczęcia działalności albo utraty ryczałtu.
- Ostatnim okresem jest bieżący miesiąc albo późniejszy, jeżeli ma już wpisy księgi, korekty lub podstawę uproszczoną.
- `IncomeTaxService` zapisuje pod blokadą „Kpir”. Zapis rozliczenia wymaga skrótu pokazanego wyniku: gdy dane się zmieniły,
  zwraca 409 `income_tax_stale`. Wynik identyczny z ostatnią wersją nie tworzy kolejnej, więc dwa równoczesne zapisy dają jedną.
- „Zmieniło się po zapisie” nie uwzględnia wpłat. Zamknięty okres PIT odrzuca rozliczenie, korekty i podstawę uproszczoną,
  a przyjmuje wpłaty i straty.
- **Odstępstwo od §9 pkt 2:** straty edytuje się na ekranie zaliczek (operacja „Straty z lat ubiegłych”), a nie w Ustawieniach
  firmy. Prawo zostaje to samo: „Parametry podatkowe firmy” albo administrator instalacji.

### 11.4. Krok 3 — ekran (2026-12-19)

- DOKUMENTY → „Zaliczki na podatek dochodowy” (`IncomeTaxViewModel`, `MainViewModel.IncomeTax.cs`, `IncomeTaxView`). Jedna tabela
  zmienia układ zależnie od widoku: okresy, korekty, wpłaty, podstawa uproszczona, straty, wersje. Każdy układ ma własną konfigurację
  kolumn. Widoki otwiera się operacjami po prawej, a „Wróć do rozliczenia” wraca do wskazanego okresu.
- Domyślny rok to rok poprzedniego miesiąca: w styczniu rozlicza się jeszcze grudzień.
- Wpłatę wpisuje się wprost w tabeli okresów (polecenie właściciela 2026-12-26, dotyczy też ryczałtu): kwotę i datę w dowolnej
  kolejności, a zapis następuje, gdy znane są obie. Program daty ani kwoty nie zgaduje — brakujące pole ma znacznik, a wyjście
  z ekranu z niepełną wpłatą wymaga potwierdzenia. Kilka wpłat za jeden okres poprawia się w widoku „Wpłaty”. „Dodaj wpłatę”
  zostaje jako dodatek.
- Spis na 31 grudnia: pod tabelą widać obie kwoty, a wariant zmienia operacja „Licz ze spisem / bez spisu na 31 grudnia”.
- Odliczenie straty w wybranym roku wpisuje się w komórce. Domyślny sposób to „Do 50% straty”, limit pokazuje kolumna obok.
- „Pokaż księgę” otwiera księgę od stycznia do wskazanego okresu, a „Zamknij” wraca do zaliczek.
- Składki ZUS mają właściciela i sposób ujęcia — także na ekranie składek, z edycją w komórkach.
- Testy: `IncomeTaxDesktopTests` i `IncomeTax_PeriodsStepsAndPayments_InRealWindow` (`VATOWIEC_REAL_UI=1`).

### 11.5. Krok 4 — wydruk (2026-12-19)

- Rodzaj wydruku `income-tax` (ADR-083): rok wybranego właściciela, operacja „Drukuj (HTML)” na ekranie zaliczek, plik
  `Dokumenty\[Firma]\Raporty\Podatek dochodowy\Zaliczki_PIT_RRRR_<właściciel>.html`.
- Okres zapisany drukuje się z kwotami zapisanej wersji, niezapisany z bieżącego obliczenia i z takim dopiskiem. Wpłaty są zawsze
  bieżące. Gdy dane zmieniły się po zapisie, wydruk to zaznacza.
- `GET …/income-tax/{rok}/print`; wstrzymanego roku (brak formy, udziałów) nie drukuje, tylko podaje przyczynę (409).

### 11.6. Krok 5 — niezapłacone faktury (2026-12-19)

Źródło: art. 44 ust. 17–25 i art. 26i ustawy o PIT, przeczytane w tekście jednolitym Dz.U. 2026 poz. 592. Późniejszych
nowelizacji nie sprawdzano pod kątem tych dwóch przepisów.

- Operacja „Niezapłacone faktury” na ekranie zaliczek: dokumenty ujęte w księdze, których 90. dzień po terminie płatności przypada
  w wybranym roku. Dni liczy się od dnia po terminie (art. 26i ust. 11). Reguły są w `IncomeTaxUnpaidRules` (bez bazy).
- Okres korekty to miesiąc 90. dnia, ale nie wcześniejszy niż wpis w księdze. Kwota to przychód albo koszt z księgi w udziale podatnika.
- Program nie wie, co zapłacono: niezapłacone zaznacza użytkownik, a „Dodaj korekty (zaznaczone)” zapisuje osobną korektę
  dla każdej faktury. Faktura z korektą znika z listy.
- Kwoty nie podpowiada przy kilku terminach płatności ani przy zapłacie części zapisanej na dokumencie. Wpisuje ją wtedy użytkownik.
- Z powodem w kolumnie „Stan” pomijane są: podmioty powiązane (ust. 18), faktury po 2 latach od końca roku wystawienia
  (ust. 10 pkt 2), kontrahenci zagraniczni i bez NIP (ust. 10 pkt 3), faktury oznaczone jako zapłacone i te, dla których 90 dni jeszcze
  nie minęło. Jeżeli przepis mimo to ma zastosowanie, korektę dodaje się ręcznie w „Korekty i odliczenia”.
- Podmiot powiązany to oznaczenie TP z kartoteki; definicja z art. 23m ust. 1 pkt 4 nie jest sprawdzana osobno.
- Czego program nie sprawdza i o czym decyduje użytkownik: restrukturyzacja, upadłość albo likwidacja dłużnika (ust. 10 pkt 1),
  termin płatności niezgodny z ustawą o nadmiernych opóźnieniach (ust. 15), PIT kasowy (art. 44 ust. 25).
- „Zapłacono…” w widoku korekt przygotowuje korektę odwrotną (art. 44 ust. 21 i 22). Miesiąc zapłaty wpisuje użytkownik.
- Przy zaliczkach uproszczonych lista jest niedostępna, bo przepis ich nie obejmuje (§4.1).
- Kwota wpisana na liście i zaznaczenie dotyczą podatnika i roku, dla których je zrobiono; u drugiego wspólnika lista zaczyna się
  od wyliczonych kwot (przegląd kodu 2026-12-24, E4).

### 11.7. Wszystkie miesiące roku (2026-12-29)

Polecenie właściciela: użytkownik widzi 12 miesięcy niezależnie od tego, czy zaliczki wpłaca co miesiąc, czy co kwartał, bez zmiany
ustawień podatkowych firmy.

- Miesiące liczy wyłącznie `IncomeTaxMonths` (Core.Application) z tych samych danych co zaliczki; serwer podaje je w `IncomeTaxYearResponse.Months`.
  Kwoty od początku roku powstają tak jak w `IncomeTaxCalculator` (jedno zaokrąglenie sumy udziałów), a kwota miesiąca jest ich
  przyrostem. Dlatego miesiące zsumowane dają co do grosza kwotę kwartału. Obliczenia zaliczek się nie zmieniły.
- Tabela pokazuje przychody, koszty, dochód albo stratę „za okres” i „narastająco” oraz udział podatnika. Dotychczasowe kolumny kwot są
  kolumnami narastającymi i zachowują swoje kody, więc zapisane układy tabeli działają dalej.
- Przy zaliczkach kwartalnych po trzecim miesiącu stoi wyróżnione podsumowanie kwartału. Podatek, zaliczka, wpłata, termin i zapis rozliczenia
  są tylko w nim. Komórka wpłaty w miesiącu mówi, w którym wierszu ją wpisać.
- Miesiąc bez kwot zaliczki ma powód w kolumnie „Stan”: bez obrotów (kwoty 0,00), jeszcze nie rozliczany, inna forma opodatkowania,
  nieustalona forma, bez udziału w firmie. Miesiąc jeszcze nie rozliczany, z inną formą albo bez ustalonej formy ma puste kwoty,
  a nie zera.
- Udział zmieniony w trakcie roku działa od swojego miesiąca; kwartał pokazuje wtedy oba udziały.
- Różnica spisów z natury należy do okresu zakończonego spisem, więc wchodzi tylko do kwot narastająco.
- Pod tabelą są kwoty zaznaczonego miesiąca, a operacja „Obliczenie kwartału” przechodzi do obliczenia zaliczki. „Pokaż księgę” z miesiąca
  kwartału otwiera księgę tego miesiąca.
- Pasek stanu liczy miesiące i kwartały osobno. W arkuszu XLSX wiersz „Razem (miesiące)” sumuje tylko kwoty „za okres” i tylko miesiące;
  gdy autofiltr zostawi same kwartały, sumowane są one. Kwot narastających się nie sumuje.
- Przy okazji poprawiono wspólną kolumnę operacji: gdy na otwartym ekranie przybywało przycisków, zostawała przy starej wysokości i ucinała
  „Zamknij”.
- Testy: `IncomeTaxMonthsTests`, `IncomeTaxMonthsSqlTests` (porównanie z sumami księgi oraz z zaliczkami miesięcznymi i kwartalnymi dwojga
  wspólników), `IncomeTaxDesktopTests` i `IncomeTax_PeriodsStepsAndPayments_InRealWindow`.

### 11.8. Wszyscy podatnicy w jednej tabeli (2026-12-31)

Polecenie właściciela: zbiorczy widok rozliczeń wszystkich wspólników na istniejącym ekranie, bez przebudowy kalkulatora i modelu danych. Migracji nie ma.
Instrukcja: [docs/zaliczki-na-podatek-dochodowy.md](../zaliczki-na-podatek-dochodowy.md).

- **Wybór.** Pozycja „Wszyscy podatnicy” jest pierwsza na liście podatników i tylko wtedy, gdy właścicieli jest co najmniej dwóch. Ekran nadal otwiera się z jednym podatnikiem;
  wybór pamięta do końca pracy z firmą. Termin z kalendarza otwiera zawsze rozliczenie tej osoby, której dotyczy.
- **Odczyt.** `GET …/income-tax/{rok}/all` zwraca tablicę tych samych odpowiedzi co odczyt jednego podatnika. Dane firmy (księga, składki, spisy, ustawienia) `IncomeTaxService` czyta raz,
  więc wszyscy są liczeni z tej samej księgi. Liczą nadal wyłącznie `IncomeTaxCalculator` i `IncomeTaxMonths`. Wariant spisu na 31 grudnia podaje się dla każdej osoby osobno
  (`withInventory`, `withoutInventory`).
- **Tabela.** Osobny układ `IncomeTaxEveryone` z kolumnami „Podatnik”, „Udział”, „Forma opodatkowania” i „Zaliczki”. Kolumny składek, odliczeń, podstawy i podatku mają w nazwie
  „narastająco”, bo stoją obok kwot za okres.
- **Zaznaczony wiersz wskazuje podatnika i okres.** `TaxYearViewModel.ContactId` podąża za zaznaczeniem, dlatego wszystkie operacje działają bez zmian. Zaznaczony może być tylko wiersz
  widoczny: gdy filtr ukryje tę osobę, zaznaczenie przechodzi na widoczny wiersz, a przy pustej liście operacje są nieaktywne.
- **Wpłata w komórce** należy do podatnika ze swojego wiersza, a nie z zaznaczenia, bo Enter i Tab przesuwają zaznaczenie w trakcie zapisu.
- **Widoki szczegółowe** pokazują jednego podatnika. Inna osoba wybrana w takim widoku zostaje wskazana po „Wróć do rozliczenia”.
- **Sumy.** Pasek stanu liczy miesiące i kwartały osobno. „Razem” w arkuszu sumuje tylko kwoty „za okres”: dla każdego podatnika miesiące, a gdy filtr zostawił same jego kwartały —
  kwartały. Kwot narastających, zaliczek i wpłat się nie sumuje.
- **Przeszkody.** Problem jednej osoby (np. dwa sposoby wpłat w roku) jest podany z nazwiskiem i nie wstrzymuje pozostałych.
- Testy: `IncomeTaxEveryoneTests`, `IncomeTaxEveryoneSqlTests` (trzech wspólników, udziały zmienione w maju, skala i podatek liniowy, miesięcznie i kwartalnie — porównanie z odczytem
  pojedynczym i sumami księgi), `IncomeTax_EveryTaxpayerInOneTable_InRealWindow`.

**Ekran „Ryczałt” — analiza.** Taki sam widok jest możliwy i nie wymaga zmian w `LumpSumCalculator` ani w bazie. Wybór „Wszyscy podatnicy”, podatnik z zaznaczonego wiersza, wpłaty
w komórkach, powrót z widoków i dopisywanie nazwiska są we wspólnej klasie `TaxYearViewModel`; ekran włącza je przez `OffersEveryone`. Do zrobienia zostałyby cztery rzeczy:

1. odczyt wszystkich właścicieli w `LumpSumService` z jednorazowym odczytem ewidencji przychodów, wzorem `IncomeTaxService.Everyone`;
2. podatnik w wierszach okresów (`ContactId`) i liczenie na odpowiedzi jego, a nie wybranej osoby;
3. osobny układ tabeli z kolumną „Podatnik”;
4. przegląd operacji zależnych od osoby: najem prywatny, stawki, zestawienie do PIT-28 i ustawienia roku (`JointRent`, sposób liczenia).

Dwie różnice wobec zaliczek trzeba uwzględnić. Okresy ryczałtu nie mają dziś kwot „za okres” ani dwunastu miesięcy, więc arkusz nie miałby czego sumować bez dodania takich kwot. Najem
rozliczany przez jednego małżonka za oboje dotyczy tylko jego rozliczenia i nie jest udziałem w firmie. Polecenie obejmowało analizę, więc ryczałtu wtedy
nie zmieniono. **Wdrożone 2026-12-31** na osobne polecenie właściciela: [ADR-085 §5.1](ADR-085-ryczalt-od-przychodow-ewidencjonowanych.md).

### 11.9. Cała firma (2027-01-01)

Polecenie właściciela po uwagach użytkowniczki 0.2.7: obok „Wszystkich podatników” widok przychodów, kosztów i dochodu całej spółki oraz sumy zaliczek. Widok jest wyłącznie informacyjny.
Migracji nie ma.

- **Wybór.** Pozycja „Cała firma” stoi na liście zaraz po „Wszystkich podatnikach”, więc też tylko przy co najmniej dwóch właścicielach.
- **Źródła.** `GET …/income-tax/{rok}/company` (`CompanyTaxService`): przychody i koszty wprost z księgi, bez przeliczania przez udziały, a zaliczki z tego samego odczytu co „Wszyscy
  podatnicy” (`IncomeTaxService.Everyone`). Wiersze układa wyłącznie `CompanyTaxYear`. Podatku spółki program nie liczy, bo spółka go nie płaci.
- **Wiersze.** 12 miesięcy, 4 kwartały i rok (układ `IncomeTaxCompany`). Każdy wiersz powstaje z miesięcy, a nie z innych wierszy.
- **Różne sposoby wpłat.** Zaliczka wspólnika kwartalnego jest dopiero w wierszu kwartału i roku, a wiersz miesiąca o tym mówi. „Pozostaje do zapłaty” to stan na koniec okresu, razem
  z zaległymi: bierze się go z ostatniego rozliczenia każdej osoby i nigdy nie dodaje między okresami.
- **Nieznana kwota.** Wstrzymane rozliczenie jednej osoby daje pustą sumę z nazwiskiem i przyczyną. Kwoty firmy, wpłaty i zaliczki pozostałych osób widać dalej.
- **Czego nie ma w kwotach firmy:** różnicy spisów z natury, przychodów spoza firmy i danych otwarcia. Są tylko w rozliczeniach osób; program o tym pisze.
- **Operacje:** „Pokaż księgę” zaznaczonego okresu, „Odśwież”, „Zamknij”. Wpłaty i zapis rozliczenia należą do osób.
- **Arkusz.** „Razem” sumuje przychody, koszty i dochód z miesięcy, a gdy filtr zostawił same podsumowania — z kwartałów albo roku.

**Limit ksiąg rachunkowych** (`TurnoverLimits`) pokazuje się pod tabelą. Przepisy sprawdzono 2027-01-01 w tekstach z Dziennika Ustaw:

| Co | Podstawa |
| --- | --- |
| Obowiązek prowadzenia ksiąg: przychody w rozumieniu art. 14 za poprzedni rok równe albo wyższe od równowartości kwoty z ustawy o rachunkowości | art. 24a ust. 4 ustawy o PIT (Dz.U. 2026 poz. 592) |
| Kurs: średni NBP z pierwszego dnia roboczego października roku poprzedzającego rok podatkowy | art. 24a ust. 6 ustawy o PIT |
| Kwota 2 500 000 euro, liczona od przychodów netto ze sprzedaży towarów, produktów i operacji finansowych | art. 2 ust. 1 pkt 2 ustawy o rachunkowości (Dz.U. 2026 poz. 522) |

- Przychód podatkowy i podstawa limitu to nie to samo, a program zna tylko przychody tej firmy. Dlatego tekst mówi „przychody firmy” i „przybliżenie”, podaje podstawę w dymku i niczego nie
  rozstrzyga.
- Kwota limitu jest parametrem zestawu reguł (`limit_ksiag_euro`, ADR-086), nieobowiązkowym. Zestaw bez niej daje opis bez limitu. Reguły programu mają ją od 2025 r.
- Kurs bierze się z bazy NBP. Przed październikiem program podaje wielkość orientacyjną z poprzedniego października i tak ją nazywa. Od 80% limitu tekst jest ostrzeżeniem.
- Testy: `CompanyTaxYearTests`, `IncomeTaxEveryoneSqlTests` (porównanie z księgą każdego miesiąca), `IncomeTax_EveryTaxpayerInOneTable_InRealWindow`.
