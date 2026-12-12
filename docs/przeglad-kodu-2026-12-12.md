# Przegląd kodu VATowiec — 2026-12-12

Przegląd całościowy repozytorium na stanie commita `81ef95a` (ADR-076). Tryb wyłącznie do czytania:
nic nie zmieniono w kodzie, nie budowano, nie uruchamiano testów ani operacji na bazach.

**Zakres:** `src/Desktop` (widoki i modele widoku, 17,2 tys. linii), `src/Server/Api` (7,3 tys.),
`src/Server/Operations` (2,6 tys.), `src/Modules/Core` (Application 4,3 tys., Domain 2,9 tys.,
Infrastructure 11,8 tys. bez migracji), `src/SharedContracts` (3,1 tys.), `tests` (24,6 tys.),
konfiguracja, CI, licencje i dokumentacja. Przegląd prowadzono równolegle w sześciu obszarach;
ustalenia oznaczone **[zweryfikowano]** sprawdzono dodatkowo bezpośrednio w kodzie; **[H]** to hipoteza
wymagająca potwierdzenia uruchomieniem lub decyzji właściciela.

Numeracja linii dotyczy stanu z dnia przeglądu.

---

## 1. Streszczenie — co naprawić najpierw

Nie znaleziono błędu krytycznego: luki autoryzacji, utraty danych księgowych ani błędu w kryptografii
czy obliczeniach podatkowych. Model bezpieczeństwa (CSRF na każdym zapisie, resolver firmy, prawa
sprawdzane świeżo, sekrety poza bazą i logami, XML bez DTD) jest spójny z AGENTS.md. Poniżej dziesięć
spraw o największym skutku dla użytkownika lub eksploatacji, uporządkowanych według pilności.

| # | Problem | Skutek | Gdzie |
|---|---|---|---|
| 1 | Nieobsłużony wyjątek zatrzymuje całą usługę Operations **[zweryfikowano]** | stają NBP, KSeF, Latarnia, bramka JPK, kopie i provisioning; po restarcie pętla awarii | §5.1 A1 |
| 2 | Komunikaty postępu nie trafiają na ekran (`Report` bez powiadomienia) **[zweryfikowano]** | wpis zbiorczy setek dokumentów i oczekiwanie na bazę plików wyglądają jak zawieszenie | §3.1 A1 |
| 3 | Klient pokazuje fałszywe komunikaty 409/403 **[zweryfikowano]** | „Pozycja już istnieje” przy usuwaniu dokumentu z ewidencji; „brak uprawnień do kartoteki kontrahentów” w walutach, podatkach, wysyłce | §2.1 A3–A4 |
| 4 | Tabela „Złe długi (90. dzień)” niepodpięta do obsługi nagłówka **[zweryfikowano]** | brak sortowania, filtrów, kolumn — tabela wygląda jak inne, lecz jest głucha | §2.1 A1 |
| 5 | Domyślna stawka 23 % VAT należnego po stronie nabywcy **[zweryfikowano]** | zgadywanie stawki wbrew AGENTS §4; pojedynczy wpis przejdzie z 23 % | §4.1 A1 |
| 6 | `KorektaPodstawyOpodt` pomijane w pliku JPK, gdy wiersz ulgi nie ma daty **[zweryfikowano]** | plik przejdzie XSD, a merytorycznie będzie błędny | §4.1 A3 |
| 7 | Edycja kwoty w komórce ewidencji z przecinkiem oznacza wiersz jako „zmieniony ręcznie” **[zweryfikowano]** | dokument staje się „do sprawdzenia” bez zmiany wartości | §3.1 A4 |
| 8 | Lista wyboru strony dokumentu pomija kontrahentów bez kodu **[zweryfikowano]** | niezgodne z ADR-058 — kontrahent z importu nie do wybrania | §3.1 A15 |
| 9 | Jedna trwale zła deklaracja blokuje sprawdzanie UPO i statusów wysyłek dla całej firmy **[zweryfikowano]** | pozostałe deklaracje mogą nie być sprawdzone nigdy | §5.1 A3 |
| 10 | W publicznym repozytorium: NIP realnej spółki jako dane testowe, host i nazwy firm klientów właściciela **[zweryfikowano]** | niezgodne z zasadą „bez autentycznych danych podatników” | §7.1 |

Największy dług architektoniczny: `MainViewModel` (5613 linii w 40 partialach) i `MainWindow.axaml`
(1005 linii, 131 KB, kilka ekranów inline), importery (1250 linii) w `Api/Endpoints` wbrew ADR-046,
kody pól JPK rozproszone poza `JpkV7Fields`, siedem implementacji strefy czasowej Warszawy.

Największy problem ergonomii: każdy nowy ekran układa przyciski inaczej; kolumnę operacji z ADR-059 ma
tylko okno „Plik JPK_VAT” i karta kontrahenta; nazwy przycisków zamykających i mechanizmy potwierdzeń
występują w 4–5 wariantach; Esc/Ctrl+S/Enter działają w karcie kontrahenta, ale nie w edytorze dokumentu
ani na części tabel.

---

## 2. Klient — widoki Avalonia (`src/Desktop/*.axaml`, code-behind, tabele, usługi)

### 2.1 Błędy

**Istotne**

- **A1. Tabela złych długów nie jest podpięta przez `WireTable`.** **[zweryfikowano]**
  `src/Desktop/MainWindow.axaml.cs:46–49` podpina `EntryTable` i `PendingTable`, ale nie
  `VatRegistersScreen.BadDebtTable` (`src/Desktop/VatRegistersView.axaml:104`). Prawy przycisk nagłówka,
  lejek autofiltru, sortowanie i zapis układu kolumn nic nie robią. Poprawka: dodać do `WireTable`
  i sprawdzić gałąź `TableMoreRowsRequested`.
- **A2. Zamknięcie okna przy `IsBusy` jest po cichu odrzucane.** **[zweryfikowano]**
  `MainWindow.axaml.cs:86`: `e.Cancel = true; return;` bez komunikatu. Gdy operacja wisi (API 20 s,
  Operations nie odpowiada), „X” nie działa i użytkownik nie wie dlaczego. Poprawka: komunikat na pasku
  stanu albo zapamiętanie prośby o zamknięcie i wykonanie jej po zakończeniu operacji.
- **A3. Nieznane kody 409 dostają komunikat „Pozycja już istnieje. Odśwież listę przed ponowieniem.”**
  **[zweryfikowano]** `src/Desktop/Services/VatowiecApiClient.cs:766`. Klient zna tylko kody kartoteki.
  Serwer zwraca m.in. `document_in_vat_register` z dobrym polskim komunikatem („Najpierw wycofaj go
  z ewidencji…”, `DocumentEndpoints.cs:446`), `document_conflict`, `currency_stale`, `vat_entry_conflict`,
  `vat_entry_rejected` — żaden nie jest obsłużony ani w kliencie API, ani w modelach widoku (grep: 0).
  Poprawka: domyślna gałąź `Conflict => error?.Message ?? "Dane zmieniły się na serwerze…"`.
- **A4. Każde 403 to „Brak uprawnień do firmy lub kartoteki kontrahentów.”** **[zweryfikowano]**
  `VatowiecApiClient.cs:750`. Odmowa w walutach, parametrach podatkowych, integracjach, wysyłce
  deklaracji, rejestrach mówi o kartotece. Poprawka: preferować `error?.Message` z serwera, w braku —
  komunikat neutralny.

**Drobne**

- A5. `AdministrationDialogs.cs:110` — `copy.Click += async (_, _) => …` to `async void` poza
  `UiActions.Run`; wyjątek ze schowka trafi do „nieoczekiwanego błędu programu”.
- A6. `PersonalSetupWindow.axaml.cs:21, 47, 85, 92` — cztery `async void` (Personal wstrzymane, ale grep
  `async void` nie jest czysty; łącznie w Desktop 4 wystąpienia poza `UiActions.Run`).
- A7. `DocumentsView.axaml.cs:38–39`, `KsefView.axaml.cs:28–29` — brak przeglądarki PDF zgłaszany
  jako `ReportUnexpectedError(new InvalidOperationException(…))`: użytkownik widzi nazwę typu wyjątku,
  a ścieżka pliku z komunikatu ginie.
- A8. `DeclarationsView.axaml.cs:30` — plik > 20 MB rzuca `ArgumentException` → „nieoczekiwany błąd”;
  `VatImportView.axaml.cs` dla 30 MB robi to poprawnie przez `screen.Reject(...)`.
- A9. `TableFilterFlyout.cs:117` — jedyne miejsce wyświetlające surowy `ex.Message` (angielski tekst
  `HttpClient`).
- A10. `TableFilterFlyout.cs:189` — `Canonical` usuwa spację zwykłą, nie twardą (U+00A0), którą pl-PL
  używa jako separatora tysięcy; wartość skopiowana z komórki nie przejdzie w „od/do”. **[H]**
- A11. `MainWindow.axaml:523, 528` — `Watermark=` zamiast `PlaceholderText=` jak w 25 pozostałych polach.
- A12. `MarqueeText.cs` — `Formatted()` mierzy tekst `FontFamily.Default`, ignorując czcionkę kontrolki.
- A13. `TrimmedTextToolTip.cs` — przy każdym `PointerEntered` nowy `TextBlock`-sonda; w gęstej tabeli
  setki alokacji na ruch myszy.
- A14. `MainWindow.axaml.cs:537–538` — przy otwartym oknie kolumn albo pytaniu o porzucenie każdy klawisz
  jest `Handled = true` (także Tab, strzałki, spacja). **[H]** co do skutku dla pól wewnątrz okna.
- A15. `PasswordKeyDown`, `SearchKeyDown`, `OwnPasswordKeyDown` owijają każde naciśnięcie klawisza
  w `Run(async …)`; sprawdzać `Key.Enter` synchronicznie.
- A16. Konstruktor `MainWindow` — cztery osobne subskrypcje `model.PropertyChanged`; `ChangedAll()`
  wywołuje wszystkie dla każdej właściwości.
- A17. `TableStyles.axaml:103, 120–123` — `MinHeight 32` martwe: `ConfigurableTable.cs:172–186` nadpisuje
  28 px (ADR-061). Dwa źródła prawdy o wysokości wiersza.

### 2.2 Niespójności

