# ADR-057: wspólne tabele — wygląd, autofiltr, sortowanie, przewijanie i edycja w komórkach

Data: 2026-12-05. **Status: PRZYJĘTY przez właściciela (decyzje z 2026-12-05), wdrażany
krokami.** Źródło: [docs/ui-poprawki-2026-12.md](../ui-poprawki-2026-12.md), punkt 4.

**Zmiana 2026-12-23 ([ADR-092](ADR-092-uklad-lista-i-szczegoly.md) §3.5):** Enter przechodzi wiersz niżej jak w Excelu; rekord otwiera Ctrl+O
albo przycisk.

Zmienia: ADR-042 (zębatka konfiguracji kolumn, strony 25/50/100/200, wiersze zawijające tekst),
ADR-017 (każda równoległa zmiana rekordu = konflikt) w zakresie edycji w komórce,
ADR-021/025 (obowiązkowe potwierdzenie każdego ostrzeżenia przez `WarningHash`) w zakresie
edycji w komórce. Prawo `AcceptWarnings` zostaje.

## 1. Decyzje właściciela

1. **Jeden spójny wygląd i zachowanie wszystkich tabel** programu. Wzorem wyglądu są tabele
   z projektu KsiegaSpedycyjna (WPF); przenosimy wygląd, nie kod. Funkcje tylko te, które
   wynikają z decyzji poniżej.
2. **Panel operacji (Nowy, Edytuj, Pokaż, …) zostaje po prawej stronie.**
3. **Nagłówek:** prawy przycisk — widoczność kolumn; lejek autofiltru; znacznik sortowania.
4. **Wiersze:** równa wysokość — dwa wiersze tekstu; dłuższe dane ucinane, dymek z pełną
   treścią **tylko wtedy**, gdy dane się nie mieszczą.
   **Zmienione przez ADR-061 (2026-12-05, decyzja właściciela):** wiersz i nagłówek w jednej linii (wiersz 28 px,
   nagłówek 34 px), siatka na pełną wysokość wiersza.
5. **Suwak powiększania/pomniejszania** widoku tabeli — ważny i potrzebny.
6. **Bez stron:** jedna tabela, kolejne wiersze doczytywane przy przewijaniu.
7. **Dokumenty i Faktury z KSeF dzielone na miesiące** (tysiące dokumentów miesięcznie
   w dużej firmie): wybór miesiąca „◀ grudzień 2026 ▶”, przełącznik daty wystawienia /
   operacji gospodarczej / wpływu (zapamiętany dla użytkownika), opcjonalnie zakres miesięcy.
   Brak daty operacji → data wystawienia; datę wpływu liczy ADR-092 §11.25. Dokumenty bez wybranej daty — zawsze na górze.
   Kartoteki i słowniki bez podziału.
8. **Autofiltr jak w Excelu:** lista wartości z liczbą wystąpień i polem szukania, „(puste)”;
   dla dat i kwot zakres od–do. Filtruje serwer.
9. **Edycja bezpośrednio w komórce**, zapis **po każdej komórce** w tle; znacznik stanu.
10. **Tylko do odczytu:** kursy NBP, faktury z KSeF (oryginały), historie zmian i audyt,
    listy operacji (kopie, importy).
11. **Równoczesna praca:** bez blokowania rekordu; konflikt na poziomie pola — inne pole
    zmienione przez kogoś innego nie blokuje zapisu; to samo pole → okno porównania
    (Pole / Przed zmianą / Moja / Serwer, kto i kiedy) i świadomy wybór.
12. **Ostrzeżenia („Użytkownik ma zawsze rację”):** z prawem `AcceptWarnings` wartość
    z ostrzeżeniem zapisuje się od razu, bez okienka; komórka ma znacznik (trójkącik),
    dymek z treścią; ostrzeżenie w historii zmian. Bez prawa — zapis odrzucony, wartość
    zostaje w komórce z błędem.
13. **Nie przejmujemy** z KsiegaSpedycyjna: odświeżania w tle, tworzenia wierszy przez
    wklejanie poza koniec tabeli, lokalnych kopii niezapisanych zmian.

## 2. Rozwiązanie

### 2.1 Kontrolka `ConfigurableTable` (Avalonia, bez pakietu DataGrid)

