# VATowiec Network — etap 4.1 i 4.2: standard interfejsu, tabele i bezpośrednia edycja danych

Polecenie właściciela z 2026-12-12. Kryterium nadrzędne: **praca bezpośrednio na danych w tabelach — także
w przyszłych modułach**. Decyzje architektoniczne: [ADR-079](adr/ADR-079-standard-ekranu-tabel-i-edycji-komorek.md).
Zakres: wspólny szablon ekranu, standard tabel, edycja komórek, okno kolumn, zapamiętywanie konfiguracji i trzy
ekrany pilotażowe — **Dokumenty**, **Kontrahenci**, **Kursy NBP**. Pozostałych ekranów nie przebudowywano.
Bez zmian: logika księgowa i kalkulatory, kontrakty API, schematy baz, uprawnienia, idempotencja, współbieżność,
architektura etapu 3 (zmiany wyłącznie w kliencie `src/Desktop` i testach).

## 1. Architektura interfejsu

| Element | Gdzie | Rola |
|---|---|---|
| `WorkScreen` | `src/Desktop/WorkScreen.cs`, `WorkScreenStyles.axaml` | szablon ekranu: tytuł, pasek filtrów, obszar roboczy, kolumna operacji po prawej, komunikat pod obszarem |
| `WorkScreenMetrics` | `WorkScreen.cs` | jedyne miejsce wymiarów (kolumna 180, odstępy, wysokość przycisku, tytuł) |
| `OperationColumn` | `WorkScreen.cs` | przyciski równej szerokości z zawijaniem, „Zamknij” zawsze ostatni |
| `WorkspaceOperation` | `MainViewModel.TableViews.cs` | opis operacji (etykieta, polecenie, `AutomationId`, grupa, podpowiedź, `IsClose`) |
| `TableZoomBar` | `src/Desktop/TableZoomBar.cs` | jedno powiększenie tabel — w pasku stanu po prawej |
| `ConfigurableTable` / `TableCells` | `src/Desktop` | tabela, nagłówek, aktywna komórka, edytory, stany komórek |
| `CellEditorSpec`, `CellValues` | `src/Desktop/TableCellEditors.cs` | rodzaj edytora i normalizacja wartości (daty, liczby przez `UserNumbers`) |
| `CellWriteQueue` | `ViewModels/CellWriteQueue.cs` | kolejka zapisów komórek jednego rekordu, rozpoznanie wyniku nieustalonego |
| `DocumentCellWriter` | `ViewModels/DocumentCellWriter.cs` | zapis pola dokumentu z tabeli (jawne zależności, poza `MainViewModel`) |

Szablon ekranu (makieta `New Screen`): tytuł po lewej; nad tabelą wyszukiwanie, kierunek, rodzaj, okres „◀ miesiąc ▶”,
„zakres do” i rodzaj daty; kolumna operacji po prawej; pod tabelą komunikat („Dokumentów: 2 (grudzień 2026 · data
wystawienia)”); pasek stanu „Użytkownik | Firma | Sesja do” z powiększeniem po prawej. Menu (z RAPORTY) bez zmian.

## 2. Nowe mechanizmy

- **Kolumna operacji** na trzech ekranach pilotażowych; ekrany bez szablonu korzystają z kolumny okna
  (`WindowOperations` — pusta, gdy ekran ma własną, więc przyciski nie dublują się).
- **Powrót „Zamknij”** — do ekranu, z którego przyszedł użytkownik; przejście z pulpitu zaczyna nową ścieżkę.
- **Edytory komórek**: tekst, liczba, kwota, data (klawiatura + kalendarz), pole wyboru, słownik, odwołanie do
  kontrahenta (podpowiedzi z serwera). Wartość niepoprawna zostaje w komórce z czerwoną ramką i opisem.
