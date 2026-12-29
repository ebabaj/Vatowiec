# ADR-049: tabele dokumentów (model danych faktury)

Data: 2026-11-28. **Status: PRZYJĘTY i wdrożony w zakresie bazy danych
2026-11-29** (pkt 7). API, ekrany, import i budowa pliku XML to kolejne kroki.

Źródła:

- arkusz właściciela `Vatowiec_ADR-049_tabele.xlsx` (poza repozytorium — nie jest śledzony)
  i jego odpowiedzi z 2026-11-28;
- oficjalny schemat FA(3):
  `http://crd.gov.pl/wzor/2025/06/25/13775/schemat.xsd` wraz ze schematem
  typów `ElementarneTypyDanych_v10-0E.xsd`, odczytane 2026-11-27/28.

Powiązane: ADR-014 (osobna baza każdej firmy), ADR-017/019 (audyt), ADR-018
(kartoteka kontrahentów), ADR-048 (kursy walut, kopia kursu w dokumencie).

Diagram tabel i powiązań: [ADR-049-diagram.html](ADR-049-diagram.html). Otwórz
go w przeglądarce.

## 1. Cel

Projektujemy w SQL tabele dokumentów. Z danych w tabelach musi się dać
zbudować plik XML według wzoru FA(3) i wysłać go do KSeF. Projekt nie zależy
od tego, skąd dokument pochodzi. Pobieranie, wysyłanie i księgowanie to
osobne kroki.

**Plik XML z KSeF jest dowodem treści faktury** (decyzja właściciela
z 2026-11-28, po analizie Codexa — ADR-049-raport-analizy.md).

- Pliki wysłane i pobrane z KSeF będą zapisane w całości w osobnych
  tabelach integracji z KSeF.
- Te tabele zaprojektujemy przy tamtym kroku. Nie są częścią tabel
  dokumentów (decyzja z 2026-11-29).
- Tabele dokumentów są kopią roboczą do list, wyszukiwania, księgowania
  i budowy pliku przed wysyłką.
- Późniejsze zmiany kartoteki i słowników nie zmieniają treści faktury
  zapisanej w KSeF.

Wydruki, skany i inne załączniki dokumentów opracujemy w kolejnych krokach.

Tabele nie muszą więc mieścić wszystkich pól FA(3). Mieszczą to, czego
Vatowiec potrzebuje do pracy i do wysyłki. Niżej są pola FA(3), których
tabele świadomie nie przechowują. W pobranych fakturach zostają w pliku
z KSeF, a Vatowiec nie wpisuje ich do wysyłanych:

- dane kontaktowe stron (e-mail, telefon);
- numer klienta (`NrKlienta`) i `IDNabywcy`;
- GLN w adresie;
- znacznik rachunku własnego banku (`RachunekWlasnyBanku`);
- załącznik do faktury (`Zalacznik`).

## 2. Zasady

1. **Dokument zapisujemy tak, jak go wystawiono.** Baza nie sprawdza zgodności
   kwot. Błąd poprawia korekta wystawcy.
2. **Klasyfikacje są słownikami edytowanymi przez użytkownika** (rodzaje
   dokumentów, stawki i kategorie VAT, role stron, rodzaje opisów i powiązań).
   - Słowniki nie mają wersji. Zmiana wpisu działa od razu, także na
     dokumenty jeszcze niewysłane, i jest to zamierzone.
   - Program jest dla użytkownika, który wie, co robi (decyzja właściciela
     z 2026-11-28).
3. **Wartości ze wzoru FA(3) nie mają w bazie zamkniętych list (CHECK).** Wzór
   może się zmienić, np. może dojść nowy rodzaj korekty. Nazwy pól FA(3)
   przechowujemy w słownikach, a nie w kodzie, tam gdzie to możliwe
   (`ref.VatFaMappings`).
4. **Słowniki `ref.*` są w bazie każdej firmy.** Firma może je edytować,
   a pozycje i stopka mają do nich powiązania (FK). Decyzja właściciela
   z 2026-11-28. ADR-048 dotyczy danych publicznych, wspólnych dla wszystkich
   firm, np. kursów NBP.
5. **Ustawienia z kartoteki są kopiowane do pozycji przy zapisie.** Kolejność
   podpowiedzi: pozycja, potem towar, potem grupa, potem grupa nadrzędna. Zmiana
   kartoteki nie zmienia zapisanych dokumentów.
6. **Nagłówek ma tylko pola wybrane przez właściciela.** Pozostałe informacje
   z faktury trafiają do tabel zależnych, głównie do dodatkowych opisów
   (pkt 3.8).
7. **Wymagalność pól jest ograniczona do minimum** (decyzja właściciela
   z 2026-11-29).
   - Nagłówek jest wspólny dla wielu rodzajów dokumentów. Pola wymagane przez
     fakturę nie są wymagane w bazie.
   - Vatowiec jest narzędziem dla użytkownika, który wie, co robi. Nie
     prowadzi go za rękę i nie wymusza wypełnienia pól.
   - Braki pól wymaganych przez FA(3) wychodzą dopiero przy budowie pliku
     do wysyłki, w walidacji ze schematem.
   - Schematy księgowania i podpowiedzi to sprawa kolejnej wersji.
   - Zasada dotyczy wszystkich tabel. Wymagane są tylko:
     - klucz i powiązanie z dokumentem albo z tabelą nadrzędną;
     - pole, które mówi, czym jest wiersz: rodzaj, rola, kategoria, kod
       albo symbol słownika, nazwa towaru, kontrahent w roli, rachunek;
     - kolumny techniczne oraz znaczniki `bit` z wartością domyślną 0;
     - w pliku dokumentu: zawartość, suma kontrolna i rozmiar, bo plik jest
       treścią wiersza.
   - Wszystkie pozostałe kolumny, także kwoty, nazwy w słownikach i wartości
     opisów, mogą być puste.

## 3. Tabele

### 3.1. doc.Documents — nagłówek

Wymagane są tylko identyfikator, rodzaj dokumentu i kolumny techniczne
(zasada 7). Wszystkie pozostałe pola mogą być puste.

1. **Identyfikator** (`Id`, `int IDENTITY`) — klucz główny.
2. **Numer KSeF** (`KsefNumber`, `varchar(36)`, może być pusty) — unikalny,
   gdy jest wypełniony. Według schematu numer ma 35 albo 36 znaków.
3. **Rodzaj dokumentu** (`DocumentKindId`, `int`, wymagany) — ze słownika
   `doc.DocumentKinds`. Rodzaj wyznacza też kierunek dokumentu i pole
   `RodzajFaktury` w FA(3).
   Jedyne wymagane pole biznesowe, bo mówi, czym jest dokument.
4. **Waluta** (`CurrencyCode`, `char(3)`, może być pusta) — pole `KodWaluty`.
   Powiązanie z `ref.Currencies`.
5. **Autor dokumentu** (`AuthorContractorId`, `int`, może być pusty;
   w arkuszu: `Issuer`) — powiązanie z kartoteką kontrahentów.
   - Wskazuje kontrahenta, który faktycznie wytworzył i wystawił dokument
     (decyzja właściciela z 2026-11-29). Nie zależy od tego, kto jest
     wystawcą w rozumieniu ustawy ani czy w pliku jest `Podmiot3`.
   - Nazwa „autor”, a nie „wystawca”, bo „wystawca” ma w ustawie i w FA(3)
     własne znaczenie. W audycie jest też już `ActorIssuerId`.
   - Przykłady:
     - zwykła faktura — sprzedawca;
     - samofakturowanie (`P_17 = 1`) — nabywca;
     - faktura wystawiona w imieniu sprzedawcy przez inny podmiot, np.
       biuro — ten podmiot;
     - dowód wewnętrzny, polecenie księgowania, własne zamówienie — Twoja
       firma (0);
     - wyciąg bankowy — bank.
   - Kolumna nie trafia do pliku XML. Służy do list i do wyszukiwania
     duplikatów, bo numer dokumentu pochodzi z numeracji autora.
   - Jest niezależna od tabeli stron:
     - rola „wystawca faktury” (InvoiceIssuer, `Podmiot3` z rolą 5) jest
       w tabeli stron tylko wtedy, gdy na fakturze są dane podmiotu
       wystawiającego ją w imieniu podatnika;
     - według schematu ta rola nie dotyczy samofakturowania. Gdy fakturę
       wystawia nabywca, wynika to tylko ze znacznika `P_17` (opis SELFBILL,
       pkt 3.8).
6. **Data wystawienia** (`IssueDate`, `date`, może być pusta) — pole `P_1`.
7. **Miejsce wystawienia** (`IssuePlace`, `nvarchar(256)`, może być puste)
   — pole `P_1M`.
8. **Numer dokumentu** (`Number`, `nvarchar(256)`, może być pusty) — pole
   `P_2`.
9. **Data dostawy lub wykonania usługi** (`SaleDate`, `date`, może być
   pusta) — pole `P_6`. Przy fakturze zaliczkowej to data otrzymania zapłaty.
10. **Okres od–do** (`PeriodFrom`, `PeriodTo`, `date`, mogą być puste) — pola
    `OkresFa/P_6_Od` i `OkresFa/P_6_Do`.
11. **Kwota należności ogółem** (`TotalAmount`, `decimal(18,2)`, może być
    pusta)
    - Pole `P_15`, zapisane tak, jak na dokumencie (decyzja z 2026-11-28).
    - Przy korekcie jest to zmiana kwoty względem faktury korygowanej.
12. **Data nadania numeru KSeF** (`KsefAssignedAt`, `datetimeoffset(7)`,
    może być pusta).
13. **Data otrzymania** (`ReceivedDate`, `date`, może być pusta).
14. **Uwagi** (`Notes`, `nvarchar(2000)`, mogą być puste) — notatka firmy,
    nie trafia na fakturę.
15. **Numer do wyszukiwania duplikatów** (`NumberNormalized`,
    `nvarchar(256)`, pusty, gdy nie ma numeru) — numer wielkimi literami
    i bez spacji. Kolumna wyliczana przez SQL Server (`PERSISTED`), więc
    zawsze zgadza się z numerem.
16. **Krótki opis** (`Description`, `nvarchar(256)`, może być pusty)
    — np. „Energia elektryczna — listopad”.
    - Widoczny na liście dokumentów bez otwierania pozycji.
    - Nie trafia na fakturę. Uwagi (kolumna 14) zostają osobną, dłuższą
      notatką firmy (decyzja właściciela z 2026-11-29, za sugestią Codexa).
17. **Numer ewidencyjny** (`InternalNumber`, `nvarchar(100)`, może być
    pusty) — numer nadany przez Vatowca, niezależny od numeru autora
    (kolumna 8).
    - Decyzja właściciela z 2026-11-29: numer jest potrzebny przy
      niektórych rodzajach dokumentów i ma być konfigurowalny.
    - Czy rodzaj dokumentu ma numer ewidencyjny i jak on wygląda, ustala
      seria numeracji przypisana do rodzaju (pkt 3.2 i 3.2a).
    - Użytkownik może numer poprawić ręcznie.