Rozbudowujemy istniejącą kontrolkę zamiast dodawać zależność. Wygląd według wzoru (od 2026-12-23 zmieniony w ADR-092 §3.6):
nagłówek półgruby na jasnoniebieskim tle, nazwa do 2 wierszy z wielokropkiem, naprzemienne
tło wierszy, delikatne linie siatki, zaznaczenie na niebiesko. Wiersz ma stałą wysokość
dwóch wierszy tekstu; komórka ucina tekst wielokropkiem, a dymek pojawia się tylko po
wykryciu ucięcia (pomiar tekstu). Zębatka znika — kolumny ustawia menu prawego przycisku
nagłówka („Kolumny”, „Autofiltr”, „Usuń wszystkie filtry”, „Ustawienia widoku…” dla
zapisu widoku domyślnego instalacji z ADR-042). Kliknięcie nagłówka sortuje (▲/▼, Shift —
kolejne kolumny z numerem). Suwak 60–150% skaluje tabelę, zapamiętany dla użytkownika.

### 2.2 Zapytanie tabeli po stronie serwera

Wspólny kontrakt `TableQuery` (SharedContracts): sortowanie (lista kolumn i kierunków),
filtry kolumn (zaznaczone wartości, „(puste)”, zakres od–do), wyszukiwanie, `Offset`/`Limit`
dla doczytywania i — dla dokumentów — okres. Osobne żądanie zwraca **listę wartości kolumny**
z liczbą wystąpień, liczoną z pozostałymi filtrami. Serwer mapuje identyfikatory kolumn
z `TableCatalog` na wyrażenia LINQ (jak `ContractorTableQuery`), więc nieznana kolumna
jest odrzucana, a wartości filtrów są parametrami SQL. Tekst sortujemy kolacją bazy
(polską), daty puste — na końcu.

### 2.3 Zapis komórki i konflikt pola

Zapis jednej komórki: `PATCH …/{id}/fields` z polem, nową wartością, **wartością, którą
użytkownik widział przed zmianą**, wersją wiersza i kluczem operacji. Serwer:
- wersja zgodna → zapis;
- wersja inna, ale bieżąca wartość pola równa „widzianej” → zapis (ktoś zmienił inne pole);
- bieżąca wartość pola inna → 409 z wartością serwera, autorem i czasem ostatniej zmiany
  (z audytu). Klient pokazuje okno porównania; „Zapisz moją” ponawia zapis z wartością
  serwera jako „widzianą” — świadoma decyzja, normalny wpis audytu.
Zapis idzie przez te same reguły domeny, uprawnienia, CSRF, audyt i idempotencję co
formularz. Ostrzeżenia liczy serwer; z `AcceptWarnings` zapis przechodzi i audyt dostaje
`WarningJson`, bez `WarningHash` z klienta.

## 3. Kroki wdrożenia (osobne commity)

1. Wygląd i nagłówek wspólnej tabeli, suwak, stała wysokość wiersza z dymkiem przy ucięciu;
   menu prawego przycisku zamiast zębatki (kontrahenci, waluty, kursy).
2. Sortowanie po stronie serwera i doczytywanie przy przewijaniu zamiast stron.
3. Autofiltr (lista wartości, zakresy) po stronie serwera.
4. Edycja w komórkach kartoteki kontrahentów z zapisem pola, konfliktem pola i ostrzeżeniami.
5. Dokumenty i Faktury z KSeF na wspólnej tabeli z podziałem na miesiące.
6. Pozostałe listy (słowniki, towary, waluty, użytkownicy, importy) na wspólnej tabeli.

Każdy krok dopisuje tu sekcję „Wdrożono” z testami.

## 4. Wdrożono

### Krok 1 (2026-12-05) — wygląd, menu nagłówka, suwak

- `TableStyles.axaml`: kolory według wzoru (nagłówek `#EAF0F7`/tekst `#304966`, wiersze
  białe i co drugi `#F8FAFD`, linie `#E8EEF5`/`#EDF1F6`, zaznaczenie `#D8EAFE`, najechanie
  `#EEF4FB`); zwykłe listy w `tableSection` dostały ten sam nagłówek.
- `TableCells`: każda komórka to ramka z linią kolumny i tekstem z wielokropkiem; tekst do
  2 wierszy, liczby, daty i znaczniki w 1 wierszu, liczby do prawej. `TrimmedTextToolTip`
  ustawia dymek przy najechaniu tylko wtedy, gdy pomiar pokazuje ucięcie.