- **Klawiatura**: F2 / dwuklik / pierwszy znak — edycja; Enter — zatwierdza; Tab / Shift+Tab — następna / poprzednia
  komórka edytowalna (pomija tylko do odczytu i zablokowane); Esc — anuluje; opuszczenie komórki — zatwierdza;
  strzałki poza edycją — aktywna komórka; Enter poza edycją — szczegóły (ADR-061, bez zmian).
- **Stany komórki**: zapis, zapisano (1,5 s), walidacja, błąd, konflikt, wynik nieustalony — błędne zostają po
  odświeżeniu listy, z odrzuconą wartością; zamknięcie ekranu z taką komórką pyta o porzucenie.
- **Zapis pola dokumentu** (`DocumentCellWriter`): API dokumentów ma tylko zapis całego dokumentu z wersją, więc:
  odczyt świeżego dokumentu → porównanie pola z widzianym (inne — konflikt, nic nie zapisujemy) → zmiana tylko tego
  pola → PUT z wersją z serwera; 409 — jedno ponowienie na świeżej wersji, jeśli pole nadal ma widzianą wartość.
  Kontrahent — zamiana dokładnie tej jednej strony, którą pokazuje lista.
- **Okno kolumn** — §3.

## 3. Wybór kolumn i zapamiętywanie konfiguracji

Pierwotnie osobne okno „Kolumny…”; po uwagach właściciela (§12) **zastąpione menu nagłówka z ptaszkami**: prawy
przycisk na nagłówku → „Kolumny” ▸ ptaszki przy nazwach; kliknięcie od razu zmienia i zapisuje układ, a menu zostaje
otwarte. Operacja „Kolumny…” otwiera to samo menu. Szerokość i kolejność — przeciąganiem w nagłówku.

| Ustawienie | Gdzie | Zakres | Odtwarzane po zmianie ekranu / firmy / logowaniu / restarcie / na innym komputerze |
|---|---|---|---|
| widoczność, kolejność, szerokość kolumn | serwer, baza System (ADR-042) | użytkownik, tabela (wspólny dla firm) | tak / tak / tak / tak / **tak** |
| widok domyślny instalacji | serwer, baza System | wszyscy użytkownicy | tak wszędzie |
| powiększenie tabel | lokalnie (`LoginProfilePreferences`) | adres API + login | tak / tak / tak / tak / **nie** (inny komputer — 100 %) |
| rodzaj daty okresu (dokumenty, KSeF) | lokalnie | adres API + login | jak wyżej |
| sortowanie, autofiltr, okres | pamięć sesji | ekran | nie są utrwalane (decyzja polecenia — tylko opis) |
| wyłączenie autofiltru (lejków) tabeli | lokalnie | adres API + login | jak powiększenie (§12) |

Kolumny dodane później do katalogu pojawiają się w menu (wcześniej ich brakowało — §6) i nie kasują zapisanego
układu. Model przechowywania bez zmian; utrwalenie powiększenia na serwerze (inny komputer) wymagałoby API —
propozycja w §9 pkt 7.

## 4. Ekrany pilotażowe

- **Dokumenty** — szablon jak `New Screen`; operacje: Nowy dokument, Pokaż / edytuj (Enter), Wizualizacja PDF,
  Odśwież, Kolumny…, Zamknij. Edycja w komórkach: numer, data wystawienia, data operacji, data otrzymania,
  kontrahent (podpowiedzi, z prawem wyszukiwania kontrahentów), opis. Formularz dokumentu też na szablonie
  (operacje po prawej, Ctrl+S zapisuje, Esc zamyka).
- **Kontrahenci** — edycja w komórkach i karta bez zmian zachowania; nowe edytory: pole wyboru (status, TP) i słownik
  (forma działalności — tylko pozycja słownika firmy); stany zapisu, konfliktu i wyniku nieustalonego.
- **Kursy NBP** — szablon ekranu, tabela tylko do odczytu (F2 i pisanie nie otwierają edytora).

## 5. Macierz edytowalności tabel

Legenda: **E** — edycja w komórce; **F** — tylko formularz / osobna operacja; **R** — tylko do odczytu z natury danych;
**D** — do decyzji właściciela.

