# ADR-099: logowanie certyfikatem KSeF i wysyłka faktur

Data: 2026-12-26. **Status: PRZYJĘTY** — polecenie właściciela 2026-12-26: „Rób wszystkie
punkty od 1 do 7, commituj i pushuj. Certyfikat KSeF już też jakiś mam, więc pobieranie
będziemy mogli sprawdzić na produkcji. Wysyłka do KSeF nie była wykluczona, a odłożona […]
w Parametrach firmy domyślnie w każdej firmie ma być wyłączona.”

Zmienia ADR-055: do logowania obok tokenu jest certyfikat, a program może też wysyłać.

## 1. Po co certyfikat

Certyfikat jest ważny do 2 lat, a token krócej (Dz.U. 2026 poz. 1771, sprawdzone 2026-12-30):

| Token | Ważny |
| --- | --- |
| utworzony przed 1 stycznia 2027 | do 30 listopada 2027 |
| utworzony po staremu od 1 stycznia do 30 września 2027 | 90 dni |
| nowy token KSeF (od 1 stycznia 2027) | tyle, ile wskazano, najwyżej 365 dni; bez wskazania 90 dni |

Nowy token program przyjmuje bez zmian: ma do 160 znaków, znak `|` jest dozwolony, a logowanie (`auth/ksef-token`)
zostaje to samo. Po końcu ważności KSeF odpowiada kodem 450, a program pokazuje „Token poza okresem ważności”
przy ostatnim pobraniu.

Program ostrzega też wcześniej (właściciel 2026-12-30: „Tak, dodaj ostrzeżenie o kończącym się tokenie KSeF”):

1. Okno ustawień pokazuje dzień, do którego token jest ważny, a od 30 dni przed końcem — ostrzeżenie, jak przy certyfikacie.
   Gdy program loguje się certyfikatem, token jest nieużywany i ostrzeżenia nie ma.
2. Datę odczytuje z tokenu wyłącznie `KsefTokenValidity`: nowy token ma ją w treści (`exp-RRRRMMDD`), a dawny zaczyna się
   od daty utworzenia i na produkcji podlega terminowi z tabeli. Gdy data z tokenu nie wynika, program mówi, że jej nie zna.
3. Datę zapisuje API razem z nowym tokenem (`security.KsefConfiguration.TokenValidTo`, migracja `KsefTokenValidToAdr099`).
   Tokenom zapisanym wcześniej uzupełnia ją usługa Operations przy najbliższym udanym pobraniu.
4. Data służy tylko do ostrzeżenia. O tym, czy token jest ważny, rozstrzyga KSeF — program logowania nie wstrzymuje.

## 2. Wczytanie certyfikatu

Ustawienia firmy → Integracje zewnętrzne → KSeF → „Wczytaj certyfikat…”.

1. Przyjmowane są: plik `.p12`/`.pfx`, para `.crt` i `.key` z Aplikacji Podatnika, plik PEM
   z certyfikatem i kluczem. Klucz może być zaszyfrowany hasłem.
2. API od razu sprawdza hasło, zgodność klucza z certyfikatem, ważność, długość klucza
   i rodzaj. Certyfikat „Offline” (tylko do kodu QR faktury offline) jest odrzucany.
3. Hasła pliku program nie zapisuje. Certyfikat z kluczem szyfruje jednorazowy klucz AES-GCM,
   a ten — klucz publiczny usługi Operations (`KsefTokenSeal.SealLarge`). Odszyfruje go tylko
   ta usługa. API oddaje wyłącznie nazwę właściciela i datę ważności.
4. Miesiąc przed końcem ważności okno ustawień pokazuje ostrzeżenie.

## 3. Logowanie

1. Loguje wyłącznie `KsefLogin` (Operations) — wspólnie dla pobierania i wysyłki.
2. Zapisany certyfikat ma pierwszeństwo przed tokenem. Gdy jest nieważny albo nieczytelny,
   program zgłasza błąd. Nie przechodzi po cichu na token.
3. Dokument `AuthTokenRequest` podpisuje `KsefAuthDocument`: XAdES-BES, podpis otaczany,
   RSA-SHA256 albo ECDSA-SHA256. `SignedXml` z .NET nie podpisuje kluczem EC, a certyfikaty
   KSeF mają klucz P-256 — dlatego podpis składa program, a postać kanoniczną liczy .NET.
4. Podmiot rozpoznaje się po NIP albo PESEL z certyfikatu, a gdy certyfikat ich nie ma —
   po odcisku palca.
5. Certyfikat nie daje uprawnień. Jego właściciel musi mieć w KSeF uprawnienia do firmy.

Sprawdzone 2026-12-26 na środowisku TEST MF (losowy NIP, certyfikat samopodpisany): KSeF
przyjął podpis kluczem EC i RSA. Próbę na produkcji robi właściciel.