- `ConfigurableTable`: wiersz ma stałą wysokość 50 (dwa wiersze tekstu); zębatka usunięta;
  prawy przycisk na nagłówku otwiera menu „Kolumny” (pola wyboru, zmiana zapisuje widok od
  razu przez istniejącą kolejkę zapisu widoku; ostatniej widocznej kolumny i kolumn
  `CanHide=false` nie da się ukryć) oraz „Ustawienia widoku…” (dotychczasowy panel kolumn
  i widok domyślny instalacji z ADR-042). Suwak 60–150% co 5% z przyciskami −/+ i powrotem
  do 100% skaluje nagłówek i wiersze razem (`LayoutTransformControl`).
- Powiększenie jest jedno dla wszystkich tabel i zapamiętane lokalnie dla pary adres API/login
  (`LoginProfilePreferences.TableZoom`, plik preferencji bez sekretów; nieprawidłowa wartość
  w pliku jest odrzucana jak inne błędy pliku).
- Pozycje menu „Autofiltr” i „Usuń wszystkie filtry” oraz sortowanie kliknięciem — w krokach
  2–3. Stronicowanie zostaje do kroku 2.

Testy: `TableLayoutTests` (widoczność z menu nagłówka, normalizacja i zapamiętanie
powiększenia), `LoginStorageTests` (pole `tableZoom`, odrzucenie złej wartości); natywne
testy Avalonia (`VATOWIEC_REAL_UI=1`, każda klasa osobno) przepisane na menu nagłówka
zamiast zębatki: `TableAppearanceUiTests` (kolory, wysokość wiersza, wielokropek, menu
kolumn i blokada ostatniej kolumny), `WorkspaceLayoutUiTests`, `ColumnLayoutUiTests`,
`WorkspaceUiTests` — wszystkie siedem klas natywnych zaliczonych. Sprawdzenie, że każda
lista rekordów jest we wspólnej tabeli, wróci w kroku 6.

### Krok 2 (2026-12-05) — sortowanie nagłówkiem, doczytywanie przy przewijaniu

- Kontrakt `TableSort(Column, Descending)` i `TableSorts` (SharedContracts): kliknięcie nagłówka
  rosnąco → malejąco → bez sortowania; Shift dodaje kolejny poziom (najwyżej 3) albo zmienia
  jego kierunek. Znacznik w nagłówku ▲/▼, przy kilku poziomach z numerem (▲1, ▼2). Kliknięcie
  bez przeciągnięcia rozpoznaje `TableHeaderGestures` — przeciąganie nadal zmienia kolejność,
  krawędź szerokość.
- Serwer: `TableSorting.Apply` (Core.Infrastructure) buduje `ORDER BY` z mapy kolumn tabeli
  (`ContractorTableQuery.SortKey`, `ExchangeRateTableQuery.SortKey`); puste wartości (NULL i
  pusty tekst) zawsze na końcu, na końcu klucz `Id`, więc kolejne porcje są stabilne. Tekst
  według kolacji bazy (polskiej). Kolumna spoza katalogu, bez prawa (PESEL) albo powtórzona →
  400 `table_sort_invalid`. Kontrahenci: pole `Sort` w `ContractorSearchRequest`; kursy:
  parametr `sort=EffectiveDate:desc,CurrencyCode` (bez sortowania — dotychczasowa kolejność po
  dacie publikacji). Limit porcji kursów podniesiony do 201.
- Waluty firmy (pełny słownik w pamięci) sortuje klient tą samą regułą (`SortLocally`).
- Strony zniknęły: kontrahenci i kursy mają jedną listę (`ObservableCollection`), porcje po
  100 wierszy (`TableChunk`); `ConfigurableTable.MoreRowsRequested` zgłasza zbliżenie do końca
  (5 wierszy przed końcem), model dopisuje kolejną porcję bez utraty pozycji i zaznaczenia.
  Zmiana filtra, kolumn albo sortowania wczytuje listę od początku. Status: „Wczytano N pozycji
  — kolejne po przewinięciu”.
- Sortowanie pamiętamy na czas pracy z firmą (zmiana firmy je czyści), nie w widoku tabeli.
  `PageSize` w zapisanym widoku tabeli zostaje w API dla zgodności, program go nie używa;
  zniknął wybór „Na stronie” i pole „Najnowsze najpierw” przy kursach (zastępuje je nagłówek).

