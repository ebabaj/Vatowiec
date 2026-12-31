# ADR-083: Szablony wydruków edytowane przez administratora instalacji

- **Status:** PRZYJĘTY — polecenie właściciela 2026-12-14: „dodaj wydruk księgi, ale pamiętaj, że ja chcę mieć możliwość
  edycji wszelkich wydruków bez konieczności ponownej kompilacji programu. Każdy admin instalacji powinien móc/umieć
  dostosować sobie wydruk.” Wybór języka szablonów, miejsca zapisu i ekranu — decyzje techniczne agenta opisane niżej.
- **Data:** 2026-12-14
- **Powiązane:** ADR-082 (księga przychodów i rozchodów, spis z natury §8), ADR-029 (ustawienia instalacji),
  ADR-064/065 (wizualizacja PDF faktur generatorem MF), ADR-074 (wizualizacja UPO), ADR-079 (standard ekranu).
- **Zmienione przez:** [ADR-111](ADR-111-wydruki-w-pdf.md) (2026-12-31) — wydruk zapisuje się od razu jako PDF, a nie HTML
  otwierany w przeglądarce. Szablony, zmienne i podział na strony bez zmian; nazwy plików niżej mają teraz `.pdf`.

## 1. Problem

Wydruki (księga, spis z natury, kolejne zestawienia) mają wygląd, który każde biuro chce dopasować: czcionka, układ,
nagłówek z danymi firmy, logo, dodatkowe pola, podpisy. Wygląd zaszyty w kodzie (`KpirInventoryPrint` w kliencie)
wymaga nowej wersji programu przy każdej poprawce.

## 2. Decyzja

