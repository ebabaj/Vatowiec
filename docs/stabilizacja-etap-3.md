# VATowiec Network — stabilizacja, etap 3: redukcja długu technicznego i uporządkowanie architektury

Data: 2026-12-12. Wykonawca: agent (Claude), zlecenie właściciela „etap stabilizacyjny 3”.
Punkt wyjścia: [przegląd kodu 2026-12-12](przeglad-kodu-2026-12-12.md), [etap 1](stabilizacja-etap-1.md),
[etap 2](stabilizacja-etap-2.md), AGENTS.md i ADR. Zasada etapu: **bez zmian funkcjonalności, reguł biznesowych
i wyglądu**; refaktoryzacje małymi krokami, każdy z buildem, testami i commitem (bez push).

Commity etapu (od `6e7c8c9` do zamykającego raport), wszystkie z tytułem „Stabilizacja 3: …”:

| Commit | Zakres |
|---|---|
| `6e7c8c9` | jedno źródło kodów pól JPK_V7 i czasu polskiego (§3.1, §3.2) |
| `0354fc0` | wspólne prefiksy VAT UE, odczyt XML MF, liczby użytkownika (§3.3–§3.5) |
| `2ccc582` | wspólne sprawdzanie CSRF, zlecający i wersja wiersza w endpointach (§5.2) |
| `44d6b30` | jedna implementacja `sp_getapplock` i rozróżnienie błędu 51002 (§5.3) |
| `6554e1f` | anulowanie żądania w kartach kontrahenta, weryfikacjach i `/me` (§5.4) |
| `d89d5c5` | importery i zapis dokumentu w Core.Infrastructure (§5.1, ADR-046) |
| `3f65218` | Ustawienia firmy → Podatki w osobnym modelu widoku (§4.1) |
| `e763f9c` | jedno tworzenie kontekstu bazy firmy i lista błędów odczytu kluczy (§6.1, §6.2) |
| `36e33d5` | bez danych rzeczywistych podmiotów w repozytorium (§7.1) |
| `d36a95c` | próby na plikach właściciela widoczne jako pominięte (§7.2) |
| `3706044` | testy HTTP wysyłki deklaracji do MF (§7.3) |
| `90ef235` | informacje o licencjach (§7.4) |
| `dfc9efe` | statusy ADR, arkusz ADR-049, zmienne testów w CONTRIBUTING (§7.5) |

Statusy: **ZREALIZOWANO**, **JUŻ ZREALIZOWANO**, **NIE POTWIERDZONO** (problemu z przeglądu nie udało się
potwierdzić), **ODŁOŻONO** (świadomie, z uzasadnieniem), **WYMAGA DECYZJI** (właściciela), **ZABLOKOWANO**.

## Stan bazowy

- Build Debug: 0 błędów, 0 ostrzeżeń.
- Testy bez SQL (bez Personal): **931 zaliczonych, 0 niezaliczonych, 190 pominiętych** (1121) — jak po etapie 2.
- Testy SQL (runner `DatabaseTools test`): 183/183 po etapie 2.
- `MainViewModel` (wszystkie pliki częściowe): **5647 wierszy**, `MainViewModel.cs` 372.
- `src/Server/Api/Endpoints`: 37 plików, w tym 4 importery i logika zapisu dokumentu.

## 1. Stałe i mechanizmy wspólne (§3)

### §3.1 Kody pól JPK_V7 — ZREALIZOWANO

- Przed: kody pól i oznaczeń JPK_V7(3) (GTU, procedury, typy dowodu, pary pól netto/VAT, pola deklaracji, stawki
  krajowe, pola odliczenia) powtarzały się w `JpkV7Writer`, deklaracji, `JpkV7Rows`, `VatJpkOrder`,
  `VatBadDebtCalculator`, `VatEntryRules` i imporcie JPK.
- Po: jedynym źródłem jest `JpkV7Fields` (SharedContracts, `DocumentContracts.cs`): `RowPairs`, `DomesticRatePairs`,
  `Gtu`, `SaleProcedures`, `DocumentTypes`, `KsefMarkers`, `DeclarationSources` i pozostałe listy.
- Testy (`Stabilization3Tests`): kolejność i komplet pól porównane z oficjalnym XSD V7M/V7K wbudowanym w program,
  wartości identyczne jak przed zmianą. Warstwy: Application, Infrastructure, Api — bez zmian kontraktów API.
- Ryzyko: brak (wartości porównane z XSD). Nowe pole JPK dopisuje się wyłącznie w `JpkV7Fields`.

### §3.2 Czas polski — ZREALIZOWANO

- Przed: siedem własnych implementacji strefy Europe/Warsaw (KSeF, NBP, kartoteka, deklaracje, wysyłka, plik JPK,
  klient).
- Po: `PolishTime` (SharedContracts): `Zone` (IANA z zapasową nazwą Windows), `Local`, `Date`, `Today(TimeProvider)`,
  `FromLocal`, `IsAmbiguous`, `StartOfDay`.
- Testy: przełom doby, miesiąca i roku, zmiana czasu letniego i zimowego.
- Zmiany zachowania (poprawki zgodne z intencją, opisane w commicie): sprawdzenie daty urodzenia kontaktu liczy
  „dziś” według czasu polskiego zamiast strefy serwera. Domyślne daty w polach klienta (`DateTime.Today`) zostały
  lokalne dla komputera użytkownika — świadomie, to podpowiedź w formularzu, nie reguła.

### §3.3 Prefiksy VAT UE — ZREALIZOWANO

`TaxSchemeSeed.VatEuPrefixes` zamiast pięciu kopii (JPK_V7, import JPK, JPK_FA, FakturaXL, weryfikacja VIES).
Test zgodności listy z regułami ADR-021/027.

### §3.4 Wspólny odczyt XML — ZREALIZOWANO (zakres ograniczony)

- `MfXml` (Core.Application): element po nazwie lokalnej, tekst, liczba `xsd:decimal`, data `xsd:date` — w parserach
  JPK_V7, JPK_FA, deklaracji i odpowiedzi bramki. Odczyt nie zastępuje braków wartościami domyślnymi.
- `XmlReaderSettings` (`DtdProcessing.Prohibit`, `XmlResolver = null`) **zostały przy każdym parserze** — parsery
  różnią się opcjami (`IgnoreComments`, `MaxCharactersInDocument`, walidacja XSD); wspólna fabryka ukryłaby te
  różnice. Wymóg bezpieczeństwa opisuje komentarz `MfXml`.
- FakturaXL zostaje z własnymi odczytami (inne reguły liczb i dat).

### §3.5 Liczby wpisywane przez użytkownika — ZREALIZOWANO

`UserNumbers` (Desktop) — odstępy grupujące cyfry i przecinek/kropka; wyłącznie `decimal`. Reguły pól (pełne złote,
kwota przychodu) bez zmian. Poprawka z przeglądu §2.1 A10: zakres filtra przyjmuje twardą spację skopiowaną z komórki.

### §3.6 Pozostałe stałe — częściowo ZREALIZOWANO, reszta uzasadniona

- `VatRegisterSides` (kontrakt API) zamiast literałów `Sale`/`Purchase`, z testem zgodności z Domain.
- `VatEntryEventKind` (Domain) i `VatEntryEventKinds` (kontrakt) zostają osobno — test sprawdza równość wartości.
- Symbole rodzajów dokumentów (`FS`, `KR`…) i kody słowników **nie** zostały przeniesione do stałych w kodzie: to
  kody pozycji słowników w bazie firmy, edytowalne przez użytkownika (ADR-049); stała w kodzie sugerowałaby, że
  wolno na nich polegać.

## 2. Klient — MainViewModel (§4)

### §4.1 Wydzielenie obszarów — ZREALIZOWANO dla „Podatki”, ODŁOŻONO dla trzech obszarów

- **Ustawienia firmy → Podatki — ZREALIZOWANO.** `CompanyTaxSettingsViewModel` (214 wierszy) przejął stan i akcje
  (forma JPK, urzędy skarbowe, współczynniki odliczenia, zapis z potwierdzeniem). Zależności jawne w konstruktorze:
  `run` (wspólne wykonanie z obsługą błędów), `report`, `isScreenOpen`, `isBusy` — bez przekazywania całego
  `MainViewModel`. W `MainViewModel.TaxSettings.cs` zostało 15 wierszy (było 196). AXAML: tylko `DataContext`
  i `x:DataType` sekcji (wiązania kompilowane sprawdzają je przy budowaniu); układ bez zmian. Testy:
  `CompanyTaxSettingsDesktopTests` (2) i `TaxProfileTests`. **Nie sprawdzono wzrokowo w uruchomionym programie.**