- **B1. Nazwa przycisku zamykającego ekran:** „Wróć” (Documents, VatRegisters, Declarations, VatImport,
  Ksef, FakturaXl, Dictionaries, ExchangeRates, ServerCertificate), „Zamknij” (JpkVatFileView, edytor
  dokumentu, panel wysyłki, okno kolumn), „Wróć do kontrahentów” (`MainWindow.axaml:226`, waluty —
  otwierane z menu), „Wróć do kartoteki” (`:620`, ustawienia firmy — po ADR-056 wraca na pulpit),
  „Wróć do ustawień instalacji” (`UserAdministrationView.axaml:8`). Dwa ostatnie wprost mylą.
- **B2. Kolumna operacji po prawej (ADR-059) tylko w `JpkVatFileView` i karcie kontrahenta.**
  DocumentsView (lista: WrapPanel na górze; edytor: pasek na dole razem z „Usuń dokument”),
  VatRegistersView, DeclarationsView (dwa WrapPanele), VatImportView, KsefView, FakturaXlView,
  Dictionaries, ExchangeRates, ServerCertificate — działania w poziomych panelach różnej wysokości.
- B3. Dwa style `StackPanel.field`: `CardStyles.axaml` (szerokość do treści, ADR-060) i lokalny
  w `DocumentsView.axaml` (`Width="190"` dla wszystkich pól, także kraj i nr domu).
- B4. Cztery mechanizmy potwierdzeń: okno `AdministrationDialogs.Confirm`, inline CheckBox „Potwierdzam
  usunięcie” + przycisk (dokument, token KSeF), „Tak, usuń firmę”, nakładka `DiscardPrompt`.
- B5. „Odśwież” w 8 wariantach („Odśwież listę/stan/szczegóły/historię/słownik/z bazy/… porzuć zmiany”).
- B6. „(Zaznacz wszystko)” w nawiasach (`TableFilterFlyout.cs:24`) vs „Zaznacz wszystkie” gdzie indziej.
- **B7. Pisownia nazwy programu:** „Vatowca”/„Vatowcu” w 15 miejscach tekstów UI **[zweryfikowano]**
  (`FakturaXlView.axaml:32`, `MainWindow.axaml:540`, `VatImportView.axaml:30`,
  `FakturaXlViewModel.cs:63,147`, `KsefViewModel.cs:78`, `VatImportViewModel.cs:73,94` i inne) obok
  poprawnego „VATowcu” w `VatowiecApiClient.cs`, KsefView, ServerCertificateView. AGENTS: program nazywa
  się VATowiec.
- B8. Dwa identyczne bloki przypomnienia o kopii (`MainWindow.axaml:131–139` i `145–153`).
- B9. Trzy warianty `Process.Start` z try/catch (`GusWebsiteClick`, `DataPortWebsiteClick`, `OpenFile`).
- B10. `MainWindow.axaml` — 1005 linii, 131 KB: ekrany walut, ustawień instalacji, firm, polityki haseł,
  ustawień firmy i logowania inline; wcięcia w `:356–361` odbiegają od reszty pliku.
- B11. Wprowadzanie miesiąca: `TextBox` „RRRR-MM” (FakturaXl, JpkVatFile) vs `TablePeriodBar`
  (Documents, KSeF, VatRegisters).
- B12. Daty: `CalendarDatePicker` (dokument, kontakty, historia nazwy) vs `DatePicker` (data stanu wykazu
  MF, kursy) vs wolny tekst „rrrr-mm-dd gg:mm:ss” dla daty nadania numeru KSeF.
- B13. Komunikat stanu ekranu w różnych miejscach: pod tabelą (Documents), w nagłówku sekcji
  (Declarations, VatImport), nad tabelą pogrubiony + obok przycisku (Ksef), globalny `Message` na dole
  (czerwony, bez rozróżnienia błąd/informacja).
- B14. Enter na wierszu tabeli: działa w Documents, Dictionaries, kontrahentach; brak w VatRegisters,
  KSeF, Declarations, Users (ADR-061: Enter — szczegóły).

### 2.3 Usługi klienta — sprawdzone i w porządku

Hasło wyłącznie w Windows Credential Manager (ADR-032); walidacja TLS standardowa albo z kotwicą CA
przypiętą do hosta i portu, bez „akceptuj wszystko” (`VatowiecApiClient.cs:235`, ADR-047); cookie
i CSRF tylko w pamięci; heurystyczne sprawdzenie 2677 nazw składowych — żaden segment ścieżki
`{Binding …}` nie jest nieznany.

---

## 3. Klient — modele widoku (`src/Desktop/ViewModels`)

Statystyka: `MainViewModel` 5613 linii w 40+ partialach; wszystkie VM 9923 linii; `VatowiecApiClient`
804 linie. W `ViewModels/` brak `async void`.

### 3.1 Błędy

**Istotne**

- **A1. `MainViewModel.Report` nie powiadamia o zmianie.** **[zweryfikowano]**
  `src/Desktop/ViewModels/MainViewModel.Documents.cs:78`: `private void Report(string text) => message = text;`
  bez `Changed(nameof(Message))`; `Run` wywołuje `ChangedAll()` dopiero w `finally`. Skutki:
  - `VatRegistersViewModel.cs:335–365` (`RegisterSelected`): licznik „Do ewidencji: N z M” co 20
    dokumentów nie pojawia się do końca operacji;
  - `DeclarationsViewModel.cs:277–288` (`Pending<T>`): 20 prób × 3 s oczekiwania na bazę plików —
    przez minutę brak informacji;
  - `DocumentsViewModel` (`OpenContractorCard`), `DocumentDictionariesViewModel.cs:205` — `report(...)`
    poza `run` nie trafia na ekran.
  Wzór poprawny: `ReportLockedCell` w `MainViewModel.CellEditing.cs:44`.
- **A2. Settery z `_ = run(...)` przy `busy` cicho nic nie robią** — kontrolka pokazuje nową wartość,
  dane są stare: `VatRegistersViewModel.cs:116–127` (`Register`, `OnlyJpk`, `ShowPending`,
  `ShowBadDebts`), `KsefViewModel` (`Role`), `VatImportViewModel` (`Selected` → problemy importu się nie
  wczytają), `DocumentDictionariesViewModel.cs:101` (`Definition` — ComboBox pokazuje nowy słownik,
  tabela stary), `MainViewModel.Users.cs:18, 89`. Poprawka: przy odrzuceniu przywrócić poprzednią
  wartość i powiadomić, albo kolejkować ostatnie żądanie; minimalnie komunikat „Trwa inna operacja…”.
- **A3. Zatwierdzenie komórki ewidencji/deklaracji ginie bez śladu przy `busy`.**
  `MainWindow.axaml.cs:38–41` → `VatRegistersViewModel.WriteCell` (`:241`) i
  `DeclarationsViewModel.WriteCell` (`:269`) idą przez `run`; te tabele nie mają stanów komórki
  (`TableCellState` tylko dla kontrahentów i pozycji karty). Wpisana wartość znika bez komunikatu.
- **A4. `WriteCell` porównuje tekst, nie wartość.** **[zweryfikowano]**
  `VatRegistersViewModel.cs:243–244`: `before = TableFilters.Canonical(row.Cell(column))` daje
  `1234.56`; użytkownik wpisuje `1234,56` → ciągi różne → zapis tej samej kwoty, serwer ustawia
  `ManualChangedAtUtc`, dokument staje się „do sprawdzenia”. To samo `DeclarationsViewModel.cs:271–272`.
  Poprawka: porównywać po sparsowaniu.
- **A5. Zmiana słownika / otwarcie innego wpisu kasuje niezapisany formularz bez pytania.**
  `DocumentDictionariesViewModel.cs:101` → `Select()` (`:126`) zeruje `fields`/`editing`; `Open()`
  (`:181–186`) nadpisuje. `IsDirty` (`:115`) liczony, ale nie sprawdzany — inaczej niż we wszystkich
  ekranach `MainViewModel` (np. `Details.cs:30–31`).
- **A6. Pollingi poza bramką `Run` z wąskim `catch`.** `KsefViewModel.Poll`, `FakturaXlViewModel.Poll`,
  `VatImportViewModel.Poll` łapią `ApiException/HttpRequestException/ArgumentException`, nie łapią
  `TaskCanceledException` (timeout 20 s) ani `JsonException`; 401 połykane bez `ResetSession`.
  Wzór poprawny: `MainViewModel.Backups.cs:120`, `KsefLighthouse.cs:50–51`.
- **A7. Wpis zbiorczy do ewidencji: wyjątek inny niż `ApiException` przerywa pętlę bez podsumowania.**
  `VatRegistersViewModel.cs:335–365` — zerwanie sieci przy 300. dokumencie: `ShowResults()` się nie
  wykonuje, użytkownik nie wie, które dokumenty weszły. Brak możliwości przerwania.
- **A8. ADR-066 — błąd ładowania rachunków zostawia automatyczny rachunek poprzedniego sprzedawcy.**
  `DocumentEditor.cs:653–678` (`FillBankAccount`): przy wyjątku loadera `return` przed usunięciem wiersza
  `IsAutomatic`. Loader nie łapie `TaskCanceledException`/`JsonException`.
  Potwierdzone poprawne: otwarcie dokumentu niczego nie zmienia (`DocumentsViewModel.cs:41–46`),
  rachunek ręczny nie jest ruszany (`:298–316`).
- **A9. `CheckPdf` łapie `OperationCanceledException`** — timeout (dziedziczy po nim) traktowany jak
  anulowanie: tekst „Sprawdzanie danych dokumentu…” zostaje na stałe, przycisk PDF nieaktywny.

**Drobne**

- A10. `VatRegistersViewModel.cs:116–127` — `sideChanged ? Reload() : Show()`, gdzie `Reload() => Show()`.
- A11. `VatBadDebtRow.Cell("State")` używa `DateTime.Today`, choć VM ma wstrzykiwalne `today`.
- A12. `DocumentEditor.cs:450, 589` — zmiana `IssueDate` wywołuje dobór rachunku (ADR-066 wymienia tylko
  walutę, sprzedawcę i formę płatności). **[H]**
- A13. `DocumentEditor.cs:640–643` — zmiana z przelewu na gotówkę / usunięcie wiersza płatności nie usuwa
  automatycznego rachunku. ADR-066 tego nie rozstrzyga — do decyzji właściciela.
- A14. `BankAccountRow.From` tworzy `Choice` z etykietą „Rachunek nr {id}” bez kontrahenta — po otwarciu
  dokumentu może być widoczna etykieta zamiast numeru. **[H]**
