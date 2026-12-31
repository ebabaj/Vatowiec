# ADR-055: skrzynka faktur z KSeF — automatyczne pobieranie

Data: 2026-11-30. **Status: PRZYJĘTY przez właściciela 2026-11-30** (wraz ze zgodą
na próbę na publicznym środowisku TEST MF); wdrożony 2026-11-30 — tabele, usługa Operations, API
i ekrany (pkt 8). Zadania właściciela — pkt 9. Faktury błędne — pkt 10
(decyzja właściciela 2026-12-20, wdrożona tego samego dnia). Powiązania z dokumentami — pkt 11. Od 2026-12-26 program może też
wysyłać faktury i logować się certyfikatem ([ADR-099](ADR-099-certyfikat-i-wysylka-ksef.md)).

Powiązane:

- ADR-049 (tabele dokumentów; oryginał XML z KSeF w osobnych tabelach
  integracji KSeF, nie w tabelach dokumentów — decyzja 2026-11-28/29);
- ADR-053 (FakturaXL — te same zasady zastępowania treści dokumentu);
- ADR-044/048 (usługa Operations: zadania w tle, dostęp do usług zewnętrznych).

## 1. Decyzje właściciela (2026-11-30)

1. **Tylko pobieranie.** Wysyłki faktur do KSeF nie robimy teraz, możliwe,
   że wcale (Vatowiec nie wystawia faktur).
2. **Token KSeF osobno dla każdej firmy**, wpisywany w ustawieniach firmy.
   Certyfikat KSeF biura dla wszystkich klientów — możliwy następny krok.
3. **Daty:** sprzedaż według daty wystawienia, koszty według daty otrzymania
   (data nadania numeru KSeF) — jak przy FakturaXL.
4. **Skrzynka faktur:** osobna tabela, do której usługa Operations sama
   pobiera wszystkie faktury firmy z KSeF (sprzedaż i koszty) z oryginalnym
   XML. Dodanie faktury do dokumentów jest osobnym, ręcznym krokiem; docelowo
   połączonym z księgowaniem.
5. **Częstotliwość ustawiana**, na początek co godzinę.
6. **Pobieramy tylko faktury nowe od poprzedniego pobrania.** Nie pobieramy
   ciągle tych samych i nie sprawdzamy, czy się zmieniły — faktura w KSeF się
   nie zmienia (zmienia ją dopiero nowa faktura korygująca).
7. **Dodanie do dokumentów:** jeśli dokument już jest (np. z FakturaXL),
   treść z KSeF go zastępuje, chyba że był poprawiany ręcznie w Vatowcu.

## 2. Ważność tokenów KSeF (stan na 2026-11-30)

**Aktualne terminy (Dz.U. 2026 poz. 1771): ADR-099 §1.**

- Obowiązujące rozporządzenie: tokeny do 31 grudnia 2026. Projekt nowelizacji
  (październik 2026) utrzymuje je dłużej; publikacji w Dzienniku Ustaw nie
  potwierdzono. Dokumentacja API: nowe tokeny ważne domyślnie 90 dni,
  najdłużej 365.
- Dlatego logowanie budujemy tak, by certyfikat dało się dołożyć bez zmian
  w pobieraniu (oba sposoby kończą się tym samym biletem dostępu).
- Program pokazuje błąd „token wygasł / unieważniony” wprost w ustawieniach
  i na ekranie skrzynki.

## 3. Jak działa pobieranie (oficjalna dokumentacja KSeF 2.0)

Źródła: dokumentacja MF `CIRFMF/ksef-docs` (pliki `uwierzytelnianie.md`,
`pobieranie-faktur/przyrostowe-pobieranie-faktur.md`, `pobieranie-faktur/hwm.md`,
`limity/limity-api.md`) i specyfikacja OpenAPI środowisk TEST/DEMO/PROD
(API 2.10.1 / 2.9.0).

- Adresy: TEST `https://api-test.ksef.mf.gov.pl/v2`, DEMO
  `https://api-demo.ksef.mf.gov.pl/v2`, produkcja `https://api.ksef.mf.gov.pl/v2`.
  Stała lista, bez adresu podawanego przez klienta.
- Logowanie tokenem: `POST /auth/challenge` → token zaszyfrowany kluczem
  publicznym MF (`{token}|{czas ms}`, RSA-OAEP SHA-256) → `POST /auth/ksef-token`
  w kontekście NIP firmy → stan `GET /auth/{nr}` → `POST /auth/token/redeem`
  (bilet dostępu na kilkanaście minut + odświeżający do 7 dni).
