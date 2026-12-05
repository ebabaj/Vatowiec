# Poprawki interfejsu klienta — grudzień 2026

Status: **SPISANE i WDROŻONE 2026-12-05.** Punkty 1–3 wdrożone ([ADR-056](adr/ADR-056-tytul-menu-pulpit-i-wersja.md)).
Punkt 4 wdrażany krokami według [ADR-057](adr/ADR-057-wspolne-tabele-i-edycja-w-komorkach.md)
(krok 1 — wygląd, menu nagłówka, suwak; krok 2 — sortowanie i doczytywanie; krok 3 — autofiltr; krok 4 — edycja w komórkach kontrahentów; krok 5 — dokumenty i KSeF z podziałem na miesiące; krok 6a — słowniki i towary; krok 6b — użytkownicy i importy JPK — wdrożone).
Rozpoczęto: 2026-12-05.
Zakres: klient Avalonia (`src/Desktop`). Punkty idą od góry okna.

## 1. Pasek tytułu aplikacji

- **Obecnie:** stały tytuł `VATowiec — firmy i kontrahenci` (`src/Desktop/MainWindow.axaml`).
- **Ma być:** `VATowiec — <nazwa otwartej firmy>`.
- Nazwa firmy: ta z listy wyboru firm (katalog firm w `Vatowiec_System`), nie nazwa
  kontrahenta 0.
- Gdy żadna firma nie jest otwarta (logowanie, wybór firmy, ekrany instalacji bez otwartej
  firmy): samo `VATowiec`.
- Tytuł zmienia się od razu po otwarciu, zmianie i zamknięciu firmy oraz po wylogowaniu.

## 2. Pasek menu

- **Obecnie:** KARTOTEKI, DOKUMENTY, SŁOWNIKI, FIRMA, KONTO.
- **Ma być (kolejność):** KARTOTEKI, DOKUMENTY, IMPORTY, SŁOWNIKI, FIRMA, POMOC, KONTO.
  IMPORTY i POMOC są nowe.
- **IMPORTY** — przeniesione z DOKUMENTY bez zmiany działania:
  - Import z JPK (rejestr VAT, faktury),
  - FakturaXL — pobieranie dokumentów.
- **DOKUMENTY** po zmianie: Dokumenty, Faktury z KSeF.
- KARTOTEKI, SŁOWNIKI, FIRMA, KONTO bez zmian.
- **POMOC** — właściwa pomoc (instrukcja) powstanie później, gdy program będzie więcej umiał.
  Na razie:
  - **O programie** — nazwa VATowiec, wersja programu (klienta), wersja serwera (API),
    wersja bazy systemowej i bazy otwartej firmy (ostatnia wykonana migracja), licencja
    VATowca (MIT);
  - **Licencje** — biblioteki zewnętrzne użyte w programie i ich licencje
    (dziś m.in. Avalonia, IbanNet, libphonenumber-csharp, MicroCom, Tmds.DBus oraz biblioteki
    .NET firmy Microsoft) — z `licenses/THIRD-PARTY-NOTICES.md` i plików w `licenses/`.
  - Obecnie projekty nie mają ustawionego numeru wersji (domyślnie 1.0.0), a API nie podaje
    swojej wersji ani wersji baz — trzeba to dodać.
- **Numeracja wersji** (nie było jeszcze żadnego wydania): `wydanie.poprawka.wersja bazy`,
  start od `0.1`; obok numeru data kompilacji.
  - **Wersja bazy** to jeden wspólny numer schematu dla bazy systemowej i baz firm, zwiększany
    o 1 w każdym wydaniu, które zmienia którąkolwiek z nich. Pierwsze wydanie: `0.1.1`.
  - W „O programie” obok numeru: ostatnia wykonana migracja bazy systemowej i bazy otwartej
    firmy, żeby było widać, czy bazy są aktualne.

## 3. Pulpit po otwarciu firmy

- **Obecnie:** po otwarciu firmy program sam otwiera kartotekę kontrahentów.
- **Ma być:** po otwarciu firmy program pokazuje **pulpit**. Kartoteki i inne ekrany otwiera
  użytkownik z menu.
- **Teraz:** pusty pulpit — nazwa firmy i krótka informacja „Wybierz pozycję z menu”.
- **Później (osobny etap):** zawartość pulpitu i jego konfiguracja przez użytkownika —
  zaprojektować, gdy będzie co na nim pokazać.

## 4. Tabele — wspólny wygląd i zachowanie

- **Obecnie:** wspólna tabela z konfiguracją kolumn (`ConfigurableTable`, ADR-042) jest tylko
  w kontrahentach, walutach i kursach walut; kolumny ustawia się zębatką. Pozostałe ekrany
  (dokumenty, KSeF, importy, użytkownicy, słowniki dokumentów) mają własne listy. Nie ma
  sortowania po kliknięciu nagłówka ani filtrów kolumn. Wiersze zawijają tekst i rosną.
  Edycja zawsze przez formularz szczegółów.
