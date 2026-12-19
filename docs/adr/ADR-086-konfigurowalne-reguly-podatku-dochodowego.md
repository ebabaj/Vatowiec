# ADR-086 — Konfigurowalne reguły podatku dochodowego

Status: **PRZYJĘTY** przez właściciela 2026-12-19 („Akceptuję, wdrażaj ADR-086, rób commity i pushe”). Stan wdrożenia — §10.  
Polecenie właściciela 2026-12-19: „chcę aby user mógł wszystko skonfigurować sam, bez konieczności zmian w programie […] Chcę mieć
tabelę, według której każdy rok program poprawnie policzy […] ZUS od przychodu, zdrowotna od podatku, lub pół zdrowotnej od
przychodu itd.” oraz „user może stosować formuły”.  
Zmienia: [ADR-081](ADR-081-profil-podatkowy-okresy-i-skladki.md) §2.4 i [ADR-084](ADR-084-zaliczki-na-podatek-dochodowy.md) §3 pkt 4
(reguły w kodzie). Powiązane: [ADR-085](ADR-085-ryczalt-od-przychodow-ewidencjonowanych.md),
[ADR-048](ADR-048-publiczne-dane-referencyjne-w-bazie-systemowej.md), [ADR-083](ADR-083-szablony-wydrukow.md),
[ADR-080](ADR-080-import-danych-ze-starego-vatowca.md).

## 1. Cel

Dziś reguły lat 2026 i 2027 są w kodzie. Po zmianie przepisów trzeba czekać na nową wersję programu, a lat wcześniejszych nie da się
policzyć. Po wdrożeniu:

1. Reguły każdego okresu są w tabeli, którą użytkownik może poprawić.
2. Sposób odliczenia opisuje **formuła**, jak w arkuszu kalkulacyjnym.
3. Program ma gotowe reguły od 2018 r. Użytkownik nic nie musi wpisywać, dopóki przepisy się nie zmienią.

## 2. Co zmieniały przepisy

Sprawdzone 2026-12-19 w tekstach z Dziennika Ustaw (api.sejm.gov.pl). To są dane startowe dla ryczałtu.

| Od okresu | Stawki ryczałtu (%) | Składka zdrowotna | Wpłata za ostatni okres roku | Źródło |
| --- | --- | --- | --- | --- |
| 01.2018 | 20; 17; 8,5 i 12,5; 5,5; 3 | od **podatku**, do 7,75% podstawy składki | do terminu zeznania | Dz.U. 2019 poz. 43, art. 12, 13, 21; ustawa o PIT art. 27b ust. 2 |
| 01.2021 | 17; 15; 10; 8,5 i 12,5; 5,5; 3 | jak wyżej | jak wyżej | Dz.U. 2020 poz. 2123 |
| 01.2022 | dochodzą 14 i 12 | **bez odliczenia** (art. 13 uchylony) | jak wyżej | Dz.U. 2021 poz. 2105 |
| 06.2022 | bez zmian | 50% od **przychodu z działalności**, za cały rok od stycznia | jak wyżej | Dz.U. 2022 poz. 1265, art. 5 i 18 |
| 01.2023 | bez zmian | bez zmian | 20 stycznia | Dz.U. 2022 poz. 1265 |
| 01.2027 | 17 i 15 przy najmie podmiotowi powiązanemu | bez zmian | 20 stycznia | Dz.U. 2026 poz. 1585 |

Próg 200 000 zł najmu dla małżeństwa wprowadziła ustawa z 26 maja 2023 r. (Dz.U. 2023 poz. 1059). Do potwierdzenia przy wdrożeniu: od
jakich przychodów działa, stawka 2% przed 2025 r. i niezapłacone faktury od 2020 r.

Rok 2022 pokazuje trzy rzeczy, które tabela musi umieć:

- **zmiana w środku roku** — nowa reguła od czerwca (wpłata do 20 lipca, a ustawa weszła w życie 1 lipca);
- **działanie wstecz** — od czerwca odlicza się połowę składek zapłaconych od stycznia;
- **zmiana miejsca odliczenia** — ta sama składka raz zmniejsza podatek, raz przychód.

## 3. Tabele

Reguły są wspólne dla wszystkich firm, więc leżą w bazie systemowej (zasada ADR-048). Zmienia je **administrator instalacji**,
tak jak szablony wydruków. Ekran: Ustawienia instalacji → **Reguły podatkowe**.

### 3.1. Zestaw reguł — „od kiedy”