- **A15. `DocumentsViewModel.LoadContractors` (`:99–102`) szuka z `Limit: 200` bez `IncludeOutside`**
  **[zweryfikowano]** (`SharedContracts/ContractorRequests.cs:15` domyślnie `false`). ADR-058: listy
  wyboru strony dokumentu szukają we wszystkich kontrahentach — kontrahent z importu bez kodu nie
  pojawi się na liście strony.
- A16. `DocumentsViewModel.ReadRows(0)` po `Save`/`Delete` zeruje zaznaczenie; `DeclarationsViewModel.Accept`
  i `VatImportViewModel.SetConflicts` zachowują je po Id.
- A17. Ciche `catch (ApiException) {}`: `DocumentsViewModel.LoadVatRegister`,
  `DocumentVatRegisterViewModel.LoadRegisters`, `MainViewModel.CardPreview.cs:67–69` — 403 wygląda jak
  „brak danych”.
- A18. `MainViewModel.VatRegisters.cs:54–58` — gdy `OpenDocuments()` wróci bez utworzenia `documents`
  (busy / porzucenie), `OpenId` się nie wykona, bez komunikatu.
- A19. `UserAccessEditor.cs:40` — `Permissions.SingleOrDefault(x => x.Code == "ViewProfile")!` — NRE,
  gdy katalog praw nie zawiera `ViewProfile`. **[H]**
- A20. `MainViewModel.Users.cs:103–115` — `ReadAdminUsers` czyta wszystkie konta po 50 bez górnego limitu
  (`DetailTable.cs:30` ma `DetailRowsLimit = 2000`).
- A21. `MainViewModel.Details.cs:163` — `SelectedAddressType` setter woła `ChangedAll()` także bez zmiany
  wartości — ten sam wzór, który przy `SelectedContactPosition` (`:133–140`) powodował pętlę. **[H]**
- A22. Auto-właściwości bez `PropertyChanged` działające tylko dzięki `ChangedAll()` w `finally`:
  `Contractors.cs:18`, `Details.cs:112, 142, 157, 165–173`, `Users.cs:45`, `FinanceEditors.cs`
  (`IsActive`), `JpkVatFileViewModel.cs`; `ClearContractorState()` (`:231`) resetuje `FilterCountry` bez
  notyfikacji.
- A23. `LocalTable.cs` — `FilterValue` dla `DateTimeOffset` daje lokalną `DateOnly`, a
  `TableFilters.Canonical` (`SharedContracts/TableFiltering.cs:81–93`) używa UTC — filtr daty może dać
  inny dzień po 22:00. **[H]**
- A24. `VatowiecApiClient.cs` — każdy zapis pobiera świeży CSRF (`api/v1/auth/csrf`): 2 żądania na
  operację; wpis zbiorczy 500 dokumentów = 1000 żądań.

### 3.2 Niespójności i dług

- **B1. `MainViewModel` jako „god object” (5613 linii) vs ADR-046.** Nowe ekrany (dokumenty, KSeF,
  FakturaXL, import, ewidencja, deklaracje, JPK, certyfikat, kursy) mają własne VM — dobrze. Pełna logika
  nadal w partialach: `Users`+`ArchivedUsers` (~280 l.), `PasswordPolicy`, `CompanyOperations`+
  `CompanyDeletion`+`CompanyRestore`+`Backups` (~520 l.), `Currencies` (~360 l.), `TaxSettings`, `Gus`,
  `DataPort`, `Finance`, `Verifications`, `Details`+`DetailTable`+`CellEditing`. Kandydaci do wydzielenia
  w pierwszej kolejności: Users/PasswordPolicy, CompanyOperations/Backups, Currencies, TaxSettings.
- B2. Długie koniunkcje flag ekranów powtarzane w `Contractors.cs:39–40, 59` i `Dashboard.cs` — każdy
  nowy ekran wymaga dopisania do 4 miejsc. Jedno pole `activeScreen`.
- B3. Powielony wzorzec `Open*` w `MainViewModel.{Documents,VatRegisters,Declarations,JpkVat,Ksef,FakturaXl}.cs`,
  `Currencies.cs:233–240`, `Backups.cs:53–60`.
- **B4. ADR-056 — zamknięcie ekranu ma wracać na pulpit, a `CloseDocumentArea` otwiera kartotekę.**
  **[zweryfikowano]** `MainViewModel.Documents.cs:72` → `NavigateContractors()`; pozostałe `Close*`
  (`Currencies.cs:261`, `Backups.cs:101`, `Users.cs:243`, Gus/DataPort) wracają na pulpit. Do decyzji
  właściciela, które zachowanie jest właściwe.
- B5. Formaty dat: `dd.MM.yyyy` (`DocumentText.Date`, `CellEditing.cs:86`) vs `yyyy-MM-dd`
  (`DocumentEditor.PartyViewsTitle`, `FakturaXlViewModel`, `ServerCertificateViewModel.cs:34–44`,
  `CompanyOperations.cs:187`, `CompanyDeletion.cs:19`, `CompanyRestore.cs:62–73`, `Backups.cs:29–50`,
  `Verifications.cs:93–100`) vs `"g"` (`Users.cs:25`, `UserAdministrationHistoryRow.cs:7`,
  `PasswordPolicyEditor.cs:40`).
- B6. `Permissions.Contains` raz z `StringComparer.Ordinal` (`Contractors.cs:38`, `Details.cs:123`,
  `Verifications.cs:50`), raz bez (`Currencies.cs:19–20`, `Ksef.cs`).
- B7. Cztery parsery kwot: `DocumentText.Decimal`, `TableFilters.Canonical`,
  `DeclarationSubmissionViewModel.ParseAmount`, `JpkVatFileViewModel.Amount()`, `FinanceEditors.Decimal`.
- B8. Trzy mechanizmy pytania o porzucenie zmian (`RequestDiscard`, `cardFromDocument ? HasCardChanges :
  HasUnsavedChanges` w `Contractors.cs:199`, brak w `DocumentDictionariesViewModel`).
- B9. Komentarze po angielsku w `Currencies.cs:119–194`, `Finance.cs:41–43`, `Users.cs:176, 212`,
  `LoginPreferences.cs:103–196`, `UserAccessEditor.cs:57` — reszta repozytorium po polsku.
- B10. Martwy/wątpliwy kod: `VatRegistersViewModel.Reload()`; `DocumentVatRegisterViewModel.DefaultMarginRate`
  na stałe „23% (domyślnie)”; `TradeTermsEditor.Summary()` daje „Termin:  dni” przy pustym `Days`;
  `Verifications.cs:104–108` `VerificationSummary` równolegle z `VerificationFields`.
- B11. `ContractorEditor.IsDirty`/`DetailEditor.IsDirty`/`DocumentEditor.IsDirty` serializują cały obiekt
  do JSON przy każdym odczycie, a `HasUnsavedChanges` jest odpytywane przy każdym `ChangedAll`.
- B12. `Currencies.cs:36` — każdy `CurrencySelection` dostaje `() => ChangedAll()`.

---

## 4. Logika dziedzinowa (`Core/Application`, `Core/Domain`, `SharedContracts`)

### 4.1 Błędy

**Istotne**

- **A1. `BuyerPercent` zwraca 23 % jako domyślną stawkę VAT należnego.** **[zweryfikowano]**
  `src/Modules/Core/Application/VatEntryCalculator.cs:372–377`: przy pozycji bez stawki (WNT, import
  usług, RC) — `warn(...)` i `return 23m`. Wbrew AGENTS §4 („nie zgaduj stawek”). Jeśli uwaga nie ma
  przedrostka `Info`, wpis zbiorczy się wstrzyma, ale pojedynczy wpis z propozycji przejdzie z 23 %.
  Podobnie `:301` — stawka marży jako literał `23m`. Propozycja: bez stawki — brak kwot po stronie
  nabywcy + uwaga blokująca; 23 % najwyżej jako podpowiedź w UI (`BuyerRateId`); literał jako nazwana
  stała z okresem obowiązywania (AGENTS §3.7).
- **A2. Rozliczenie groszy do stopki działa tylko gdy `whole`.** `VatEntryCalculator.cs:172–176`
  (`Reconcile`): przy dokumencie ujmowanym w kilku przebiegach suma VAT części może różnić się od stopki
  o grosze bez żadnej uwagi. `Coverage` ma już kwoty zapisanych wierszy — można ostrzegać.
- **A3. `KorektaPodstawyOpodt` emitowane tylko, gdy jest `PaymentDueDate` albo `PaidDate`.**
  **[zweryfikowano]** `JpkV7.cs:179–181`; `Check()` (`:100–115`) tego nie zgłasza. Wiersz ulgi bez daty
  (import JPK, edycja w komórce) daje plik zgodny z XSD i merytorycznie błędny (kwoty ujemne bez
  oznaczenia). Propozycja: błąd w `Check`.

**Drobne**

- A4. `JpkV7.cs:228–232` — `Text()` cicho ucina `NazwaKontrahenta` do 512 i `DowodSprzedazy`/
  `NrKontrahenta` do 256; `Check` sprawdza tylko długość numeru dokumentu. **[zweryfikowano]**
- A5. `JpkV7.cs:214, 228–232` — pusta wartość → literał `BRAK` także w `DowodSprzedazy` (wiersz bez numeru
  dowodu przejdzie XSD). `Check` powinien blokować pusty numer dowodu.
- A6. `VatEntryCalculator.cs:488` — rejestr `DeductionPercent = 0` i `ApplyProportion` bez współczynnika
  roku: wiersz bez kwot i bez przyczyny wyłączenia (`NoDeduction` nie ustawione). **[H]** co do braku
  wcześniejszej uwagi.
- A7. `VatEntryCalculator.cs:79, 134, 151` — brak wszystkich dat → `ctx.Today` jako data i okres,
  z uwagą niewstrzymującą; przy wpisie zbiorczym „dzisiaj” jest mylące — powinna wstrzymywać.
- A8. `VatJpkOrder.cs:31, 47, 48` — `Date ?? DateOnly.MinValue`: wiersze bez daty na początku miesiąca
  w pliku, a ekran sortuje puste na końcu — inna kolejność. **[H]** co do intencji; dopisać w ADR-069 §8.
- A9. `KsefFaWriter.cs:319` — `IsSet`: `"nie" or "NIE"` bez `OrdinalIgnoreCase` — `"Nie"`, `"No"`
  uznawane za ustawioną flagę (P_16/P_17/P_18/P_23 = 1). **[zweryfikowano]**
