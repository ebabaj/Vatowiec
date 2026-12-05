# ADR-060: pozycje karty kontrahenta na wspólnej tabeli i zwarty formularz pozycji

Data: 2026-12-05. **Status: PRZYJĘTY przez właściciela i wdrożony 2026-12-05** (polecenie właściciela;
rozwiązanie szczegółowe zaproponował agent).

Źródło: uwaga właściciela do zakładki Adresy karty kontrahenta: „poproszę tabelę edytowalną z adresami.
Możliwość otwarcia szczegółów powinna zostać, jedynie formularz nie tak rozwlekły. Zagospodaruj miejsce
rozsądnie. Nr domu nie potrzebuje całej linii — to zwykle góra 4 znaki.”

Rozszerza: ADR-057 (wspólne tabele, edycja w komórce), ADR-059 (karta kontrahenta, działania po prawej).
Nie zmienia: API pozycji (ADR-018/019), audytu, praw, kontroli wersji ani walidacji rachunków (ADR-025/026).

## 1. Decyzje

1. Zakładki **Adresy, Kontakty i Rachunki bankowe** pokazują pozycje na wspólnej tabeli (ADR-057):
   kolumny pod prawym przyciskiem nagłówka, szerokość i kolejność przeciąganiem (zapamiętane jak inne
   tabele: `ContractorAddresses`, `ContractorContacts`, `ContractorBankAccounts` w `TableCatalog`, prawo
   odczytu `ViewContractors`), sortowanie kliknięciem nagłówka, autofiltr, powiększenie. Lista „Dane
   szczegółowe” z jednym wierszem tekstu i stronami po 50 zniknęła.
2. **Edycja w komórce** (z prawem `EditContractors`; od ADR-062 także w podglądzie karty): podwójne kliknięcie komórki,
   zapis po zatwierdzeniu komórki (Enter, Tab, strzałka, wyjście z pola). Nie edytuje się w komórce:
   rodzaju adresu (wybór z listy), numeru rachunku (kontrola numeru, ostrzeżenia i propozycje NBP) ani
   wyniku kontroli — te w formularzu pozycji. W podglądzie karty tabela jest tylko do odczytu.
3. **Szczegóły zostają:** Enter / F2 / podwójne kliknięcie nieedytowalnej komórki / „Szczegóły (Enter)”
   otwiera pozycję w formularzu **pod tabelą**. Formularz jest zwarty: etykieta nad polem, pola w liniach
   o szerokości dopasowanej do treści — „Ulica | Nr domu | Nr lokalu”, „Kod pocztowy | Miejscowość | Kraj |
   Województwo”, „Obowiązuje od | Preferowany | Aktywny”; nr domu, nr lokalu i kraj są wąskie. Linie
   zawijają się w wąskim oknie. Błędy formularza — jedna linia pod polami.
4. **Działania w kolumnie po prawej** (ADR-059): „Dodaj adres / kontakt / rachunek (Ctrl+N)” — widoczne
   także w podglądzie: przełącza kartę w edycję na tej samej zakładce i otwiera nową pozycję;
   „Szczegóły (Enter)”, „Odśwież”, przy otwartej pozycji „Zapisz pozycję” (Ctrl+S) i „Anuluj pozycję”
   (Esc); na zakładce rachunków także „Rachunek w wykazie VAT (MF)” (data stanu nad tabelą). Kolumna
   operacji ma stałą szerokość (170 px, dłuższe etykiety w dwóch liniach) — nie przesuwa się między
   zakładkami. „Edytuj” z podglądu zostaje na bieżącej zakładce karty.
5. **Klawiatura:** po wejściu na zakładkę kursor jest na wierszu tabeli (strzałki chodzą po pozycjach);
   po otwarciu pozycji — w pierwszym polu formularza (ulica / nazwa kontaktu / numer rachunku); po zapisie
   lub anulowaniu wraca na wiersz (zapisana pozycja zostaje zaznaczona).