Forma opodatkowania (ryczałt, skala, liniowy), pierwszy i ostatni okres rozliczenia, nazwa, źródło prawne (obowiązkowe), stan (roboczy albo
zatwierdzony) i wersja. Okres liczy się regułami zestawu, który go obejmuje. Okres bez zestawu nie ma wyniku; program nie sięga po
reguły innego roku. Nowy rok zakłada się przyciskiem **„Skopiuj na następny rok”**.

### 3.2. Parametry i formuły

Wiersz to nazwa, wartość albo formuła, opis i źródło. Użytkownik może dodać własny. Przykład dla ryczałtu:

| Nazwa | Wartość | Opis |
| --- | --- | --- |
| `czesc_zdrowotnej` | `50%` | odliczana część zapłaconej składki |
| `prog_najmu` | `100 000` | najem prywatny według niższej stawki |
| `prog_najmu_malzenstwa` | `200 000` | gdy całość najmu rozlicza jeden małżonek |
| `termin_ostatniego_okresu` | `20.01` | wpłata za grudzień albo IV kwartał |

### 3.3. Stawki

Dla ryczałtu: stawka, opis, podstawa prawna i kolumna w ewidencji. Dla skali: kwota „od”, stawka i kwota zmniejszająca; liczba progów
dowolna, więc trzeci próg nie wymaga zmiany programu.

### 3.4. Kroki obliczenia

Wiersz to jedno odliczenie albo doliczenie. Kolejność wierszy jest kolejnością liczenia.

| Pole | Możliwości |
| --- | --- |
| Skąd odjąć | od przychodu, od dochodu, od podatku |
| Z czego | ze wszystkich przychodów, tylko z działalności, tylko z najmu |
| Kwota | formuła |
| Limit | formuła, może być pusta |
| Warunek | formuła, może być pusta |
| Niewykorzystana reszta | przechodzi na kolejne okresy roku albo przepada |

Podział na stawki robi program, proporcjonalnie do przychodów.

Trzy warianty z polecenia właściciela jako wiersze tabeli:

| Krok | Skąd odjąć | Z czego | Formuła |
| --- | --- | --- | --- |
| Składki społeczne | od przychodu | ze wszystkich | `spoleczne` |
| Zdrowotna do 2021 r. | od podatku | — | `zdrowotna * 7,75 / 9` |
| Zdrowotna od czerwca 2022 r. | od przychodu | z działalności | `zdrowotna * czesc_zdrowotnej` |

### 3.5. Własne dane

Nowy pomysł ustawodawcy może wymagać informacji, której program dziś nie zbiera, np. liczby dzieci. Użytkownik dopisze wtedy **własną
wielkość** (nazwa, opis, wpisywana raz na rok albo co miesiąc). Jej pole pojawi się na ekranie Ryczałt, a nazwa w formułach.

## 4. Formuły

Zapis jak w polskim Excelu: średnik rozdziela argumenty, przecinek oddziela grosze, można pisać `50%`.

- **Działania:** `+ - * /`, nawiasy, porównania.
- **Funkcje:** `MIN`, `MAX`, `JEŻELI`, `ORAZ`, `LUB`, `ZAOKR`, `SUMA` (kwota od miesiąca do miesiąca).
- **Dane z programu:** `przychod`, `przychod_dzialalnosc`, `przychod_najem`, `spoleczne`, `zdrowotna`, `strata`, `podatek`, `miesiac`
  i inne. Lista z opisem jest obok pola formuły, tak jak zmienne przy szablonach wydruków.

Przykłady zmian, które użytkownik wpisze sam (przepisy zmyślone):

| Pomysł | Formuła |
| --- | --- |
| Odliczenie z rocznym limitem | `MIN(zdrowotna; 14 100)` |
| Część zależna od miesiąca | `SUMA(zdrowotna; 1; 6) * 20% + SUMA(zdrowotna; 7; 12) * 50%` |
| Ulga tylko do pewnego przychodu | `JEŻELI(przychod <= 300 000; spoleczne; spoleczne * 50%)` |
| Dopłata od nadwyżki | `MAX(0; przychod - 1 000 000) * 4%` |

Formuły liczy mały własny moduł na typie `decimal`. Formuła nie ma dostępu do bazy, plików ani sieci, nie ma pętli, a jej długość
jest ograniczona. Błąd (nieznana nazwa, dzielenie przez zero, zapętlenie) podaje wiersz i miejsce po polsku i wstrzymuje wynik;
nigdy nie daje zera.

## 5. Zabezpieczenia

1. **Próba przed zatwierdzeniem.** Zestaw roboczy niczego nie zmienia. Przycisk „Przelicz na próbę” pokazuje obok siebie wynik dzisiejszy
   i nowy, na danych wybranej firmy.
