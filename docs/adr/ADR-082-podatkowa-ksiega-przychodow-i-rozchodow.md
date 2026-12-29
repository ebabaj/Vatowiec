# ADR-082: Podatkowa księga przychodów i rozchodów, kategorie księgowe i „Do księgi” (etap 2)

- **Status:** PRZYJĘTY — decyzja właściciela 2026-12-14: „Zatwierdzam etap 1 i 2. Przygotuj dokumentację i wdróż.”
  oraz polecenie: „Wyszukaj i wprowadź kategorie księgowe (domyślne, do otwartego słownika) tak, żeby była możliwość
  wybrania każdej z istniejących stawek ryczałtu ewidencjonowanego i możliwość wpisania wartości kosztów do wszystkich
  obecnie istniejących kolumn KPiR.”
- **Data:** 2026-12-14
- **Powiązane:** [plan](../plan-zastapienia-starego-vatowca.md) — etap 2, [ADR-081](ADR-081-profil-podatkowy-okresy-i-skladki.md)
  (forma opodatkowania, zamknięte okresy, reguły w kodzie), ADR-049 (dokumenty), ADR-069 (wzorzec „Do ewidencji”),
  ADR-079 (standard ekranu), ADR-080 (import `KD`/`KP`/`KPK`), SPECYFIKACJA §6.3 (PIT-001, PIT-002), §8 (`IncomeEntry`).

## 1. Źródła — wzór księgi

Sprawdzone 2026-12-14 w tekstach z Dziennika Ustaw (szczegóły w ADR-081 §2.4):

| Pole księgi (kod) | Treść kolumny | Kol. 2020–2025 (Dz.U. 2019 poz. 2544) | Kol. od 2026 (Dz.U. 2025 poz. 1299) |
|---|---|---|---|
| Lp. | liczba porządkowa zapisów | 1 | 1 |
| data | data zdarzenia gospodarczego | 2 | 2 |
| `KsefNumber` | numer faktury w KSeF | — | 3 |
| nr dowodu | numer dowodu księgowego (inny niż KSeF) | 3 | 4 |
| kontrahent | identyfikator podatkowy | — | 5 |
| kontrahent | imię i nazwisko (firma), adres | 4–5 | 6–7 |
| opis | opis zdarzenia gospodarczego | 6 | 8 |
| `SalesRevenue` | przychód — wartość sprzedanych towarów i usług | 7 | 9 |
| `OtherRevenue` | przychód — pozostałe przychody | 8 | 10 |
| razem | razem przychód | 9 | 11 |
| `PurchaseGoods` | zakup towarów handlowych i materiałów według cen zakupu | 10 | 12 |
| `IncidentalCosts` | koszty uboczne zakupu | 11 | 13 |
| `Salaries` | wydatki — wynagrodzenia w gotówce i w naturze | 12 | 14 |
| `OtherExpenses` | wydatki — pozostałe wydatki | 13 | 15 |
| razem | razem wydatki (wynagrodzenia + pozostałe) | 14 | 16 |
| `FreeColumn` | kolumna wolna (inne zdarzenia, wydatki przyszłych okresów) | 15 | 17 |
| `Research` | koszty działalności B+R (art. 26e) — opis kosztu i wartość | 16 | 18 |
| uwagi | uwagi | 17 | 19 |

Objaśnienia 2026 (pkt 5): przy identyfikatorze podatkowym kontrahenta nie wpisuje się jego nazwy i adresu; kol. 5–7
nie wypełnia się przy sprzedaży na dowód wewnętrzny i raport fiskalny. Pkt 17: w kol. 18 wpisuje się **wszystkie**
koszty B+R — są one równocześnie kosztem w kolumnach 12–15. Program przechowuje pola, nie numery kolumn: numer
kolumny daje wzór obowiązujący w roku zapisu (`IncomeTaxRules.KpirLayout(rok)`).

## 2. Kategorie księgowe — `ref.AccountingCategories`

Otwarty słownik firmy (bez usuwania; ADR-049). Dochodzą kolumny:

