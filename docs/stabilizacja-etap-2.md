# VATowiec Network — stabilizacja, etap 2: odporność na awarie

## Zakres i punkt odniesienia

Etap 2 dotyczy odporności na awarie usług zewnętrznych, błędne dane, przerwane operacje, restart procesów
i prawdziwej informacji dla operatora. Punktem odniesienia jest [przegląd kodu z 12 grudnia](przeglad-kodu-2026-12-12.md)
(dla `81ef95a`) i [raport etapu 1](stabilizacja-etap-1.md). Przed zmianami `HEAD = 5c72db2`
(„Stabilizacja 1: zasady integralności i raport weryfikacji”); zmiany etapu 2 nie są zatwierdzone (bez commita
i bez `git push`) — przegląd i commit należą do właściciela.

Bez migracji baz, bez zmian w bazach produkcyjnych (nie istnieją), bez wysyłek do bramki MF i bez zapytań do
KSeF, NBP, Latarni, GUS ani DataPort — wszystkie testy działają na atrapach. Nie usuwano rekordów operacyjnych.
Nie zmieniano wyglądu ekranów: zmiany w kliencie dotyczą wyłącznie komunikatów, dostępności i odświeżania.

Statusy: **NAPRAWIONY**, **JUŻ NAPRAWIONY** (w etapie 1, potwierdzone w obecnym kodzie), **NIE POTWIERDZONO**,
**WYMAGA DECYZJI**, **ZABLOKOWANY**. Status dotyczy mechanizmu; nie oznacza, że szkoda wystąpiła w danych.

## Stan bazowy (przed zmianami)

- Build Debug: 0 ostrzeżeń, 0 błędów.
- Testy bez SQL (`FullyQualifiedName!~Personal`): 904 zaliczone, 0 niezaliczonych, 186 pominiętych
  (testy SQL bez zmiennych runnera i Personal), łącznie 1090.
- Runner SQL (`DatabaseTools test`): 179/179 zaliczonych, 0 pominiętych; bazy testowe usunięte.

## Wynik niezależnej weryfikacji i poprawki

### Usługa Operations — izolacja awarii (P0 §3.1 zadania, przegląd §5.1 A1)

| Ustalenie | Status | Weryfikacja, przyczyna i poprawka |
|---|---|---|
| §5.1 A1 — wąskie `catch` w pętli usługi | NAPRAWIONY | Potwierdzone: pętla łapała tylko wybrane typy; `InvalidDataException`, `CryptographicException`, `JsonException` z KSeF, manifestu kopii albo Latarni kończył `ExecuteAsync`, a domyślne zachowanie hosta zatrzymywało całą usługę (wszystkie integracje i kolejkę firm). Teraz pięć niezależnych pętli (operacje firm z harmonogramem kopii i certyfikatem, NBP, KSeF, Latarnia, bramka JPK), każdy krok za własną granicą `WorkerGuard`: dowolny wyjątek → wpis w logu (typ i miejsce w kodzie VATowca, bez treści), przerwa 30 s, 60 s, … do 15 min (kolejka operacji firm najwyżej 1 min — API czeka na bazę plików roku), po sukcesie powrót do normalnego rytmu z wpisem „recovered”. Zatrzymanie usługi nie jest błędem i nie jest ponawiane. Gdyby pętla skończyła się mimo to, usługa kończy działanie z kodem błędu (`StopHost`), zamiast udawać pracę — nie `Ignore`. |
| §5.1 A1 — wykonanie operacji firmy | NAPRAWIONY | `CompanyOperationExecutor.Execute` łapał tylko znane wyjątki; inne opuszczały operację w stanie `Running` do wygaśnięcia dzierżawy i ponawiały ją bez końca. Teraz: anulowanie przy zatrzymaniu usługi przechodzi dalej (dzierżawa wygaśnie, wznowienie od punktu kontrolnego), przekroczony czas → `operation_timeout` z ponowieniem, błąd danych (`JsonException`, `InvalidDataException`, `FormatException`) → `operation_data_invalid`, kryptografia → `operation_crypto_failed`, pozostałe → `operation_unexpected_error`; trzy ostatnie — „wymaga wyjaśnienia” (skutki mogły już nastąpić, bez automatycznego ponowienia). |
| Uszkodzony manifest kopii (scenariusz 6) | NAPRAWIONY | `FileStoresFromManifest` i `RestoreFileStores` deserializowały manifest bez obsługi błędu. Wspólne `ReadManifest`: `backup_manifest_invalid`, „wymaga wyjaśnienia”. Odtwarzanie (`VerifyRestoreSource`) i rotacja obsługiwały to już wcześniej. |
| Operacja wielokrotnie przerwana (scenariusze 9–10) | NAPRAWIONY | Operacja, której proces ginął w trakcie (dzierżawa wygasała bez wyniku), była przejmowana bez limitu. Teraz przejęcie po przerwie liczy się do `MaxAutomaticAttempts` (5); szóste przerwanie → `NeedsReconciliation` z kodem `operation_interrupted` i zdarzeniem w historii — administrator decyduje (ponów/anuluj). Bez nowych tabel. |
| Stan statyczny w usługach bramki JPK | NAPRAWIONY | Stan statyczny `nextRun` w usługach bramki JPK (zakres żądania) przeniesiono do pętli usługi; usługi nie trzymają już stanu między obiegami. |