- **Użytkownicy i polityka haseł, operacje firm i kopie, waluty i kursy — ODŁOŻONO.** Każdy z tych obszarów korzysta
  z infrastruktury tabel w `MainViewModel` (`View`, `SortOf`, `FiltersOf`, `VisibleCurrencyRows`), z flag ekranu
  (`IsCompanySelection` zależy od `gusSettings`, `usersSettings`, `passwordPolicyScreen`, `companyOperationsScreen`,
  `serverCertificate`, `exchangeRateAdministration`), z `HasUnsavedChanges` i z gałęzi 403 w `Run()`, która zeruje
  ekrany administracji. Wydzielenie wymaga najpierw wspólnego obiektu „tabela ekranu” i jawnego stanu ekranu (§4.2),
  inaczej nowe modele dostałyby kilkanaście delegatów do `MainViewModel` — gorzej niż dziś. Koszt i ryzyko
  regresji nawigacji nieproporcjonalne do etapu bez zmian funkcjonalnych.
- Po etapie: `MainViewModel` — **5466 wierszy** (−181), `MainViewModel.cs` 372.

### §4.2 Stan aktywnego ekranu — ODŁOŻONO w etapie, ZREALIZOWANO 2026-12-12 (§12, krok 1)

Aktywny ekran wyznacza kilkanaście pól logicznych i odwołań (np. `IsCompanySelection`). Zastąpienie ich jednym
stanem zmienia nawigację, zamykanie ekranów i ochronę szkiców — to zmiana zachowania, której nie da się w pełni
pokryć istniejącymi testami. Proponowany kierunek na osobny etap: enum/rekord `ActiveScreen` + jeden punkt
przełączania z ochroną szkiców; najpierw testy nawigacji.

### §4.3 `ChangedAll` — ODŁOŻONO (częściowo bezpieczne miejsce zmienione)

`ChangedAll()` (232 wywołania) powiadamia o wszystkich właściwościach. Zastąpienie precyzyjnymi powiadomieniami
wymaga ustalenia zależności każdej właściwości — błąd daje nieodświeżony widok, którego testy nie wykrywają.
Zmieniono tylko to, co wymagało wydzielenie modelu podatków: `ChangedAll()` odświeża też `TaxSettings`.

### §4.4 Koszt `IsDirty` (JSON) — NIE POTWIERDZONO

`IsDirty` porównuje JSON stanu w `DocumentEditor`, `DetailEditor`, słownikach dokumentów i edytorach finansów.
Żaden z nich nie jest wiązany w AXAML — są liczone tylko przy nawigacji i zamykaniu (`HasUnsavedChanges`,
`RequestDiscard`), a nie przy każdym naciśnięciu klawisza. Problem wydajności nie wystąpi w zwykłej pracy; bez
pomiaru na dużym dokumencie nie zmieniano mechanizmu.

## 3. Serwer — API i Infrastructure (§5)

### §5.1 Importery poza `Api/Endpoints` — ZREALIZOWANO

- Przeniesione bez zmian algorytmów (`git mv`, zmiana tylko przestrzeni nazw i widoczności `internal`→`public`):
  `KsefDocumentImporter`, `FakturaXlImporter`, `JpkFaImporter`, `VatRegisterImporter` →
  `Core.Infrastructure/Imports`; `RelatedPartyMarker` → `Core.Infrastructure/Documents`;
  `ContractorDetailMapping` → `Core.Infrastructure/Contractors`.
- Nowe: `DocumentFaSource` (wydzielony z `DocumentPdfEndpoints`), `DocumentStore` (wczytanie dokumentu, widoki stron
  i rachunków, pusty dokument, zastąpienie tabel zależnych — wydzielone z `DocumentEndpoints`, który ma teraz 307
  wierszy). `ContractorSnapshots.Address` korzysta z tej samej mapy (identyczny JSON audytu).
- W API zostało `VatRegisterEndpoints.ImportItems` — zależy od kolejki GUS w pamięci procesu API
  (`VatRegisterGusQueue`); przeniesienie wymaga osobnego interfejsu kolejki — ODŁOŻONO.
- `src/Server/Api/Endpoints`: 31 plików (było 37); w API nie ma już importerów.

### §5.2 Wspólne mechanizmy endpointów — ZREALIZOWANO

`EndpointResults`: `IsValidRequest(IAntiforgery, HttpContext)`, `CsrfInvalid()`, `Requester(HttpContext)`,
`RowVersion(string?)`. Zastąpiono ok. 45 bloków `try/catch` CSRF (komunikaty zachowane co do znaku — policzone
przed i po), prywatne kopie `ValidCsrf`/`Csrf`/`Requester` w 8 plikach i 8 bloków dekodowania wersji wiersza.
Trasy, kody statusu, kody błędów i JSON bez zmian. Zostały: dwa wywołania `ValidateRequestAsync` w
`CurrencyEndpoints` (filtr grupy zamienia wyjątek na własną odpowiedź) i trzy różne funkcje „aktor” (różne typy
rekordów audytu) — świadomie.

### §5.3 `sp_getapplock` i błąd 51002 — ZREALIZOWANO bez zmiany schematu

- Przed: 13 miejsc z własnym SQL `sp_getapplock`; numer 51002 oznaczał zarówno „blokada zajęta”, jak i błędy
  wyzwalaczy niezmiennej historii, a `ApiPipeline` odpowiadał na oba „operacja w toku”.
- Po: `SqlAppLock.Acquire`/`AcquireOperation` (parametry SQL zamiast sklejania; czas oczekiwania jak dotąd) i
  `SqlErrors` (`IsLockUnavailable`, `IsCompanyLockUnavailable`, `IsImmutableHistory` — rozpoznanie po numerze **i**
  treści). `CompanyWriteLock` korzysta z `SqlAppLock`. Naruszenie niezmiennej historii daje teraz 503
  `company_database_unavailable`/`system_unavailable` zamiast mylącego 409 `operation_busy`. Wyzwalaczy i schematu nie
  zmieniano; ochrona niezmienności bez zmian.
- Został `PersonalBootstrapDefaults` (Personal wstrzymany). Testy: `Stabilization3SqlTests` (rozróżnienie błędów,
  rzeczywista rywalizacja o blokadę na dwóch połączeniach).

### §5.4 `CancellationToken` — ZREALIZOWANO

`ContractorDetailEndpoints` (odczyty, transakcja, blokada, zapis), `VerificationEndpoints` (odczyty przed wywołaniem
rejestru) i `/me` przekazują `RequestAborted`. Zatwierdzenie transakcji i zapis wyniku po wywołaniu rejestru —
**bez** anulowania (przerwane zatwierdzenie dałoby wynik nieznany; komentarz w kodzie). Pozostało: `UserManager`
(`GetUserAsync`/`GetRolesAsync`) nie przyjmuje tokenu — ograniczenie ASP.NET Identity.

## 4. Infrastruktura i nazewnictwo (§6)

### §6.1 Tworzenie `CompanyDbContext` — ZREALIZOWANO

`CompanyDatabaseContextFactory.For(connectionString, companyId)` — jedno miejsce opcji kontekstu bazy firmy; używa go
fabryka API i sześć miejsc usługi Operations (baza plików, provisioning, odtworzenie, status bramki, wysyłka, KSeF).

### §6.2 Lista błędów odczytu kluczy — ZREALIZOWANO

`SecretErrors.IsUnreadable` (Data Protection/DPAPI: `CryptographicException`, `InvalidOperationException`,
`IOException`, `UnauthorizedAccessException`) w DataPort, GUS, weryfikacjach i FakturaXL (proces w tle).
`FakturaXlEndpoints` zostaje z własną listą (dodatkowo `SecurityException`). `WorkerGuard`, `BackgroundPolling`
i `ApiPipeline` bez zmian projektu.

### §6.3 Nazewnictwo — ODŁOŻONO (bez zmian)

`LegacyMigrations`/`LegacyCompanyMigrations` to udokumentowane archiwum migracji (ADR-014/019,
`database-per-company.md`) — zostają. `ContractorCreateOperations` obsługuje dziś idempotencję wszystkich kartotek
(`OperationKind`) — nazwa myląca, ale zmiana nazwy tabeli jest poza zakresem etapu (zakaz zmian schematu).
**Po etapie (2026-12-12):** nazwa zmieniona na `core.IdempotentOperations` (ADR-078, §13.8).