- `KpirField` — pole księgi z tabeli §1 (`SalesRevenue`, `OtherRevenue`, `PurchaseGoods`, `IncidentalCosts`,
  `Salaries`, `OtherExpenses`, `FreeColumn`) albo puste;
- `ResearchCost` (bit) — kwota trafia **dodatkowo** do kolumny B+R (`Research`); wymaga pola kosztu (`PurchaseGoods`…
  `OtherExpenses`);
- `LumpSumRate` (decimal(5,2)) — stawka ryczałtu od przychodów ewidencjonowanych (kolumna ewidencji przychodów,
  etap 4); tylko stawki z katalogu `IncomeTaxRules.LumpSumRates`;
- `CostPercent` (decimal(7,4)) — część wydatku będąca kosztem podatkowym (§9); puste — cały wydatek.

Kategoria może mieć jednocześnie pole KPiR i stawkę ryczałtu (firma zmieniająca formę opodatkowania używa tych samych
kategorii); kategoria bez obu jest „bez skutku w podatku dochodowym” (np. NKUP). Zmiana kategorii nie zmienia
zapisanych wpisów księgi (wpis ma własne kwoty).

Domyślne kategorie (migracja dodaje je, gdy w firmie nie ma kategorii o tym kodzie; nie nadpisuje zmian użytkownika):

| Kod | Opis | Pole / stawka |
|---|---|---|
| `KPIR-SPRZEDAZ` | Sprzedaż towarów i usług | `SalesRevenue` |
| `KPIR-PRZYCHODY` | Pozostałe przychody | `OtherRevenue` |
| `KPIR-TOWARY` | Zakup towarów handlowych i materiałów | `PurchaseGoods` |
| `KPIR-UBOCZNE` | Koszty uboczne zakupu | `IncidentalCosts` |
| `KPIR-WYNAGR` | Wynagrodzenia w gotówce i w naturze | `Salaries` |
| `KPIR-WYDATKI` | Pozostałe wydatki | `OtherExpenses` |
| `KPIR-BR` | Koszty działalności badawczo-rozwojowej | `OtherExpenses` + `ResearchCost` |
| `KPIR-WOLNA` | Kolumna wolna — inne zdarzenia gospodarcze | `FreeColumn` |
| `NKUP` | Wydatki niestanowiące kosztów uzyskania przychodów | — |
| `RYC-17` … `RYC-2` | po jednej kategorii na każdą stawkę z art. 12 ust. 1: 17; 15; 14; 12,5; 12; 10; 8,5; 5,5; 3; 2 % | `LumpSumRate` |

Ryczałt 8,5 % / 12,5 % z art. 12 ust. 1 pkt 4 (np. najem) zależy od przekroczenia 100 000 zł — to dwie kategorie,
podział przychodu po przekroczeniu progu należy do etapu 4. Stawka 2 % (art. 12 ust. 1 pkt 8, przychody z art. 6
ust. 1d) ma osobną ewidencję sprzedaży (art. 15 ust. 8), nie kolumnę we wzorze ewidencji przychodów z 2026 r.

## 3. Zapis księgi — `doc.KpirEntries`

Wpis księgi to osobny zapis (projekcja dokumentu, SPECYFIKACJA §8 `IncomeEntry`), jak wiersz ewidencji VAT:

- `DocumentId` (FK, wymagany — każdy wpis ma dowód; zapisy bez faktury robi się dowodem wewnętrznym DW),
  `Period` (RRRRMM — miesiąc księgi, niezależny od miesiąca VAT), `EventDate` (kol. 2), `EntryKind`
  (`Regular`, `Correction`, `Manual`);
- dane kolumn opisowych **zapisane w chwili wpisu** (wpis odzwierciedla księgę, nie bieżącą kartotekę): `KsefNumber`,
  `ProofNumber`, `CounterpartyTaxId`, `CounterpartyName`, `CounterpartyAddress`, `Description`;
- kwoty (decimal(18,2), mogą być ujemne — korekty, art. 22p ze znakiem minus): `SalesRevenue`, `OtherRevenue`,
  `PurchaseGoods`, `IncidentalCosts`, `Salaries`, `OtherExpenses`, `FreeAmount` (+ `FreeText`), `ResearchAmount`
  (+ `ResearchDescription`), `Notes`;
