# Kontrakt zgłoszeń błędów `vatowiec-report/1`

Wspólny dla programu VATowiec (C#) i usługi zgłoszeń (lokalne repozytorium `Vatowiec.Services`, PHP 8.3). Projekt: [ADR-090](../../../docs/adr/ADR-090-zglaszanie-bledow.md).

**Źródłem jest ten katalog w repozytorium `ebabaj/Vatowiec`.** Usługa trzyma jego niezmienioną kopię i zapisuje commit, z którego pochodzi.
Obie strony uruchamiają testy na tych samych plikach.

| Plik | Zawartość |
| --- | --- |
| `report.schema.json` | Pola żądania, wzory i limity. Pola spoza schematu są zabronione |
| `rules.json` | Reguły anonimizacji: `masked` (zawsze zastępowane) i `suspicious` (decyduje użytkownik) |
| `anonymization.cases.json` | Tekst wejściowy i uzgodniony wynik. Przypadki z polem `known` dotyczą tylko programu |
| `rejected.cases.json` | Zgłoszenia niezgodne ze schematem i oczekiwane niezgodności |
| `reports/*.request.json`, `*.body.md` | Wzorcowe żądania i dokładna treść Issue, którą mają dać |

**Zmiany.** Nie zmieniamy wydanej wersji w sposób, który daje inny wynik dla tego samego żądania albo odrzuca dotychczas poprawne zgłoszenie. Taka zmiana to katalog `v2`
i `vatowiec-report/2`. Wersja 1 nie jest jeszcze wydana; staje się niezmienna z pierwszym wydaniem programu, które wysyła zgłoszenia.

## 1. Przebieg

1. Program czyści i anonimizuje teksty (§2, §3), buduje tytuł i treść (§4) i pokazuje je użytkownikowi.
2. Użytkownik zatwierdza podgląd. Program wysyła teksty **po anonimizacji** i `previewSha256`.
3. Usługa sprawdza schemat, czystość tekstu i reguły `masked`. Pasująca reguła oznacza odrzucenie (422), nigdy ciche poprawienie.
4. Usługa sama buduje tytuł i treść. Inny skrót niż `previewSha256` oznacza odrzucenie (409).
5. Dopiero ten tekst trafia do GitHuba.

`previewSha256` = SHA-256 z UTF-8 tekstu `tytuł + "\n" + treść`, zapis szesnastkowy małymi literami.

Anonimizacja nie gwarantuje usunięcia wszystkich danych poufnych. Nazwiska albo nazwy wpisanej ręcznie żadna reguła nie rozpozna pewnie, dlatego tekst zatwierdza człowiek.

## 2. Czyszczenie tekstu

Program, w tej kolejności:

1. `\r\n` i `\r` → `\n`; znak U+2028 i U+2029 → `\n`; tabulator → 4 spacje.
2. Usunięcie znaków kategorii Unicode Cc (poza `\n`), Cf i Co — m.in. znaków niewidocznych i zmieniających kierunek tekstu.
3. Znaki kategorii Zs → zwykła spacja.
4. Normalizacja Unicode NFC.
5. Usunięcie spacji z końców wierszy i pustych wierszy z początku i końca tekstu.

Tytuł: dodatkowo jeden wiersz, ciągi odstępów → jedna spacja.

Usługa nie czyści tekstu, tylko odrzuca (400) tekst, w którym zostało coś z punktów 1–3 i 5, albo tytuł z `\n`. NFC sprawdza wyłącznie program: rozszerzenie `intl`
nie jest wymagane na serwerze.

## 3. Anonimizacja

Reguły `masked` wykonujemy w kolejności z pliku, każdą na całym tekście. Całość powtarzamy, aż tekst przestanie się zmieniać, najwyżej 5 razy.
Wcześniej program zastępuje `[nazwa]` wartości, które zna (nazwy firm z listy, login, nazwa komputera i użytkownika Windows, adres serwera). Usługa tych wartości nie dostaje.

Wzorce używają wyłącznie składni wspólnej dla .NET i PCRE: jawne klasy znaków, `\p{…}`, warunki „przed” i „po”, `(?i)` na początku. Bez `\d`, `\s`, `\w`, `\b`,
grup nazwanych i kwantyfikatorów zaborczych. W PHP: `preg_match('~' . str_replace('~', '\~', $pattern) . '~u', …)`. Wynik `false` (błąd albo limit PCRE) usługa traktuje jak
wykrycie danych, czyli odrzuca zgłoszenie.

W `report.schema.json` znak `$` na końcu wzoru oznacza koniec tekstu. PCRE i .NET dopuszczają przed nim `\n`, dlatego pole ze wzorem zawierające `\n` jest niezgodne.

`minLength` i `maxLength` liczymy w znakach Unicode (w PHP `mb_strlen($text, 'UTF-8')`), a nie w bajtach.

## 4. Treść Issue

Tytuł Issue to pole `title`. Treść to poniższe części złączone znakiem `\n`, z jednym `\n` na końcu.

1. **Miejsce i tabela** albo, gdy nie ma `diagnostics`, wiersz `Zgłaszający nie dołączył informacji diagnostycznych.`

   ```text
   **Miejsce w programie:** …
   (pusty wiersz)
   **Formularz otwarto przez:** …
   (pusty wiersz)
   | Program | Serwer | Schemat | Kod błędu |
   | --- | --- | --- | --- |
   | … | … | … | … |
   ```

   - Miejsce: `place`, czyli nazwy menu, ekranu i zakładki ze stałej listy w programie. Wzór nie dopuszcza cyfr. Otwarto przez: `openedFrom` — `menu` „menu POMOC”, `login` „ekran logowania”,
     `message` „przycisk przy komunikacie o błędzie”. Wiersz bez wartości pomijamy razem z pustym wierszem po nim.

   - Program i serwer: `version`, a w nawiasie, po przecinku: 7 znaków `commit`, `build` inny niż `release`, `source` równe `last-known`. Bez żadnej z tych informacji — bez nawiasu.
   - Schemat: `database.schema`. Kod błędu: `error.code`, a bez niego `error.httpStatus`.
   - Brak wartości (w programie i serwerze: brak `version`): `—`.

2. **Części z tekstem**, w kolejności: `Opis problemu` (`description`), `Kroki prowadzące do błędu` (`steps`), `Oczekiwane działanie` (`expected`), `Treść komunikatu` (`errorMessage`),
   `Stos wywołań programu` (`error.clientFrames`), `Stos wywołań serwera` (`error.serverFrames`). Część bez tekstu pomijamy. Każda część:

   ````text
   (pusty wiersz)
   ### Nagłówek
   (pusty wiersz)
   ```text
   tekst
   ```
   ````

   - Płot ma co najmniej 3 znaki `` ` `` i zawsze o jeden więcej niż najdłuższy ciąg tych znaków w tekście.
   - Wiersz tekstu użytkownika dłuższy niż 100 znaków dzielimy: w ostatniej spacji na pozycjach 1–100 (licząc od 0; spacja znika), a bez niej dokładnie po 100 znakach. Powtarzamy dla reszty.
   - Ramka stosu to jeden wiersz bez dzielenia: `method`, a gdy jest plik — spacja i `(file:line)` albo `(file)`.

3. **Dane dla narzędzi**, tylko gdy jest `diagnostics`: pusty wiersz, `### Dane dla narzędzi`, pusty wiersz, blok ` ```json ` z jednym wierszem JSON.
   Pola: `schema` (= `contract`), `fingerprint` (jeśli jest), a dalej `diagnostics` **w kolejności pól ze schematu**, niezależnie od kolejności w żądaniu, bez `place`, `clientFrames`,
   `serverFrames` i pustych obiektów. Nazwa techniczna ekranu (`screen`) jest tylko tutaj. Bez odstępów, ukośniki i znaki Unicode bez zamiany (`JSON_UNESCAPED_SLASHES | JSON_UNESCAPED_UNICODE`).

4. **Znacznik**: pusty wiersz i `<!-- vatowiec-report/1 id=<reportId> -->`. Znacznikiem jest wyłącznie **ostatni** wiersz treści. Taki sam tekst wyżej to tekst użytkownika.

### Znak błędu (`fingerprint`)

Pierwsze 16 znaków SHA-256 (szesnastkowo) z tekstów złączonych `\n`:

1. ostatni element `error.exceptionTypes`,
2. `error.code`, a bez niego `error.httpStatus`,
3. `error.operation`,
4. najwyżej 5 pierwszych `method` zaczynających się od `Vatowiec.` z `error.serverFrames`, a gdy tej listy nie ma — z `error.clientFrames`.

Brak wartości w punktach 1–3 daje pusty tekst. Bez `error` albo bez żadnej wartości znaku nie ma. Numery wierszy i wersja nie wchodzą do skrótu, więc ten sam błąd ma ten sam znak w kolejnych wydaniach.

## 5. Odpowiedzi usługi

`POST /api/v1/reports`, `Content-Type: application/json`, najwyżej 64 KB (65 536 bajtów). Odpowiedź to zawsze obiekt JSON z polem `status`:

| `status` | Kod HTTP | Pozostałe pola | Znaczenie |
| --- | --- | --- | --- |
| `created` | 201, 200 | `number`, `url` | Utworzono Issue / istniało już wcześniej |
| `unknown` | 202 | — | Nie wiadomo, czy Issue powstało. Ponowienie tylko sprawdza |
| `rejected` | 400, 403, 404, 405, 409, 410, 413, 415, 422, 429, 503 | `code`, czasem `fields` | Na pewno nic nie opublikowano |
| `error` | 500 | `code` | Błąd usługi. Wynik nieznany, ponowienie jest bezpieczne |

| `code` | Kod HTTP | Kiedy |
| --- | --- | --- |
| `invalid_report` | 400 | Niezgodność ze schematem albo tekst nieoczyszczony. `fields`: `path`, `kind` (rodzaj ze schematu albo `unclean`) |
| `not_through_proxy` | 403 | Żądanie ominęło strefę Cloudflare usługi |
| `not_found`, `method_not_allowed` | 404, 405 | Inny adres albo metoda |
| `preview_mismatch` | 409 | Treść różni się od zatwierdzonego podglądu |
| `report_id_conflict` | 409 | Ten identyfikator ma już inną treść |
| `unsupported_contract` | 410 | Usługa nie obsługuje tej wersji kontraktu |
| `too_large`, `unsupported_media_type` | 413, 415 | Rozmiar albo typ treści |
| `sensitive_data` | 422 | Pasuje reguła `masked`. `fields`: `path`, `kind` (identyfikator reguły), bez wartości |
| `rate_limited` | 429 | Limit, z `Retry-After` w sekundach |
| `paused` | 503 | Autor wstrzymał przyjmowanie |
| `busy` | 503 | Usługa tworzy inne zgłoszenie, z `Retry-After` |
| `github_refused` | 503 | GitHub na pewno nie przyjął zgłoszenia, czasem z `Retry-After` |

Odpowiedź spoza tej tabeli (np. strona błędu pośrednika) oznacza dla programu wynik nieznany.

**Nowe zgłoszenie po nieustalonym wyniku.** Program nadaje nowy `reportId`, a w `previousReportId` podaje poprzedni. Tylko wtedy usługa przyjmuje tę samą treść mimo nieustalonego
stanu poprzedniego zgłoszenia. Pole nie wchodzi do treści Issue.

## 6. Dane testowe

Wyłącznie fikcyjne. Nie dopasowuj przypadków do wyniku jednej strony: najpierw uzgodnij, co jest poprawne. Skrót w żądaniach wzorcowych policzono poza programem.