### KSeF — pobrania „zombie” (P0 §3.2, przegląd §5.1 A2)

| Ustalenie | Status | Weryfikacja, przyczyna i poprawka |
|---|---|---|
| §5.1 A2 — `ksef.Downloads` w stanie `Running` | NAPRAWIONY | Potwierdzone, z dodatkowym skutkiem: API „Pobierz teraz” zwraca istniejące pobranie `Requested`/`Running`, więc pobranie zawieszone po awarii blokowało ręczne pobieranie na zawsze. Teraz każde pobranie kończy się `Done` albo `Failed` z kodem i opisem (sieć, czas, uszkodzona paczka, deszyfrowanie, nieczytelna odpowiedź, token, baza, błąd programu); zatrzymanie usługi zapisuje `ksef_interrupted` (próba 5 s), a pobranie bez wyniku starsze niż 30 min zamyka następny obieg tej firmy. Faktury i punkt kontrolny każdego okna zapisują się razem, więc przerwane pobranie jest „częściowe”: liczniki pokazują zapisane faktury, następne zaczyna od ostatniego punktu kontrolnego — bez dziur i duplikatów. Błąd jednej firmy nie przerywa obiegu pozostałych (kolejna próba tej firmy za 15 min). |
| Uszkodzone odpowiedzi KSeF (scenariusze 1–2) | NAPRAWIONY | `KsefClient`: brak wymaganych pól odpowiedzi, odpowiedź nie-JSON, uszkodzone archiwum ZIP i błąd deszyfrowania → `KsefException` z kodem (`ksef_response`, `ksef_package_invalid`, `ksef_package_decrypt`), zamiast `NullReferenceException`/`InvalidDataException`/`CryptographicException` poza obsługą. Adres części paczki sprawdzany (tylko HTTPS). |
| Nieczytelny token KSeF | NAPRAWIONY | Uszkodzony szyfrogram albo zmieniony klucz usługi → `ksef_token_unreadable` z prośbą o ponowne wpisanie tokenu (wcześniej wyjątek kryptograficzny). |

### Bramka MF — status, UPO i wysyłka (P0 §3.3–§3.4, przegląd §5.1 A3)

| Ustalenie | Status | Weryfikacja, przyczyna i poprawka |
|---|---|---|
| §5.1 A3 — jedna zła deklaracja blokuje firmę | NAPRAWIONY | Potwierdzone: każda odpowiedź inna niż 2xx kończyła obieg firmy, a kolejność była nieokreślona — trwale błędny numer mógł głodzić pozostałe. Specyfikacja MF 5.8.0 §2.2.4: metoda Status zwraca 200 (także kod 300 „nieznany numer”), 400 — nieprawidłowe zapytanie, 500 — błąd przetwarzania. Teraz 400 dotyczy tego numeru: opis i czas próby zapisują się przy deklaracji (`GatewayStatusText`, `GatewayCheckedAtUtc`, z audytem, bez zmiany statusu i kodu MF), kolejne deklaracje są sprawdzane dalej; ponowne sprawdzenie według zwykłego odstępu. 500, inne kody, sieć i przekroczony czas — bramka niedostępna: koniec obiegu tego środowiska (TEST i PRODUKCJA osobno) bez zapisu. Kolejność: najdawniej sprawdzane najpierw (`GatewayCheckedAtUtc`, potem `Id`) — bez głodzenia. Błąd zapisu odpowiedzi (np. nieczytelne UPO) zapisuje się przy tej deklaracji. |
| Wysyłka — awaria TEST blokowała PRODUKCJĘ | NAPRAWIONY | Odrzucenie zapytania o status wysyłki testowej (`Sent`, TEST) przerywało obieg całej firmy, także gotowe wysyłki produkcyjne. Teraz zapis przy tej wysyłce; niedostępność środowiska pomija tylko to środowisko. |
| §3.4 — pewność wyniku wysyłki | NAPRAWIONY (uzupełnienie ADR-076) | Sprawdzone ścieżki: utracona odpowiedź `InitUploadSigned` (bez numeru — bezpieczne ponowienie, nic nie wysłano), awaria po zapisie numeru sesji (zawsze najpierw Status), przerwane `Put Blob` (Status, potem dokończenie albo nowa sesja dopiero po wygaśnięciu niezamkniętej), niepotwierdzone `FinishUpload` (Status rozstrzyga). Nowe: gdy bramka odrzuca pytanie o numer sesji (400), wynik jest **nieustalony** — wysyłka zostaje „w toku” z opisem „nie wysyłaj tej deklaracji inną drogą przed wyjaśnieniem” i ponownym sprawdzeniem za godzinę; nigdy nowa sesja (ryzyko podwójnej wysyłki). Niedostępność bramki — odroczenie co najmniej 2 min, błąd programu — 15 min, oba z opisem w wysyłce, bez zmiany stanu. |