| Tabela | Edytowalne w komórce | Tylko do odczytu / poza komórką | Uwagi |
|---|---|---|---|
| Kontrahenci (`Contractors`) | E: kod, nazwa (wpis nazwy obowiązujący dziś — ADR-050), NIP, VAT UE, IDWew, kraj, status, REGON, KRS, BDO, PESEL (prawo), TP, forma działalności (słownik), pola adresu rejestrowego | R: utworzono / zaktualizowano; D: kontrahent nadrzędny (odwołanie — edytor jest gotowy) | tożsamość z dokumentami zablokowana (ADR-062) |
| Adresy / kontakty / rachunki karty | E: pola pozycji (ADR-060, ADR-062 §4.5) | F: rodzaj adresu, numer rachunku | |
| Dokumenty (`Documents`) | E: numer, daty, kontrahent, opis, miejsce wystawienia, uwagi | R: numer KSeF, kolumny wyliczane i dane kontrahenta/pozycji (§12); D: rodzaj, nr ewidencyjny, kwota ogółem, waluta | faktura z KSeF — tylko opis i uwagi; dokument w ewidencji VAT — opis, miejsce wystawienia, uwagi |
| Faktury z KSeF (`KsefInvoices`) | — | R: oryginał z KSeF | pole zaznaczenia do „Dodaj do dokumentów” |
| Waluty firmy (`Currencies`) | — | F: aktywność (zbiorcza operacja z potwierdzeniem); R: kod, nazwa (słownik wspólny) | D: aktywność w komórce |
| Kursy NBP (`CurrencyRates`) | — | R: dane NBP | |
| Użytkownicy (`Users`) | — | F: hasła, role, blokady (potwierdzenia, audyt — ADR-033) | D |
| Importy JPK (`VatImports`) | — | R: historia importu | |
| Deklaracje (`Declarations`) | E: nr dokumentu, status, nr referencyjny, data wysłania, dane UPO, ścieżka, komputer, uwagi (ADR-072) | R: okres, rodzaj, skrót pliku | |
| Ewidencja VAT (`VatSaleEntries` / `VatPurchaseEntries`) | E: miesiąc, uwagi, kwoty pól K (ADR-069 krok 3) | R: Lp., dokument, oznaczenia (wyliczane — „Pobierz z dokumentu”) | |
| Dokumenty do ujęcia (`VatPendingDocuments`) | — | R: lista wyliczana | |
| Złe długi (`VatBadDebtCandidates`) | — | R: podpowiedzi wyliczane | pole zaznaczenia do wpisu zbiorczego |
| Słowniki dokumentów (`Dictionary.*`, w tym towary) | — | F: formularz słownika | D: zgodnie z AGENTS.md omawiane osobno, pojedynczymi pytaniami |

Pola o skutkach księgowych zgłoszone do decyzji (§9 pkt 4): rodzaj dokumentu (zmienia stronę ewidencji, numerację),
nr ewidencyjny (seria numeracji), kwota ogółem (P_15 — bez pozycji i stopki VAT), waluta (kursy i kwoty w złotych).

## 6. Błędy znalezione i poprawione

1. `OperationColumn` nic nie rysowała — kontrolka pochodna od `ItemsControl` bez `StyleKeyOverride` nie dostaje motywu
   (wykrył natywny `WorkspaceUiTests`).
2. Wbudowany suwak powiększenia tabeli był widoczny obok suwaka w pasku stanu (dwa suwaki na ekranie) — wykrył nowy
   natywny test pilotów.
3. Tabela „Złe długi (90. dzień)” nie była podłączona do wspólnej obsługi: sortowanie, autofiltr, szerokość/kolejność
   kolumn i „Kolumny…” nie działały.