- **Ma być:** jeden spójny wygląd i zachowanie wszystkich tabel w programie.
- **Wzór:** tabele z projektu KsiegaSpedycyjna (`d:\Repozytorium\KsiegaSpedycyjna`) —
  właścicielowi odpowiadają. Tamten projekt to WPF z wbudowanym DataGrid, VATowiec to Avalonia
  bez DataGrid — przenosimy wygląd, nie kod. **Wzór dotyczy przede wszystkim wyglądu**
  (decyzja 2026-12-05); funkcje bierzemy tylko te, które wynikają z ustaleń tego punktu.
- **Suwak powiększania/pomniejszania widoku tabeli** — ważny i potrzebny.
- **Bez stron 25/50/100/200:** jedna tabela, kolejne wiersze doczytywane z serwera przy
  przewijaniu.
- **Tabele dokumentów — podział na miesiące** (pożądany, wręcz konieczny): firmy takie jak
  DSS Polska mają tysiące dokumentów w miesiącu (mała firma, np. APO — bez problemu).
  Tabela pokazuje jeden miesiąc według daty wystawienia albo daty operacji gospodarczej.
  Ustalenia:
  - nad tabelą wybór miesiąca „◀ grudzień 2026 ▶” i przełącznik daty: **wystawienia /
    operacji gospodarczej (sprzedaży) / wpływu**; wybór zapamiętany dla użytkownika;
  - domyślnie jeden miesiąc, możliwy zakres „od miesiąca do miesiąca”;
  - brak daty operacji → liczy się data wystawienia (na fakturze brak daty sprzedaży oznacza
    datę wystawienia);
  - **dokumenty bez wybranej daty wyświetlane są pierwsze** (na górze tabeli, w każdym
    wybranym miesiącu), żeby nie zginęły;
  - podział na miesiące: **Dokumenty** i **Faktury z KSeF**; kartoteki i słowniki bez podziału.
    Tabeli rejestru VAT jeszcze nie ma — gdy powstanie, też według miesięcy.
- **Panel operacji (Nowy, Edytuj, Pokaż) zostaje po prawej stronie**, jak obecnie.

### Według wzoru KsiegaSpedycyjna

- **Nagłówek:** półgruby, jasnoniebieskie tło, nazwa do 2 wierszy z wielokropkiem; zmiana
  szerokości przeciąganiem krawędzi, przestawianie kolumn przeciąganiem.
- **Prawy przycisk na nagłówku:** podmenu „Kolumny” (pola wyboru, zmiana od razu, menu zostaje
  otwarte), „Autofiltr” (pokaż/ukryj lejki), „Usuń wszystkie filtry”.
- **Sortowanie:** kliknięcie nagłówka — rosnąco, ponowne — malejąco; Shift+klik — sortowanie
  po kilku kolumnach; znacznik ▲/▼ (przy kilku kolumnach z numerem, np. „▲ 2”). Puste daty
  zawsze na końcu; tekst po polsku bez rozróżniania wielkości liter. Po edycji wiersze nie
  przeskakują — kolejność odświeża się dopiero po zmianie filtru, sortowania lub odświeżeniu.
- **Lejek:** przy nazwie kolumny; nieaktywny szary, aktywny niebieski. Okienko „Filtr: <kolumna>”:
  pole szukania, „(Zaznacz wszystko)”, lista wartości z liczbą wystąpień, „(puste)” na górze;
  daty i kwoty — także „Od”/„Do”; przyciski OK, Wyczyść filtr, Anuluj. Lista wartości liczona
  z uwzględnieniem pozostałych filtrów (jak w Excelu). Nad tabelą: „Filtry kolumn: N · Wyczyść”.
  W VATowcu listę wartości i filtrowanie liczy serwer (SQL), nie klient.
- **Wiersze:** naprzemienne tło, delikatne linie siatki, zaznaczona komórka na niebiesko;
  tekst do 2 wierszy z wielokropkiem, liczby i daty w jednym wierszu, kwoty do prawej; dymek
  tylko przy uciętej treści (pomiar tekstu).
- **Kolumna stanu zapisu** (pierwsza, zamrożona): ikona wiersza — zapisany, czeka, zapisuję,
  błąd, konflikt; w dymku opis i błędy. Pasek stanu: „Zapisano N o HH:mm:ss” albo przyczyna błędu.
- **Klawiatura:** pisanie zaczyna edycję (zastępuje wartość), F2 — edycja z kursorem na końcu,
  Esc — anuluj, Enter / Shift+Enter — zatwierdź i w dół / w górę, Tab / Shift+Tab — następna /
  poprzednia edytowalna kolumna, Alt+Enter — nowy wiersz w tekście, Delete — wyczyść komórkę,
  Ctrl+S — zapisz od razu. Przy błędzie zapisu kursor zostaje w tej komórce.
- **Schowek jak w Excelu:** Ctrl+C kopiuje zaznaczony prostokąt komórek, Ctrl+V wkleja
  (cały zakres sprawdzany przed zmianą). Zaznaczanie wielu komórek.