### Klient — postęp, zajętość, odpytywanie (P1 §4.1–§4.4)

| Ustalenie | Status | Weryfikacja, przyczyna i poprawka |
|---|---|---|
| §3.1 A1 — `Report` poza `run` | JUŻ NAPRAWIONY | `MainViewModel.Report` powiadamia od razu pasek stanu (etap 1). |
| §3.1 A2–A3 — odrzucenie przy `busy` | JUŻ NAPRAWIONY | Etap 1: przywrócenie wartości kontrolki i stany komórek Saving/Error; sprawdzone w kodzie. |
| §2.1 A2 — zamknięcie okna przy `IsBusy` | NAPRAWIONY | Potwierdzone: odmowa bez śladu. Teraz komunikat „Trwa operacja — programu nie zamknięto…” (bez automatycznego zamknięcia po operacji — nie kolejkujemy działań). |
| §3.1 A6 / pkt 4.3 — odpytywanie KSeF, FakturaXL, GUS | NAPRAWIONY | Potwierdzone: `TaskCanceledException` (limit 20 s), `JsonException`, `ObjectDisposedException` uciekały z `_ = Poll()` — ekran zostawał w stanie „trwa pobieranie”; 401 było połykane. Wspólne `BackgroundPolling`: błąd przejściowy → opis i ponowienie z rosnącą przerwą (do 60 s), po 5 próbach koniec z komunikatem „operacja na serwerze może trwać dalej; odśwież widok”; 401 → komunikat i koniec sesji jak w `Run` (bez automatycznego logowania); 403 i inne → koniec z opisem; zamknięcie ekranu → koniec bez komunikatu. Jedno odpytywanie na ekran (flaga `polling`), „Odśwież” je wznawia (dopisane dla FakturaXL). |
| §3.1 A7 / pkt 4.4 — operacje zbiorcze | JUŻ NAPRAWIONY | Etap 1: podsumowanie potwierdzonych, pominiętych, błędnych, nieustalonych i niewykonanych; zerwanie przerywa serię i wymaga sprawdzenia. Bez automatycznego wycofywania zapisanych dokumentów. |
| §3.1 A9 — `CheckPdf` | NAPRAWIONY | Przekroczony czas (`TaskCanceledException` bez anulowania tokenu) był traktowany jak anulowanie — „sprawdzanie…” na stałe. Teraz anulowanie tylko przy zmianie dokumentu; przekroczony czas i nieczytelna odpowiedź dają opis w dymku. |
| §3.1 A18 — otwarcie dokumentu z ewidencji | NAPRAWIONY | Przy zajętości komunikat, przy niezapisanych zmianach pytanie o porzucenie i otwarcie po nim, bez prawa — komunikat. |

### Komunikaty błędów (P1 §5.1–§5.3)