- wersja wiersza i czasy. Sumy („razem”) liczy program, nie zapisuje.

Lp. — numeracja od 1 w każdym roku, kolejność: miesiąc księgi (`Period`), `EventDate`, potem `Id`; liczy ją wyłącznie `KpirOrder` (Core.Application), jak
`VatJpkOrder`. Zapis, zmiana i wycofanie: blokada firmy „Kpir”, wersja, audyt `audit.DocumentChanges` (`RecordType`
`KpirEntry`), idempotencja wpisu (`core.IdempotentOperations`, `OperationKind` `KpirEntry`), odczyt `ViewDocuments`,
zapis `EditDocuments`. Zapis odrzucany, gdy okres `PIT` jest zamknięty (ADR-081 §2.2) albo forma opodatkowania w tym
miesiącu nie prowadzi KPiR (`LumpSum`, `TaxCard`, `Accounts`, `None` — 409 `kpir_not_applicable`); brak formy —
zapis z informacją. Dokumentu z wpisem w księdze nie usuwa się (409 `document_in_kpir`), jak przy ewidencji VAT.
**Od 2026-12-26** usuwa się go razem z wpisem, po zgodzie użytkownika (ADR-092 §11.24).

## 4. „Do księgi” — propozycja z dokumentu

Propozycja niczego nie zapisuje; zapis po zatwierdzeniu przez użytkownika, który może zmienić kwoty, miesiąc i opis.
Wyliczenie wyłącznie w `KpirEntryCalculator` (Core.Application, bez EF):

1. Pozycje dokumentu grupowane według pola kategorii (`KpirField`). Pozycja bez kategorii — uwaga wstrzymująca
   („przypisz kategorię”); kategoria bez pola KPiR — pominięta z informacją (np. NKUP). Pozycje „stan przed korektą”
   ze znakiem minus.
2. Kwota pozycji: przychód — netto. Koszt — netto plus **nieodliczony VAT**: status VAT `Exempt` (ADR-081) → brutto;
   `Active` → netto + (VAT pozycji − VAT odliczony), gdzie VAT odliczony to suma VAT naliczonego z wierszy ewidencji
   VAT zakupu tego dokumentu (pola VAT naliczonego `K_41` i `K_43`, wiersze zwykłe i korekty) rozdzielona na
   **wszystkie** pozycje dokumentu proporcjonalnie do VAT — część przypadająca na pozycje bez kolumny księgi nie
   zmniejsza kosztu pozostałych;
   dokument zakupu z VAT bez wierszy ewidencji VAT przy statusie `Active` albo bez ustalonego statusu — uwaga
   wstrzymująca („najpierw ewidencja VAT albo wpisz kwoty ręcznie”). Program nie zgaduje prawa do odliczenia.
   Od 2026-12-24 ([przegląd kodu](../przeglad-kodu-2026-12-24.md), A2 i A4): gdy odliczono cały VAT stopki, kosztem jest netto
   pozycji (także przy fakturze rozliczającej zaliczkę, której pozycje mają pełną wartość, a stopka tylko resztę). Gdy VAT nie jest
   odliczony w całości, uwagę wstrzymującą dostaje dokument, którego VAT pozycji różni się od VAT stopki, oraz dokument
   odliczony częściowo z pozycjami spoza księgi — program nie wie, których pozycji dotyczy odliczenie.
   Faktura zaliczkowa sprzedaży i faktura do paragonu mają te same uwagi wstrzymujące co w ewidencji przychodów (ADR-085,
   `KpirSource.RevenueProblems`): zaliczka nie jest przychodem, a sprzedaż z paragonu jest już w raporcie kasy.
   Od 2026-12-24 (przegląd `98c977d`, R03): pozycja bez kwoty netto, której nie da się wyliczyć (np. samo brutto bez VAT
   i stawki), wstrzymuje propozycję z nazwą pozycji. Brak kwoty nie jest zerem, a brutto nie jest netto. Wyjątkiem jest
   firma zwolniona z VAT, u której kosztem jest brutto. Gdy VAT ma tylko stopka, dokument czeka na ewidencję VAT.
   Od 2026-12-24 (przegląd `98c977d`, R04): „odliczono w całości” znaczy tyle co VAT stopki, co do grosza. Tolerancja kilku
   groszy dotyczy tylko różnicy między sumą pozycji a stopką; przy małych fakturach zakrywała odliczenie 50%. Przykład:
   netto 0,43, VAT 0,10, odliczono 0,05 — koszt 0,48. Nieodliczony VAT to zawsze stopka minus odliczenie, a grosze
   z zaokrągleń przejmuje ostatnia pozycja kosztowa.
   Dokument bez stopki VAT porównuje się z sumą VAT pozycji. Gdy odliczono jakikolwiek VAT, a któraś pozycja nie ma kwoty VAT, propozycja
   jest wstrzymana z nazwą pozycji — także gdy nie ma jej żadna pozycja albo gdy odliczenie równa się sumie znanych kwot. Tak samo
   pozycja kosztowa bez kwoty VAT, której brutto różni się od netto: VAT nie może zniknąć z kosztu. Pozycja o równym netto i brutto nie
   ma VAT. Dokument całkiem bez kwot VAT i bez odliczenia (np. odwrotne obciążenie) nie jest wstrzymywany.