1. **Wydruk = szablon HTML z wstawkami w języku Liquid.** Silnik: [Fluid](https://github.com/sebastienros/fluid)
   (`Fluid.Core` 3.0.1, licencja MIT; zależność Parlot 2.5.1 — BSD-3-Clause). Liquid to popularny, prosty język szablonów (zmienne
   `{{ firma.nazwa }}`, pętle `{% for wpis in strona.wiersze %}`, warunki `{% if %}`), z dokumentacją w sieci;
   szablon nie ma dostępu do kodu programu, bazy ani plików — tylko do danych, które program mu poda. Gotowy wydruk
   to plik HTML otwierany w przeglądarce (podgląd, druk, „Drukuj do PDF”), jak dotychczas.
2. **Szablon wbudowany i szablon instalacji.** Każdy rodzaj wydruku ma szablon domyślny wbudowany w program (zasób
   `Core.Infrastructure/Printing/Templates`). Administrator instalacji może go zastąpić własnym; własny szablon jest
   w bazie systemowej (`print.PrintTemplates`: kod wydruku, treść, wersja wiersza) i obowiązuje od razu dla wszystkich
   stanowisk i firm instalacji — bez kompilacji i restartu. „Przywróć domyślny” usuwa własny szablon. Każda zmiana
   ma niezmienny wpis w `audit.PrintTemplateChanges` (kto, kiedy, treść przed i po). Szablony są wspólne dla firm
   instalacji (dane firmy podaje program); osobne szablony firm — w razie potrzeby później.
3. **Dane wydruku tworzy serwer (API)** i tam renderuje szablon: wydruk firmy wymaga prawa odczytu danych (np.
   `ViewDocuments`), szablon czytany jest z bazy systemowej osobnym odczytem (bez łączenia baz). Zmienne mają polskie
   nazwy bez znaków diakrytycznych (`firma.nazwa`, `wpis.nr_dowodu`, `strona.suma_strony.razem_przychod`); kwoty
   przekazywane są jako liczby, formatują je filtry programu: `kwota` (1 234,56), `ilosc` (do 4 miejsc), `liczba`.
4. **Bezpieczeństwo:** tekst danych jest kodowany jako HTML (nazwa kontrahenta nie wstawi znaczników), limit długości
   szablonu (1 000 000 znaków), limity silnika (kroki, wielkość wyniku, kolekcje, zagnieżdżenie), czas renderowania
   do 60 s, bez `include`/`render` z plików. Zapis szablonu sprawdza składnię i próbne wydrukowanie na danych
   przykładowych — błędny szablon nie zostanie zapisany. Szablon pisze zaufany administrator instalacji; może użyć
   dowolnego HTML/CSS (także skryptu), wydruk otwiera się lokalnie w przeglądarce użytkownika.
5. **Ekran:** Ustawienia instalacji → „Wydruki” (tylko administrator instalacji, sprawdzany na serwerze): wybór
   wydruku, edytor treści, opis dostępnych zmiennych, operacje „Zapisz szablon”, „Podgląd” (szablon z edytora na danych
   przykładowych, bez zapisu), „Przywróć domyślny…”, „Zapisz do pliku” (`Dokumenty\VATowiec\Szablony wydruków`,
   z opisem zmiennych) / „Wczytaj z pliku…” (edycja w dowolnym edytorze tekstu), „Zamknij”. Instrukcja dla administratora: [docs/wydruki.md](../wydruki.md).
6. **Każdy nowy wydruk programu powstaje jako rodzaj wydruku z szablonem** (`PrintKinds`), nie jako HTML składany
   w kodzie. Pozostają poza szablonami: wizualizacja PDF faktur (generator MF bez zmian — ADR-064/065), podgląd JPK
   programem JpkViewer i wizualizacja UPO (`JpkUpoHtml`, ADR-074 — do przeniesienia na szablon w osobnym kroku).

## 3. Wydruki wdrożone z tym ADR

### 3.1. Księga przychodów i rozchodów (`kpir`)

Wzór z rozporządzeń (Dz.U. 2019 poz. 2544 — 17 kolumn do 2025 r.; Dz.U. 2025 poz. 1299 — 19 kolumn od 2026 r.):
strona tytułowa (imię i nazwisko albo firma, adres, rodzaj działalności), tabela kolumn wzoru roku i na każdej stronie
wiersze „Suma strony”, „Przeniesienie z poprzedniej strony”, „Razem od początku roku”; po każdym miesiącu podsumowanie
miesiąca (objaśnienia pkt 19) i — jak dopuszcza pkt 19 — sumy od początku roku. Wydruk obejmuje miesiące jednego roku
(`GET …/kpir/print?from=RRRRMM&to=RRRRMM`); przeniesienie na pierwszej stronie to sumy od 1 stycznia do miesiąca przed
pierwszym drukowanym. Podział na strony robi filtr `strony` (`{% assign strony = ksiega | strony: 25 %}` — liczba
wpisów na stronie i opcjonalnie `true` = każdy miesiąc od nowej strony), bo przeglądarka nie zna sum stron; sumy
liczy program, szablon tylko je pokazuje. Rodzaju działalności program nie zna — wpisuje się go w szablonie.
Plik: `Dokumenty\[Firma]\Raporty\KPiR\KPiR_RRRR-MM_RRRR-MM.html`.

### 3.2. Spis z natury (`kpir-inventory`)

Arkusz spisu (ADR-082 §8) — dotychczasowy wydruk z kodu klienta przeniesiony na szablon; drukuje stan formularza
(także niezapisany) przez `POST …/kpir/inventories/print`.

### 3.3. Rejestr VAT (`vat-register`, polecenie właściciela 2026-12-14: „Dodaj wydruk Rejestru VAT na szablonach”)

Wydruk ewidencji VAT (ADR-069) z ekranu DOKUMENTY → Rejestry VAT — **dokładnie te wiersze, które pokazuje ekran**:
strona (sprzedaż albo zakup), rejestr (albo wszystkie rejestry strony), miesiące, „tylko do JPK”, filtry i sortowanie
tabeli; bez sortowania — kolejność pliku JPK z Lp. (`VatJpkOrder`). Wiersze daje to samo zapytanie co ekran
(`VatEntryTableQuery.Page`), więc wydruk nie ma własnej kolejności ani reguł. `POST …/vat-register/entries/print`
(kryteria w treści z CSRF, jak wyszukiwanie; `ViewDocuments`), najwyżej 50 000 wierszy. Kwoty to pola ewidencji (pola K
JPK_V7) pod kodem pola (`w.kwoty.K_19`); szablon domyślny ma kolumny tylko dla pól użytych w drukowanych wierszach
(`ewidencja.kolumny`, opis po polsku jak nagłówki ekranu — `VatEntryTable.Label`), „VAT należny/naliczony razem”
i oznaczenia. Sumy (strony, przeniesienie, razem, miesiące, zestawienie pól) liczy program **bez wierszy FP** — tak jak
sumy ekranu i JPK (ADR-069 §7.10); wiersz FP jest na wydruku z dopiskiem „poza sumami”. Podsumowania miesięcy na
stronach są wtedy, gdy wydruk ma kilka miesięcy, a wiersze każdego miesiąca idą po kolei (np. kolejność JPK); przy innym
sortowaniu zostaje zestawienie miesięcy na końcu. Plik: `Dokumenty\[Firma]\Raporty\Rejestry VAT\Rejestr_VAT_<strona>[_<rejestr>]_RRRR-MM[_RRRR-MM].html`.

### 3.4. Ewidencja VAT w całości (`vat-records`, polecenie właściciela 2026-12-14: „Dodaj wydruk ewidencji na szablonach”)

Jeden wydruk całej ewidencji VAT miesięcy z ekranu Rejestry VAT (wybór właściciela: „Ewidencja VAT w całości”):
ewidencja sprzedaży i ewidencja zakupu ze **wszystkich rejestrów** w kolejności pliku JPK (`VatEntryTableQuery.Page`
bez filtrów i sortowania tabeli — wiersze i kolejność jak na ekranie), każda część z własnym podziałem na strony, sumą
strony, przeniesieniem i podsumowaniem miesięcy (ten sam model części co §3.3 — `VatRegisterPrintModel.Part`). Wiersze
spoza JPK (rejestr z odliczeniem 0%) są na wydruku z dopiskiem. Na końcu **podsumowanie pól deklaracji JPK_V7**
(P_10…P_48 bez P_39, P_68, P_69) liczone tym samym `JpkV7DeclarationCalculator` co generator JPK (ADR-075): tylko
wiersze idące do JPK, bez FP, każde pole zaokrąglone do pełnych złotych, oraz różnica P_38 − P_48. Podsumowanie **nie
pokazuje kwoty do zapłaty ani zwrotu** — nadwyżkę z poprzedniej deklaracji (P_39), ulgi kas i zwroty wpisuje
użytkownik dopiero przy tworzeniu pliku JPK. `GET …/vat-register/print?from=RRRRMM&to=RRRRMM` (`ViewDocuments`),
razem najwyżej 50 000 wierszy (więcej — 400 `vat_print_too_large`). Silnik dostał nazwane zestawy stron
(`PrintModel.NamedPages`): filtr `strony` dzieli obiekt według jego zmiennej `strona` (`sprzedaz`/`zakup`), więc
szablon może drukować kilka tabel ze stronami w jednym pliku. Plik: `…\Rejestry VAT\Ewidencja_VAT_RRRR-MM[_RRRR-MM].html`.

## 4. Konsekwencje

- Nowa zależność `Fluid.Core` (MIT) i `Parlot` (BSD-3-Clause) w `Vatowiec.Core.Infrastructure`; licencje w `licenses/`
  i `THIRD-PARTY-NOTICES.md`. Aktualizacje świadomie, z testami szablonów domyślnych.
- Zmiana nazw zmiennych w modelu wydruku psuje szablony instalacji — zmienne traktujemy jak kontrakt: dodajemy nowe,
  istniejących nie zmieniamy bez decyzji właściciela i notatki w instrukcji.
- Migracja bazy systemowej `PrintTemplatesAdr083` (dwie nowe tabele, wyzwalacz niezmienności audytu).
- Nowa wersja programu może poprawić szablon domyślny; szablonu zmienionego w instalacji nie zmienia (administrator
  porównuje go z domyślnym i przenosi zmiany sam).

## 5. Wdrożenie (2026-12-14)

- Silnik: `PrintEngine` (Core.Infrastructure/Printing) — jedyne miejsce renderowania szablonów, filtry programu, limity;
  rodzaje wydruków i dane przykładowe: `PrintKinds` (szablon domyślny `<kod>.liquid` i opis zmiennych
  `<kod>.zmienne.txt` jako zasoby wbudowane); szablon instalacji albo domyślny: `PrintTemplateStore`.
- Model danych: `KpirPrintModel` (strony z sumą strony, przeniesieniem i sumą od początku roku liczone w C#),
  `KpirInventoryPrintModel`; dane księgi: `KpirPrintService` (miesiące jednego roku, wzór roku z `IncomeTaxRules`,
  dane firmy — kontrahent 0 na ostatni dzień drukowanego okresu).
- API: `PrintTemplateEndpoints` (`/api/v1/installation/print-templates`: lista, odczyt, `PUT` z wersją wiersza i CSRF
  pod blokadą `SqlAppLock`, `DELETE` = przywróć domyślny, `POST …/preview`), `GET …/kpir/print`,
  `POST …/kpir/inventories/print`; błąd szablonu przy wydruku — 422 `print_template_failed` z odesłaniem do
  Ustawień instalacji → Wydruki.
- Rejestr VAT (§3.3): `VatRegisterPrintModel`, `VatRegisterPrintService`, `POST …/vat-register/entries/print`,
  operacja „Drukuj rejestr (HTML)” w Rejestrach VAT; test `VatRegisterPagesSumsWithoutFpAndUsedColumns`.
- Ewidencja VAT w całości (§3.4): `VatRecordsPrintModel`, `VatRecordsPrintService`, `GET …/vat-register/print`,
  operacja „Drukuj ewidencję VAT (HTML)” w Rejestrach VAT; test `VatRecordsBothSidesAndDeclarationLikeJpk`.
- Klient: Ustawienia instalacji → „Wydruki (szablony)” (`PrintTemplatesViewModel`, `PrintTemplatesView`), operacja
  „Drukuj księgę (HTML)” w widoku księgi i „Drukuj spis (HTML)” w spisie (pliki przez `PrintFiles`). Kod arkusza spisu
  w kliencie (`KpirInventoryPrint`) usunięto.
- Testy: `PrintTemplateTests` (szablony domyślne na danych przykładowych, filtry, kodowanie, limity, strony księgi),
  `PrintTemplatesDesktopTests` (ekran na atrapie API), `PrintTemplateApiSqlTests` (API, wersje, historia, prawa,
  wydruki firmy).