- A10. `KsefFaWriter.cs:458` — `NumberStyles.Number` dopuszcza separator tysięcy: „1,234” → 1.234
  zamiast 1234 (niejednoznaczne).
- A11. `KsefFaWriter.cs:132, 191, 370, 380` — `Take(31/100/50000/101)` cicho ucina nadmiar elementów
  (`Podmiot3`, `Zamowienie`); ADR-065 wymaga zgłaszania, nie pomijania.
- A12. `FakturaXl.cs:55` — `data_nadania_numeru` z `DateTimeStyles.AssumeLocal` (strefa serwera) —
  inne parsery używają `AssumeUniversal`; na serwerze w UTC data KSeF przesunie się o 1–2 h, przy granicy
  miesiąca zmienia okres (ADR-069: data KSeF wg czasu polskiego). **[H]** co do formatu FakturaXL.
- A13. `VatEntryRules.cs:53` — komunikat „nie może być ujemna” także dla przekroczenia maksimum.
- A14. `JpkV7Compare.cs:58` — `(long)v` obcina ułamek przy odczycie pól deklaracji ze starego pliku.
- A15. `JpkSignedMetadata.cs:346–347` — transformacja XPath w dozwolonych (powierzchnia DoS, ryzyko
  niskie); `:442–446` `Normalize` porównuje wszystkie atrybuty poza `xmlns` — narzędzie podpisu dodające
  `Id` na korzeniu da fałszywe „inna treść”. **[H]** — sprawdzić na pliku z profilem zaufanym.

**Sprawdzone i poprawne:** algorytmy bramki MF (AES-256-CBC/PKCS7, RSA PKCS#1 v1.5, MD5 części, SHA-256
dokumentu, części ≤ 62 914 560 B), weryfikacja XAdES, link KOD I, sumy kontrolne NIP/REGON/PESEL/FI/HR,
zaokrąglenie deklaracji `AwayFromZero`, formuły P_38/P_48/P_51/P_53, kolejność `ZakupWiersz` = XSD,
`DeductionWindow` (V7M i V7K), `NbpDates.Chunks` (93 dni), limity `VatBadDebtCalculator`, brak doboru
kursu dla faktury, Domain bez zależności od EF/HTTP/Avalonia.

### 4.2 Niespójności i dług

- **B1. Kody pól JPK poza `JpkV7Fields`** (AGENTS: „nie rozpraszaj ich po kodzie”): `JpkVat.cs:26–28`
  (duplikat `SaleTaxPlus/SaleTaxMinus/PurchaseTax`), `JpkVat.cs:134–135`, `JpkV7.cs:212–224` (`SaleFlags`,
  `SaleProofs`, `PurchaseProofs`, `SaleFields`, `PurchaseFields`, `RowPairs`), `JpkV7Declarations.cs:115–132`,
  `VatBadDebtCalculator.cs:17–19`, `VatEntryCalculator.cs:491` (`"K_40"…"K_43"`), `VatJpkOrder.cs:179–180`
  i `JpkV7Rows.cs:20` (`ProofMarkers` duplikat). Literał `"KorektaPodstawyOpodt"` w 5 miejscach.
- B2. `JpkV7Fields.SaleMarkers` (`DocumentContracts.cs:483–486`) miesza flagi TWybor1, `TypDokumentu`
  i `KorektaPodstawyOpodt`; writer rozdziela je ręcznie.
- B3. `EuPrefixes` liczone w 4 kopiach: `JpkV7Rows.cs:18`, `JpkVat.cs:137`, `JpkFa.cs:157`, `FakturaXl.cs:91`.
- **B4. Strefa czasowa Warszawy w ≥ 7 implementacjach z różną strategią:** `Ksef.cs:47`,
  `ExchangeRates.cs:57–58`, `Domain/ContractorName.cs:43`, `DeclarationService.cs:313`,
  `DeclarationSubmissionService.cs:20`, `JpkVatFileService.cs:307` (samo `"Europe/Warsaw"` — na Windows
  bez ICU rzuci `TimeZoneNotFoundException`). Jedna klasa `PolishTime`.
- B5. Pomocniki parsowania XML (`Child/Text/Int/Dec/Date`) powielone w `JpkVat.cs`, `JpkFa.cs`,
  `JpkDeclarationReader.cs`, `FakturaXl.cs`, `JpkGateway.cs`.
- B6. `VatRegisterKind` (Domain) vs literały `"Sale"/"Purchase"` w SharedContracts
  (`VatEntryContracts.cs:122`, `VatRegisterContracts.cs:108`, `ContractorFinanceContracts.cs:41`,
  `DocumentContracts.cs:159, 440, 447`); `VatEntryEventKind` vs `VatEntryEventKinds` — te same stałe
  w dwóch miejscach.
- B7. Symbole rodzajów dokumentów („FS”, „FKS”…) i kategorii VAT („KR”, „WDT”, „EX”, „RC”, „TAXI”, „OSS”)
  jako literały w `KsefFa.KindSymbol`, `FakturaXlMapping`, `JpkVatMapping` — bez jednego miejsca stałych.
- B8. `JpkVatMapping` (import) równolegle do słownika `ref.VatFaMappings` — dwa źródła prawdy (dług
  świadomy, zapisać w ADR-069 jako do spłaty).

### 4.3 Luki w testach kalkulatorów

- `VatEntryCalculatorTests` (20): brak — dokument bez pozycji w walucie obcej; częściowe ujęcie (`!whole`,
  potwierdziłby A2); `BuyerPercent` bez stawki (A1); `ApplyProportion` ze współczynnikiem (różny rok
  prawa vs rok okresu) i `ReduceNetAmount = false`; `DeductionPercent = 0` + `ApplyProportion` (A6);
  `MarginPurchases`; MK/VAT_RR/WEW przy zakupie; FP + TP razem; TT_D; IMP z mapy; korekta zwiększająca
  z kilkoma okresami pierwotnymi; brak wszystkich dat (A7).
- `VatBadDebtCalculator`: brak — kilka terminów płatności (raty), limit 3 lat, `request.Amount` ręcznie,
  `value > gross`, dwa zmniejszenia tej samej faktury i zapłata wskazująca jedno, `K_46` dla faktury
  zagranicznej (powinno blokować).
- `JpkV7Tests` (15): brak — `Text()` ucinanie i `BRAK` (A4/A5), `KorektaPodstawyOpodt` bez daty (A3),
  `Check()` dla każdego komunikatu, kontrahent UE bez `KodKrajuNadaniaTIN`.
- `KsefFaWriterTests` (8): brak — `Podmiot3` (> 100), `PodmiotUpowazniony`, `Zamowienie`, `Rozliczenie`,
  `Platnosc` częściowa/`Skonto`, `Zalacznik`/`NST`/`Transport` jako problem, marża, `OkresFa`,
  `KursUmowny` (A10), `IsSet("Nie")` (A9), limity `Take` (A11).
- `JpkGatewayPackageTests` (14): brak — wiele części (ten sam IV każdej części), `FormCode` V7K, podpis
  z dodatkowym atrybutem `Id` na korzeniu (A15).
- Bez osobnych testów: `JpkDeclarationReader`, `JpkUpoReader`, `KsefVerificationLink`, `TaxOfficeCatalog`,
  `DocumentNumbering`. **[H]**

---

## 5. Serwer — Infrastructure i Operations

### 5.1 Błędy

**Istotne**

- **A1. Nieobsłużony wyjątek zatrzymuje całą usługę Operations.** **[zweryfikowano]**
  `src/Server/Operations/OperationsWorker.cs:38` (i `:64, :88, :104, :119, :134, :156`) łapie tylko
  `SqlException | InvalidOperationException | CompanyOperationException | DbUpdateException`;
  `CompanyOperationExecutor.cs:65–73` podobnie. Brak ustawienia `BackgroundServiceExceptionBehavior`
  (grep: 0), więc domyślnie wyjątek innego typu kończy `ExecuteAsync` i **zatrzymuje host**: stają NBP,
  KSeF, Latarnia, bramka JPK, kopie i provisioning. Źródła: `JsonSerializer.Deserialize` manifestu bez
  `catch (JsonException)` (`CompanyOperationExecutor.Backup.cs` `FileStoresFromManifest`,
  `FileStoreBackup.cs` `RestoreFileStores`) — uszkodzony/obcy `.manifest.json`; `InvalidDataException`
  z `new ZipArchive` (`Integrations/KsefClient.cs:146`); `FormatException` z `JsonNode`
  (`KsefClient.cs:52, 59, 63–64`). Operacja zostaje `Running` do wygaśnięcia dzierżawy; po restarcie jest
  przejmowana ponownie i znów wywala proces (pętla awarii). Poprawka: końcowy `catch (Exception)` →
  `Record(..., new OperationFailure("operation_failed", reconcile: true))` z logiem typu wyjątku; w pętli
  workera i każdym `Sync*` catch-all z odczekaniem; jawne `catch (JsonException)` przy manifestach.
- **A2. KSeF: wiersz `ksef.Downloads` zostaje „zombie” w stanie `Running`.** **[zweryfikowano]**
  `KsefSyncService.cs:70–71` zapisuje `Running` przed `try`; `try` (`:87–106`) łapie tylko
  `KsefException`, `HttpRequestException`, `TaskCanceledException`; brak `finally`. Inny wyjątek
  (ZIP, `CryptographicException` z `Decrypt`/`KsefTokenKeys.Load`, JSON) zostawia wiersz `Running`,
  `NextRunAtUtc` bez zmian → przy każdym obiegu kolejny wiersz `Running` i kolejne logowanie do KSeF.
- **A3. Głodzenie kolejki sprawdzeń/wysyłek JPK przez jedną trwale złą deklarację.** **[zweryfikowano]**
  `JpkGatewaySyncService.cs:67–76`: po pierwszym `JpkGatewayException` → `return done`;
  `JpkGatewayClient.cs:59` rzuca ten wyjątek dla każdego niesukcesu HTTP, także 4xx (np. ręcznie wpisany
  nieznany numer referencyjny). `GatewayCheckedAtUtc` zapisuje tylko `ApplyGateway`, a
  `DeclarationService.GatewayPending` (`:349–355`) nie ma `OrderBy` — taka deklaracja wraca w każdym
  obiegu, pozostałe mogą nie być sprawdzane nigdy. To samo `JpkSubmissionService.cs:65–75` dla statusów
  TEST. Poprawka: rozróżnić awarię bramki (5xx/timeout → przerwać obieg) od 4xx (zapisać kod i
  `GatewayCheckedAtUtc`, kontynuować); deterministyczne `OrderBy`.