3. Dokument w walucie obcej — uwaga wstrzymująca: przeliczenie według art. 11a ustawy o PIT (kurs z dnia
   poprzedzającego) wpisuje użytkownik; automatyczny kurs — osobna decyzja.
4. Kategoria z `ResearchCost` — kwota także w `ResearchAmount`, opis = nazwa pozycji.
5. Data (kol. 2) i miesiąc: przychód — wcześniejsza z dat sprzedaży i wystawienia; koszt — data wystawienia, miesiąc
   według daty otrzymania (jeśli jest), inaczej wystawienia. To podpowiedź (art. 14 ust. 1c, art. 22 ust. 5d ustawy
   o PIT) — miesiąc ustala użytkownik.
6. Kolumny opisowe: numer KSeF, numer dokumentu, kontrahent (strona przeciwna: nabywca przy sprzedaży, sprzedawca
   przy zakupie; przy dokumencie wewnętrznym — brak) z kartoteki na dzień wystawienia (`DocumentStore.PartyViews`):
   identyfikator podatkowy (zagraniczny — numer VAT UE, a bez niego kod kraju i numer), nazwa i adres — zapisywane
   zawsze (kopia z chwili wpisu). Opis zdarzenia: opis dokumentu, inaczej
   nazwa pierwszej pozycji.

## 5. Ekran

DOKUMENTY → „Księga przychodów i rozchodów” (ADR-079: `WorkScreen` + `ConfigurableTable`, tabela `KpirEntries`):
okres miesięczny, kolumny według wzoru roku (nagłówki po polsku, numer kolumny w dymku), pod tabelą sumy miesiąca
i od początku roku. Działania: „Dokumenty do ujęcia” (dokumenty miesiąca bez wpisu w księdze, propozycje, wpis
zbiorczy z pominięciem dokumentów z uwagą wstrzymującą), „Wycofaj z księgi”, „Pokaż dokument”, „Kolumny”,
„Zamknij”. Komórki edytowalne: miesiąc, data, opis, uwagi, kwoty (zapis z wersją, tylko zmienione pole).

## 6. Etapy wdrożenia

1. Kategorie księgowe (§2) — migracja z danymi domyślnymi, słownik, reguły `IncomeTaxRules`.
2. Tabela `doc.KpirEntries`, `KpirEntryCalculator`, `KpirOrder`, API (`…/kpir`).
3. Ekran księgi i „Dokumenty do ujęcia”.