## 2. Zapis komórki i konflikt na poziomie pola

Zapis komórki używa **istniejącego** zapisu pozycji (`PUT …/contractors/{id}/{kind}/{detailId}`) —
z wersją wiersza, walidacją serwera i atomowym audytem `ContractorChanges`, bez nowego endpointu:

- klient bierze pozycję z wiersza tabeli, zmienia jedno pole i wysyła całość z wersją, którą widział;
- **konflikt wersji, a pole na serwerze ma tę samą wartość, którą widział użytkownik** (ktoś zmienił inne
  pole) — zapis ponawia się raz na świeżej wersji z serwera: zmienia się tylko to jedno pole, cudze
  zmiany zostają;
- **konflikt, a ktoś zmienił to samo pole** — niczego nie nadpisujemy; wartość zostaje w komórce
  z czerwoną ramką i komunikatem „Ktoś zmienił to pole w międzyczasie (teraz: …)”. Ponowne zatwierdzenie
  po odświeżeniu listy to świadoma decyzja użytkownika;
- błędy walidacji (serwera i lokalne, np. data) — wartość zostaje w komórce z komunikatem w dymku;
- ostrzeżenie rachunku (`bank_warning`) wymaga formularza: komunikat „otwórz pozycję (Enter)”.

Ustawienie „preferowany/domyślny” w komórce działa jak w formularzu: serwer atomowo odznacza poprzedni
w grupie, a tabela wczytuje się ponownie po każdym zapisie.

## 3. Wczytywanie, sortowanie, filtr

Pozycji jednego kontrahenta jest niewiele: tabela wczytuje wszystkie porcjami po 100 (API bez zmian,
limit bezpieczeństwa 2000) i sortuje oraz filtruje w pamięci (`LocalTable`, te same reguły co serwer).
Pod tabelą liczba pozycji („3 z 5 poz. (filtr)”).

## 3a. Poprawka wspólnych tabel: szerokości z definicji

Szerokości kolumn podane w `TableCatalog` (`TableColumn.Width`) były pomijane — każda kolumna bez
zapisanego układu dostawała 166 px (nazwa 266 px). Teraz szerokość startowa to `Width` z definicji
(`TableLayouts.DefaultWidth(TableColumn)`), a bez niej — jak dotąd. Dotyczy także DOKUMENTÓW, faktur
z KSeF, użytkowników, importów JPK i słowników (wąskie kolumny dat, kwot, rodzaju). Zapisane układy
użytkowników i instalacji mają pierwszeństwo jak wcześniej.

## 4. Pliki

- `SharedContracts/TableViews.cs` — definicje trzech tabel (`TableCatalog.ContractorDetails(kind)`).
- `Desktop/ViewModels/MainViewModel.DetailTable.cs` — `DetailTableRow`, wczytanie, sortowanie/filtr,
  `WriteDetailCell` z konfliktem pola.
- `MainWindow.axaml` — zakładki pozycji: tabela, zwarty formularz (style `field`, `detailForm`
  w `CardStyles.axaml`); `MainWindow.axaml.cs` — Enter na wierszu, kursor.

## 5. Testy

- `ContractorDetailTableTests` — zapis jednego pola z wersją; konflikt na innym polu (ponowienie na świeżej
  wersji, cudza zmiana zostaje) i na tym samym polu (bez zapisu, wartość i komunikat w komórce);
  błędna data nie jest wysyłana; podgląd bez edytowalnych komórek; sortowanie i filtr w pamięci.
- `WorkspaceUiTests` (natywne okno) — zakładka Adresy: tabela, działania po prawej, kursor na wierszu,
  Enter otwiera zwarty formularz (wąskie pole numeru domu, kursor w polu Ulica), Esc zamyka i wraca na
  wiersz; zrzuty `contractor-addresses.png`, `contractor-address-form.png`.