- Pobieranie przyrostowe: eksport paczek `POST /invoices/exports` — mechanizm
  zalecany przez MF. Osobno faktury, w których firma jest sprzedawcą
  (`Subject1`) i nabywcą (`Subject2`). Filtr po dacie trwałego zapisu
  (`PermanentStorage`) od punktu kontrolnego, z ograniczeniem do
  `permanentStorageHwmDate` — MF gwarantuje, że poniżej tej daty dane są
  kompletne i już się nie zmienią. Następne pobranie zaczyna od tego punktu.
  Okno najwyżej 100 dni; paczka do 10 000 faktur — dłuższe zaległości
  program pobiera kolejnymi oknami.
- Paczka: zaszyfrowany AES-256 (klucz losowy programu, przekazany MF
  zaszyfrowany jego kluczem publicznym) ZIP z plikami `{numer KSeF}.xml`
  i `_metadata.json` (dane do listy).
- Limity MF: eksport 20 na godzinę na firmę; MF zaleca odstęp nie krótszy
  niż 15 minut. Pobieranie co godzinę to 2 eksporty na godzinę. Częstotliwość:
  15 minut – 24 godziny, domyślnie 60 minut. Odpowiedź 429 — czekamy tyle,
  ile każe `Retry-After`.
- Data otrzymania faktury = data nadania numeru KSeF (`acquisitionDate`);
  według niej skrzynka pokazuje koszty miesiąca.

## 4. Kto co robi

- **Wszystkie połączenia z KSeF wykonuje usługa Operations** (jak kursy NBP,
  ADR-048). API nie łączy się z KSeF.
- **Token:** API zapisuje go zaszyfrowanego kluczem publicznym usługi
  Operations; klucz prywatny ma wyłącznie Operations (chroniony DPAPI, poza
  repozytorium i bazą). Raz zapisanego tokenu API nie odczyta, nigdy nie
  pokazuje go użytkownikowi ani nie zapisuje w logach. Dziś klucze tokenów
  (DataPort, GUS, FakturaXL) są przypisane do konta API; Operations działa
  na osobnym koncie, więc tamten sposób tu nie zadziała.
- **„Pobierz teraz”**: API zapisuje zlecenie, Operations wykonuje je
  w najbliższym obiegu (kilka sekund).
- **Dodanie do dokumentów**: API odczytuje XML ze skrzynki, rozpoznaje go
  według wzoru FA(3) (oficjalny XSD MF) i zapisuje dokument tą samą drogą co
  formularz i import z FakturaXL (historia zmian, kontrahenci, adres z datą).

## 5. Tabele w bazie firmy — propozycja

Wymagalność według zasady minimum (decyzja 2026-11-29): NOT NULL tylko klucze,
pole mówiące, czym jest wiersz, i kolumny techniczne.

### 5.1. `security.KsefConfiguration` — ustawienia KSeF firmy (jeden wiersz)

- `Id` int, klucz (zawsze 1).
- `Environment` varchar(10) NOT NULL — `Production` / `Demo` / `Test`,
  domyślnie `Production`.
- `ProtectedToken` varbinary(max) NULL — token zaszyfrowany kluczem usługi
  Operations; NULL = brak tokenu.
- `TokenSavedAtUtc` datetimeoffset NULL — kiedy zapisano token.
- `IntervalMinutes` int NOT NULL — co ile minut pobierać, 15–1440,
  domyślnie 60.
- `IsEnabled` bit NOT NULL — automatyczne pobieranie włączone.
- `DownloadFrom` date NULL — od kiedy pobierać faktury przy pierwszym
  pobraniu; domyślnie 2026-02-01 (start obowiązkowego KSeF).
- `SalesCheckpointUtc` datetimeoffset NULL — punkt kontrolny sprzedaży
  (`Subject1`), od którego zacznie się następne pobranie.
- `CostsCheckpointUtc` datetimeoffset NULL — punkt kontrolny kosztów
  (`Subject2`).
- `NextRunAtUtc` datetimeoffset NULL — kiedy następne pobranie.
- `RowVersion` rowversion.

### 5.2. `ksef.Downloads` — pobrania (historia i zlecenia „Pobierz teraz”)

- `Id` int IDENTITY, klucz.
- `Trigger` varchar(10) NOT NULL — `Schedule` / `Manual`.
- `Status` varchar(10) NOT NULL — `Requested` / `Running` / `Done` / `Failed`.
- `RequestedAtUtc`, `StartedAtUtc`, `FinishedAtUtc` datetimeoffset (NULL do
  czasu wystąpienia).