Testy: `TableViewTests` (reguły kliknięć, parsowanie, uprawnienia, tłumaczenie każdej kolumny na
SQL z kluczem `Id` na końcu, puste na końcu, sortowanie w pamięci po polsku, model: sortowanie
wysyłane do serwera, zachowane przy filtrze, czyszczone przy zmianie firmy, porcje),
`ContractorDesktopTests` (doczytanie porcji z zachowaniem zaznaczenia, filtr od początku);
SQL (`VATOWIEC_PRESERVED_VAT_SQL=1`, transakcje wycofywane): `TableSortingSqlTests` (każda kolumna
kontrahentów i kursów, polska kolacja, NULL na końcu, porcje = całość), `StandardIdentifierSqlTests`
(400 dla PESEL bez prawa i nieznanej kolumny przez HTTP); natywne: `TableAppearanceUiTests`
(kliknięcie nagłówka ▲/▼, przewinięcie do końca doczytuje drugą porcję) i pozostałe sześć klas.

### Krok 3 (2026-12-05) — autofiltr kolumn po stronie serwera

- Kontrakt `TableFilter(Column, Values, Empty, From, To)` i `TableFilters` (SharedContracts):
  zaznaczone wartości w postaci kanonicznej (tekst, `true`/`false`, data `rrrr-mm-dd`, liczba
  z kropką), „(puste)” (NULL i pusty tekst razem) oraz zakres od–do dla dat i liczb. Data
  z godziną (np. „Utworzono”) ma tylko zakres; „do” obejmuje cały dzień. Najwyżej 1000
  wartości w filtrze, jeden filtr na kolumnę; `ToString` nie pokazuje wartości.
- Serwer: `TableFiltering.Apply` dokłada warunki `WHERE` z tej samej mapy kolumn co sortowanie
  (`ContractorTableQuery.SortKey`, `ExchangeRateTableQuery.SortKey`); wartości są parametrami
  SQL (pole obiektu w wyrażeniu, nigdy stała w tekście polecenia). `TableFiltering.Values`
  zwraca listę wartości kolumny z liczbą wierszy (`GROUP BY` w SQL, najwyżej 1000, „(puste)”
  na końcu), liczoną z pozostałymi filtrami i wyszukiwaniem — bez filtra samej kolumny.
  Kolumna spoza katalogu, bez prawa (PESEL) albo zły format → 400 `table_filter_invalid`.
- API: kontrahenci — pole `Filters` w `ContractorSearchRequest` i `POST
  /contractors/column-values` (CSRF, jak wyszukiwanie: numery nie trafiają do adresu);
  kursy NBP (dane publiczne) — parametr `filters` (JSON) w `GET /exchange-rates` i
  `GET /exchange-rates/column-values`. Ogólny kontrakt `TableQuery` z pkt 2.2 nie powstał:
  pola dołożono do istniejących zapytań; wspólny kształt wróci przy dokumentach (krok 5).
- Klient: w nagłówku każdej kolumny lejek (podświetlony przy aktywnym filtrze); okienko
  `TableFilterFlyout` jak w arkuszu — pola „od/do” (dd.mm.rrrr albo liczba z przecinkiem),
  wyszukiwanie w wartościach (z opóźnieniem 300 ms, po stronie serwera), „(Zaznacz wszystko)”,
  wartości z liczbami, „Zastosuj”/„Wyczyść filtr”/„Anuluj”. Przy aktywnym wyszukiwaniu filtr
  obejmuje tylko zaznaczone wartości z listy. Menu prawego przycisku nagłówka ma „Usuń
  wszystkie filtry”. Waluty firmy filtruje klient tą samą regułą (`TableFilters.Matches`).
- Filtry pamiętamy na czas pracy z firmą (jak sortowanie). Filtr ukrytej kolumny czeka —
  nie działa, dopóki kolumna nie wróci. Zmiana filtra wczytuje listę od początku; status
  kontrahentów pokazuje liczbę aktywnych filtrów kolumn.

Testy: `TableFilterTests` (walidacja i uprawnienia, postać kanoniczna, każda kolumna kontrahentów
i kursów tłumaczona na SQL z parametrami — wartość nie występuje w tekście polecenia, model:
filtr wysyłany do serwera i czyszczony, lista wartości bez filtra własnej kolumny, waluty
filtrowane lokalnie); SQL (`VATOWIEC_PRESERVED_VAT_SQL=1`, transakcje wycofywane):
`TableSortingSqlTests` (wartości, „(puste)”, zakres dat, liczby wierszy, wyszukiwanie, filtry
kursów), `StandardIdentifierSqlTests` (filtr i lista wartości PESEL tylko z prawem, zły filtr →
400 przez HTTP); natywne: `TableAppearanceUiTests` (lejek → okienko z wartościami i liczbami,
odznaczenie wartości i „Zastosuj” wysyła filtr, lejek podświetlony, „Usuń wszystkie filtry”
z menu nagłówka) i pozostałe sześć klas. Zestaw jak w CI: 710 zaliczonych, 0 błędów,
170 pominiętych (SQL, natywne okno, LocalDB).