4. Kolumny dodane do katalogu po zapisaniu widoku nie pojawiały się w oknie kolumn (nie dało się ich włączyć).
5. „Zamknij” na ekranie otwartym z pulpitu wracał do kartoteki kontrahentów zamiast na pulpit.
6. Odświeżenie listy kontrahentów kasowało stany błędnych komórek (odrzucona wartość znikała bez śladu).
7. Konflikt i wynik nieustalony zapisu komórki były pokazywane jak zwykły błąd.
8. Tab po zatwierdzeniu komórki przechodził do sąsiedniej kolumny, także nieedytowalnej, bez rozpoczęcia edycji.
9. Okno kolumn zamykało się po każdej zmianie; „W dół” był zasłonięty pionowym suwakiem listy kolumn.
10. Pytanie o porzucenie zmian mówiło tylko o formularzu, także gdy chodziło o komórkę tabeli w konflikcie.
11. Te same operacje mogły się pojawić w dwóch kolumnach (ekranu i okna) — kolumna okna jest pusta, gdy ekran ma własną.

## 7. Testy

Przebieg końcowy (2026-12-12, standardowy Debug):

- `dotnet build Vatowiec.slnx -c Debug` — 0 błędów.
- `dotnet test` bez testów Personal — **977 zaliczonych, 0 niezaliczonych, 202 pominięte** (testy SQL wymagające
  runnera i natywne testy okna — uruchamiane osobno).
- Nowe `CellEditingStandardTests` (19 przypadków): normalizacja wartości, kolejka zapisów, zapis pola dokumentu
  (sukces, tylko jedno pole, wersja z serwera, data, kontrahent, walidacja, konflikt, ponowienie po 409, blokada KSeF,
  ewidencja VAT, wynik nieustalony, brak prawa, starsza wersja serwera), kolejność operacji, okno kolumn.
- Natywne testy Avalonia (`VATOWIEC_REAL_UI=1`, każdy w osobnym procesie) — **16/16 zaliczonych**: nowy
  `PilotScreensUiTests`, `TableAppearanceUiTests`, `ColumnLayoutUiTests`, `WorkspaceUiTests`, `WorkspaceLayoutUiTests`,
  `DocumentUiTests`, `VatImportUiTests`, `InstallationSecurityUiTests` i pięć testów okien wydzielonych modeli.
- `PilotScreensUiTests` w prawdziwym oknie, natywne naciśnięcia klawiszy: pierwszy znak + Enter (opis dokumentu,
  zapis przez API z wersją), F2 + Tab bez zmiany (brak zapisu, przejście do daty z pominięciem nr ewidencyjnego),
  zła data + Enter (czerwona ramka, brak zapisu), Esc, poprawna data skrócona, konflikt (zostaje po odświeżeniu,
  pytanie przy zamknięciu), blokada faktury z KSeF z komunikatem, pole wyboru (spacja), słownik formy działalności,
  Kursy NBP bez edycji; okno kolumn — dwie zmiany z „Zastosuj” bez zamykania, trzecia odrzucona przez „Zamknij”;
  **ponowne uruchomienie** (nowy model i okno, ten sam serwer i ustawienia lokalne) — układ kolumn obu tabel
  i powiększenie wracają. Szablon sprawdzony przy 1280×720, 1440×900, 1920×1080, powiększeniach 80/100/125 %
  i skalach 100/125/150 %: jedna kolumna operacji, przyciski równej szerokości w oknie, „Zamknij” ostatni, jeden
  suwak powiększenia, komunikat pod tabelą.
- `dotnet format --verify-no-changes` i `git diff --check` — bez uwag.
- **Nie uruchamiano** runnera SQL (`DatabaseTools test`): zmiany nie dotyczą serwera ani baz.
- Przekroczenie czasu i brak prawa sprawdzono testami jednostkowymi (atrapa API), nie na działającym serwerze.

## 8. Zrzuty

- W repozytorium: [`docs/screens/etap-4/`](screens/etap-4/) — zrzuty (dane fikcyjne).
- Komplet (21 zrzutów układu + menu kolumn, edycje, po ponownym uruchomieniu, opis przebiegu `pilot-screens.txt`):
  `%LOCALAPPDATA%\Vatowiec\Verification\Etap-4`.