## 5. Testy, dane, licencje, dokumentacja (§7)

### §7.1 Dane rzeczywistych podmiotów — ZREALIZOWANO (z ograniczeniem historii)

- Z testów i `tools/database/…/RegistryProbe.cs` usunięto numery NIP istniejących podmiotów (zastąpione fikcyjnymi
  z poprawną sumą kontrolną) i nazwy prawdziwych firm i komputerów (`Przyklad`, `Biuro`, `Firma_C/D/E`).
  Dokumentacja, ADR i AGENTS.md — te same zamiany; oficjalnych przykładów MF (`MfSamples`) nie zmieniano.
- `appsettings.json` API: `AllowedHosts` tylko lokalne nazwy. Nazwa hosta serwera właściciela trafiła do
  nieśledzonego `src/Server/Api/appsettings.Local.json` (utworzony na tym komputerze, żeby środowisko właściciela
  działało jak dotąd); `LocalSettings` wczytuje go po plikach `appsettings*.json`, przed zmiennymi środowiskowymi.
  Test `LocalSettingsOverrideJsonButNotEnvironment`.
- **Pozostaje:** historia Git zawiera dawne dane (bez przepisywania historii — polecenie). Skrypty Personal
  (`tools/personal`, `tools/release`) nadal zawierają nazwę hosta właściciela — Personal wstrzymany, nie zmieniano.

### §7.2 Testy bez asercji — ZREALIZOWANO

`LocalSampleFact(zmienna, preservedVatSql)`: cztery próby na plikach właściciela, które bez pliku „przechodziły”
na pusto, są teraz **pominięte** z powodem. Dlatego liczba pominiętych testów wzrosła o 2 (z 192 na 194) przy
spadku zaliczonych o 2 — to nie regresja, tylko uczciwy wynik. Runner `DatabaseTools test` wymaga zera pominięć, więc
jego filtr pomija próby `OptionalLocalSample*` (uruchamia je tylko właściciel ze zmienną; opis w
`database-per-company.md`). W pełnym przebiegu SQL liczba testów spada przez to o 2 — wcześniej przechodziły na pusto.

### §7.3 Testy HTTP wysyłki deklaracji — ZREALIZOWANO

`DeclarationSubmissionApiSqlTests` (SQL, `VATOWIEC_PROVISIONING_SQL=1`, własna firma i baza plików usuwane po teście,
zmiany System wycofywane, **bez połączeń z MF** — wynik nieustalony ustawiany wprost w bazie firmy):
brak sesji (401); użytkownik bez dostępu i cudza ścieżka firmy (403 `company_access_denied`); odczyt opcji i listy
bez prawa wysyłki, a plik metadanych, zlecenie, anulowanie i „Zakończ jako niewysłaną” tylko z
`SubmitDeclarations`; brak CSRF (400, nic nie zapisane); PRODUKCJA bez potwierdzenia (400); idempotencja zlecenia
(201, potem 200 z tym samym Id); druga wysyłka w toku (409); nieaktualna wersja wiersza (409
`declaration_submission_changed`); niedozwolone zmiany stanu (anulowanie anulowanej, podpis anulowanej,
„niewysłana” bez numeru sesji, anulowanie wysyłki w toku); wynik nieustalony: sesja MF otwarta (409
`declaration_submission_session_open`), usługa właśnie sprawdza (409 `declaration_submission_busy`), powodzenie
z opisem i zachowanym numerem sesji; status deklaracji bez zmian; audyt zmian wysyłek; nowe zlecenie po zakończeniu.
Izolacja firm sprawdzona ścieżką z cudzym `CompanyId` (osobna druga firma nie była potrzebna: identyfikator wysyłki
jest zawsze rozwiązywany w bazie firmy z trasy po kontroli dostępu).

### §7.4 Licencje — ZREALIZOWANO, jedna sprawa WYMAGA DECYZJI

- `licenses/THIRD-PARTY-NOTICES.md`: Avalonia 12.1.4 (MIT), MicroCom.Runtime (MIT), Tmds.DBus.Protocol (MIT),
  SkiaSharp 3.119.4 i HarfBuzzSharp 8.3.1.3 (MIT, wraz z plikiem informacji o składnikach bibliotek natywnych),
  ANGLE z `Avalonia.Angle.Windows.Natives` (**BSD-3-Clause**, pełny tekst w pliku informacji, bo jest dołączany do
  programów), pakiety Microsoft serwera (MIT). Źródło: `.nuspec` i teksty licencji z pakietów w przypiętych wersjach
  (bez aktualizacji). Teksty skopiowane do `licenses/SkiaSharp`, `licenses/ANGLE`, `licenses/Microsoft.*`.
- **WYMAGA DECYZJI:** `Microsoft.Identity.Client.NativeInterop 0.20.6` (`msalruntime*.dll`, zależność przechodnia
  `Microsoft.Data.SqlClient 6.1.8` → `Microsoft.Identity.Client.Broker`) ma „Microsoft Software License Terms”, których
  pkt 3e zabrania rozpowszechniania tego oprogramowania. VATowiec go nie używa (SQL Server uwierzytelnia Windows).
  Przed instalatorem serwera trzeba zdecydować, czy wyłączyć te pliki z publikacji (np. wykluczenie zasobów
  natywnych pakietu) — to zmiana budowania, nie wersji. `Microsoft.Data.SqlClient.SNI.runtime` ma warunki Microsoft
  pozwalające rozpowszechniać bibliotekę w aplikacji (pkt 3 „Distributable Code”) — opisane w pliku informacji.
  **Rozstrzygnięte 2026-12-12 ([ADR-077](adr/ADR-077-sqlclient-7-1-przy-ef-core-10.md)):** SqlClient 7.1.2 bez zależności
  Entra ID — `msalruntime.dll` i pakiety Azure/MSAL zniknęły z publikacji API i Operations.
- Nowych plików licencji nie dodano do listy kopiowanej do klienta (`Directory.Build.targets`), bo zmieniłoby to
  zawartość okna POMOC → Licencje; plik `THIRD-PARTY-NOTICES.md` (dołączany do każdego programu) zawiera wszystkie
  wymagane informacje. Dołączenie plików do klienta — do decyzji przy wydaniu.
  **Rozstrzygnięte 2026-12-12:** pliki SkiaSharp (licencja i informacje o składnikach) i ANGLE są dołączane do
  klienta i widoczne w POMOC → Licencje, z własnymi ikonami.

### §7.5 Dokumentacja — ZREALIZOWANO

Statusy ADR-051 i ADR-055 („wdrożony”, z odesłaniem do punktów wdrożenia), ADR-052 „wdrożony według decyzji
właściciela” z uwagą, że formalnego przyjęcia nie zapisano (**do potwierdzenia przez właściciela**). Martwe
odnośniki do nieśledzonego arkusza ADR-049 zastąpione nazwą pliku z informacją, że jest poza repozytorium (pliku
nie odtwarzano). CONTRIBUTING: brakujące zmienne `VATOWIEC_KSEF_PDF`, `VATOWIEC_JPK_SAMPLE`,
`VATOWIEC_JPK_FA_SAMPLES`, `VATOWIEC_REAL_POLICY_API`, `VATOWIEC_POLICY_TRACE`, zasada danych fikcyjnych
w testach i `appsettings.Local.json`.

## 6. Wyniki zachowane z etapów 1–2 (§8)

Nie zmieniano: integralności danych podatkowych, walidacji kursów, dat podatkowych, generowania JPK (wartości pól
porównane z XSD i stanem przed zmianą), idempotencji (klucze operacji), odzyskiwania i izolacji usługi Operations,
komunikatów błędów i postępu, limitu 20 MB pliku JPK, wysyłek z wynikiem nieustalonym (teraz dodatkowo objętych
testami HTTP) ani zasady ADR-066 (program nigdy sam nie wpisuje rachunku do dokumentu — `DocumentStore` przeniesiono
bez zmian logiki).

## 7. Architektura przed i po

