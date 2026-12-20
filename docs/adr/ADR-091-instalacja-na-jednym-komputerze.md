# ADR-091: Instalacja pełnego VATowca na jednym komputerze

Status: **przyjęty** (polecenie właściciela 2026-12-20), wdrożony 2026-12-20 w wersji 0.1.4-preview.
Zmienia: ADR-037–041 (edycja „Personal”). Uzupełnia: ADR-044/045/073 (usługa Operations), ADR-090 (zgłaszanie błędów).

## 1. Polecenie

Właściciel: „chciałbym, żebyś przygotował instalkę, którą chciałbym już opublikować, żeby inni mogli wreszcie zobaczyć
program. Nadal to ma być wersja preview, jednostanowiskowa, z lokalnym silnikiem SQL localDB. […] Mi nie chodzi o to,
żeby równolegle prowadzić dwa projekty, tylko żeby była instalka, którą nawet Pani Krysia zainstaluje sobie na
komputerze, ale pełnego normalnego VATowca.” Instalatora nie podpisujemy certyfikatem firmowym właściciela.

## 2. Decyzja

1. **Jeden program.** Nie ma osobnej edycji z osobnym zakresem funkcji. Instalacja na jednym komputerze różni się od
   sieciowej tylko uruchomieniem: LocalDB zamiast SQL Server, Named Pipe zamiast HTTPS, procesy potomne zamiast usług.
   Nowa funkcja ma działać w obu; funkcja niedostępna w jednej z nich wymaga decyzji właściciela.
2. **Nazwa dla użytkownika: VATowiec.** „Personal” zostaje wyłącznie wewnętrznym identyfikatorem (`Vatowiec:Edition`,
   `--personal`, katalog danych, AppId, nazwy testów) — jego zmiana zerwałaby ciągłość danych wydań 0.1.x.
3. **Operations jako proces potomny API** (`Vatowiec.Operations.exe --personal-worker`): firmy, kopie, odtwarzanie,
   usuwanie, bazy plików, KSeF, kursy NBP, statusy i wysyłka JPK. Konfigurację dostaje pierwszym wierszem standardowego
   wejścia (nigdy w argumentach ani w pliku), a koniec wejścia — także po awarii API — kończy jego pracę. Po awarii
   uruchamia się ponownie z rosnącą przerwą. Rozdział kodu z ADR-044 zostaje: API nie referencjonuje Operations.
   Różnica świadoma: oba procesy działają na koncie tego samego użytkownika Windows, więc podział uprawnień SQL między
   API i Operations nie jest tu granicą bezpieczeństwa.
4. **Wiele firm.** Nazwy baz jak w ADR-045; rejestracja firmy wskazuje bazę, połączenie `Personal` prowadzi do prywatnej
   instancji. Pierwszą firmę można usunąć jak każdą inną.
5. **Aktualizacja danych przy starcie po nowszej wersji programu.** Wyjątek od zasady „zwykły start nie migruje”:
   na jednym komputerze nie ma administratora, który wykonałby migracje osobno. Kolejność: kopia **wszystkich** baz do
   `Backups\_aktualizacja\<data>` ze sprawdzeniem kopii → brakujące migracje System, firm i baz plików. Bez udanej kopii
   nie ma migracji. Baza z migracją nieznaną programowi (nowszą) zatrzymuje start bez zmian. API sieciowe nadal nie migruje.
6. **Tryb bez parametrów.** Program, który ma obok siebie `Server\Vatowiec.Api.exe`, uruchamia się lokalnie;
   `--network` otwiera okno połączenia z serwerem.

## 3. Instalator

- Dla jednego użytkownika Windows, bez uprawnień administratora; AppId i katalog jak w 0.1.x, więc nowsza wersja
  aktualizuje starszą. Dane są poza katalogiem programu; odinstalowanie ich nie usuwa.
- Zawiera klienta, API, Operations (każdy z .NET 10), generator PDF faktur KSeF (ADR-064) i JpkViewer 1.1.0 z wydania
  GitHub (plik niepodpisany, przypięty SHA-256).
- **LocalDB 2025 i biblioteki Visual C++ pobierane są od Microsoftu**, gdy ich brakuje; adresy i SHA-256 przypięte
  (`Vatowiec-Personal.iss`, kontrola w `Get-LocalDb2025.ps1`). `SqlLocalDB.msi` to plik, do którego prowadzi oficjalny
  instalator Express — sam ten instalator wymagałby dodatkowej zgody administratora i wyboru opcji po angielsku.
  Biblioteki Visual C++ (co najmniej 14.42) są potrzebne, bo silnik ich używa, a MSI ich nie zawiera.
- **Warunków LocalDB nie akceptujemy za użytkownika**: MSI działa z własnym oknem. Microsoft
  [potwierdza](https://learn.microsoft.com/en-us/sql/sql-server/sql-server-2025-known-issues?view=sql-server-ver17),
  że pokazuje ono przez pomyłkę warunki wersji przedpremierowej (stan na 2026-12-20); instalator o tym mówi. MSI nie rozpowszechniamy.
- Bez podpisu Authenticode, więc SmartScreen może ostrzegać. Adres usługi zgłoszeń jest wkompilowany (ADR-090).

## 4. Ustawienia początkowe

Jak w ADR-041. Bramka JPK i GUS zaczynają w trybie testowym — deklaracje trafią do MF dopiero po świadomym włączeniu
trybu produkcyjnego. Aktualizacja z 0.1.1 nie nadaje nowych praw istniejącym kontom (np. „Wysyłka deklaracji”):
nadaje je administrator w Użytkownikach.

## 5. Czego nie obejmuje

Instalatora sieciowego, pracy offline przy pierwszej instalacji bez LocalDB, przenoszenia danych między komputerami
i kontami Windows (klucze DPAPI), automatycznych aktualizacji programu, ARM64.

## 6. Stan i sprawdzenie (2026-12-20)

Wdrożone w całości i opublikowane jako [v0.1.4-preview](https://github.com/ebabaj/Vatowiec/releases/tag/v0.1.4-preview)
(z commita `bfa5d21`). Sprawdzono na Windows 11 z zainstalowanym LocalDB 2025:

- `tools/release/Test-PersonalRelease.ps1` — prawdziwe instalatory z osobnym AppId i katalogiem danych: instalacja 0.1.1,
  aktualizacja plików do 0.1.4, kreator, logowanie, otwarcie firmy, brak otwartych portów, ponowna instalacja przy otwartym programie,
  odinstalowanie z zachowaniem danych, kluczy i baz;
- testy Personal na prywatnych instancjach LocalDB: pierwsze uruchomienie, aktualizacja baz z kopią, druga firma,
  kopia, odtworzenie, usunięcie, awaria procesu Operations;
- testy operacji firm na SQL Server (tworzenie, kopie, odtwarzanie, usuwanie, baza plików).

**Nie sprawdzono:** instalacji na czystym Windows, a więc pobrania i instalacji LocalDB oraz bibliotek Visual C++ przez
instalator (na komputerze deweloperskim są już zainstalowane; sprawdzono tylko adresy, podpisy Microsoft i SHA-256),
ostrzeżenia SmartScreen po pobraniu z internetu oraz pracy na koncie Windows bez uprawnień administratora.
