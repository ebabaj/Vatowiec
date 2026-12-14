# ADR-083: Szablony wydruków edytowane przez administratora instalacji

- **Status:** PRZYJĘTY — polecenie właściciela 2026-12-14: „dodaj wydruk księgi, ale pamiętaj, że ja chcę mieć możliwość
  edycji wszelkich wydruków bez konieczności ponownej kompilacji programu. Każdy admin instalacji powinien móc/umieć
  dostosować sobie wydruk.” Wybór języka szablonów, miejsca zapisu i ekranu — decyzje techniczne agenta opisane niżej.
- **Data:** 2026-12-14
- **Powiązane:** ADR-082 (księga przychodów i rozchodów, spis z natury §8), ADR-029 (ustawienia instalacji),
  ADR-064/065 (wizualizacja PDF faktur generatorem MF), ADR-074 (wizualizacja UPO), ADR-079 (standard ekranu).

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
- Klient: Ustawienia instalacji → „Wydruki (szablony)” (`PrintTemplatesViewModel`, `PrintTemplatesView`), operacja
  „Drukuj księgę (HTML)” w widoku księgi i „Drukuj spis (HTML)” w spisie (pliki przez `PrintFiles`). Kod arkusza spisu
  w kliencie (`KpirInventoryPrint`) usunięto.
- Testy: `PrintTemplateTests` (szablony domyślne na danych przykładowych, filtry, kodowanie, limity, strony księgi),
  `PrintTemplatesDesktopTests` (ekran na atrapie API), `PrintTemplateApiSqlTests` (API, wersje, historia, prawa,
  wydruki firmy).