| | Przed | Po |
|---|---|---|
| `MainViewModel` (wszystkie pliki) | 5647 wierszy | 5466 wierszy |
| Modele wydzielone w etapie | — | `CompanyTaxSettingsViewModel` |
| Importery w API | 4 (+ zapis dokumentu, znacznik TP, źródło FA) | 0 (`Core.Infrastructure/Imports`, `/Documents`; lista importów — §13.1) |
| Pliki `Api/Endpoints` | 37 | 31 |
| Czas polski | 7 implementacji | `PolishTime` |
| Kody pól JPK_V7 | kopie w 7 miejscach | `JpkV7Fields` |
| Prefiksy VAT UE | 5 kopii | `TaxSchemeSeed.VatEuPrefixes` |
| `sp_getapplock` w kodzie C# | 13 miejsc | `SqlAppLock` (+ Personal) |
| CSRF w endpointach | ~64 wywołania z własnym `try/catch` | `EndpointResults.IsValidRequest` (2 wyjątki) |
| Opcje `CompanyDbContext` | 7 miejsc | `CompanyDatabaseContextFactory.For` |

Zmiany kodu w `src`: 98 plików (+1226/−1008); testy: 29 plików (+742/−99).

## 8. Wyniki testów po zmianach (weryfikacja końcowa, 2026-12-12)

| Sprawdzenie | Przed etapem | Po etapie |
|---|---|---|
| Build Debug całego rozwiązania | 0 błędów, 0 ostrzeżeń | 0 błędów, 0 ostrzeżeń |
| Testy bez SQL (`FullyQualifiedName!~Personal`) | 931 / 0 / 190 (1121) | **954 / 0 / 195 (1149)** — zaliczone / niezaliczone / pominięte |
| Pełny przebieg SQL (`DatabaseTools test`) | 183 / 183 | **184 / 184, 0 pominiętych** |
| `dotnet format --verify-no-changes` | czysto | czysto (kod wyjścia 0) |
| `git diff --check` | czysto | czysto |

- Testy bez SQL: +28 testów (o 23 więcej zaliczonych; wspólne mechanizmy, czas polski, kolejność pól z XSD, `LocalSettings`,
  model podatków klienta i inne); +5 pominiętych to 3 nowe testy SQL (pomijane bez flag SQL) i 2 próby na plikach
  właściciela, które wcześniej „przechodziły” na pusto (§7.2).
- SQL: +3 nowe testy (`Stabilization3SqlTests` ×2, `DeclarationSubmissionApiSqlTests`), −2 próby na plikach
  właściciela wyłączone z filtra runnera (§7.2). Pierwszy przebieg po zmianach (przed poprawką filtra) dał 184
  zaliczone, 0 niezaliczonych, 2 pominięte — runner słusznie go odrzucił; po poprawce: 184/184.
- Po przebiegach na serwerze SQL zostały wyłącznie developerskie bazy sprzed etapu; bazy testowe i bazy firm
  tworzone przez testy zostały usunięte przez testy i runner.
- Oczekiwanych wyników istniejących testów nie zmieniano; zmiany w testach to przestrzenie nazw po przeniesieniu
  klas, dane fikcyjne zamiast rzeczywistych (§7.1) i atrybut `LocalSampleFact` (§7.2).
- Raz, na początku etapu, przez zbyt szeroki filtr (`~Vat`) uruchomiono również testy Personal (bez skutków dla
  baz Network) — potem każdy przebieg wykluczał Personal.
- **Nie sprawdzono:** wyglądu ekranu Ustawienia firmy → Podatki w uruchomionym programie (wiązania sprawdza
  kompilator, logikę — testy modelu widoku); natywnych testów okna (`VATOWIEC_REAL_UI`), PDF KSeF
  (`VATOWIEC_KSEF_PDF`) i prób na plikach właściciela — wymagają środowiska lub plików właściciela.

## 9. Jak budować nowe moduły i ekrany bez odtwarzania długu

1. **Endpoint = HTTP.** Przypadek użycia w usłudze `Core.Infrastructure` (z `CompanyDbContext`), obliczenia
   w `Core.Application` (bez EF). W endpointach: `csrf.IsValidRequest(http)`, `http.Requester()`,
   `EndpointResults.RowVersion(...)`, `Error(...)` — bez kopiowania `try/catch`.
2. **Blokady** tylko `SqlAppLock`/`CompanyWriteLock`; rozpoznanie błędu SQL tylko `SqlErrors`. Nowy numer błędu
   blokady — w `SqlErrors`, nie jako literał.
3. **Kontekst bazy firmy** tylko przez `CompanyDatabaseResolver` (API) albo `CompanyDatabaseContextFactory.For`
   (Operations, testy).
4. **Stałe formatów MF** (pola JPK, oznaczenia, prefiksy VAT UE) — w istniejących źródłach (`JpkV7Fields`,
   `TaxSchemeSeed`); odczyt XML MF przez `MfXml` z czytnikiem `DtdProcessing.Prohibit` i bez `XmlResolver`.
   Kody słowników firmy nie są stałymi.
5. **Data i czas polski** tylko `PolishTime` z `TimeProvider` (testowalny zegar).
6. **Liczby wpisywane w kliencie** — `UserNumbers`, wyłącznie `decimal`.
7. **Nowy ekran klienta** = własny model widoku z jawnymi zależnościami (wzór: `CompanyTaxSettingsViewModel`:
   `run`, `report`, warunki ekranu), sekcja AXAML z `DataContext` i `x:DataType` modelu; nie kolejny plik
   częściowy `MainViewModel` i nie przekazywanie całego `MainViewModel`.
8. **Odczyty w endpointach** przyjmują `http.RequestAborted`; zatwierdzenie transakcji po zmianach zewnętrznych —
   bez anulowania.
9. **Testy** na danych fikcyjnych; próby na plikach właściciela — `LocalSampleFact` (pominięte bez pliku); testy
   HTTP z kontrolą dostępu, CSRF i wersji wiersza dla każdej nowej ścieżki zapisu.
10. **Lokalne ustawienia środowiska** (np. nazwa hosta) — `appsettings.Local.json`, nie pliki śledzone.

## 10. Dług pozostały

Stan po rozliczeniu z 2026-12-12 (§12, §13):

- `MainViewModel`: wydzielono stan ekranu, waluty, użytkowników, operacje firm, kopie zapasowe, politykę haseł,
  Ustawienia instalacji, integracje firmy, finanse karty kontrahenta i rdzeń karty kontrahenta (§12, krok 10).
- `ChangedAll` (§4.3) — zostaje; uzasadnienie w §13.6, zaakceptowane przez właściciela 2026-12-12.
- ~~`VatRegisterEndpoints.ImportItems` w API~~ — przeniesione (§13.1).
- ~~Różne funkcje „aktor” audytu w endpointach~~ — jedna (§13.2).
- ~~`XmlReaderSettings` powtarzane przy parserach~~ — zostają przy parserach, pilnuje ich test (§13.5).
- ~~Nazwa `ContractorCreateOperations`~~ — zmieniona na `core.IdempotentOperations` (ADR-078, §13.8).
- Historia Git z dawnymi danymi — bez przepisywania historii (§13.6); ~~skrypty Personal z nazwą hosta~~ (§13.4).
- `UserManager` bez tokenu anulowania — ograniczenie ASP.NET Identity (§13.6).
- Pozostałe punkty przeglądu kodu spoza zakresu §3–§7 zlecenia — bez zmian.

## 11. Decyzje właściciela potrzebne

1. **Licencja `msalruntime` (Microsoft.Identity.Client.NativeInterop)** — czy przed instalatorem serwera wyłączyć te
   pliki z publikacji (§7.4). **Rozstrzygnięte 2026-12-12:** wariant A — SqlClient 7.1.2 przy EF Core 10
   ([ADR-077](adr/ADR-077-sqlclient-7-1-przy-ef-core-10.md)).
2. **ADR-052** — potwierdzić formalne przyjęcie (dziś: „wdrożony według decyzji właściciela”). **Rozstrzygnięte
   2026-12-12:** właściciel potwierdził przyjęcie.
3. **Dołączenie nowych plików licencji do klienta** (POMOC → Licencje) — przy najbliższym wydaniu. **Rozstrzygnięte
   2026-12-12:** dołączone.
4. **Kolejność dalszych wydzieleń `MainViewModel`** — proponowana: stan aktywnego ekranu → waluty → użytkownicy →
   operacje firm. **Rozstrzygnięte 2026-12-12:** właściciel zaakceptował tę kolejność.