**Krok 2 wdrożony 2026-12-14:** migracja firmy `KpirEntriesAdr082` (sama nowa tabela `doc.KpirEntries`, FK do dokumentu
bez kaskady, CHECK miesiąca i rodzaju wpisu). Wyliczenie — `KpirEntryCalculator`, Lp. — `KpirOrder` (Core.Application);
zapis — `KpirEntryService` (Core.Infrastructure) pod blokadą „Kpir”. API: `GET/POST …/documents/{id}/kpir`
(`/proposal` — propozycja), `PUT/DELETE …/kpir/entries/{id}` (wersja wiersza), `GET …/kpir/{RRRRMM}` (wpisy z Lp., sumy
miesiąca i od początku roku, forma opodatkowania), `GET …/kpir/{RRRRMM}/pending` (dokumenty miesiąca bez wpisu, które
mają pozycje z kolumną księgi, pozycje bez kategorii albo nie mają pozycji) i `POST …/kpir/batch` (wpis zbiorczy — każdy
dokument we własnej transakcji, dokument z uwagą wstrzymującą pominięty z powodem; najwyżej 500). Drugi wpis tego
samego dokumentu — 409 `kpir_document_registered` (zmienia się istniejący wpis). Zmiana zachowuje rodzaj wpisu
i sprawdza zamknięty okres oraz formę opodatkowania w starym i nowym miesiącu.

**Krok 3 wdrożony 2026-12-14:** DOKUMENTY → „Księga przychodów i rozchodów” (`KpirView`, `KpirViewModel`, tabele
`KpirEntries` i `KpirPendingDocuments`). Okres — pasek miesięcy jak w innych ekranach (także zakres; API przyjmuje
`?to=RRRRMM`, najwyżej 120 miesięcy, okres wspólny z innymi ekranami), widok „Księga” albo „Dokumenty do ujęcia”. Pod
tabelą: uwaga o miesiącach bez formy opodatkowania albo z formą bez księgi, sumy okresu i od początku roku. Komórki
edytowalne: miesiąc, data, numer dowodu, dane kontrahenta, opis, kwoty, opisy kolumny wolnej i B+R, uwagi (sumy „razem”
i Lp. tylko do odczytu); każda zmiana — cały wpis z wersją, potem odczyt okresu od nowa (Lp. i sumy). „Pokaż dokument”
otwiera formularz i zamknięcie wraca do księgi w tym samym stanie (jak z Rejestrów VAT).

**Zakładka „Księga” w formularzu dokumentu (polecenie właściciela 2026-12-14, wdrożona):** `DocumentKpirViewModel`
(Desktop), bez zmian w API. Pokazuje wpisy księgi dokumentu z polami do poprawienia (miesiąc, data, numer dowodu, dane
kontrahenta, opis, kwoty, opisy kolumny wolnej i B+R, uwagi; numer KSeF i rodzaj wpisu tylko do odczytu) — „Zapisz zmiany
wpisu” wysyła cały wpis z wersją wiersza (ta sama zamiana tekstu co komórka tabeli księgi), „Cofnij zmiany”, „Wycofaj
z księgi”. Wpis pojedynczy: „Do księgi” (tylko dokument bez wpisu) pokazuje propozycję z uwagami wstrzymującymi
(pomarańczowe) i informacjami; użytkownik może poprawić każde pole, „Zapisz w księdze” zapisuje (klucz operacji, wersja
dokumentu z propozycji). Propozycji z uwagą wstrzymującą nie zapisuje się bez poprawki użytkownika (np. kwoty w złotych
dokumentu w walucie) — program nie zgaduje, operator świadomie zatwierdza. Gdy program nie proponuje wpisu (brak pozycji
albo kategorii) — „Wpisz ręcznie”: pusty wpis rodzaju `Manual` z miesiącem i datą wystawienia dokumentu. Zapis nadal
sprawdza serwer (zamknięty okres PIT, forma opodatkowania, jeden wpis zwykły na dokument).
4. Spis z natury (remanent) — wdrożony 2026-12-14 (§8). Wydruk księgi w układzie wzoru (strona tytułowa, sumy stron,
   przeniesienia, podsumowania miesięcy) — wdrożony 2026-12-14 na szablonach edytowanych przez administratora instalacji
   ([ADR-083](ADR-083-szablony-wydrukow.md)).

## 7. Poza zakresem