| Ustalenie | Status | Weryfikacja, przyczyna i poprawka |
|---|---|---|
| §2.1 A3–A4 — fałszywe 409/403 | NAPRAWIONY (częściowo już w etapie 1) | Kody `document_*`, `declaration*`, `ksef_*` miały już opis serwera; `vat_entry_*`, `vat_register_*` i inne dostawały „Pozycja już istnieje” / „kartoteka kontrahentów”. Teraz: kod bez własnego tekstu w kliencie → opis z serwera (API przekazuje tylko opisy błędów biznesowych); brak opisu → neutralne „Brak uprawnień do tej operacji w wybranej firmie” i „Dane zmieniły się albo operacja koliduje z innym zapisem…” (stare teksty zostają dla kartoteki kontrahentów). 401 i 500 — nigdy treść serwera. Zgodność wsteczna: znane kody i ich teksty bez zmian. |
| §6.1 A2 — wyjątki bazy w ewidencji VAT | NAPRAWIONY | Potwierdzone: każdy błąd SQL zapisu → 409 „odśwież i ponów”. Teraz 409 tylko dla klucza obcego/unikalności (547, 2601, 2627) i blokady 51002. Globalnie (`ApiPipeline`): blokada `sp_getapplock` (51000/51002) → 409 `operation_busy` „nic nie zapisano”; zakleszczenie 1205, przekroczony czas −2 i inne błędy bazy firmy → 503 z „sprawdź stan przed ponowieniem” (nie sugerujemy, że zapis na pewno się nie udał); `DbUpdateException` z SQL i nieobsłużony `DbUpdateConcurrencyException` (409) — zamiast błędu 500. Bez treści SQL. |
| §6.1 A3 — stały komunikat ewidencji dokumentu | NAPRAWIONY | `VatRegisterEndpoints.Entries` zwraca opis zgodny z kodem. |
| §3.1 A17 — ciche `catch (ApiException) {}` | NAPRAWIONY | Zakładka „Rejestr VAT”, słowniki rejestrów i stawek, adres w podglądzie karty — odmowa i awaria mają komunikat zamiast pustej listy. |
| §2.1 A5 — schowek | NIE POTWIERDZONO | Obsługa ma `try/catch` dla wszystkich wyjątków; dodano tylko komunikat, gdy schowek jest niedostępny. |
| §2.1 A7 — brak programu do PDF | NAPRAWIONY | Zwykła informacja ze ścieżką zapisanego pliku zamiast „nieoczekiwanego błędu programu”. |
| §2.1 A8 — plik deklaracji > 20 MB | NAPRAWIONY | Komunikat zamiast „nieoczekiwanego błędu”; sprawdzane także po odczycie strumienia bez długości. |
| §2.1 A9 — surowy `ex.Message` w filtrze | NAPRAWIONY | Opis po polsku według rodzaju błędu. |

### Pozostałe (P1 §6.1–§6.4)

| Ustalenie | Status | Weryfikacja, przyczyna i poprawka |
|---|---|---|
| §5.1 A12 — Latarnia KSeF | NAPRAWIONY | Potwierdzone: usunięcie i zapis kopii bez wspólnej transakcji; ponadto korzeń odpowiedzi inny niż obiekt JSON rzucał wyjątek przed zapisem terminu próby (ponowienia co 5 s). Teraz termin próby zapisany przed pobraniem, sprawdzenie korzenia, zastąpienie kopii w jednej transakcji (w transakcji zewnętrznej — punkt zapisu). |
| §5.1 A7 — ostatnia udana kopia | NAPRAWIONY | `LastSuccess` liczy tylko zwykłe kopie, które nie zostały usunięte rotacją ani uznane za brakujące; kopia sprzed odtworzenia (`PreRestore`) nie przesuwa przypomnień ani harmonogramu. Zabezpieczenia rotacji bez zmian. |
| §5.1 A4 — `accepted` w `UpdateField` | NAPRAWIONY | Flaga zerowana na początku każdej zmiany pola. |
| §5.1 A8 — DataPort i anulowanie | NAPRAWIONY | Anulowanie żądania (zerwane połączenie) nie jest zapisywane jako „Timeout” — tylko przekroczenie limitu 12 s. |
| §6.1 A12 — brak `CancellationToken` | NAPRAWIONY częściowo | Historia nazwy kontrahenta: odczyty i oczekiwanie na blokadę przerywa zerwane połączenie; zapis i zatwierdzenie — bez anulowania (jedna transakcja). `ContractorDetailEndpoints`, `VerificationEndpoints`, `/me` — bez zmian (ryzyko niskie, osobna poprawka). |
| §6.1 A7 / pkt 6.4 — limity rozmiaru | NAPRAWIONY | Import JPK dopuszczał plik 30 MB, który po Base64 (+33%) przekraczał domyślne 30 MB treści żądania Kestrela — serwer odpowiadał „API odrzuciło żądanie”. Limit klienta ujednolicony z deklaracjami: 20 MB (ok. 28 MB żądania); 413 ma własny komunikat. Limitów Kestrela nie zmieniano; parsery XML nadal z `DtdProcessing.Prohibit` i bez resolvera; rozmiar dokumentu ogranicza limit żądania. |

## Scenariusze awarii (§7 zadania)