5. **Rdzeń karty kontrahenta** — czy wydzielić go z `MainViewModel` jako osobne zadanie (jeden model karty
   przejmujący szkic karty i część infrastruktury tabel; §13.6). **Rozstrzygnięte 2026-12-12:** właściciel
   polecił „wydziel rdzeń karty” — §12, krok 10.
6. **Nazwa tabeli `core.ContractorCreateOperations`** — czy zmienić ją migracją wszystkich baz firm (np. na nazwę
   ogólną dla idempotencji operacji; §13.6). **Rozstrzygnięte 2026-12-12:** właściciel polecił zmianę —
   `core.IdempotentOperations` ([ADR-078](adr/ADR-078-tabela-idempotencji-operacji.md), §13.8). Pozostałe punkty §13.6
   (`ChangedAll`, `UserManager`, historia Git) właściciel zaakceptował jako zostawione.

## 12. Dalsze wydzielenia z `MainViewModel` (po etapie, 2026-12-12)

Polecenie właściciela: „rób commity i pushe, wykonaj pokolei wszystkie kroki” — w kolejności z §11 pkt 4, każdy
krok osobnym commitem. Zasada etapu bez zmian: bez zmian działania, reguł i wyglądu.

### Krok 1 — wspólny stan aktywnego ekranu — ZREALIZOWANO

- Dziewięć flag ekranów (`contractorsScreen`, `dataPortSettings`, `companyBackupsScreen`, `currencyScreen`,
  `gusSettings`, `usersSettings`, `passwordPolicyScreen`, `companyOperationsScreen`, `ownPasswordForm`) i rozpoznanie
  ekranu po obecności modeli (certyfikat serwera, kursy NBP, osiem modeli obszaru DOKUMENTY) zastąpiło jedno pole
  `screen` typu `ActiveScreen` (`MainViewModel.Screen.cs`). Otwarcie ekranu — `Show(…)`, zamknięcie — `Leave(…)`
  (pulpit tylko wtedy, gdy zamykany ekran jest aktywny, tak jak dawne zerowanie jego flagi). Modele ekranów zostały
  danymi ekranu; obszar DOKUMENTY to jedna wartość, a jego ekran wskazuje model (`documents`, `ksef`…).
- Nakładki poza stanem ekranu, jak dotąd: karta kontrahenta (`editor`, także karta z dokumentu) i wymuszona zmiana
  hasła (`MustChangePassword`).
- Warunki `IsDashboard`, `CanBrowse`, `IsBrowsingWorkspace`, `CanStartNewContractor` i `IsCompanySelection` nie
  wyliczają już kilkunastu ekranów — porównują jeden stan. Nazwy publicznych właściwości (wiązania AXAML) bez zmian.
- Ochrona szkiców (`HasUnsavedChanges` → `RequestDiscard` → `ClearNavigationDrafts`) bez zmian: nadal w każdej
  metodzie otwarcia. Wspólny punkt przełączania z ochroną szkiców — przy kolejnych wydzieleniach, gdy ekran będzie
  własnym modelem.
- Testy (`ScreenNavigationDesktopTests`, 3) napisane i zaliczone **przed** zmianą, potem bez zmian po niej: w każdej
  chwili widać dokładnie jeden ekran; powroty — ustawienia firmy, waluty i kopie → pulpit; obszar DOKUMENTY →
  kartoteka; ekrany ustawień instalacji → ustawienia instalacji; ustawienia instalacji przy otwartej firmie → pulpit,
  bez firmy → wybór firmy; zmiana firmy → wybór firmy. **Nie sprawdzono wzrokowo w uruchomionym programie.**

### Krok 2 — waluty i kursy — ZREALIZOWANO

- `CurrenciesViewModel` (374 wiersze) przejął stan i akcje ekranów „Słowniki → Kursy walut NBP” i „Ustawienia firmy →
  Waluty”: słownik walut z zaznaczaniem i zbiorczą zmianą aktywności, edytor waluty, kursy doczytywane przy
  przewijaniu, filtry kursów, historię zmian. W `MainViewModel.Currencies.cs` została nawigacja (35 wierszy, było 360):
  otwarcie, zamknięcie, `IsCurrencyScreen`, `CanViewRates`. Model powstaje przy otwarciu ekranu i znika przy
  zamknięciu, zmianie firmy i końcu sesji — zamiast zerowania kilkunastu pól.
- Zależności jawne: API, firma, tryb ekranu, `ScreenHost` (nowy, wspólny dla kolejnych kroków: `Run`, komunikat,
  odświeżenie okna, zajętość, pytanie o porzucenie zmian), warunki „ekran otwarty” i „prawo ManageCurrencies” oraz
  `TableAccess` dwóch tabel (sortowanie i autofiltr trzyma nadal `MainViewModel`, jak dla dokumentów). Lista
  i wartości autofiltru słownika walut liczą się wspólnym `LocalTable` (te same typy kolumn co dotąd).
- AXAML: sekcja walut ma `DataContext="{Binding Currencies}"` i `x:DataType="vm:CurrenciesViewModel"`; wiązania tabel
  okna (kolumny, widok, sortowanie, filtry, powiększenie) przez `$parent[Window]` — jak w widokach dokumentów. Układ bez
  zmian.
- Testy: wszystkie dotychczasowe testy walut przepięte na `model.Currencies` (bez zmiany oczekiwań; stan po zamknięciu
  i po wygaśnięciu sesji sprawdzany jako brak modelu ekranu). Natywne testy okna (`VATOWIEC_REAL_UI=1`):
  `TableAppearanceUiTests` (zbiorcze zaznaczanie walut w prawdziwym oknie), `ColumnLayoutUiTests`,
  `WorkspaceLayoutUiTests` — zaliczone, każdy w osobnym przebiegu (jedna aplikacja Avalonia na proces).

### Krok 3 — użytkownicy i uprawnienia — ZREALIZOWANO

- `UsersViewModel` (257 wierszy) przejął administrację kont: lista kont z wyszukiwaniem i archiwum, szczegóły,
  prawa do firm, rola administratora instalacji (z obsługą niepotwierdzonego zapisu), tworzenie, reset hasła,
  blokada, usunięcie i przywrócenie konta, historia zmian. `MainViewModel.ArchivedUsers.cs` usunięty, w
  `MainViewModel.Users.cs` zostały nawigacja ekranu i zmiana własnego hasła (ekran sesji, nie administracji).
- Zależności jawne: API, `ScreenHost`, warunki „ekran otwarty” i „administrator instalacji”, bieżący login (blokada
  zmian własnego konta), odmowa zmiany w trakcie operacji, `TableAccess` tabeli kont i powiadomienie o niezapisanych
  zmianach okna. Model powstaje przy otwarciu ekranu i znika przy zamknięciu, odmowie 403 i końcu sesji.
- `UserAdministrationView`: główna siatka z `DataContext="{Binding Users}"` i `x:DataType="vm:UsersViewModel"`,
  tabela okna przez `$parent[Window]`; obsługi zdarzeń biorą model ekranu raz, przed oknem dialogowym — gdy sesja
  wygaśnie w trakcie dialogu, polecenie nic nie robi (jak dotąd: model sprawdza, czy ekran jest otwarty).
- Testy przepięte na `model.Users`; stan po odmowie i po wymuszonej zmianie hasła sprawdzany jako brak modelu
  ekranu. Natywny test okna `InstallationSecurityUiTests` (`VATOWIEC_REAL_UI=1`) — zaliczony.

### Krok 4 — operacje firm — ZREALIZOWANO

- `CompanyOperationsViewModel` (Ustawienia instalacji → Firmy) przejął tworzenie firmy, listę zleceń usługi Operations
  (stronicowanie, ponowienie, anulowanie usuwania), usuwanie firmy z potwierdzeniami, odtwarzanie z kopii i politykę
  kopii instalacji, razem z rekordami `CompanyOperationRow` i `RestoreSourceRow`. `MainViewModel.CompanyDeletion.cs`
  i `MainViewModel.CompanyRestore.cs` usunięte; z `MainViewModel.Backups.cs` zniknęła polityka kopii instalacji
  (ekran FIRMA → Kopie zapasowe został w `MainViewModel`). W `MainViewModel.CompanyOperations.cs` zostały otwarcie
  i zamknięcie ekranu (z odświeżeniem listy firm po zamknięciu) — 36 wierszy.