18. **Daty utworzenia i zmiany** (`CreatedAtUtc`, `UpdatedAtUtc`,
    `datetimeoffset(7)`, wymagane).
19. **Znacznik wersji** (`RowVersion`, `rowversion`).

Usunięte z nagłówka w porównaniu z poprzednią wersją:

- kierunek — przeniesiony do słownika rodzajów;
- źródło — decyzja z 2026-11-28;
- kontrahent — zastąpiony przez autora dokumentu i tabelę stron;
- adnotacje, znaczniki i dane korekty — przeniesione do tabel zależnych
  (pkt 3.6–3.9).

### 3.2. doc.DocumentKinds — słownik rodzajów dokumentów

1. `Id`, `int IDENTITY`.
2. **Symbol** (`Symbol`, `nvarchar(16)`, wymagany, unikalny).
3. **Nazwa** (`Name`, `nvarchar(100)`, może być pusta).
4. **Kierunek** (`Direction`, `varchar(16)`, wymagany) — `Sale`, `Purchase`
   albo `Internal`. To wartość wewnętrzna Vatowca, więc ma CHECK. Zostaje
   wymagany, bo razem z symbolem mówi, czym jest rodzaj.
5. **Rodzaj faktury FA(3)** (`InvoiceKind`, `varchar(16)`, może być pusty)
   — wartość pola `RodzajFaktury`, bez zamkniętej listy w bazie.
6. **Rodzaj korekty** (`CorrectionKindId`, `int`, może być pusty)
   - Wskazuje w tym samym słowniku rodzaj używany do korygowania tego
     rodzaju, np. FS wskazuje FKS.
   - Kierunek: dokument pierwotny wskazuje korektę (decyzja z 2026-11-28).
7. **Seria numeracji** (`NumberingSeriesId`, `int`, może być pusta) — ze
   słownika `doc.NumberingSeries` (pkt 3.2a).
   - Pusta oznacza, że dokumenty tego rodzaju nie dostają numeru
     ewidencyjnego.
   - Kilka rodzajów może mieć wspólną serię, np. FZ i FKZ w jednym
     rejestrze zakupów.
8. **Aktywny** (`IsActive`, `bit`, wymagany).
9. Kolumny techniczne: `CreatedAtUtc`, `UpdatedAtUtc`, `RowVersion`.

Dane startowe pochodzą z arkusza. Zgodnie z decyzją kolumna 6 jest
wypełniona przy dokumencie pierwotnym, a nie przy korekcie:

- FS — faktura sprzedaży, VAT, korekta: FKS;
- FKS — korekta faktury sprzedaży, KOR;
- FZS — faktura zaliczkowa sprzedaży, ZAL, korekta: FKZS;
- FKZS — korekta faktury zaliczkowej sprzedaży, KOR_ZAL;
- FRS — faktura rozliczeniowa sprzedaży, ROZ, korekta: FKRS;
- FKRS — korekta faktury rozliczeniowej sprzedaży, KOR_ROZ;
- FUS — faktura uproszczona sprzedaży, UPR;
- FZ — faktura zakupu, VAT, korekta: FKZ;
- FKZ — korekta faktury zakupu, KOR;
- FZZ — faktura zaliczkowa zakupu, ZAL, korekta: FKZZ;
- FKZZ — korekta faktury zaliczkowej zakupu, KOR_ZAL;
- FRZ — faktura rozliczeniowa zakupu, ROZ, korekta: FKRZ;
- FKRZ — korekta faktury rozliczeniowej zakupu, KOR_ROZ;
- FUZ — faktura uproszczona zakupu, UPR;
- rodzaje bez wartości FA(3):
  - RS — rachunek sprzedaży;
  - RZ — rachunek zakupu;
  - RF — raport fiskalny;
  - DW — dowód wewnętrzny;
  - NKO — nota obciążeniowa wystawiona;
  - NKR — nota obciążeniowa otrzymana;
  - WB — wyciąg bankowy;
  - LP — lista płac;
  - POL — polisa ubezpieczeniowa;
  - PK — polecenie księgowania;
  - SAD — dokument celny;
  - FRR — faktura VAT RR, korekta: FKRR;
  - FKRR — korekta faktury VAT RR;
  - dopisane z powodu decyzji z pkt 3.9a (zamówienie w zakresie
    minimalnym, 2026-11-29):
    - ZS — zamówienie sprzedaży, kierunek „sprzedaż”;
    - ZZ — zamówienie zakupu, kierunek „zakup”.

### 3.2a. doc.NumberingSeries — serie numeracji ewidencyjnej (nowa)

Propozycja do decyzji właściciela z 2026-11-29 o konfigurowalnym numerze
ewidencyjnym.

1. `Id`, `int IDENTITY`.
2. **Symbol** (`Code`, `nvarchar(16)`, wymagany, unikalny).
3. **Nazwa** (`Name`, `nvarchar(100)`, może być pusta), np. „Rejestr
   zakupów”.
4. **Wzór numeru** (`Pattern`, `nvarchar(100)`, może być pusty), np.
   `RZ/{RRRR}/{NR:5}` daje `RZ/2026/00042`.
   - Znaczniki we wzorze:
     - `{NR}` — kolejny numer;
     - `{NR:n}` — kolejny numer uzupełniony zerami do n cyfr;
     - `{RRRR}` i `{RR}` — rok;
     - `{MM}` — miesiąc;
     - `{SYMBOL}` — symbol rodzaju dokumentu.
   - Pusty wzór oznacza sam kolejny numer.
5. **Zerowanie numeracji** (`ResetPeriod`, `varchar(16)`, może być pusty)
   — `None`, `Year` albo `Month`. Pusty oznacza `None`.
6. **Data dokumentu dla numeracji** (`DateSource`, `varchar(16)`, może być
   pusta) — `IssueDate`, `ReceivedDate` albo `SaleDate`.
   - Wyznacza rok i miesiąc we wzorze oraz okres zerowania.
   - Pusta oznacza datę wystawienia.
   - Rejestr zakupów zwykle numeruje się po dacie otrzymania.
   - Gdy dokument nie ma tej daty, liczy się dzień dzisiejszy w Polsce, niezależnie od strefy czasowej
     serwera (przegląd `98c977d`, R29).
7. **Aktywna** (`IsActive`, `bit`, wymagany).
8. Kolumny techniczne: `CreatedAtUtc`, `UpdatedAtUtc`, `RowVersion`.

Kolumny 5 i 6 przyjmują wartości wewnętrzne Vatowca, więc mają CHECK.

**doc.NumberingCounters — liczniki serii (techniczna)**

1. `Id`.
2. **Seria** (`NumberingSeriesId`, wymagana).
3. **Okres** (`PeriodKey`, `int`, wymagany): 0 bez zerowania, `2026` przy
   zerowaniu rocznym, `202611` przy miesięcznym.
4. **Ostatni numer** (`LastNumber`, `int`, wymagany).
5. `RowVersion`.

Licznik jest unikalny dla pary seria i okres. Nadanie numeru zwiększa
licznik w tej samej transakcji co zapis dokumentu, więc dwa stanowiska nie
dostaną tego samego numeru (DOC-005).

Od 2026-12-26 ten sam słownik podaje też wzór **numeru dokumentu** (osobna kolumna rodzaju dokumentu `DocumentNumberSeriesId`), bez licznika —
[ADR-092 §11.23](ADR-092-uklad-lista-i-szczegoly.md).

Na później, przy implementacji, bez wpływu na tabele:

- kiedy program nadaje numer (przy zapisie czy na polecenie);
- co się dzieje z numerem po zmianie daty albo rodzaju dokumentu;
- czy usunięcie dokumentu zostawia lukę w numeracji;
- przenumerowanie serii na polecenie użytkownika.

### 3.3. doc.DocumentLines — pozycje

1. `Id`, `int IDENTITY`.
2. **Dokument** (`DocumentId`, `int`, wymagany).
3. **Numer pozycji** (`LineNumber`, `int`, może być pusty) — pole
   `NrWierszaFa`. Kolejność pozycji: numer, potem `Id`.
4. **Towar z kartoteki** (`ProductId`, `int`, może być pusty) — powiązanie
   z `core.Products`.
5. **Nazwa** (`Name`, `nvarchar(512)`) — pole `P_7`.
6. **Jednostka miary** (`Unit`, `nvarchar(256)`) — pole `P_8A`. Długość
   zwiększona z 32 do limitu FA(3) (decyzja z 2026-11-28).
7. **Ilość** (`Quantity`, `decimal(22,6)`) — pole `P_8B`.
8. **Cena jednostkowa netto** (`UnitPriceNet`, `decimal(22,8)`) — pole
   `P_9A`.
9. **Cena jednostkowa brutto** (`UnitPriceGross`, `decimal(22,8)`) — pole
   `P_9B`. Dwie kolumny zamiast jednej (decyzja z 2026-11-28).
10. **Kategoria VAT** (`VatCategoryId`, `int`).
11. **Stawka VAT** (`VatRateId`, `int`). Kod `P_12` dla pozycji wynika
    z kategorii i stawki przez `ref.VatFaMappings`.
12. **Kategoria księgowa** (`AccountingCategoryId`, `int`).
13. **Wartość netto** (`NetAmount`, `decimal(18,2)`) — pole `P_11`.
14. **Kwota VAT** (`VatAmount`, `decimal(18,2)`) — pole `P_11Vat`.
15. **Wartość brutto** (`GrossAmount`, `decimal(18,2)`) — pole `P_11A`.

Pozostałe pola `FaWiersz` (decyzja z 2026-11-28: kolumny w pozycji):

16. **Unikalny numer wiersza** (`LineUid`, `nvarchar(50)`) — pole `UU_ID`.
17. **Data dostawy dla wiersza** (`LineSaleDate`, `date`) — pole `P_6A`.
    Według schematu wypełnia się je, gdy poszczególne pozycje mają różne
    daty.
18. **Indeks** (`ProductIndex`, `nvarchar(50)`) — pole `Indeks`, czyli
    wewnętrzny kod towaru albo dodatkowy opis. Domyślnie symbol towaru
    z kartoteki.
19. **GTIN** (`Gtin`, `nvarchar(20)`) — pole `GTIN`.
20. **PKWiU** (`Pkwiu`, `nvarchar(50)`) — pole `PKWiU`.
21. **CN** (`Cn`, `nvarchar(50)`) — pole `CN`.
22. **PKOB** (`Pkob`, `nvarchar(50)`) — pole `PKOB`.
23. **Rabat** (`Discount`, `decimal(22,8)`) — pole `P_10`, czyli kwota opustu
    nieuwzględniona w cenie jednostkowej.
24. **Stawka OSS** (`OssVatRate`, `decimal(9,6)`) — pole `P_12_XII`, stawka
    w procedurze OSS.
25. **Załącznik nr 15** (`Annex15`, `bit`, wymagany, domyślnie 0) — pole
    `P_12_Zal_15`.