## 4. Wysyłka faktur

### 4.1. Włączenie

1. Wysyłka jest **domyślnie wyłączona w każdej firmie**. Włącza ją ptaszek „Wysyłaj faktury sprzedaży do KSeF z tego
   programu” w Ustawieniach firmy → Integracje zewnętrzne → KSeF (prawo do integracji firmy, wpis w audycie).
2. Bez włączenia nie ma polecenia na liście dokumentów, a serwer odrzuca zlecenie. Zlecenia, które nie zdążyły wyjść
   przed wyłączeniem albo przed zmianą środowiska, usługa kończy jako niewysłane.
3. Program niczego nie wysyła sam. Zleca użytkownik z prawem edycji dokumentów, po sprawdzeniu i potwierdzeniu.
   Osobnego prawa do wysyłki nie ma.

### 4.2. Przebieg

1. Dokumenty → „Wyślij do KSeF…” (jeden albo wiele zaznaczonych, najwyżej 50). „Sprawdź” podaje przy każdej fakturze
   powód, dla którego nie można jej wysłać, albo ostrzeżenie.
2. Plik buduje z tabel dokumentu `KsefFaWriter` i sprawdza oficjalny schemat FA(3) (ADR-065). API zapisuje gotowy plik
   w `ksef.Submissions`; z KSeF łączy się wyłącznie usługa Operations (`KsefSubmissionService`, osobna pętla,
   `Ksef:SubmissionSeconds`, domyślnie 15 s).
3. Usługa otwiera jedną sesję interaktywną dla czekających faktur firmy, szyfruje je kluczem sesji i pyta o wynik.
4. Przyjęta faktura na produkcji trafia do skrzynki KSeF, a dokument dostaje numer (`DocumentWriter.AssignKsef`). Gdy
   wpisanie numeru wymaga zgody (np. miesiąc z wysłanym JPK), zostaje ona po stronie użytkownika: „Powiąż z dokumentami”.
5. UPO trafia do bazy plików roku. „Zapisz UPO” zapisuje je w `Raporty\KSeF`.
6. Na środowiskach TEST i DEMO dokument się nie zmienia. Panel ostrzega, że dane z faktury mogą tam zobaczyć inni.

### 4.3. Bez podwójnej wysyłki

1. Najwyżej jedna czynna wysyłka dokumentu — pilnuje tego indeks w bazie.
2. Numer sesji zapisuje się przed wysłaniem pliku. Gdy odpowiedź zginie, usługa szuka faktury w sesji, a potem w KSeF
   po numerze i skrócie pliku. Ten sam skrót oznacza przyjęcie.
3. Dopiero gdy po 10 minutach KSeF nie zna faktury, wysyłka kończy się jako nieudana i można ją zlecić ponownie.
   Program sam nigdy nie wysyła faktury drugi raz.
4. Odpowiedź „duplikat” (440) rozstrzyga skrót: ten sam plik — przyjęta; inny — odrzucona z numerem pierwotnej faktury.
5. Po godzinie bez rozstrzygnięcia użytkownik może „Zakończyć jako niewysłaną”, z opisem, jak to ustalił.

### 4.4. Dokument w trakcie wysyłki

Treści dokumentu nie można zmienić ani usunąć od zlecenia do wyniku (`document_sending`), także importem z FakturaXL
i JPK. Kategorie, rejestr VAT i księga działają normalnie, bo faktury nie zmieniają. Po odrzuceniu dokument można
poprawić i wysłać ponownie.

### 4.5. Czego nie ma

- Tryb offline, kod QR certyfikatu „Offline” i wysyłka wsadowa. Faktura z wcześniejszą datą wystawienia jest wysyłana,
  a KSeF sam oznacza ją jako offline — panel przed tym ostrzega.
- Załączniki do faktury i samofakturowanie w imieniu dostawcy.
- Automatyczna wysyłka po zapisaniu dokumentu.

## 5. Dane

`security.KsefConfiguration.SendingEnabled`; `ksef.Submissions` — dokument, środowisko, stan, plik i jego skrót, numery
sesji i faktury, numer KSeF, wskazanie UPO, autor. Historia zmian w `audit.DocumentChanges` (`KsefSubmission`).
`ksef.Invoices.DownloadId` może być puste: faktura wysłana z programu nie pochodzi z pobrania. Migracja
`KsefSubmissionsAdr099` jest addytywna.

## 6. Sprawdzone

Środowisko TEST MF, 2026-12-26 (losowy NIP, certyfikat samopodpisany, fikcyjna faktura): przyjęcie ze zgodnym skrótem,
UPO, wyszukanie po numerze, duplikat (440 z numerem pierwotnej faktury), odmowa przy cudzym NIP sprzedawcy (410).
Wysyłki na produkcji nie próbowano — pierwszą robi właściciel.