- Zależności jawne: API, `ScreenHost`, warunki „ekran otwarty” i „administrator instalacji”. Otwarcie ekranu tworzy
  model i wczytuje go w jednym `Run` w tej samej kolejności co dotąd (serwery, zlecenia, polityka kopii, firmy,
  źródła odtworzenia); zamknięcie, odmowa 403 i koniec sesji usuwają model zamiast czyścić kilkanaście pól.
- `MainWindow.axaml`: panel ekranu z `DataContext="{Binding CompanyOperationsScreen}"` i
  `x:DataType="vm:CompanyOperationsViewModel"` (wszystkie wiązania panelu należą do modelu ekranu); obsługi zdarzeń
  wywołują `model.CompanyOperationsScreen?.…`, otwarcie i zamknięcie — nadal `MainViewModel`.
- Testy tworzenia, usuwania, odtwarzania i polityki kopii przepięte na `model.CompanyOperationsScreen`; wynik testów
  bez SQL jak przed zmianą (957 zaliczonych, 195 pominiętych). Natywnego testu okna dla tego ekranu nie ma —
  wiązania sprawdza kompilacja AXAML (`x:DataType`).

### Krok 5 — kopie zapasowe firmy — ZREALIZOWANO

- Polecenie właściciela po kroku 4: „wydziel kopie zapasowe”. `CompanyBackupsViewModel` (FIRMA → Kopie zapasowe)
  przejął stan kopii firmy, harmonogram, zlecenie kopii oraz przypomnienie po otwarciu firmy z „Przypomnij później”;
  w `MainViewModel.Backups.cs` zostały otwarcie i zamknięcie ekranu oraz widoczność przypomnienia — 36 wierszy.
- Inaczej niż modele kroków 2–4 model kopii **żyje, dopóki firma jest otwarta** (tworzy go otwarcie firmy zaraz po
  odczycie profilu, usuwa zamknięcie firmy i koniec sesji), bo przypomnienie widać na pulpicie i nad kartoteką, poza
  ekranem kopii. Opuszczenie ekranu kopii zeruje tylko formularz harmonogramu i klucz zlecenia (`ResetScreen`), jak
  dotąd; stan kopii i przypomnienie zostają. Model zna identyfikator swojej firmy i — jak dotąd — odrzuca odpowiedź
  API innej firmy (502) albo ciche sprawdzenie po zmianie firmy.
- Zależności jawne: API, identyfikator firmy, `ScreenHost`, bieżąca firma okna, warunki „ekran kopii otwarty”,
  „obszar roboczy firmy” i „miejsce przypomnienia” (pulpit albo przeglądanie kartoteki).
- `MainWindow.axaml`: oba paski przypomnienia — widoczność z `MainViewModel.IsBackupReminderVisible`, treść
  z `DataContext="{Binding CompanyBackups}"`; panel ekranu z modelem kopii, nazwa firmy przez `$parent[Window]`;
  listy harmonogramu z `vm:CompanyBackupsViewModel.BackupFrequencyNames` itd.
- Testy przepięte na `model.CompanyBackups`; nowy natywny test okna
  `DesktopTests.Backups_ReminderAndScreen_BindToCompanyBackupsModel_InRealWindow` (`VATOWIEC_REAL_UI=1`): pasek
  przypomnienia na pulpicie, ekran kopii, lista częstotliwości, zapis harmonogramu z okna i powrót — zaliczony.

### Krok 6 — polityka haseł — ZREALIZOWANO

- Polecenie właściciela 2026-12-12: „zrób wszystkie punkty ze stabilizacji 3 — do końca”. `PasswordPolicyViewModel`
  (Ustawienia instalacji → Bezpieczeństwo → Polityka haseł) przejął formularz polityki, zapis, odświeżenie z pytaniem
  o porzucenie zmian i historię zmian ze stronicowaniem; w `MainViewModel.PasswordPolicy.cs` zostały otwarcie
  i zamknięcie ekranu (z pytaniem o porzucenie zmian).
- Zależności jawne: API, `ScreenHost`, warunki „ekran otwarty” i „administrator instalacji”, powiadomienie
  o niezapisanych zmianach okna. Model powstaje przy otwarciu ekranu i znika przy zamknięciu, odmowie 403 i końcu
  sesji. Potwierdzenie wyłączenia złożoności (okno dialogowe) — jak dotąd w `MainWindow`, na modelu ekranu
  pobranym przed dialogiem.
- AXAML: panel ekranu z `DataContext="{Binding PasswordPolicyScreen}"`. Testy przepięte na
  `model.PasswordPolicyScreen`; natywny test `InstallationSecurityUiTests` (`VATOWIEC_REAL_UI=1`) — zaliczony.

### Krok 7 — Ustawienia instalacji (integracje zewnętrzne i klucz GUS) — ZREALIZOWANO

- `InstallationSettingsViewModel` przejął wybór usługi (GUS, MF, VIES, bramka JPK), edytor środowiska i adresów
  z potwierdzeniem PRODUKCJI, wspólny produkcyjny klucz GUS (zapis, usunięcie z potwierdzeniem, stan) i próg
  zgodności nazwy. W `MainViewModel.Gus.cs` zostały rola administratora instalacji, warunki otwarcia oraz otwarcie
  i zamknięcie Ustawień instalacji (z ochroną niezapisanych zmian).
- Model żyje od otwarcia Ustawień instalacji do ich opuszczenia (zamknięcie, odmowa 403, koniec sesji) — także gdy
  otwarty jest ekran podrzędny; po jego zamknięciu wraca ten sam stan, jak dotąd.
- AXAML: panel ekranu z `DataContext="{Binding InstallationSettings}"`; czyszczenie pola klucza GUS w `MainWindow`
  reaguje jak dotąd na każdą zmianę okna. Testy przepięte na `model.InstallationSettings`; trzy testy, które czytały
  stan po zamknięciu lub odmowie, sprawdzają teraz brak modelu ekranu (stan wyczyszczony).
- Natywne testy wydzielonych ekranów zebrane w `ExtractedScreensUiTests.cs` (wspólne uruchomienie okna); nowy
  `InstallationSettings_BindToInstallationSettingsModel_InRealWindow`: stan i środowisko GUS, zmiana usługi
  w liście (pola WL2 dla MF), zapis klucza z okna, zamknięcie — zaliczony; `InstallationSecurityUiTests` — zaliczony.

### Krok 8 — Ustawienia firmy → Integracje zewnętrzne — ZREALIZOWANO

- `CompanyIntegrationsViewModel` przejął klucz DataPort, token FakturaXL i ustawienia KSeF firmy (stan, zapis,
  usunięcie z potwierdzeniem, środowisko, interwał, data „pobieraj od”). W `MainViewModel.DataPort.cs` zostały
  otwarcie, odświeżenie i zamknięcie Ustawień firmy; odczyt jak dotąd: integracje, potem Podatki
  (`CompanyTaxSettingsViewModel`). W `MainViewModel.FakturaXl.cs` i `MainViewModel.Ksef.cs` zostały tylko ekrany
  DOKUMENTY → FakturaXL i Faktury z KSeF.
- Zależności jawne: API, identyfikator firmy, `ScreenHost`, warunek „ekran otwarty”, bieżąca firma okna (odpowiedź
  dla innej firmy — 502, jak dotąd) i prawo `ManageCompanyIntegrations` wybranej firmy.
- AXAML: sekcje DataPort, FakturaXL i KSeF objęte jednym `StackPanel` z tym samym odstępem (12) i
  `DataContext="{Binding CompanyIntegrations}"` — układ bez zmian; nazwa firmy przez `$parent[Window]`, lista
  środowisk KSeF z `vm:CompanyIntegrationsViewModel.KsefEnvironments`. Czyszczenie pól sekretów w `MainWindow` bez zmian.
- Testy przepięte na `model.CompanyIntegrations`; dwa testy stanu po zmianie firmy i wylogowaniu sprawdzają brak modelu.
  Nowy natywny `CompanySettings_BindToCompanyIntegrationsModel_InRealWindow`: stan DataPort, nazwa firmy, stan
  i lista środowisk KSeF, interwał wpisany w oknie, zapis tokenu, zamknięcie — zaliczony.

### Krok 9 — karta kontrahenta → Finanse — ZREALIZOWANO

