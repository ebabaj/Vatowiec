# ADR-090 — Zgłaszanie błędów z programu do GitHub Issues

Status: **PRZYJĘTY** przez właściciela 2026-12-20, ze zmianami (§15). Kroki 1–3 wdrożone 2026-12-20 (§18).
Krok 4 (usługa i wysyłanie): **usługa działa na produkcji od 2026-12-20** (§18.2), wydania programu z jej adresem jeszcze nie ma. Krok 5 (zrzuty ekranu) czeka na osobną decyzję.  
Wymagania: SPECYFIKACJA §11.1 (bezpieczeństwo), §11.4 (brak telemetrii bez zgody).  
Powiązane: [ADR-016](ADR-016-desktop-logowanie-i-kontekst-firmy.md) i [ADR-047](ADR-047-certyfikat-serwera-w-sieci-prywatnej.md) (połączenia klienta),
[ADR-046](ADR-046-warstwa-aplikacyjna-i-splata-dlugu.md) (obsługa błędów interfejsu), [ADR-056](ADR-056-tytul-menu-pulpit-i-wersja.md) (menu POMOC, numer wersji),
[SECURITY.md](../../SECURITY.md).

## 1. Potrzeba

Użytkownik ma zgłosić błąd wprost z programu, bez konta na GitHubie, tokenów i konfiguracji. Zgłoszenie trafia do Issues w `ebabaj/Vatowiec`.
Ma działać także wtedy, gdy serwer API VATowca nie odpowiada.

Repozytorium jest **publiczne**. Każde zgłoszenie od razu widzi cały internet, a obserwujący mogą dostać jego treść pocztą. Późniejsze usunięcie nie cofa
wycieku. Dlatego projekt zakłada, że dane poufne trzeba zatrzymać przed wysłaniem, a nie sprzątać po fakcie.

## 2. W skrócie

1. Program wysyła zgłoszenie do małej, osobnej usługi autora, a dopiero ona zakłada Issue jako GitHub App. Klucz do GitHuba jest tylko na serwerze tej usługi.
2. Program zbiera wyłącznie pola z zamkniętej listy. Treść wyjątku nigdy nie jest pobierana automatycznie.
3. Program zastępuje numery, adresy i sekrety oznaczeniami, np. `[numer]`. **Nie gwarantuje to pełnej anonimizacji**, dlatego użytkownik zatwierdza gotowy tekst.
4. Usługa odrzuca zgłoszenie, które różni się od zatwierdzonego podglądu albo w którym reguły nadal coś znajdują.
5. Ponowienie tego samego zgłoszenia zwraca istniejące Issue. Przy nieustalonym wyniku usługa **nigdy sama nie zakłada drugiego** (§9.2).
6. Program jest w C#, a usługa w PHP. Łączy je wersjonowany kontrakt JSON i wspólne dane testowe ([contracts/bug-reports/v1](../../contracts/bug-reports/v1/README.md)).
7. Zrzuty ekranu nie trafiają do GitHuba. W pierwszym wydaniu ich nie ma (§8).

## 3. Stan przed wdrożeniem

| Obszar | Co jest | Czego brakuje |
| --- | --- | --- |
| Menu POMOC | „O programie”, „Licencje” (`HelpDialogs`, `HelpInfo`) | Menu jest ukryte przed zalogowaniem, więc przy niedziałającym serwerze nie da się do niego dojść |
| Błędy interfejsu | Jedno miejsce: `UiActions.Run` i `UnhandledUiException` → `MainViewModel.ReportUnexpectedError` | Wyjątek jest pokazywany i zapominany, zostaje tylko nazwa typu |
| Błędy API | `ApiException` z kodem HTTP i kodem błędu | Brak identyfikatora korelacji i nazwy operacji |
| Korelacja | Audyt zapisuje `HttpContext.TraceIdentifier` | Odpowiedź API go nie podaje |
| Wersja serwera | `GET /api/v1/about` | Wymaga zalogowania i nie podaje commita |
| Commit | Jest w `InformationalVersion` zwykłej kompilacji | `ProductVersionInfo` go odcina, a skrypty wydania wyłączają (`IncludeSourceRevisionInInformationalVersion=false`) |
| Numery wierszy w stosie | Są w Debug | Wydania powstają bez symboli (`DebugType=None`) |
| Połączenia klienta | Tylko z API VATowca | Zgłoszenie to pierwszy przypadek połączenia klienta z internetem |
| Etykiety GitHub | `bug` istnieje | `reported-from-app` trzeba założyć |

Dwie istniejące zasady wyznaczają granice projektu. Treść wyjątku może zawierać dane z formularza (komentarz w `UiActions`), a komunikaty celowo wskazują
fakturę jej numerem (AGENTS.md, pobieranie z FakturaXL). Komunikatu błędu nie można więc uznać za bezpieczny.

## 4. Warianty

### 4.1. Droga zgłoszenia

| Wariant | Ocena |
| --- | --- |
| **A. Osobna usługa autora + GitHub App** | **Zalecany.** Spełnia wszystkie wymagania. Koszt: autor utrzymuje jeden publiczny serwer |
| B. Otwarcie strony „New issue” z wypełnioną treścią | Wymaga konta na GitHubie. Odrzucony |
| C. Pośrednictwo serwera API danej instalacji | Nie działa, gdy API nie działa, a klucz musiałby być w każdej instalacji. Odrzucony |
| D. Zewnętrzna usługa zbierania błędów (np. Sentry) | Zbiera dane automatycznie i oddaje je stronie trzeciej. Odrzucony |

### 4.2. Technologia usługi

| Wariant | Ocena |
| --- | --- |
| A. ASP.NET Core (.NET 10) na serwerze autora | Ta sama biblioteka reguł co w programie, ale wymaga osobnego VPS-a. Odrzucony przez właściciela 2026-12-20 |
| B. Funkcja w chmurze (Cloudflare Workers, Azure Functions) | Reguły w drugim języku i dodatkowy magazyn stanu. Odrzucony |
| **C. PHP 8.3 na posiadanym hostingu współdzielonym** | **Wybrany przez właściciela.** Bez nowego serwera. Cena: dwie implementacje kontraktu, pilnowane wspólnymi danymi testowymi |

