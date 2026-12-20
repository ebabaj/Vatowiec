# Otwarty następca VATowca

**Chcesz zobaczyć program?** Pobierz wersję próbną z [wydań](https://github.com/ebabaj/Vatowiec/releases) i zainstaluj ją według
[instrukcji krok po kroku](docs/personal-windows-installation.md). To pełny VATowiec na jeden komputer z Windows 10/11 —
bez serwera i bez konfiguracji ([ADR-091](docs/adr/ADR-091-instalacja-na-jednym-komputerze.md)).

[Nowy interfejs i wspólne widoki tabel (ADR-042)](docs/table-views.md): menu,
podgląd kontrahentów, automatyczne stronicowanie i kolumny użytkownika/instalacji.
Standardowy Debug; migracja widoków tabel jest wdrożona na istniejącym
developerskim Network. Aktualizacja baz jest jawna, poza startem API.
Wszystkie bazy projektu są developerskie i mogą być resetowane/odtwarzane bez
osobnej zgody; zakres i zasady bezpieczeństwa opisuje [AGENTS.md](AGENTS.md).

[Dokumentacja prototypu LocalDB](docs/personal-localdb.md),
[pierwsze uruchomienie](docs/personal-first-run.md) i [cykl życia lokalnego serwera](docs/personal-running.md) — opisy techniczne.

Lokalne wydanie klienta Windows **0.1.0-preview**: [budowanie, instalacja i aktualizacja](docs/windows-release.md),
[przygotowanie serwera LAN/VPN](docs/server-lan-vpn.md). Instalator obejmuje tylko klienta,
bez API/SQL; [wyniki weryfikacji](docs/releases/0.1.0-preview.md).

Projekt wielostanowiskowej aplikacji księgowo-podatkowej dla polskich mikrofirm, w wersji próbnej.
Program prowadzi kartotekę kontrahentów, dokumenty (także pobrane z KSeF), ewidencję VAT z JPK_V7
wysyłanym do MF, księgę przychodów i rozchodów, ryczałt, zaliczki na podatek dochodowy i środki trwałe.
Każda firma ma osobną bazę SQL Server. Co zrobiono ostatnio i [czego jeszcze nie ma](#czego-jeszcze-nie-ma) — niżej.

**Podstawa projektu (M0).** Dodano CI ([.github/workflows/ci.yml](.github/workflows/ci.yml)),
[CONTRIBUTING.md](CONTRIBUTING.md) i [SECURITY.md](SECURITY.md).
[Tworzenie firmy z aplikacji](docs/company-provisioning.md) (ADR-044 krok 1) wykonuje
osobna usługa VATowiec Operations — uruchom ją obok API. Ta sama usługa wykonuje
[kopie zapasowe firm](docs/company-backups.md) z rotacją i harmonogramem (krok 2).
[Usuwanie firmy](docs/company-deletion.md) z kopią archiwalną (ADR-045) i
[odtwarzanie firmy z kopii](docs/company-restore.md) (ADR-044 krok 3) również wykonuje usługa.
Wszystkie funkcje M0 są wdrożone, pełny przebieg SQL: 141/141. Do formalnego zamknięcia
pozostaje próba dwóch operatorów na dwóch stanowiskach.
Stan i dowody: [SPECYFIKACJA.md §13](SPECYFIKACJA.md#m0--repozytorium-i-architektura).

## Prace z 14–20.12.2026: podatek dochodowy, środki trwałe i instalator

- **Forma opodatkowania, zamknięte okresy i składki ZUS** ([ADR-081](docs/adr/ADR-081-profil-podatkowy-okresy-i-skladki.md)).
  Okresy VAT i PIT zamyka użytkownik; program nie zgaduje tego z kalendarza.
- **Podatkowa księga przychodów i rozchodów** ([ADR-082](docs/adr/ADR-082-podatkowa-ksiega-przychodow-i-rozchodow.md))
  z wpisami z dokumentów i spisem z natury.
- **Zaliczki na podatek dochodowy** ([ADR-084](docs/adr/ADR-084-zaliczki-na-podatek-dochodowy.md)): skala, podatek liniowy,
  zaliczki uproszczone, wspólnicy spółki cywilnej.
- **Ryczałt od przychodów ewidencjonowanych** ([ADR-085](docs/adr/ADR-085-ryczalt-od-przychodow-ewidencjonowanych.md))
  z najmem prywatnym i zestawieniem rocznym do PIT-28.
- **Reguły podatkowe do zmiany bez nowej wersji programu** ([ADR-086](docs/adr/ADR-086-konfigurowalne-reguly-podatku-dochodowego.md),
  [instrukcja](docs/reguly-podatkowe.md)).
- **Środki trwałe, wyposażenie i amortyzacja** ([ADR-087](docs/adr/ADR-087-srodki-trwale-i-amortyzacja.md),
  [instrukcja](docs/srodki-trwale.md)).
- **Pliki JPK_PKPIR, JPK_EWP i JPK_ST** ([ADR-088](docs/adr/ADR-088-pliki-jpk-pkpir-ewp-st.md)) oraz
  [własne definicje plików JPK](docs/definicje-plikow-jpk.md) ([ADR-089](docs/adr/ADR-089-definicje-plikow-jpk.md)).
- **Wydruki z szablonów do zmiany przez administratora** ([ADR-083](docs/adr/ADR-083-szablony-wydrukow.md), [instrukcja](docs/wydruki.md)).
- **Import danych ze starego VATowca** ([ADR-080](docs/adr/ADR-080-import-danych-ze-starego-vatowca.md),
  [instrukcja](docs/import-ze-starego-vatowca.md)).
- **Zgłaszanie błędów z programu** ([ADR-090](docs/adr/ADR-090-zglaszanie-bledow.md), [instrukcja](docs/zglaszanie-bledow.md)).
- **Instalator pełnego programu na jeden komputer** ([ADR-091](docs/adr/ADR-091-instalacja-na-jednym-komputerze.md)).

Testy (2026-12-20): **1534 zaliczone, 0 błędów, 230 pominiętych** (SQL, natywne okno, pliki właściciela), osobno 48 testów
instalacji na jednym komputerze i próba prawdziwego instalatora. Pominięcie nie jest zaliczeniem.

### Czego jeszcze nie ma

- Korekty odliczenia VAT: roczna korekta proporcji i zmiana przeznaczenia (art. 90a, 90b i 91).
- Gotowego pliku PIT-28 (jest zestawienie roczne) i innych zeznań rocznych.
- Podpisu pliku metadanych JPK kartą wprost w programie (dziś podpis poza VATowcem).
- Wysyłki faktur do KSeF.
- Instalatora serwera dla wielu stanowisk.
- Rozrachunków, gospodarki magazynowej, kadr i płac — na przyszłość.
- Wtyczek.

## Prace z 2–13.12.2026: od dokumentów do JPK wysłanego do urzędu

**13 grudnia 2026 VATowiec po raz pierwszy wysłał prawdziwy plik JPK_V7K do Ministerstwa Finansów
(bramka produkcyjna) i sam odebrał UPO** — deklaracja przyjęta, kod bramki 200. Przebieg w całości
w programie: ewidencja VAT z dokumentów → plik JPK_V7 sprawdzony oficjalnym XSD → podpis pliku
metadanych → wysyłka przez usługę Operations → status i UPO pobrane automatycznie → UPO do obejrzenia
w układzie urzędowego poświadczenia.

### Co zrobiliśmy

- **Ewidencja VAT z dokumentów** ([ADR-069](docs/adr/ADR-069-ewidencja-vat-z-dokumentow.md)).
  DOKUMENTY → „Rejestry VAT”: rejestry ze słownika (Sprzedaż, Zakup, Samochód 50%, Bez prawa do
  odliczenia), „Do ewidencji” pojedynczo i zbiorczo (setki dokumentów naraz), podział faktury według dat
  sprzedaży pozycji, miesiąc ewidencji wybierany przez użytkownika, mapa „kategoria VAT + stawka → pola K”
  w słowniku, oznaczenia GTU/procedur/KSeF zapisane w wierszu, korekty, marża, ulga na złe długi
  (lista „90. dzień”), proporcja z art. 90, ponowny import JPK z rozstrzyganiem konfliktów. Mapa pól
  działa dla okresów od października 2020.
- **Generator JPK_V7M(3)/V7K(3)** ([ADR-075](docs/adr/ADR-075-generator-jpk-v7.md)). RAPORTY → „Plik JPK_VAT”:
  część ewidencyjna i deklaracyjna, korekty, walidacja oficjalnym XSD wbudowanym w program, plik
  w `Dokumenty\[Firma]\Raporty\JPK` i podgląd HTML programem JpkViewer. Porównanie z plikiem przyjętym
  wcześniej przez MF (10.2026): deklaracja i 3084 wiersze identyczne. Przed plikiem można sprawdzić
  **status VAT wszystkich dostawców** w MF/VIES (po jednym, z limitem 20 na minutę, bez zmian w danych).
- **Rejestr deklaracji i baza plików firmy** ([ADR-072](docs/adr/ADR-072-rejestr-wytworzonych-deklaracji.md),
  [ADR-073](docs/adr/ADR-073-magazyn-plikow-firmy.md)). RAPORTY → Deklaracje: numer, skrót pliku, status,
  UPO; także deklaracje wysłane innym programem (z pliku XML i UPO). Pliki w osobnej rocznej bazie
  `…_Pliki_RRRR`, objętej kopią i odtwarzaniem firmy.
- **Wysyłka do MF, status i UPO** ([ADR-076](docs/adr/ADR-076-wysylka-jpk-przez-bramke-mf.md),
  [ADR-074](docs/adr/ADR-074-status-i-upo-z-bramki-jpk.md)). „Wyślij do MF…”: podpis pliku metadanych
  profilem zaufanym albo podpisem kwalifikowanym (poza programem) lub danymi autoryzującymi; paczkę
  szyfruje API, wysyła wyłącznie usługa Operations; nowe prawo firmy „Wysyłka deklaracji”; środowisko
  TEST/PRODUKCJA w Ustawieniach instalacji. Przerwana wysyłka nigdy nie otwiera drugiej sesji bez
  sprawdzenia statusu. UPO przyjmowane tylko ze zgodnym skrótem pliku. **„Pokaż UPO”** otwiera UPO jako
  stronę HTML w układzie urzędowego poświadczenia MF (do druku i zapisu jako PDF).
- **Parametry podatkowe firmy** ([ADR-067](docs/adr/ADR-067-tp-urzedy-skarbowe-i-forma-jpk.md)). Urzędy
  skarbowe ze słownika MF, forma JPK (miesięczna/kwartalna), podmiot powiązany (TP) w kartotece
  przenoszony do dokumentów i JPK, kontakt „Dla JPK”, forma działalności.
- **Wizualizacja PDF** ([ADR-064](docs/adr/ADR-064-wizualizacja-pdf-faktur-ksef.md),
  [ADR-065](docs/adr/ADR-065-wizualizacja-pdf-dokumentow.md)). Faktury z KSeF generatorem MF (bez zmian
  w jego kodzie), z kodem QR; dokumenty z tabel — ze znakiem wodnym („WERSJA ROBOCZA” albo „KOPIA —
  NIE ORYGINAŁ Z KSeF”), nigdy z fałszywym kodem QR.
- **Rachunek bankowy dokumentu** ([ADR-066](docs/adr/ADR-066-rachunek-dokumentu-z-kartoteki.md)). Program
  sam nie wpisuje rachunku do dokumentu; domyślny rachunek z kartoteki tylko pokazuje. Rachunek podany
  w fakturze z FakturaXL/KSeF trafia do kartoteki sprzedawcy i do dokumentu.
- **Latarnia KSeF** ([ADR-068](docs/adr/ADR-068-latarnia-ksef.md)). Na pasku stanu informacja
  o przerwach i awariach KSeF z publicznej Latarni MF.
- **FakturaXL** ([ADR-053](docs/adr/ADR-053-integracja-fakturaxl.md)). Korekty z pozycjami „przed”
  i „po”, data nadania numeru KSeF jako czas polski, problem jednego dokumentu nie zatrzymuje pobrania.
- **Stabilizacja w trzech etapach** ([1](docs/stabilizacja-etap-1.md), [2](docs/stabilizacja-etap-2.md),
  [3](docs/stabilizacja-etap-3.md)). Integralność importów, obliczeń i plików XML; awaria jednej
  integracji nie zatrzymuje pozostałych (usługa Operations z granicami błędów i odzyskiwaniem Windows);
  jedno źródło wspólnych mechanizmów; ekrany klienta w osobnych modelach widoku. Do tego
  `Microsoft.Data.SqlClient` 7.1 bez zależności Entra ID ([ADR-077](docs/adr/ADR-077-sqlclient-7-1-przy-ef-core-10.md))
  i wspólna tabela idempotencji operacji ([ADR-078](docs/adr/ADR-078-tabela-idempotencji-operacji.md)).
- **Standard ekranów i tabel** ([ADR-079](docs/adr/ADR-079-standard-ekranu-tabel-i-edycji-komorek.md),
  [raport](docs/stabilizacja-etap-4-1-2.md)). Operacje w kolumnie po prawej, edycja w komórkach,
  kolumny pod prawym przyciskiem nagłówka (zapamiętane), autofiltr, liczba wierszy i ID zaznaczonego
  rekordu na pasku stanu, nagłówki po polsku (kody pól tylko w dymku), wspólny okres ekranów.
  Formularz dokumentu według makiety właściciela: nagłówek w jednym rzędzie, okienka stron z rachunkiem,
  pozycje w tabeli z wierszem „Razem”; widoczność pól i precyzja ilości/ceny w Ustawieniach firmy →
  Dokumenty.

Testy (2026-12-13): build bez błędów i ostrzeżeń, **1045 zaliczonych, 0 błędów, 210 pominiętych**
(SQL, natywne okno, pliki właściciela). Pełny przebieg SQL (`DatabaseTools test`): 184/185 — jedyny błąd
(oczekiwana nazwa ostatniej migracji w teście) poprawiony, ten zestaw ponownie 16/16;
formatowanie bez uwag. Pominięcie nie jest zaliczeniem.

## Prace z 22.11–1.12.2026: co zrobiliśmy i czego nie sprawdziliśmy

Po wdrożeniu funkcji M0 doszły: certyfikat serwera, wspólne kursy NBP,
dokumenty, importy z JPK i FakturaXL, skrzynka faktur z KSeF oraz historia
nazwy kontrahenta.
Decyzje i szczegóły są w ADR; tu tylko skrót.

### Co zrobiliśmy

- **Certyfikat serwera w sieci prywatnej** ([ADR-047](docs/adr/ADR-047-certyfikat-serwera-w-sieci-prywatnej.md),
  [instrukcja](docs/server-certificate.md)). Tryb A to własny certyfikat.
  Tryb B to CA instalacji w usłudze Operations i parowanie stanowiska kodem
  albo plikiem połączenia.
- **Kursy NBP w bazie systemowej** ([ADR-048](docs/adr/ADR-048-publiczne-dane-referencyjne-w-bazie-systemowej.md)).
  Usługa Operations pobiera codziennie od 13:00 tabele A, B i C i nadrabia
  przerwy. Firma ustawia tylko, które waluty widzi. Pierwszy prawdziwy przebieg
  ujawnił fałszywe odpowiedzi 404 serwera NBP; teraz są ponawiane.
- **Dokumenty** ([ADR-049](docs/adr/ADR-049-tabela-dokumentow.md)). Tabele
  faktury według FA(3), 14 edytowalnych słowników, kartoteka towarów, prawa
  „Odczyt dokumentów” i „Edycja dokumentów”, historia zmian. Ekrany: lista
  i formularz dokumentu, słowniki, towary.
- **Historia danych kontrahenta** ([ADR-050](docs/adr/ADR-050-historia-danych-kontrahenta.md)).
  Własna firma to kontrahent 0; jest numer EORI. Nazwa i adresy mają datę
  „obowiązuje od”, a dokument pokazuje nazwę i adres strony z dnia wystawienia
  (lista dokumentów i zakładka „Strony”). W karcie kontrahenta jest zakładka
  „Historia nazwy”. Zmiana, która dotyczy zapisanych dokumentów, pokazuje ich
  listę i wymaga potwierdzenia. Importy zakładają nowych kontrahentów
  z wersjami nazwy z dat dokumentów.
- **Import rejestru VAT z JPK_V7M/V7K** ([ADR-051](docs/adr/ADR-051-import-rejestru-vat-z-jpk.md)).
  Warianty 2 i 3, podgląd przed zapisem, zakładanie brakujących kontrahentów.
  Opcjonalnie adres z GUS w tle; gdy GUS zwróci kilka podmiotów, program
  porównuje nazwy i w razie wątpliwości daje wybór.
- **Import faktur sprzedaży z JPK_FA** ([ADR-052](docs/adr/ADR-052-import-faktur-z-jpk-fa.md)).
  Warianty 3 i 4: pozycje, stopka VAT, adnotacje, korekty. Brakujące w pliku
  pola stopki są uzupełniane z pozycji.
- **Integracja z FakturaXL** ([ADR-053](docs/adr/ADR-053-integracja-fakturaxl.md)).
  Token osobno dla każdej firmy. Pobranie miesiąca (przychody i koszty)
  z podglądem przed zapisem. „Dodaj do kosztów” dla faktur z KSeF czekających
  w FakturaXL.
- **Sesja przedłużana pracą** ([ADR-054](docs/adr/ADR-054-sesja-przedluzana-praca.md)).
  Wylogowanie po 30 minutach bezczynności, najpóźniej 12 godzin po zalogowaniu.
- **Skrzynka faktur z KSeF** ([ADR-055](docs/adr/ADR-055-skrzynka-faktur-ksef.md)).
  Token osobno dla każdej firmy. Usługa Operations co ustawioną liczbę minut
  pobiera tylko nowe faktury sprzedaży i kosztów. Oryginał XML jest niezmienny.
  Faktury do dokumentów dodaje się ręcznie (DOKUMENTY → Faktury z KSeF).
- **Tytuł okna, menu IMPORTY i POMOC, pulpit, numer wersji** ([ADR-056](docs/adr/ADR-056-tytul-menu-pulpit-i-wersja.md)).
  Tytuł „VATowiec — nazwa firmy”. Po otwarciu firmy pusty pulpit; kartoteki
  z menu. POMOC → O programie (wersje programu, serwera i baz) i Licencje.
  Wersja `wydanie.poprawka.wersja bazy`, pierwsza `0.1.1`.
- **Wspólne tabele — krok 1** ([ADR-057](docs/adr/ADR-057-wspolne-tabele-i-edycja-w-komorkach.md)).
  Nowy wygląd tabel, wiersz na dwa wiersze tekstu z dymkiem tylko przy ucięciu,
  kolumny pod prawym przyciskiem na nagłówku (zamiast zębatki), suwak powiększenia 60–150%.
  Krok 2: sortowanie kliknięciem nagłówka (Shift — kolejny poziom) po stronie serwera
  i jedna lista doczytywana przy przewijaniu zamiast stron (kontrahenci, kursy).
  Krok 3: autofiltr — lejek w nagłówku, lista wartości z liczbami, „(puste)”,
  zakresy dat i liczb; filtrowanie po stronie serwera.
  Krok 4: edycja w komórkach kartoteki kontrahentów — podwójne kliknięcie, zapis pola
  w tle, konflikt tylko na tym samym polu (okno porównania), ostrzeżenie z prawem
  AcceptWarnings zapisuje się od razu ze znacznikiem w komórce.
  Krok 5: DOKUMENTY i Faktury z KSeF na wspólnej tabeli — miesiąc „◀ grudzień 2026 ▶”
  (opcjonalnie zakres), podział według daty wystawienia, operacji albo otrzymania
  (zapamiętany), dokumenty bez tej daty zawsze na górze; sortowanie, autofiltr i doczytywanie.
  Krok 6a: słowniki dokumentów i towary na wspólnej tabeli (etykiety wyborów i wskazań,
  sortowanie i autofiltr po stronie serwera, doczytywanie).
  Krok 6b: użytkownicy instalacji (bez stron) i importy JPK na wspólnej tabeli — sortowanie
  i autofiltr w pamięci (listy wczytywane w całości).
- **Kartoteka kontrahentów tylko z kodem, „Nowy” od NIP** ([ADR-058](docs/adr/ADR-058-kartoteka-kontrahentow-z-kodem.md)).
  Kod (nazwa skrócona) jest opcjonalny i nadaje go użytkownik; w kartotece są tylko
  kontrahenci z kodem, pozostali (np. z importu) — w bazie, przy dokumentach
  („Pokaż także spoza kartoteki”). „Nowy”: NIP lub numer VAT UE → baza firmy, potem
  GUS/VIES; bez NIP — ręcznie. „Zapisz w kartotece…” także przy stronie dokumentu.
- **Karta kontrahenta** — czytelny układ, działania w kolumnie po prawej, sprawdzanie w rejestrach bez zapisu z automatycznym uzupełnieniem szkicu w edycji, kursor na wierszach listy ([ADR-059](docs/adr/ADR-059-czytelna-karta-kontrahenta.md)).
  Nagłówek z nazwą i jedną linią faktów, etykiety po lewej, sekcje; w podglądzie wartości
  jak tekst (bez ramek), ukryte przyciski edycji.
- **Pozycje karty kontrahenta** — adresy, kontakty i rachunki w edytowalnej tabeli, szczegóły w zwartym formularzu pod tabelą ([ADR-060](docs/adr/ADR-060-tabela-pozycji-karty-kontrahenta.md)).
- **Aktywna komórka, karta z dokumentu, okienka stron** — F2 i pisanie edytują aktywną komórkę tabeli; „Zapisz w kartotece…” otwiera kartę kontrahenta z kursorem w polu Kod i wraca do dokumentu; okienka „Sprzedawca” i „Nabywca” ([ADR-061](docs/adr/ADR-061-aktywna-komorka-i-karta-z-dokumentu.md)).
- **Tożsamość kontrahenta i komórki adresu** — NIP/IDWew kontrahenta z dokumentami bez zmiany (komunikat: załóż nowego), stały znak ⚠ przy błędnym numerze, edycja adresu rejestrowego w tabeli, podgląd karty z podsumowaniem nad zakładkami ([ADR-062](docs/adr/ADR-062-tozsamosc-kontrahenta-i-komorki-adresu.md)); propozycja jednego numeru podatkowego ([ADR-063](docs/adr/ADR-063-jeden-numer-podatkowy-kontrahenta.md)).

Testy (2026-12-01, zestaw jak w CI): build bez błędów i ostrzeżeń,
**660 zaliczonych, 0 błędów, 160 pominiętych** (SQL, natywne okno, LocalDB);
formatowanie bez uwag. Pełny przebieg SQL (2026-12-01): **154/154,
0 pominiętych**. Pominięcie nie jest zaliczeniem.

### Czego nie sprawdziliśmy (stan na 1.12.2026)

- **KSeF na prawdziwej usłudze — ani TEST MF, ani produkcja.** Pobieranie
  i odczyt FA(3) sprawdzono tylko na atrapie MF. Programu próbnego na TEST MF
  nie uruchomiliśmy, bo zablokowały go zabezpieczenia środowiska agenta.
  Czeka na właściciela: token z prawem odczytu faktur, pierwsze pobranie
  i dodanie kilku faktur do dokumentów (ADR-055 pkt 9). Logowania certyfikatem
  i wysyłki do KSeF nie ma.
- **FakturaXL tylko częściowo.** Na koncie właściciela pobrano miesiące
  2026-02 do 2026-04 i zapisano 2026-03. Na prawdziwym koncie nie odnotowano
  „Dodaj do kosztów” (jedyny zapis do FakturaXL) ani ponownego pobrania
  miesiąca, które nadpisuje dokumenty zmienione w FakturaXL. Nie wiadomo, czy
  da się odróżnić paragony fiskalne od niefiskalnych.
- **JPK z jednego źródła.** Wszystkie próbne pliki JPK_FA pochodzą z FakturaXL
  i jednej firmy; plików z innych programów nie sprawdzaliśmy. Nie ma pełnej
  walidacji XSD, tylko kontrola struktury, dat, kwot i sum kontrolnych.
- **JPK_FA zakupów z FakturaXL importuje się błędnie jako sprzedaż.** To
  świadoma decyzja (ADR-052 pkt 7.1): takich plików nie importujemy. W bazie
  developerskiej firmy zostało 30 takich dokumentów (import nr 5) do
  ewentualnego usunięcia.
- **GUS przy imporcie.** Działa tylko w trybie produkcyjnym GUS. Kolejka jest
  w pamięci, więc po restarcie API uzupełnianie trzeba wznowić z ekranu
  importu. W ADR nie ma wyników dużego importu z produkcyjnym GUS.
- **Dokumenty bez kontroli treści — celowo.** Program nie sprawdza zgodności
  kwot ani wymagalności pól FA(3). Nie ma jeszcze budowy pliku FA(3) z tabel,
  więc nie sprawdziliśmy, że da się z nich zbudować poprawny XML.
- **Historia nazwy (ADR-050) — bez próby w oknie.** Zakładkę „Historia nazwy”
  i dane stron w formularzu dokumentu sprawdzono testami modelu widoku i API,
  nie w uruchomionym programie. Nazwa jest teraz kolumną wyliczaną funkcją SQL;
  przy kilku tysiącach kontrahentów sortowanie i szukanie po nazwie może
  działać wolniej — nie mierzyliśmy tego. Importy dodają wersje nazwy tylko
  nowym kontrahentom; nazw już zapisanych kontrahentów nie zmieniają.
- **Ekrany.** Testy automatyczne obejmują modele widoku na atrapie API.
  Natywne testy okna (`VATOWIEC_REAL_UI=1`) są pomijane w zwykłym przebiegu
  i w CI.
- **Certyfikat serwera.** Sprawdzony testami na Windows; próby na dwóch
  fizycznych stanowiskach w sieci nie odnotowano. Certyfikat z pliku PFX dla
  serwera Linux i planowa rotacja CA są poza pierwszym wydaniem.
- **Z M0 nadal otwarte:** próba dwóch operatorów na dwóch stanowiskach
  i uruchomienie na Linuksie.

Standardowe warunki finansowe kontrahenta (ADR-031):
Zakładka Finansowe: niezależne Sprzedaż/Zakup, opcjonalne warunki płatności,
waluta i rabat oraz wielowalutowe limity. Otwarty słownik sposobów płatności,
rowversion, idempotencja i atomowy audyt. Zapis finansów zachowuje szkic danych
głównych. Brak ustawienia waluty nie podstawia PLN. Migracja addytywna bez resetów.
Nie ma jeszcze dokumentów, sald ani wykorzystania limitu.
[Instrukcja i wyniki](docs/contractor-finance.md).

REGON, KRS, BDO i chroniony PESEL (ADR-030):
Opcjonalne teksty w danych głównych, jawna normalizacja i kontrola sum REGON/PESEL,
ostrzeżenia, rowversion i atomowy audyt. Odczyt/edycja PESEL wymaga osobnego prawa
firmy ManageContractorPesel; istniejące konta nie otrzymują go automatycznie.
Wyszukiwanie w SQL przez POST z CSRF, bez numerów w URL. Migracje addytywne
zachowały istniejące dane. [Instrukcja i wyniki](docs/standard-identifiers.md).

Ustawienia GUS/MF/VIES w Avalonia (ADR-029):
Administrator instalacji wybiera TEST/PRODUKCJA i oficjalne URL obu środowisk
w Ustawieniach instalacji → Integracje zewnętrzne; MF ma także osobne URL WL2.
Publiczna konfiguracja jest w System, z rowversion i trwałym audytem. Zapis działa
bez restartu API i bez user-secrets. Domyślnie TEST; PRODUKCJA wymaga jawnego
potwierdzenia. Wspólny klucz GUS nadal jest szyfrowany DPAPI/Data Protection.
MF/VIES/DataPort pozostają niezależne. Nie wykonano
zapytań produkcyjnych. [Rola administratora, konfiguracja i ręczne próby](docs/production-registries.md).

Urzędowe reguły VAT UE (ADR-027): format BE ograniczony do
pierwszej cyfry 0/1, nowe sumy FI/HR, pozostałe 25 prefiksów format-only / Unknown.
Zachowano krajowy PL NIP, EL/XI, API, UI, ostrzeżenia i historię reguł. Nowe wersje
od 23.10.2026; bez czyszczenia kont i baz. [Źródła, porównanie i testy](docs/tax-rules/vat-eu-2026-10-23.md).

IbanNet i podgląd banku z NBP EWIB (ADR-026): w zakładce
Rachunki bankowe przycisk **Sprawdź numer** pokazuje kontrolę NRB/IBAN lub
niezweryfikowany format spoza IBAN, normalizuje spacje/myślniki w polu i dla
poprawnego polskiego numeru pobiera propozycje banku/BIC z EWIB przez API.
Puste pola uzupełnia automatycznie, inne wymagają jawnego zastąpienia; kilka BIC
wymaga wyboru. Podgląd zmienia tylko szkic. Ostrzeżenia można świadomie zaakceptować
z osobnym uprawnieniem i audytem. Kontrola nie potwierdza istnienia rachunku,
właściciela, banku ani BIC. [Instrukcja i wyniki](docs/contractors.md),
[licencja Apache-2.0 i autor](licenses/THIRD-PARTY-NOTICES.md).

Moduł walut (ADR-024): każda firma ma lokalny
słownik 149 walut, ustawienia A/B/C, kursy decimal i niezmienną historię.
W Avalonia wybierz **Słowniki → Waluty i kursy NBP**: konfiguracja, filtry,
ręczny import najnowszych publikacji lub okresu oraz jawne rozstrzyganie konfliktów.
Domyślnie EUR/USD/GBP/CHF z A; PLN bez pobierania. Nie ma harmonogramu ani
reguł doboru kursu do faktur. [Instrukcja, API i wyniki](docs/currencies-and-nbp.md).
Walutę identyfikuje wyłącznie niezmienne Code char(3) PK; kursy wskazują
CurrencyCode FK i zachowują własne bigint Id. Reset objął tylko moduł walutowy,
bez mapowania starych identyfikatorów i bez zmian konfiguracji DataPort.

Formularz kontrahenta
ma Dane główne, Adresy, Kontakty i Rachunki bankowe. Można wybierać grupę,
dodawać rodzaje adresów, edytować szczegóły i atomowo zmieniać preferencje.
TaxId/VatEuId/KsefIdWew są edytowalne z normalizacją, wersjonowanymi regułami
i świadomą akceptacją ostrzeżeń. Zakładka Weryfikacje obejmuje ręczne MF/WL2,
VIES i GUS, z historią środowiska i bez automatycznego nadpisywania danych.
Domyślnie Test; TEST/MOCK nie stanowią produkcyjnego potwierdzenia urzędowego.
[Konfiguracja, algorytmy i instrukcja](docs/identifiers-and-registries.md).
Działa osobny [DataPort](docs/dataport.md): szyfrowany klucz firmy, ręczne pobranie
danych pośrednika i selektywny import do szkicu. Rzeczywista usługa DataPort jest
oddzielna od oficjalnych rejestrów TEST; automatyczne próby wyłącznie na atrapach.
Błędny IBAN lub format spoza standardu wymaga świadomej, audytowanej akceptacji
przez uprawnioną osobę. W etapie ADR-021 bazy i kartoteki zachowano; jawnie dodano
słownik reguł w System i historię weryfikacji w każdej bazie firmy, po backupach.
W ADR-022 dodano konfigurację DataPort po kolejnych zweryfikowanych kopiach;
za zgodą właściciela pełny runner ponownie zainicjalizował demonstracyjne dane
i konta. Nie odtwarzano samych baz ani historycznych identyfikatorów.

Wymagania produktu: [SPECYFIKACJA.md](SPECYFIKACJA.md).
Architektura i granice modułów: [ADR-013](docs/adr/ADR-013-architektura-modularnego-monolitu.md).
Model i izolacja firm: [ADR-014](docs/adr/ADR-014-database-per-company.md).
[ADR-005](docs/adr/ADR-005-izolacja-firm-i-pierwszy-model.md) jest historyczny.
Plan baz, konfiguracja i testy: [database-per-company](docs/database-per-company.md).
Logowanie dwóch kont i test odmowy dostępu: [instrukcja](docs/authentication.md),
[ADR-015](docs/adr/ADR-015-identity-i-autoryzowany-wybor-bazy.md).
Scenariusz okienkowy operatora i czytelnika: [desktop](docs/desktop.md),
[ADR-016](docs/adr/ADR-016-desktop-logowanie-i-kontekst-firmy.md).
Dodawanie, edycja, filtry i konflikt dwóch okien: [kartoteka](docs/contractors.md),
[ADR-017](docs/adr/ADR-017-kartoteka-kontrahentow-i-audyt.md).

## Wymagane narzędzia

- Windows (na nim sprawdzamy ten etap).
- [.NET SDK 10.0.402](https://dotnet.microsoft.com/download/dotnet/10.0) lub nowsza
  poprawka z pasma 10.0.4xx, zgodnie z `global.json`. Potrzebny jest SDK, nie sam runtime.
- [Visual Studio Code](https://code.visualstudio.com/) i bezpłatne rozszerzenie
  **C#** firmy Microsoft (`ms-dotnettools.csharp`). VS Code zaproponuje je po
  otwarciu katalogu. Rozszerzenie nie jest konieczne do poleceń w terminalu.
- Dostęp do nuget.org podczas pierwszego pobrania pakietów.
- Git do pracy z repozytorium.

Do pełnych testów SQL potrzebny jest lokalny **SQL Server 2025 Express**,
instancja `localhost\SQLEXPRESS`, Windows Authentication i trzy jawnie dozwolone
bazy demonstracyjne. Pełny runner czyści ich fikcyjne fixture przez DML, bez DROP/CREATE. SQL nie jest potrzebny
do kompilacji, generowania migracji/skryptów, testów bez bazy ani startu okna.
Nie trzeba instalować szablonów Avalonia ani dodatkowych workloadów .NET.
Avalonia i EF Core pobierają się jako pakiety NuGet; lokalne narzędzie `dotnet-ef`
10.0.13 jest przypięte w `dotnet-tools.json`.
Docelowa architektura uwzględnia Linux, ale uruchomienie na nim nie zostało
jeszcze zweryfikowane; zależności systemowe opisuje
[dokumentacja Avalonia](https://docs.avaloniaui.net/docs/get-started/).

## Pierwsze uruchomienie w Visual Studio Code

Otwórz główny katalog repozytorium przez **File → Open Folder** albo `code .`.
Wybierz **Terminal → New Terminal**. Polecenia poniżej wykonuj z katalogu
zawierającego `Vatowiec.slnx`.

```powershell
dotnet --info
dotnet restore Vatowiec.slnx
dotnet build Vatowiec.slnx --no-restore
dotnet test Vatowiec.slnx --no-build
```

API korzysta z lokalnego certyfikatu HTTPS. W swoim terminalu PowerShell
(poza piaskownicą agenta) sprawdź, czy certyfikat istnieje i jest zaufany:

```powershell
dotnet dev-certs https --check --trust
```

Jeśli polecenie zgłasza brak certyfikatu lub brak zaufania, wykonaj:

```powershell
dotnet dev-certs https --trust
```

Windows może wyświetlić prośbę o zaufanie certyfikatowi deweloperskiemu
`localhost` — potwierdź ją. Następnie ponownie wykonaj
`dotnet dev-certs https --check --trust`; polecenie powinno potwierdzić ważny,
zaufany certyfikat i zakończyć się kodem 0. Uruchom ponownie API i otwórz
`https://localhost:7243/api/v1/status` w przeglądarce.

Nie trzeba uruchamiać terminala jako administrator. Jeśli zaufanie blokuje
polityka organizacji, przekaż komunikat administratorowi. Certyfikat służy
lokalnemu środowisku programisty. Nie dodawaj jego plików ani haseł do
repozytorium. Szczegóły: [dokumentacja dotnet dev-certs](https://learn.microsoft.com/dotnet/core/tools/dotnet-dev-certs).

### Serwer API

```powershell
dotnet run --project src/Server/Api --launch-profile https
```

Sprawdź w przeglądarce:

- `https://localhost:7243/api/v1/status` — informacja o etapie aplikacji;
- `https://localhost:7243/health` — `Healthy`, czyli działający proces API;
- `https://localhost:7243/openapi/v1.json` — dokument OpenAPI w Development.

OpenAPI jest dokumentem JSON; nie instalujemy osobnego interfejsu Swagger UI.
`/health` nie sprawdza SQL Server. API nie potrzebuje adresu bazy do startu.
Profil uruchomienia wiąże serwer wyłącznie z localhost; HTTP na porcie 5243
przekierowuje do HTTPS. Zatrzymaj serwer przez `Ctrl+C`.

### Aplikacja desktopowa

W drugim terminalu:

```powershell
dotnet run --project src/Desktop
```

Otworzy się ekran logowania. Wpisz `operator.m0` i hasło z lokalnej konfiguracji,
wybierz firmę A lub B i kliknij **Pokaż kontrahentów / odśwież**. Przyciski
**Zmień firmę** i **Wyloguj** działają bez restartu. Klient komunikuje się wyłącznie
z API HTTPS, domyślnie `https://localhost:7243`; adres można zmienić w oknie
lub przez `VATOWIEC_API_URL`. Cookie i tokeny pozostają w pamięci.
W A operator może użyć **Nowy (Ctrl+N)** lub **Edytuj (F2)**; w B ma tylko odczyt.
Po zapisie wyszukaj pozycję albo odśwież listę. Szczegóły haseł, odmów dostępu i błędów:
[instrukcja desktopu](docs/desktop.md), [kartoteka i konflikt](docs/contractors.md).

### Skróty i debugowanie

`Ctrl+Shift+B` buduje solution. W panelu **Run and Debug** wybierz konfigurację
**API** lub **Desktop** i naciśnij `F5`. Konfiguracja API używa tych samych
lokalnych adresów HTTPS/HTTP co powyższy profil; wcześniej zaufaj certyfikatowi.
Zadanie **test** jest dostępne przez **Terminal → Run Task**.

## Struktura i zależności

```text
src/
  Modules/Core/
    Domain/           # katalog, profil firmy, kontrahenci; bez ORM
    Application/      # kontrakty aplikacyjne: kontekst firmy, walidatory, uprawnienia
    Infrastructure/   # dwa konteksty EF, rozłączne mapowania i migracje
  Server/Api/         # host, Identity/cookie/CSRF, autoryzowany odczyt firm
  Server/Operations/  # usługa VATowiec Operations: tworzenie baz firm (ADR-044)
  Desktop/            # Avalonia UI
  SharedContracts/    # DTO publicznego API
tests/Vatowiec.Tests/  # testy domeny/API i jawnie włączane testy SQL
docs/adr/             # decyzje architektoniczne
tools/database/       # narzędzie lokalnego wdrożenia, weryfikacji i pełnych testów SQL
```

Application zależy od Domain; Infrastructure od Application. API składa serwer
i korzysta z kontraktów. Desktop ma dostęp wyłącznie do SharedContracts.
Nie ma bezpośredniego dostępu klienta do SQL Server.

## Persystencja database-per-company

`SystemDbContext` zawiera centralny katalog firm, wskazania baz, Identity,
przypisania/uprawnienia użytkowników i sesje.
`CompanyDbContext` zawiera lokalny profil i kontrahentów jednej firmy.
Audyt kartoteki jest atomowy w audit.ContractorChanges bazy firmy; security.Installation
przechowuje trwałą przestrzeń identyfikatorów aktorów. Provisioning z aplikacji i audyt księgowy/backup/restore pozostają kolejnymi
zadaniami. W bazie systemowej nie ma kartoteki kontrahentów
ani dokumentów księgowych.

API czyta `ConnectionStrings__VatowiecSystem` z konfiguracji serwera.
appsettings.Development.json wskazuje lokalną Vatowiec_System przez Windows
Authentication z Encrypt=True; poza Development połączenie jest puste. Stary klucz
`ConnectionStrings__Vatowiec` jest ignorowany. Nie ma domyślnej bazy firmowej.
API korzysta z resolvera po uwierzytelnieniu sesji i sprawdzeniu CompanyAccess.
Resolver tworzy osobny kontekst i weryfikuje rzeczywisty profil oraz schemat SQL.
Bezpośrednia rejestracja DI nadal odmawia kontekstu firmy bez jawnego wyboru.
Sekrety i połączenia nie trafiają do klienta Avalonia.

Każdy kontekst ma własną historię migracji i snapshot. Fabryki projektowe
generują model i SQL bez połączenia z bazą. Polecenia offline i powtarzalne
wdrożenie Vatowiec_System oraz dwóch baz firmowych opisuje
[instrukcja](docs/database-per-company.md).

Dotychczasowa migracja i snapshot Vatowiec_Dev są zachowane bez zmiany treści
w `Persistence/LegacyMigrations`, poza kompilacją i historią nowych kontekstów.
Nie uruchamiaj nowych migracji w Vatowiec_Dev ani historycznego Down.
Stara baza została usunięta za zgodą użytkownika po sprawdzeniu przeznaczenia,
archiwalnej migracji i braku rekordów. Nie kopiowano danych.

Pozostają trzy bazy testowe projektu: Vatowiec_System (katalog i lokalizacje)
oraz Vatowiec_Company_A_Dev/B_Dev (osobne profile i kontrahenci). Każda ma własną
__EFMigrationsHistory. Dane demonstracyjne nie zawierają autentycznych identyfikatorów.

## Sprawdzanie zmian

```powershell
dotnet build Vatowiec.slnx -c Debug --no-restore
dotnet test Vatowiec.slnx -c Debug --no-build --filter "FullyQualifiedName!~Personal"
dotnet format Vatowiec.slnx --verify-no-changes --no-restore
```

To ten sam zestaw, który wykonuje [CI](.github/workflows/ci.yml); filtr pomija
testy instalacji na jednym komputerze (wymagają LocalDB 2025). Testy offline weryfikują rozłączne modele,
lokalny profil/FK, historie i SQL migracji, zgodność snapshotów, odmowę bez
wyboru bazy, izolację scope, politykę połączeń, filtry, kontrolę zapisu i host API.
Testy wymagające SQL, natywnego okna lub LocalDB są pomijane bez jawnych zmiennych
`VATOWIEC_*` ([lista w CONTRIBUTING.md](CONTRIBUTING.md#testy)).

Przebieg z 2026-12-01: **660 zaliczonych, 0 błędów, 160 pominiętych** (pominięte są
m.in. testy SQL, które uruchamia runner). Pełny przebieg SQL:

```powershell
dotnet run --project tools/database/Vatowiec.DatabaseTools -c Debug --no-build -- test
```

Runner tworzy tymczasowe puste bazy `Vatowiec_System_Test` i `Vatowiec_Company_A_Test/B_Test`
dla testów niszczących, uruchamia wszystkie testy SQL bez pominięć, sprawdza sprzątanie
i usuwa bazy testowe. **Prawdziwe bazy developerskie (konta, firmy, dane demonstracyjne)
nie są czyszczone.** Wynik 2026-12-01: **154/154 testów SQL, 0 pominiętych**.
Raport TRX: TestResults. [Instrukcja testów](docs/database-per-company.md#testy).
Pominięcie nie jest zaliczeniem.

## Logowanie demonstracyjne

Konta operator.m0 (A i B) i czytelnik.m0 (tylko profil A) są w Vatowiec_System.
Hasła pochodzą z lokalnego user-secrets poza repozytorium. Uruchom API poleceniem
opisanym wyżej, a w drugim terminalu wykonaj:

```powershell
dotnet run --project tools/database/Vatowiec.DatabaseTools --no-build -- verify-users
```

Narzędzie używa dwóch osobnych magazynów cookie, pobiera CSRF, loguje oba konta,
sprawdza odczyt A oraz 403 dla próby czytelnika w B i wykonuje logout. Nie wypisuje
haseł/tokenów i działa również przy zablokowanych skryptach PowerShell.
Wymaga zaufanego certyfikatu deweloperskiego HTTPS; szczegóły i
kontrakt HTTP: [logowanie](docs/authentication.md).

## Dalsze kroki

Brakujące funkcje wymienia [lista wyżej](#czego-jeszcze-nie-ma), a kolejność prac —
[plan zastąpienia starego VATowca](docs/plan-zastapienia-starego-vatowca.md).
Do formalnego zamknięcia M0 pozostaje próba dwóch operatorów na dwóch stanowiskach. Nazwa pozostaje robocza.

## Licencja

VATowiec jest udostępniany na licencji **MIT**. Pełny tekst licencji znajduje się
w pliku [LICENSE](LICENSE).

Biblioteki zewnętrzne zachowują własne licencje; informacje o nich znajdują się
w katalogu [licenses](licenses/) oraz w [THIRD-PARTY-NOTICES.md](licenses/THIRD-PARTY-NOTICES.md).
