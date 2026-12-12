# ADR-079: Standard ekranu roboczego, tabel i edycji danych w komórkach

Status: PRZYJĘTY (2026-12-12, polecenie właściciela „VATowiec — etap 4.1 i 4.2: standard interfejsu, tabele
i bezpośrednia edycja danych”) — wdrożony 2026-12-12 na trzech ekranach pilotażowych (§7).
Powiązane: [raport etapu 4.1–4.2](../stabilizacja-etap-4-1-2.md); ADR-042 (widoki tabel), ADR-046 (osobne modele
widoku), ADR-056 (pulpit, powrót), ADR-057 (wspólne tabele, zapis po komórce), ADR-059 (kolumna operacji karty),
ADR-060 i ADR-062 (edycja w komórkach kartoteki), ADR-061 (aktywna komórka, Enter = szczegóły).
Wzór: makieta właściciela `artifacts/facebook/New Screen.png` (ekran Dokumenty); pomocniczo
`02-kontrahenci-tabela.png` i `05-kursy-nbp.png` — bez kopiowania nieaktualnych danych ani funkcji, których nie ma.

## 1. Kontekst

Ekrany powstawały kolejno (ADR-042, 057–062) i każdy miał trochę inny układ: przyciski działań raz pod tabelą, raz
w kolumnie po prawej; suwak powiększenia przy każdej tabeli; okno kolumn zamykało się po każdej zmianie; edycja
w komórce była tylko tekstowa i tylko w kartotece kontrahentów, deklaracjach i ewidencji VAT. Właściciel ustalił
kryterium nadrzędne: **praca bezpośrednio na danych w tabelach — także w przyszłych modułach** — i trzy zasady
obowiązkowe dla każdego ekranu.

## 2. Zasady obowiązkowe (decyzja właściciela 2026-12-12)

1. **Główne operacje ekranu są w pionowej kolumnie po prawej.** Nie w treści, nie pod tabelą, nie zdublowane.
2. **Wszystkie tabele pozwalają edytować komórki** — w granicach charakteru danych, reguł i uprawnień. Tylko do
   odczytu zostają: dane wyliczane, identyfikatory techniczne, historia i audyt, oryginał z KSeF, UPO, kursy NBP.
3. **Konfiguracja tabel jest ustawieniem użytkownika** — zapamiętywana i odtwarzana (§5).

## 3. Szablon ekranu roboczego

- Kontrolka `WorkScreen` (`src/Desktop/WorkScreen.cs`, szablon `WorkScreenStyles.axaml`): tytuł po lewej, pasek
  wyszukiwania i filtrów (`Toolbar`), obszar roboczy (treść), kolumna operacji po prawej (`Operations`), komunikat pod
  obszarem (`Footer`, klasa `screenFooter`). Pasek stanu okna (użytkownik, firma, sesja) — wspólny w `MainWindow`.
- Wymiary w jednym miejscu: `WorkScreenMetrics` (szerokość kolumny operacji 180, odstępy, wysokość przycisku, rozmiar
  tytułu). Nie wpisuj tych liczb w AXAML ekranów.
- `OperationColumn` rysuje przyciski operacji (`WorkspaceOperation`: etykieta, polecenie, `AutomationId`, odstęp
  grupy, podpowiedź, `IsClose`) — równej szerokości, z zawijaniem tekstu. **„Zamknij” jest zawsze ostatni**
  (`OperationColumn.Ordered`). Kontrolka pochodna od `ItemsControl` ma `StyleKeyOverride` — bez niego Avalonia nie
  stosuje motywu i nic nie rysuje (błąd wykryty natywnym testem).
- Te same przyciski nie mogą występować dwa razy: ekran na `WorkScreen` ma własną kolumnę; kolumna okna
  (`MainViewModel.WindowOperations`) służy tylko ekranom bez szablonu (np. karta kontrahenta).
- **„Zamknij” wraca tam, skąd użytkownik przyszedł** (`ActiveScreen`, `Show`/`Leave`, stos powrotów). Przejście
  z pulpitu zaczyna nową ścieżkę (pulpit czyści stos), więc zamknięcie ekranu otwartego z pulpitu wraca na pulpit.
- **Powiększenie tabel jest jedno** i stoi raz — suwak w pasku stanu po prawej (`TableZoomBar`, `StatusZoom`).
  Własny suwak tabeli (`ConfigurableTable.ShowZoom`, domyślnie wyłączony) tylko dla tabeli poza oknem głównym.

## 4. Standard tabel i edycji komórek

### 4.1 Tabela

`ConfigurableTable` + `TableCells` (ADR-057, ADR-061): nagłówek z sortowaniem (▲/▼) i lejkiem autofiltru, naprzemienne
tło wierszy, zaznaczenie wiersza, aktywna komórka (ramka), szerokość i kolejność kolumn przeciągane myszą,
wirtualizacja listy, przewijanie poziome nagłówka razem z wierszami, powiększenie przez `LayoutTransform` (DPI
i skala Windows — bez osobnej obsługi). Menu prawego przycisku nagłówka: **„Kolumny…”** i „Usuń wszystkie filtry”.