**Drobne**

- A4. `Persistence/DeclarationService.cs:270, 814` — pole instancji `accepted` jako zmienna między
  `Apply` i `UpdateField`; drugie wywołanie w tym samym scope wywoła `PersistKsefMarkers`.
- A5. `CompanyOperationExecutor.FileStoreBackup.cs:105` — interpolacja nazwy bazy w `UPDATE core.FileStores
  SET DatabaseName = N'{name}'` (nazwa jest sprawdzonym identyfikatorem, ale to jedyne miejsce bez parametrów).
- A6. `CompanyOperationExecutor.Delete.cs:195–205` — `Purge` nie usuwa `ops.KsefSchedules` firmy i nie
  zapisuje ich w `.history.json` (ADR-045).
- A7. `Operations/CompanyBackupService.cs:62–63` — `LastSuccess` = `Max(CreatedAtUtc)` po wszystkich
  kopiach, łącznie z `PreRestore` i usuniętymi rotacją; przypomnienie liczy od kopii przedodtworzeniowej.
- A8. `Registries/DataPortClient.cs:62` — `catch (OperationCanceledException)` bez `when
  (!ct.IsCancellationRequested)`: anulowanie przez klienta = „Timeout” w audycie. `NbpClient.cs:86` robi
  to poprawnie.
- A9. „Dziś” w UTC zamiast czasu polskiego: `CompanyDbContext.cs:265` (`ApplyRename` — nowa wersja nazwy
  kontrahenta między 22:00 a północą dostaje `ValidFrom` = wczoraj), `Contractors/IdentifierChecks.cs:17, 52`.
- A10. `DeclarationService.cs:306–316` `Date()` — tekst z `T` bez strefy → strefa serwera, sama data →
  Warszawa. Niespójne.
- A11. `JpkGatewaySyncService.cs:26, 31–32`, `JpkSubmissionService.cs:24` — `private static DateTimeOffset
  nextRun` w usłudze scoped (stan statyczny; pozostałe syncy trzymają punkt kontrolny w DB).
- A12. `Integrations/KsefLighthouse.cs:110, 126` — `ExecuteDeleteAsync` i `SaveChangesAsync` poza wspólną
  transakcją: błąd między nimi zostawia pustą kopię Latarni do następnego obiegu.
- A13. `ServerTls/ServerTlsStore.cs:108` — `DataProtectionProvider.Create(...)` przy każdym `Protector()`.
- A14. `Persistence/JpkVatFileService.cs:315–321` — replay `Generate` nie porównuje `RequestHash`
  (`"generated"`/`"submission"` na stałe): ponowienie tego samego `OperationId` z inną treścią zwraca
  stary wynik bez 409, inaczej niż `VatEntryService.Save` i `DeclarationService.Add`.
- A15. `CompanyOperationExecutor.Backup.cs:41–63` — po checkpoincie `BackupWritten` błąd `RESTORE VERIFYONLY`
  → `sql_xxx` bez `reconcile`; bezpieczne, ale wymaga ręcznego ponowienia.

**Sprawdzone i poprawne:** `BackupStorage.FullPath` odrzuca ścieżki bezwzględne i `..`; nazwy baz przez
`IsSafeIdentifier`; markery, `sp_set_session_context` i `WITH MOVE` parametryzowane; `RESTORE` bez
`REPLACE`; usuwanie baz plików tylko ze znacznikiem `CompanyId`; rotacja tylko plików z manifestem;
ukryte 10-minutowe opóźnienie zachowane; resolver sprawdza `CompanyAccess`, profil i migracje; brak
JOIN-ów między bazami; `VatEntryService` pod `sp_getapplock` w transakcji; KSeF token RSA-3072 OAEP-SHA256;
`RemoveAllLoggers()` na klientach z sekretami; numer sesji przed `Put Blob`; `Put Blob` tylko na host MF;
`TableFiltering` wyłącznie parametry, `TableSorting` z `Id` na końcu; `decimal(18,2)`/`(24,12)`;
`IsRowVersion()` na tabelach edytowalnych; kaskady tylko wg ADR-075/076; seedy idempotentne.

### 5.2 Niespójności i dług

- B1. Tworzenie `CompanyDbContext` ręcznie w 5 miejscach (`KsefSyncService.cs:59–61`,
  `JpkGatewaySyncService.cs:57–59`, `JpkSubmissionService.cs:55–57`, `CompanyOperationExecutor`,
  `Files/CompanyFileStorage.cs:86`); `AddDbContext<CompanyDbContext>` w `DependencyInjection.cs:60–63`
  używany wyłącznie przez testy.
- B2. Cztery wzorce `sp_getapplock`: `CompanyWriteLock` (parametryzowany, z `ct`),
  `UserAdministrationService.cs:82`, `CurrencySettingsService.cs:39` (bez `CancellationToken` w całej
  usłudze), `ExchangeRateSyncService`, `PersonalBootstrapDefaults.cs:80`.
- B3. `core.ContractorCreateOperations` obsługuje kontrahentów, słowniki, `VatEntry`, `Declaration`,
  `DeclarationSubmission` — nazwa myli; `RequestHash` raz sprawdzany, raz stały (A14).
- B4. `audit.DocumentChanges` zbiera też deklaracje, wysyłki i ewidencję; `audit.CompanyProfileChanges` —
  `AuthorizationIncome`. `ContractorChanges` ma `IsRowVersion()` mimo niezmienności. Niezmienność
  `ContractorChanges`/`DocumentChanges` pilnuje tylko EF (`PrepareChanges`), bez wyzwalacza jak
  w `CompanyProfileChanges`/`ExchangeRateOperations`. **[H]**
- B5. `DateTimeOffset.UtcNow` zamiast `TimeProvider`: `TrackedChanges.cs:10`, `CompanyDbContext.cs:265`,
  `RegistryAdapters.cs:141, 159`, `KsefClient.cs:192`, `PersonalBootstrapDefaults.cs:43, 60, 112`;
  w API: `GusConfigurationEndpoints.cs:263, 301`, `DocumentEndpoints.cs:157`.
- B6. Listy `catch (Exception e) when (e is SqlException or …)` powtórzone 7× w `OperationsWorker.cs`
  i w każdym `*SyncService` — jedna metoda `IsExpected(Exception)` rozwiązałaby też A1.
- B7. Schematy: słowniki dokumentów rozdzielone między `ref` (`VatRates`, `DocumentDescriptionKinds`,
  `VatRegisters`) i `doc` (`DocumentKinds`, `DocumentPartyRoles`, `NumberingSeries`);
  `ops.BackupSettingChanges` to niezmienna historia poza `audit`; `doc.VatRegisterImports`/
  `doc.FakturaXlFetches` to dane operacyjne w `doc`. Ustalić regułę przy kolejnych ADR.
- B8. `LegacyMigrations`/`LegacyCompanyMigrations` wyłączone z kompilacji (`.csproj:16–17`) — martwe pliki.
- B9. `FakturaXlClient` — słownik `SemaphoreSlim` per hash tokenu nigdy nie czyszczony;
  `JpkGatewayRejectedException` nie dziedziczy z `JpkGatewayException` (podwójne `catch`
  w `JpkSubmissionService.cs:200, 206`).

### 5.3 Wydajność

- C1. `Persistence/VatEntryTableQuery.cs:143–164, 192–196` — przy sortowaniu domyślnym/po Lp. `Order()`
  ładuje do pamięci wszystkie wiersze strony i okresu na każdą porcję 100; `Totals` wszystkie `Id`
  + markery FP. Dla 3 000 wierszy/miesiąc akceptowalne, rośnie liniowo z każdym przewinięciem. Docelowo
  Lp. w SQL (`ROW_NUMBER` po kluczu `VatJpkOrder`). Sortowanie po kwotach (`:111–112`) = dwie skorelowane
  `SUM` na wiersz.
- C2. `DocumentTableQuery.cs:36` — `CounterpartyName` to skalarna UDF `core.ContractorNameOn` na wiersz;
  `VatEntryService.Pending` (`:465–484`) używa tego samego `Rows` dla do 5 001 dokumentów → 5 001 wywołań
  UDF na każde otwarcie listy „Dokumenty do ujęcia”.
- C3. `ContractorTableQuery.cs:69–73` — wyszukiwanie po datach buduje tekst daty w SQL i porównuje
  `Contains` — skan kartoteki.
- **C4. `VatEntryService.cs:37–101, 125–135` — `Source`/`Stored`/`Context` to 10–14 zapytań na dokument,
  z pełnym ładowaniem słowników za każdym razem.** Wpis zbiorczy setek dokumentów (wymóg właściciela) daje
  tysiące zapytań; słowniki wczytać raz na operację. `BadDebtCandidates` (`:555`) — `List.Contains`
  w pętli → `HashSet`.
- C5. `CompanyDbContext.EnsureProfile` — dodatkowe zapytanie przy każdym `SaveChanges` (3 w transakcji
  zapisu ewidencji).
- C6. Porcje i autofiltr: OFFSET stabilny (`Id` na końcu), limit 201/offset ≤ 1 000 000, lista wartości
  `ValueListLimit + 2` — poprawne.

---

## 6. Serwer — API (`src/Server/Api`)

Przejrzano ~150 map w 37 plikach endpointów. Wszystkie zapisy wymagają CSRF; wszystkie endpointy firmowe
przechodzą przez `CompanyDatabaseResolver` lub `CompanyAccess`; PUT z `rowversion`; brak fizycznego
DELETE użytkowników i force-update; PESEL filtrowany; XML wyłącznie z `DtdProcessing.Prohibit` +
`XmlResolver = null`; API nie łączy się z NBP, KSeF, bramką JPK ani Latarnią; `RelatedPartyMarker`
wywoływany we wszystkich pięciu ścieżkach zapisu dokumentu (`DocumentEndpoints.Write`,
`KsefDocumentImporter:153`, `FakturaXlImporter:417`, `JpkFaImporter:717, 737`,
`VatRegisterImporter:1065–1067`); `IsPassive` zawiera tylko Latarnię — zgodnie z ADR-068.

### 6.1 Błędy i luki

**Istotne**