- `SalesCount`, `CostsCount` int NULL — ile nowych faktur.
- `ErrorCode` varchar(50) NULL, `ErrorText` nvarchar(500) NULL — przyczyna
  błędu bez danych tajnych (np. „token wygasł”).
- `ActorId`, `ActorName` — kto zlecił ręcznie (jak w innych tabelach).

### 5.3. `ksef.Invoices` — skrzynka faktur

- `Id` int IDENTITY, klucz.
- `KsefNumber` varchar(36) NOT NULL — numer KSeF.
- `Role` varchar(10) NOT NULL — `Seller` (firma jest sprzedawcą, sprzedaż) /
  `Buyer` (firma jest nabywcą, koszt). Unikalne: `KsefNumber` + `Role`
  (samofaktura na własny NIP może wystąpić w obu rolach).
- `Content` varbinary(max) NULL — oryginalny plik XML, bajt w bajt
  (zgodność ze skrótem MF). **Niezmienny** — wyzwalacz odrzuca zmianę.
- `InvoiceHash` char(44) NULL — skrót SHA-256 pliku podany przez MF.
- `InvoiceNumber` nvarchar(256) NULL — numer faktury nadany przez wystawcę.
- `InvoiceType` varchar(10) NULL — rodzaj z KSeF: `Vat`, `Kor`, `Zal`,
  `Roz`, `Upr`, `KorZal`, `KorRoz`, `VatRr`, …
- `FormCode` varchar(20) NULL — wzór, np. `FA (3)`.
- `IssueDate` date NULL — data wystawienia.
- `AcquisitionAtUtc` datetimeoffset NULL — data nadania numeru KSeF (data
  otrzymania).
- `PermanentStorageAtUtc` datetimeoffset NULL — data trwałego zapisu w KSeF.
- `SellerNip` varchar(10) NULL, `SellerName` nvarchar(512) NULL.
- `BuyerIdType` varchar(10) NULL (`Nip` / `VatUe` / `Other` / `None`),
  `BuyerId` nvarchar(50) NULL, `BuyerName` nvarchar(512) NULL.
- `NetAmount`, `GrossAmount` decimal(18,2) NULL — w walucie faktury;
  `VatAmount` decimal(18,2) NULL — w PLN (tak podaje MF).
- `Currency` char(3) NULL.
- `IsSelfInvoicing` bit NULL, `HasAttachment` bit NULL.
- `DownloadId` int NOT NULL — które pobranie przyniosło fakturę (FK).
- `DocumentId` int NULL — dokument Vatowca, do którego fakturę dodano (FK,
  unikalny, gdy niepusty).

Wiersz skrzynki nie jest nigdy usuwany przez program; usunięcie dokumentu
zeruje `DocumentId`.

## 6. Ekrany

- **Ustawienia firmy → Integracje zewnętrzne → KSeF:** środowisko, token
  (wpisanie / zmiana / usunięcie; widoczny tylko stan), co ile minut,
  od kiedy pobierać, włącz/wyłącz, ostatnie pobranie i jego wynik.
- **DOKUMENTY → Faktury z KSeF:** miesiąc, sprzedaż / koszty, stan „w
  dokumentach / brak”, „Pobierz teraz”, podgląd faktury, „Dodaj do
  dokumentów” (jedna lub zaznaczone), z podglądem zmian jak przy FakturaXL.
- Prawa: ustawienia — `ManageCompanyIntegrations`; skrzynka — `ViewDocuments`;
  „Pobierz teraz” i dodawanie — `EditDocuments`.

## 7. Plan wdrożenia

Etapami, każdy z testami, commitem i pushem: (1) tabele i migracja,
(2) usługa Operations: klucz, klient KSeF, pobieranie, (3) API, (4) ekrany.

Testy automatyczne na atrapie KSeF. Dodatkowo próba na publicznym środowisku
**TEST** MF: logowanie własnym certyfikatem testowym na losowy NIP (MF to
dopuszcza wyłącznie w TEST), wygenerowanie tokenu testowego i pobranie
— bez danych podatników i bez sekretów właściciela. Pierwsze pobranie
produkcyjne wykonuje właściciel po wpisaniu tokenu.

## 8. Wdrożenie

### 8.1. Tabele (2026-11-30)

- Migracja firmy `KsefInbox`: `security.KsefConfiguration`, `ksef.Downloads`,
  `ksef.Invoices` jak w pkt 5. Wyzwalacz `ksef.TR_Invoices_Immutable` odrzuca
  usunięcie wiersza skrzynki i zmianę `KsefNumber`, `Role`, `Content`,
  `InvoiceHash` (błędy 51055/51056). Usunięcie dokumentu zeruje `DocumentId`.