| Nr | Scenariusz | Test | Wynik |
|---|---|---|---|
| 1 | Uszkodzony ZIP z KSeF | `Stabilization2Tests.KsefClient_CorruptZipIsAPackageError`, `KsefSqlTests.Sync_RecordsPartialFailure…` | zaliczony |
| 2 | Nieprawidłowy JSON z KSeF | `Stabilization2Tests.KsefClient_MalformedResponseIsAResponseError` (4 przypadki) | zaliczony |
| 3 | MF odrzuca jeden numer | `DeclarationSqlTests.GatewaySync_…`, `JpkSubmissionSqlTests`, `JpkGatewayTests`, `Stabilization2Tests.JpkGatewayStatus_…` | zaliczony |
| 4 | MF chwilowo niedostępne | jw. (HTTP 500 — jedno zapytanie w obiegu, odroczenie wysyłki) | zaliczony |
| 5 | NBP nie odpowiada | istniejący `NbpTests.TimeoutAndConnectionFailuresAreExplicit`; izolacja pętli NBP — test usługi (17) | zaliczony |
| 6 | Uszkodzony manifest kopii | `Stabilization2Tests.BackupManifest_CorruptJsonIsAnOperationFailure` (odczyt manifestu; pełna ścieżka wykonawcy — przegląd kodu) | zaliczony |
| 7 | SQL chwilowo niedostępny | `Stabilization2SqlTests.ApiMapsLockAndTimeoutSqlErrorsToHonestResults` (prawdziwe wyjątki SQL), `WorkerGuard` (ostrzeżenie i przerwa) | zaliczony; **nie** zatrzymywano SQLEXPRESS (wspólny silnik) |
| 8 | Zakleszczenie | mapowanie 1205 tylko w kodzie | **nie testowano** prawdziwym zakleszczeniem |
| 9–10 | Przerwanie Operations, operacja `Running` | `Stabilization2SqlTests.OperationInterruptedRepeatedly_…`, `KsefSqlTests.Sync_RecordsPartialFailure…`, istniejące testy wznawiania etapów | zaliczony |
| 11 | Zapis wykonany, klient bez odpowiedzi | istniejące testy idempotencji (klucze operacji) i wysyłki ADR-076 | zaliczony (bez nowych testów) |
| 12 | Wysyłka przerwana w punktach kontrolnych | `JpkSubmissionSqlTests` (przerwane `Put Blob`, odrzucone pytanie o sesję — bez nowej sesji) | zaliczony; utracone `FinishUpload` — przegląd kodu |
| 13 | Sesja wygasa w trakcie odpytywania | `Stabilization2Tests.BackgroundPolling_StopsWithMessage_…` | zaliczony (bez testu widoku) |
| 14 | Druga operacja przy `IsBusy` | testy etapu 1; zamknięcie okna — przegląd kodu | zaliczony |
| 15 | Przerwana operacja zbiorcza | testy etapu 1 | zaliczony |
| 16 | Awaria Latarni — zostaje ostatni dobry komplet | `KsefLighthouseSqlTests.FailureDuringReplacementKeepsLastGoodMessages`, `Stabilization2Tests.KsefLighthouseClient_NonObjectRoot…` | zaliczony |
| 17 | Błąd jednej integracji nie zatrzymuje innych | `Stabilization2Tests.OperationsWorker_KeepsEveryLoopRunning…` | zaliczony |
| 18 | Łagodne zatrzymanie hosta | jw. i `WorkerGuard_StopRethrows_ButTimeoutIsAFailure` | zaliczony |

## Wyniki testów po zmianach

Wszystkie przebiegi 12 grudnia 2026 r., standardowy Debug, na tym samym komputerze (SQL Server 2025 Express,
`localhost\SQLEXPRESS`).

| Sprawdzenie | Przed zmianami | Po zmianach |
|---|---|---|
| `dotnet build` (Debug) | 0 ostrzeżeń, 0 błędów | 0 ostrzeżeń, 0 błędów |
| Testy bez SQL (`FullyQualifiedName!~Personal`) | 904 zaliczone, 0 niezaliczonych, 186 pominiętych (SQL), łącznie 1090 | 927 zaliczonych, 0 niezaliczonych, 190 pominiętych (SQL), łącznie 1117 |
| Runner SQL `DatabaseTools test` (bazy tymczasowe `*_Test`, usunięte po przebiegu) | 179/179 zaliczonych | 183/183 zaliczone, 0 pominiętych (5 min 13 s) |
| Celowane testy SQL: KSeF, Latarnia, deklaracje, wysyłka JPK | — | 8/8 zaliczonych |
| Celowane testy SQL: `Stabilization2SqlTests` (z `VATOWIEC_PROVISIONING_SQL=1`), odtwarzanie | — | 5/5 zaliczonych |
| `dotnet format Vatowiec.slnx --verify-no-changes` | — | bez zmian (kod wyjścia 0) |
| `git diff --check` | — | bez błędów |
| Po decyzjach 1 i 4 (12 grudnia): build, testy bez SQL | — | 0 ostrzeżeń, 0 błędów; 928 zaliczonych, 0 niezaliczonych, 190 pominiętych (SQL), łącznie 1118 |
| Po decyzjach 1 i 4: `JpkSubmissionSqlTests` i `DeclarationSqlTests` (bazy tymczasowe, usunięte) | — | 4/4 zaliczone, 0 pominiętych |
| Po decyzjach 1 i 4: `dotnet format --verify-no-changes`, `git diff --check` | — | bez zmian, bez błędów |
| Po A14 (12 grudnia): build, testy bez SQL | — | 0 ostrzeżeń, 0 błędów; 929 zaliczonych, 0 niezaliczonych, 190 pominiętych (SQL), łącznie 1119 |
| Po A14: `ContractorNameDocumentSqlTests` (bazy developerskie w transakcji wycofanej po teście) | — | 1/1 zaliczony; format i `git diff --check` bez uwag |
| Po zmianie ADR-066 §6 (12 grudnia): build, testy bez SQL | — | 0 ostrzeżeń, 0 błędów; 929 zaliczonych, 0 niezaliczonych, 190 pominiętych (SQL), łącznie 1119; format i `git diff --check` bez uwag |
| Po ADR-066 §7 (rachunek w FA(3)/PDF przy przelewie): build, testy bez SQL | — | 0 ostrzeżeń, 0 błędów; 931 zaliczonych, 0 niezaliczonych, 190 pominiętych (SQL), łącznie 1121 |
| Po ADR-066 §7: `KsefApiSqlTests`, `ContractorNameDocumentSqlTests` (bazy developerskie w transakcji wycofanej po teście) | — | 2/2 zaliczone |