26. **Kwota akcyzy** (`ExciseAmount`, `decimal(18,2)`) — pole `KwotaAkcyzy`.
27. **Oznaczenie GTU** (`GtuCodeId`, `int`) — ze słownika `ref.GtuCodes`.
    Pole `GTU`.
28. **Oznaczenie procedury** (`ProcedureCodeId`, `int`) — ze słownika
    `ref.ProcedureCodes`. Pole `Procedura`.
29. **Stan przed korektą** (`IsBeforeCorrection`, `bit`, wymagany,
    domyślnie 0) — pole `StanPrzed`.
    - Oznacza wiersz z danymi „przed korektą” na fakturze korygującej.
    - Wiersze „przed” i „po” są według schematu osobnymi pozycjami z odrębną
      numeracją.

Kolumny 3–24 oraz 26–28 mogą być puste. Kolumny 25 i 29 to znaczniki
z wartością domyślną 0.

Pozycje dokumentu zamówienia (pkt 3.9a) też są w tej tabeli. Przy budowie
części `Zamowienie` faktury zaliczkowej:

- odpowiadają polom `ZamowienieWiersz` z końcówką „Z”, np. `P_7Z`, `P_8BZ`,
  `P_9AZ`, `P_11NettoZ`, `P_11VatZ`, `GTUZ`, `StanPrzedZ`;
- numer pozycji to `NrWierszaZam`;
- pozycja zamówienia nie ma w FA(3) ceny brutto, wartości brutto, daty
  dostawy, rabatu ani kursu;
- schemat dopuszcza dla zamówienia węższą listę procedur (bez `I_42`
  i `I_63`), ale słownik procedur jest wspólny.

Kody z kolumn 18–22 i 27 są podpowiadane z kartoteki towarów (pkt 3.4)
i kopiowane do pozycji przy zapisie. GTU może też pochodzić z grupy towarów.

Kurs waluty dla wiersza trafi do tabeli kursów dokumentu (pkt 3.10).

Ustalenia z omówienia pozycji (2026-11-29):

- **Kilka kategorii VAT na jednej fakturze jest możliwe.** FA(3) ma osobne
  pola sum dla każdej kategorii. Dlatego kategoria jest w pozycji
  i w każdym wierszu stopki VAT.
- **Większość dokumentów będzie miała tylko stopkę VAT, bez pozycji.** Model
  to dopuszcza. Fakturę do wysyłki bez pozycji zatrzyma dopiero walidacja
  przy budowie pliku.
- **Kategoria księgowa dokumentu bez pozycji** — odłożona do projektu
  ewidencji (etap księgowania). Na razie jest tylko w pozycji i w kartotece.
- **Rodzaju „towar albo usługa” w pozycji nie dodajemy.** Tam, gdzie
  przepisy rozróżniają towar i usługę, robią to kategorie VAT, np. WDT
  i usługi z art. 100. Specyfikację (§8) trzeba w tym miejscu poprawić.
- **Pozycji korekty nie łączymy kolumną z pozycją korygowaną.** Służy do tego
  `UU_ID` (`LineUid`) albo numer pozycji.

**ref.GtuCodes i ref.ProcedureCodes — słowniki oznaczeń**

Oba słowniki mają kolumny `Id`, `Code` (`varchar(32)`, unikalny), `Name`
(`nvarchar(256)`) i `IsActive`. Są edytowane przez użytkownika i nie mają
zamkniętej listy w bazie.

Dane startowe pochodzą z obecnego schematu FA(3):

- GTU: od `GTU_01` do `GTU_13`;
- procedury: `WSTO_EE`, `IED`, `TT_D`, `I_42`, `I_63`, `B_SPV`,
  `B_SPV_DOSTAWA`, `B_MPV_PROWIZJA`.

Startowe nazwy to opisy ze schematu. Na przykład GTU_01 ma opis „Dostawa
towarów, o których mowa w § 10 ust. 3 pkt 1 lit. a rozporządzenia…”.
Użytkownik może je skrócić.

### 3.4. Kartoteka towarów i kategorie księgowe

**core.Products — towary i usługi**

1. `Id`.
2. Symbol (`Code`, `nvarchar(64)`, może być pusty).
3. Nazwa (`Name`, `nvarchar(512)`, wymagana).
4. Grupa (`ProductGroupId`, może być pusta).
5. Towar albo usługa (`ProductType`, `varchar(16)`, może być pusty; CHECK
   na wartości, gdy jest wypełniony).
6. Jednostka (`Unit`, `nvarchar(256)`).
7. Domyślna stawka VAT (`VatRateId`).
8. **Domyślna kategoria VAT** (`VatCategoryId`, może być pusta) — dodana
   2026-11-29.
   - Niektóre towary i usługi same wyznaczają kategorię, np. usługi
     turystyki i towary używane w procedurze marży.
   - Inne kategorie (WDT, eksport, usługi z art. 100) zależą od transakcji.
     Wtedy użytkownik zmienia podpowiedź w pozycji.
9. Kategoria księgowa (`AccountingCategoryId`).
9. Aktywny (`IsActive`).
10. Kody domyślne dla pozycji: `Gtin` (`nvarchar(20)`), `Pkwiu`, `Cn`,
    `Pkob` (`nvarchar(50)`) — decyzja z 2026-11-28.
11. Domyślne GTU (`GtuCodeId`).

**core.ProductGroups — grupy towarów, wielopoziomowe**

1. `Id`.
2. Symbol (`Code`, `nvarchar(16)`, wymagany).
3. Nazwa (`Name`, `nvarchar(100)`, może być pusta).
4. Grupa nadrzędna (`ParentId`).
5. Stawka VAT (`VatRateId`).
6. Kategoria VAT (`VatCategoryId`).
7. Kategoria księgowa (`AccountingCategoryId`).
8. Aktywna (`IsActive`).
9. Domyślne GTU (`GtuCodeId`).

**ref.AccountingCategories — kategorie księgowe**

1. `Id`.
2. Kod (`Code`, `nvarchar(16)`, wymagany).
3. Opis (`Name`, `nvarchar(100)`, może być pusty).
4. Konto (`Account`, `nvarchar(16)`, może być puste).
5. Aktywna (`IsActive`).

### 3.5. Stopka VAT i słowniki VAT

**doc.DocumentVatSummaries — stopka VAT**

1. `Id`, `int IDENTITY`.
2. Dokument (`DocumentId`, wymagany).
3. Kategoria VAT (`VatCategoryId`, wymagana).
4. Stawka VAT (`VatRateId`, może być pusta).
5. Wartość netto (`NetAmount`, `decimal(18,2)`, może być pusta).
6. Kwota VAT (`VatAmount`, `decimal(18,2)`, może być pusta).
7. Kwota VAT w złotych (`VatAmountPLN`, `decimal(18,2)`, może być pusta).

Zasady (omówienie stopki z 2026-11-29):

- Do której pary pól `P_13_x`/`P_14_x`/`P_14_xW` trafia wiersz, wynika
  z `ref.VatFaMappings`.
- **Marża:** pole `P_13_11` to według schematu „suma wartości sprzedaży”,
  czyli kwota z VAT w środku. W wierszu marży kolumna „wartość netto”
  przechowuje więc całą wartość sprzedaży, a kwota VAT jest pusta.
- **Kilka wierszy dla tego samego pola FA(3)** baza dopuszcza. Przy budowie
  pliku XML ich kwoty się sumują.
- **Stawka przy imporcie z KSeF:** pole `P_13_1` obejmuje 23% i 22%, a `P_13_2`
  obejmuje 8% i 7%. Stawki nie da się więc odczytać z samej stopki. Program
  ustali ją z kodów `P_12` w pozycjach albo z proporcji kwot. To sprawa
  importu, na później.
- **Nie przechowujemy:**
  - brutto na stawkę, bo FA(3) go nie ma, a kwota ogółem jest
    w nagłówku;
  - netto w złotych, bo to dane ewidencji.
- **Kurs przeliczenia VAT na złote** dla całego dokumentu jest w tabeli
  kursów, z rodzajem DOCUMENT (pkt 3.10).

**ref.VatRates — stawki**

- Kolumny: `Id`, `Code` (`varchar(16)`, unikalny), `Rate` (`decimal(5,2)`,
  może być pusta), `Name`, `IsActive`.
- Dane startowe: 23, 22, 8, 7, 5, 4 (ryczałt dla taksówek), 0, ZW
  (zwolniony), NP (nie podlega) i OO (odwrotne obciążenie). Stawkę 3% z arkusza
  usunąłem (decyzja z 2026-11-28).
  - Wyliczenie stawek w schemacie (`TStawkaPodatku`) nadal ma wartość `3`.
    To prawdopodobnie dawny ryczałt dla taksówek, zostawiony dla korekt
    starych faktur.
  - Gdy będzie potrzebna, użytkownik dopisze ją do słownika.
- Nazwy stawek procentowych w postaci „23%”. W arkuszu komórki mają format
  procentowy.

**ref.VatCategories — charakter transakcji, oddzielony od stawki**

- Kolumny: `Id`, `Code` (unikalny), `Name`, `IsActive` oraz:
  - **Wymaga VAT UE** (`RequiresVatEu`, `bit`, domyślnie 0) — decyzja
    właściciela z 2026-11-29.
    - Transakcja tej kategorii posługuje się numerami VAT UE.
    - W pliku XML sprzedawca dostaje prefiks (`PrefiksPodatnika`). Jest to
      kod kraju z numeru VAT UE Twojej firmy (`VatEuId` kontrahenta 0).
    - Nabywca jest wskazany numerem VAT UE (`KodUE` i `NrVatUE`
      z `VatEuId` nabywcy), a nie NIP.
    - Schemat wymaga prefiksu sprzedawcy tylko w przypadkach z art. 97
      ust. 10 pkt 2 i 3 oraz art. 136 ust. 1 pkt 3. Dlatego decyduje o tym
      kategoria, a nie sam fakt, że firma ma numer VAT UE.
    - Startowo zaznaczone przy WDT i EU_SERV. Transakcja trójstronna
      (opis TRIANGULAR, pkt 3.8) działa tak samo.
- Dane startowe:
  - KR — transakcja krajowa;
  - WDT — wewnątrzwspólnotowa dostawa towarów;
  - WNT — wewnątrzwspólnotowe nabycie towarów;
  - EX — eksport towarów;
  - IM — import towarów;
  - EU_SERV — usługi z art. 100 ust. 1 pkt 4;
  - IM_SERV — import usług;
  - OUTSIDE — dostawa lub usługi poza krajem, pozostałe;
  - OSS — procedura unijna OSS;
  - TAXI — ryczałt dla taksówek osobowych;
  - RC — krajowe odwrotne obciążenie;
  - procedura marży rozdzielona na cztery kategorie (decyzja
    z 2026-11-28):
    - MARGIN_TOUR — usługi turystyki;
    - MARGIN_USED — towary używane;
    - MARGIN_ART — dzieła sztuki;
    - MARGIN_ANTIQ — przedmioty kolekcjonerskie i antyki.

**ref.VatFaMappings — przypisanie kategorii i stawki do pól FA(3)**