- Migracja System `KsefServiceKeys` — dwie tabele techniczne (decyzja
  techniczna, bez wpływu na dane firmy):
  - `ops.ServiceKeys` — klucz publiczny usługi Operations (`Purpose`
    = `KsefToken`, klucz, jego skrót); API szyfruje nim token;
  - `ops.KsefSchedules` — `CompanyId`, `NextRunAtUtc`: kiedy Operations ma
    zajrzeć do firmy. Prawdą są ustawienia w bazie firmy; to tylko indeks,
    żeby usługa nie otwierała co kilka sekund wszystkich baz firm (jak
    harmonogram kopii w System).
- Testy: model obu baz, `SqlServerPersistenceTests.KsefInvoice_OriginalIsImmutable`.

### 8.2. Usługa Operations i klient KSeF (2026-11-30)

- `Core.Application/Ksef.cs` — `KsefSync`: start od północy (czas polski) dnia
  „pobieraj od”, okna najwyżej 100 dni, następny punkt kontrolny (ucięta
  paczka → data ostatniej faktury; inaczej punkt kontrolny MF ograniczony
  końcem okna), przeniesienie metadanych do `ksef.Invoices`, NIP kontekstu.
- `Core.Infrastructure/Integrations/KsefClient.cs` — logowanie tokenem
  (challenge → token|czas ms zaszyfrowany RSA-OAEP SHA-256 kluczem MF
  `KsefTokenEncryption` → `auth/ksef-token` → stan → `auth/token/redeem`),
  eksport `invoices/exports` (klucz AES-256 losowy na paczkę, przekazany
  zaszyfrowany kluczem MF `SymmetricKeyEncryption`), odpytywanie stanu,
  pobranie części (bez biletu dostępu), odszyfrowanie AES-256-CBC, złożenie
  i rozpakowanie ZIP (`_metadata.json` + `{numer}.xml`). Limit 429 — czekanie
  `Retry-After` (do 3 prób). Kod 420 / 21183 = brak nowych danych powyżej
  punktu kontrolnego. Komunikaty bez tokenu.
- `KsefTokenKeyStore` (Operations) — RSA 3072, klucz prywatny w pliku
  chronionym Data Protection + DPAPI konta usługi
  (`%LOCALAPPDATA%\VATowiec\ServerKeys\KsefOperations`, `Ksef:KeyDirectory`),
  publikacja klucza publicznego w `ops.ServiceKeys`. `KsefTokenSeal` (API) —
  szyfrowanie tokenu kluczem publicznym; zmiana klucza usługi = komunikat
  „wpisz token ponownie”.
- `KsefSyncService` w obiegu `OperationsWorker` (co kilka sekund odczyt
  `ops.KsefSchedules`): połączenie z bazą firmy profilem `OperationsConnections`
  z rejestracji firmy; zlecenie ręczne albo harmonogram; logowanie, sprzedaż
  (`Subject1`), koszty (`Subject2`); faktury i punkt kontrolny zapisywane razem
  po każdym oknie; pominięcie faktur już będących w skrzynce; następny termin
  = koniec + co ile minut; awaria bazy — ponowienie po 15 minutach.
- Harmonogram nie ginie po cichu (2026-12-24, przegląd kodu, D1 i D2):
  - firma chwilowo nieaktywna (odtwarzanie, usuwanie do anulowania) jest
    odkładana o 15 minut; wiersz usuwa się tylko po usunięciu firmy;
  - aktywna firma bez wiersza dostaje go przy najbliższym obiegu, a termin
    wynika z ustawień w jej bazie; odtworzenie z kopii ustala go od nowa;
  - pobranie przerwane awarią usługi zawsze ma termin zamknięcia (30 minut
    od startu), także przy wyłączonym automacie, a „Pobierz teraz” przy
    czekającym pobraniu ustawia termin ponownie.
- Testy: `KsefTests` (okna, punkt kontrolny, mapowanie, szyfrowanie tokenu,
  klient na atrapie MF z paczką w dwóch zaszyfrowanych częściach, błędy),
  `KsefSqlTests` (pełny przebieg usługi: pierwsze pobranie, bez ponownego
  zapisu, termin, „Pobierz teraz” przy wyłączonym harmonogramie, błąd tokenu).