Pominięte w przebiegu bez SQL testy to wyłącznie testy wymagające SQL Server — wykonuje je runner SQL. Testów
Personal nie uruchamiano (AGENTS.md: prace Personal wstrzymane). Nie sprawdzono ręcznie zachowania klienta
Avalonia z prawdziwym serwerem przy awarii sieci ani zachowania z prawdziwymi usługami MF/KSeF (zgodnie z
ograniczeniami zadania — wyłącznie atrapy).

## Diagnostyka i odzyskiwanie operacji w złym stanie

Stan developerskich baz sprawdzony 12 grudnia (tylko odczyt): w `Vatowiec_System` wszystkie operacje firm
`Completed`; w bazach firm brak pobrań KSeF `Requested`/`Running`, brak wysyłek `Ready`/`Sending` i deklaracji
z numerem bez UPO. Nic nie wymagało naprawy.

Zapytania diagnostyczne (tylko odczyt):

```sql
-- Vatowiec_System: operacje firm w toku, oczekujące albo do wyjaśnienia
SELECT Id, Kind, CompanyId, Status, Stage, Attempt, LastErrorCode, LeaseOwner, LeaseExpiresAtUtc, NextAttemptAtUtc
FROM ops.CompanyOperations WHERE Status IN ('Pending', 'Running', 'Failed', 'NeedsReconciliation') ORDER BY CreatedAtUtc;
-- Running z LeaseExpiresAtUtc w przeszłości: proces zginął — usługa przejmie operację sama (do 5 prób).

-- Baza firmy: pobrania KSeF bez wyniku (zamyka je usługa po 30 min) i ostatnie błędy
SELECT TOP (20) Id, [Trigger], Status, StartedAtUtc, FinishedAtUtc, SalesCount, CostsCount, ErrorCode
FROM ksef.Downloads ORDER BY Id DESC;

-- Baza firmy: wysyłki w toku i deklaracje oczekujące na UPO
SELECT Id, DeclarationId, Environment, Status, ReferenceNumber, Attempts, NextAttemptAtUtc, Error
FROM tax.DeclarationSubmissions WHERE Status IN ('Ready', 'Sending');
SELECT Id, Status, ReferenceNumber, GatewayEnvironment, GatewayStatusCode, GatewayCheckedAtUtc, GatewayStatusText
FROM tax.Declarations WHERE ReferenceNumber IS NOT NULL AND UpoSha256 IS NULL;
```

Bezpieczne odzyskiwanie — bez ręcznych zmian w tabelach:

1. **Operacja firmy `NeedsReconciliation`** (`operation_interrupted`, `operation_data_invalid`,
   `operation_crypto_failed`, `operation_unexpected_error`, `backup_manifest_invalid`): przeczytać log usługi
   (typ wyjątku i miejsce), sprawdzić skutek (czy baza/plik kopii powstał), usunąć przyczynę i użyć „Ponów”
   albo „Anuluj” w Ustawieniach instalacji (CSRF, wersja, historia zdarzeń). Nie zmieniać `Status` w SQL.
2. **Pobranie KSeF `Running`**: po restarcie usługi zamknie je kolejny obieg (`ksef_interrupted`); faktury
   zapisane przed przerwą zostają, następne pobranie zacznie od punktu kontrolnego. Nie usuwać wiersza.