- `ContractorFinanceViewModel` przejął zakładkę „Finanse” karty kontrahenta (ADR-031): warunki handlowe kierunku
  sprzedaż/zakup ze zmianą kierunku z pytaniem o porzucenie szkicu, listy wyboru sposobu płatności i walut (stałe
  kolekcje — ochrona przed zapisem pozycji zastępczej przy ponownym wiązaniu), limity kupieckie ze stronicowaniem,
  słownik sposobów płatności i konflikt wersji. W `MainViewModel.Finance.cs` zostały zakładka (`IsFinanceTab`)
  i utworzenie modelu.
- Model powstaje przy wejściu na zakładkę i znika przy zmianie zakładki lub karty — jak dawne `ResetFinance` (kierunek
  wraca do sprzedaży, słowniki są czytane od nowa). Zależności jawne: API, firma, `ScreenHost`, warunki „zakładka
  otwarta” i „można edytować szczegóły” oraz identyfikator zapisanego kontrahenta; odpowiedź API innej firmy,
  kontrahenta lub kierunku — 502, jak dotąd. Ochrona szkiców karty (`HasUnsavedChanges`, zmiana zakładki, karta
  z dokumentu) pyta model.
- AXAML: formularz finansów z `DataContext="{Binding Finance}"`; „Odśwież” i uwaga o niezapisanym kontrahencie przez
  `$parent[Window]`, etykieta waluty limitu — słownik walut modelu finansów. Obsługi zdarzeń i skróty (Ctrl+S,
  Ctrl+N, F2) wywołują model zakładki.
- Testy przepięte na `model.Finance`. Dwa testy obserwujące ponowne wiązanie list (pozycja zastępcza w trakcie
  publikacji wyboru) słuchają teraz zdarzeń modelu finansów, a jeden z nich sprawdza, że obserwator rzeczywiście
  zadziałał. Nowy natywny `ContractorFinance_BindsToFinanceModel_InRealWindow`: warunki w polach, wybrany sposób
  płatności, etykieta nieaktywnej waluty limitu, zmiana kierunku, wpis w polu, zapis i wyjście z zakładki — zaliczony.

### Krok 10 — rdzeń karty kontrahenta — ZREALIZOWANO

Polecenie właściciela 2026-12-12: „wydziel rdzeń karty” (rozstrzyga §11 pkt 5).

- `ContractorCardViewModel` (pliki `ContractorCardViewModel*.cs`) przejął całą kartę: szkic danych głównych z kontrolą
  numerów, zapisem i konfliktem wersji, zakładki (dane główne, adresy, kontakty, rachunki, weryfikacje, finanse,
  historia nazwy), szkic pozycji z kontrolą rachunku i propozycjami NBP EWIB, tabelę pozycji z edycją w komórkach
  (ADR-060/062), sprawdzanie w rejestrach z uzupełnianiem szkicu (ADR-059), podgląd (ADR-061/062), jednostkę
  nadrzędną i podmioty grupy, słowniki form działalności, stanowisk i rodzajów adresu. Finanse
  (`ContractorFinanceViewModel`) i historia nazwy (`ContractorNameHistoryViewModel`) są teraz modelami karty.
  Szkice `ContractorEditor` i `DetailEditor` — `ContractorCardEditors.cs`.
- W `MainViewModel` zostały: lista kartoteki, otwieranie i zamykanie karty (`Card`, `IsEditing => card is not null`),
  „Nowy” od NIP (używa `Card.VerifyRegistryCore`), karta z dokumentu, pytanie o porzucenie zmian, układ tabeli
  pozycji (widoki tabel okna: `DetailTableId`, kolumny, sortowanie, autofiltr) i otwarcie podmiotu grupy.
- Zależności karty jawne: API, firma, `ScreenHost` oraz `ContractorCardAccess` — prawa (edycja kartoteki, prawa firmy
  po nazwie), sortowanie i autofiltr tabeli pozycji, wczytanie widoku tabeli, przejście z podglądu do edycji,
  zapamiętanie zapisanego kontrahenta na liście, odświeżenie panelu operacji, koniec sesji po 401 i zamknięcie
  pytania o porzucenie zmian. Bez przekazywania `MainViewModel`.
- Zachowanie bez zmian:
  - model karty żyje od otwarcia do zamknięcia; przejście z podglądu do edycji, otwarcie podmiotu grupy i „Nowy” od
    NIP dla znanego numeru dzieją się w tym samym modelu (jak dotąd w oknie);
  - zamknięcie karty (także nawigacja, karta z dokumentu, koniec sesji, zmiana firmy) usuwa model i pytanie
    o porzucenie zmian; spóźniona odpowiedź zapisu w komórce zamkniętej karty niczego nie zmienia (`Detach`);
  - wartości, które okno pamiętało między kartami — data stanu wykazu MF, wpisane i niezapisane nazwy nowej formy
    działalności i stanowiska, klucze idempotencji ich dodania i ostatnio wczytane słowniki — są w
    `ContractorCardMemory`, wspólnej dla kart jednej firmy.
- Jedna świadoma różnica: `ContractorCardMemory` powstaje od nowa przy zmianie firmy. Wcześniej te wartości
  przechodziły do kolejnej firmy (np. formularz nowego kontrahenta mógł pokazać słownik form działalności poprzedniej
  firmy) — to była usterka izolacji firm w kliencie, nie zamierzone działanie.
- AXAML: wiązania karty z przedrostkiem `Card.` (bez zmiany `DataContext` sekcji, żeby powiększenie tabel, układ kolumn
  i pozostałe wiązania okna działały jak dotąd); w szablonie wiersza pozycji `$parent[Window]…Card.DetailEditableColumns`
  i `…Card.DetailCellStates`, w finansach `…Card.HasSavedContractor` i `…Card.Finance.FinanceCurrencies`. Wygląd bez
  zmian. Obsługi zdarzeń i skróty klawiszowe karty wywołują `model.Card`.
- Testy przepięte na `model.Card!`. Trzy testy zakładały kartę bez jej otwarcia — sprawdzają teraz, że po zamknięciu
  karty nie ma modelu (szkic nowego rodzaju adresu znika razem z nim), a test pętli list wyboru działa na samym modelu
  karty i sprawdza też brak `ChangedAll`. Nowy natywny `ContractorCard_BindsToCardModel_InRealWindow`: podgląd,
  tabela pozycji, przejście do edycji w tym samym modelu, pole nazwy w szkicu, zamknięcie z pytaniem — zaliczony.
- Przy okazji: natywny `NativeAvalonia_LoginMenuStatusColumnsAndReadOnlyKeyboard` oczekiwał 7 pozycji menu, a od
  ab4f281 (menu RAPORTY, 2026-12-11) jest ich 8 — oczekiwanie poprawione; reszta testu (także karta) zaliczona.
- `MainViewModel` (wszystkie pliki): 2634 wiersze (przed krokiem 3977); model karty z szkicami — 1472 wiersze.

## 13. Rozliczenie długu z §10 (2026-12-12)

Polecenie właściciela 2026-12-12: „zrób wszystkie punkty ze stabilizacji 3 — do końca. Rób commity i pushe.” Zasada
etapu bez zmian: bez zmian działania, reguł i wyglądu (wyjątek opisany przy walutach niżej).

### §13.1 Lista importów rejestru VAT poza API — ZREALIZOWANO

- `VatRegisterEndpoints.ImportItems` przeniesione do `Core.Infrastructure/Imports/VatRegisterImportList.Items` (jak
  importery, §5.1). Stan kolejki GUS w pamięci API widać przez interfejs `IVatRegisterGusState` (`IsRunning`,
  `StopReason`), który implementuje `VatRegisterGusQueue`; kolejka i usługa `VatRegisterGusWorker` zostają w API.
  W `Api/Endpoints` nie ma już kodu importerów.

### §13.2 Jeden wykonawca audytu i identyfikator instalacji w endpointach — ZREALIZOWANO

- `EndpointResults.InstallationIssuer(system, ct)` — jedno zapytanie o identyfikator instalacji (przestrzeń
  identyfikatorów aktorów, AGENTS.md §3 pkt 9) zamiast ponad 20 kopii w endpointach; brak wiersza daje `Guid.Empty`
  i endpoint odmawia zapisu jak dotąd.
- `EndpointResults.AuditActor(http, system)` (rekord `AuditActor`: użytkownik, instalacja, nazwa, korelacja żądania)
  i `NoAuditActor()` (503 `audit_identity_unavailable`) zastąpiły cztery własne funkcje „aktor”: deklaracje,
  ewidencja VAT, słowniki kartoteki kontrahentów i waluty. Typy aktorów usług (`DeclarationActor`, `VatEntryActor`,
  `CurrencyActor`) bez zmian.