### 4.3. Dostęp do GitHuba

| Wariant | Ocena |
| --- | --- |
| **A. GitHub App z prawem Issues: write, tylko to repozytorium** | **Zalecany.** Token żyje godzinę i można go zawęzić do repozytorium i prawa. Autorem Issue jest bot |
| B. Osobisty token właściciela | Długożyjący, a zgłoszenia wyglądałyby jak napisane przez właściciela. Odrzucony |

## 5. Budowa

```text
VATowiec Desktop ──HTTPS──► Cloudflare ──► services.tenjin.eu (PHP) ──HTTPS──► api.github.com ──► Issue
      │                                        │
      │ (gdy API działa)                       └─ SQLite: identyfikator, skrót, stan, numer Issue, limity
      ▼
API VATowca: wersja, commit, opis błędu serwera
```

| Część | Miejsce |
| --- | --- |
| Kontrakt: schemat, reguły, opis algorytmu, dane testowe | `contracts/bug-reports/v1` w tym repozytorium |
| Implementacja C#: anonimizacja, sprawdzenie schematu, budowa treści | `src/SharedContracts/BugReports` (reguły i schemat wbudowane w zestaw) |
| Bezpieczny stos i opis błędu serwera | `src/SharedContracts/Diagnostics`, `src/Server/Api/Hosting/ApiDiagnostics.cs` |
| Formularz | `src/Desktop/BugReportWindow.axaml`, `BugReportViewModel` |
| Usługa | Osobne, wyłącznie lokalne repozytorium `Vatowiec.Services`, całkowicie niezależne od instalacji VATowca i jego baz |

**Dlaczego reguły są danymi.** Wzorce i limity są w plikach JSON, a nie w kodzie. Obie strony czytają te same pliki i przechodzą te same przypadki, więc podgląd i Issue mają
identyczną treść. `Vatowiec.Services` trzyma niezmienioną kopię katalogu kontraktu i zapisuje commit, z którego pochodzi. Wydana wersja się nie zmienia. Zmiana wyniku to `v2`.

**Wyjątek od zasady połączeń klienta.** Desktop łączy się z usługą bezpośrednio, bo zgłoszenie ma działać bez API. Używa osobnego `HttpClient` (`BugReportSender`): bez cookie,
przekierowań i kotwicy CA instalacji, ze standardową walidacją certyfikatu. Połączenie powstaje dopiero po naciśnięciu „Wyślij zgłoszenie”. Otwarcie formularza i podgląd nie łączą się
z internetem.

**Adres usługi:** `https://services.tenjin.eu/api/v1/reports`, zapisany przy kompilacji (właściwość `VatowiecBugReportUrl`, w skrypcie wydania `-BugReportUrl`).
Bez adresu, np. w cudzej kompilacji albo przed uruchomieniem usługi, formularz ma tylko „Kopiuj zgłoszenie”.

## 6. Formularz

### 6.1. Skąd się otwiera

- POMOC → „Zgłoś błąd”.
- Przycisk „Zgłoś błąd” na ekranie logowania, bo menu jest wtedy ukryte.
- Przycisk „Zgłoś błąd” przy komunikacie na dole okna, z kontekstem tego błędu. Pojawia się tylko przy błędach, które mogą być winą programu: nieoczekiwany
  wyjątek, odpowiedź API 5xx albo nieczytelna odpowiedź. Nie ma go przy walidacji, braku praw, konflikcie zapisu ani braku połączenia.

Program pamięta tylko ostatni błąd, w pamięci, do następnego komunikatu. Niczego nie zapisuje na dysku.

### 6.2. Zawartość

| Element | Zasada |
| --- | --- |
| Tytuł | Wymagany, do 120 znaków |
| Opis problemu | Wymagany, do 4000 znaków |
| Kroki prowadzące do błędu | Do 4000 znaków |
| Oczekiwane działanie | Do 2000 znaków |
| „Dołącz informacje diagnostyczne” | Domyślnie zaznaczone, z listą pól i wartości |
| „Dołącz treść komunikatu” | Domyślnie **niezaznaczone**. Treść jest pokazana po anonimizacji i można ją poprawić |
| Podgląd | Dokładny tytuł i treść Issue, odświeżane podczas pisania |
| Zatwierdzenie | „Sprawdziłem(-am) podgląd i zgadzam się na publikację tej treści”. Każda zmiana publikowanej treści je kasuje. Bez niego nie działa ani kopiowanie, ani wysyłanie |
| Podejrzane fragmenty | Kwoty, numery dokumentów i formy prawne firm. Program je wymienia, zamienia je użytkownik jednym przyciskiem |
| Informacja | „Zgłoszenie będzie publiczne. Każdy zobaczy je w internecie i nie da się go w pełni wycofać.” |
| Luka bezpieczeństwa | Informacja, żeby jej tu nie zgłaszać, z odsyłaczem do prywatnego zgłoszenia (SECURITY.md) |

Operacje: „Zamień podejrzane fragmenty”, „Wyślij zgłoszenie” (tylko z adresem usługi), „Kopiuj zgłoszenie”, „Zamknij”, a po nieustalonym wyniku „Sprawdź ponownie” i „Wyślij jako nowe…”. Po sukcesie program pokazuje numer i klikalny adres Issue. Okno to osobny model widoku z jawnymi
zależnościami (`BugReportViewModel`), nie część `MainViewModel`.

### 6.3. Gdy się nie uda

| Sytuacja | Co widzi użytkownik |
| --- | --- |
| Brak internetu albo usługi | „Nie wysłano”. Treść zostaje w formularzu, można wysłać ponownie albo skopiować |
| Zerwane połączenie z usługą, odpowiedź spoza kontraktu, nieustalony wynik po stronie GitHuba | „Wynik nieustalony: zgłoszenie mogło powstać”. Treść jest zablokowana. „Sprawdź ponownie” wysyła to samo zgłoszenie i nie utworzy drugiego, „Wyślij jako nowe…” wymaga świadomej decyzji (§9.2) |
| Przekroczony limit | Czas, po którym można spróbować ponownie |
| Dane poufne wykryte przez usługę | Pole i rodzaj danych do poprawienia |
| Program za stary dla usługi | Prośba o aktualizację, „Kopiuj zgłoszenie” działa |

