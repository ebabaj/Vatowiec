# ADR-057: wspólne tabele — wygląd, autofiltr, sortowanie, przewijanie i edycja w komórkach

Data: 2026-12-05. **Status: PRZYJĘTY przez właściciela (decyzje z 2026-12-05), wdrażany
krokami.** Źródło: [docs/ui-poprawki-2026-12.md](../ui-poprawki-2026-12.md), punkt 4.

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
5. **Suwak powiększania/pomniejszania** widoku tabeli — ważny i potrzebny.
6. **Bez stron:** jedna tabela, kolejne wiersze doczytywane przy przewijaniu.
7. **Dokumenty i Faktury z KSeF dzielone na miesiące** (tysiące dokumentów miesięcznie
   w dużej firmie): wybór miesiąca „◀ grudzień 2026 ▶”, przełącznik daty wystawienia /
   operacji gospodarczej / wpływu (zapamiętany dla użytkownika), opcjonalnie zakres miesięcy.
   Brak daty operacji → data wystawienia. Dokumenty bez wybranej daty — zawsze na górze.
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

Rozbudowujemy istniejącą kontrolkę zamiast dodawać zależność. Wygląd według wzoru:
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
