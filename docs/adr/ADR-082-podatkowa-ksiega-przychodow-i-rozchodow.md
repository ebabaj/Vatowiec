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
  etap 4); tylko stawki z katalogu `IncomeTaxRules.LumpSumRates`.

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

## 4. „Do księgi” — propozycja z dokumentu

Propozycja niczego nie zapisuje; zapis po zatwierdzeniu przez użytkownika, który może zmienić kwoty, miesiąc i opis.
Wyliczenie wyłącznie w `KpirEntryCalculator` (Core.Application, bez EF):

1. Pozycje dokumentu grupowane według pola kategorii (`KpirField`). Pozycja bez kategorii — uwaga wstrzymująca
   („przypisz kategorię”); kategoria bez pola KPiR — pominięta z informacją (np. NKUP). Pozycje „stan przed korektą”
   ze znakiem minus.
2. Kwota pozycji: przychód — netto. Koszt — netto plus **nieodliczony VAT**: status VAT `Exempt` (ADR-081) → brutto;
   `Active` → netto + (VAT pozycji − VAT odliczony), gdzie VAT odliczony to suma VAT naliczonego z wierszy ewidencji
   VAT zakupu tego dokumentu (pola VAT naliczonego `K_41` i `K_43`, wiersze zwykłe i korekty) rozdzielona na pozycje
   proporcjonalnie do VAT;
   dokument zakupu z VAT bez wierszy ewidencji VAT przy statusie `Active` albo bez ustalonego statusu — uwaga
   wstrzymująca („najpierw ewidencja VAT albo wpisz kwoty ręcznie”). Program nie zgaduje prawa do odliczenia.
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
4. Później (osobne kroki tego etapu): spis z natury (remanent), wydruk księgi w układzie wzoru.

## 7. Poza zakresem

Zaliczki (etap 3), ewidencja przychodów (etap 4), środki trwałe (etap 5), JPK_PKPIR (etap 6), automatyczne kursy
z art. 11a, metoda kasowa, rozliczenie kosztów ubocznych zakupu w remanencie (objaśnienia pkt 21).
