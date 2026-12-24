# Przegląd kodu VATowiec — 2026-12-24

Przegląd całego kodu na stanie commita `7d4294c`, bez zmian w kodzie programu. Wynik: 30 ustaleń, plan ich
naprawy i stan wdrożenia (§7).
Poprzedni przegląd: [2026-12-12](przeglad-kodu-2026-12-12.md).

**Jak czytać ustalenia.** Wszystkie 27 ustaleń A–F odtworzono testami automatycznymi na przykładach z tego raportu
i danych fikcyjnych: każdy test opisuje zachowanie prawidłowe i na stanie `7d4294c` nie przechodzi. Testy trafiają do
repozytorium razem z poprawkami. G1 też potwierdzono testem, a G2 i G3 wynikają wprost z kodu. Numery linii dotyczą
commita `7d4294c`.

**Stan wyjściowy.** Build Debug i `dotnet format --verify-no-changes` bez błędów. Testy: 1759 zaliczonych, 0 błędów,
251 pominiętych (głównie testy SQL; pełnego runnera nie uruchamiano). `dotnet list package --vulnerable`: brak znanych
podatności.

## 1. Podsumowanie

| Grupa | Ustalenia | Co łączy |
|---|---|---|
| A. Najpilniejsze | A1–A7 | bezpieczeństwo, złe kwoty w księdze, podwójny VAT, możliwa podwójna wysyłka, niedostępna firma |
| B. Ewidencje i podatki | B1–B6 | zła albo niepełna kwota bez uwagi dla użytkownika |
| C. Importy | C1–C4 | dane gubione po cichu albo zatrzymany import |
| D. Zadania w tle | D1–D3 | pobieranie, które utknęło albo ustało |
| E. Klient | E1–E5 | utracona wartość albo stare dane pod nowym podpisem |
| F. Drobne | F1–F2 | |
| G. Decyzje właściciela | G1–G3 | poprawna reguła nie wynikała z dokumentacji; rozstrzygnięte 2026-12-24 |

## 2. A — najpilniejsze

**A1. Podatność bezpieczeństwa.** Szczegółów nie ma w tym pliku, bo repozytorium jest publiczne, a
[SECURITY.md](../SECURITY.md) nie pozwala ich ujawniać przed poprawką. Opis ma właściciel. Po wydaniu poprawki należy
go tu uzupełnić.

