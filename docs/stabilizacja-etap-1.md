# VATowiec Network — stabilizacja, etap 1

## Plan z 12 grudnia 2026

Punktem odniesienia jest [przegląd](przeglad-kodu-2026-12-12.md) dla `81ef95a`. HEAD jest identyczny.
Zakres obejmuje DOC-001–004, DOC-009, VAT-001–006, VAT-011, KSEF-002 i KSEF-005.

1. Sprawdzić stan bazowy w Debug i na kontrolowanych zasobach testowych SQLEXPRESS. Rozliczyć testy bez asercji.
2. Odtworzyć błędy kalkulatora i XML. Wstrzymać wyliczenia bez podstawy i pliki tracące dane.
   Porównać obie struktury JPK z broszurą MF, podział kwot z ADR-069, FA(3) z ADR-065.
3. Rozdzielić sprzedawców według danych źródłowych. Chronić dokumenty i wpisy VAT w transakcji importu
   z zachowaniem pierwszeństwa źródeł według ADR-051–053 i 055.
4. Sprawdzić rachunek automatyczny przy zmianie danych i awarii (ADR-066), granice czasu i ponowienia
   generowania pliku (ADR-072–075). Sprawdzić edycję i częściowe wyniki operacji zbiorczych (ADR-057 i 069).
5. Powtórzyć build, testy Network i kontrolę usług. Warunkiem odbioru są jawne konflikty, ochrona zapisanych
   danych, zgodne sumy, brak regresji i udokumentowanie ograniczeń. Bez przeliczania historii i bez wysyłki.

## Wynik niezależnej weryfikacji

Przed zmianami `HEAD = 81ef95a04a573f724342a6db0237af33fa256c7a`. Od przeglądu nie było
kolejnych commitów. Lokalnie były już dopisek właściciela w `AGENTS.md` oraz nieśledzony plik
przeglądu. Rozszerzyłem istniejącą zasadę i uzupełniłem §6.5 `SPECYFIKACJA.md`.
Nie było migracji, zmian produkcyjnych, napraw historii ani wysyłek do bramki MF.
Poniższe identyfikatory odnoszą się do [przeglądu z 12 grudnia](przeglad-kodu-2026-12-12.md).
Status dotyczy konkretnego mechanizmu. Nie potwierdza wystąpienia szkody w danych firmy.

### Importy dokumentów

| Priorytet i ustalenie | Status | Przyczyna, wynik i ograniczenie |
|---|---|---|
| P0 §6.1 A4 | NAPRAWIONY | Wspólny klucz zastępczy dla brakujących danych pozwalał łączyć zakupy. Teraz kluczem jest kraj i identyfikator źródłowy sprzedawcy oraz znormalizowany numer. Rozpoznanie lokalnego Id to drugi krok. Brak identyfikatora, w tym BRAK, kilku kandydatów albo sprzeczność numeru KSeF, autora lub dat zakupu zatrzymują import. Powtarzające się zgodne wiersze mają jeden dokument. |
| P0 §6.1 A5 | NIE POTWIERDZONO | Sama różnica w traktowaniu kolejnego importu nie jest błędem. ADR-055 chroni KSeF przed zastąpieniem z FakturaXL. Pozostaje działanie „Edited”, również dla zmian z innego źródła. Powiązanie ze skrzynką i historia KSeF chronią także przy braku pozycji. |
| P0 §6.1 A6 oraz analogiczne ścieżki JPK_FA i aktualizacji FakturaXL | NAPRAWIONY | Fill i Replace mogły odbudować strony, stopkę i opisy mimo wpisu VAT. JPK_FA wymieniał stopkę. Podgląd i zapis sprawdzają wszystkie okresy. W transakcji po blokadzie dokumentu i ewidencji import ponownie wyznacza plan. Konflikt wstrzymuje całą paczkę przed zapisem. Nie przeliczamy ani nie wycofujemy wpisów VAT. |
| P0 §6.1 A5–A6, dodatkowe ustalenie | NAPRAWIONY | Ręczne utworzenie dokumentu bez pozycji mogło nie być rozpoznane jako ręczna zmiana. Wspólna kontrola chroni także rekord bez wiarygodnej historii lub z kilkoma dopasowaniami. Dla dopuszczonych zastąpień obowiązują pierwszeństwo KSeF i dotychczasowe zasady TP z ADR-067. Ręczne dane i TP chroni odmowa zastąpienia. JPK_V7 ma odrębne rozstrzyganie konfliktu wpisów z ADR-069 §9. |