- **Konflikt tego samego pola** — okno porównania: Pole / Przed zmianą / Moja wartość /
  Wartość z serwera, kto i kiedy zmienił; wybór „Moja”/„Serwer” w każdym wierszu (sam
  podpowiada, gdy zmieniła się tylko jedna strona); „Zapisz wybrane wartości”, „Odrzuć moje
  zmiany”, „Anuluj — zachowaj moje zmiany”.
- **Powiększenie tabeli** 60–150% (−, +, 100%), zapamiętywane dla użytkownika.
- **Układ kolumn** (szerokość, kolejność, widoczność) zapamiętywany dla użytkownika — w VATowcu
  istniejące `security.TableViews` (ADR-042).
- Po odświeżeniu/zapisie zostaje pozycja przewinięcia, bieżąca komórka i zaznaczenie.
- Kolumny wyboru z kartoteki (np. kontrahent, waluta) — lista podpowiedzi po wpisaniu.

### Nie przejmujemy z KsiegaSpedycyjna (decyzja 2026-12-05)

- **Odświeżania w tle** (co 20 s) — inny charakter pracy: księgowa pracuje w spokoju, ma czas
  do 20. następnego miesiąca; nie musi od razu widzieć zmian z innego stanowiska.
- **Tworzenia nowych wierszy przez wklejenie** poza koniec tabeli.
- **Lokalnych kopii niezapisanych zmian** na dysku.
- **Edycja w komórce** — najważniejsze: dane edytuje się bezpośrednio w komórce tabeli,
  bez otwierania formularza szczegółów.
- **Nagłówek kolumny:**
  - prawy przycisk myszy — ustawianie widoczności kolumn;
  - autofiltr — ikona lejka;
  - znacznik sortowania (kierunek) przy kolumnie, według której posortowano.
- **Wiersze:** równa wysokość wszystkich wierszy — na dwa wiersze tekstu.
- **Dane dłuższe niż komórka:** ucinane; dymek z pełną treścią pokazuje się **tylko wtedy**,
  gdy dane się nie mieszczą.
- **Tylko do odczytu:** kursy walut NBP, faktury z KSeF (oryginały), historie zmian i audyt,
  listy operacji (kopie, importy). Pozostałe tabele edytowalne w komórkach.
- **Autofiltr (lejek):** jak w Excelu — lista wartości kolumny do zaznaczenia z polem szukania;
  dla dat i kwot zakres od–do. Filtruje serwer (działa przy dużych tabelach i stronicowaniu).
- **Zapis edycji w komórce: po każdej komórce**, w tle — po przejściu do następnej komórki
  można od razu pisać dalej; przy komórce znacznik „zapisuję” / „błąd”.
- **Równoczesna praca dwóch użytkowników** (bez blokowania rekordu) — konflikt sprawdzany
  na poziomie pola:
  - drugi użytkownik zmienił **inne pole** tego rekordu → zapis przechodzi, wiersz pokazuje
    także jego zmiany;
  - zmienił **to samo pole** → zapis wstrzymany, komunikat „Pole zmienił <kto> o <godz.> na: …”;
    wartość użytkownika zostaje w komórce; może przyjąć cudzą wartość albo świadomie zapisać
    swoją na nowej wersji (odnotowane w historii zmian).
  - Łagodzi zasadę ADR-017 (każda równoległa zmiana rekordu = konflikt); nadal nikt nie
    nadpisuje cudzej zmiany bez świadomej decyzji.
- **Ostrzeżenia (błędny NIP, rachunek, REGON itp.) — „Użytkownik ma zawsze rację”:** program
  jest narzędziem dla świadomego użytkownika („prawie Excel do księgowości”), nie prowadzi za
  rękę. Ustalenia:
  - użytkownik z prawem `AcceptWarnings`: wartość z ostrzeżeniem zapisuje się od razu,
    **bez okienka potwierdzenia**;
  - **prawo `AcceptWarnings` zostaje** (decyzja właściciela 2026-12-05): świadomy użytkownik
    może powierzyć pracę komuś, komu nie do końca ufa — to też zgodne z filozofią programu.
    Bez tego prawa wartość z ostrzeżeniem nie zapisuje się; zostaje w komórce oznaczona
    błędem z treścią ostrzeżenia i informacją o braku prawa;
  - w rogu komórki znacznik (trójkącik jak w Excelu), w dymku treść ostrzeżenia;
  - ostrzeżenie odnotowane w historii zmian; autofiltr pozwala wybrać rekordy z ostrzeżeniami;
  - zmienia obowiązkowe potwierdzanie każdego ostrzeżenia z ADR-021/025 (`WarningHash`):
    samo prawo `AcceptWarnings` jest zgodą na zapis z ostrzeżeniem.
- Zmiana dotyczy zasad zapisu i konfliktów z ADR-017/042 oraz potwierdzania ostrzeżeń
  z ADR-021/025 — wymaga nowego ADR przed wdrożeniem.

Kartoteka kontrahentów — osobny dokument i osobny etap:
[ui-kontrahenci-2026-12.md](ui-kontrahenci-2026-12.md).