### Krok 4 (2026-12-05) — edycja w komórkach kartoteki kontrahentów

- Kontrakt `ContractorFieldWriteRequest(Field, Value, Seen, RowVersion)` i `ContractorFields`
  (SharedContracts). Edytowalne w komórce są pola samego kontrahenta: kod, nazwa, NIP, kraj,
  status, VAT UE, REGON, KRS, BDO, PESEL (tylko z prawem `ManageContractorPesel`) i IDWew.
  Adresy (historia od daty), kontrahent nadrzędny i daty zostają w formularzu.
- API: `PATCH /contractors/{id}/fields` (prawa `ViewContractors`+`EditContractors`, CSRF).
  Logika w usłudze `ContractorFieldWriter` (Core.Infrastructure, zgodnie z ADR-046); endpoint
  tylko tłumaczy wynik na HTTP. Ta sama blokada `ContractorHierarchy`, walidacja, normalizacja
  identyfikatorów (`IdentifierChecks`), audyt `audit.ContractorChanges` (SnapshotVersion 3,
  migawka wspólna z formularzem — `ContractorSnapshots`) co zapis formularza. Zmienia się
  wyłącznie edytowane pole; inne identyfikatory zostają w zapisanej postaci.
- Konflikt na poziomie pola (pkt 2.3): inna wersja wiersza nie blokuje zapisu, jeśli bieżąca
  wartość pola jest równa wartości widzianej (`Seen`). Inaczej 409 `contractor_field_conflict`
  z wartością serwera oraz autorem i czasem ostatniej zmiany tego pola (z audytu, bez wartości).
- Idempotencja bez trwałego klucza operacji (odstępstwo od pkt 2.3): zapis wartości równej
  bieżącej nic nie zmienia i nie dodaje audytu, więc ponowienie po utracie odpowiedzi jest
  bezpieczne. Klucz operacji zostaje dla tworzenia rekordów.
- Ostrzeżenia (decyzja 12): liczy serwer, tylko te wywołane zmianą — problem edytowanego pola
  (zła suma/format, duplikat NIP/VAT UE/IDWew) oraz nowe problemy innych pól (np. po zmianie
  kraju). Zapisane wcześniej ostrzeżenia nie blokują edycji innego pola. Z `AcceptWarnings`
  zapis od razu, odpowiedź zawiera treść ostrzeżenia, audyt — `WarningJson` z polem `cell`;
  bez prawa 422 `field_warning_denied` i nic się nie zapisuje.
- Klient: podwójne kliknięcie edytowalnej komórki otwiera edytor w komórce (status — lista
  Aktywny/Nieaktywny); Enter, Tab, strzałka w górę/dół albo wyjście z pola zapisuje, Esc
  anuluje. Szczegóły kontrahenta otwiera Enter na wierszu albo „Pokaż” (podwójne kliknięcie
  komórki nieedytowalnej — jak dotąd). Stan komórki: zapis w toku (kursywa), błąd (czerwona
  ramka, wartość użytkownika zostaje, komunikat w dymku), ostrzeżenie (trójkącik ⚠ z treścią).
  Znaczniki trwają do ponownego wczytania listy; ostrzeżenie zostaje w historii zmian.
  Konflikt pokazuje panel porównania nad tabelą (Pole / Przed zmianą / Moja / Serwer z autorem
  i czasem) z wyborem „Zapisz moją” (ponowny zapis z wartością serwera jako widzianą —
  świadoma decyzja, zwykły wpis audytu) albo „Zostaw z serwera”.
- Przy okazji: test `DataPort_DesktopSettingsAndSelectiveImportUseNormalAtomicAudit` otwiera
  ekran kontrahentów przez `NavigateContractors` (po ADR-056 firma otwiera się na pulpicie).

