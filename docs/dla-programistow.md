# Dla programistów

Jak zbudować i uruchomić VATowca z kodu źródłowego. Zasady zmian: [CONTRIBUTING.md](../CONTRIBUTING.md) i [AGENTS.md](../AGENTS.md).
Wymagania produktu: [SPECYFIKACJA.md](../SPECYFIKACJA.md), decyzje architektoniczne: [adr/](adr/), kolejność prac:
[plan zastąpienia starego VATowca](plan-zastapienia-starego-vatowca.md), dotychczasowe prace: [historia-prac.md](historia-prac.md).
Do formalnego zamknięcia etapu M0 pozostaje próba dwóch operatorów na dwóch stanowiskach.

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
[instrukcja desktopu](desktop.md), [kartoteka i konflikt](contractors.md).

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
[instrukcja](database-per-company.md).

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
dotnet test Vatowiec.slnx -c Debug --no-build
dotnet format Vatowiec.slnx --verify-no-changes --no-restore
```

To ten sam zestaw, który wykonuje [CI](../.github/workflows/ci.yml); testy
LocalDB (instalacja na jednym komputerze) pomijają się same. Testy offline weryfikują rozłączne modele,
lokalny profil/FK, historie i SQL migracji, zgodność snapshotów, odmowę bez
wyboru bazy, izolację scope, politykę połączeń, filtry, kontrolę zapisu i host API.
Testy wymagające SQL, natywnego okna lub LocalDB są pomijane bez jawnych zmiennych
`VATOWIEC_*` ([lista w CONTRIBUTING.md](../CONTRIBUTING.md#testy)).

Przebieg z 2026-12-01: **660 zaliczonych, 0 błędów, 160 pominiętych** (pominięte są
m.in. testy SQL, które uruchamia runner). Pełny przebieg SQL:

```powershell
dotnet run --project tools/database/Vatowiec.DatabaseTools -c Debug --no-build -- test
```

Runner tworzy tymczasowe puste bazy `Vatowiec_System_Test` i `Vatowiec_Company_A_Test/B_Test`
dla testów niszczących, uruchamia wszystkie testy SQL bez pominięć, sprawdza sprzątanie
i usuwa bazy testowe. **Prawdziwe bazy developerskie (konta, firmy, dane demonstracyjne)
nie są czyszczone.** Wynik 2026-12-01: **154/154 testów SQL, 0 pominiętych**.
Raport TRX: TestResults. [Instrukcja testów](database-per-company.md#testy).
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
kontrakt HTTP: [logowanie](authentication.md).