- A1. `Endpoints/AuthenticationEndpoints.cs` (Login): hasło weryfikowane `CheckPasswordSignInAsync
  (lockoutOnFailure: true)` przed sprawdzeniem `IsArchived`/`IsBlocked`. Zablokowany użytkownik z poprawnym
  hasłem zeruje `AccessFailedCount`, a koszt odpowiedzi różni się od ścieżki „nieznany login”.
  Poprawka: sprawdzić blokadę przed hasłem i wykonać weryfikację atrapy.
- A2. `Endpoints/VatEntryEndpoints.cs:104–112` (`Run`): każdy `DbUpdateException` z `SqlException` → 409
  `vat_entry_rejected`. Timeout, deadlock (1205), brak miejsca trafiają do klienta jako „konflikt”
  z sugestią odświeżenia. Poprawka: mapować tylko znane numery (547, 2601/2627, 51002), resztę jak
  `DocumentEndpoints.Database()` → 503.
- A3. `Endpoints/VatRegisterEndpoints.cs` (`Entries`): każdy `VatEntryException` → stały komunikat
  „Nie znaleziono dokumentu…” niezależnie od `Code`.
- A4. `Endpoints/VatRegisterImporter.cs:919`: klucz autora dokumentu zakupu bez rozpoznanego kontrahenta
  to stały napis `"none"` — dwa dokumenty zakupu od różnych nieznanych sprzedawców o tym samym numerze
  scalają się w jeden `PlannedDocument` (`:921–933`).
- A5. `FakturaXlImporter.cs:326` vs `KsefDocumentImporter.cs:17, 89–91`: dwie definicje „poprawiony
  ręcznie”. FakturaXL uznaje za ręczną każdą zmianę bez prefiksu `fakturaxl` (więc także import KSeF/JPK
  → dokument na stałe „Edited”), KSeF wyklucza wszystkie cztery prefiksy. **[H]** — może zamierzone
  (ADR-055: treść z KSeF ma pierwszeństwo), wtedy wymaga komentarza i wspólnej funkcji `IsImport`.
- A6. `FakturaXlImporter.cs:290, 349, 442–443` (akcja „Fill”): dokument bez pozycji opisany jako
  „uzupełnienie”, ale wykonanie to `DeleteChildren` + `AddChildren` — kasuje strony, stopkę i opisy
  (w tym TP) z poprzedniego importu. Dla dokumentu z wierszami ewidencji stopka może przestać odpowiadać
  wierszom; podgląd o tym nie informuje. To samo `KsefDocumentImporter` akcja „Replace” (`:168–181`).
- A7. Brak jawnych limitów rozmiaru żądań (`MaxRequestBodySize`/`RequestSizeLimit` — grep: 0 w źródłach)
  i `MaxCharactersInDocument` w `XmlReaderSettings` (jest tylko w `FakturaXl.cs`: 50 M). Importy przesyłają
  plik jako `ContentBase64` w JSON — obowiązuje domyślne 30 MB Kestrela, całość w pamięci.

**Drobne**

- A8. `KsefEndpoints.cs:~511`, `DocumentPdfEndpoints.cs:~408` — komunikat 422 zawiera pierwszą linię
  stderr `ksef-pdf.exe` (`KsefPdf.cs:95–100`, do 500 znaków) — może zawierać ścieżkę instalacji.
- A9. `CompanyEndpoints.cs` (`ValidateCompanySource`): filtr zakłada `companyId` jako zerowy argument
  handlera (`GetArgument<Guid>(0)`); nowy handler z inną kolejnością przejdzie bez kontroli albo da 500.
- A10. `TableViewEndpoints.cs` — dostęp sprawdzany złączeniem `CompanyAccess` bez resolvera (dane tylko
  systemowe — bez wycieku, ale odstępstwo od „jeden resolver”).
- A11. `DeclarationSubmissionEndpoints.cs` (`Options`): kwota przychodu widoczna także dla administratora
  instalacji; ADR-076 wymienia tylko `SubmitDeclarations`/`ManageCompanyTaxSettings`. **[H]** — do
  potwierdzenia właściciela lub dopisania w ADR.
- A12. Brak `CancellationToken`: `ContractorNameEndpoints.cs` (`SingleOrDefaultAsync()`,
  `BeginTransactionAsync()`, `CompanyWriteLock.Acquire`), `ContractorDetailEndpoints.cs`,
  `VerificationEndpoints.cs`, `AuthenticationEndpoints.cs` `/me` — zerwane połączenie nie przerywa
  zapytania trzymającego `sp_getapplock`.
- A13. `VatRegisterImporter.cs:1200` (`ContractorIndex.For`): `vat[2..]` rzuci dla `VatEuId` krótszego niż
  2 znaki. **[H]** co do źródła danych.
- A14. `Program.cs` — brak HSTS, `X-Content-Type-Options`, `Referrer-Policy` (klient Avalonia, skutek
  mały; HSTS warto dla trybu A ADR-047).

### 6.2 Niespójności i dług

- **B1. Logika biznesowa w endpointach (ADR-046):** `ContractorFinanceEndpoints.Save`,
  `ContractorDetailEndpoints.Write`, `ContractorEndpoints.Write`, `DocumentEndpoints.Write/Delete/
  NextInternalNumber`, `VerificationEndpoints.Verify`, `TableViewEndpoints.Write`, `DocumentFaSource`
  i cztery importery (`KsefDocumentImporter`, `FakturaXlImporter`, `JpkFaImporter`, `VatRegisterImporter`
  — razem 1253 linie) leżą w `Endpoints/` i zależą od `CompanyDbContext`. Dobre wzorce: `VatEntryEndpoints`
  → `VatEntryService`, `JpkVatEndpoints` → `JpkVatFileService`, `ContractorEndpoints.WriteField` →
  `ContractorFieldWriter`. Importery przenosić do `Core.Infrastructure/Imports` przy najbliższej zmianie.
- B2. Własne `ValidCsrf`/`Csrf()`/`Handle`/`Requester` w `ServerTlsEndpoints`, `CompanyBackupEndpoints`,
  `CurrencyEndpoints`, `CompanyOperationEndpoints`, `AuthenticationEndpoints`, `ContractorDictionaryEndpoints`,
  `ContractorDetailEndpoints`, `KsefEndpoints`; odczyt aktora powtórzony w ok. 15 plikach.
- **B3. Trzy style błędów:** `EndpointResults.Error(status, code, message)` (większość),
  `Results.Json(new { code, message })` (Ksef/FakturaXl/część Document), `Results.BadRequest(new { code })`
  bez message (`CurrencyEndpoints`), gołe `Results.BadRequest()` (`UserAdministrationEndpoints` GET).
  Kody `vat_entry_*`, `document_*`, `currency_stale` nieznane klientowi (patrz §2.1 A3).
- B4. Dwa mechanizmy blokad: `CompanyWriteLock.Acquire` (THROW 51002) oraz surowe `sp_getapplock`
  z THROW 51000 w `DataPortEndpoints`, `GusConfigurationEndpoints`, `RegistryConfigurationEndpoints`,
  `FakturaXlEndpoints` — różne numery = różne mapowania na 409/503.
- B5. Workery w procesie API (`FakturaXlFetchWorker`, `VatRegisterGusWorker`) z kolejkami w pamięci
  (utrata po restarcie — opisane w komentarzach), odmienne od wzorca Operations. Zgodne z ADR-051/053;
  warto spisać jako świadome.
- B6. `FakturaXlEndpoints.AddToCosts` — zapis do FakturaXL w ścieżce żądania bez kompensacji
  i idempotencji po stronie FakturaXL przy ponowieniu. **[H]** co do idempotencji FakturaXL.
- B7. Powtarzalny wzorzec w 8 endpointach: `try { version = Convert.FromBase64String(…) } catch
  (FormatException) { }` (`ContractorDetailEndpoints.cs:117`, `ContractorEndpoints.cs:186`,
  `ContractorFinanceEndpoints.cs:99`, `ContractorNameEndpoints.cs:104`, `DocumentDictionaryEndpoints.cs:170`,
  `DocumentEndpoints.cs:204, 428`, `RegistryConfigurationEndpoints.cs:45`) — helper w `EndpointResults`.
- B8. N+1: `DocumentFaSource` (relacje), `CreateContractors` (`SaveChanges` na każdą wersję nazwy),
  importery (`SaveChanges` na każdy adres). `/api/v1/auth/password` mapowane w `UserAdministrationEndpoints`;
  `KsefEndpoints.Ids()` limit 500 bez komunikatu.

---

## 7. Testy, konfiguracja, dokumentacja, higiena

### 7.1 Testy

- **726 metod testowych**, z czego w CI (`.github/workflows/ci.yml`: build Debug → `dotnet test --filter
  "FullyQualifiedName!~Personal"` → `dotnet format` → skan podatności) **wykonuje się ~519 (73 %)**;
  194 metody za bramkami środowiskowymi (`SqlServerFact` 106 — `VATOWIEC_DATABASE_PER_COMPANY_SQL`
  + `VATOWIEC_DEMO_RESET_AUTHORIZED`; `PreservedVatSqlFact` 52; `ProvisioningSqlFact` 17;
  `RealSecurityUiFact` 8; `KsefPdfExeFact` 2; inne) nigdy nie biegną w CI. Pełny przebieg SQL tylko
  lokalnie (`DatabaseTools test`); SPECYFIKACJA §13 podaje „141/141 SQL” z 2026-11-22 — od tego czasu
  doszło 11 migracji, aktualność nieznana. **[H]**
- **Testy przechodzące „na pusto”:** `JpkVatTests.cs:108–112` i `JpkFaTests.cs:133–136` to zwykłe `[Fact]`,
  które bez `VATOWIEC_JPK_SAMPLE`/`VATOWIEC_JPK_FA_SAMPLES` kończą się `return` bez asercji — w CI zielone,
  nic nie sprawdzają. **[zweryfikowano]** Analogicznie `VatRegisterImportSqlTests.cs:285–289`,
  `JpkFaImportSqlTests.cs:147–151` (za bramką SQL). Poprawka: `Skip` z komunikatem albo osobny atrybut.
- **Autentyczne dane podatników w testach:** NIP `5260250995` (Orange Polska S.A.) w `JpkV7Tests.cs:17, 259,
  283` i `DeclarationsDesktopTests.cs:236` **[zweryfikowano]**; `5261040828` (Ministerstwo Finansów)
  w `DataPortTests.cs:72`, `RegistryAdapterTests.cs:128–129`, `IdentifierRegistryIntegrationTests.cs:143`;
  `5260001246` (suma poprawna, przynależność niezweryfikowana **[H]**) w `FakturaXlTests.cs:12`,
  `JpkFaTests.cs:63`, `JpkFaImportSqlTests.cs:69`. Zastąpić syntetycznymi z poprawną sumą.