2. **Przykłady kontrolne.** Do zestawu można wpisać dane i oczekiwany podatek, np. z broszury Ministerstwa. Zestawu z niezgodnym
   przykładem nie da się zatwierdzić.
3. **Zapisane rozliczenia się nie zmieniają.** Rozliczenie przechowuje kopię użytych reguł w bazie firmy. Po zmianie reguł ekran pokazuje
   „zapisano / teraz wynosi”.
4. **Historia i powrót.** Każda zmiana zostaje w niezmiennej historii (kto, kiedy, co). „Przywróć domyślne” wraca do reguł
   programu.
5. **Aktualizacja programu** nie nadpisuje reguł zmienionych przez użytkownika. Pokazuje różnicę, a użytkownik decyduje.

## 6. Czego tabela nie załatwi

Zmiany w programie nadal będą potrzebne, gdy pojawi się nowy wzór pliku JPK albo zeznania, nowa kolumna urzędowej ewidencji inna niż
stawka, zupełnie nowy podatek albo integracja z urzędem.

## 7. Próba na danych starego programu

Wykonana 2026-12-19 na kopii obliczeń poza programem, tylko do odczytu: firma B, ryczałt od stycznia 2018 do grudnia 2026, 108
miesięcy. Reguły roku były podane jako dane, zgodnie z §2 i §3. Składki wzięto z rozliczeń starego programu.

- Liczenie **osobno za każdy miesiąc**, jak w starym programie: 100 miesięcy zgodnych co do złotówki, 7 z różnicą 1 zł, jeden z różnicą 7 zł
  (marzec 2022: stary program przeniósł z lutego ujemny podatek 7,10 zł).
- Liczenie **od początku roku**, jak w ADR-085, daje inne kwoty:

| Rok | Stary program | Od początku roku | Różnica |
| --- | --- | --- | --- |
| 2019 | 386 | 348 | −38 |
| 2020 | 553 | 444 | −109 |
| 2021 | 845 | 803 | −42 |
| 2022 | 11 481 | 11 510 | +29 |
| 2023 | 6 964 | 6 832 | −132 |
| 2024 | 13 760 | 13 263 | −497 |
| 2025 | 4 265 | 3 707 | −558 |

Różnica powstaje, gdy składki zapłacone w miesiącu są większe niż jego przychód. Stary program tę nadwyżkę zwykle pomija, a podatnik odzyskuje ją
dopiero w zeznaniu. Nowy odlicza ją w kolejnych miesiącach. Dlatego **sposób liczenia też będzie ustawieniem**: od początku roku
(domyślnie, jak dziś), osobno z przeniesieniem niewykorzystanych składek albo osobno bez przeniesienia.

## 8. Wdrożenie

1. Moduł formuł i testy.
2. Tabele w bazie systemowej, historia, reguły startowe ryczałtu 2018–2027, ekran.
3. Ryczałt liczony z tabeli. Warunek: przykłady z ADR-085 §4.3 bez zmian co do grosza, porównanie z §7 powtórzone już w programie.
4. Ewidencja przychodów za lata przed 2026 r. (dawny wzór).
5. Skala i podatek liniowy z tych samych tabel, po sprawdzeniu przepisów lat 2018–2025; przykłady z ADR-084 bez zmian.

Migracja tylko dodaje tabele. Zapisane rozliczenia pozostają bez zmian.

## 9. Przyjęte w projekcie — do zmiany przez właściciela

1. Reguły są wspólne dla całej instalacji i zmienia je administrator instalacji, a nie osobno każda firma.
2. Domyślnie ryczałt liczy się od początku roku.
3. Reguły startowe zaczynają się od 2018 r., bo od wtedy są dane do porównania.

## 10. Stan wdrożenia

Wdrożone 2026-12-19 w całości (§8 pkt 1–5). Instrukcja dla administratora: [docs/reguly-podatkowe.md](../reguly-podatkowe.md).

### 10.1. Gdzie co jest

| Element | Miejsce |
| --- | --- |
| Formuły | `TaxFormula` (SharedContracts): własny moduł na `decimal`, do 1000 znaków, bez dostępu do bazy, plików i sieci |
| Format zestawu, nazwy, sprawdzenie | `TaxRuleSet`, `TaxRuleNames`, `TaxRuleValidator`, `TaxRuleBook` (SharedContracts) |
| Reguły programu 2018–2027 | `TaxRuleDefaults.All`: ryczałt, skala, liniowy; 2022 podzielone na 01–05 i 06–12, skala i liniowy 2019 na 01–09 i 10–12 |
| Wykonanie kroków | `TaxStepRunner` (Core.Application), wspólny dla `LumpSumCalculator` i `IncomeTaxCalculator` |
| Zestawy własne i historia | `tax.TaxRuleSets`, `audit.TaxRuleSetChanges` w bazie systemowej; zapis wyłącznie `TaxRuleStore` |
| Próbne przeliczenie | `TaxRuleTrialService`: rola administratora instalacji i dostęp do wybranej firmy, niczego nie zapisuje |
| Własne dane podatnika | `core.TaxOwnValues` w bazie firmy; widok „Własne dane” na ekranach Ryczałt i Zaliczki |
| Kopia reguł i kroków w rozliczeniu | `RulesJson` i `StepsJson` w zapisanych rozliczeniach |
| API i ekran | `/api/v1/installation/tax-rules`; Ustawienia instalacji → Reguły podatkowe |