Zmiany w `src/Server/Api/Endpoints` obejmują `VatRegisterImporter.cs`, `FakturaXlImporter.cs`,
`KsefDocumentImporter.cs`, `JpkFaImporter.cs`, `VatRegisterEndpoints.cs`, `FakturaXlEndpoints.cs`,
`KsefEndpoints.cs` i `DocumentEndpoints.cs`. Zapis ręczny i import używają tej samej blokady
dokumentów. Może to zwiększyć czas oczekiwania na zapis podczas dużego importu.
W przypadku „Dodaj do kosztów” wpis w zewnętrznym systemie powstaje wcześniej. Komunikat
o konflikcie lokalnego planu zawiera numer utworzonego kosztu. Nie należy ponawiać dodania w ciemno.

Testy w `tests/Vatowiec.Tests` obejmują `VatRegisterImportSqlTests.cs` (dwa źródła, jeden numer,
brak identyfikatora, wielowierszowość, niezmieniona kwota) oraz `FakturaXlSqlTests.cs`,
`KsefApiSqlTests.cs` i `JpkFaImportSqlTests.cs` (wpis VAT między podglądem a zapisem i
dalsze sprawdzenia prawidłowej treści). W dwóch fixture dopisano audyt pochodzenia ze źródła JPK.
Dokumenty były wcześniej wstawiane wprost, z pominięciem historii rzeczywistego importera.

### Rachunki bankowe

| Priorytet i ustalenie | Status | Przyczyna, wynik i ograniczenie |
|---|---|---|
| P0 §3.1 A8 | NAPRAWIONY | Stary rachunek automatyczny pozostawał do czasu powodzenia odczytu. Teraz znika przed oczekiwaniem. Numer kolejny żądania, kontrola sprzedawcy, rodzaju, Id, numeru rachunku i unikalności domyślnych wartości odrzucają spóźnione lub wadliwe odpowiedzi. Awaria jest widoczna. Program czeka przed zapisem i chroni wybór ręczny oraz rachunek faktora. |
| P0 §3.1 A12 | NAPRAWIONY | Zmiana daty odświeżała także dobór rachunku. Teraz sam odczyt danych historycznych stron bez zmiany sprzedawcy nie wywołuje doboru. |
| P0 §3.1 A13 | NIEAKTUALNE 2026-12-12 (program nie wpisuje rachunku — ADR-066 §6, [etap 2](stabilizacja-etap-2.md)) | ADR-066 nie rozstrzyga wycofania ostatniego przelewu. Przyjęto usunięcie tylko bieżącej automatycznej podpowiedzi i unieważnienie trwającego odczytu. Właściciel może wybrać pozostawienie podpowiedzi po zmianie metody. |
| P0 §3.1 A14 | NAPRAWIONY 2026-12-12 (aktualny numer z kartoteki, [etap 2](stabilizacja-etap-2.md)) | Zapisany dokument przesyła Id rachunku bez numeru i właściciela. Etykieta wyraźnie wskazuje Id. Otwarcie nie zmienia danych. Do wyboru pozostaje odczyt prezentacyjny aktualnego numeru z uprawnieniami albo zachowanie numeru z chwili dokumentu. Druga opcja wymaga projektu przechowywania historii. |

Pliki Desktop obejmują `DocumentEditor.cs`, `DocumentsViewModel.cs`, `DocumentsView.axaml`.
Testy w `DocumentDesktopTests.cs` sprawdzają opóźnienie, awarię, obcy rachunek, zmianę metody,
walutę, otwieranie i wybór ręczny. Wznowiony dokument zachowuje rachunek zapisany zgodnie z ADR-066.
Bez informacji o pochodzeniu nie wolno uznać go za automatyczny.

### Obliczenia i ewidencja