1. `Id`.
2. Kategoria (`VatCategoryId`, wymagana).
3. Stawka (`VatRateId`, może być pusta).
4. Wersja wzoru (`SchemaVersion`, `varchar(16)`), np. FA(3).
5. Pole netto (`NetField`, `varchar(32)`).
6. Pole VAT (`VatField`, `varchar(32)`).
7. Pole VAT w złotych (`VatPlnField`, `varchar(32)`).
8. **Kod stawki dla pozycji** (`LineRateCode`, `varchar(16)`) — wartość pola
   `P_12`, np. `23`, `0 KR`, `0 WDT`, `0 EX`, `zw`, `oo`, `np I`, `np II`.
   Dodane zgodnie z decyzją z 2026-11-28.
9. **Pole adnotacji** (`AnnotationField`, `varchar(32)`, może być puste)
   - Przyjęte przez właściciela 2026-11-29. Adnotacje wynikające z kategorii
     VAT (decyzja z 2026-11-28).
   - Przykłady:
     - kategoria RC ustawia `P_18` (odwrotne obciążenie);
     - MARGIN_TOUR ustawia `P_PMarzy_2`;
     - stawka ZW ustawia `P_19` (zwolnienie).
   - Dzięki tej kolumnie nazwy pól adnotacji są w słowniku, a nie w kodzie.

Przypisanie jest unikalne dla kategorii, stawki i wersji wzoru.

Dane startowe z arkusza uzupełnione o kolumny 8 i 9:

- KR 23% → `P_13_1`/`P_14_1`/`P_14_1W`, kod `23`;
- KR 22% → `P_13_1`/`P_14_1`/`P_14_1W`, kod `22`;
- KR 8% → `P_13_2`/`P_14_2`/`P_14_2W`, kod `8`;
- KR 7% → `P_13_2`/`P_14_2`/`P_14_2W`, kod `7`;
- KR 5% → `P_13_3`/`P_14_3`/`P_14_3W`, kod `5`;
- KR 0% → `P_13_6_1`, kod `0 KR`;
- WDT 0% → `P_13_6_2`, kod `0 WDT`;
- EX 0% → `P_13_6_3`, kod `0 EX`;
- KR ZW → `P_13_7`, kod `zw`, adnotacja `P_19`;
- OUTSIDE NP → `P_13_8`, kod `np I`;
- EU_SERV NP → `P_13_9`, kod `np II`, adnotacja `P_18`;
- RC OO → `P_13_10`, kod `oo`, adnotacja `P_18`;
- TAXI 4% → `P_13_4`/`P_14_4`/`P_14_4W`, kod `4`;
- OSS bez stawki → `P_13_5`/`P_14_5`
  - Według schematu dla OSS nie ma pola VAT w złotych.
  - Stawka OSS jest w pozycji (kolumna `OssVatRate`, pole `P_12_XII`),
    a nie w kodzie `P_12`.
- MARGIN_TOUR → `P_13_11`, adnotacja `P_PMarzy_2`;
- MARGIN_USED → `P_13_11`, adnotacja `P_PMarzy_3_1`;
- MARGIN_ART → `P_13_11`, adnotacja `P_PMarzy_3_2`;
- MARGIN_ANTIQ → `P_13_11`, adnotacja `P_PMarzy_3_3`.

Sprawdzone w schemacie (2026-11-29):

- **`P_18` przy EU_SERV** zgadza się z opisem pola. Nabywca jest obowiązany
  rozliczyć podatek od wartości dodanej „lub podatek o podobnym
  charakterze”.
  - Ten sam opis obejmuje część sprzedaży OUTSIDE, np. usługi dla firmy
    spoza UE, ale nie dostawę towarów za granicą.
  - Przypisanie jest jedno na kategorię. W takim przypadku użytkownik
    dopisuje do słownika osobną kategorię, np. OUTSIDE_RC z adnotacją
    `P_18`.
- **Procedura marży nie ma kodu `P_12`.** Wyliczenie `TStawkaPodatku` takiego
  kodu nie zawiera.
- **Kategorie WNT, IM i IM_SERV nie mają przypisania.** To zakupy
  dokumentowane fakturą zagraniczną albo dokumentem celnym, a nie fakturą
  FA(3).

### 3.6. doc.DocumentParties — strony

Decyzja właściciela z 2026-11-28: tabela stron ma tylko te kolumny.

1. `Id`, `int IDENTITY`.
2. Dokument (`DocumentId`, wymagany).
3. Rola (`PartyRoleId`, wymagana) — ze słownika `doc.DocumentPartyRoles`.
4. Kontrahent (`ContractorId`, wymagany) — powiązanie z kartoteką
   kontrahentów.
5. **Udział** (`Share`, `decimal(9,6)`, może być pusty) — pole `Udzial`,
   czyli procentowy udział dodatkowego nabywcy, od 0 do 100.

Zasady:

- **Dane strony pochodzą z kartoteki kontrahentów,** w wersji z dnia
  dokumentu. Dokument ich nie kopiuje. Historię nazwy i adresów opisuje
  [ADR-050](ADR-050-historia-danych-kontrahenta.md). Identyfikatory podatkowe
  i numer EORI nie mają historii. Numeru klienta nie przechowujemy.
- **Twoja firma też jest w kartotece kontrahentów, pod identyfikatorem 0.**
  Na fakturze sprzedaży rola „sprzedawca” wskazuje kontrahenta 0. W profilu
  firmy nie ma jej danych.
- **Znaczniki JST i grupy VAT** (`JST`, `GV` w `Podmiot2`) wynikają z ról
  JstRecipient (8) i VatGroupRecipient (10). Schemat FA(3) wiąże je z tymi
  rolami.
- **Danych kontaktowych z faktury** (e-mail, telefon) w dokumentach nie
  przechowujemy.

Jak program buduje strony w pliku XML (omówienie z 2026-11-29, bez zmian
w tabeli):

- **Identyfikator strony** wynika z kartoteki, w tej kolejności:
  - identyfikator wewnętrzny KSeF (`IDWew`) — tylko w `Podmiot3`;
  - NIP;
  - numer VAT UE — podzielony na `KodUE` i `NrVatUE`;
  - inny identyfikator z krajem (`KodKraju`, `NrID`);
  - „brak identyfikatora” (`BrakID`), gdy kontrahent nie ma żadnego.

  Wyjątek: przy kategorii VAT z zaznaczonym „wymaga VAT UE” (pkt 3.5)
  nabywca jest wskazany numerem VAT UE, a sprzedawca dostaje prefiks.
- **Rola dopisana przez użytkownika** (bez numeru roli FA(3)) daje w pliku
  `RolaInna = 1`, a `OpisRoli` to nazwa roli ze słownika.
- **Pierwotny sprzedawca i nabywca w korekcie** (`Podmiot1K`, `Podmiot2K`)
  — dane z historii kartoteki na dzień faktury korygowanej (ADR-050).
- **Kilka podmiotów trzecich** trafia do pliku w kolejności `Id`.
- **Przykład z 2026-11-29** (faktura z odbiorcą i faktorem) pasuje do
  modelu:
  - oddział odbiorcy (`Podmiot3`, rola 2, `IDWew`) to osobny kontrahent,
    podrzędny wobec nabywcy, z identyfikatorem wewnętrznym KSeF;
  - faktor (`Podmiot3`, rola 1) ma dwa adresy w kartotece: rejestrowy
    i korespondencyjny.

**doc.DocumentPartyRoles — słownik ról**

Kolumny: `Id`, `Code`, `Name` oraz odpowiednik w FA(3). Odpowiednik jest
w arkuszu przy danych startowych, a jest potrzebny do budowy pliku XML.
Proponuję dwie kolumny:

- `FaElement` — część faktury, np. `Podmiot3`;
- `FaRoleCode` — numer roli w tej części.

Dane startowe z arkusza:

- Seller → `Podmiot1`;
- Buyer → `Podmiot2`;
- role w `Podmiot3`:
  - Factor → 1;
  - Recipient → 2;
  - OriginalEntity → 3;
  - AdditionalBuyer → 4;
  - InvoiceIssuer → 5 (podmiot wystawiający fakturę w imieniu podatnika;
    według schematu nie dotyczy samofakturowania);
  - Payer → 6;
  - JstIssuer → 7;
  - JstRecipient → 8;
  - VatGroupIssuer → 9;
  - VatGroupRecipient → 10;
  - Employee → 11;
- role w `PodmiotUpowazniony` (numery ze schematu):
  - EnforcementAuthority → 1;
  - Bailiff → 2;
  - TaxRepresentative → 3;
- OriginalSeller → `Podmiot1K`;
- OriginalBuyer → `Podmiot2K`.

Roli „inny podmiot” nie dodajemy. Użytkownik może dopisać własną rolę.
Podmiot pośredniczący nie jest rolą, tylko znacznikiem w opisach (pkt 3.8).

### 3.7. doc.DocumentRelations — powiązania dokumentów

**Kierunek** (decyzja właściciela z 2026-11-29): dokument późniejszy wskazuje
wcześniejszy.

- korekta → faktura korygowana;
- faktura końcowa → faktura zaliczkowa;
- faktura zaliczkowa → zamówienie;
- dokument zapłaty → faktura.

`DocumentId` to dokument późniejszy, a `RelatedDocumentId` — wcześniejszy.

1. `Id`.
2. **Dokument** (`DocumentId`, wymagany) — dokument późniejszy.
3. **Dokument powiązany** (`RelatedDocumentId`, może być pusty) — dokument
   wcześniejszy.
   - Pusty, gdy dokumentu powiązanego nie ma w bazie (decyzja z 2026-11-28).
4. **Rodzaj powiązania** (`RelationKindId`, wymagany).
5. **Dane dokumentu powiązanego, jak na fakturze:**
   - numer (`RelatedNumber`, `nvarchar(256)`);
   - data wystawienia (`RelatedIssueDate`, `date`);
   - numer KSeF (`RelatedKsefNumber`, `varchar(36)`).

   Zasady (decyzje z 2026-11-29):
   - **pole puste** — program bierze wartość z dokumentu powiązanego
     w bazie;
   - **pole wypełnione** — obowiązuje, bo jest „jak na fakturze”, np. gdy
     wystawca korekty pomylił numer;
   - **dokument powiązany bez numeru KSeF** był wystawiony poza KSeF.
     W pliku XML daje to znacznik `NrKSeFN` albo `NrKSeFZN`. Osobnej
     kolumny na ten znacznik nie ma.
6. **Dane korekty** — w powiązaniu, decyzja z 2026-11-28:
   - przyczyna korekty (`CorrectionReason`, `nvarchar(256)`) — pole
     `PrzyczynaKorekty`;
   - typ skutku (`CorrectionEffect`, `tinyint`) — pole `TypKorekty`;
   - okres opustu lub obniżki (`CorrectedPeriod`, `nvarchar(256)`) — pole
     `OkresFaKorygowanej`;
   - poprawny numer faktury korygowanej (`CorrectedNumberFixed`,
     `nvarchar(256)`) — pole `NrFaKorygowany`;
   - kwota przed korektą (`TotalAmountBeforeCorrection`, `decimal(18,2)`)
     — pole `P_15ZK`.