- **Jedyna zmiana działania:** w walutach brak wiersza instalacji dawał dotąd wyjątek `SingleAsync` (500); teraz,
  jak w pozostałych endpointach, 503 `currency_actor` „Brak trwałej identyfikacji wykonawcy.”. Bez zmian zostały
  dwa odczyty `SingleAsync` w `TableViewEndpoints` i jeden w `VerificationEndpoints` (identyfikator potrzebny do
  odczytu, nie do audytu zapisu — brak instalacji jest tam błędem konfiguracji).
- Pełny przebieg SQL wykrył w pierwszej wersji tej zmiany nieskończone wywołanie (przepełnienie stosu) — poprawione
  przed commitem; przebieg po poprawce — 184 / 184 (§13.7).

### §13.3 Błędy zabezpieczenia sekretu w FakturaXL — ZREALIZOWANO

- `SecretErrors.IsProtectionUnavailable` (lista `IsUnreadable` oraz `SecurityException` — pierścień kluczy w
  niedozwolonym miejscu) zastąpiła własną listę wyjątków w `FakturaXlEndpoints`. Ostatnia kopia listy błędów kluczy
  w API (§6.2) usunięta.

### §13.4 Skrypty Personal bez nazwy hosta właściciela — ZREALIZOWANO

- `tools/personal/Verify-PersonalLifecycle.ps1` i `tools/release/Test-PersonalRelease.ps1` nie zawierają nazwy
  komputera właściciela: adres zdrowia Network do sprawdzenia, że Personal go nie zmienia, podaje opcjonalna zmienna
  `VATOWIEC_NETWORK_HEALTH_URL`; `https://localhost:7243/health` sprawdzany zawsze. Testów Personal nie uruchamiano
  (prace Personal wstrzymane); oba skrypty parsują się bez błędów.

### §13.5 Ustawienia czytnika XML — ZREALIZOWANO (strażnik zamiast wspólnej fabryki)

- Ustawienia zostają przy parserach (§3.4: różne opcje), a wymóg AGENTS.md pilnuje test
  `XmlReaderSettingsGuardTests`: każde `new XmlReaderSettings { … }` w `src` musi mieć
  `DtdProcessing = DtdProcessing.Prohibit` i `XmlResolver = null`; ustawienia tworzone inaczej niż inicjatorem są
  odrzucane (test by ich nie sprawdził). Dziś 14 miejsc, wszystkie zgodne.

### §13.6 Punkty zostawione świadomie — z uzasadnieniem

Decyzja właściciela 2026-12-12: `ChangedAll`, `UserManager` bez tokenu anulowania i historia Git zostają, jak opisano
niżej („pozostałe 3 pkt. akceptuję”); nazwę tabeli idempotencji zmieniono (§13.8).


- ~~**Rdzeń karty kontrahenta w `MainViewModel`**~~ — wydzielony 2026-12-12 na polecenie właściciela (§12, krok 10).
- **`ChangedAll` (§4.3)** — każdy wydzielony model ma własne powiadomienia; okno nadal odświeża wszystko jednym
  zdarzeniem `MainViewModel`, a ono odświeża modele ekranów (`Refresh`, od kroku 10 także kartę). Po wydzieleniu
  karty precyzyjne powiadomienia są możliwe model po modelu, ale to zmiana działania okna (każde pominięte
  powiadomienie to niewidoczny błąd), nie refaktoryzacja — zostaje do osobnego zadania z testami natywnymi ekranów.
- ~~**Nazwa tabeli `core.ContractorCreateOperations`**~~ — zmieniona 2026-12-12 na polecenie właściciela (§13.8).
- **`UserManager` bez tokenu anulowania** — ograniczenie ASP.NET Identity (metody `UserManager` nie przyjmują
  `CancellationToken`); zapytania własne obok niego przyjmują token (§5.4). Nie do zmiany po stronie VATowca.
- **Historia Git z dawnymi danymi** — obecne pliki ich nie zawierają (§7.1); przepisanie historii opublikowanego
  repozytorium jest wykluczone (zasada: bez przepisywania historii i wymuszonego wypychania).

### §13.7 Wyniki (2026-12-12)

| Sprawdzenie | Wynik |
|---|---|
| Build Debug całego rozwiązania | 0 błędów, 0 ostrzeżeń |
| Testy bez SQL (`FullyQualifiedName!~Personal`) | **958 / 0 / 199 (1157)** — zaliczone / niezaliczone / pominięte (pominięte: SQL i natywne okna) |
| Pełny przebieg SQL (`DatabaseTools test`) po zmianach serwera (§13.1–§13.3) | **184 / 184, 0 pominiętych** |
| Natywny test finansów karty (`VATOWIEC_REAL_UI=1`) | zaliczony |
| `dotnet format --verify-no-changes`, `git diff --check` | czysto |
| `MainViewModel` (wszystkie pliki) | 3977 wierszy (przed etapem 5647) |

Nie sprawdzono wzrokowo w uruchomionym programie — wiązania okna sprawdzają testy natywne kroków 2–9.

Po kroku 10 (rdzeń karty kontrahenta, zmiana wyłącznie w kliencie):

| Sprawdzenie | Wynik |
|---|---|
| Build Debug całego rozwiązania | 0 błędów, 0 ostrzeżeń |
| Testy bez SQL (`FullyQualifiedName!~Personal`) | **958 / 0 / 200 (1158)** — doszedł jeden test natywny (pomijany bez `VATOWIEC_REAL_UI`) |
| Natywne testy okna (`VATOWIEC_REAL_UI=1`, każdy osobno, 12) | zaliczone; `Network_NativeMouseResize…` (mysz, zależny od czasu) nie przeszedł przy pierwszym uruchomieniu, przy trzech kolejnych zaliczony |
| Pełny przebieg SQL | nie uruchamiano — zmiana nie dotyka serwera ani baz |
| `dotnet format --verify-no-changes`, `git diff --check` | czysto |
| `MainViewModel` (wszystkie pliki) | 2634 wiersze |

### §13.8 Nazwa tabeli idempotencji — ZREALIZOWANO (2026-12-12)

Polecenie właściciela: „Dokończ stabilizacja 3, zmień nazwę tabeli i pozostałe 3 pkt. akceptuję.”

- `core.ContractorCreateOperations` → **`core.IdempotentOperations`** (encja `IdempotentOperation`), opis i uzasadnienie
  w [ADR-078](adr/ADR-078-tabela-idempotencji-operacji.md). Kolumny, klucz, `OperationKind` i niezmienność bez zmian.
- Migracja firmy `IdempotentOperationsRename` — zmiana nazw tabeli, klucza głównego, klucza obcego i indeksu
  (`sp_rename`) w jednej transakcji; wygenerowane przez EF usunięcie i utworzenie tabeli zastąpione ręcznie, bo gubiłoby
  zapisane wyniki.
- Developerskie bazy firm z katalogu `Vatowiec_System` (APO, Company_A_Dev, Company_B_Dev, DSS_Polska, DSS_Serwis,
  Madline, Tenjin) zmigrowane po kopii `COPY_ONLY`; liczba wierszy przed i po — 8, 24, 0, 0, 0, 16, 2 — bez zmian.
  Bazy Personal (prace wstrzymane) nie były zmieniane — zmigruje je ich własna aktualizacja.
- Testy: skrypt migracji zawiera tylko zmianę nazw (`CompanyModelTests`), a na bazie testowej Down i Up migracji
  zachowują wiersze, klucze i indeks (`IdempotentOperationsRename_KeepsStoredResultsBothWays`, w transakcji wycofywanej).
- Pozostałe trzy punkty §13.6 zostają za akceptacją właściciela. Etap stabilizacyjny 3 jest zamknięty.

| Sprawdzenie | Wynik |
|---|---|
| Build Debug całego rozwiązania | 0 błędów, 0 ostrzeżeń |
| Testy bez SQL (`FullyQualifiedName!~Personal`) | **958 / 0 / 201 (1159)** |
| Pełny przebieg SQL (`DatabaseTools test`) | **185 / 185, 0 pominiętych** (pierwszy przebieg: nowy test sprawdzał brak tabeli przez `null` zamiast `DBNull` — poprawiony test, nie migracja) |
| `dotnet format --verify-no-changes`, `git diff --check` | czysto |