Zgłoszenia nie ponawiają się same w tle.

## 7. Dane i prywatność

### 7.1. Pola diagnostyczne

Zbieramy tylko te pola. Każde ma własny typ, dopuszczalny wzór i limit długości. Wartość niezgodna ze wzorem jest pomijana.

| Pole | Źródło | Dlaczego bezpieczne |
| --- | --- | --- |
| Wersja programu, commit, rodzaj kompilacji | Zestaw Desktop | Dane wydania |
| Wersja serwera i commit | `/about`, a bez połączenia ostatnia znana z tej sesji, z takim opisem | Dane wydania |
| Numer schematu, ostatnia migracja bazy systemowej i firmy | `/about` | Nazwy migracji są stałe w kodzie |
| System, architektura, wersja .NET | `RuntimeInformation` | Bez nazwy komputera i użytkownika |
| Miejsce w programie | Droga w menu, ekran i zakładka po polsku (`ReportPlaces`) | Stałe nazwy z programu, bez tytułu otwartego rekordu. Wzór nie dopuszcza cyfr |
| Otwarcie formularza | Menu POMOC, ekran logowania albo przycisk przy komunikacie | Lista trzech wartości |
| Nazwa techniczna ekranu | Klucz ekranu | Tylko w danych dla narzędzi |
| Operacja | Wzorzec trasy API, np. `POST …/companies/{companyId}/kpir` | Wzorzec z kodu serwera, bez wartości |
| Kod błędu | `ApiException.Code`, status HTTP, typ wyjątku, numer błędu SQL | Stałe z kodu, wzór `[a-z0-9_]` |
| Stos wywołań | Nazwy typów i metod, plik i wiersz | Nazwy z kodu. **Bez treści wyjątku** i bez ścieżek komputera |
| Identyfikator korelacji | Nagłówek odpowiedzi API | Losowy, przydatny tylko z dziennikiem tej instalacji |
| Czas | UTC | — |

Nie zbieramy: nazwy i identyfikatora firmy, loginu, nazwy komputera, adresu API, parametrów żądań, treści SQL, dzienników i danych z ekranu.

### 7.2. Treść komunikatu błędu

Kod błędu i stos zwykle wystarczają do znalezienia miejsca w kodzie. Treść komunikatu może zawierać nazwę kontrahenta albo numer faktury, a nazwy własnej nie
rozpozna żaden wzorzec. Dlatego dołącza ją świadomie użytkownik, osobnym zaznaczeniem. To odstępstwo od punktu „treść błędu zbierana automatycznie” w poleceniu,
wynikające z zasady, że ochrona danych ma pierwszeństwo.

### 7.3. Anonimizacja tekstu użytkownika

**Zawsze zastępowane, bez możliwości wyłączenia** (dokładne wzorce: `rules.json`):

- ciąg co najmniej 9 cyfr, także z odstępami i myślnikami: NIP, PESEL, REGON, rachunek, telefon → `[numer]`,
- numer KSeF, rachunek IBAN, numer VAT UE, adres e-mail, GUID,
- klucz prywatny, certyfikat, token, hasło w parze `nazwa=wartość`, connection string, długi losowy ciąg,
- adres IP, adres strony i ścieżka pliku,
- wartości znane programowi: nazwy firm z listy, login, użytkownik Windows, nazwa komputera, adres API. Porównanie odbywa się tylko na tym komputerze.

Wzorce nie liczą sum kontrolnych. Błędnie wpisany NIP też jest daną poufną, a osobna kontrola rachunku naruszałaby zasadę jednego walidatora (AGENTS.md).

**Oznaczane jako podejrzane:** kwoty z walutą, numery podobne do numeru dokumentu i formy prawne firm. Program je wymienia i proponuje zamianę.

**Czego to nie zapewni.** Programu nie wolno opisywać jako w pełni anonimizującego. Imienia, nazwiska ani nazwy kontrahenta wpisanych ręcznie nie rozpozna w każdym przypadku.
Ostatnim zabezpieczeniem jest człowiek, który zatwierdza gotowy tekst. Usługa sprawdza, że opublikuje dokładnie ten tekst, a nie że jest on wolny od danych poufnych.

### 7.4. RODO i dzienniki

W zgłoszeniu mogą się znaleźć dane osobowe mimo filtrów, a infrastruktura przetwarza adres IP. Autor będzie więc prawdopodobnie ich administratorem. Przed uruchomieniem usługi
potrzebna jest krótka informacja o prywatności pod adresem usługi i w formularzu oraz sposób zgłoszenia prośby o usunięcie. Konsultacja z prawnikiem jest dobrą praktyką, a nie warunkiem uruchomienia
(decyzja właściciela 2026-12-20). Treść, wymagania i źródła: `public_html/prywatnosc.html` i `docs/prywatnosc.md` w repozytorium usługi.

**Adres IP jest zapisywany poza kontrolą usługi.** Nie wolno obiecywać użytkownikowi, że go nie zapisujemy. Ustalenia z 2026-12-20:

| Miejsce | Co wiadomo | Co możemy ograniczyć |
| --- | --- | --- |
| Hosting (IQhost) | Logi serwerów WWW z adresami IP: nie dłużej niż 24 miesiące. Kopie zapasowe do 6 miesięcy, mogą więc zawierać dane już usunięte przez usługę. Od 1.12.2026 usługi świadczy IQHOST sp. z o.o., część starszych umów została przy IQGroup Adam Buhl | Umowa powierzenia w Panelu Klienta, nie powstaje sama. Do sprawdzenia w panelu: adres użytkownika czy pośrednika w logach i czy nie ma w nich treści |
| Cloudflare | Kończy TLS, więc widzi adres IP i treść. Przetwarza logi przez „ograniczony czas”, bez podanego okresu. Zdarzenia bezpieczeństwa z adresem IP na planie Free: próbka z 31 dni. Wyłączenia dla planu Free nie potwierdziliśmy | Treść nigdy w adresie ani w nagłówkach. Pominięcie Cloudflare dla tej nazwy usuwa pośrednika, ale i jego ochronę |
| Usługa (SQLite, własny dziennik) | Pełna kontrola | Adres IP tylko jako HMAC z kluczem zmienianym codziennie, usuwany najpóźniej po 48 godzinach. Dziennik bez treści i adresów |