### 4.2 Klawiatura i mysz

| Działanie | Skutek |
|---|---|
| klik | zaznacza wiersz i komórkę |
| dwuklik na komórce edytowalnej, F2, pierwszy wpisany znak | edycja aktywnej komórki (znak zastępuje wartość) |
| Enter w edycji | zatwierdza, zostaje w komórce |
| Tab / Shift+Tab w edycji | zatwierdza i edytuje następną / poprzednią **edytowalną** komórkę wiersza (pomija tylko do odczytu i zablokowane) |
| ↑ / ↓ w edycji tekstu | zatwierdza i przechodzi wiersz wyżej / niżej |
| Esc w edycji | anuluje, wartość bez zmian |
| opuszczenie komórki | zatwierdza (poprawną wartość); niepoprawna zostaje w komórce jako błąd walidacji |
| ←/→ poza edycją | przesuwa aktywną komórkę |
| Enter poza edycją | szczegóły / formularz (ADR-061 — zmiana tylko decyzją właściciela) |

### 4.3 Edytory według typu (`CellEditorSpec`, `CellValues`)

- tekst; liczba całkowita i kwota — `UserNumbers` (`decimal`, polski przecinek, wyrównanie do prawej);
- data — wpis z klawiatury (`dd.mm.rrrr`, `d.m.rrrr`, `dd.mm.rr`, `rrrr-mm-dd`, `ddmmrrrr`, `-`/`/`) albo kalendarz
  (przycisk ▾, Alt+↓, F4); zapis kanoniczny `rrrr-mm-dd`;
- wartość logiczna — pole wyboru, spacja/klik zmienia i od razu zapisuje;
- słownik — lista pozycji (`CellChoice`); **dowolny tekst nie jest zapisywany jako pozycja słownika**;
- odwołanie (np. kontrahent) — lista podpowiedzi z serwera (od 2 znaków); zapisuje się tylko wybrana pozycja,
  wpisany tekst bez wyboru = błąd walidacji.
- Tabela podaje edytor przez `TableCells.CellEditor`; domyślnie wynika on z typu kolumny katalogu.

### 4.4 Zapis i stany komórki

- Zapis jest rzeczywisty, przez API, z wersją wiersza (`rowversion`); **bez budowania pełnych obiektów z danych
  listy** — zmienia się tylko jedno pole w obiekcie odczytanym z serwera albo endpoint pola (`PATCH …/fields`).
- **Wartość niezmieniona nie jest zapisywana.** Konflikt tylko gdy bieżąca wartość pola na serwerze różni się od
  widzianej — cudzych zmian nie nadpisujemy (porównanie lub decyzja użytkownika).
- Zapisy jednego rekordu idą po kolei (`CellWriteQueue`), wiersz i wersja są odczytywane w chwili wysłania —
  bez wyścigów odpowiedzi i bez blokowania interfejsu. Zmiana firmy / zamknięcie ekranu zatrzymuje kolejkę.
- Stany komórki (`TableCellState.Kind`): nieedytowalna / edytowalna (styl), w edycji, **Saving**, **Saved** (znika
  po 1,5 s), **Validation**, **Error**, **Conflict**, **Unknown** (wynik nieustalony — przekroczenie czasu, zerwane
  połączenie; użytkownik sprawdza i ponawia). Stany błędne **nie znikają przy odświeżeniu listy** i zostawiają
  w komórce odrzuconą wartość; zamknięcie ekranu z taką komórką pyta o porzucenie zmian.
- Ostrzeżenie zapisu z `AcceptWarnings` nie blokuje zapisu — znacznik w komórce, wpis w audycie (ADR-057).
- **Formularze zostają.** Komórka i formularz używają tej samej walidacji i tego samego zapisu po stronie serwera;
  klient nie ma drugiej logiki reguł.

### 4.5 Blokady i granice

- `TableCells.CellLock` — komórka edytowalna z typu, ale zablokowana dla tego wiersza (np. faktura z numerem KSeF,
  tożsamość kontrahenta na dokumentach — ADR-062); F2 pokazuje wyjaśnienie zamiast edytora.
- Pola o skutkach księgowych lub podatkowych, których edycja w komórce nie jest oczywista, nie są edytowalne bez
  decyzji właściciela (raport §5, macierz).

## 5. Okno „Kolumny…” i zapamiętywanie

- Jedno okno dla wszystkich tabel. **Nie zamyka się po zmianie.** Zawiera: wyszukiwanie kolumny, pola wyboru,
  szerokość, kolejność (W górę / W dół), „Zaznacz wszystkie”, „Odznacz wszystkie” (kolumny obowiązkowe —
  `CanHide = false` — zostają, z podpowiedzią), „Przywróć domyślne” (układ fabryczny w oknie), **„Zastosuj”** (zapis
  mojego widoku, okno zostaje), **„Zapisz i zamknij”**, „Resetuj mój widok”, opcje administratora instalacji.