- Sposób: `RenderTargetBitmap` prawdziwego okna `MainWindow` (nie grafiki generowane). Skala Windows podczas testu
  100 %; monitor 1920×1080 nie mieści okna z ramką o obszarze 1920×1080, więc do zrzutów okno jest bez ramki — zrzut
  to dokładnie obszar roboczy. Skalę 125/150 % odwzorowano rozmiarem logicznym okna (piksele / skala) i renderem
  z DPI 96 × skala — tak wygląda okno na monitorze o tej rozdzielczości i skali. Listy rozwijane i kalendarz są
  osobnymi oknami podręcznymi i nie trafiają do zrzutu okna.

## 9. Decyzje właściciela potrzebne

1. **Dokumenty: osobne „Pokaż” i „Edytuj”** (makieta) zamiast jednego „Pokaż / edytuj (Enter)”. Formularz dokumentu
   nie ma trybu podglądu; rozdzielenie wymaga dodania trybu tylko do odczytu.
2. **Enter poza edycją** otwiera szczegóły (ADR-061) — zostawione; zmiana tylko decyzją.
3. **Jeden domyślny kontakt kontrahenta** (e-mail i telefon w tabeli kontrahentów) — wymaga znacznika „domyślny”
   w `core.ContractorContacts` (migracja) i rozszerzenia API listy; propozycja: najwyżej jeden domyślny kontakt na
   kontrahenta (filtrowany indeks, jak rachunki), kolumny „E-mail” i „Telefon” z tego kontaktu, edycja w komórce
   przez istniejący zapis pozycji z wersją. Niewdrożone (zakaz zmian schematu w tym etapie).
4. **Kolumny dokumentu tylko w formularzu**: rodzaj, nr ewidencyjny, kwota ogółem, waluta — czy i z jakimi
   ograniczeniami edytować je w komórce.
5. **Opis i pola dokumentu z FakturaXL/KSeF zmienione w komórce** idą tą samą ścieżką zapisu co formularz, więc mają
   te same skutki (np. dokument poprawiony ręcznie nie jest nadpisywany przy ponownym pobraniu — ADR-053/055).
   Potwierdzić, że tak ma być.
6. **Sortowanie i filtry nie są utrwalane** — potwierdzić; ewentualnie zapamiętywanie po stronie serwera razem
   z widokiem tabeli.
7. **Powiększenie tabel na innym komputerze** — dziś lokalne; utrwalenie na serwerze wymaga rozszerzenia API widoków.
8. **Pozostałe tabele** (słowniki i towary, waluty firmy, użytkownicy, faktury KSeF, importy) — edycja w komórkach do
   omówienia pojedynczo (AGENTS.md).

## 10. Dług pozostały

- Kursy NBP: pola dat w filtrze pokazują angielskie „year / month / day” (kontrolka `DatePicker` Avalonia) — do zmiany
  przy przejściu filtrów na wspólny pasek; opis kursów powtórzony nad tabelą i pod nią.
- Kontrahenci: zamknięcie ekranu z komórką w stanie błędu nie pyta o porzucenie (Dokumenty pytają) — ujednolicić
  przy przenoszeniu listy kontrahentów do osobnego modelu widoku.
- Pozostałe ekrany (KSeF, słowniki, użytkownicy, importy, deklaracje, ewidencja VAT, waluty firmy) — szablon
  `WorkScreen` przy najbliższej zmianie obszaru.

## 11. Uwagi właściciela po wdrożeniu (2026-12-12)

Zgłoszone na zrzucie ekranu Dokumentów i poprawione (ADR-079 §8):

1. **Filtry nie działały** — wybór „Zakup” i rodzaju FZ nie zmieniał listy (nadal faktury FS): po usunięciu „Szukaj”
   zmiana kierunku i rodzaju nie odświeżała listy. Teraz lista czyta się od razu.