Treść zgłoszenia idzie wyłącznie w ciele żądania POST. Dzienniki dostępu zwykle go nie zapisują, ale dla tego hostingu trzeba to sprawdzić podczas próby integracyjnej. Dotyczy to też dziennika błędów PHP:
usługa ma wyłączone `display_errors` i nie umieszcza treści w komunikatach błędów.

## 8. Zrzuty ekranu

Sprawdzone 2026-12-20:

- Dokumentacja REST GitHuba nie opisuje przesyłania załączników do Issue.
- GitHub CLI ma opcję `--attach`, ale używa adresu `uploads.github.com/user-attachments/assets`, którego w przejrzanej dokumentacji REST nie ma. Komentarz
  w kodzie CLI mówi, że adres przyjmuje tokeny tylko niektórych GitHub Apps. Nie opieramy na nim projektu.
- Załącznik w publicznym repozytorium jest dostępny bez logowania. Usunięcie odsyłacza z Issue nie musi usunąć pliku, a w sprawie usunięcia dokumentacja
  odsyła do pomocy GitHuba.

| Wariant | Ocena |
| --- | --- |
| A. Bez zrzutów | **Zalecany na pierwsze wydanie** |
| **B. Prywatny magazyn usługi, obraz widzi tylko autor** | **Zalecany na drugie wydanie** |
| C. Plik w repozytorium Git | Publiczny i trwały w historii, wymaga dodatkowego prawa Contents. Odrzucony |
| D. Publiczny adres obrazu na serwerze autora | Każdy mógłby umieścić tam dowolny obraz pod domeną autora. Odrzucony |

Zasady wariantu B:

- Zrzut obejmuje tylko okno VATowca, sprzed otwarcia formularza. Nigdy całego ekranu.
- Na początku zasłonięte są **wszystkie** pola i wiersze tabel. Użytkownik odsłania to, co potrzebne, i może zasłonić więcej.
- Wysyłany jest nowy, spłaszczony obraz PNG bez metadanych, do 2 MB. Pod zasłoną nie zostają żadne dane.
- Wymagane są dwa kroki: zaznaczenie opcji i zatwierdzenie gotowego obrazu.
- W Issue jest tylko informacja „zrzut dostępny dla autora”. Plik znika po 90 dniach. Autor pobiera go z serwera przez SSH, bez publicznej strony administracyjnej.

Do tego czasu formularz nie pokazuje opcji, która nic nie robi.

## 9. Usługa zgłoszeń

PHP 8.3, hosting współdzielony za Cloudflare (SSL Strict). Właściciel potwierdził 2026-12-20: cURL, OpenSSL, JSON, PDO SQLite, mbstring, sodium, SSH, HTTPS i odpowiedź
`api.github.com`. Rozszerzenia `intl` nie ma na liście i kontrakt go nie wymaga.

### 9.1. Kontrakt

`POST https://services.tenjin.eu/api/v1/reports`. Pola, limity i reguły: [contracts/bug-reports/v1](../../contracts/bug-reports/v1/README.md).

| Odpowiedź | Znaczenie |
| --- | --- |
| 201 / 200 | Utworzono / to zgłoszenie już istnieje. Numer i adres Issue |
| 202 | Wynik nieustalony. Ponowienie tylko sprawdza, niczego nie tworzy |
| 400 / 413 / 415 | Niepoprawne dane / ponad 64 KB / inny typ treści |
| 403 | Żądanie ominęło naszą strefę Cloudflare |
| 404 / 405 | Inny adres / inna metoda niż POST |
| 409 | Ten identyfikator ma inną treść albo treść różni się od zatwierdzonego podglądu. Nic nie opublikowano |
| 410 | Nieobsługiwana wersja kontraktu |
| 422 | Wykryto dane poufne: pole i rodzaj, bez wartości |
| 429 | Limit, z nagłówkiem `Retry-After` |
| 500 | Błąd usługi. Wynik nieznany, ponowienie jest bezpieczne |
| 503 | Usługa wstrzymana przez autora, zajęta innym zgłoszeniem albo GitHub na pewno nie przyjął zgłoszenia. Nic nie opublikowano |

Kody w treści odpowiedzi opisuje §5 kontraktu. Odpowiedź spoza tej tabeli, np. strona błędu pośrednika, to dla programu wynik nieznany. Nieznane pole oznacza odrzucenie żądania. Adres repozytorium i etykiety ustala wyłącznie konfiguracja usługi, nigdy żądanie.

### 9.2. Bez podwójnych zgłoszeń

Zasada: **tworzymy Issue tylko wtedy, gdy na pewno go nie ma.** Brak znacznika na liście nie jest takim dowodem, bo lista może być opóźniona, a Issue usunięte lub zmienione.

| Stan w SQLite | Kiedy powstaje | Co robi ponowienie z tym samym identyfikatorem |
| --- | --- | --- |
| `sending` | Zapisany w transakcji **przed** wywołaniem GitHuba | 202. Starszy niż 2 minuty oznacza przerwany proces i staje się `unknown` |
| `created` | GitHub potwierdził utworzenie | 200 z numerem Issue |
| `failed` | Niepowodzenie jest **pewne**: żądanie nie wyszło (DNS, połączenie, TLS) albo GitHub odpowiedział jednoznaczną odmową 4xx (bez 408) | Tworzy Issue |
| `unknown` | Przekroczony czas po wysłaniu żądania, zerwane połączenie, 3xx, 408, 5xx, nieczytelna odpowiedź, przerwany proces | Szuka znacznika, najwyżej co 30 s. Znaleziony → `created` i 200. Nieznaleziony → zostaje `unknown` i 202 |

Ze stanu `unknown` usługa **nigdy sama nie tworzy Issue**, bez względu na liczbę ponowień i upływ czasu. Wyjścia są dwa i oba wymagają człowieka:

1. Autor sprawdza repozytorium i skryptem przez SSH oznacza zgłoszenie jako utworzone (z numerem) albo nieutworzone.
2. Użytkownik wybiera „Wyślij jako nowe”. Program ostrzega o możliwym duplikacie, nadaje nowy identyfikator, a żądanie wskazuje poprzedni (`previousReportId`, poza treścią Issue). Podgląd trzeba zatwierdzić od nowa.
   Usługa najpierw jeszcze raz szuka poprzedniego.