- „Zamknij” z niezastosowanymi zmianami je **odrzuca** — okno pokazuje to przed zamknięciem, a po zamknięciu
  komunikat mówi, że tabela ma poprzedni układ.
- Zapamiętywane (bez zmiany modelu przechowywania):
  - widoczność, kolejność i szerokość kolumn — **na serwerze**, w bazie System, na użytkownika (ADR-042); wracają po
    zmianie ekranu, firmy, ponownym zalogowaniu, restarcie i na innym komputerze; kolumny dodane później w katalogu
    pojawiają się w oknie i w widoku domyślnym, nie kasują zapisanego układu;
  - powiększenie tabel i rodzaj daty okresu dokumentów/KSeF — **lokalnie**, dla pary adres API + login (inny komputer
    zaczyna od 100 %);
  - sortowanie, autofiltr i bieżący okres — **tylko w sesji** (nie są utrwalane — decyzja polecenia).

## 6. Konsekwencje

- Nowy ekran z tabelą: `WorkScreen` + `ConfigurableTable` + operacje jako `WorkspaceOperation[]` w modelu widoku
  ekranu (ADR-046), „Zamknij” przez `CloseOperation`. Edycja w komórkach: kolumny edytowalne, stany, blokady,
  edytory i zapis jednego pola w modelu ekranu (wzór `DocumentCellWriter`), nie w `MainViewModel`.
- Bez zmian schematu baz, kontraktów API, uprawnień, idempotencji i współbieżności.
- Pozostałe ekrany przechodzą na szablon przy najbliższej zmianie obszaru (bez masowego przepisywania).

## 7. Wdrożenie (2026-12-12)

- Wspólne: `WorkScreen`, `WorkScreenMetrics`, `OperationColumn`, `TableZoomBar` w pasku stanu, edytory komórek
  (`TableCellEditors.cs`, `TableCells`), Tab do następnej edytowalnej, lokalne stany walidacji tabeli, kolejka zapisów
  `CellWriteQueue`, nowe okno kolumn, powrót „Zamknij” z pulpitu, podłączenie tabeli złych długów (wcześniej jej
  sortowanie, autofiltr, zmiana szerokości/kolejności i „Kolumny…” nie miały obsługi).
- Piloty: **Dokumenty** (makieta `New Screen`; edycja numeru, dat, kontrahenta i opisu — `DocumentCellWriter`),
  **Kontrahenci** (edycja jak dotąd + edytory pola wyboru i słownika formy działalności, stany zapisu/konfliktu/
  wyniku nieustalonego), **Kursy NBP** (tylko do odczytu, szablon ekranu).
- Testy: `CellEditingStandardTests`, natywny `PilotScreensUiTests` (zrzuty 1280×720, 1440×900, 1920×1080, powiększenia
  80/100/125 %, skale 100/125/150 %), poprawione testy nawigacji i wyglądu tabel.

## 8. Pasek filtrów, pasek stanu i kolory komunikatów (uwagi właściciela 2026-12-12)

- **Filtry działają od razu**: zmiana kierunku i rodzaju dokumentu czyta listę natychmiast (po usunięciu przycisku
  „Szukaj” filtry przestały odświeżać listę — błąd zgłoszony przez właściciela zrzutem). Ta sama wartość nie czyta
  listy ponownie; pusty wybór chwilowo pojawiający się przy odświeżeniu listy rodzajów nie zmienia filtra.
- **Pasek filtrów mieści się w jednej linii** (sprawdzone przy 1280×720): węższe pole szukania i listy, okres zapisany
  symbolicznie — `11.2026` (miesiąc), `01–03.2026` (zakres w roku), `2026` (cały rok), `2025–2026` (pełne lata),
  `11.2025–02.2026` (inny zakres); jedyne miejsce tego zapisu — `TablePeriods.ShortLabel`. Strzałki przesuwają miesiąc
  albo cały zakres o jego długość. Kliknięcie okresu otwiera dwa kalendarze miesięcy („Od”, „Do”) ze skrótami „Jeden
  miesiąc”, „Kwartał”, „Cały rok” oraz „Zastosuj”/„Anuluj” (`TablePeriodBar`, `TablePeriodState.SetRange`); ten sam
  pasek mają KSeF i Rejestry VAT. Pełna nazwa okresu — w podpowiedzi.
- **Pasek stanu wąski** (jedna linia, czcionka 12, mały suwak powiększenia).
- **Kolor komunikatu według wagi**: informacja zielona, ostrzeżenie pomarańczowe, błąd czerwony (`MessageTones`,
  `MainViewModel.MessageBrush`). Błąd oznacza wspólny wykonawca operacji (`Run`, nieoczekiwany wyjątek), blokadę
  komórki — ostrzeżenie; pozostałe komunikaty program rozpoznaje po treści (`MessageTones.Infer`). Nowy komunikat
  o niepowodzeniu ma przechodzić przez `Run` albo `MarkMessage(MessageTone.Error)` — nie zostawiaj go zielonym.