2. **Pasek filtrów w jednej linii** — węższe pole szukania i listy, okres `11.2026` zamiast „listopad 2026”, zakres
   symbolicznie (`01–03.2026`, `2026`), wybierany w dwóch kalendarzach miesięcy; usunięte „według:” i pole „zakres do”.
3. **Wąski pasek stanu** — jedna linia, mniejsza czcionka i suwak.
4. **Kolory komunikatów** — informacja zielona, ostrzeżenie pomarańczowe, błąd czerwony.

Testy: nowe `ScreenToolbarTests` (16 przypadków: zapis okresu, zakres z dwóch kalendarzy i strzałki, filtry czytające
listę od razu, rozpoznanie wagi komunikatu, błąd z operacji i ostrzeżenie blokady komórki); natywny
`PilotScreensUiTests` rozszerzony o pasek Dokumentów przy 1280×720 (wszystkie pola w jednej linii, filtr kierunku
czyta listę, zakres 01–03 wybrany kliknięciami w kalendarzach). `dotnet test` bez Personal — **993 zaliczone,
0 niezaliczonych, 202 pominięte**; natywne `PilotScreensUiTests`, `DocumentUiTests`, `WorkspaceUiTests`,
`TableAppearanceUiTests`, `WorkspaceLayoutUiTests`, `ColumnLayoutUiTests`, `VatImportUiTests` — zaliczone.
Nowe zrzuty: `documents-toolbar-1280x720.png`, `documents-period-range-picker.png` (okno kalendarzy renderowane
osobno — jest oknem podręcznym); pozostałe zrzuty w `docs/screens/etap-4/` odświeżone.

## 12. Druga runda uwag właściciela (2026-12-12)

Uwagi do tabeli Dokumenty („już jest naprawdę dobrze, ale…”) — wdrożone (ADR-079 §9):

1. **Kolumny „Rodzaj” nie dało się bardziej zmniejszyć** — najmniejsza szerokość kolumny 24 px zamiast 64 px (klient
   i serwer, `TableLayouts.MinimumWidth`).
2. **Autofiltr włączany/wyłączany pod prawym przyciskiem nagłówka** — pozycja „Autofiltr” z ptaszkiem; wyłączenie chowa
   lejki i czyści filtry tej tabeli, wybór zapamiętany lokalnie (adres API + login).
3. **Bez osobnego okna kolumn** — same ptaszki przy nazwach kolumn w menu nagłówka; menu po kliknięciu się nie zamyka.
   W menu także „Przywróć domyślny układ” i opcje administratora instalacji. Okno „Kolumny…” usunięte.
4. **„Zapisano układ tabeli.”** — zielony komunikat, znika po 3 s.
5. **Liczba widocznych / liczba dokumentów na pasku stanu** — „Dokumenty: 12” albo „Dokumenty: 3 z 12” przy filtrach;
   liczy serwer (`POST …/documents/count`, te same kryteria co lista).
6. **Wszystkie pola dokumentu jako kolumny** — 29 nowych kolumn (domyślnie ukryte): m.in. nazwa rodzaju, kierunek,
   miejsce wystawienia, okres, uwagi, sumy stopki VAT, „W ewidencji VAT”, dane kontrahenta z adresem rejestrowym na
   dzień wystawienia (w tym **nr lokalu**), liczba pozycji i **pierwsza pozycja** (nazwa, ilość, j.m., ceny, wartość,
   stawka). Sortowanie i autofiltr po stronie serwera, bez zmiany schematu. W komórce można dodatkowo edytować
   „Miejsce wystawienia” i „Uwagi”. Kolumny definiowane przez administratora instalacji (pytanie właściciela) — nie
   teraz; wracamy, jeśli lista wszystkich pól nie wystarczy.

