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
i skala Windows — bez osobnej obsługi). Menu prawego przycisku nagłówka — §9: **„Kolumny”** (ptaszki), „Autofiltr”,
„Usuń wszystkie filtry”, „Przywróć domyślny układ” i opcje administratora instalacji.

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

## 5. Wybór kolumn i zapamiętywanie

- ~~Jedno okno „Kolumny…” dla wszystkich tabel~~ — **zastąpione 2026-12-12 menu nagłówka z ptaszkami (§9)**: właściciel
  „oddzielne okno kolumny nie jest potrzebne […] chodziło mi tylko o to, że to menu się automatycznie zamykało”.
  Szerokość i kolejność zmienia się przeciąganiem w nagłówku (jak dotąd).
- Zapamiętywane (bez zmiany modelu przechowywania):
  - widoczność, kolejność i szerokość kolumn — **na serwerze**, w bazie System, na użytkownika (ADR-042); wracają po
    zmianie ekranu, firmy, ponownym zalogowaniu, restarcie i na innym komputerze; kolumny dodane później w katalogu
    pojawiają się w oknie i w widoku domyślnym, nie kasują zapisanego układu;
  - powiększenie tabel i rodzaj daty okresu dokumentów/KSeF — **lokalnie**, dla pary adres API + login (inny komputer
    zaczyna od 100 %);
  - sortowanie, autofiltr i bieżący okres — **tylko w sesji** (nie są utrwalane — decyzja polecenia); utrwalane jest
    tylko wyłączenie lejków autofiltru danej tabeli (lokalnie, §9).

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

## 9. Menu kolumn, autofiltr, potwierdzenia i liczba wierszy (uwagi właściciela 2026-12-12, druga runda)

Uwagi do tabeli Dokumenty („już jest naprawdę dobrze, ale…”) i sposób wdrożenia:

- **Kolumny — same ptaszki w menu nagłówka, bez osobnego okna.** Prawy przycisk na nagłówku: „Kolumny” ▸ lista
  wszystkich kolumn tabeli z ptaszkami. Kliknięcie od razu pokazuje albo chowa kolumnę i zapisuje układ, a **menu
  zostaje otwarte** (`MenuItem.StaysOpenOnClick`) — można zmienić kilka kolumn naraz. Ostatniej widocznej i kolumn
  obowiązkowych (`CanHide = false`) nie da się wyłączyć (pozycja nieaktywna z podpowiedzią). Operacja „Kolumny…”
  w kolumnie operacji otwiera to samo menu z rozwiniętą listą. W menu także „Przywróć domyślny układ”, a administrator
  instalacji — „Zapisz układ jako domyślny dla wszystkich” i „Usuń domyślny układ instalacji”. Okno „Kolumny…”
  (§5 w pierwotnym brzmieniu) usunięto.
- **Autofiltr (lejki) włączany i wyłączany w menu nagłówka** — pozycja „Autofiltr” z ptaszkiem, osobno dla każdej
  tabeli. Wyłączenie chowa lejki i czyści filtry tej tabeli; wybór jest zapamiętany lokalnie dla pary adres API + login
  (`LoginProfilePreferences.AutoFilterOff`), jak powiększenie.
- **„Zapisano układ tabeli.” — zielony komunikat, który znika** po 3 s (`ConfirmTableLayout`); błąd zapisu układu
  zostaje, aż użytkownik zareaguje.
- **Liczba dokumentów na pasku stanu**: „Dokumenty: N” albo „Dokumenty: M z T”, gdy filtry (szukanie, kierunek,
  rodzaj, autofiltr) zawężają listę — M spełnia filtry, T to wszystkie dokumenty okresu. Liczy serwer
  (`POST …/documents/count`, te same kryteria co lista, CSRF); starszy serwer bez tej metody — liczba wczytanych wierszy
  z „+”, gdy kolejne doczytują się przy przewijaniu. Pod tabelą zostaje tylko informacja o braku dokumentów.
- **Wąskie kolumny**: najmniejsza szerokość kolumny 24 px (było 64 px — kolumny „Rodzaj” nie dało się zwęzić);
  serwer sprawdza ten sam limit (`TableLayouts.MinimumWidth`).
