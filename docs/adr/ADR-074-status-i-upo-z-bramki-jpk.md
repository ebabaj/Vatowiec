# ADR-074: status wysyłki i UPO z bramki JPK (metoda Status)

Data: 2026-12-11. **Status: PRZYJĘTY i wdrożony** (polecenie właściciela, §1).

Powiązane: ADR-072 (tabela deklaracji), ADR-073 (roczne bazy plików), ADR-068 (Latarnia KSeF — wzór pobierania przez
usługę Operations), AGENTS.md §4 (wysyłka i pobieranie UPO oddzielone od wyliczenia; formatów MF nie zgadujemy).

## 1. Polecenie właściciela (2026-12-11)

> Może wróćmy jeszcze do UPO. Jeżeli masz nr referencyjny deklaracji, to UPO sprawdzisz i pobierzesz sam.

Właściciel dostarczył przykładowy numer referencyjny i „Specyfikację interfejsów usług JPK” 5.8.0 (MF, 10.12.2026)
w nieśledzonym `materiały/`.

## 2. Źródła

- Specyfikacja 5.8.0, rozdz. 2.2 i 2.2.4: metoda **Status** — `GET {adres}/api/Storage/Status/{referenceNumber}`,
  bez uwierzytelnienia; adresy: produkcja `https://e-dokumenty.mf.gov.pl/`, test `https://test-e-dokumenty.mf.gov.pl/`;
  odpowiedź 200 — JSON `Code`, `Description`, `Details`, `Timestamp`, opcjonalnie `Upo` (XML); 400/500 — `Message`,
  `RequestId`. Lista kodów: 1xx — sesja (100, 101, 120), 200 — zakończone poprawnie (UPO), 300 — nieprawidłowy numer
  referencyjny, 4xx — niewłaściwe zakończenie (401–433).
- Dwie odpowiedzi bramki produkcyjnej dla numerów właściciela (2026-12-11, zapisane w `materiały/upo`, poza
  repozytorium). UPO to XML podpisany XAdES z elementem `Potwierdzenie wersjaSchemy="7.0"`: `NumerReferencyjny`,
  `SkrotDokumentu`, `SkrotZlozonejStruktury`, `NazwaStrukturyLogicznej`, `DataWplyniecia`, `CelZlozenia`, okres
  (`RokCD`/`KwartalCD` albo `MiesiacCD`, `RokCE`/`MiesiacCE`), `StempelCzasu`, `NIP1`, `KodUrzedu`, `KodFormularza`,
  `Przyjeto`. **`SkrotDokumentu` = `[base64 SHA-256 wysłanego pliku JPK]`** — sprawdzone na pliku właściciela
  i jego UPO (zgodny skrót). `Code` w JSON jest liczbą (specyfikacja w tabeli podaje String — przyjmujemy oba).

## 3. Decyzje

1. **Pyta wyłącznie usługa VATowiec Operations** (jak KSeF, NBP, Latarnia): co `JpkGateway:Minutes` (1–60, domyślnie 2)
   przechodzi przez czynne firmy i sprawdza deklaracje z numerem referencyjnym, bez UPO XML i bez kodu końcowego.
   API nie łączy się z bramką. Po dobie od wysłania niezakończone sprawdzenie odbywa się co godzinę.
2. **Środowisko:** `JpkGateway:Environment`, domyślnie **Production** — numery referencyjne pochodzą z prawdziwych
   wysyłek (także innymi programami, ADR-072 §2.4); środowisko testowe przyda się przy wysyłce z Vatowca.
3. **Kody końcowe** (koniec odpytywania): 200, 300, 4xx i każdy spoza 1xx/3xx (nieznanych nie ponawiamy). Status
   deklaracji: 100/101 → Wysłany (z Wytworzonego), 120 i 3xx (poza 300) → Przetwarzany, 200 z UPO zgodnym z plikiem
   i `Przyjeto=true` → Przyjęty (jest UPO), 4xx → Odrzucony, 300 → bez zmiany statusu (zły numer — popraw numer).
   Zmiana numeru referencyjnego w tabeli kasuje zapisaną odpowiedź bramki — program sprawdzi nowy numer.
4. **UPO przyjmujemy tylko zgodne z deklaracją:** ten sam numer referencyjny i `SkrotDokumentu` równy SHA-256 pliku
   deklaracji. Wtedy UPO XML trafia do bazy plików roku (`UPO_{numer}.xml`, ADR-073), a wiersz dostaje dane UPO: data
   wpływu, numer, skrót, kod urzędu (oraz datę wysłania, gdy była pusta). UPO innego pliku — kod 200 z opisem
   „UPO dotyczy innego pliku…”, bez zmiany statusu i danych UPO (koniec odpytywania do zmiany numeru).