Pozostałe zasady:

- Zmiana stanu na `sending` jest warunkową aktualizacją w transakcji SQLite (`BEGIN IMMEDIATE`). Z dwóch równoległych żądań tworzy tylko jedno.
- Znacznikiem jest ostatni wiersz treści Issue założonego przez naszą GitHub App. Taki sam tekst wpisany przez użytkownika się nie liczy.
- Identyfikator powstaje przy otwarciu formularza. Wysłany identyfikator jest na stałe związany ze skrótem treści. Zmieniona treść po pewnym niepowodzeniu dostaje nowy identyfikator.
- Ta sama treść (skrót bez identyfikatora) w ciągu 24 godzin zwraca istniejące Issue albo ten sam nieustalony stan.
- Utrata bazy SQLite oznacza utratę wiedzy o stanach. Wtedy usługa startuje wstrzymana, a autor decyduje o wznowieniu.

SQLite przechowuje identyfikator, skróty, stan, numer Issue, czas i liczniki limitów. Treści nie ma. Wpisy `created` i `failed` znikają po 90 dniach, `unknown` po rozstrzygnięciu.

### 9.3. Ochrona przed nadużyciami

Program jest publiczny, więc żaden ukryty w nim sekret nie potwierdzi, że żądanie pochodzi z VATowca. Projekt tego nie udaje. Usługa przyjmuje anonimowe żądania i ogranicza szkody:

| Zabezpieczenie | Wartość początkowa |
| --- | --- |
| Limit na adres IP (IPv6: na sieć /64) | 5 na godzinę, 10 na dobę |
| Limit wszystkich zgłoszeń | 20 na godzinę, 60 na dobę |
| Jedno tworzenie Issue naraz | Co najmniej 2 s przerwy |
| Wyłącznik autora | Plik poza `public_html`. Wstrzymuje przyjmowanie bez nowego wydania |
| Rozmiar i czas żądania | 64 KB, 15 s |

**Limity są w SQLite**, zliczane w tej samej transakcji co przyjęcie zgłoszenia. Pamięć procesu PHP się nie nadaje: proces kończy się po żądaniu, a kilka działa naraz.

**Cloudflare.**

- Adres klienta bierzemy z `CF-Connecting-IP` tylko wtedy, gdy wiadomo, że żądanie przeszło przez naszą strefę. Samo połączenie z adresu Cloudflare tego nie dowodzi, bo z tych adresów korzystają też inne strefy.
  Potrzebny jest tajny nagłówek dodawany regułą Cloudflare i sprawdzany przez PHP albo uwierzytelnienie źródła. Żądanie bez niego jest odrzucane, żeby nie dało się ominąć limitów.
- Bot Fight Mode i Browser Integrity Check mogą zablokować program, ale nie zakładamy tego z góry (decyzja właściciela 2026-12-20). Najpierw sprawdzamy obecną konfigurację strefy
  i zachowanie prawdziwego programu. Browser Integrity Check da się wyłączyć regułą dla samej usługi. Bot Fight Mode na planie Free działa na całą strefę, więc jego zmiana to osobna decyzja
  na podstawie Security Events. Procedura i warianty: `docs/cloudflare.md` w repozytorium usługi.
- Jedna darmowa reguła limitu (okres 10 s) służy jako wstępna zapora, nie zamiast limitów w SQLite.

Tekst użytkownika trafia do Issue w bloku kodu. Nie zadziałają w nim wzmianki `@nazwa`, odsyłacze, obrazki ani HTML, więc zgłoszenie nie powiadomi obcych osób
i nie umieści reklamy z odsyłaczem. Tytuł jest zwykłym tekstem; działanie wzmianki w tytule sprawdzi próba na repozytorium testowym.

Rozproszony atak może wyczerpać limit dobowy. Skutkiem jest wtedy „Kopiuj zgłoszenie”, a nie zalane repozytorium. Dalsze zabezpieczenia dodamy dopiero, gdy nadużycia wystąpią.

### 9.4. GitHub i sekrety

- GitHub App: prawo Issues: write (i wymagane Metadata: read), zainstalowana tylko w `ebabaj/Vatowiec`, bez webhooka.
- Usługa podpisuje JWT (RS256, do 10 minut) i pobiera token ważny godzinę, zawężony do repozytorium i prawa Issues. Token nie jest zapisywany na dysku.
- **Poza `public_html`:** klucz prywatny GitHub App, baza SQLite, konfiguracja, klucz HMAC, tajny nagłówek Cloudflare, dziennik, wyłącznik i kod PHP. W `public_html` jest tylko plik
  wejściowy. Prawa plików: wyłącznie konto hostingu. Wdrożenie kończy się próbą pobrania tych plików przez HTTPS.
- Na hostingu współdzielonym administrator hostingu ma dostęp do plików. Dlatego klucz daje tylko prawo Issues w jednym repozytorium i da się go szybko wymienić: nowy klucz w GitHubie,
  podmiana pliku, usunięcie starego.
- Limity GitHuba: do 80 żądań tworzących treść na minutę i 500 na godzinę. Własny limit jest dużo niższy. `Retry-After` i `x-ratelimit-reset` są przestrzegane.
- Dokumentacja mówi, że etykiety bez prawa zapisu są **po cichu pomijane**. Usługa sprawdza je w odpowiedzi i zapisuje brak w dzienniku dla autora.
- Dziennik usługi: identyfikator zgłoszenia, stan, kod HTTP, czas. Wpisy znikają po 90 dniach, jak wpisy w bazie (decyzja właściciela 2026-12-20).

## 10. Zmiany w istniejącym programie

1. **Commit i rodzaj kompilacji w wersji.** `ProductVersionInfo` podaje commit, a skrypty wydania przestały go wyłączać. Rodzaj (`VatowiecBuildKind`) to `release`, `release-modified`
   (wydanie ze zmianami poza repozytorium) albo `development`. W dwóch ostatnich commit może nie odpowiadać kodowi.