Testy: `TableCellEditTests` (kontrakt pola, model: zapis z zachowaniem adresu i znacznikiem
ostrzeżenia, ta sama wartość bez wywołania API, błąd zostawia wartość w komórce, konflikt i oba
wybory, kolumny edytowalne wg praw); SQL (`VATOWIEC_PRESERVED_VAT_SQL=1`, transakcje wycofywane):
`ContractorFieldSqlTests` (stary błędny NIP nie blokuje zmiany nazwy, duplikat NIP z prawem i bez,
normalizacja, audyt z `cell`, pola nieedytowalne, PESEL bez prawa, zajęty kod),
`StandardIdentifierSqlTests` (PATCH przez HTTP: brak prawa edycji, PESEL, pole spoza listy,
konflikt tylko na tym samym polu z autorem, ponowienie bez audytu, ostrzeżenie z prawem i bez,
PESEL zachowany przy zmianie innego pola); natywne: `TableAppearanceUiTests` (podwójne
kliknięcie → edytor z fokusem, Enter zapisuje, trójkącik z dymkiem, Esc bez zapisu, odrzucona
wartość w czerwonej ramce), `WorkspaceUiTests` (podwójne kliknięcie edytuje, Enter otwiera
szczegóły) i pozostałe pięć klas. Pełny runner `DatabaseTools test`: 158/158, 0 pominiętych.
Zestaw jak w CI: 713 zaliczonych, 0 błędów, 171 pominiętych (SQL, natywne okno, LocalDB).

### Krok 5 (2026-12-05) — DOKUMENTY i Faktury z KSeF na wspólnej tabeli z podziałem na miesiące

- Katalog tabel (`TableCatalog`): `Documents` (rodzaj, numer, nr ewidencyjny, daty wystawienia,
  operacji i otrzymania, kontrahent, kwota ogółem, waluta, numer KSeF, opis) i `KsefInvoices`
  (numer faktury, rodzaj, data wystawienia, wpływ do KSeF, NIP i nazwa sprzedawcy, identyfikator
  i nazwa nabywcy, netto, VAT, brutto, waluta, „W dokumentach”, numer KSeF). Obie z prawem
  `ViewDocuments`; widok kolumn, szerokości i kolejność zapisuje się jak w innych tabelach.
- Okres listy: kontrakt `TablePeriod(DateKind, From, To)` z miesiącami `RRRRMM` (`TablePeriods`,
  SharedContracts; zakres najwyżej 120 miesięcy). Data podziału: wystawienia, operacji (brak →
  data wystawienia) albo otrzymania. Dokumenty bez wybranej daty są w każdym miesiącu, zawsze na
  górze — także przy sortowaniu użytkownika (klucz wiodący przed sortowaniem w `TableSorting.Apply`).
  Bez sortowania użytkownika lista idzie rosnąco po dacie podziału.
- Faktury z KSeF: metadane nie mają daty operacji, więc ekran oferuje datę wystawienia albo wpływu
  do KSeF; wpływ dzielimy według czasu polskiego (`KsefSync.Start`, Europe/Warsaw). Serwer przyjmuje
  także „operacji” i traktuje ją jak datę wystawienia.
- Serwer: `DocumentTableQuery` i `KsefTableQuery` (Core.Infrastructure) budują wiersze, klucze
  sortowania/filtru kolumn i okres; endpointy `POST /documents/search` (rozszerzony o `Period`,
  `Sort`, `Filters`; bez okresu i sortowania zachowuje dotychczasowy porządek), `POST
  /documents/column-values`, `POST /ksef/invoices/search` i `POST /ksef/invoices/column-values`
  — wszystkie z CSRF, porcja najwyżej 201 wierszy, złe kryteria → 400 (`document_search_invalid`,
  `ksef_search_invalid`). Kontrahent dokumentu (nabywca sprzedaży, sprzedawca zakupu) — nazwa na
  dzień wystawienia (ADR-050) — jest sortowalny i filtrowalny po stronie SQL. Stary
  `GET /ksef/invoices?period=` zostaje dla zgodności; klient go nie używa.
- Klient: nad tabelą pasek okresu `TablePeriodBar` („◀ grudzień 2026 ▶”, „zakres do” z drugim
  miesiącem, „według:” z rodzajem daty). Rodzaj daty jest zapamiętany w lokalnych preferencjach
  dla adresu API i loginu, osobno dla dokumentów i KSeF (`DocumentDateKind`, `KsefDateKind`);
  domyślnie data wystawienia. Zmiana okresu, daty, sortowania lub filtru czyta listę od początku;
  przewinięcie doczytuje kolejne 100 wierszy (zniknęły przyciski „Poprzednie/Następne”).
  Dotychczasowe pola nad listą dokumentów (tekst, kierunek, rodzaj) działają dalej razem z
  autofiltrem. Dokument otwiera podwójne kliknięcie, Enter albo „Otwórz”.