Zaliczki (etap 3), ewidencja przychodów (etap 4), środki trwałe (etap 5), JPK_PKPIR (etap 6), automatyczne kursy
z art. 11a, metoda kasowa. Wskaźnik kosztów ubocznych zakupu (objaśnienia pkt 21) program pokazuje przy spisie (§8),
ale cen pozycji sam nie podwyższa.

## 8. Spis z natury (remanent)

**Polecenie właściciela 2026-12-14: „dodaj spis z natury”.** Wdrożony 2026-12-14.

**Źródła (sprawdzone w tekstach rozporządzeń):** do 31.12.2025 — rozporządzenie MF z 23.12.2019 (Dz.U. 2019 poz. 2544)
§24–26; od 1.01.2026 — rozporządzenie MFiG z 6.09.2025 (Dz.U. 2025 poz. 1299) §20–22; objaśnienia do wzoru księgi
pkt 21–24. Najważniejsze reguły:
- okazje (§20 ust. 1 i 3): 1 stycznia, koniec roku podatkowego, rozpoczęcie działalności, utrata prawa do ryczałtu,
  zmiana wspólnika, zmiana proporcji udziałów, likwidacja, spis miesięczny, spis zarządzony przez naczelnika US;
  spis na 31 grudnia jest jednocześnie spisem na 1 stycznia następnego roku (§20 ust. 2);
- treść arkusza (§21): imię i nazwisko właściciela (firma), data spisu, numer pozycji, szczegółowe określenie
  składnika, jednostka miary, ilość, cena w złotych i groszach, wartość, łączna wartość spisu, klauzula „Spis
  zakończono na pozycji …”, podpis właściciela (wspólników); do 2025 r. także podpisy osób sporządzających spis
  (§25 rozporządzenia 2019). Towary obce — tylko ilość i właściciel, bez wyceny (§21 ust. 3);
- wycena (§22): cena zakupu/nabycia albo rynkowa niższa, koszt wytworzenia; przy wycenie niższej — także cena
  pierwotna (ust. 8); pomniejszenie o odliczenia z art. 22p (ust. 5 pkt 1) i — od 2026 r. — o nieuregulowane koszty
  z art. 22 ust. 4a–4b (ust. 5 pkt 2); wycena najpóźniej w 14 dni od zakończenia spisu (ust. 7);
- objaśnienia pkt 21: wskaźnik kosztów ubocznych zakupu = koszty uboczne × 100 / zakup towarów i materiałów (kolumny
  13 i 12 wzoru 2026, 11 i 10 wzoru 2020–2025) od początku roku do dnia spisu.

**Model (migracja firmy `KpirInventoriesAdr082`, tylko nowe tabele):** `doc.KpirInventories` — data spisu, okazja
(kod, CHECK), właściciel (kopia z chwili spisu), osoby sporządzające, pomniejszenia (art. 22p, koszty nieuregulowane),
uwagi, wersja wiersza; `doc.KpirInventoryItems` — numer pozycji (unikalny w spisie), rodzaj składnika (CHECK: towary
handlowe, materiały, półwyroby, produkcja w toku, wyroby gotowe, braki, odpady, wartości dewizowe, zwierzęta),
określenie, jednostka, ilość (4 miejsca), cena, cena pierwotna, znacznik i właściciel towaru obcego, uwagi; usuwane
kaskadowo ze spisem. **Wartości nie są zapisywane** — wartość pozycji (ilość × cena, do grosza) i łączną wartość spisu
liczy `KpirInventoryDraft` (SharedContracts). Spis nie ma FK do księgi ani dokumentów.

**Wymagalność:** zapis wymaga tylko daty, okazji, rodzaju i określenia każdej pozycji oraz poprawnych liczb; spis na
1 stycznia / koniec roku musi mieć datę 1.01 / 31.12; towar obcy nie może mieć ceny; pomniejszenie o koszty
nieuregulowane — tylko w spisach od 2026 r. Braki wobec minimalnej treści (§21: właściciel, jednostka, ilość, cena,
właściciel towaru obcego) to **przypomnienie pod tabelą, nie blokada** — spis zapisuje się w trakcie liczenia.
Taki spis wchodzi do zaliczek i pliku JPK_PKPIR z wartością 0 zł za pozycje bez ceny albo ilości, a program przy obliczeniu i w podglądzie
pliku podaje ich liczbę (`KpirInventorySummary.Unpriced`). Decyzja właściciela 2026-12-24: tylko ostrzegać, nie wstrzymywać.