Kurs przed korektą (`KursWalutyZK`) trafia do tabeli kursów (pkt 3.10).

Dane z pkt 6 dotyczą całej korekty. Po analizie Codexa właściciel
zdecydował 2026-11-28, że zostają w powiązaniach. Przy korekcie kilku
faktur obowiązują dwie zasady:

- program zapisuje te same wartości w każdym powiązaniu COR tej korekty;
- przy budowie pliku XML bierze je z powiązania o najniższym `Id`.

Przy korekcie pobranej z KSeF rozstrzyga plik (pkt 1).

**doc.DocumentRelationKinds — rodzaje powiązań**

- COR — korekta dokumentu. Z tych powiązań powstaje część
  `DaneFaKorygowanej`.
- ADV — rozliczenie zaliczki. Z tych powiązań powstaje część
  `FakturaZaliczkowa`. Faktura zaliczkowa jest osobnym dokumentem z własną
  walutą.
- PAY — powiązanie z dokumentem zapłaty, np. wyciągiem bankowym.
  - Bez kwoty: samo wskazanie, że dokument zapłaty dotyczy faktury.
  - Kwoty zapłat i ich rozliczenie z fakturami, także częściowe, należą do
    etapu rozrachunków (decyzja z 2026-11-29; `Payment`,
    `PaymentAllocation` w specyfikacji).
- ORD — powiązanie faktury zaliczkowej z dokumentem zamówienia lub umowy
  (pkt 3.9a). Z tego powiązania powstaje część `Zamowienie`.

### 3.8. doc.DocumentDescriptions — dodatkowe opisy

1. `Id`.
2. Dokument (`DocumentId`, wymagany).
3. **Pozycja faktury** (`DocumentLineId`, może być pusta) — pozycja, której
   dotyczy opis. Pole `NrWiersza`.
4. Rodzaj opisu (`DescriptionKindId`, wymagany).
5. Klucz (`Key`, `nvarchar(256)`, może być pusty) — pole `Klucz`.
6. **Wartość** (`Value`, `nvarchar(3500)`, może być pusta, np. przy
   znacznikach takich jak SPLITPAY) — pole `Wartosc` albo
   wartość innego pola. Rozmiar mieści tekst stopki, który ma do 3500 znaków
   (decyzja z 2026-11-28).
7. Data (`ReferenceDate`, `date`, może być pusta), np. data umowy albo
   zamówienia.

Kolumnę „numer wpisu” do grupowania wierszy rozważyliśmy i odrzuciliśmy
(decyzja z 2026-11-28).

**ref.DocumentDescriptionKinds — rodzaje opisów**

Kolumny:

1. `Id`.
2. `Code` (wymagany, unikalny).
3. `Name`.
4. **Pole FA(3)** (`FaField`, `varchar(64)`, może być puste) — ścieżka
   elementu w części `Fa` albo w `Stopka`. Decyzja właściciela z 2026-11-29.
   - Dzięki tej kolumnie przypisanie rodzaju do pola FA(3) jest w słowniku,
     a nie w kodzie (zasada 3).
   - Pusta kolumna oznacza zwykły `DodatkowyOpis`, z kluczem z opisu albo
     z nazwą rodzaju. Dotyczy to też rodzajów dopisanych przez
     użytkownika, np. „Numer projektu”.
5. `IsActive`.
6. Kolumny techniczne.

Dane startowe z arkusza, z polem FA(3):

- DESC — dodatkowy opis — `DodatkowyOpis`;
- WZ — numer WZ — `WZ`;
- ORDER — numer zamówienia — `WarunkiTransakcji/Zamowienia`. Wartość to
  numer, a data opisu to data zamówienia;
- CONTRACT — numer umowy — `WarunkiTransakcji/Umowy`. Wartość to numer,
  a data opisu to data umowy;
- BATCH — numer partii towaru — `WarunkiTransakcji/NrPartiiTowaru`;
- INCOTERMS — warunki dostawy — `WarunkiTransakcji/WarunkiDostawy`;
- FOOTER — informacja w stopce — `Stopka/Informacje`;
- EXRATE — kurs umowny — `WarunkiTransakcji/KursUmowny`;
- CURRENCY — waluta umowna — `WarunkiTransakcji/WalutaUmowna`;
- TRANSPORT — informacje o transporcie — `WarunkiTransakcji/Transport`;
- NST — nowe środki transportu — `Adnotacje/NoweSrodkiTransportu`:
  - klucze takie jak marka, model, VIN, przebieg, data dopuszczenia;
  - przy wskazanej pozycji.

Dopisane zgodnie z decyzjami z 2026-11-28. Kody są propozycją:

- CASH — metoda kasowa — `Adnotacje/P_16`;
- SELFBILL — samofakturowanie — `Adnotacje/P_17`;
- SPLITPAY — mechanizm podzielonej płatności — `Adnotacje/P_18A`;
- TRIANGULAR — procedura uproszczona, drugi podatnik — `Adnotacje/P_23`;
- NST_42_5 — obowiązek z art. 42 ust. 5 —
  `Adnotacje/NoweSrodkiTransportu/P_42_5`;
- podstawa zwolnienia — część `Adnotacje/Zwolnienie`:
  - EXEMPT_ACT — przepis ustawy — `P_19A`;
  - EXEMPT_DIR — przepis dyrektywy — `P_19B`;
  - EXEMPT_OTHER — inna podstawa — `P_19C`;
- FP — faktura do paragonu (art. 109 ust. 3d) — `FP`.
  - Nazwa zgodnie z decyzją z 2026-11-29.
  - Znaczenie przepisu trzeba potwierdzić w ustawie.
- TP — powiązania między nabywcą a dostawcą — `TP`;
- EXCISE_REFUND — zwrot akcyzy — `ZwrotAkcyzy`;
- INTERMEDIARY — podmiot pośredniczący —
  `WarunkiTransakcji/PodmiotPosredniczacy`;
- REGISTRY — numery w rejestrach ze stopki — `Stopka/Rejestry`:
  - klucze: pełna nazwa, KRS, REGON, BDO;
  - pusta wartość oznacza, że program bierze numer z kartoteki sprzedawcy
    (decyzja z 2026-11-29);
  - wpisana wartość obowiązuje;
- SKONTO — skonto — `Platnosc/Skonto`. Klucz „Warunki” (`WarunkiSkonta`)
  albo „Wysokość” (`WysokoscSkonta`);
- PAYLINK — link do płatności bezgotówkowej — `Platnosc/LinkDoPlatnosci`;
- IPKSEF — identyfikator płatności KSeF (13 znaków) — `Platnosc/IPKSeF`.

Znacznik `P_22` (dostawa nowych środków transportu) wynika z obecności opisów
NST.

Przykłady z 2026-11-29 mieszczą się w tej tabeli:

- „NumerZlecenia” i „NumerZleceniaKlienta” przy pozycjach oraz klauzula
  faktoringowa to opisy DESC;
- długa stopka to opis FOOTER.

### 3.9. Płatność i rozliczenie

Decyzje z 2026-11-28:

- rachunki bankowe są powiązaniem z kartoteką;
- terminy i zapłaty są w jednej tabeli płatności;
- skonto, link i IPKSeF są w opisach (pkt 3.8);
- rozliczenie ma własną tabelę, a sumy zapisujemy tak, jak na dokumencie.

**doc.DocumentBankAccounts — rachunki na fakturze**

1. `Id`.
2. **Dokument** (`DocumentId`, wymagany).
3. **Rachunek z kartoteki** (`ContractorBankAccountId`, wymagany) —
   powiązanie z `core.ContractorBankAccounts`.
4. **Rachunek faktora** (`IsFactorAccount`, `bit`, domyślnie 0) — decyzja
   właściciela z 2026-11-29.
   - 1 oznacza element `RachunekBankowyFaktora`, a 0 zwykły
     `RachunekBankowy`.
   - Program podpowiada 1, gdy właściciel rachunku ma na dokumencie rolę
     faktora. Użytkownik może to zmienić.
   - Powód: w przykładowej fakturze z 2026-11-29 wystawca wpisał rachunek
     faktora w zwykłe pole `RachunekBankowy`. To, w którym polu stoi
     rachunek, jest decyzją wystawcy i nie wynika z właściciela rachunku.

Zasady:

- Pola FA(3) pochodzą z kartoteki:
  - `NrRB` z numeru rachunku;
  - `SWIFT` z kodu BIC;
  - `NazwaBanku` z nazwy banku;
  - `OpisRachunku` z nazwy rachunku.
- Znacznika „rachunek własny banku” (`RachunekWlasnyBanku`) nie
  przechowujemy.
- **Rachunki z faktur zakupu** (na później, przy imporcie):
  - powiązanie wymaga, żeby rachunek był w kartotece kontrahenta;
  - program dopisze rachunek sprzedawcy do jego kartoteki, jeśli go tam
    nie ma.
- Kolejność kilku rachunków w pliku XML: według `Id`.

**doc.DocumentPayments — terminy i zapłaty**

1. `Id`.
2. **Dokument** (`DocumentId`, wymagany).
3. **Rodzaj wiersza** (`PaymentKind`, `varchar(16)`, wymagany). Wartości są
   wewnętrzne Vatowca, więc mają CHECK:
   - `DUE` — termin płatności (`TerminPlatnosci`, do 100);
   - `METHOD` — forma płatności faktury (`FormaPlatnosci`). Jest jedna na
     fakturę, więc ma osobny wiersz;
   - `PAID` — zapłata przed wystawieniem faktury:
     - bez kwoty oznacza zapłatę całości (`Zaplacono` i `DataZaplaty`);
     - z kwotą oznacza zapłatę częściową (`ZaplataCzesciowa`, do 100);
   - `ADVANCE` — zapłata dokumentowana fakturą zaliczkową
     (`ZaliczkaCzesciowa`: `P_6Z` i `P_15Z`, do 31).
4. **Data** (`Date`, `date`) — termin albo data zapłaty.
5. **Kwota** (`Amount`, `decimal(18,2)`).
6. **Forma płatności** (`PaymentMethodCode`, `varchar(32)`) — ze słownika
   `ref.PaymentMethods`. Dotyczy wierszy `METHOD` i zapłat częściowych.
7. **Opis terminu** (`TerminOpis`), gdy termin nie jest datą, np. „14 dni od
   dostawy”:
   - liczba (`TermCount`, `int`);
   - jednostka (`TermUnit`, `nvarchar(50)`);
   - zdarzenie początkowe (`TermEvent`, `nvarchar(256)`).

Kurs przy zapłacie przed fakturą zaliczkową (`KursWalutyZW`) trafia do
tabeli kursów (pkt 3.10) z powiązaniem z wierszem `ADVANCE`.

Znacznik `ZnacznikZaplatyCzesciowej` w fakturze pobranej jest w pliku XML,
dokładnie taki, jak podał wystawca. Program wylicza go tylko przy budowie
pliku do wysyłki:

- 2 („w całości”), gdy zapłaty częściowe pokrywają kwotę należności;
- 1 („w części”) w pozostałych przypadkach.

**ref.PaymentMethods — dochodzi kolumna z kodem FA(3)**

- **Forma płatności FA(3)** (`FaPaymentForm`, `tinyint`, może być pusta).
  Wartości ze schematu:
  - 1 gotówka;
  - 2 karta;
  - 3 bon;
  - 4 czek;
  - 5 kredyt;
  - 6 przelew;
  - 7 mobilna.
- Pusta kolumna oznacza w FA(3) „inną formę płatności” (`PlatnoscInna`).
  Opisem (`OpisPlatnosci`) jest wtedy nazwa formy ze słownika.
- Istniejące formy dostają kody:
  - TRANSFER → 6;
  - CASH → 1;
  - CARD → 2;
  - OFFSET (kompensata) i OTHER — bez kodu.
- Do słownika startowego dochodzą formy BON, CHECK, CREDIT i MOBILE
  z kodami 3, 4, 5 i 7 (decyzja z 2026-11-29). Użytkownik może zbędne
  wyłączyć.
- Na fakturze pobranej opis innej formy płatności może być dowolnym
  tekstem, np. „kompensata wg umowy X”. Rozstrzyga wtedy plik. Na fakturze
  wysyłanej opisem jest nazwa formy ze słownika.

**doc.DocumentSettlements — rozliczenie**

1. `Id`.
2. **Dokument** (`DocumentId`, wymagany).
3. **Rodzaj** (`SettlementKind`, `varchar(16)`, wymagany, CHECK):
   - `CHARGE` — obciążenie (`Obciazenia`, do 100);
   - `DEDUCTION` — odliczenie (`Odliczenia`, do 100);
   - `CHARGE_SUM` — suma obciążeń (`SumaObciazen`);
   - `DEDUCTION_SUM` — suma odliczeń (`SumaOdliczen`);
   - `TO_PAY` — kwota do zapłaty (`DoZaplaty`);
   - `TO_SETTLE` — kwota nadpłacona do rozliczenia albo zwrotu
     (`DoRozliczenia`).
4. **Kwota** (`Amount`, `decimal(18,2)`, może być pusta) — jak na dokumencie, bez
   przeliczania.
5. **Powód** (`Reason`, `nvarchar(256)`) — przy obciążeniu i odliczeniu
   (`Powod`).

### 3.9a. Zamówienie i załącznik

- **Zamówienie** (`Zamowienie`) to zwykły dokument w `doc.Documents`
  (decyzja z 2026-11-28):
  - ma rodzaj „zamówienie” w słowniku rodzajów, bez rodzaju faktury FA(3);
  - ma własny numer, datę, walutę i kwotę ogółem;
  - jego pozycje są w `doc.DocumentLines`;
  - faktura zaliczkowa wskazuje zamówienie przez powiązanie ORD (pkt 3.7).
- **Część `Zamowienie` faktury zaliczkowej** powstaje przy budowie pliku
  XML:
  - `WartoscZamowienia` z kwoty ogółem zamówienia;
  - `ZamowienieWiersz` z pozycji zamówienia.
- **Skutek:** późniejsza zmiana zamówienia zmienia to, co pokazuje faktura
  zaliczkowa. Ta sama zasada obowiązuje przy stronach z kartoteki.
- **Zakres minimalny** (decyzja właściciela z 2026-11-29):
  - zamówienie ma tylko to, czego potrzeba do części `Zamowienie` faktury
    zaliczkowej: nagłówek z kwotą ogółem, pozycje i powiązanie ORD;
  - nie ma obsługi realizacji, stanów, rezerwacji ani rozliczania
    zamówienia;
  - rodzaje ZS i ZZ zostają w danych startowych słownika rodzajów, żeby
    zamówienie dało się odróżnić od faktury.
- **Załącznik** (`Zalacznik`) — do opracowania w kolejnych krokach (decyzja
  z 2026-11-28, potwierdzona 2026-11-29).

### 3.10. doc.DocumentExchangeRates — kursy walut dokumentu

Decyzja z 2026-11-28: jedna tabela na wszystkie kursy z faktury. Tabela
przechowuje kopię kursu, bez powiązania z kursami w bazie systemowej
(ADR-048).

1. `Id`.
2. **Dokument** (`DocumentId`, wymagany).
3. **Rodzaj kursu** (`ExchangeRateKindId`, wymagany) — ze słownika
   `ref.ExchangeRateKinds`.
4. **Kurs** (`Rate`, `decimal(22,6)`, może być pusty) — typ `TIlosci`
   z FA(3).
5. **Pozycja** (`DocumentLineId`, może być pusta) — przy kursie dla pozycji.
6. **Wiersz płatności** (`DocumentPaymentId`, może być pusty) — przy kursie
   zapłaty przed fakturą zaliczkową.
7. **Data kursu** (`RateDate`, `date`, może być pusta).
8. **Numer tabeli NBP** (`RateTable`, `nvarchar(32)`, może być pusty).

**ref.ExchangeRateKinds — rodzaje kursów**

Kolumny: `Id`, `Code`, `Name`, `IsActive`. Dane startowe:

- ADVANCE — kurs dla faktury zaliczkowej (`KursWalutyZ`);
- BEFORE_CORRECTION — kurs przed korektą (`KursWalutyZK`);
- ADVANCE_PAYMENT — kurs zapłaty przed fakturą zaliczkową (`KursWalutyZW`),
  z wierszem płatności;
- LINE — kurs dla pozycji (`KursWaluty`), z pozycją;
- DOCUMENT — kurs dla całego dokumentu, bez powiązania z pozycją (decyzja
  właściciela z 2026-11-29):
  - służy do przeliczenia VAT na złote (`P_14_xW`), gdy dokument ma tylko
    stopkę VAT;
  - FA(3) nie ma takiego pola, więc wartość nie trafia do pliku XML.

Kurs pozycji zostaje w tej tabeli, a nie w kolumnach pozycji (decyzja
z 2026-11-29). FA(3) ma przy pozycji tylko wartość kursu. Data kursu i numer
tabeli NBP to dane Vatowca, potrzebne do ewidencji.

Kurs umowny i waluta umowna z warunków transakcji są w opisach (EXRATE,
CURRENCY), zgodnie z arkuszem.

Inne kursy do ewidencji VAT i podatku dochodowego to sprawa księgowania.
Mogą później trafić do tej samej tabeli jako nowe rodzaje kursów.

### 3.11. Mapa: gdzie jest każda część faktury FA(3)

- `Naglowek` (wariant wzoru, data wytworzenia, system) — nie jest
  przechowywany; powstaje przy tworzeniu pliku XML.
- `Podmiot1`, `Podmiot2`, `Podmiot3`, `PodmiotUpowazniony`, `Podmiot1K`,
  `Podmiot2K` — tabela stron (3.6).
- Pola `Fa` występujące raz — nagłówek (3.1).
- `P_13_x`, `P_14_x`, `P_14_xW` — stopka VAT (3.5).
- `Adnotacje`:
  - z kategorii VAT — `ref.VatFaMappings` (3.5);
  - pozostałe — opisy (3.8).
- `RodzajFaktury` — słownik rodzajów (3.2).
- Dane korekty i `DaneFaKorygowanej` — powiązania COR (3.7).
- `FakturaZaliczkowa` — powiązania ADV (3.7).
- `WZ`, `DodatkowyOpis`, znaczniki `FP`, `TP`, `ZwrotAkcyzy` — opisy (3.8).
- `NowySrodekTransportu` — opisy NST (3.8).
- `FaWiersz` — pozycje (3.3).
- `WarunkiTransakcji`:
  - umowy, zamówienia, partie, warunki dostawy, kurs i waluta umowna,
    transport — opisy (3.8);
  - podmiot pośredniczący — znacznik w opisach (3.8).
- `Stopka`: informacje i rejestry — opisy (3.8).
- `ZaliczkaCzesciowa`, `Platnosc`:
  - terminy, forma płatności i zapłaty — tabela płatności (3.9);
  - rachunki — tabela rachunków dokumentu (3.9);
  - skonto, link i IPKSeF — opisy (3.8).
- `Rozliczenie` — tabela rozliczenia (3.9).
- `Zamowienie` — osobny dokument zamówienia, wskazany powiązaniem ORD
  (3.9a).
- `Zalacznik` — pominięty, do opracowania w kolejnych krokach (3.9a).
- Cały plik XML — w tabelach integracji z KSeF, poza tabelami dokumentów
  (pkt 1).
- Wszystkie kursy — tabela kursów (3.10).

## 4. Szczegóły techniczne (dla programistów)

- Tabele w bazie firmy, schematy `doc`, `core` i `ref`, bez `CompanyId`
  (ADR-014).
- **Klucze:** każda tabela ma techniczny klucz `Id int IDENTITY`, także stopka
  VAT. Użytkownik go nie widzi. Tabele zależne łączą się z dokumentem przez
  `DocumentId`.
- **Kolumny techniczne:** słowniki i kartoteki mają `CreatedAtUtc`,
  `UpdatedAtUtc` (`datetimeoffset(7)`) i `RowVersion`. Tabele zależne
  dokumentu zapisujemy w jednej transakcji z nagłówkiem, a współbieżność
  pilnuje `RowVersion` nagłówka.
- **CHECK** tylko dla wartości wewnętrznych Vatowca:
  `DocumentKinds.Direction`, `Products.ProductType`,
  `DocumentPayments.PaymentKind`, `DocumentSettlements.SettlementKind`,
  `NumberingSeries.ResetPeriod`
  i `NumberingSeries.DateSource`. Bez CHECK na wartości FA(3), na zgodność
  kwot ani na wykluczanie się pól. CHECK na kolumnie, która może być pusta,
  sprawdza tylko wartość wpisaną.
- Kody tekstowe w kolacji `Latin1_General_100_BIN2`.
- **Indeksy:**
  - unikalny filtrowany na `Documents.KsefNumber`;
  - unikalne: `DocumentKinds.Symbol`, `VatRates.Code`, `VatCategories.Code`,
    `GtuCodes.Code`, `ProcedureCodes.Code`, `NumberingSeries.Code`,
    `NumberingCounters (NumberingSeriesId, PeriodKey)`,
    `VatFaMappings (VatCategoryId, VatRateId, SchemaVersion)`;
  - na listy: `Documents (DocumentKindId, IssueDate DESC, Id)`;
  - na duplikaty: `Documents (AuthorContractorId, NumberNormalized)`;
  - na wyszukiwanie powiązań wstecz, np. korekt danej faktury:
    `DocumentRelations (RelatedDocumentId)`;
  - na wyszukiwanie po numerze ewidencyjnym: `Documents (InternalNumber)`,
    nieunikalny, bo użytkownik może numer poprawić ręcznie.
- **Usuwanie wpisów słownika:** wpis użyty w dokumentach blokuje FK. Taki
  wpis można tylko wyłączyć (`IsActive`).