Przy okazji poprawione: kliknięcie myszą przycisku w kolumnie operacji mogło zginąć — wciśnięcie przycisku zmieniało
stan ekranu, a kolumna odtwarzała wtedy wszystkie przyciski. Teraz zachowuje przyciski i zmienia tylko ich dane
(`OperationColumn`); ukryta kolumna nie trzyma przycisków. W testach natywnych klawisze i kliknięcia najpierw
przywracają okno testu na pierwszy plan Windows (gdy w tym czasie pracuje się w innym programie, `Activate()` nie
wystarcza).

Testy: `ScreenToolbarTests` (+4: ptaszki zapisują od razu i potwierdzenie znika, ostatniej kolumny nie da się ukryć,
autofiltr per tabela z zapamiętaniem i czyszczeniem filtrów, liczba „M z T” na pasku stanu, wąskie kolumny i wszystkie
pola dokumentu jako kolumny), `DocumentTableSqlTests` (adres kontrahenta na dzień wystawienia, pierwsza pozycja bez
„stanu przed korektą”, liczba pozycji, sumy stopki, sortowanie i filtr każdej nowej kolumny), `DocumentApiSqlTests`
(`/documents/count`, nowe pola listy) — SQL na developerskiej bazie firmy w wycofywanych transakcjach. Natywne
(`VATOWIEC_REAL_UI=1`, każdy w osobnym procesie): `PilotScreensUiTests` (prawdziwe kliknięcie ptaszka myszą — menu
zostaje otwarte; „Kolumny…” z kolumny operacji; wyłączenie i włączenie autofiltru; „Rodzaj” 40 px i nr lokalu po
ponownym uruchomieniu; „Dokumenty: 1 z 5” na pasku stanu), `WorkspaceUiTests`, `WorkspaceLayoutUiTests`,
`ColumnLayoutUiTests`, `TableAppearanceUiTests`, `DocumentUiTests`, `VatImportUiTests`, `InstallationSecurityUiTests`
i pięć testów wydzielonych ekranów — zaliczone. `dotnet test` bez Personal — **1029 zaliczonych, 0 niezaliczonych,
209 pominiętych** (natywne i SQL wymagające zmiennych środowiska — uruchomione osobno, jak wyżej).
Nowe zrzuty: `contractors-column-menu.png`, `documents-column-menu.png` (menu renderowane osobno — jest oknem
podręcznym), `documents-without-autofilter.png`, `columns-after-menu-changes.png`; usunięty
`columns-window-after-two-changes.png` (okna już nie ma).

## 13. Wszystkie ekrany z tabelą jak Dokumenty (2026-12-12)

Polecenie właściciela: „Tabela Dokumenty jest referencyjna — poproszę teraz wszystkie w tym samym stylu.” Wdrożone
(ADR-079 §10):

1. **Faktury z KSeF, Rejestry VAT, Deklaracje, Import z JPK, Słowniki dokumentów i towary, Użytkownicy i uprawnienia**
   — szablon `WorkScreen` jak Dokumenty: tytuł, pasek w jednej linii, tabela, pod nią tylko stan pustej listy (i sumy
   ewidencji VAT), operacje w kolumnie po prawej z „Kolumny…” i „Zamknij” na końcu. Przyciski nad i pod tabelą zniknęły;
   opisy przeszły do dymków.
2. **Liczba wierszy na pasku stanu na każdym ekranie z tabelą** — także kartoteka kontrahentów i Waluty / Kursy NBP
   („Kontrahenci: 3 z 120”, „Kursy: 250 z 31 000”). Listy porcjami liczy serwer (nowe metody `…/count` dla
   kontrahentów, faktur z KSeF, słowników i kursów — te same kryteria i prawa co lista), tabele w pamięci — program.
   Przy listach z zaznaczaniem dopisek „· zaznaczone: N”. Pod tabelą kontrahentów już tylko „Ładowanie…”, błąd odczytu
   albo brak wyników.
3. **Rejestry VAT** — zamiast dwóch przycisków przełączających lista „Widok” w pasku (Ewidencja / Dokumenty do ujęcia /
   Złe długi); Enter otwiera dokument wiersza (jak dwukrotne kliknięcie).