- **Wszystkie pola dokumentu jako kolumny listy** (domyślnie ukryte, włączane ptaszkami): nazwa rodzaju, kierunek,
  miejsce wystawienia, okres od/do, nadanie numeru KSeF, uwagi, netto/VAT/VAT w PLN ze stopki VAT (suma; pusta, gdy
  dokument nie ma stopki), „W ewidencji VAT”, kontrahent (kod, NIP, kraj, ulica, nr domu, **nr lokalu**, kod pocztowy,
  miejscowość — adres rejestrowy na dzień wystawienia, ta sama reguła co `ContractorHistory.AddressOn`), liczba
  pozycji i **pierwsza pozycja** (nazwa, ilość, j.m., cena netto/brutto, wartość netto, stawka; pozycje „stan przed
  korektą” pomijane), utworzono/zmieniono. Wszystkie sortuje i filtruje serwer (`DocumentTableQuery`), bez zmiany
  schematu bazy. Edytowalne w komórce są dodatkowo **„Miejsce wystawienia”** (blokowane dla dokumentu z KSeF, jak dane
  podatkowe) i **„Uwagi”** (jak opis — także dla dokumentu z KSeF); pozostałe nowe kolumny to dane wyliczane albo dane
  kontrahenta/pozycji — tylko do odczytu w tej tabeli.
- **Kolumny zdefiniowane przez użytkownika** (np. dowolne pole dowolnej pozycji, zarezerwowane dla administratora
  instalacji — pomysł właściciela) — nie teraz; osobny temat, jeśli lista wszystkich pól okaże się niewystarczająca.
- Przy okazji: kolumna operacji zachowuje przyciski, gdy model podaje ten sam zestaw operacji (zmienia tylko ich dane).
  Wcześniej każda zmiana stanu ekranu odtwarzała przyciski, a wciśnięcie przycisku (zabranie fokusu tabeli) taką zmianę
  wywoływało — kliknięcie „Kolumny…” myszą ginęło między dwoma przyciskami (wykrył natywny test). Ukryta kolumna
  operacji nie trzyma przycisków.

## 10. Wszystkie ekrany z tabelą na wzorze ekranu Dokumenty (polecenie właściciela 2026-12-12)

Polecenie: „Tabela Dokumenty jest referencyjna — poproszę teraz wszystkie w tym samym stylu.” Ekran Dokumenty jest
wzorcem; na ten sam szablon przeszły: **Faktury z KSeF, Rejestry VAT, Deklaracje, Import z JPK, Słowniki dokumentów
i towary, Użytkownicy i uprawnienia**, a kartoteka kontrahentów i Waluty / Kursy NBP (już na `WorkScreen`) dostały
liczbę wierszy na pasku stanu.

- **Układ**: `WorkScreen` — tytuł, pasek filtrów w jednej linii (`Toolbar`), tabela, pod tabelą (`Footer`) tylko stan
  pustej listy, błędu odczytu albo niezbędne sumy (np. sumy ewidencji VAT). Opisy, które były akapitem nad tabelą,
  przeszły do dymków pól paska i operacji.
- **Operacje** w kolumnie ekranu po prawej, „Kolumny…” przedostatnie, „Zamknij” zawsze ostatnie. Listę operacji buduje
  właściwość `…Operations` w części `MainViewModel` danego ekranu (np. `KsefOperations`, `VatRegisterOperations`,
  `DeclarationOperations`, `VatImportOperations`, `DictionaryOperations`, `UserOperations`) z tych samych klocków co
  `DocumentOperations`: `DocumentOperation`, `Fire`, `ColumnsOperation`, `CloseOperation`. To cienkie opakowania —
  same działania zostają w modelu widoku ekranu (wzór `DocumentsViewModel`). Zmiany stanu modelu ekranu odświeżają
  kolumnę i pasek stanu przez `WatchScreen`. Kolumna operacji okna jest używana tylko, gdy ekran nie ma własnej
  i lista operacji nie jest pusta (`UsesWindowOperations`).
- **Panele kontekstowe zostają z własnymi przyciskami**: panel wysyłki deklaracji do MF, formularz wpisu słownika
  (zapis i anulowanie — na górze kolumny operacji, gdy wpis jest otwarty), przywracanie usuniętego konta, historia
  administracyjna ze stronicowaniem, wybór podmiotu z GUS przy imporcie, decyzja przy każdym konflikcie importu. To
  działania jednego elementu, opisane obok — nie główne operacje ekranu.