| Priorytet i ustalenie | Status | Przyczyna, wynik i ograniczenie |
|---|---|---|
| P0 §4.1 A1 | NAPRAWIONY | WNT, import usług i odwrotne obciążenie korzystają ze wspólnej mapy pól nabywcy. Brak rozpoznanej stawki mógł dać 23% na obu stronach. Teraz wymaga jawnego wyboru dla grup bez stawki i przeliczenia. Wybór nie zastępuje ustalonych dodatnich stawek. Przy marży od podanej ceny zakupu potrzebna jest stawka i mapa KR. Puste nabycie nadal pozwala na świadomy wariant sumy marż WEW z §7.7. Bez wymaganej stawki brak propozycji, a API odrzuca też dawny szkic. |
| P0 §4.1 A1, nowe miejsca | NAPRAWIONY | Najbliższa stawka lub pierwszy wiersz słownika mogły arbitralnie przypisać 23%. Przy tworzeniu stopki z JPK_V7 i JPK_FA rozstrzygają jednoznaczne stawki pozycji lub jednoznaczne kwoty po zaokrągleniu. W KSeF wymagane jest jednoznaczne przypisanie według pozycji i adnotacji. Niejasne przypadki wymagają uzgodnienia z wystawcą albo osobnej decyzji o sposobie importu. |
| P1 §4.1 A7 | NAPRAWIONY | Bieżący dzień zastępował brakujące daty. Pozostały daty pozycji, sprzedaży, wystawienia, otrzymania i KSeF zgodnie z wariantem ADR-069. Brak podstawy do ustalenia okresu zatrzymuje propozycję. Dzisiejsza data jest nadal potrzebna np. do oceny upływu 90 dni. |
| P1 §4.1 A2 | NAPRAWIONY | Kalkulacja ostatniej części sprzedaży PLN odejmuje rzeczywiście zapisane podstawy grupy. Tolerancja z §7.2 wynosi grosz na część. Różnica trafia tylko do najpóźniejszej niezapisanej części. Ręczne zmiany, niepewna kolejność, waluty, zakupy i korekty nie uprawniają do wyrównania historii. Przy rozbieżności takich części jest ostrzeżenie i wstrzymanie nowej propozycji. Kompletność porównuje kwoty grup z uwzględnieniem znaku co do grosza przed ograniczeniem odliczenia. Wpisy bez podstaw pozostają do oceny przez operatora. |

Zmiany w `src/Modules/Core/Application` obejmują `VatEntryCalculator.cs`, `VatEntryRules.cs`,
`VatBadDebtCalculator.cs`, `JpkVat.cs`, `JpkFa.cs`. Zmieniły się także
`Infrastructure/Persistence/VatEntryService.cs`, `SharedContracts/VatEntryContracts.cs`,
`DocumentVatRegisterViewModel.cs`, `DocumentsView.axaml` i [ADR-069](adr/ADR-069-ewidencja-vat-z-dokumentow.md).
Nowe opcjonalne pola wyboru nie zmieniają serializacji pustych stawek przy obliczaniu skrótu zapisu.
Klient i serwer należy zaktualizować razem. Nie wprowadzono nowego sposobu zaokrąglania odliczenia.
Dla różnych stawek brakujących w jednym dokumencie wspólny wybór wolno zastosować tylko gdy faktycznie
dotyczy wszystkich tych grup. W przeciwnym razie trzeba uzupełnić dane pozycji.

Testy `VatEntryCalculatorTests.cs`, `VatEntryApiSqlTests.cs`, `JpkFaTests.cs`,
`DocumentVatRegisterDesktopTests.cs` i testy importerów obejmują m.in. oba skutki WNT,
odmowę zapisu starego szkicu, daty na przełomie roku, kwoty ujemne, korektę, marżę, odliczenie
50% ze współczynnikiem 60%, kolejny przebieg z różnicą grosza oraz niezgodne i ręczne części.
W dotychczasowych przykładach WNT i marży wpisano wybór 23% wprost, zachowując oczekiwane kwoty.
Dawny brak wyboru utrwalał właśnie zakwestionowaną wartość domyślną.

### Pliki i ponowienia