3. **Wysyłka `Sending` z opisem „wynik nie jest ustalony”**: nie wysyłać deklaracji inną drogą. Sprawdzić numer
   referencyjny poza programem; usługa ponawia Status co godzinę. Gdy ustalono, że deklaracja nie dotarła do MF —
   „Zakończ jako niewysłaną” w oknie „Wyślij do MF” (po wygaśnięciu sesji MF; opis ustalenia trafia do historii), potem
   nowa wysyłka. Zwykłe „Anuluj wysyłkę” w toku pozostaje zablokowane (409).
4. **Deklaracja z opisem „odrzuciła zapytanie… (HTTP 400)”**: sprawdzić numer referencyjny wpisany ręcznie;
   po poprawce (RAPORTY → Deklaracje) usługa sprawdzi go w najbliższym obiegu.
5. **Usługa Operations zatrzymała się z kodem błędu** (log „loop ended unexpectedly”): to błąd programu poza
   granicą — zgłosić log. Przy ustawieniu odzyskiwania z [company-provisioning.md](company-provisioning.md) Windows uruchamia
   usługę ponownie sam (po 1, 1 i 5 min).

## Ryzyko pozostałe

- Wynik wysyłki pozostaje nieustalony, gdy `FinishUpload` dotarło do MF, a Status do wygaśnięcia sesji
  zwraca 100/101 — po wygaśnięciu otwieramy nową sesję zgodnie z ADR-076 (MF odrzuci duplikat kodem 407/411).
- „Zakończ jako niewysłaną” opiera się na ustaleniu użytkownika poza programem; jeśli było błędne (deklaracja jednak
  dotarła), nowa wysyłka złoży ją drugi raz — dlatego opis ustalenia jest wymagany i zapisany w historii.
- Zamykanie pobrań KSeF bez wyniku po 30 min zakłada jeden proces usługi Operations (jak ADR-055/AGENTS.md).
- Zakleszczenie (1205) i rzeczywista niedostępność SQL Server nie były odtwarzane (wspólny silnik SQLEXPRESS).
- Odpytywanie w kliencie testowano na poziomie `BackgroundPolling`, bez automatycznego testu widoków Avalonia.
- `CancellationToken` w części endpointów kartoteki i weryfikacji (§6.1 A12) — nadal do uzupełnienia.
- Niezwiązane ustalenie: `THROW 51002` oznacza blokadę `CompanyWriteLock`, ale tego samego numeru używa
  wyzwalacz niezmienności `audit.ExternalVerifications` — globalne mapowanie pokaże wtedy „operację wykonuje
  ktoś inny”. Wyzwalacz uruchamia się tylko przy próbie zmiany historii (nie ma takiej ścieżki w API).

## Decyzje właściciela

1. **Wysyłka z wynikiem nieustalonym — ROZSTRZYGNIĘTE (właściciel 2026-12-12: „tak”), WDROŻONE.** W oknie
   „Wyślij do MF” przycisk „Zakończ jako niewysłaną” (opis ustalenia i potwierdzenie; `POST …/declaration-submissions/{id}/abandon`,
   prawo „Wysyłka deklaracji”, CSRF, wersja wiersza, audyt). Serwer przyjmuje je tylko dla wysyłki „w toku” z numerem sesji,
   po wygaśnięciu sesji MF (nikt jej już nie domknie) i poza sprawdzaniem przez usługę (termin następnej próby w przyszłości)
   — bez wyścigu z usługą Operations. Wysyłka dostaje status „Nie wysłano (błąd)” z opisem, numer sesji zostaje; potem można
   zlecić nową. Gdyby MF mimo to potwierdził doręczenie zmienionej wysyłki, usługa zapisuje ostrzeżenie w logu. Testy:
   `JpkSubmissionSqlTests` (sesja otwarta, brak opisu, trwające sprawdzanie, zakończenie, audyt, nowa wysyłka),
   `DeclarationSubmissionDesktopTests`.
2. **Odrzucone zapytanie o status (HTTP 400) — ROZSTRZYGNIĘTE (właściciel 2026-12-12: bez zmian).** Według specyfikacji
   MF 5.8.0 Status zwraca 200 także dla nieznanego numeru (kod 300), a 400 oznacza wadliwe zapytanie — w praktyce źle wpisany
   numer referencyjny. Błąd zostaje przy tej deklaracji, pozostałe są sprawdzane; ponowienia według zwykłego odstępu
   (pierwszego dnia co 2 min, potem co godzinę) do poprawy numeru.
3. **Limit importu JPK 20 MB — ROZSTRZYGNIĘTE (właściciel 2026-12-12: zostaje).** Dotyczy wczytywania plików JPK_V7/JPK_FA
   i deklaracji z dysku, nie KSeF. Specyfikacja MF 5.8.0 dopuszcza dokument do 200 GB (wysyłka w częściach po 60 MB) — limitem
   jest więc pamięć serwera, nie MF; plik JPK_V7M z 3084 wierszami ma 2,6 MB, czyli 20 MB to ok. 23 tys. wierszy w miesiącu.
