# ADR-091: Instalacja pełnego VATowca na jednym komputerze

Status: **przyjęty** (polecenie właściciela 2026-12-20), wdrożony 2026-12-20 w wersji 0.1.4-preview.
Zmiana §7 (.NET z Microsoftu zamiast trzech własnych kopii), §8 (bez powtórzonych bibliotek) i §9 (biblioteki w `lib\`):
polecenia właściciela 2026-12-21, wdrażane w 0.1.5-preview.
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
6. **Tryb bez parametrów.** Program, który ma obok siebie `Server\Vatowiec.Api.exe` (biblioteki od 0.1.5 w `lib\`, §9), uruchamia się lokalnie;
   `--network` otwiera okno połączenia z serwerem.

## 3. Instalator

- Dla jednego użytkownika Windows, bez uprawnień administratora; AppId i katalog jak w 0.1.x, więc nowsza wersja
  aktualizuje starszą. Dane są poza katalogiem programu; odinstalowanie ich nie usuwa.
- Zawiera klienta, API, Operations, generator PDF faktur KSeF (ADR-064) i JpkViewer 1.1.0 z wydania
  GitHub (plik niepodpisany, przypięty SHA-256). Do 0.1.4 każdy z trzech programów miał własną kopię .NET 10;
  od 0.1.5 korzystają z .NET zainstalowanego w systemie (§7) i wspólnych bibliotek w `lib\` (§8, §9).
- **LocalDB 2025 i biblioteki Visual C++ pobierane są od Microsoftu**, gdy ich brakuje; adresy i SHA-256 przypięte
  (`Vatowiec-Personal.iss`, kontrola w `Get-InstallerDependencies.ps1`, do 0.1.4 `Get-LocalDb2025.ps1`). `SqlLocalDB.msi` to plik, do którego prowadzi oficjalny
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

## 7. Środowisko .NET z Microsoftu (0.1.5)

**Pytanie właściciela (2026-12-21):** dlaczego `System.Private.CoreLib.dll` jest w katalogu programu trzy razy (obok okna
programu, w `Server` i w `Operations`) i czy .NET nie mógłby być instalowany od Microsoftu, jako wymaganie środowiska.
Polecenie: „Przygotuj propozycję w ADR-091 i wdrażaj w 0.1.5”.

**Przyczyna.** Do 0.1.4 każdy z trzech programów był publikowany jako samodzielny (`--self-contained true`), więc miał
własną, pełną kopię .NET 10 — razem ok. 290 MB z 488 MB katalogu programu. Samego `System.Private.CoreLib.dll` nie da się
wydzielić: to rdzeń środowiska, ładowany wyłącznie obok `coreclr.dll` tej samej wersji.

**Rozważone warianty.**

| Wariant | Za | Przeciw |
|---|---|---|
| A. Jedna wspólna kopia .NET w katalogu programu (`dotnet\`, ustawienie `AppHostRelativeDotNet`) | bez zgody administratora i internetu; wersję .NET wybieramy my | poprawki bezpieczeństwa .NET tylko z nowym wydaniem VATowca; nadal ok. 100 MB .NET w instalatorze |
| **B. .NET zainstalowany w systemie, pobierany od Microsoftu (wybrany)** | instalator i katalog programu dużo mniejsze; poprawki bezpieczeństwa .NET dostarcza Microsoft Update, niezależnie od wydań VATowca; ten sam schemat co LocalDB i Visual C++ | instalacja .NET wymaga zgody administratora (UAC) i internetu; dokładną poprawkę .NET wybiera system (zawsze najnowsza 10.0.x) |

Wariant B wybrany, bo właściciel o niego zapytał, a instalator i tak pobiera od Microsoftu LocalDB i biblioteki Visual C++
(też z UAC i internetem) — .NET dochodzi do tej samej strony.

**Decyzja.**

1. Trzy programy publikowane są jako zależne od .NET w systemie (`--self-contained false`) z
   `AppHostDotNetSearch=Global`: szukają .NET **wyłącznie** w miejscu zarejestrowanym w Windows
   (`HKLM\SOFTWARE\WOW6432Node\dotnet\Setup\InstalledVersions\x64\InstallLocation`, inaczej `Program Files\dotnet`),
   nigdy obok siebie ani przez `DOTNET_ROOT`. Pozostałości starych wydań w katalogu programu nie mogą więc zostać użyte.
2. Wymagane są **.NET Runtime 10.0** (wszystkie trzy programy) i **ASP.NET Core Runtime 10.0** (API i Operations) — nic
   więcej (np. Windows Desktop Runtime nie jest potrzebny, okno to Avalonia). Skrypt wydania odrzuca publikację, która
   zawiera pliki .NET albo wymaga innego składnika lub innej wersji.
3. Instalator na stronie **„Składniki Microsoftu”** (dawniej „Baza danych programu”) sprawdza w tym samym miejscu, co programy,
   obecność obu składników w wersji **co najmniej `DotNetVersion`** (dziś 10.0.16, wydanie z poprawkami bezpieczeństwa
   z 2026-12-08). Gdy brakuje, pobiera oficjalne instalatory Microsoftu (`builds.dotnet.microsoft.com`, adresy i SHA-256
   przypięte w `Vatowiec-Personal.iss`; SHA-512 z `releases.json` MF i podpis „O=Microsoft Corporation” sprawdza
   `Get-InstallerDependencies.ps1` przy budowaniu) i uruchamia je z `/install /passive /norestart` — najpierw .NET
   Runtime, bo instalator ASP.NET Core go nie zawiera. O powodzeniu decyduje obecność plików, nie kod wyjścia.
4. Warunki .NET: Microsoft udostępnia .NET na Windows na licencji MIT (część plików — „.NET Library License”) bez
   osobnego okna akceptacji; strona instalatora mówi, że .NET instaluje się na warunkach licencyjnych Microsoftu. Do 0.1.4
   te same pliki rozpowszechnialiśmy sami. Zasada „warunków LocalDB nie akceptujemy za użytkownika” zostaje bez zmian.
5. Aktualizacja z wydań do 0.1.4 usuwa z katalogu programu stare pliki .NET (`*.dll` i `createdump.exe` w katalogu
   głównym — biblioteki programu instalują się zaraz ponownie; `Server` i `Operations` usuwane jak dotąd). Użytkownik
   z zainstalowanym już LocalDB zobaczy przy aktualizacji do 0.1.5 jeden raz stronę „Składniki Microsoftu” i UAC dla .NET.
6. Odinstalowanie nie usuwa .NET (jak LocalDB — mogą z niego korzystać inne programy).
7. Gdy .NET zniknie z systemu: okno programu pokazuje komunikat Microsoftu z odnośnikiem do pobrania; gdy brakuje tylko
   ASP.NET Core, część serwerowa kończy pracę kodem hosta `0x80008096` i okno VATowca prosi o ponowne uruchomienie
   instalatora (`PersonalBackend.ExitMessage`).
8. Nowa poprawka .NET do przypięcia: adresy i SHA-512 z
   `https://builds.dotnet.microsoft.com/dotnet/release-metadata/10.0/releases.json`, zmiana `DotNetVersion`, adresów
   i SHA-256 w `Vatowiec-Personal.iss` oraz w `Get-InstallerDependencies.ps1` razem. Programom wystarcza każda 10.0.x
   (biorą najnowszą zainstalowaną); minimum w instalatorze to poziom poprawek bezpieczeństwa, który przetestowaliśmy.
9. Klient sieciowy (`build-release.ps1`, `Vatowiec.iss`) zostaje bez zmian — z własnym .NET; jego zmiana wymaga osobnej
   decyzji.

**Stan i sprawdzenie (2026-12-21, przed publikacją 0.1.5).** Wydanie z wariantem B: katalog programu 488 MB → 200 MB
(1159 → 302 pliki), instalator 74,9 MB → 45,5 MB. `Test-PersonalRelease.ps1` (instalacja 0.1.1 → aktualizacja do 0.1.5,
kreator, logowanie, firma, ponowna instalacja przy otwartym programie, odinstalowanie) — 20/20; po aktualizacji z wydania
z własnym .NET nie został żaden plik spoza manifestu, a okno, API i Operations ładują `coreclr.dll` z
`Program Files\dotnet\shared\Microsoft.NETCore.App\10.0.16`. Na kopii Operations sprawdzono, że `hostfxr.dll` położony
obok programu jest pomijany, a brak wymaganego składnika daje kod `0x80008096`.
**Nie sprawdzono** (komputer deweloperski ma .NET 10.0.16): pobrania i instalacji .NET przez instalator na komputerze
bez .NET — sprawdzono tylko adresy, SHA-512/SHA-256 i podpisy plików Microsoftu.

## 8. Jeden katalog programu (0.1.5)

**Uwaga właściciela (2026-12-21)** po §7: `PhoneNumbers.dll` nadal leżał trzy razy — w katalogu programu, w `Server`
i w `Operations` („Słabo mi…”).

**Przyczyna.** Okno programu, API i Operations publikowane były do osobnych katalogów, więc wspólne biblioteki
(`PhoneNumbers.dll`, `Vatowiec.SharedContracts.dll`, `Vatowiec.Core.Infrastructure.dll`, EF Core, SqlClient — 28 plików,
30,5 MB) leżały w dwóch albo trzech kopiach. Wszystkie te kopie były identyczne co do bajtu.

**Decyzja.**

1. Trzy programy leżą w **jednym katalogu** programu. Każdy ma własne `<program>.deps.json` i `<program>.runtimeconfig.json`
   i ładuje wyłącznie biblioteki wymienione w swoim `.deps.json`, więc wspólny katalog nie zmienia tego, co który program
   wczytuje.
2. Skrypt wydania publikuje każdy program do katalogu roboczego (`stage`), a potem łączy je w jeden. **Plik o tej samej
   ścieżce w dwóch programach musi być identyczny co do bajtu** — inny (np. inna wersja biblioteki w oknie programu i w API)
   zatrzymuje wydanie z nazwą pliku. Wersji nie wybieramy po cichu; rozbieżność usuwa się w odwołaniach do pakietów
   (`Directory.Packages.props`).
3. Licencje — w jednym katalogu `licenses` z jednym `DEPENDENCIES.md` dla wszystkich pakietów. (Pierwsza wersja tego
   punktu kładła też trzy pliki `.exe` obok siebie w katalogu programu; zastąpił to §9.)
4. Tłumaczenia komunikatów bibliotek (`SatelliteResourceLanguages`) — tylko polskie: wcześniej 13 katalogów językowych
   SqlClient (`ca`, `cs`, `de`…), których treści program i tak nie pokazuje użytkownikowi.
5. Aktualizacja ze starszych wydań usuwa podkatalogi `Server` i `Operations` (jak dotąd) oraz stare biblioteki katalogu
   głównego (§7 pkt 5).

**Stan i sprawdzenie (2026-12-21).** Katalog programu: 488 MB / 1159 plików (0.1.4) → 200 MB / 302 pliki (§7) →
**166 MB / 192 pliki**; w katalogu głównym 76 plików i katalogi `JpkViewer`, `ksef-pdf`, `licenses`, `pl`. Instalator
45,5 MB (kompresja już wcześniej zapisywała powtórzone pliki raz). Największa część to generator PDF faktur KSeF
(`ksef-pdf.exe`, 101 MB — Node.js z niezmienionym kodem MF, ADR-064). `Test-PersonalRelease.ps1` (aktualizacja z 0.1.1
z podkatalogami `Server`/`Operations`) — 20/20, bez plików spoza manifestu; testy Personal 18/18.

## 9. Biblioteki w podkatalogu `lib` (0.1.5)

**Polecenie właściciela (2026-12-21):** katalog programu ma wyglądać tak: `JpkViewer\`, `lib\`, `licenses\`, `Operations\`,
`Server\`, `CZYTAJ.txt`, `LICENSE` i plik programu; potem: „to [Vatowiec.Desktop.dll] niech zostanie, a wszystkie obce schować
do podkatalogu”.

**Rozważone.** Rozdzielenie „nasze biblioteki obok `.exe`, obce w `lib\`” wymagałoby własnego kodu wczytującego biblioteki
(także natywne: SkiaSharp, SqlClient SNI) — host .NET szuka bibliotek jednego programu w jednym katalogu, a ścieżki
z `.deps.json` dla bibliotek programu bierze tylko z nazwy pliku. Plik `.exe` (apphost) zapisuje natomiast ścieżkę
biblioteki głównej programu względem siebie — może to być `lib\…` albo `..\lib\…`. Wtedy katalogiem bibliotek programu
(`AppContext.BaseDirectory`) jest `lib\`, a .NET znajduje tam wszystko bez dodatkowego kodu. Wybrano ten wariant: wszystkie
biblioteki, także VATowca, i pliki `.json` są w `lib\`, a w katalogu programu zostaje tylko `Vatowiec.Desktop.exe`.

**Decyzja.**

1. Układ: `Vatowiec.Desktop.exe` → `lib\Vatowiec.Desktop.dll`, `Server\Vatowiec.Api.exe` → `..\lib\Vatowiec.Api.dll`,
   `Operations\Vatowiec.Operations.exe` → `..\lib\Vatowiec.Operations.dll`; w `lib\` biblioteki, `.deps.json`,
   `.runtimeconfig.json`, `pl\` i generator PDF faktur (`lib\ksef-pdf`, szukany względem bibliotek API); obok `.exe` —
   `JpkViewer\`, `licenses\`, `CZYTAJ.txt`, `LICENSE`.
2. Pliki `.exe` tworzy oficjalne zadanie SDK `CreateAppHost` (`tools/release/ProgramAppHost.proj`) — ten sam szablon co
   publikacja, ikona i opis wersji z biblioteki, podsystem okna albo konsoli, .NET wyłącznie z systemu (§7). SDK nie ma
   ustawienia ścieżki biblioteki głównej, dlatego nie zmieniamy plików `.exe` z publikacji, tylko tworzymy je od nowa.
3. Kod szuka plików widocznych dla użytkownika względem pliku `.exe`, nie bibliotek: okno programu — `ProgramDirectory`
   (część serwerowa `Server\`, `JpkViewer\`, `licenses\`), API — `..\Operations\` względem swojego `.exe`. W kompilacji
   deweloperskiej i w kliencie sieciowym oba katalogi są tym samym katalogiem.
4. Aktualizacja usuwa przed instalacją cały `lib\` oraz `*.dll`, `*.json` i `createdump.exe` z katalogu programu
   (pozostałości wydań do 0.1.4).

**Stan i sprawdzenie (2026-12-21).** Katalog programu: `CZYTAJ.txt, JpkViewer, lib, LICENSE, licenses, Operations, Server,
Vatowiec.Desktop.exe`; `Server\` i `Operations\` mają po jednym pliku `.exe`; razem 166 MB / 192 pliki. Ikona, opis wersji
i podsystem plików `.exe` jak w 0.1.4. `Test-PersonalRelease.ps1` — 24/24: aktualizacja z 0.1.1 bez plików spoza manifestu,
dokładny układ katalogu programu, każdy z trzech procesów wczytuje swoją bibliotekę z `lib\` i .NET z systemu; testy Personal
18/18. Nie uruchamiano w zainstalowanym programie wizualizacji PDF, JpkViewer i POMOC → Licencje (sprawdzono obecność plików
w miejscach, w których szuka ich kod).

**Sprawdzenie przed aktualizacją (2026-12-24):** `PersonalInstallation.Update` sprawdza historię migracji wszystkich baz, zanim
zrobi kopię i pierwszą zmianę. Baza firmy z nowszej wersji zatrzymuje aktualizację bez zmian w bazie programu.

## 10. Kopie zapasowe na jednym komputerze (2026-12-29)

**Polecenie właściciela (2026-12-29):** w instalacji na jednym komputerze nie używać określenia „Utwórz kopię na serwerze”, bo użytkownicy rozumieją je jako
wysłanie danych do chmury albo na serwer autora programu; w sieci zostają określenia „na serwerze”. Mechanizm tworzenia, sprawdzania i odtwarzania bez zmian.

**Decyzja.**

1. O trybie rozstrzyga `MainViewModel.LocalBackups` (katalog kopii): podaje go tylko okno instalacji na jednym komputerze, w sieci jest pusty. Od niego zależą
   teksty ekranów „Kopie zapasowe” i „Firmy”, komunikaty operacji (`CompanyOperationRow.Local`) i przyciski folderów.
2. Ekran kopii mówi, że kopia zostaje na komputerze i nie jest nigdzie wysyłana, oraz wymienia pliki kompletu: `NAZWA.bak`, `NAZWA.manifest.json`,
   `NAZWA_Pliki_ROK.bak`.
3. „Otwórz folder kopii” otwiera katalog tej firmy, rozpoznany po `companyId` w opisie kopii (użytkownik nie zna nazwy bazy); bez kopii — wspólny katalog.
   Okno tylko otwiera katalog. Pliki tworzy, sprawdza i usuwa wyłącznie usługa Operations.
4. „Odtwórz dane z kopii…” (administrator instalacji, w obu trybach) prowadzi do istniejącej sekcji „Odtwarzanie z kopii”, a „Wróć” z powrotem do kopii firmy.
   Przy niej są „Odśwież listę kopii” i — na jednym komputerze — „Otwórz folder na przeniesione kopie” (`_import`, ADR-044 krok 3).
5. Kopia przed aktualizacją programu (`_aktualizacja`) nie ma opisu i nie da się jej odtworzyć z ekranu; instrukcja o tym mówi.

**Sprawdzenie (2026-12-29).** Teksty obu trybów, folder firmy, przejście do odtwarzania i powrót — testy modelu i prawdziwego okna. Procedura z instrukcji
„na nowym komputerze” — `PersonalFullProgramTests.BackupMovedToAnotherComputerIsRestoredThere` na dwóch osobnych instalacjach LocalDB: komplet plików
z jednej wgrany do `_import` drugiej, odtworzona firma z bazą plików, usunięta firma tymczasowa.