5. Odpowiedź bramki zapisuje kod i opis (`GatewayStatusCode`/`GatewayStatusText`) oraz czas sprawdzenia
   (`GatewayCheckedAtUtc`, migracja firmy `DeclarationGatewayAdr074`). Zmiany danych — w historii deklaracji
   (`audit.DocumentChanges`) z aktorem „VATowiec — bramka JPK (MF)” (stały identyfikator, nie konto użytkownika).
6. Klient HTTP: tylko dwa adresy ze specyfikacji, numer referencyjny wyłącznie z liter i cyfr, bez przekierowań, 30 s,
   bez logowania treści (UPO zawiera NIP i dane podatnika). Awaria bramki — bez zapisu, kolejna próba w następnym obiegu.
7. Weryfikacji podpisu XAdES UPO nie wykonujemy (UPO pochodzi bezpośrednio z HTTPS bramki MF); przechowujemy oryginał.

## 4. Wdrożenie

- `JpkUpoReader`, `JpkGatewayRules` (Core.Application), `JpkGatewayClient` (Infrastructure/Integrations, rejestracja
  `AddJpkGateway` tylko w Operations), `DeclarationService.GatewayPending`/`ApplyGateway`, `JpkGatewaySyncService`
  (Operations, wywoływana w pętli `OperationsWorker`).
- Program: kolumny „Bramka MF” (kod — opis; „czeka na sprawdzenie”) i „Sprawdzono w bramce” w tabeli RAPORTY →
  Deklaracje.
- Testy wyłącznie na atrapach: `JpkGatewayTests` (UPO, reguły, adresy klienta), `DeclarationSqlTests.GatewaySync_…`
  (przebieg 120 → 200, UPO w bazie plików, UPO obcego pliku odrzucone, brak ponowień po kodzie końcowym).
- Poza zakresem: wysyłka JPK z Vatowca (InitUploadSigned, Put Blob, FinishUpload — później ADR-076).

## 5. Wizualizacja UPO (polecenie właściciela 2026-12-13)

Właściciel: „chcę takiego pdf — jestem człowiekiem […] xml odpada, może być html” (wzór: poświadczenie UPO z MF
w PDF). Arkusz `upo.xsl` z repozytorium wlodekf/wjpk nie ma licencji — nie kopiujemy go; układ odtwarza własny kod.

1. `JpkUpoHtml.Render` (Core.Application) tworzy HTML w układzie urzędowego poświadczenia MF: sekcje A i B, szary
   margines, pola w ramkach, stopka „UPO(wersja) 1/1”, gotowy do druku i „Drukuj do PDF” (A4). Bez znaku graficznego MF.
2. Wartości z elementu `Potwierdzenie` bez przeliczania (data jak w UPO, bez ułamków sekund; nazwa urzędu z
   wbudowanego słownika MF wielkimi literami; cel 1/2 opisem; okres CD/CE jako MM/RRRR albo kwartał, „--” bez części).
   Elementy spoza układu MF (kod formularza, „przyjęto”, pola przyszłych wersji) — pod formularzem; nic nie ginie.
   Treść pliku zawsze kodowana HTML. Czytnik jak każdy XML MF: `DtdProcessing.Prohibit`, bez `XmlResolver`.
3. Strona porównuje `SkrotDokumentu` ze skrótem pliku deklaracji („zgodny”/„NIEZGODNY”) i mówi wprost, że podpisu nie
   sprawdza — dowodem pozostaje plik XML UPO.
4. HTML tworzy API na żądanie (`GET …/declarations/{id}/files/UpoHtml`, prawa jak pobranie pliku), nic nie zapisuje
   w bazie. „Pokaż UPO” (RAPORTY → Deklaracje): PDF dołączony przez użytkownika, inaczej ta wizualizacja zapisana
   w podkatalogu `Podglądy` (ADR-072 §2.2, odświeżana przy każdym otwarciu); UPO nieczytelne jako poświadczenie — otwiera XML.
   Od 2026-12-31 klient zapisuje i otwiera tę wizualizację jako PDF ([ADR-111](ADR-111-wydruki-w-pdf.md)).

## 6. UPO dołączone ręcznie (2026-12-24)

Dołączone UPO przechodzi te same porównania co pobrane z bramki: numer referencyjny i skrót pliku muszą zgadzać się z deklaracją
(409 `upo_mismatch`). UPO pobranego z bramki nie zastępuje się innym plikiem ani nie zmienia się wtedy numeru referencyjnego
(409 `upo_confirmed`). Skrót zapisany w UPO inaczej niż jako SHA-256 nie jest porównywany.

O tym, że UPO pochodzi z bramki, mówi kolumna `UpoFromGateway` (nie kod stanu, który może wpisać użytkownik). Zmiana numeru
referencyjnego deklaracji z UPO dołączonym ręcznie wymaga zgody (pytanie `upo_other_number`), jeżeli UPO dotyczy innego numeru.
Po zgodzie program odłącza UPO od deklaracji; plik zostaje w bazie plików.