**A2. Księga: zły koszt faktury mieszanej.** [KpirEntryCalculator.cs:75](../src/Modules/Core/Application/KpirEntryCalculator.cs#L75)
- VAT odliczony z całego dokumentu jest dzielony tylko między pozycje kosztowe z kolumną księgi. Pozycja pominięta
  (np. niestanowiąca kosztu, środek trwały) nie przejmuje swojej części.
- Przykład: materiały 100 + 23 i pozycja bez kolumny 1000 + 230, odliczono 253. Koszt wychodzi −130 zł zamiast 100 zł.
  Wybór kategorii w tabeli od razu wpisuje taką kwotę do księgi.
- Poprawka: dzielić odliczenie według VAT wszystkich pozycji (ADR-082 §4), a udział pominiętych odrzucić.

**A3. Księga: faktura zaliczkowa i faktura do paragonu są przychodem.** `KpirEntryCalculator.Propose`
- Kalkulator dostaje `InvoiceKind` i `IsInvoiceToReceipt`, ale ich nie używa. `RevenueEntryCalculator` przy tych samych
  danych wstrzymuje wpis (art. 14 ust. 3 pkt 1 ustawy o PIT, raport kasy).
- Skutek: zaliczka 1000 zł i faktura końcowa z pełnymi pozycjami dają przychód dwa razy.
- Poprawka: te same uwagi wstrzymujące w obu kalkulatorach, z jednego miejsca.

**A4. Księga: faktura rozliczająca zaliczkę zawyża koszt.** `KpirEntryCalculator.Propose`
- Pozycje mają pełną wartość, a stopka i odliczenie tylko resztę po zaliczce. Różnica, czyli VAT zaliczki, trafia do kosztu.
- Przykład: pozycje 3000 + 690, stopka 2000 + 460. Koszt 3230 zł zamiast 3000 zł.
- Poprawka: przy odliczeniu całego VAT stopki kosztem jest netto pozycji; w pozostałych przypadkach uwaga wstrzymująca, gdy
  VAT pozycji różni się od VAT stopki o więcej niż zaokrąglenia.

**A5. Dokument bez pozycji można wpisać do ewidencji VAT dwa razy.** [VatEntryService.cs:300](../src/Modules/Core/Infrastructure/Persistence/VatEntryService.cs#L300)
- Ochrona przed powtórzeniem porównuje tylko numery pozycji, a wpis nie zmienia wersji dokumentu.
- Przykład: dwie osoby mają otwartą propozycję tej samej faktury i obie zapisują. VAT w JPK jest podwójny.
- Poprawka: w żądaniu znacznik stanu ewidencji z chwili propozycji, porównanie pod blokadą, 409 przy różnicy. Świadomy
  podział kwot na miesiące ma nadal działać.

**A6. Wysyłka JPK może skończyć się jako nieudana bez ustalenia wyniku.** [JpkSubmissionService.cs:235](../src/Server/Operations/JpkSubmissionService.cs#L235)
- Blok dla lokalnych odmów `PutBlob` obejmuje też odpowiedź HTTP 400 bez kodu z `FinishUpload`. Program pozwala wtedy
  wysłać plik ponownie, choć pierwsza wysyłka mogła dotrzeć.
- Test używa atrapy bramki. Nie ustalono, czy bramka MF tak odpowiada w praktyce.
- Poprawka: odrzucenie `FinishUpload` zawsze kierować do sprawdzenia `Status`.

**A7. Nieudane odtworzenie kopii zostawia firmę wyłączoną.** [CompanyOperationExecutor.Restore.cs:144](../src/Server/Operations/CompanyOperationExecutor.Restore.cs#L144)
- Firma jest dezaktywowana przed kopią bezpieczeństwa, a obsługa błędu jej nie przywraca. Odtwarzania nie da się anulować.
- Przykład: brakuje miejsca na dysku kopii. Baza jest nietknięta, ale nikt nie ma dostępu do czasu udanego ponowienia.
- Poprawka: aktywować firmę ponownie, gdy błąd nastąpił przed zmianą nazwy bazy. Kopia ma zostać po dezaktywacji,
  inaczej zapisy z tego czasu by zginęły.

## 3. B — ewidencje i podatki

**B1. Brak pytania o wysłany JPK.** [VatEntryService.cs:403](../src/Modules/Core/Infrastructure/Persistence/VatEntryService.cs#L403)
(także `Save` i `Withdraw`). Pytanie `vat_sent` zadaje tylko `DocumentWriter`. Zmiana na ekranie Rejestry VAT i w zakładce
dokumentu zapisuje się bez pytania, wbrew ADR-092 §4.4. Poprawka: ta sama kontrola i 409 `confirmation_required`, bez blokady.

**B2. Wpisy księgi z miesięcy ryczałtu znikają z zaliczki.** [IncomeTaxSetup.cs:55](../src/Modules/Core/Application/IncomeTaxSetup.cs#L55),
[JpkLedgerFileService.cs:296](../src/Modules/Core/Infrastructure/Persistence/JpkLedgerFileService.cs#L296). Uwaga powstaje
tylko dla miesięcy bez ustalonej formy. Przykład: przychód 10 000 zł w styczniu, potem ustawiono ryczałt od stycznia i skalę
od kwietnia. Zaliczki pomijają styczeń bez uwagi, a dochód w JPK_PKPIR go zawiera. Poprawka: zgłaszać każdy taki miesiąc
(wzór `LumpSumSetup`), a dochód pliku liczyć tylko z miesięcy księgi.

**B3. Korekta odpisu w środku kwartału zaniża ratę.** [DepreciationCalculator.cs:135](../src/Modules/Core/Application/DepreciationCalculator.cs#L135).
Korekta liczy się jak zapisana rata i zeruje należne miesiące. Przykład: rata kwartalna 600 zł, korekta w lutym, marzec
dostaje 200 zł. Tak samo przy racie rocznej. Poprawka: granicę liczyć bez zapisów `Correction`.

**B4. Ulga na złe długi: ostatnia zapłata odrzucana przez grosz.** [VatBadDebtCalculator.cs:120](../src/Modules/Core/Application/VatBadDebtCalculator.cs#L120).
Każda rata jest zaokrąglana osobno. Przykład: ulga 100,00 zł, zapłaty 33,33 + 33,33 + 33,34 — trzecia jest wstrzymana.
Poprawka: zapłata wyczerpująca bierze dokładnie pozostałe kwoty pól.

**B5. Własna definicja JPK za kilka miesięcy scala faktury.** [JpkV7Rows.cs:77](../src/Modules/Core/Application/JpkV7Rows.cs#L77).
Wiersze grupuje sama Lp., a ta zaczyna się od 1 w każdym miesiącu. Pierwsza faktura stycznia i lutego stają się jednym
wierszem. Wbudowanych JPK_V7 to nie dotyczy. Poprawka: grupować po okresie i Lp., w pliku nadać ciągłą numerację.

**B6. Ponowny import zostawia stary wpis w księdze lub ewidencji przychodów.** [VatRegisterImporter.cs:440](../src/Modules/Core/Infrastructure/Imports/VatRegisterImporter.cs#L440).
`ReplacementConflict` sprawdza tylko ewidencję VAT. Przykład: firma na ryczałcie, faktura poprawiona w FakturaXL z 1000 na
1500 zł. Dokument ma 1500 zł, ewidencja nadal 1000 zł. Poprawka: traktować taki dokument jak ujęty w ewidencji VAT
(konflikt z wyjaśnieniem przy tym dokumencie).

## 4. C — importy

**C1. Faktura z KSeF: część danych ginie bez uwagi.** [KsefFa.cs:70](../src/Modules/Core/Application/KsefFa.cs#L70). Nie są
czytane: kurs waluty, drugi i kolejne terminy płatności, druga i kolejne faktury korygowane, typ i okres korekty. Przykład:
raty po 5000 zł na 10.01 i 10.03 dają w dokumencie 10 000 zł na 10.01, co przesuwa 90. dzień w uldze. Poprawka: czytać do
istniejących pól, a resztę opisać w „Wymaga uwagi”.

**C2. „Wycofaj import” kasuje pola własne użytkownika.** [LegacyRollbackService.cs:19](../src/Modules/Core/Infrastructure/Imports/LegacyRollbackService.cs#L19).
Program nie rozpoznaje audytu `OwnFields:*` jako zmiany, a wartości znikają kaskadą razem z rekordem. Poprawka: rekord
z polami własnymi zostaje, z wyjaśnieniem w podglądzie.

**C3. Dwie stare karty z jednym NIP zatrzymują przenoszenie kontrahentów.** [LegacyContractorService.cs:195](../src/Modules/Core/Infrastructure/Imports/LegacyContractorService.cs#L195).
Gdy obie łączą się z tym samym kontrahentem bez kodu, program zgłasza błąd i nie przenosi nikogo. Poprawka: takie kody
oddać użytkownikowi do decyzji w `LegacyContractorPlanner.Codes`.

**C4. Grosz różnicy w VAT odrzuca cały plik JPK_V7.** [JpkVat.cs:183](../src/Modules/Core/Application/JpkVat.cs#L183).
Przykład: netto 812,34 i VAT 186,85 (23% to 186,84). Dotyczy nowych dokumentów sprzedaży. Poprawka: przyjąć stawkę, gdy
dokładnie jedna mieści się w tolerancji zaokrągleń. Wiersz niejednoznaczny zapisać bez stawki i z uwagą. Nie zgadywać 23%.

## 5. D i E — zadania w tle i klient

**D1. „Pobierz teraz” z KSeF może utknąć na stałe.** [KsefSyncService.cs:72](../src/Server/Operations/KsefSyncService.cs#L72),
[KsefEndpoints.cs:168](../src/Server/Api/Endpoints/KsefEndpoints.cs#L168). Dzieje się tak, gdy automat jest wyłączony, komputer
zgasł w trakcie, a usługa wróciła przed upływem 30 minut. Poprawka: przy czekającym pobraniu zawsze ustawiać następny termin.

**D2. Automatyczne pobieranie z KSeF może po cichu ustać.** [KsefSyncService.cs:36](../src/Server/Operations/KsefSyncService.cs#L36).
Harmonogram chwilowo nieaktywnej firmy jest usuwany i nic go nie odtwarza. Poprawka: przesuwać termin, a po odtworzeniu
firmy i anulowaniu usuwania zakładać harmonogram z ustawień firmy.

**D3. Przerwane pobieranie z FakturaXL blokuje przycisk.** [FakturaXlEndpoints.cs:94](../src/Server/Api/Endpoints/FakturaXlEndpoints.cs#L94).
Po ponownym starcie API pobranie zostaje „w toku” bez wykonawcy. Poprawka: pobranie spoza kolejki oznaczyć jako przerwane.

**E1. Wartość wpisana w szczegółach pod listą przepada po kliknięciu innego dokumentu.** [TableCells.cs:433](../src/Desktop/TableCells.cs#L433)
(także 507 i 555). Dotyczy daty, listy wyboru i wyszukiwania, bo zapis jest odłożony, a wiersze są już wyczyszczone.
Potwierdzone testem okna. Poprawka: zakończyć edycję przed zmianą dokumentu.

**E2. F2 i Enter na pustej dacie pozycji zapisują datę z nagłówka.** [TableCells.cs:333](../src/Desktop/TableCells.cs#L333).
Wbrew ADR-092 §11.13; późniejsza zmiana daty w nagłówku nie obejmie tej pozycji. Poprawka: edytor zaczyna od wartości zapisanej.

**E3. Szybka zmiana okresu, roku lub widoku pokazuje stare dane.** [MainViewModel.cs:313](../src/Desktop/ViewModels/MainViewModel.cs#L313).
Odczyt zlecony w trakcie innego jest pomijany, a podpis już zmieniony. W księdze może pojawić się fałszywe „wszystkie dokumenty
są w księdze”. Poprawka: po odczycie porównać kryteria i w razie różnicy odczytać ponownie.

**E4. Niezapłacone faktury: kwota przechodzi na drugiego wspólnika.** [IncomeTaxViewModel.cs:221](../src/Desktop/ViewModels/IncomeTaxViewModel.cs#L221).
Klucz nie zawiera właściciela. Poprawka: dodać go i czyścić zaznaczenia przy zmianie właściciela lub roku.

**E5. Dodanie pozycji może skasować przypisanie opisów i kursów do pozycji.** [DocumentEditor.cs:1041](../src/Desktop/ViewModels/DocumentEditor.cs#L1041).
Potwierdzone testem okna dla opisów. Poprawka: aktualizować listę w miejscu.

## 6. F i G — drobne i decyzje właściciela

**F1.** JPK_V7 może powstać z danych nowszych niż w podglądzie, bez informacji
([JpkVatFileService.cs:290](../src/Modules/Core/Infrastructure/Persistence/JpkVatFileService.cs#L290)). Poprawka: odcisk
podglądu, jak w plikach rocznych.

**F2.** Techniczny tekst błędu generatora PDF trafia do użytkownika
([KsefPdf.cs:86](../src/Modules/Core/Infrastructure/Integrations/KsefPdf.cs#L86)). Poprawka: stały komunikat.

| | Pytanie | Stan `7d4294c` | Decyzja właściciela 2026-12-24 |
|---|---|---|---|
| G1 | Czy ten sam wystawca i numer wystarczą, by uznać fakturę za tę samą? ([KsefDocumentImporter.cs:100](../src/Modules/Core/Infrastructure/Imports/KsefDocumentImporter.cs#L100), [FakturaXlImporter.cs:123](../src/Modules/Core/Infrastructure/Imports/FakturaXlImporter.cs#L123)) | Faktura „1” z 2026 r. może zastąpić „1” z 2025 r. albo zostać pominięta. ADR-055 §8.3 i §11 mówią co innego. | Wymagana też zgodna data i kwota; przy różnicy osobny dokument z opisem w „Wymaga uwagi”. |
| G2 | Czy wartość pozycji ma uwzględniać rabat? ([DocumentEditor.cs:851](../src/Desktop/ViewModels/DocumentEditor.cs#L851)) | Zmiana ilości, ceny albo stawki liczy netto bez rabatu: 900 zł wraca do 1000 zł. | Odejmować rabat. Tylko po zmianie użytkownika; zapisanych i zaimportowanych dokumentów program sam nie zmienia. |
| G3 | Co zrobić ze spisem z natury, w którym pozycja nie ma ceny? ([KpirInventoryContracts.cs:88](../src/SharedContracts/KpirInventoryContracts.cs#L88)) | Pozycja wchodzi do dochodu jako 0 zł, bez uwagi. | Tylko ostrzegać. Zaliczka i plik JPK liczą się dalej, z pozycją jako 0 zł. |

## 7. Plan działania

Status planu: **przyjęty przez właściciela 2026-12-24** („etapami wdrażaj poprawki, po każdym etapie commit i push”).
Nie widać potrzeby zmiany struktury baz.

| Etap | Zakres | Testy SQL do uruchomienia (`DatabaseTools test <fragment>`), zawsze także `Review20261224` | Stan |
|---|---|---|---|
| 1 | A1–A7 | `Kpir`, `VatEntryApi`, `Declaration`, `JpkSubmission`, `CompanyRestore` (z `VATOWIEC_PROVISIONING_SQL=1`) | wdrożony 2026-12-24 |
| 2 | B1–B6 i G3 | `VatEntryApi`, `IncomeTaxApi`, `JpkLedgerFile`, `AssetApi`, `FakturaXl`, `KsefApi`, `VatRegisterImport`, `JpkFaImport` | wdrożony 2026-12-24 |
| 3 | C1–C4 i G1 | `KsefApi`, `KsefSql`, `FakturaXl`, `LegacyImport`, `VatRegisterImport`, `JpkFaImport` | wdrożony 2026-12-24 |
| 4 | D1–D3 | `KsefSql`, `KsefApi`, `FakturaXl`, `CompanyRestore`, `CompanyDeletion` (dwa ostatnie z `VATOWIEC_PROVISIONING_SQL=1`) | wdrożony 2026-12-24 |
| 5 | E1–E5, F1–F2 i G2 | `JpkVatFile`, `DocumentFieldsApi`; testy okna z `VATOWIEC_REAL_UI=1` | wdrożony 2026-12-24 |

**Kolejność w etapie 1:** A1, potem A2–A4 razem (jeden kalkulator), A5, A6, A7. A1 wydać jak najszybciej, nie czekając na resztę.

**Zasady dla każdego punktu**
1. Najpierw test, który pokazuje błąd na przykładzie z raportu, potem poprawka.
2. Po etapie: build, wszystkie testy bez SQL, wskazane testy SQL i `dotnet format --verify-no-changes`.
3. Przed wydaniem: pełny runner SQL. Etap 1 zmienia zadania usługi Operations, więc także testy instalacji na jednym komputerze.
4. Zmiana reguły księgowania jest dopisywana do właściwego ADR.

**Wpisy już zapisane.** A2–A4 naprawią tylko nowe wyliczenia. Po etapie 1 trzeba sprawdzić dokumenty, które są już
w księdze: faktury z pozycją bez kolumny księgi, zaliczkowe, rozliczające zaliczkę i do paragonu. Program powinien je
wskazać, a o poprawieniu decyduje użytkownik.

## 8. Czego nie sprawdzono

- Stawek, progów i terminów nie porównano z przepisami. Osobno do sprawdzenia: `TaxLossRules.Limit` dopuszcza jednorazowe
  odliczenie straty bez względu na rok jej powstania.
- Usługa zgłoszeń PHP, JpkViewer, instalator i skrypty wydania.
- Zamykanie importu ze starego VATowca i jego słowniki.
- Część ekranów klienta: m.in. waluty, użytkownicy, kopie, integracje, składki ZUS, spis z natury, oraz pełna zgodność wiązań AXAML.