**API (`KpirInventoryService`, blokada „Kpir” — ta sama co wpisy księgi):** `GET …/kpir/inventories?from=RRRR&to=RRRR`
(spisy z lat i spis z 31 grudnia roku poprzedniego, najwyżej 11 lat, bez pozycji), `GET/PUT/DELETE
…/kpir/inventories/{id}` (zmiana — nagłówek i pozycje w całości z wersją wiersza, 409 `kpir_inventory_conflict`;
usunięcie z `?rowVersion=`), `POST …/kpir/inventories` (klucz operacji, `OperationKind` `KpirInventory`),
`GET …/kpir/incidental-index?date=` (wskaźnik pkt 21 z księgi). Odczyt `ViewDocuments`, zapis `EditDocuments` + CSRF.
Zamknięty okres PIT (miesiąc daty spisu — starej i nowej) wstrzymuje zapis, zmianę i usunięcie (409 `period_closed`).
Audyt `audit.DocumentChanges` (RecordType `KpirInventory`, stan spisu z pozycjami przed/po).

**Ekran:** DOKUMENTY → „Księga przychodów i rozchodów”, widok „Spisy z natury” (tabela `KpirInventories`: data,
okazja, właściciel, liczba pozycji, wartości) — „Nowy spis z natury” (data 31.12 roku okresu, okazja „na koniec roku”,
właściciel z danych firmy — kontrahent 0 — na dzień spisu, do poprawienia), „Otwórz spis” (Enter), „Usuń spis”
z potwierdzeniem drugim kliknięciem. Formularz spisu: nagłówek i tabela pozycji `KpirInventoryItems` z edycją
w komórkach (rodzaj — wybór z listy), „Dodaj pozycję” (za bieżącą), „Usuń pozycję”, „Zapisz spis” (cały spis),
„Wskaźnik kosztów ubocznych”, „Drukuj spis (HTML)” — arkusz do podpisu w `Dokumenty\[Firma]\Raporty\Spisy z natury`
(od 2026-12-14 według szablonu instalacji — [ADR-083](ADR-083-szablony-wydrukow.md)), „Zamknij spis” (z pytaniem o porzucenie zmian). Pod tabelą: liczba pozycji, wartości,
klauzula i braki. Widok „Księga” pokazuje pod sumami spis na początek roku (1.01, a bez niego 31.12 roku poprzedniego
— `KpirInventoryRules.Opening`) i na koniec roku.

**Poprawka przy okazji:** tabele księgi, dokumentów do ujęcia i składek ZUS nie były podłączone do sortowania
i autofiltru w oknie (`WireTable` w `MainWindow`) — podłączono je razem z tabelami spisu.

**Później:** dochód roczny z różnicy remanentów (etap 3 — zaliczki i zeznanie, objaśnienia pkt 22–24), podwyższanie
cen o wskaźnik kosztów ubocznych na żądanie użytkownika, import i wklejanie pozycji (np. z arkusza), import spisów ze
starego VATowca (ADR-080).

## 9. Procent kosztu w kategorii księgowej (2026-12-24)

Polecenie właściciela 2026-12-24: „Brakuje odpowiednika kolumny %PODATKU ze starego VATowca. […] Należy uwzględnić m.in. przypadek
paliwa do samochodu osobowego.” Wdrożone 2026-12-24.

**Źródło:** ustawa o PIT, t.j. Dz.U. 2025 poz. 163 (tekst z api.sejm.gov.pl, odczyt 2026-12-24), art. 23:

- ust. 1 pkt 46a — nie jest kosztem 25% wydatków na używanie samochodu osobowego używanego w działalności także do innych celów,
  czyli kosztem jest 75%;
- ust. 1 pkt 46 — wydatki na używanie własnego samochodu osobowego spoza majątku firmy (i składki na jego ubezpieczenie) są kosztem w 20%;
- ust. 5a — wydatki z pkt 46 i 46a obejmują także VAT, którego nie można odliczyć.