- **Próba na środowisku TEST MF — nie wykonana.** Program próbny (poza
  repozytorium, na oficjalnym kliencie C# MF `CIRFMF/ksef-client-csharp`:
  certyfikaty testowe na losowe NIP, 3 faktury testowe, token InvoiceRead,
  potem pobranie klientem Vatowca) został zablokowany przez zabezpieczenia
  środowiska agenta (uruchomienie pobranego kodu wysyłającego dane do usługi
  zewnętrznej). Do decyzji właściciela.

### 8.3. API (2026-11-30)

- `GET/PUT /integrations/ksef` — ustawienia (środowisko, token, co ile minut
  15–1440, włączone, „pobieraj od”); odpowiedź podaje tylko „token zapisany”,
  ostatnie pobranie, punkty kontrolne i gotowość usługi (klucz w
  `ops.ServiceKeys`). Zmiana środowiska albo daty „pobieraj od” zeruje punkty
  kontrolne (faktury już będące w skrzynce nie wejdą drugi raz). Zapis ustawia
  termin w `ops.KsefSchedules` (włączone — od razu, wyłączone — brak).
  `DELETE /integrations/ksef/token` — z potwierdzeniem. Prawa: ustawienia —
  `ManageCompanyIntegrations`; CSRF i wersja wiersza.
- `GET/POST /ksef/downloads` — historia pobrań i „Pobierz teraz” (jedno
  zlecenie naraz; usługa Operations wykonuje je w kilka sekund).
- `GET /ksef/invoices?period=RRRRMM&role=Seller|Buyer` — skrzynka miesiąca
  (sprzedaż wg daty wystawienia, koszty wg daty nadania numeru KSeF w czasie
  polskim); `GET /ksef/invoices/{id}/xml` — oryginał.
- `POST /ksef/documents/preview` i `POST /ksef/documents` — „Dodaj do
  dokumentów” (`KsefDocumentImporter`):
  - odczyt FA(3) (`KsefFa`, elementy według oficjalnego XSD MF
    `crd.gov.pl/wzor/2025/06/25/13775/schemat.xsd`, bez DTD);
  - rodzaj dokumentu z `RodzajFaktury` (VAT/KOR/ZAL/ROZ/UPR/KOR_ZAL/KOR_ROZ →
    FS/FKS/FZS/FRS/FUS/FKZS/FKRS i odpowiedniki zakupu);
  - stawki pozycji i stopka VAT według słownika przypisań pól FA(3)
    (`ref.VatFaMappings`: P_12 → kategoria i stawka; P_13_x/P_14_x/P_14_xW);
    pole wspólne dla kilku stawek (np. „8% lub 7%”) rozstrzygają pozycje
    faktury; same zera w takim polu bez pozycji w tej stawce nie tworzą
    wiersza stopki, a kwota bez wskazanej stawki — pkt 10;
  - strony, kontrahent (zakładany jak przy JPK/FakturaXL, adres z datą
    „obowiązuje od”), korekta (relacja COR z numerem KSeF korygowanej),
    termin i forma płatności (`FaPaymentForm`), dodatkowy opis, stopka,
    adnotacje P_16/P_17/P_18A/P_23; data otrzymania kosztu = data nadania
    numeru KSeF w czasie polskim;
  - dokument już jest (powiązany, ten sam numer KSeF albo ten sam wystawca,
    numer, data i kwota — pkt 12) —
    treść z KSeF go zastępuje, chyba że po ostatnim zapisie z importu był
    poprawiany ręcznie (zmiana spoza znaczników `ksef`, `fakturaxl`,
    `vat-import`, `jpk`) — wtedy zostaje i jest widoczny w podglądzie;
  - zapis z historią zmian (`ksef-…`) i wpisem w historii importów
    (`FormCode = KSEF`); powiązanie skrzynki z dokumentem.
- Import JPK znakuje teraz swoje zmiany w historii dokumentu (`jpk-…`).
- Testy: `KsefApiSqlTests` (pełny przebieg API na zachowywanej transakcji),
  `KsefTests.Fa3_*`.

### 8.4. Ekrany (2026-11-30)

- **Ustawienia firmy → Integracje zewnętrzne → KSeF:** stan (token zapisany,
  środowisko, harmonogram, następne i ostatnie pobranie z wynikiem lub
  błędem, ostrzeżenie, gdy usługa Operations nie przygotowała klucza),
  środowisko, co ile minut, „pobieraj od”, „Pobieraj automatycznie”, nowy
  token (puste pole = bez zmian), usunięcie tokenu z potwierdzeniem.