| Priorytet i ustalenie | Status | Przyczyna, wynik i ograniczenie |
|---|---|---|
| P0 §4.1 A3 | NAPRAWIONY | Brak daty usuwał znacznik ulgi. Walidacja sprawdza oznaczenie, jedną właściwą datę i znak kwot przy zapisie i eksporcie, również przed łączeniem części i dla części deklaracyjnej. Brak terminu lub zapłaty nie tworzy gotowego wiersza. |
| P1 §4.1 A4–A5 | NAPRAWIONY | Pusty numer dowodu, przekroczenie limitów tekstu i nadmiarowa precyzja kwot dają błąd. Limity to 512 dla nazwy, 256 dla dowodu i 50 dla numeru podatkowego. BRAK dopuszczony dla danych kontrahenta nie zastępuje numeru dowodu. Kontrola XSD następuje po merytorycznej. |
| P1 §4.1 A9–A10 | NAPRAWIONY | Wartości logiczne są rozpoznawane niezależnie od wielkości liter. Sprzeczne lub nieznane wartości wstrzymują plik. Kurs bez separatorów grupowania, maksymalnie sześć cyfr ułamkowych. Dla zapisu typu 1,234 program wymaga jednoznacznego wpisu, np. 1.234 dla części ułamkowej. |
| P1 §4.1 A11 | NAPRAWIONY | Usunięto ograniczanie kolekcji przez Take. Całą treść kontrolują walidacje i XSD. Dodatkowo wykrywane są m.in. nadmiar rachunków, kolizje pól pojedynczych, form płatności i podsumowań. Nadmiar Podmiot3 i informacji stopki już wcześniej dawał jawny błąd, więc dla tych dwóch przypadków utraty nie potwierdzono. |
| P1 §5.1 A14 | NAPRAWIONY | Stała „generated” nie identyfikowała żądania. Skrót SHA-256 obejmuje rodzaj operacji i parametry bez OperationId. Flagi są zbiorem. Odczyt przed generowaniem oraz kontrola w transakcji sprawdzają skrót. Identyczne żądanie zwraca zapisany plik. Zmiana treści daje HTTP 409. Dawnego stałego skrótu nie da się wiarygodnie porównać, więc zwracany jest konflikt. |