2. **Numery wierszy w wydaniach.** Własne projekty dostają symbole w pliku DLL (`DebugType=embedded`) ze ścieżkami względnymi (`PathMap`). Kod jest
   publiczny, więc niczego to nie ujawnia.
3. **Korelacja.** API zwraca nagłówki `X-Vatowiec-Correlation-Id` (ta sama wartość, którą zapisuje audyt), `X-Vatowiec-Operation` (wzorzec trasy) i, tylko zalogowanemu,
   `X-Vatowiec-Server-Version`. `ApiException` zachowuje dwa pierwsze.
4. **`/about`** podaje także commit serwera. Starszy serwer go nie poda i pole będzie miało wartość „niedostępny”.
5. **Błąd serwera.** `GET /api/v1/diagnostics/errors/{korelacja}` zwraca typ wyjątku, stos bez treści i wzorzec trasy. API trzyma ostatnie 200 błędów w pamięci,
   a dostęp ma tylko zalogowany użytkownik, którego żądanie się nie powiodło. Bez tego zgłoszenie błędu serwera wskazywałoby jedynie miejsce w kliencie.

Nie ma migracji baz ani nowych praw. `VatowiecSchema` się nie zmienia.

## 11. Budowa Issue i przyszła analiza AI

Etykiety: `bug`, `reported-from-app`. Tytuł: tekst użytkownika. Dokładny algorytm opisuje [README kontraktu](../../contracts/bug-reports/v1/README.md), a gotowe przykłady są
w `contracts/bug-reports/v1/reports`. Treść ma tabelę z wersjami i kodem błędu, części z tekstem w blokach kodu, stosy programu i serwera, jeden wiersz JSON dla narzędzi i na końcu znacznik
z identyfikatorem.

| Zastosowanie | Co je umożliwia |
| --- | --- |
| Duplikaty | `fingerprint`: skrót typu wyjątku, kodu błędu, trasy i pięciu pierwszych metod VATowca. Bez numerów wierszy, więc jest wspólny dla kolejnych wersji |
| Miejsce w kodzie | Plik i wiersz względem katalogu repozytorium |
| Właściwy kod | Pełny commit programu i serwera, osobno |
| Czy już naprawione | Commit zgłoszenia i `fingerprint` w zamkniętych Issues |
| Rozwiązanie tymczasowe | Stały kod błędu, ekran i operacja |

Nagłówki i nazwy pól JSON są kontraktem: dodajemy nowe, istniejących nie zmieniamy.

Przyszłe narzędzie AI musi traktować tekst użytkownika jako dane, nie polecenia. Każdy może wysłać zgłoszenie z treścią udającą instrukcję, dlatego takie
narzędzie nie powinno mieć prawa zapisu do kodu na podstawie samego zgłoszenia.

## 12. Zagrożenia

| Zagrożenie | Ograniczenie | Co zostaje |
| --- | --- | --- |
| Dane podatnika w publicznym Issue | Lista pól, anonimizacja po obu stronach, podgląd, ostrzeżenie | Nazwy wpisane ręcznie |
| Wyciek klucza GitHub App | Tylko na serwerze usługi, poza `public_html`, prawo Issues w jednym repozytorium | Do wymiany klucza obcy może tworzyć i zmieniać Issues |
| Zalanie zgłoszeniami | Limity, wyłącznik | Czasowa niedostępność wysyłki |
| Wstrzyknięcie Markdown lub wzmianek | Blok kodu dłuższy niż ciągi znaków `` ` `` w tekście | Obraźliwa treść jako zwykły tekst |
| Podwójne Issue | Stany w SQLite, brak automatycznego tworzenia po nieustalonym wyniku | Duplikat po świadomej decyzji użytkownika |
| Rozjazd reguł C# i PHP | Wspólne pliki reguł i danych testowych, skrót podglądu | Różnica kończy się odrzuceniem (409, 422), nie publikacją innej treści |
| Odczyt plików prywatnych przez WWW | Pliki poza `public_html`, próba po wdrożeniu | Dostęp administratora hostingu |
| Podmiana adresu usługi | HTTPS, adres w kompilacji, brak przekierowań | Zmodyfikowany program, poza kontrolą projektu |
| Usługa przestaje działać | „Kopiuj zgłoszenie” | Użytkownik musi przekazać tekst inną drogą |
| Publiczne zgłoszenie luki bezpieczeństwa | Informacja w formularzu | Użytkownik ją pominie |

Usunąć Issue z repozytorium konta osobistego może według dokumentacji tylko to konto, czyli właściciel. Sama edycja nie usuwa poprzedniej treści z historii.

## 13. Testy

Żaden test nie łączy się z GitHubem ani z działającą usługą. Usługa w konfiguracji innej niż produkcyjna odmawia pracy z repozytorium `ebabaj/Vatowiec`. Testy usługi są w jej repozytorium (`php tests/run.php`).

| Obszar | Co sprawdzamy |
| --- | --- |
| Anonimizacja | Każdy rodzaj danych z §7.3 w różnych zapisach, także w tytule. Wyjątek z fikcyjnym NIP i nazwą w treści nie zostawia ich w zgłoszeniu |
| Zamknięta lista pól | Nowe pole diagnostyczne bez wzoru i limitu nie przechodzi testu |
| Zgodność podglądu | Ta sama treść w programie i usłudze, wzorcowe pliki Issue |
| Bezpieczeństwo treści | Znaki `` ``` ``, `@nazwa`, HTML, odsyłacze, znaki sterujące i odwracające kierunek tekstu |
| Ponowienia | Zerwanie przed wysłaniem, po nim i przed zapisem numeru; dwa równoległe żądania; przerwany proces; `unknown` bez znacznika nigdy nie tworzy Issue, także po wielu ponowieniach |
| Limity | Adres IP, całość, kilka procesów PHP naraz, `Retry-After` GitHuba, rozmiar, żądanie z pominięciem naszej strefy Cloudflare |
| GitHub (atrapa) | 401, 403, 410, 422, 429, 5xx, przekroczony czas, pominięte etykiety, wygasły token |
| Program | Brak API, niezalogowany, brak internetu, nieustalony wynik, brak połączeń przed „Wyślij” |
| API | Diagnostyka tylko dla własnego żądania, bez treści wyjątku |
| Wydanie | Commit i numery wierszy są, ścieżek komputera budującego i sekretów nie ma |