- **DOKUMENTY → Faktury z KSeF** (`KsefView`, `KsefViewModel`): „Pobierz
  teraz z KSeF” z odświeżaniem postępu co 3 s, miesiąc, koszty (data
  otrzymania) / sprzedaż (data wystawienia), lista z zaznaczaniem i stanem
  („w dokumentach” / „brak w dokumentach”), „Zaznacz brakujące”, „Sprawdź”
  (podgląd zmian), „Dodaj do dokumentów”, podgląd oryginału XML.
- Testy: `DesktopTests.KsefSettings_*`, `KsefScreenTests`.

## 9. Do zrobienia przez właściciela

1. Wygenerować w Aplikacji Podatnika KSeF token z uprawnieniem do odczytu
   faktur (InvoiceRead) w kontekście NIP firmy i wpisać go w Ustawieniach
   firmy → Integracje zewnętrzne → KSeF (środowisko produkcyjne).
2. Sprawdzić pierwsze pobranie (DOKUMENTY → Faktury z KSeF) i dodanie kilku
   faktur do dokumentów.
3. Zdecydować o próbie na środowisku TEST MF programem próbnym (pkt 8.2) —
   wymaga zgody w ustawieniach uprawnień agenta albo uruchomienia przez
   właściciela.

## 10. Błędna faktura: zapis z oznaczeniem „Wymaga uwagi” (2026-12-20)

Decyzja właściciela: „jedna faktura nie może zatrzymywać reszty”, a „taką
błędną fakturę też muszę umieścić w dokumentach […] Tak nie może być, że jakaś
błędna faktura nie zostanie ujęta w ewidencji”.

1. **Każda zaznaczona faktura, której nie ma jeszcze w dokumentach, zapisuje
   się jako dokument.** Program zapisuje to, co da się odczytać, niczego nie
   zgaduje, a problem opisuje w nowym polu dokumentu **„Wymaga uwagi”**
   (`doc.Documents.Attention`, `nvarchar(2000)`, migracja
   `DocumentAttentionAdr055`).

   | Problem | Co zapisuje program |
   |---|---|
   | kwota stopki bez wskazanej stawki (np. „8% lub 7%”) | kwoty jak na fakturze, kategoria wspólna, stawka pusta |
   | kwota stopki bez wskazanej kategorii (marża bez procedury) albo bez odpowiednika w słowniku | dokument bez tego wiersza stopki; kwota w opisie |
   | stawka pozycji, waluta albo rodzaj dokumentu spoza słownika | pole puste (rodzaj: FS albo FZ) |
   | nieczytelny plik, brak pliku albo wzór inny niż FA | dane z listy KSeF: numer, data, kontrahent, kwota brutto; netto i VAT w opisie |
   | kilku kontrahentów z tym samym numerem podatkowym | dokument bez kontrahenta (nazwa w uwagach) |
   | ten sam wystawca i numer faktury jest już w dokumentach z innym numerem KSeF | osobny dokument — „sprawdź, czy to nie duplikat” |
   | dane spoza zakresu tabel dokumentu | dokument bez tej części |

2. **Pominięta jest tylko faktura, która już ma swój dokument**, a jego treści
   nie wolno zastąpić (jest w ewidencji VAT, w księdze albo w ewidencji przychodów, był poprawiany ręcznie, ma inny
   numer KSeF albo wystawcę). Wynik podaje powód przy tej fakturze; pozostałe
   zapisują się normalnie. Całość wstrzymuje tylko brak konfiguracji firmy
   (rodzajów dokumentów FS i FZ).
3. **Użytkownik decyduje**: „Sprawdź (podgląd)” pokazuje opis problemu przed
   dodaniem; po dodaniu dokument poprawia się w formularzu jak każdy inny,
   a oznaczenie usuwa operacja „Usuń oznaczenie uwagi” (zapis razem
   z dokumentem) albo wyczyszczenie komórki na liście. Program sam oznaczenia
   nie usuwa. Zmiana jest w historii dokumentu, więc ponowne dodanie faktury
   nie cofa poprawki.
4. **Lista dokumentów**: znak ⚠ przy numerze i kolumna „Wymaga uwagi”
   (sortowanie, autofiltr, edycja w komórce).
5. **Ewidencje**: dokument z oznaczeniem jest na liście „Dokumenty do ujęcia”
   rejestru VAT także wtedy, gdy nie ma stopki VAT (bez oznaczenia dokument
   bez stopki nie dotyczy ewidencji), a ujęty w całości ma stan „do
   sprawdzenia”. Wpis zbiorczy do ewidencji VAT, księgi i ewidencji przychodów
   pomija go z powodem; pojedynczy wpis użytkownik może zatwierdzić.