4. **Deklaracje, Import z JPK** — „Dodaj z pliku…”, „Dołącz UPO…”, „Wybierz plik JPK…” w kolumnie operacji; wybór pliku
   podaje okno programu, limit 20 MB i komunikaty bez zmian. Panel wysyłki do MF zostaje pod tabelą z własnymi
   przyciskami (to działania jednej wysyłki), przycisk panelu nazywa się teraz „Zamknij panel wysyłki”.
5. **Użytkownicy** — zapis uprawnień i roli, utworzenie konta, reset hasła, blokada, usunięcie i odświeżenie w kolumnie
   operacji; okna potwierdzeń i haseł tymczasowe bez zmian. Przywracanie usuniętego konta i historia administracyjna
   zostają przy swoich panelach.

Nie zmieniono: schematu baz, praw, zasad zapisu; edycja komórek pozostałych tabel — nadal do osobnych decyzji
właściciela (§9).

Testy: `ScreenToolbarTests.TableScreens_FollowDocumentsTemplate_OperationsAndStatusBarCount` (KSeF, Import JPK,
Słowniki — w tym formularz wpisu, Rejestry VAT, Deklaracje, Waluty i Kursy: „Zamknij” ostatni i jeden, „Kolumny…”,
bez kolumny okna, liczba na pasku stanu), `DocumentVatRegisterDesktopTests.ViewChoice_AndStatusBarCount_WithSelection`,
poprawione oczekiwania w `VatImportDesktopTests`, `DeclarationsDesktopTests`, `TableFilterTests`; SQL: liczenie
kontrahentów i słownika w `DocumentApiSqlTests`, faktur w `KsefApiSqlTests`, kursów (z odmową bez prawa) w
`CurrencyIntegrationTests`. Pełny runner SQL (`DatabaseTools test`): **185 zaliczonych, 0 pominiętych** — przy okazji
poprawiono test układu tabel, który po §12 nadal sprawdzał dawną minimalną szerokość 64 px. Natywne (każdy w osobnym
procesie): `PilotScreensUiTests` (szablon i zrzuty dla 8 ekranów × 5 wariantów rozdzielczości, powiększenia i skali),
`InstallationSecurityUiTests` (operacje Użytkowników przez polecenia kolumny), `DocumentUiTests`, `VatImportUiTests`,
`WorkspaceUiTests`, `WorkspaceLayoutUiTests`, `ColumnLayoutUiTests`, `TableAppearanceUiTests` i pięć testów
wydzielonych ekranów — 14 z 14 zaliczonych. Pełny `dotnet test` (bez Personal): 1031 zaliczonych, 0 błędów,
209 pominiętych (testy SQL i natywne poza osobnymi przebiegami). Nowe zrzuty: `ksef-…`, `vat-registers-…`, `declarations-…`, `vat-import-…`,
`dictionaries-1440x900-zoom100-scale100.png`.

## 14. Uwagi właściciela 2026-12-13 — czytelność Rejestrów VAT i nawigacja

Opis rozwiązania: ADR-079 §11. Nagłówki kwot ewidencji po polsku z kodem i opisem pola z XSD w dymku; dokument otwarty
z Rejestrów VAT wraca do tego samego ekranu rejestru; okres wybrany na jednym ekranie z miesiącami jest okresem
kolejnego. Testy: `ScreenToolbarTests.DocumentFromVatRegister_ReturnsToSameRegister_AndWorkingPeriodIsShared`,
`DocumentVatRegisterDesktopTests.AmountColumns_PlainPolishLabels_WithJpkFieldHint`, poprawione oczekiwania opisów kwot
(`VatImportDesktopTests`, natywny `VatImportUiTests`). Pełny `dotnet test`: 1033 zaliczone, 0 błędów, 209 pominiętych;
natywne 14 z 14 (każdy w osobnym procesie; test przeciągania kolumn myszą raz nie przeszedł z przyczyn czasowych,
w dwóch kolejnych przebiegach — zaliczony).