Próbę z prawdziwym GitHubem wykonuje właściciel na osobnym, prywatnym repozytorium testowym, według `docs/test-integracyjny.md` w repozytorium usługi. Potwierdza ona też, że GitHub App może nadawać etykiety.

## 14. Zakres prac

| Krok | Zakres | Stan |
| --- | --- | --- |
| 1 | Commit, symbole, korelacja, `/about`, diagnostyka błędów API (§10) | Wdrożony 2026-12-20 |
| 2 | Kontrakt JSON, anonimizacja, treść Issue, wspólne dane testowe i zgłoszenia wzorcowe | Wdrożony 2026-12-20, po obu stronach |
| 3 | Formularz i wejścia do niego, „Kopiuj zgłoszenie”, bez wysyłki | Wdrożony 2026-12-20, ocena wyglądu po stronie właściciela |
| 4 | Usługa PHP w `Vatowiec.Services`, „Wyślij”, limity, ponowienia, instrukcja uruchomienia | Wdrożony, produkcja uruchomiona 2026-12-20 (§18.2) |
| 5 | Zrzuty ekranu (§8, wariant B) | Osobna zgoda |

Przed uruchomieniem wykonano próbę na prywatnym repozytorium, opublikowano informację o prywatności (§7.4) i ustawiono Cloudflare (§9.3).

## 15. Decyzje właściciela (2026-12-20)

| Nr | Decyzja |
| --- | --- |
| 1 | Usługa w PHP 8.3 na hostingu współdzielonym, bez VPS-a. Kod w osobnym repozytorium `Vatowiec.Services` (decyzja 18), niezależny od instalacji VATowca i baz |
| 2 | Adres: `https://services.tenjin.eu/api/v1/reports` |
| 3 | SQLite przechowuje identyfikatory, stany, skróty i limity. Limity nie mogą być tylko w pamięci procesu PHP |
| 4 | Wersjonowany kontrakt JSON, wspólne dane testowe i zgłoszenia wzorcowe dla obu języków |
| 5 | Klucze, baza SQLite i pliki prywatne poza `public_html` |
| 6 | Nie gwarantujemy pełnej anonimizacji. Użytkownik zatwierdza treść, usługa odrzuca niezgodną z podglądem |
| 7 | Nieustalony wynik po stronie GitHuba nie powoduje automatycznego utworzenia kolejnego Issue tylko dlatego, że znacznika nie ma na liście |
| 8 | Nie deklarujemy całkowitego braku zapisu adresów IP |
| 9 | Publikacja od razu, bez zatwierdzania przez autora, z wyłącznikiem przyjmowania |
| 10 | Treść komunikatu błędu domyślnie niezaznaczona |
| 11 | Zrzuty ekranu w osobnym etapie |
| 12 | Diagnostyka wyłącznie z zamkniętej listy bezpiecznych pól |
| 13 | Przed produkcją próba na prywatnym repozytorium i rzeczywistym hostingu |
| 14 | Bez zakładania, że Bot Fight Mode trzeba wyłączyć dla całej domeny `tenjin.eu`. Najpierw sprawdzenie konfiguracji Cloudflare i zachowania klienta |
| 15 | Bot Fight Mode zostaje wyłączony. Tak było też przed konfiguracją usługi. Przed ewentualnym włączeniem trzeba powtórzyć próbę z programu |
| 16 | Zgłoszenia zostają na GitHubie jako historia rozwoju projektu. Dzienniki techniczne usługi usuwamy po 90 dniach. Danych kontaktowych zgłaszających nie zbieramy |
| 17 | Informacja o prywatności krótka i proporcjonalna. Wymagania prawne oddzielone od dobrych praktyk, bez obowiązkowej konsultacji z prawnikiem |
| 18 | Repozytorium `Vatowiec.Services` zostaje wyłącznie lokalne: bez repozytorium zdalnego i publikacji kodu, z zachowaną historią Git. Wdrożenie na IQhost wprost z lokalnych commitów |
| 19 | Zgłoszenie mówi po polsku, gdzie był użytkownik: ekran, zakładka i sposób otwarcia formularza. Sama nazwa techniczna ekranu nie wystarcza |
| 20 | Zgłoszenie samo zbiera drogę użytkownika do błędu, np. dokument → „Sprzedawca” → karta kontrahenta → „Edytuj” (2026-12-26, §18.3) |

## 16. Czego projekt nie obejmuje

- Analizy zgłoszeń przez AI.
- Automatycznego wysyłania błędów i telemetrii.
- Błędów usługi Operations, która nie ma okna. Użytkownik może opisać kod widoczny na ekranie.
- Awarii, która zamyka program przed pokazaniem okna.
- Odpowiadania użytkownikowi w programie. Dalszą rozmowę widać pod adresem Issue, a komentowanie wymaga konta na GitHubie.

## 17. Źródła (sprawdzone 2026-12-20)