- Skrzynka KSeF: wiersz tabeli ma pole zaznaczenia do „Sprawdź (podgląd)” / „Dodaj do dokumentów”;
  „Zaznacz brakujące w dokumentach” obejmuje wczytane wiersze. „Oryginał XML” działa na wierszu
  wskazanym w tabeli. Wybór „Koszty / Sprzedaż” czyta listę od razu.
- Zmiana widoczności kolumny, na której jest filtr (menu nagłówka albo okno ustawień widoku),
  czyta listę od nowa — filtr ukrytej kolumny czeka, aż kolumna wróci.

Testy: SQL (`VATOWIEC_PRESERVED_VAT_SQL=1`, transakcje wycofywane): `DocumentTableSqlTests`
(miesiąc wg każdej daty, dokument bez daty na górze w każdym miesiącu i przy sortowaniu, zakres
miesięcy, filtr kontrahenta i kwoty, sortowanie i lista wartości każdej kolumny, odrzucenie złego
okresu/kolumny; skrzynka KSeF — wpływ wg czasu polskiego na przełomie miesiąca, kwoty, „W
dokumentach”), `DocumentApiSqlTests` i `KsefApiSqlTests` (nowe endpointy przez HTTP: okres, lista
wartości, 400); model: `DocumentDesktopTests` (porcje 100 + doczytanie, zakres i data operacji,
sortowanie i filtr nagłówka, lista wartości bez filtra własnej kolumny, rodzaj daty zapamiętany
po ponownym zalogowaniu), `KsefScreenTests` (bieżący miesiąc, poprzedni miesiąc, data wpływu,
sprzedaż, sortowanie, filtr, XML wskazanego wiersza), `LoginStorageTests` (nowe pola preferencji
i odrzucenie nieznanego rodzaju daty); natywne: `DocumentUiTests` (nagłówek z kolumnami katalogu,
komórki, etykieta miesiąca, skrzynka KSeF z polami zaznaczenia; zrzuty `documents-list.png`,
`ksef-list.png`) i pozostałe sześć klas natywnych. Pełny runner `DatabaseTools test`: 160/160,
0 pominiętych. Zestaw jak w CI: 714 zaliczonych, 0 błędów, 173 pominięte (SQL, natywne okno, LocalDB).

### Krok 6a (2026-12-05) — słowniki dokumentów i towary na wspólnej tabeli

- Każdy słownik z `DocumentDictionaries` ma tabelę `Dictionary.<nazwa>` w `TableCatalog` (kolumny
  z definicji słownika: tekst, liczba, kwota, tak/nie, wybór, wskazanie innego słownika); widok
  kolumn, szerokości i kolejność zapisują się osobno dla każdego słownika.
- Serwer: `DocumentDictionaryTableQuery` (Core.Infrastructure) buduje klucze kolumn z definicji:
  zwykła kolumna — właściwość encji, „wybór” — polska etykieta kodu (CASE w SQL, np. „Sprzedaż”),
  „wskazanie” — „symbol · nazwa” wpisu wskazanego (podzapytanie; kody o kolacji BIN2 sprowadzone do
  kolacji bazy). Tabela pokazuje te same etykiety, więc sortowanie i autofiltr działają po tym, co
  widać. Endpointy `POST /document-dictionaries/{nazwa}/search` i `/column-values` (CSRF, porcja
  ≤ 201, złe kryteria → 400 `dictionary_invalid`). Dotychczasowy `GET` zostaje (listy wyboru).
- Klient: ekran SŁOWNIKI / KARTOTEKI → Towary i usługi — wspólna tabela z nagłówkiem, autofiltrem
  i doczytywaniem po 100 wierszy (zamiast „pierwszych 1000”); pole „Filtr: kod lub nazwa” działa
  dalej. Formularz wpisu po prawej pojawia się dopiero przy „Nowy wpis”/„Otwórz” (podwójne
  kliknięcie, Enter). Wiersz o kolumnach z definicji podaje wartości komórek sam
  (`ITableRowValues`), bez właściwości o nazwach kolumn.
- Edycja w komórce słowników nie wchodzi w ten krok — wpis edytuje formularz (jak dotąd).