[MF potwierdza wersje V7M i V7K (3) od 1 lutego 2026](https://www.gov.pl/web/kas/nowe-wzory-struktur-jpkvat-dostepne-na-epuap).
Sprawdzono [XSD 14090](https://crd.gov.pl/wzor/2025/12/19/14090/schemat.xsd) i
[XSD 14089](https://crd.gov.pl/wzor/2025/12/19/14089/schemat.xsd).
[Broszura MF, s. 26 i 76](https://www.podatki.gov.pl/media/wgbkrejs/broszura-jpk_vat-z-deklaracj%C4%85-od-1-lutego-2026-r.pdf#page=26)
rozróżnia zmniejszenie wierzyciela z art. 89a ust. 1 ustawy o VAT (TerminPlatnosci, minus) i późniejsze
zwiększenie z ust. 4 (DataZaplaty, plus). W obu przypadkach wymagane jest KorektaPodstawyOpodt.
Nie jest to znacznik zwykłej faktury korygującej. Samo XSD nie wykrywa pominięcia całej tej informacji.

Pliki obejmują `JpkV7.cs`, `JpkV7Rows.cs`, `KsefFaWriter.cs`, `JpkVatFileService.cs`,
`DeclarationService.cs` i wymienione wyżej pliki ewidencji. Testy `JpkV7Tests.cs`,
`KsefFaWriterTests.cs`, `JpkVatFileSqlTests.cs` oraz `VatEntryCalculatorTests.cs` sprawdzają
m.in. obie wersje, pola P_68/P_69 i sumy po zapłacie, pominięcie daty, treści graniczne,
równoczesny zapis oraz zmianę okresu, zgód, parametrów i zastąpienia pliku pod tym samym kluczem.
Przykład walidacji BadDebt bez oznaczenia i z kwotami dodatnimi zastąpiono asercją odmowy
oraz osobnym poprawnym zmniejszeniem zgodnym z broszurą MF.

### Edycja, czas i integracje

| Priorytet i ustalenie | Status | Przyczyna, wynik i ograniczenie |
|---|---|---|
| P1 §3.1 A2 i pomocniczo A1 | NAPRAWIONY | Zajęta bramka Run odrzucała akcję po zmianie kontrolki. Wybór rejestru, trybu, roli KSeF, importu, słownika lub użytkownika sprawdza zajętość przed zmianą i ponawia powiadomienie o wartości. Report od razu powiadamia pasek stanu. |
| P1 §3.1 A3 | NAPRAWIONY | Komórki ewidencji i deklaracji używają stanów Saving i Error. Odmowa lub błąd pozostawiają tekst do poprawienia. Nawigacja uwzględnia niezapisane wartości. Zapis zakończony powodzeniem i błąd odczytu sum to odrębne wyniki. Szkic istnieje tylko w pamięci bieżącej sesji. |
| P1 §3.1 A4 | NAPRAWIONY | W ewidencji porównanie liczb eliminuje zbędny PUT dla dwóch separatorów. Test API potwierdza, że identyczna kwota importowana zachowuje wersję i pusty znacznik zmiany. |
| P1 §3.1 A4, deklaracje i serwer | NIE POTWIERDZONO | Kwot deklaracji nie ma na liście edytowalnych kolumn. Samo odtworzenie niezmienionych wartości nie utrwala w API ręcznej zmiany. Istniejący mechanizm wycofuje transakcję bez różnicy w zapisie. |
| P1 §3.1 A5 | NAPRAWIONY | Zmiana słownika, „Nowy” i „Otwórz” mogły nadpisać formularz. Niezapisany wpis pozostaje do czasu zapisu lub świadomego anulowania. |
| P1 §3.1 A7 | NAPRAWIONY | Wpis, rozpatrzenie i korekty zbiorcze podają liczbę potwierdzeń, pominięć, błędów, wyników nieustalonych i operacji niewykonanych. Błąd pobrania propozycji poprzedza zapis. Zerwanie po rozpoczęciu zapisu przerywa serię i wymaga sprawdzenia wpisu. Utrata uprawnień nadal kończy dostęp. |
| P1 §4.1 A12 | ROZSTRZYGNIĘTY 2026-12-13 | Decyzja właściciela: czas bez strefy z FakturaXL to czas polski; niejednoznaczna godzina lub nieczytelny tekst — dokument bez daty, z uwagą, a pobieranie trwa dalej (AGENTS.md). Wcześniej: usunięto zależność od strefy serwera. [Opis API FakturaXL](https://www.fakturaxl.pl/api) pokazuje data_nadania_numeru bez przesunięcia, ale nie rozstrzyga strefy. Jeśli pole jest podane bez Z lub przesunięcia, cały plan jest odrzucany. Dalsze opcje to potwierdzenie strefy przez dostawcę albo osobne zatwierdzenie interpretacji przez operatora. Może to zatrzymać rzeczywiste pobrania. |
| P1 §5.1 A9, ApplyRename | NIE POTWIERDZONO | Już w badanym commicie ContractorHistory.Today przeliczał chwilę na polską datę. UtcNow jako źródło chwili było poprawne. |
| P1 §5.1 A9, IdentifierChecks oraz A10 | NAPRAWIONY | Dobór reguł według daty polskiej. W deklaracjach tekst z T bez strefy jest interpretowany tak samo jak ręczny zapis ze spacją. Czas nieistniejący lub podwójny w Polsce wymaga jawnego przesunięcia. |
| P1 §4.1 A12, rozszerzenie kontroli | NAPRAWIONY | [OpenAPI KSeF 2.0](https://api.ksef.mf.gov.pl/docs/v2/openapi.json) stosuje date-time. Znaczniki paczek i punktów kontrolnych wymagają przesunięcia. Edytor zachowuje przesunięcie i ułamki sekund. Dla ręcznego czasu bez strefy przyjęto polski czas według ADR-069. |

Pliki klienta w `src/Desktop` obejmują `DeclarationsView.axaml`, `VatRegistersView.axaml`, a w `ViewModels`
pliki `CellEdits.cs`, `DeclarationsViewModel.cs`, `DocumentDictionariesViewModel.cs`, `KsefViewModel.cs`,
`VatImportViewModel.cs`, `VatRegistersViewModel.cs` i części `MainViewModel` dotyczące `CellEditing`,
`Documents`, `Ksef`, `Users` i `VatRegisters`. Bez przebudowy nawigacji. W `MainWindow.axaml` podmieniono
dwa przestarzałe atrybuty Watermark na PlaceholderText, które zgłaszały AVLN5001.
Pliki dotyczące czasu obejmują też `FakturaXl.cs`, `Ksef.cs`, `KsefClient.cs`, `IdentifierChecks.cs`,
`DeclarationService.cs` i `DocumentEditor.cs`. Nie zmieniano globalnie zegara ani reguł wyświetlania czasu audytu.

Testy `DocumentDesktopTests.cs`, `DocumentVatRegisterDesktopTests.cs`, `DeclarationsDesktopTests.cs`,
`FakturaXlTests.cs`, `KsefTests.cs` sprawdzają m.in. odmowę przy zajętości i ponowienie, tekst po błędzie,
otwarty słownik, pięć wyników jednej serii, odmowę przy nieznanej strefie, przełom roku oraz obie zmiany czasu.
Pozytywny przykład FakturaXL zawiera teraz jawne przesunięcie. To fikcyjne dane do sprawdzenia parsera,
bez twierdzenia, że dostawca przekazuje je w takiej postaci.

## Diagnostyka wcześniejszych danych

Weryfikację prowadzić tylko do odczytu, w obrębie jednej firmy i z odpowiednimi prawami.
Nie stwierdzono, które historyczne dokumenty rzeczywiście wymagają korekty.

1. Porównać wiersze pierwotnego JPK z dokumentami po numerze, kraju, identyfikatorze sprzedawcy,
   dacie i numerze KSeF. Zaznaczyć dokumenty zakupowe przypisane do kilku różnych źródeł.
2. W historii dokumentu sprawdzić importy po pierwszym wpisie VAT. Porównać strony, TP, stopkę,
   podstawy, kwoty i daty z oryginalnym XML. Sam fakt importu nie jest dowodem błędu.
3. Dla przelewów po zmianie sprzedawcy porównać właściciela rachunku z dokumentem i walutą.
   Rachunek faktora oraz jawnie wskazany rachunek osoby trzeciej wymagają oceny operatora.
4. Dla nabyć bez stawki i marży odtworzyć podstawę zastosowania 23%. Porównać sumy części ze stopką
   przed odliczeniem, następnie osobno zweryfikować odliczenie i proporcję za właściwy rok.
5. Sprawdzić wpisy na granicy miesiąca i roku z oryginalnymi znacznikami czasu. Porównać
   KorektaPodstawyOpodt, właściwe daty, znaki, P_68 i P_69 w zapisanych XML z ewidencją.
   Zweryfikować numery dowodów, teksty granicznej długości i liczbę elementów FA(3).
6. Przy starym kluczu „generated” albo niepotwierdzonym zapisie najpierw sprawdzić historię,
   status deklaracji, treść pliku i UPO. O ewentualnej korekcie i jej okresie rozstrzyga operator.

## Wykonanie i dowody

Wszystkie kompilacje projektu wykonano w Debug. Filtry obejmowały Network.
Zestawy SQL uruchamiano na `localhost\SQLEXPRESS` przy użyciu `Vatowiec.DatabaseTools test`.
Runner założył oznaczone bazy `Vatowiec_System_Test`, `Vatowiec_Company_A_Test`, `Vatowiec_Company_B_Test`.
Testy typu PreservedVatSqlFact korzystają również z wycofywanych transakcji oznaczonych baz fikcyjnej
instalacji M0. Testy provisioningu tworzą i usuwają własne firmy i bazy plików.

| Przebieg | Wynik i zakres |
|---|---|
| Bazowy `baseline.trx` | Runner podał 875 zaliczonych i 185 pominiętych. Dwa testy plikowe wróciły przed asercją. Do oceny pozostają 873, w tym jedna próba wspólna z zestawem SQL. |
| Bazowy `sql-integration-c494e2104cd34b6a838a6cb96afb8965.trx` | Runner podał 178/178. Dwie opcjonalne próby importu nie miały plików. Do oceny pozostaje 176. |
| Próby przed poprawkami | 19 niepowodzeń na 23 przypadki. Dodatkowe trzy testy SQL potwierdziły zastępowanie treści po wpisie VAT. Test nadmiaru informacji stopki wykazał istniejące zabezpieczenie. |
| Próby pośrednie | M.in. 103/103 dla obliczeń, XML i UI. Pierwsza próba współbieżności HTTP współdzieliła jedno połączenie transakcji System. Błąd MARS zablokował też dwa testy administracji. Test usługi otrzymał dwa niezależne połączenia firmy, HTTP nadal weryfikuje powtórzenie i 409. Ponowny przebieg 55/55, następnie 6/6 po dodaniu próby WNT i ponowienia niezmienionej kwoty. |
| Końcowy build i formatowanie | `dotnet build Vatowiec.slnx -c Debug` — 0 błędów i 0 ostrzeżeń. `dotnet format Vatowiec.slnx --verify-no-changes --no-restore` i `git diff --check` — kod 0. |
| Końcowy `stabilizacja.trx` | 905 zaliczonych, 0 błędów, 1 pominięty. Poza SQL i osobnymi oknami. Uwzględnia dwa rzeczywiste uruchomienia lokalnego generatora PDF na fikcyjnych danych. Pominięty TableViewSqlTests używa PersonalLocalDbFact. |
| Końcowy SQL | 179/179, 0 pominiętych. `sql-integration-bbc985e77a304188add98c52a160bce6.trx`. W wyjściu TRX potwierdzono 5 dokumentów z próbki V7 i 4 z próbki FA. Runner potwierdził sprzątanie i usunięcie trzech baz testowych. |
| Natywne okna Windows | 6/6 w oddzielnych procesach z VATOWIEC_REAL_UI=1. DocumentUiTests, VatImportUiTests, WorkspaceLayoutUiTests, InstallationSecurityUiTests, ColumnLayoutUiTests i TableAppearanceUiTests. Poza zakresem pozostawiono mieszany WorkspaceUiTests, który wprost uruchamia również model Personal. |

Pliki TRX klienta i testów poza SQL leżą w `tests/Vatowiec.Tests/TestResults`, natywnych okien
pod nazwami `stab-<klasa>.trx`, a raporty runnera SQL w `TestResults`.
Do testów opcjonalnych ustawiono `VATOWIEC_JPK_SAMPLE` i `VATOWIEC_JPK_FA_SAMPLES` na tymczasowe
pliki wygenerowane z metod Sample w JpkVatTests i JpkFaTests. Sprawdzono warunek braku NIP w profilu
testowym A. To próba wykonania parsera i importu na fikcyjnych danych. Nie sprawdza produkcyjnych
plików właściciela. Wyników pośrednich nie dodajemy do sumy końcowej.

### Wynik końcowy

Po sprawdzeniu identyfikatorów w TRX zestawy końcowe obejmują **1090 różnych zaliczonych testów**
(905 + 179 + 6), bez niepowodzeń. Wyłączenia dotyczą Personal, jak opisano wyżej. Nie uruchamiano
rzeczywistych produkcyjnych integracji w testach. Zachowano dowody z okien w
`%TEMP%\vat-stab-ui-c494e21\after` i przywrócono wcześniejsze pliki w katalogach Verification.
Tymczasowe próbki i kopie usunięto. Automatyczna kontrola odrzuciła zbiorcze sprzątanie katalogów
jako zablokowane przez politykę. Po usunięciu zweryfikowanych plików osobno pozostały puste katalogi
w `%TEMP%\vat-stab-ui-c494e21\before`.

Przed startem Operations sprawdzono brak zleceń Ready i Sending w aktywnych firmach.
Po testach uruchomiono w oddzielnych terminalach API (PID 3824 na 7243) i Operations (PID 11116).
`https://localhost:7243/health` zwróciło 200 Healthy z weryfikacją certyfikatu.
Na zakończenie implementacji zmiany pozostawiono lokalnie. Następnie właściciel polecił
wykonanie commitu i push. Publikacja obejmuje poprawki, testy i dokumentację etapu 1.