- Nazwy realnych podmiotów w śledzonych plikach: „Tenjin” jako przykład bazy w 5 plikach testów,
  w `src/Server/Api/appsettings.json:18` (`AllowedHosts: …;vatowiec.tenjin.eu` — wartość środowiskowa
  w pliku domyślnym) **[zweryfikowano]** i `docs/server-certificate.md:109`; „APO”, „ORANGE”, „DSS Polska”
  w `AGENTS.md` (ADR-067), `docs/adr/ADR-058…md:45`, `ADR-062…md:96`, `docs/ui-poprawki-2026-12.md:71`,
  `ADR-050…md:156` (`Vatowiec_DSS_Serwis`) — nazwy klientów biura i wzmianka o pomyłkowej zmianie NIP
  kontrahenta są w publicznej dokumentacji.
- `MfSamples/JpkGateway/*.xml` — oficjalny przykład MF (NIP 1111111111); `materiały/` w `.gitignore:19`,
  bez śledzonych plików. `Thread.Sleep`: 0; `await Task.Delay(n)`: 109, wszystkie w testach natywnego UI
  poza CI; `ColumnLayoutUiTests.cs:129–136` steruje prawdziwą myszą (`SetCursorPos`, `mouse_event`).
- **Obszary bez testów:** `DeclarationSubmissionEndpoints.cs` (ADR-076, 5 tras: `submission-options`,
  `submissions`, `init-upload|signed|cancel`) — 0 odwołań w testach; jedyny test ścieżki wysyłki to
  `JpkSubmissionSqlTests` (1 `ProvisioningSqlFact`, usługa Operations z atrapą) i test VM. Najświeższy
  i najbardziej ryzykowny kod (wysyłka do MF) nie ma testu HTTP. Także `AboutEndpoints`,
  `ExchangeRateAdministrationService`, `FakturaXlFetchWorker`, `FakturaXlTokenProtector`,
  `PersistentGusKeyProtector`/`PersistentDataPortKeyProtector`, `InstallationAdministratorHandler`,
  `OperationsWorker` — brak wzmianki po nazwie (część może być pokryta pośrednio).

### 7.2 Konfiguracja i budowanie

- `Directory.Build.props`: `0.1.3` (`VatowiecSchema=3`, podniesione 2026-12-11 przy ADR-069). Po tym
  dodano **5 migracji** (`DeclarationsAdr072`, `FileStoreInitialAdr073` — nowy, trzeci kontekst,
  `FileStoreOperationsAdr073`, `DeclarationGatewayAdr074`, `DeclarationEntriesAdr075`, `SubmissionsAdr076`)
  bez podniesienia. **[zweryfikowano]** Reguła ADR-056 mówi „przy wydaniu” — zgodne, jeśli wydania nie
  było **[H]**; nic jednak nie wiąże numeru z migracjami. Razem: System 29, Company 26, Files 1.
- `Directory.Packages.props`: 16 pakietów, bez duplikatów; EF 10.0.16 = `dotnet-ef` 10.0.16; `global.json`
  10.0.402 `latestPatch`; `System.Security.Cryptography.Pkcs` przypięte z komentarzem GHSA; CI skanuje
  podatności.
- **`licenses/THIRD-PARTY-NOTICES.md` ma sekcje tylko dla IbanNet, libphonenumber-csharp, ksef-pdf.exe
  i znaków towarowych** — brak Avalonia, MicroCom, Tmds.DBus, SkiaSharp/HarfBuzzSharp i pakietów Microsoft
  (grep `avalonia|microsoft`: 0) **[zweryfikowano]**, choć `Directory.Build.targets` kopiuje ich pliki
  licencji.
- `appsettings*.json`: bez sekretów; `TrustServerCertificate=True` tylko w Development i tylko przez
  `DatabaseConnectionPolicy.cs:65–77` (localhost\SQLEXPRESS, Integrated Security, allowlista baz) —
  dobrze. `Operations/appsettings.json` ustawia `KsefLighthouse`/`JpkGateway` `Environment: Production`
  jako domyślne w pliku bazowym — zgodne z ADR-074, lecz domyślna produkcja warta świadomej decyzji.
- Katalog główny: `serwer.cmd`, `debug.log`, `TestResults/`, `obj/`, `materiały/`, `artifacts/`,
  `bin/Release` — wszystkie nieśledzone (ignorowane). `.vscode/` śledzony, bez ścieżek i sekretów.

### 7.3 Dokumentacja vs kod

- Polecenia CLI z README/CONTRIBUTING/docs/AGENTS istnieją w kodzie (`DatabaseTools`: 15 komend;
  Operations `tls status|reset-mode-b|windows`).
- Zerwane linki: `docs/adr/ADR-049-tabela-dokumentow.md` i `ADR-049-raport-analizy.md` →
  `../Vatowiec_ADR-049_tabele.xlsx` — **plik nie jest śledzony i nie istnieje**, a AGENTS.md nazywa go
  źródłem projektu tabel.
- ADR: 69 plików; ADR-001–004 i 006–012 bez plików (tylko wiersze tabeli „kwestie otwarte”
  w `SPECYFIKACJA.md:1219–1260`; ADR-002 „MIT” cytowany w AGENTS bez pliku). Bez linii „Status”: ADR-041,
  042, 043, `ADR-069-raport-analizy-uzupelnienie-1.md`. **Statusy nieaktualne:** ADR-052 „PROPOZYCJA —
  do oceny właściciela” **[zweryfikowano]**, a `JpkFaImporter`/`JpkFa` są wdrożone; ADR-051 „wdrażany
  etapami” (AGENTS: wdrożone); ADR-055 „PRZYJĘTY” bez „wdrożony” mimo `KsefDocumentImporter`. **[H]**
  `docs/adr/ADR-049-diagram.html` — plik nie-ADR w katalogu ADR.
- `docs/CODEX_PROGRESS.md` „Bieżący stan (2026-11-22)” — nieaktualny o trzy tygodnie (ADR-049…076).
- CONTRIBUTING.md wymienia 7 zmiennych `VATOWIEC_*`; testy używają 12 — nieudokumentowane:
  `VATOWIEC_KSEF_PDF`, `VATOWIEC_JPK_SAMPLE`, `VATOWIEC_JPK_FA_SAMPLES`, `VATOWIEC_POLICY_TRACE`,
  `VATOWIEC_REAL_POLICY_API`.
- README eksponuje wydania `0.1.0-preview`/Personal `0.1.1-preview` (Personal wstrzymane) — historyczne.

### 7.4 Higiena kodu (src + tools, bez obj/bin)

- `TODO|FIXME|HACK`: 0; `#pragma warning disable` poza migracjami: 0; `TreatWarningsAsErrors=true`.
- `Console.Write*` w serwerze: 12, wszystkie w CLI `ServerTlsCommand.cs` — uzasadnione.
- `DateTime.Now/Today`: 11 (10 w Desktop — okresy domyślne; 1 wspólny: `SharedContracts/
  ContractorDetailContracts.cs:88` — walidacja daty urodzenia czasem lokalnym serwera); `UtcNow` 182.
- `double/float` dla kwot: 0 (39 wystąpień dotyczy szerokości kolumn UI).
- Blokujące `.Result/.Wait()`: 1 — `Desktop/Services/PersonalBackend.cs:147` (Personal).
- `catch` z typem, ale pusty: 60 (Desktop 36, Api 11, Core 7, Operations 1, SharedContracts 2, tools 3);
  gołego `catch {}` brak. `catch (Exception)`: 96 (serwer 55).
- `GC.Collect`, `Task.Run` w serwerze, `new Random`, SHA1: 0. MD5 tylko dla `Content-MD5` bramki MF —
  wymóg kontraktu. `ServerCertificateCustomValidationCallback`: 1, kotwica ADR-047.
  `DangerousAcceptAnyServerCertificateValidator`: 0.
- Angielskie teksty dla użytkownika: brak (angielskie są tylko `AutomationId` i 2 szablony logów
  w `FakturaXlFetchWorker.cs:45, 122`); 3 komunikaty `Skip` testów po angielsku.
- Identyfikatory: 1143 typy, 0 z polskimi znakami; polskie rdzenie tylko jako terminy MF (`P_6A`, `K_10`,
  `Podmiot1`) i nazwa produktu `FakturaXl*`. Komentarze: ~86 z 2321 linii po angielsku (głównie kod
  Personal/ADR-032–039).

---

## 8. Ergonomia interfejsu — propozycje

Zebrane z obu przeglądów klienta, uporządkowane według korzyści dla codziennej pracy księgowej.

### 8.1 Wspólny szablon ekranu (największa korzyść)

Każdy ekran (dokumenty, ewidencja, deklaracje, importy, KSeF, FakturaXL, słowniki, kursy, certyfikat)
układa dziś przyciski inaczej (§2.2 B2). Propozycja: jeden szablon „nagłówek + treść + kolumna operacji
170–180 px po prawej (`Classes="operation"` jak w `JpkVatFileView`)”, wdrażany ekran po ekranie przy
najbliższej zmianie obszaru. W kolumnie operacji: akcje główne na górze, „Zamknij” na dole, czynności
nieodwracalne („Usuń dokument”) oddzielone wizualnie od rutynowych („Zapisz”) — dziś w edytorze dokumentu
stoją obok siebie w jednym pasku.

### 8.2 Klawiatura

- Enter w polu „Login” → fokus na hasło (dziś nic; `MainWindow.axaml:77–81`); Enter na liście firm →
  „Otwórz firmę” (dziś tylko dwuklik; `:116`) — pierwszy ekran po logowaniu bez obsługi klawiatury.
- Edytor dokumentu bez Esc i Ctrl+S (karta kontrahenta ma oba; grep `IsDocumentArea`
  w `MainWindow.axaml.cs`: 0).
- Enter na wierszu tabeli brak w VatRegisters, KSeF, Declarations, Users (ADR-061) — jedno zdarzenie
  `RowActivated` w `ConfigurableTable` zamiast obsługi per ekran.
- Okno kolumn: `IsDefault` na „Zapisz mój widok”; Esc działa, Enter nie.
- Suwak powiększenia: Ctrl+kółko i Ctrl+0 (reset) — drobne.

### 8.3 Komunikaty i stan