- [Issues REST API](https://docs.github.com/en/rest/issues/issues): tworzenie, etykiety, kody odpowiedzi.
- [Załączniki](https://docs.github.com/en/get-started/writing-on-github/working-with-advanced-formatting/attaching-files) i
  [usuwanie obrazów](https://docs.github.com/en/authentication/keeping-your-account-and-data-secure/about-anonymized-urls).
- Kod GitHub CLI: `internal/attachments/client.go`, commit `c74e78b`.
- [Limity REST API](https://docs.github.com/en/rest/using-the-rest-api/rate-limits-for-the-rest-api) i
  [dobre praktyki](https://docs.github.com/en/rest/using-the-rest-api/best-practices-for-using-the-rest-api).
- [JWT](https://docs.github.com/en/apps/creating-github-apps/authenticating-with-a-github-app/generating-a-json-web-token-jwt-for-a-github-app),
  [token instalacji](https://docs.github.com/en/apps/creating-github-apps/authenticating-with-a-github-app/generating-an-installation-access-token-for-a-github-app) i
  [klucze GitHub App](https://docs.github.com/en/apps/creating-github-apps/about-creating-github-apps/best-practices-for-creating-a-github-app).
- [Usuwanie Issue](https://docs.github.com/en/issues/tracking-your-work-with-issues/administering-issues/deleting-an-issue).

- Cloudflare: [polityka prywatności](https://www.cloudflare.com/privacypolicy/) i dokumentacja Security Events, Bot Fight Mode, Browser Integrity Check oraz reguł limitów.
- IQhost: polityka prywatności i baza wiedzy (RODO, dzienniki domen).

Dokumentacja nie mówi wprost o opóźnieniu listy Issues po utworzeniu ani o nadawaniu etykiet przez GitHub App z samym prawem Issues. Próba 2026-12-20 potwierdziła jedno i drugie (§18.2).

## 18. Stan wdrożenia (2026-12-20)

### 18.1. Kroki 1–3

- **Przycisk przy komunikacie** działa dla błędów obsługiwanych wspólnie przez okno (`Run`, kartoteka kontrahentów, `ReportUnexpectedError`). Błędy odpytywania w tle go nie pokazują.
- **Opis błędu serwera** jest tylko w pamięci API: 200 ostatnich błędów, do restartu. Widzi go wyłącznie użytkownik, którego żądanie się nie powiodło. Nie zapamiętujemy błędów 4xx ani żądań przerwanych.
- **Dane serwera** formularz czyta po otwarciu, najwyżej 5 sekund. Bez odpowiedzi podaje ostatnią znaną wersję z tej sesji, z takim oznaczeniem.
- **Zgodność z PHP.** Wspólne przypadki dają ten sam wynik w .NET i w PHP 8.3.38.
- **Symbole wydania** sprawdzono na zestawie `SharedContracts`: ścieżki zaczynają się od `/_/src/`, a katalogu komputera budującego nie ma. Pełnego wydania skryptem nie budowano.
- Bez migracji baz, nowych praw i zmiany `VatowiecSchema`.

### 18.2. Krok 4

Usługa jest w osobnym, wyłącznie lokalnym repozytorium `Vatowiec.Services`. Opisuje je jego `README.md`, a wdrożenie, Cloudflare i próbę z prawdziwym GitHubem pliki w katalogu `docs`.

- **Program:** „Wyślij zgłoszenie”, „Sprawdź ponownie”, „Wyślij jako nowe…” (`BugReportSender`, `BugReportViewModel`). Zwykła kompilacja i skrypt wydania bez `-BugReportUrl` nie mają adresu usługi, więc
  formularz tylko kopiuje. Pierwsze wydanie z adresem to 0.1.4-preview (2026-12-20, [ADR-091](ADR-091-instalacja-na-jednym-komputerze.md)), więc kontrakt w wersji 1 jest już niezmienny.
- **Trzy środowiska usługi:** `production` przyjmuje tylko `ebabaj/Vatowiec`, `test` każde inne repozytorium, `local` tylko atrapę na tym samym komputerze.
- **Sprawdzone z atrapą GitHuba:** wspólne dane testowe, stany i ponowienia, kilka procesów PHP na jednej bazie, limity, odmowy i zerwane połączenia. Program z prawdziwą lokalną usługą PHP po zgubionej
  odpowiedzi zostawia dokładnie jedno Issue.
- **Próba na hostingu i prywatnym repozytorium (2026-12-20) zaliczona:** utworzenie, etykiety, niezmieniona treść, ponowienie i cztery równoczesne żądania (jedno Issue), zgubiona odpowiedź, wstrzymanie
  i wznowienie, odmowa z pominięciem Cloudflare, wysłanie z okna programu. Wzmianka w tytule jest zwykłym tekstem. Nowego Issue nie było na liście tuż po utworzeniu, znacznik znalazł się po 34 s.
  Bot Fight Mode był w tym czasie wyłączony.
- **Produkcja (2026-12-20, polecenie właściciela):** sprawdzenie na serwerze zaliczone, błędne żądanie odrzucone (400), pliki prywatne niedostępne. Pierwsze prawdziwe zgłoszenie wysłał właściciel z okna
  programu: [Issue #2](https://github.com/ebabaj/Vatowiec/issues/2), jedno, z właściwym autorem, etykietami i pełną treścią. Dziennik usługi starszy niż 90 dni usuwa codzienne zadanie cron.
- **Miejsce w programie (2026-12-20, uwaga właściciela do pierwszego zgłoszenia):** pola `place` i `openedFrom` w kontrakcie, na początku treści Issue. Nowy ekran dopisuje się
  w `ReportPlaces`, a kompletność sprawdza `BugReportPlaceTests`. Usługa na serwerze musi mieć ten sam kontrakt, inaczej odrzuca zgłoszenia. Od 2026-12-20 ma kontrakt wydania 0.1.4: wzorcowe zgłoszenia dają na serwerze dokładnie oczekiwaną treść.
- **Niesprawdzone:** zachowanie przy włączonym Bot Fight Mode, druga sieć, Security Events, dzienniki hostingu i pełne wydanie skryptem.

### 18.3. Droga użytkownika do błędu (2026-12-26)

Uwaga właściciela: ze zgłoszenia nie wynikało, co się stało. „Wszedłem z dokumentu, w sprzedawcę — to też nasz mechanizm powinien zbierać w zgłoszeniu automatycznie”.

- `ReportTrail` pamięta 15 ostatnich kroków okna: ekran z zakładką (`ReportPlaces`), naciśnięty przycisk, zmienioną kolumnę tabeli i chwilę, w której program pokazał błąd. Tylko w pamięci.
- Formularz wpisuje je do istniejącego pola „Kroki prowadzące do błędu”. Użytkownik widzi je w podglądzie i może zmienić. **Kontrakt i usługa zostają bez zmian.**
- Wyłącznie nazwy z programu. Napis przycisku powiązany z danymi (`Binding`), napis z cyframi i nazwa pola własnego nie trafiają do kroków. Treści komunikatu w krokach nie ma.
- Treść widocznego błędu albo ostrzeżenia można dołączyć także z menu POMOC, nie tylko dla błędów serwera. Nadal jest domyślnie niezaznaczona (decyzja 10).
- Skrótów klawiszowych kroki nie pokazują. Widać tylko ich skutek, czyli zmianę ekranu albo komunikat.

Instrukcja dla użytkownika: [docs/zglaszanie-bledow.md](../zglaszanie-bledow.md).