- **Usuwanie dokumentu powiązanego:** FK z `DocumentRelations.RelatedDocumentId`
  bez kaskady. Dokumentu, na który wskazuje inny dokument, nie można usunąć.
- **Przynależność do tego samego dokumentu** (uwaga Codexa): opis i kurs
  wskazujące pozycję oraz kurs wskazujący wiersz płatności muszą należeć do
  tego samego dokumentu. Rozwiązanie:
  - unikalne klucze `(DocumentId, Id)` w `DocumentLines`
    i `DocumentPayments`;
  - złożone FK `(DocumentId, DocumentLineId)`
    i `(DocumentId, DocumentPaymentId)`.
- **Współbieżność** (uwaga Codexa): każda zmiana tabeli zależnej dokumentu
  odbywa się w jednej transakcji z nagłówkiem:
  - usługa sprawdza `RowVersion` nagłówka;
  - aktualizuje `UpdatedAtUtc` nagłówka, co zmienia też jego `RowVersion`.
- Audyt zmian dokumentu i idempotencja zapisu — na wzór kartoteki
  kontrahentów, w kroku implementacji.

## 5. Rozstrzygnięte decyzje (2026-11-27 i 2026-11-28)

- **Kierunek:** wynika ze sprzedawcy i nabywcy, a zapisany jest w słowniku
  rodzajów.
- **Rodzaj dokumentu:** słownik edytowany przez użytkownika. Rodzaj faktury
  FA(3) jest tylko w słowniku, bez zamkniętej listy.
- **Stan dokumentu i źródło:** bez kolumny stanu i bez kolumny źródła.
- **Kwoty:** jak na dokumencie, a `P_15` jest w nagłówku.
- **Wymagalność** (2026-11-29): we wszystkich tabelach wymagane są tylko
  klucze, pole mówiące, czym jest wiersz, i kolumny techniczne (zasada 7).
  W nagłówku jest to rodzaj dokumentu. Braki pól FA(3) wychodzą przy
  budowie pliku do wysyłki.
- **Krótki opis i numer ewidencyjny** (2026-11-29): dwie nowe kolumny
  nagłówka. Numer ewidencyjny jest konfigurowalny przez serię numeracji
  przypisaną do rodzaju dokumentu (pkt 3.2a, propozycja).
- **Sumy netto i VAT:** nie ma ich w nagłówku, są tylko w stopce VAT (P11).
- **Podział na tabele:** według arkusza właściciela (P12).
- **Powiązanie korekty w słowniku:** dokument pierwotny wskazuje rodzaj
  korekty (P13).
- **Adnotacje:**
  - z kategorii VAT — odwrotne obciążenie, marża (cztery kategorie),
    zwolnienie;
  - reszta — w opisach.
- **Dane korekty:** w powiązaniach.
- **Kursy:** w tabeli kursów dokumentu.
- **Powiązanie z dokumentem spoza bazy:** dane tego dokumentu zapisane
  w powiązaniu.
- **Słowniki `ref.*`:** w bazie firmy.
- **Strony:**
  - tabela ma tylko dokument, rolę, kontrahenta i udział;
  - dane strony pochodzą z historii kartoteki;
  - Twoja firma to kontrahent o identyfikatorze 0.
- **Pozycja:**
  - dwie ceny jednostkowe;
  - jednostka do 256 znaków;
  - ustawienia z kartoteki kopiowane przy zapisie;
  - domyślna kategoria VAT w towarze i w grupie (2026-11-29);
  - kategoria księgowa dokumentu bez pozycji odłożona do etapu księgowania
    (2026-11-29);
  - kody towaru w pozycji i domyślne w kartotece;
  - GTU i procedura ze słowników;
  - pozostałe pola `FaWiersz` jako kolumny.
- **Opisy:** `Value` do 3500 znaków, bez numeru wpisu. Rejestry, transport
  i znaczniki zapisujemy jako opisy.
- **Rodzaje opisów** (2026-11-29):
  - kolumna `FaField` z polem FA(3), a pusta oznacza `DodatkowyOpis`;
  - REGISTRY z pustą wartością bierze numer z kartoteki sprzedawcy;
  - FP nazwany „faktura do paragonu”.
- **Kod `P_12`:** w `ref.VatFaMappings`.
- **Pole adnotacji** w `ref.VatFaMappings` — przyjęte (2026-11-29).
- **PAY:** powiązanie z dokumentem zapłaty. Zapłaty częściowe są w tabeli
  płatności.
- **Role stron:** bez roli „inny podmiot”. Podmiot pośredniczący jest
  znacznikiem. Rola dopisana przez użytkownika daje w pliku `RolaInna`.
- **Wymaga VAT UE** (2026-11-29): kolumna `bit` w słowniku kategorii VAT.
  Decyduje o prefiksie sprzedawcy i o wskazaniu nabywcy numerem VAT UE.
- **Płatność:**
  - rachunki to powiązanie z kartoteką, ze znacznikiem „rachunek faktora”
    (2026-11-29);
  - słownik form płatności ma wszystkie formy z FA(3) (2026-11-29);
  - terminy, forma i zapłaty są w jednej tabeli płatności;
  - skonto, link i IPKSeF są w opisach.
- **Rozliczenie:** osobna tabela, a sumy są zapisane tak, jak na dokumencie.
- **Zamówienie:** osobny dokument powiązany z fakturą zaliczkową, w zakresie
  minimalnym, czyli tyle, ile potrzeba do faktury zaliczkowej (2026-11-29).
- **Załącznik:** do opracowania w kolejnych krokach.
- **Kursy:** jedna tabela kursów dokumentu ze słownikiem rodzajów kursów.
  Kurs pozycji zostaje w tej tabeli. Doszedł rodzaj DOCUMENT, czyli kurs dla
  całego dokumentu (2026-11-29).
- **Plik XML z KSeF** (2026-11-29): jest dowodem treści faktury, ale
  należy do osobnych tabel integracji z KSeF, a nie do tabel dokumentów.
  Tabela plików dokumentu usunięta z tego ADR. Wydruki, skany i załączniki
  opracujemy w kolejnych krokach.
- **Autor dokumentu** (2026-11-29): `AuthorContractorId` wskazuje kontrahenta, który faktycznie wystawił dokument, np. nabywcę
  przy samofakturowaniu. Jest niezależny od roli InvoiceIssuer w tabeli
  stron, która odpowiada tylko `Podmiot3` z rolą 5.
- **Dane korekty:** zostają w powiązaniach.
- **Powiązania** (2026-11-29):
  - dokument późniejszy wskazuje wcześniejszy;
  - puste dane dokumentu powiązanego pochodzą z dokumentu w bazie;
  - bez znacznika „poza KSeF”, bo brak numeru KSeF oznacza dokument spoza
    KSeF;
  - PAY bez kwoty, a kwoty należą do etapu rozrachunków;
  - przyczyna korekty w kolumnie `CorrectionReason`.

## 6. Następne kroki

1. Historia nazwy i adresów kontrahenta — reszta
   [ADR-050](ADR-050-historia-danych-kontrahenta.md).
2. API dokumentów i słowników: walidacja, zapis w jednej transakcji
   z nagłówkiem, audyt i idempotencja.
3. Ekrany Avalonia: listy i formularze dokumentów oraz słowników.
4. Integracja z KSeF: osobne tabele plików XML, budowa i wysyłka FA(3),
   import.
5. Załączniki, wydruki i skany.
6. Uzupełnienie arkusza właściciela, jeśli właściciel chce go dalej prowadzić.

## 7. Wdrożenie (2026-11-29)

Decyzja właściciela: wdrażamy tylko bazę. Z ADR-050 wdrażamy tylko
kontrahenta 0 i numer EORI.

**Migracja** `20261129190740_DocumentTablesAdr049` w bazie firmy. Jest
addytywna i jawna, jak każda migracja bazy firmy.

- Wszystkie tabele z pkt 3 oprócz usuniętego pkt 3.12.
- Indeksy, złożone FK i CHECK z pkt 4. Wszystkie FK są bez kaskad.
- `NumberNormalized` to kolumna wyliczana `PERSISTED`.
- Dane startowe słowników:
  - 29 rodzajów dokumentów;
  - 18 ról;
  - 4 rodzaje powiązań;
  - 27 rodzajów opisów z polem FA(3);
  - 5 rodzajów kursów;
  - 10 stawek;
  - 15 kategorii VAT;
  - 18 przypisań do pól FA(3);
  - GTU i procedury z opisami ze schematu.
- **`ref.PaymentMethods`:**
  - nowa kolumna `FaPaymentForm`;
  - kody 6, 1, 2 dla TRANSFER, CASH i CARD;
  - formy BON, CHECK, CREDIT i MOBILE są dopisywane tylko wtedy, gdy ich kodu
    jeszcze nie ma.
- **`core.Contractors`:**
  - kolumna `EoriNumber`;
  - CHECK `CK_Contractors_OwnCompanyActive` (rekord 0 jest zawsze aktywny);
  - rekord Twojej firmy z `Id = 0`. Nazwa, NIP i REGON pochodzą z profilu
    firmy, jeśli baza go ma. W nowej bazie nazwę zastępczą „Moja firma”
    zamienia provisioning (usługa Operations) na nazwę firmy.
  - Kod rekordu to `FIRMA`, a gdy jest zajęty — `FIRMA-0`.

**Zmiany w kodzie poza modelem bazy**, potrzebne, żeby rekord 0 dało się
uzupełnić w obecnej kartotece:

- kartoteka (domena, API i klient Avalonia) przyjmuje kontrahenta o Id 0;
- API nie pozwala wyłączyć kontrahenta 0.

**Bazy developerskie:** migracja zastosowana w `Vatowiec_Company_A_Dev`,
`Vatowiec_Company_B_Dev` i `Vatowiec_Przyklad`.

### 7.1. API (2026-11-29)

**Uprawnienia firmy:**

- „Odczyt dokumentów” (`ViewDocuments`, bit 2048);
- „Edycja dokumentów” (`EditDocuments`, bit 4096). Wymaga odczytu dokumentów.

Migracja bazy systemowej `DocumentPermissions`:

- poszerza CHECK uprawnień;
- dostęp z kompletem dotychczasowych praw dostaje oba nowe prawa;
- pozostałym prawa nadaje administrator.

**Historia zmian:** tabela `audit.DocumentChanges` (migracja bazy firmy
`DocumentAudit`).

- Zapisuje tworzenie, zmianę i usunięcie dokumentu oraz każdą zmianę
  słownika i kartoteki towarów.
- Jest niezmienna (trigger) i nie ma FK do dokumentu, więc zostaje po jego
  usunięciu.

**Endpointy** (wszystkie pod `/api/v1/companies/{id}`):

- `GET /document-lookups` — słowniki do formularza dokumentu.
- `POST /documents/search` — lista z filtrem.
  - Pokazuje kontrahenta: nabywcę przy sprzedaży, sprzedawcę przy zakupie.