4. **Restart usługi po awarii — ROZSTRZYGNIĘTE (właściciel 2026-12-12: „tak”).** Instalatora serwera jeszcze nie ma (jest
   tylko instalator klienta, ADR-036); polecenia `sc.exe failure` / `failureflag` dopisano do instrukcji instalacji usługi
   w [company-provisioning.md](company-provisioning.md). Przyszły instalator serwera ma je ustawiać.
5. **Etap 1, §3.1 A13 i A14 (ADR-066) — ROZSTRZYGNIĘTE (właściciel 2026-12-12).** A13: nieaktualne — właściciel zmienił
   ADR-066 (§6): program w ogóle nie wpisuje rachunku do dokumentu; bez wybranego rachunku formularz tylko pokazuje domyślny
   rachunek sprzedawcy z kartoteki (napis, nie dana dokumentu). Testy: `DocumentDesktopTests`
   (`Documents_NoAccountChosen_ShowsSellerDefaultAccountWithoutWritingIt`, `Stability_DefaultAccountLookupFailuresAndLateResponseIgnored`).
   A14: dokument przechowuje odnośnik do rachunku w kartotece, więc pokazuje jego **aktualny** numer — zmiana numeru
   rachunku w kartotece (np. pismo kontrahenta o nowym rachunku) jest widoczna na starych dokumentach; tak samo działa
   plik FA(3) i wizualizacja PDF z tabel. Wdrożone: `DocumentResponse.BankAccountViews` (numer, bank, kontrahent),
   formularz dokumentu pokazuje numer zamiast „Zapisany rachunek (ID …)”. Dodanie nowego rachunku (zamiast poprawienia
   numeru) nie zmienia starych dokumentów. Oryginał faktury z KSeF (XML, PDF) zawsze ma rachunek z faktury. Testy:
   `DocumentDesktopTests`, `ContractorNameDocumentSqlTests`.

## Zmienione pliki

Serwer: `src/Server/Operations/` — `WorkerGuard.cs` (nowy), `OperationsWorker.cs`, `Program.cs`,
`CompanyOperationExecutor.cs`, `CompanyOperationExecutor.Backup.cs`, `CompanyOperationExecutor.FileStoreBackup.cs`,
`KsefSyncService.cs`, `JpkGatewaySyncService.cs`, `JpkSubmissionService.cs`;
`src/Modules/Core/Infrastructure/` — `Integrations/KsefClient.cs`, `Integrations/KsefLighthouse.cs`,
`Integrations/JpkGatewayClient.cs`, `Operations/CompanyBackupService.cs`, `Persistence/DeclarationService.cs`,
`Persistence/DeclarationSubmissionService.cs`, `Registries/DataPortClient.cs`;
`src/Server/Api/` — `Hosting/ApiPipeline.cs`, `Endpoints/VatEntryEndpoints.cs`, `Endpoints/VatRegisterEndpoints.cs`,
`Endpoints/ContractorNameEndpoints.cs`.

Klient: `src/Desktop/ViewModels/BackgroundPolling.cs` (nowy), `KsefViewModel.cs`, `FakturaXlViewModel.cs`,
`VatImportViewModel.cs`, `DocumentsViewModel.cs`, `DocumentVatRegisterViewModel.cs`, `MainViewModel.Documents.cs`,
`MainViewModel.Ksef.cs`, `MainViewModel.FakturaXl.cs`, `MainViewModel.VatRegisters.cs`, `MainViewModel.CardPreview.cs`;
`src/Desktop/` — `Services/VatowiecApiClient.cs`, `MainWindow.axaml.cs`, `DocumentsView.axaml.cs`, `KsefView.axaml.cs`,
`DeclarationsView.axaml.cs`, `VatImportView.axaml.cs`, `TableFilterFlyout.cs`, `AdministrationDialogs.cs`.

Testy: `Stabilization2Tests.cs` i `Stabilization2SqlTests.cs` (nowe); rozszerzone `KsefTests.cs` (atrapa z
wstrzykiwaniem błędów), `KsefSqlTests.cs`, `KsefLighthouseSqlTests.cs`, `DeclarationSqlTests.cs`,
`JpkSubmissionSqlTests.cs`, `CompanyRestoreSqlTests.cs`, `JpkGatewayTests.cs` (400 = odrzucenie numeru).

Dokumentacja: ten raport i akapit „Odporność na awarie” w `AGENTS.md`. Bez migracji; istniejące dane bez zmian.