**Rozwiązanie:** słownik „Kategorie księgowe” ma pole „Koszt podatkowy %” (`CostPercent`, więcej niż 0, najwyżej 100, tylko przy polu
kosztu). `KpirEntryCalculator` liczy wydatek kategorii jak dotąd (netto + nieodliczony VAT), a potem bierze z niego procent i zaokrągla
raz do groszy. Przykład: paliwo 200,00 + VAT 46,00, rejestr „Samochód” odlicza 23,00 → wydatek 223,00, koszt 75% = 167,25;
o pozostałych 55,75 informuje propozycja. Procent dotyczy też kolumny B+R i korekt.

- Gotowe kategorie: `AUTO-75` (samochód firmowy używany także prywatnie) i `AUTO-20` (samochód prywatny). Samochód używany wyłącznie
  w firmie (ewidencja przebiegu dla VAT, art. 23 ust. 5f–5g) — zwykła kategoria kosztu.
- Program nie zgaduje, czy zakup dotyczy samochodu: kategorię wybiera użytkownik albo podpowiada ją kartoteka towarów i usług
  (kategoria księgowa przy zakupie, ADR-092 §4.7).
- Inny procent, np. raty leasingu ponad limit z ust. 1 pkt 47a, to własna kategoria użytkownika z proporcją z dokładnością do 0,0001.
- Zmiana procentu nie zmienia zapisanych wpisów księgi. Kategorii z procentem nie można użyć do odpisów amortyzacyjnych — ich limity
  liczy karta środka (ADR-087).
- Import ze starego programu przenosi gotowe kwoty księgi (po jego procencie), więc procentu nie liczy drugi raz (ADR-080 §10.5).

## 10. Zapis zgodny z tym, co widział użytkownik (2026-12-24)

- Propozycja podaje stan nieodliczonego VAT (`VatState`), a zapis go porównuje. Zmiana ewidencji VAT w międzyczasie daje 409
  `kpir_vat_changed`. Zapis bierze blokady `VatRegister` → `Kpir`.
- Zapis propozycji bez `VatState` serwer odrzuca. Bez niego przyjmuje tylko wpis ręczny (`KpirEntryKinds.Manual`), który nie powstaje
  z propozycji. Stan VAT należy do treści żądania przy ponowieniu.
- Wpis zbiorczy podaje dokładnie jedną wersję każdego dokumentu z listy (`PendingDocumentSeen.Of`); dokument bez niej jest pominięty. Dokument zmieniony po jej wczytaniu jest pominięty
  z opisem, a reszta się zapisuje.
- „Odznacz” na liście „Dokumenty do ujęcia” obejmuje także wiersze ukryte przez filtr.

## 11. Zestawienie sum pod księgą (polecenie właściciela 2026-12-29)

Tekst z sumami pod tabelą księgi zastępuje zestawienie liczbowe `AmountSummary`:

- Dwa wiersze: wybrany okres i „Od początku roku” (dymek podaje ostatni miesiąc). Kolumny jak we wzorze księgi, w trzech grupach: przychody z sumą, zakup towarów
  z kosztami ubocznymi, wydatki z sumą. Kolumna wolna i koszty B+R pojawiają się tylko wtedy, gdy mają kwotę w okresie albo od początku roku.
- Kwoty pochodzą wprost z `KpirTotals` (`Month`, `YearToDate`) odpowiedzi serwera; klient niczego nie dodaje ani nie zaokrągla. Obejmują wszystkie wpisy
  okresu, także ukryte przez filtr kolumny — mówi o tym dymek. Numer kolumny księgi podaje dymek nagłówka, ten sam co w tabeli.
- W węższym oknie całe grupy przechodzą do następnej linii z powtórzonym opisem wierszy. Kwot program nie ucina i nie przewija.
- Spis z natury na początek i koniec roku jest osobną linią pod zestawieniem, a ostrzeżenia (np. nieustalona forma opodatkowania) zostają nad nim.
- Zasady liczenia księgi się nie zmieniły.