6. Testy: `KsefApiSqlTests` (pięć faktur naraz, w tym cztery błędne),
   `VatEntryCalculatorTests.Attention_*`, `KpirEntryCalculatorTests`,
   `DocumentDesktopTests.Documents_AttentionStaysUntilUserClearsIt`,
   `KsefScreenTests`.

## 11. Powiązanie dokumentów z fakturami ze skrzynki (2026-12-23)

Polecenie właściciela 2026-12-23: „Są dokumenty, które są też w KSeF, a nie mają
nr KSeF. Do takiej sytuacji w ogóle nie powinno dojść. […] Pilnuj spójności danych.”

**Przyczyna.** Dokument mógł powstać z innego źródła niż KSeF (JPK_FA nie zawiera
numeru KSeF, FakturaXL go podaje). „Dodaj do dokumentów” umiało tylko zastąpić całą
treść, a dokument ujęty w ewidencji VAT albo poprawiony ręcznie odrzucało w całości —
razem z numerem KSeF i powiązaniem. Aktualizacja z FakturaXL bez numeru KSeF
kasowała numer, który dokument już miał.

**Zasady.** Regułę dopasowania ma wyłącznie `KsefDocumentLinks`:

| Faktura w skrzynce i dokument | Co robi program |
| --- | --- |
| ten sam numer KSeF, wystawca zgodny | wiąże sam; treści dokumentu nie zmienia |
| dokument bez numeru KSeF; ten sam wystawca, numer, data wystawienia, kwota brutto i waluta | proponuje; numer dopisuje po zatwierdzeniu przez użytkownika |
| ten sam wystawca i numer, ale inna data, kwota albo waluta; kilka możliwości; inny wystawca przy tym samym numerze KSeF | nie wiąże; podaje różnicę, rozstrzyga użytkownik |

1. Powiązanie po numerze KSeF wykonuje każdy zapis dokumentu, każdy import
   (FakturaXL, JPK, stary program) i usługa Operations po pobraniu z KSeF.
2. **Naprawa**: DOKUMENTY → Faktury z KSeF → „Powiąż z dokumentami”. Program pokazuje,
   co zrobi, wraz z pytaniami o skutki (np. miesiąc z wysłanym JPK), i zapisuje po
   zgodzie. Numer dopisuje `DocumentWriter.AssignKsef` — z historią zmian i bez zmiany
   reszty dokumentu. API: `POST …/ksef/documents/links/preview` i `…/links`.
3. Zmiana albo usunięcie numeru KSeF w powiązanym dokumencie wymaga zgody
   (pytanie `ksef_link`); powiązanie wtedy znika, a faktura wraca do niedodanych.
4. FakturaXL i import ze starego programu nie kasują numeru KSeF. Inny numer
   w FakturaXL niż w dokumencie to problem przy tym dokumencie, bez zapisu.
5. Samo powiązanie nie oznacza, że treść dokumentu pochodzi z KSeF — o tym świadczy
   historia (`ksef-`). Dlatego nie blokuje importu JPK.
6. Program nie porównuje jeszcze kwoty i daty dokumentu z fakturą, gdy numer KSeF
   jest ten sam: wiąże je i różnicy nie zgłasza.

Testy: `KsefApiSqlTests`, `FakturaXlSqlTests`,
`KsefDesktopTests.Ksef_BadgeCountsMissingAndLinkAsksFirst`.

## 12. Kiedy to ta sama faktura i co przechodzi z pliku (2026-12-24)

**Ta sama faktura** (decyzja właściciela 2026-12-24, przegląd kodu, G1). „Dodaj do
dokumentów” zastępuje dokument bez numeru KSeF tylko wtedy, gdy zgadza się wystawca,
numer, **data wystawienia i kwota brutto**. Wcześniej faktura „1” z 2026 r. mogła
zastąpić fakturę „1” z 2025 r.

- Przy różnicy powstaje osobny dokument, a „Wymaga uwagi” podaje datę i kwotę tamtego.
- Dokument z własną treścią (poprawiony ręcznie, ujęty w ewidencji) program zastępuje
  po zgodzie użytkownika (od 2026-12-31, ADR-092 §11.30).
- Brak daty albo kwoty w dokumencie nie jest różnicą. Bez kwoty w nagłówku program
  porównuje sumę stopki VAT. Stopki w złotych nie porównuje z fakturą walutową.
- Gdy nagłówek ma kwotę, rozstrzyga nagłówek: dokument na 246 zł ze stopką 123 zł nie jest
  fakturą na 123 zł (przegląd `98c977d`, R08). Tylko przy korekcie wystarcza zgodna stopka,
  bo nagłówek może mieć kwotę po zmianie, a stopka różnicę.