Testy: SQL (`VATOWIEC_PRESERVED_VAT_SQL=1`, transakcje wycofywane): `DocumentDictionaryTableSqlTests`
(towary: sortowanie i filtr po etykiecie grupy i rodzaju, lista wartości; każdy z 14 słowników
i każda kolumna — sortowanie w obu kierunkach i lista wartości), `DocumentApiSqlTests` (HTTP: filtr
etykiety kierunku, lista wartości, 400); model: `DocumentDesktopTests` (etykiety, porcje, sortowanie
i filtr nagłówka, osobny widok innego słownika); natywne: `DocumentUiTests` (tabela towarów
z etykietami; zrzut `dictionary-products.png`).

### Krok 6b (2026-12-05) — użytkownicy instalacji i importy JPK na wspólnej tabeli

- Dwie listy są krótkie i wczytywane w całości, więc sortują i filtrują się **w pamięci klienta**
  (tak jak słownik walut od kroku 1), według tych samych reguł co serwer: `TableFilters.Matches`
  i `Canonical`, puste na końcu także malejąco. Wspólny pomocnik: `LocalTable` (Desktop) —
  `Apply` (filtr + sortowanie) i `Values` (lista wartości z liczbą wierszy przy pozostałych
  filtrach; liczby uporządkowane po wartości). Data z godziną filtruje się po dniu czasu lokalnego,
  tak jak widać ją w tabeli.
- **Użytkownicy i uprawnienia** (`TableCatalog.Users`): login, administrator instalacji,
  zablokowane, wymagana zmiana hasła, usunięte, data i autor usunięcia. Lista bez stron: klient
  pobiera wszystkie konta pasujące do wyszukiwania porcjami po 50 (limit serwera bez zmian).
  Pole „Szukaj loginu” i „Pokaż usuniętych” zostają. Prawo odczytu tabeli to rola administratora
  instalacji — `TableViewEndpoints` sprawdza ją świeżo w bazie (`InstallationAdministration.IsAdministrator`)
  zamiast prawa firmy; sortowanie i autofiltr działają także bez otwartej firmy, a układ kolumn
  zapisuje się, gdy firma jest otwarta (widoki tabel są w ścieżce firmy), inaczej obowiązuje
  fabryczny.
- **Importy JPK** (`TableCatalog.VatImports`, prawo `ViewDocuments`): numer, okres (albo zakres
  dat JPK_FA), formularz, plik, data, użytkownik, liczby wierszy/dokumentów/kontrahentów, stan
  uzupełniania z GUS i „zastąpiony importem”. Serwer nadal zwraca ostatnie 100 importów.
  Pod tabelą — podsumowanie zaznaczonego importu ze stanem GUS; szczegóły problemów GUS po prawej
  bez zmian. Status pokazuje „Importy: 2 z 3”, gdy działa filtr.
- Krok 6 obejmuje listy wymienione w pkt 3. Waluty i kursy są na wspólnej tabeli od kroku 1.
  Listy operacji tylko do odczytu (kopie firmy, operacje firm, historia zmian użytkowników)
  zostają na razie w dotychczasowej postaci; przeniesienie ich na wspólną tabelę — osobnym krokiem,
  gdy będą zmieniane.

Testy: model — `UserAdministrationTests.UserList_LoadsEveryPageThenSortsAndFiltersInMemory`
(122 konta trzema porcjami, sortowanie, filtr „zablokowane”, lista wartości bez zapytań),
`VatImportDesktopTests.VatImports_SortAndFilterInMemory` (sortowanie z pustym plikiem na końcu,
filtr formularza i pustego GUS, status, podsumowanie), `TableFilterTests.LocalTable_…` (liczby na
liście wartości, data z godziną po dniu lokalnym, zakresy); HTTP (SQL, transakcja wycofywana):
`DocumentApiSqlTests` — widok `Users` 403 bez roli i 200 z rolą, `VatImports` dla prawa do
dokumentów; natywne: `InstallationSecurityUiTests`, `VatImportUiTests` (zrzut `vat-import-problems.png`).

### Doczytywanie z zakładką (2026-12-24)

Kolejna porcja zaczyna się od ostatniego wczytanego wiersza (`TableChunks`, wspólne dla wszystkich list). Gdy serwer podaje w tym
miejscu inny wiersz albo powtarza już wczytany, lista zmieniła się w trakcie wczytywania (`Shifted`) i nie zapisuje się jej do arkusza
(ADR-094). Powtórzony wiersz nie trafia na listę.