- `GET /documents/{id}` — cały dokument.
- `POST /documents`, `PUT /documents/{id}` — zapis całego dokumentu w jednej
  transakcji.
  - Nagłówek ma kontrolę wersji.
  - Tabele zależne są zastępowane w całości.
  - Opisy i kursy wskazują pozycję i wiersz płatności przez indeks w tym
    samym żądaniu.
  - Tworzenie jest idempotentne (klucz operacji). Ponowienie zwraca całą odpowiedź, także komunikaty
    i podpowiedź o fakturze w skrzynce KSeF (przegląd `98c977d`, R30).
  - Numer ewidencyjny nadaje się z serii rodzaju, gdy pole jest puste.
- `DELETE /documents/{id}?rowVersion=` — usunięcie z historią.
  - Odmowa, gdy na dokument wskazuje inny dokument, np. korekta.
- `GET /document-dictionaries` — definicje kolumn 14 słowników i kartoteki
  towarów.
- `GET /document-dictionaries/{name}` oraz `POST` i `PUT` — edycja słowników.
  - Wpis wyłącza się kolumną „aktywny”; od 2026-12-26 nieużywany można też usunąć (`DELETE`, ADR-092 §11.25).

**Walidacja:**

- Sprawdzamy tylko długości i precyzję zgodne z typami SQL, wartości
  wewnętrzne Vatowca i istnienie powiązań (FK).
- Nie sprawdzamy zgodności kwot (zasada 1) ani wymagalności pól FA(3)
  (zasada 7).

### 7.2. Ekrany Avalonia (2026-11-29)

- **Menu:**
  - DOKUMENTY → Dokumenty;
  - SŁOWNIKI → Słowniki dokumentów;
  - KARTOTEKI → Towary i usługi.

  Wszystkie pozycje wymagają prawa „Odczyt dokumentów”. Zapis, usuwanie
  i edycja słowników wymagają prawa „Edycja dokumentów”.
- **Lista dokumentów:**
  - filtr tekstowy, kierunek i rodzaj;
  - kolumny: rodzaj, numer, numer ewidencyjny, daty, kontrahent, kwota,
    krótki opis;
  - stronicowanie po 50.
- **Formularz dokumentu:**
  - nagłówek ze wszystkimi polami z pkt 3.1;
  - zakładki: pozycje (pola dodatkowe w rozwijanej sekcji), stopka VAT,
    strony, płatności z rachunkami i rozliczeniem, opisy, powiązania, kursy.
  - Kwoty wpisuje się z przecinkiem albo kropką.
  - Opisy i kursy wskazują pozycję lub wiersz płatności z listy. Usunięcie
    pozycji przesuwa te wskazania.
  - Kontrahentów do list wyboru wyszukuje się z formularza (wymaga prawa
    odczytu kontrahentów).
  - Rachunki pobiera się z kartoteki wybranego kontrahenta.
  - Usunięcie dokumentu wymaga zaznaczenia „Potwierdzam usunięcie”.
  - Niezapisane zmiany chroni to samo pytanie o porzucenie co w kartotece.
- **Słowniki i towary:** jeden ekran dla 14 słowników.
  - Pola formularza powstają z definicji kolumn API. Powiązania z innymi
    słownikami są listami wyboru.
  - Kody wewnętrzne (np. `Goods`, `Year`) mają polskie etykiety.
  - Wpis wyłącza się polem „Aktywny”, a nieużywany można usunąć (ADR-092 §11.25).
- **Testy:**
  - modele widoku na atrapie API;
  - natywne okno ze zrzutami (`VATOWIEC_REAL_UI=1`, katalog
    `%LOCALAPPDATA%\Vatowiec\Verification\ADR-049`).

### 7.3. Forma płatności w importach (2026-12-29)

Polecenie właściciela 2026-12-29: import nie może gubić formy płatności. Dotąd
KSeF i FakturaXL zapisywały ją tylko przy terminie albo zapłacie, więc faktura
z samą formą płatności traciła tę informację. Innej formy płatności z KSeF
i formy zapłaty ze starego VATowca program w ogóle nie czytał.

**Reguła** (wyłącznie `PaymentMethodBook` i `ImportedPayments`):

- Forma płatności całego dokumentu trafia do wierszy `DUE`. Bez terminu ma
  własny wiersz `METHOD`.
- Wiersz `PAID` ma tylko formę, którą źródło podaje przy tej zapłacie. Program
  nie przenosi na zapłatę formy całej faktury.
- Brak formy w źródle to brak formy w dokumencie.
- Gdy słownik ma kilka pozycji tego samego kodu albo nazwy, decyduje jedyna
  aktywna. Kilku aktywnych program nie rozstrzyga.

**Źródła:**

| Źródło | Skąd forma | Gdy słownik jej nie zna |
|---|---|---|
| KSeF, FA(3) | `FormaPlatnosci` 1–7 według kodu FA(3) w słowniku | uwaga w polu „Wymaga uwagi” |
| KSeF, inna forma | `PlatnoscInna` z `OpisPlatnosci`: pozycja słownika o tej nazwie i bez kodu FA(3), inaczej „Inny” | opis wystawcy w uwagach dokumentu |
| FakturaXL | `rodzaj_platnosci` według nazwy | nazwa w uwagach dokumentu i ostrzeżenie w podglądzie |
| Stary VATowiec | `KD.ZAPLATA` według nazwy | nazwa w uwagach dokumentu i uwaga przy wierszu |
| JPK_FA | wzór nie ma tego pola | import formy nie dopisuje i nie kasuje |

**Lista i formularz** pokazują formę z terminu, potem z wiersza `METHOD`, a na
końcu z zapłaty. Zmiana zapisuje się w tym samym wierszu, a wyczyszczenie
usuwa wiersz `METHOD`, w którym nic już nie zostało.

**Stary VATowiec:** forma zapłaty należy do skrótu rekordu. Dokument
przeniesiony przed tą zmianą nie jest przez nią „zmieniony w starym programie”
(`LegacyDocument.IsUnchanged`), bo inaczej import zastąpiłby go razem
z ewidencją VAT.

**Dokumenty zaimportowane wcześniej — ODRZUCONE** (właściciel 2026-12-29:
„tylko dla nowo importowanych zmiana”). Same się nie
uzupełnią:

- z KSeF — ponowne dodanie zastępuje całą treść, a dokumentów poprawionych
  ręcznie albo ujętych w ewidencji nie rusza;
- z FakturaXL — dokument o tej samej treści jest „bez zmian”;
- ze starego VATowca — dokument jest już „przeniesiony”.

Bezpieczne uzupełnienie dopisywałoby wyłącznie wiersz `METHOD`, na polecenie
użytkownika i po podglądzie, z wpisem w historii zmian. Warunki dla dokumentu:

1. żaden jego wiersz płatności nie ma formy;
2. źródło podaje ją jednoznacznie: plik XML w skrzynce KSeF, ponownie pobrany
   dokument FakturaXL albo paczka starego programu;
3. z historii zmian nie wynika, że użytkownik formę usunął lub zmienił;
4. dokument nie jest w trakcie wysyłki do KSeF.

Kwoty, daty, ewidencja VAT i księga zostają bez zmian, więc można tak uzupełnić
także dokument ujęty w ewidencji. Wymaga decyzji właściciela.

Testy: `ImportedPaymentsTests`, `ImportedPaymentsSqlTests`,
`LegacyDocumentTests`, `KsefFaWriterTests`, `DocumentFieldEditsTests`,
`SimpleDocumentDesktopTests`, `JpkFaImportSqlTests`, `LegacyImportSqlTests`.

### 7.4. Faktury zaliczkowe rozliczane fakturą końcową (2026-12-29)

Polecenie właściciela 2026-12-29: program ma czytać z KSeF powiązania faktury
końcowej z zaliczkami i pokazywać je w szczegółach dokumentu.

**Co podaje FA(3).** Element `FakturaZaliczkowa` (najwyżej 100) ma albo numer
KSeF zaliczki, albo — dla zaliczki wystawionej poza KSeF — jej numer. Daty
i kwoty nie ma. Każda zaliczka to osobne powiązanie `ADV` z numerem dokładnie
takim jak na fakturze.

**Dobór dokumentu** (wyłącznie `AdvanceLinks`):

- z numerem KSeF — dokument o tym samym numerze KSeF;
- z samym numerem — dokument o tym numerze, tego samego wystawcy i kierunku,
  z nie późniejszą datą wystawienia i tym samym nabywcą, gdy oba dokumenty go
  mają. Korekty, faktury końcowe i uproszczone odpadają;
- brak dokumentu albo kilka możliwości — zostaje sam numer. Właściwy dokument
  może wskazać użytkownik na zakładce „Powiązania”.

**Później.** Gdy zaliczka trafi do dokumentów po fakturze końcowej, powiązanie
powstaje samo: przy imporcie z KSeF, FakturaXL, JPK i starego VATowca oraz przy
zapisie dokumentu przez użytkownika. Treść i wersja faktury końcowej się nie
zmieniają. Historia dostaje wpis `DocumentRelation`, a nie `Document`, bo ten
rozstrzyga, czy dokument poprawiono ręcznie. Dokumentu w trakcie wysyłki do KSeF
program nie dowiązuje.

**Szczegóły dokumentu** mają zakładkę „Zaliczki”, widoczną tylko przy
dokumencie, który je rozlicza: numer, data, numer KSeF, wartość brutto, waluta
i informacja, gdzie jest zaliczka. Dane, których faktura końcowa nie podaje,
pochodzą z powiązanego dokumentu albo z faktury o tym samym numerze KSeF
w skrzynce. Bez nich pola są puste. Kwota nie uwzględnia późniejszych korekt.

**Obliczenia się nie zmieniają.** Zaliczka nie jest fakturą korygowaną, więc
przy korekcie faktury końcowej nie wyznacza miesiąca VAT (`VatEntryService`)
ani kursu waluty (`DocumentRates`). Kontrola księga ↔ VAT (ADR-102) korzystała
z powiązań `ADV` już wcześniej i teraz widzi je także przy fakturach z KSeF.

**Usuwanie.** Zaliczki wskazanej przez fakturę końcową nie da się usunąć, dopóki
powiązanie istnieje (jak faktury korygowanej).

**Dokumenty zaimportowane wcześniej.** Oryginał XML jest w skrzynce, więc
powiązania da się odtworzyć:

- ponowne „Dodaj do dokumentów” uzupełnia je w dokumencie niepoprawianym
  i nieujętym w ewidencji;
- dokumentów poprawionych ręcznie albo ujętych w ewidencji ta droga nie rusza,
  bo zastępuje całą treść.

*ODRZUCONE* (właściciel 2026-12-29: „tylko dla nowo importowanych zmiana”):
polecenie, które po podglądzie dopisuje z oryginału
XML same powiązania `ADV`. Dotyczyłoby tylko dokumentów połączonych ze skrzynką
i bez żadnego powiązania `ADV`, a dokumenty w trakcie wysyłki pomijało. Reszty
dokumentu i ewidencji by nie zmieniało. Wdrożenie wymaga decyzji właściciela.

Testy: `AdvanceLinksTests`, `AdvanceLinksSqlTests`, `DocumentDetailsDesktopTests`,
`DocumentWindowChecks`.