- Ten sam numer KSeF rozstrzyga zawsze, bez porównywania.
- Regułę ma wyłącznie `SameInvoice`, wspólna z FakturaXL (ADR-053). Powiązanie bez
  zmiany treści (pkt 11) wymaga dodatkowo, żeby dokument miał datę i kwotę.

**Co przechodzi z pliku FA(3)** (C1). Wcześniej te dane ginęły bez uwagi:

- wszystkie terminy płatności, także opisowe („14 dni od otrzymania faktury”). Przy
  kilku terminach kwota raty zostaje pusta, bo faktura jej nie podaje,
- zapłaty częściowe z datą, kwotą i formą,
- wszystkie faktury korygowane, a przy nich typ skutku korekty, okres, poprawny numer
  i kwota przed korektą. Typ skutku podpowiada miesiąc w ewidencji VAT (ADR-069 §7.12),
- kurs waluty pozycji i kurs faktury zaliczkowej.

Kursu sprzed korekty (`KursWalutyZK`) dokument nie ma gdzie zapisać, więc podaje go
„Wymaga uwagi”.

Testy: `Review20261224SqlTests` (C1, G1), `KsefTests`.

**Dokument bez wystawcy** (przegląd `98c977d`, R21). Dokument wpisany ręcznie może nie
mieć wystawcy. Wcześniej import go nie rozpoznawał i zakładał drugi. Teraz program szuka
także po sprzedawcy, a przy sprzedaży bez wpisanych stron — po rodzaju dokumentu
(`SameInvoice.Unsigned`). Numer, data i kwota muszą się zgadzać. Wystawcy program sam nie
wpisuje, bo przy samofakturowaniu wystawia nabywca:

- „Powiąż z dokumentami” pokazuje taki dokument z dopiskiem „bez wystawcy”. Po zgodzie
  dopisuje numer KSeF i wystawcę z faktury; przy samofakturowaniu wystawca zostaje pusty.
- „Dodaj do dokumentów”, FakturaXL i JPK_FA nie zmieniają dokumentu ani nie zakładają
  drugiego. Mówią, co uzupełnić.
- JPK_V7 przypisuje wiersz ewidencji do tego dokumentu (po sprzedawcy, numerze i dacie)
  i podaje go w ostrzeżeniach.

Testy: `Review98c977dSqlTests` (R21), `KsefApiSqlTests`, `KsefDesktopTests`.

## 13. Data z faktury, kontrola skrótu i nowy adres logowania (2026-12-26)

Polecenie właściciela 2026-12-26, po porównaniu z programem eLiczydło (MIT).

1. **Data wystawienia pochodzi z faktury (`P_1`)**, a z metadanych paczki tylko
   wtedy, gdy pliku nie da się odczytać. Od 17 do 22 grudnia 2026 KSeF podawał
   w `_metadata.json` datę, według której wyszukiwano faktury (dziennik zmian API
   2.11.1). Migracja `KsefInvoiceHashAdr055` poprawia faktury już pobrane.
2. **Kontrola skrótu.** Program liczy SHA-256 pobranego pliku i porównuje ze
   skrótem z KSeF (`ksef.Invoices.HashMatches`; pusto — KSeF skrótu nie podał).
   Niezgodna faktura zapisuje się jak każda inna i nie zatrzymuje pozostałych.
   Lista podaje ją pod tabelą i w kolumnie „Plik zgodny z KSeF”, a dokument
   dostaje oznaczenie „Wymaga uwagi”.
3. **Stan logowania** program sprawdza pod `GET /auth/rev2/{numer}`. Dotychczasowy
   adres MF wyłączy 15 czerwca 2027.

## 14. Forma płatności (2026-12-29)

Faktura z samą formą płatności (bez terminu i zapłaty) zachowuje ją
w dokumencie. Program czyta też inną formę płatności z opisem wystawcy
(`PlatnoscInna`, `OpisPlatnosci`), a zapłata częściowa ma tylko własną formę.
Reguła i sprawa faktur dodanych wcześniej: ADR-049 §7.3.

## 15. Faktury zaliczkowe rozliczane fakturą końcową (2026-12-29)

„Dodaj do dokumentów” zapisuje każdą zaliczkę z elementu `FakturaZaliczkowa`:
jej numer KSeF albo numer. Dokument zaliczki program wiąże od razu albo później,
gdy pojawi się w bazie. Reguła, zakładka „Zaliczki” i sprawa faktur dodanych
wcześniej: ADR-049 §7.4.