Migracje `TaxRulesAdr086` (System i firma) tylko dodają tabele i kolumny.

### 10.2. Ustalenia przy wdrożeniu

1. Reguły programu są w kodzie **w tym samym formacie** co własne. W bazie leżą tylko zestawy własne. Własny zatwierdzony zestaw ma
   pierwszeństwo dla swoich miesięcy, więc aktualizacja programu go nie nadpisuje.
2. Zatwierdzonego zestawu nie da się zmienić. „Popraw” tworzy szkic, a jego zatwierdzenie zastępuje poprzednika w jednej transakcji. Dwa własne
   zestawy nie mogą obejmować tego samego miesiąca (409 `tax_rules_overlap`). Usunięcie własnego zestawu przywraca reguły programu (to jest
   „Przywróć domyślne” z §5).
3. Historia obejmuje utworzenie, zatwierdzenie, zastąpienie i usunięcie. Zapisów pojedynczych komórek szkicu w niej nie ma, bo szkic niczego
   nie zmienia.
4. Nowa zasada od środka roku obejmuje od razu kwoty od stycznia (tak działał czerwiec 2022 r.).
5. Brak wartości własnej danej wstrzymuje wynik; zero trzeba wpisać.
6. Sposób liczenia ryczałtu (§7) wybiera się dla właściciela i roku. Przy liczeniu „osobno” przepadają tylko odliczenia od **przychodu**.
   Niewykorzystane odliczenie od **podatku** przechodzi na kolejne okresy roku, tak jak w starym programie. Zestawienie do PIT-28 liczy się zawsze
   od początku roku.
7. Stawka dodana w regułach, która nie ma kolumny we wzorze ewidencji, trafia do kolumny „Inne stawki”. Wzory ewidencji przychodów są od 2018 r.

### 10.3. Porównanie ze starym programem — powtórzone kalkulatorem programu

Te same dane co w §7 (firma B, 108 miesięcy, tylko do odczytu, poza repozytorium).

- **Osobno za każdy miesiąc:** 106 miesięcy zgodnych co do złotówki, jeden z różnicą 1 zł (2020), jeden z różnicą 7 zł (marzec 2022, jak w §7).
- Suma roku w każdym z trzech sposobów:

| Rok | Stary program | Osobno | Osobno, z przeniesieniem | Od początku roku |
| --- | --- | --- | --- | --- |
| 2018 | 0 | 0 | 0 | 0 |
| 2019 | 386 | 386 | 345 | 348 |
| 2020 | 553 | 552 | 457 | 444 |
| 2021 | 845 | 845 | 786 | 803 |
| 2022 | 11 481 | 11 488 | 11 481 | 11 510 |
| 2023 | 6 964 | 6 964 | 6 874 | 6 832 |
| 2024 | 13 760 | 13 760 | 13 262 | 13 263 |
| 2025 | 4 265 | 4 265 | 3 707 | 3 707 |
| 2026 | 126 | 126 | 126 | 126 |

Składki wzięto z rozliczeń starego programu łącznie, bez podziału na społeczne i zdrowotną od 2022 r. Skali i podatku liniowego sprzed 2026 r. nie
porównano z danymi starego programu; sprawdzają je przykłady policzone ręcznie z przepisów dla każdego zestawu lat 2018–2025 (`TaxRuleTests`), bez zaliczek uproszczonych.

### 10.4. Czego nie zrobiono

1. Program nie pokazuje różnicy między własnym zestawem a regułami programu po aktualizacji (§5 pkt 5, druga część). Własny zestaw działa dalej.
2. Skala za 2022 r. nie zawiera ulgi dla klasy średniej (styczeń–maj); od czerwca przestała istnieć z mocą od stycznia.
3. Zaliczki uproszczone za 2022 r.: odliczenia składek ze stycznia–czerwca (Dz.U. 2022 poz. 1265 art. 25 ust. 4) program nie rozkłada na miesiące.