- Jeden pasek stanu okna z rozróżnieniem błąd/informacja (ikona lub kolor); dziś komunikaty stanu są
  w 4 różnych miejscach zależnie od ekranu (§2.2 B13), a globalny `Message` jest zawsze czerwony.
- Po naprawie `Report` (§3.1 A1): `Run` ustawia tekst „Trwa…” dla operacji dłuższych niż 1 s
  (`BusyText`), kursor oczekiwania; wskaźnik dziś to 4-pikselowy `ProgressBar` bez tekstu
  (`MainWindow.axaml:962`).
- Wpis zbiorczy do ewidencji: licznik „N z M” widoczny w trakcie, przycisk „Przerwij”, na końcu stały
  wynik: wpisano / pominięto z powodami pogrupowanymi / nieudane z „Ponów nieudane”.
- Komunikaty błędów bez nazwy typu wyjątku (`ReportUnexpectedError` pokazuje „(InvalidOperationException)”);
  400 i 409 preferują `error.Message` z serwera (serwer ma już dobre polskie teksty, klient je odrzuca).
- Brak przeglądarki PDF, plik za duży — zwykły komunikat w pasku stanu, nie „nieoczekiwany błąd programu”.
- Brak potwierdzenia „Zapisano” po edycji komórki deklaracji (ewidencja i kontrahenci je mają).
- 403 w parametrach podatkowych → „Brak prawa Parametry podatkowe firmy” zamiast „Parametrów nie pobrano”.

### 8.4 Zapamiętywanie i zaznaczenie

- Miesiąc w `TablePeriodState` i `VatRegistersViewModel.Period` resetuje się przy każdym otwarciu ekranu;
  księgowa pracująca nad październikiem ustawia go co otwarcie. Zapamiętać ostatni okres per API/login/firma
  (jak `VatRegisterPreference`).
- Zaznaczony wiersz po zapisie/odświeżeniu: `DocumentsViewModel.ReadRows(0)` gubi zaznaczenie;
  `DeclarationsViewModel.Accept` zachowuje po Id — wzór do zastosowania wszędzie.
- Fokus po „Nowy wpis” w słownikach i po „Nowy dokument” na pierwsze pole formularza (dziś brak).

### 8.5 Spójność kontrolek i nazw

- Jedna nakładka potwierdzeń (jak `DiscardPrompt`, Esc = anuluj, Enter = akcja bezpieczna) zamiast
  czterech mechanizmów; etykiety w schemacie „Anuluj” / „<czasownik + dopełnienie>”.
- Tekst nakładki porzucenia parametryzowany według źródła zmian — dziś dla dokumentu/JPK/certyfikatu
  pokazuje tekst z karty kontrahenta („Zapisane wcześniej pozycje pozostaną w bazie”, `MainWindow.axaml:1003`).
- „Zamknij” (Esc) dla wszystkich ekranów; „Wróć do …” tylko tam, gdzie wraca się do ekranu nadrzędnego
  innego niż pulpit; poprawić „Wróć do kontrahentów” (waluty) i „Wróć do kartoteki” (ustawienia firmy).
- „Odśwież” bez dopisków (dymek, gdy zakres nieoczywisty); „Zaznacz wszystko” bez nawiasów.
- Jeden sposób wprowadzania miesiąca (`TablePeriodBar` także w FakturaXL i „Plik JPK_VAT”) i jedna
  kontrolka daty (`CalendarDatePicker`; data nadania numeru KSeF nie jako wolny tekst).
- Edycja kwoty w komórce startuje od `1234.56` z kropką, a komórka pokazuje `1 234,56` — startować od
  zapisu polskiego i porównywać wartości (łączy się z §3.1 A4).
- Odmiana liczebników („Pozycji: 1”, „Wpisy: 1”, „5 poz.”) — jedna funkcja `Count(n, …)`.
- Pisownia „VATowiec” w 15 tekstach UI (§2.2 B7).

### 8.6 Układ i skalowanie

- Ustawienia firmy (`MainWindow.axaml:~500–620`): jeden długi `ScrollViewer` z podatkami,
  współczynnikami, DataPort, FakturaXL, KSeF i tokenami + jeden przycisk powrotu na samym dole. Zakładki
  (Podatki / Integracje / Waluty) jak w karcie kontrahenta, przyciski w kolumnie operacji.
- `MainWindow.axaml` (1005 linii) — wydzielić ekrany walut, ustawień instalacji, firm, polityki haseł
  i ustawień firmy do osobnych `UserControl` (jak już zrobiono dla dokumentów, KSeF, deklaracji).
- Dialogi `AdministrationDialogs` mają stałe `Width 520`, `CanResize=false` — przy powiększeniu
  systemowym 150 % treść może się nie zmieścić; `SizeToContent="Height"` i `MinWidth`.
- Pasek sesji (`MainWindow.axaml:966–981`): separator „ | ” renderuje się także, gdy „Firma” ukryta →
  „Użytkownik: x |  | Sesja…” poza firmą.
- Lejek aktywnego filtru (`TableCells.cs:149–169`) bez dymka — użytkownik nie wie, co oznacza ikonka.
- Autofiltr: po wyszukaniu brak informacji „pokazano 100 z 2 300”.
- `SearchText` kartoteki wysyła zapytanie przy każdym znaku bez opóźnienia — 150–300 ms debounce.
- Dwa identyczne bloki przypomnienia o kopii na pulpicie i w kartotece — jeden element nad obszarem roboczym.

---

## 9. Proponowana kolejność prac

**Krok 1 — małe, bezpieczne poprawki o dużym skutku (jedno popołudnie):**
Operations catch-all + `finally` dla KSeF + rozróżnienie 4xx/5xx bramki (§5.1 A1–A3); `Report`
z powiadomieniem (§3.1 A1); `WireTable(BadDebtTable)` (§2.1 A1); domyślne gałęzie 409/403 z `error.Message`
(§2.1 A3–A4); porównanie wartości zamiast tekstu w `WriteCell` (§3.1 A4); `IncludeOutside: true` w liście
strony dokumentu (§3.1 A15); komunikat przy odmowie zamknięcia okna (§2.1 A2); `IsSet` bez wrażliwości
na wielkość liter (§4.1 A9).

**Krok 2 — poprawność podatkowa (wymaga decyzji właściciela):**
stawka nabywcy bez domyślnego 23 % (§4.1 A1); `Check` dla `KorektaPodstawyOpodt` bez daty, ucinania
tekstów i `BRAK` w numerze dowodu (§4.1 A3–A5); rozliczenie groszy przy częściowym ujęciu (§4.1 A2);
`CloseDocumentArea` — pulpit czy kartoteka (§3.2 B4); zmiana przelewu na gotówkę a rachunek automatyczny
(§3.1 A13); kwota przychodu dla administratora (§6.1 A11).

**Krok 3 — dane w repozytorium i dokumentacja:**
syntetyczne NIP-y w testach, host właściciela poza `appsettings.json`, nazwy klientów poza AGENTS/ADR
(§7.1); testy „na pusto” jako `Skip` (§7.1); statusy ADR-051/052/055, brakujący `xlsx` ADR-049,
THIRD-PARTY-NOTICES dla Avalonia i Microsoft, zmienne `VATOWIEC_*` w CONTRIBUTING (§7.2–7.3);
test HTTP dla `DeclarationSubmissionEndpoints`.

**Krok 4 — ergonomia (ekran po ekranie, przy najbliższej zmianie obszaru):**
wspólny szablon ekranu z kolumną operacji (§8.1), klawiatura (§8.2), jeden pasek stanu i `BusyText`
(§8.3), zapamiętanie miesiąca (§8.4), jedna nakładka potwierdzeń (§8.5), zakładki w ustawieniach firmy
i wydzielenie ekranów z `MainWindow.axaml` (§8.6).

**Krok 5 — dług techniczny (tani refaktor, duża redukcja ryzyka rozjazdu):**
`JpkV7Fields` jako jedyne miejsce kodów pól (§4.2 B1), jedna klasa strefy Warszawy (§4.2 B4),
`EuPrefixes` i pomocniki XML w jednym miejscu (§4.2 B3, B5), `IsExpected(Exception)` i jeden wzorzec
blokad (§5.2 B2, B6), helper rowversion i wspólne CSRF/aktor w `EndpointResults` (§6.2 B2, B7),
wydzielenie Users/PasswordPolicy, CompanyOperations/Backups, Currencies, TaxSettings z `MainViewModel`
(§3.2 B1), importery do warstwy aplikacyjnej (§6.2 B1).

**Krok 6 — wydajność ewidencji przed wzrostem danych:**
słowniki ładowane raz na operację we wpisie zbiorczym (§5.3 C4); Lp. ewidencji w SQL (§5.3 C1);
ograniczenie UDF `ContractorNameOn` na liście „Dokumenty do ujęcia” (§5.3 C2).

---

## 10. Co sprawdzono i uznano za poprawne

Dla uniknięcia powtórnych przeglądów: autoryzacja i CSRF na wszystkich ~150 trasach; resolver firmy
i rola administratora sprawdzane świeżo; PESEL filtrowany; XML bez DTD/resolvera; API nie łączy się
z MF/NBP/KSeF/Latarnią; `RelatedPartyMarker` we wszystkich ścieżkach zapisu dokumentu; `IsPassive` tylko
Latarnia; 409 `document_in_vat_register` po stronie serwera; algorytmy bramki MF, XAdES, KOD I, sumy
kontrolne, zaokrąglenia deklaracji i formuły P_38/48/51/53; `DeductionWindow`, `NbpDates`, limity ulgi na
złe długi; brak doboru kursu dla faktury; Domain bez zależności infrastrukturalnych; ścieżki kopii bez
traversal, identyfikatory SQL sprawdzane, markery parametryzowane, `RESTORE` bez `REPLACE`, usuwanie baz
tylko ze znacznikiem, 10-minutowe opóźnienie zachowane; KSeF token RSA-3072 OAEP; numer sesji przed
`Put Blob`; `TableFiltering`/`TableSorting` bezpieczne i stabilne; `decimal` dla wszystkich kwot;
`IsRowVersion()` na tabelach edytowalnych; hasło tylko w Credential Manager; TLS bez pominięcia
walidacji; bindingi AXAML bez nieznanych ścieżek; zero TODO/pragma; zero `double` dla kwot; sekrety poza
repozytorium; typografia („—”, „”) konsekwentna poza pisownią nazwy programu.