- **Wybór pliku i okna administracyjne z kolumny operacji**: okno programu podaje modelowi `FilePicker`
  (`FilePickRequest` → `FilePickResult`, limit rozmiaru i komunikat „za duży plik” jak dotąd) i
  `AdministrationPrompts` (`IAdministrationPrompts`: potwierdzenie, wybór i pokazanie hasła tymczasowego — te same
  okna `AdministrationDialogs`). Bez okna (testy bez ekranu) operacje z plikiem i oknami są nieaktywne.
- **Rejestry VAT**: przyciski przełączające „Dokumenty do ujęcia” i „Złe długi (90. dzień)” zastąpiła lista „Widok”
  w pasku (Ewidencja / Dokumenty do ujęcia / Złe długi). Enter i dwukrotne kliknięcie wiersza otwierają dokument.
- **Liczba wierszy na pasku stanu — jeden mechanizm**: ekran implementuje `ICountedTable` (`CountText`, `CountHint`),
  teksty buduje `TableCounts` („Faktury: 12”, przy filtrach „Faktury: 3 z 12”, bez liczby z serwera — liczba wczytanych
  z „+”), a okno pokazuje je dla aktywnego ekranu (`MainViewModel.StatusCountText`). Listy doczytywane porcjami liczy
  serwer — nowe metody z odpowiedzią `TableCountResponse(Matching, Total)` (wspólny kontrakt, dawniej
  `DocumentCountResponse`), te same kryteria i prawa co lista: `POST …/contractors/count`, `POST …/ksef/invoices/count`,
  `POST …/document-dictionaries/{name}/count` (CSRF jak wyszukiwanie) i `GET …/exchange-rates/count` (jak lista kursów).
  Tabele w pamięci (deklaracje, importy, użytkownicy, waluty firmy, dokumenty do ujęcia, złe długi) liczą lokalnie;
  ewidencja VAT — z sum ewidencji. Przy listach z zaznaczaniem pasek dopisuje „· zaznaczone: N”.
- Bez zmian schematu baz i bez nowych praw; edycja komórek pozostałych tabel — nadal osobno, decyzjami właściciela
  (§2 pkt 2).

## 11. Czytelne nagłówki, powrót z dokumentu i okres pracy (uwagi właściciela 2026-12-13)

Właściciel po przejrzeniu ekranów: „Czytelność zerowa. Opisy kosmiczne, w szczególności w Rejestrze VAT. Kolumna K19 —
co to znaczy?”, „Wchodzę w rejestrze w dokument. Robię Zamknij i wracam do dokumentów zamiast do rejestru”,
„Byłem w styczniu, a wracam do grudnia”.

- **Nagłówki kwot ewidencji po polsku** (`VatEntryTable.Label`): „Netto 23%”, „VAT 23%”, „Netto WDT”, „Korekta VAT —
  niezapłacone (złe długi)”… — bez kodu pola. Kod pola i jego opis **dosłownie z XSD JPK_V7M(3)** są w dymku nagłówka
  i pozycji menu „Kolumny” (`VatEntryTable.Hint`, nowe pole `TableColumn.Hint`). Ten sam opis zamiast kodu w sumach pod
  tabelą, wyniku „Do ewidencji”, zakładce „Rejestr VAT” dokumentu i podglądzie importu JPK. Szersze domyślne kolumny dat,
  rodzaju i NIP (nagłówek z lejkiem nie był ucinany). Kody pól zostają w danych, API i pliku JPK.
- **Dokument otwarty z Rejestrów VAT wraca do rejestru**: ekran rejestru zostaje w pamięci (rejestr, okres, widok,
  zaznaczenia), operacja zamknięcia dokumentu nazywa się „Wróć do rejestru VAT (Esc)”; po powrocie rejestr odświeża
  dane (dokument mógł się zmienić) i wskazuje ten sam wiersz (`VatRegistersViewModel.Refresh`). Wzór — karta kontrahenta
  z dokumentu (ADR-061). Przejście z menu w trakcie — jak dotąd, a „Zamknij” następnego ekranu wraca do rejestru.
- **Okres pracy**: okres wybrany na ekranie z miesiącami (Dokumenty, Rejestry VAT, Faktury z KSeF) jest okresem
  kolejnego takiego ekranu (`MainViewModel.SharePeriod`, `TablePeriodState.Preset`/`Moved`). Pamiętany do końca pracy
  z firmą, bez zapisu (jak filtry, §3); domyślne miesiące ekranów (Dokumenty — bieżący, Rejestry VAT — poprzedni) tylko
  przed pierwszym wyborem.
