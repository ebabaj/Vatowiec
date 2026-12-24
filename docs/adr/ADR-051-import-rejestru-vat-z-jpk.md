# ADR-051: import rejestru VAT z pliku JPK_V7M / JPK_V7K

Data: 2026-11-30. **Status: PRZYJĘTY (2026-11-30); wdrożony 2026-11-30 — baza, API i ekran (pkt 6).** Dalszy rozwój
ewidencji VAT (wpisy z dokumentów, ponowny import z konfliktami): ADR-069.

Powiązane:

- ADR-049 (tabele dokumentów);
- ADR-018 (kontrahenci);
- SPECYFIKACJA §5 (dokument a rejestr VAT) i §6.5 (VAT, JPK).

## 1. Po co

Właściciel chce co miesiąc wczytywać do kartoteki dokumentów rejestr VAT
z innego programu księgowego. Źródłem jest plik JPK_V7M(3) albo JPK_V7K(3),
który ten program i tak wytwarza. Dla księgowego dane z pliku wystarczają.

Import uruchamia użytkownik: wskazuje plik w programie raz w miesiącu.
Nie jest to zadanie uruchamiane automatycznie.

## 2. Co jest w pliku (na podstawie schematu XSD)

Sprawdzone na oficjalnym schemacie JPK_V7M(3) (przestrzeń nazw
`http://crd.gov.pl/wzor/2025/12/19/14090/`) i na próbnym pliku z jednego
miesiąca, około 3 tys. wierszy. Plik próbny nie trafia do repozytorium.

Wiersz sprzedaży (`SprzedazWiersz`) ma:

- kraj, numer i nazwę kontrahenta;
- numer dowodu, datę wystawienia, opcjonalnie datę sprzedaży;
- numer KSeF albo jedno z oznaczeń `OFF`, `BFK`, `DI`;
- oznaczenie dowodu (`RO`, `WEW`, `FP`);
- oznaczenia `GTU_01`–`GTU_13` i procedur (`TP`, `MR_T` i inne);
- pola kwot `K_10`–`K_36` i `K_360`, oraz sprzedaż marżową.

Wiersz zakupu (`ZakupWiersz`) ma:

- kraj, numer i nazwę dostawcy;
- numer dowodu, datę wystawienia (`DataZakupu`), opcjonalnie datę wpływu;
- numer KSeF albo `OFF`/`BFK`/`DI`;
- oznaczenie dowodu (`MK`, `VAT_RR`, `WEW`) i `IMP`;
- pola `K_40`–`K_47` oraz zakup marżowy.

Wnioski, które wpływają na projekt:

1. **Rejestr zakupów nie ma stawek.** Jest tylko netto i VAT do odliczenia,
   osobno dla środków trwałych (`K_40`/`K_41`) i pozostałych zakupów
   (`K_42`/`K_43`). Stopki VAT według stawek z tego nie odtworzymy.
2. **Ten sam dokument bywa w obu rejestrach.** Import usług, WNT
   i odwrotne obciążenie są w sprzedaży (VAT należny) i w zakupach (VAT
   naliczony). W pliku próbnym dotyczyło to wszystkich takich dokumentów.
3. **Okres VAT to nie data dokumentu.** Znaczna część dokumentów
   z pliku za dany miesiąc ma datę wystawienia z innego miesiąca.
   Dokument (ADR-049) nie ma pola okresu.
4. **Kontrahent ma tylko kraj, numer i nazwę.** Adresu nie ma.
5. Pole `K_19`/`K_20` to stawka „22% albo 23%”, a `K_17`/`K_18` — „7%
   albo 8%”. Konkretną stawkę trzeba wyliczyć z proporcji VAT do netto.
6. Część deklaracyjna (`P_10`–`P_53`) to sumy. Nie opisuje dokumentów.

## 3. Propozycja

### 3.1. Rejestr VAT jako osobne zapisy

Zgodnie z SPECYFIKACJA (rejestr VAT jest osobnym zapisem powiązanym
z dokumentem) proponuję nowe tabele w schemacie `doc`:

- `VatRegisterEntries` — jeden wiersz rejestru: dokument, rejestr
  (sprzedaż albo zakup), okres (rok i miesiąc), import, z którego pochodzi
  (pusty, gdy wpisany ręcznie), oraz dwie daty z korekt art. 89a (termin
  płatności, data zapłaty);
- `VatRegisterAmounts` — kwoty wiersza: kod pola (`K_19`, `K_43` itd.)
  i kwota. Tylko niezerowe pola. Kod pola zamiast kolumn, bo nowa wersja
  schematu dodaje pola (tak było z `K_360`);
- `VatRegisterMarkers` — oznaczenia wiersza: `GTU_13`, `TP`, `MPP`, `RO`,
  `MK`, `IMP`, `BFK`, `OFF`, `DI` i inne, jako kody;
- `VatRegisterImports` — historia importów: okres, nazwa i skrót pliku,
  cel złożenia (złożenie albo korekta), program, który wytworzył plik,
  kto i kiedy importował, liczby wierszy.

Jeden dokument może mieć kilka wierszy rejestru: w sprzedaży i w zakupach,
a także w różnych okresach.

### 3.2. Dokumenty z wierszy

- Wiersz z numerem dowodu i kontrahentem staje się dokumentem w kartotece:
  numer, data wystawienia, data sprzedaży, data otrzymania (`DataWplywu`),
  numer KSeF.
- Sprzedaż: wystawca to Twoja firma (kontrahent 0), nabywca to kontrahent
  z wiersza. Zakup: wystawca to dostawca, nabywca to Twoja firma.
- Wiersz sprzedaży z samym VAT należnym od nabycia (import usług, WNT,
  odwrotne obciążenie, import towarów) to dokument **zakupu**, ten sam,
  co odpowiadający mu wiersz zakupu.
- Rodzaj dokumentu wynika z oznaczeń: `RO` → raport fiskalny,
  `WEW` → dowód wewnętrzny, `VAT_RR` → faktura VAT RR, `IMP` → dokument
  celny; pozostałe → faktura sprzedaży albo zakupu, a przy kwotach ujemnych
  → korekta. Rodzaj można później zmienić w formularzu.
- Dokument, który już jest w kartotece (ten sam wystawca i ten sam numer),
  nie jest tworzony drugi raz ani nadpisywany. Dostaje tylko wiersz
  rejestru.

### 3.3. Kontrahenci

- Szukamy w kartotece po kraju i numerze: NIP dla Polski, numer VAT UE
  dla krajów UE, numer podatkowy dla pozostałych.
- Gdy nie ma, import zakłada kontrahenta z krajem, numerem i nazwą z pliku.
  Tyle wystarcza zgodnie z zasadą minimalnej wymagalności.
- Numer `brak` (sprzedaż osobom fizycznym) — dokument bez nabywcy.
- Przy wyborze pliku jest pole „Uzupełnij adresy nowych kontrahentów
  z GUS” (pkt 3.6).

### 3.6. Adresy z GUS

- Dotyczy tylko kontrahentów **założonych przez ten import**, z polskim NIP.
  Istniejących kontrahentów import nie zmienia.
- GUS podaje adres siedziby (rejestrowy) wszystkich podmiotów z REGON.
  Biała lista MF też ma adres, ale tylko dla podatników VAT i przy
  mniejszym dziennym limicie zapytań, więc źródłem jest GUS.
- Zapytania idą po imporcie, w tle, jedno na raz i nie częściej niż co
  2 s (obecna bramka `RegistryThrottle`, dzienny limit 10 000). Przy
  tysiącu kontrahentów to około pół godziny. Import nie czeka na GUS.
- Każde zapytanie trafia do istniejącej historii sprawdzeń
  (`audit.ExternalVerifications`), a uzupełnienie adresu — do historii
  zmian kontrahenta.
- Wynik: adres siedziby, REGON i pełna nazwa z GUS. Gdy GUS nie zna
  numeru albo nie odpowiada, kontrahent zostaje bez adresu, a program
  pokazuje, ilu kontrahentów nie udało się uzupełnić.
- Dotychczasowa zasada „GUS nigdy sam nie zapisuje danych” (AGENTS.md)
  dostaje wyjątek: dla kontrahentów założonych przez import, na wyraźne
  zaznaczenie pola przez użytkownika.
- Kontrahenci zagraniczni — bez uzupełniania (ewentualnie VIES później).

### 3.4. Przebieg w programie

1. DOKUMENTY → Import rejestru VAT (JPK) → wybór pliku i pole
   „Uzupełnij adresy nowych kontrahentów z GUS”.
2. Serwer sprawdza plik: zgodność ze schematem XSD, NIP podmiotu równy NIP
   firmy, sumy kontrolne.
3. Podgląd: okres, liczba dokumentów nowych i już istniejących, liczba
   nowych kontrahentów, ostrzeżenia.
4. „Importuj” — całość w jednej transakcji, z historią zmian.

Ponowny import tego samego okresu (np. po korekcie JPK) zastępuje wiersze
rejestru z poprzedniego importu tego okresu. Dokumenty i kontrahenci
zostają.

### 3.5. Czego nie robimy teraz

- Nie importujemy części deklaracyjnej.
- Nie przechowujemy samego pliku XML, tylko jego skrót i nazwę.
- Nie zakładamy pozycji dokumentu.
- Nie uzupełniamy kontrahentów zagranicznych ani istniejących.
- Nie wytwarzamy JPK z Vatowca (to osobny etap, VAT-005).

## 4. Decyzje właściciela (2026-11-30)

1. Rejestr VAT to oddzielna tabela (pkt 3.1), nie pola w dokumencie.
2. Dokumenty sprzedaży dostają przy imporcie stopkę VAT wyliczoną z pól K
   (stawka 23% albo 8% z proporcji). Zakupy stopki nie dostają, bo plik
   nie ma stawek.
   Uzupełnienie 2026-12-24 (przegląd kodu, C4): stawka musi się zgadzać co do
   grosza, a bez tego w granicach 5 groszy (zaokrąglenia pozycji). Gdy pasują
   obie stawki albo żadna, dokument zapisuje się bez stawki, z opisem w „Wymaga
   uwagi”. Podgląd wymienia takie faktury, a plik nie jest już odrzucany.

3. Ponowny import tego samego okresu zastępuje wiersze rejestru
   z poprzedniego importu (pkt 3.4). Oba pliki właściciel ma u siebie
   i może je porównać.
4. Cel importu: zasilić bazę prawdziwymi danymi, żeby sprawdzać i oglądać
   program. Docelowo kierunek jest odwrotny — Vatowiec będzie wytwarzał
   plik JPK (VAT-005). Import nie musi więc obsługiwać każdego przypadku
   z pełną starannością docelowej funkcji.

5. Import sam zakłada brakujących kontrahentów (pkt 3.3). Przy wyborze
   pliku można zaznaczyć uzupełnianie adresu rejestrowego z GUS, z
   poszanowaniem limitów zapytań (pkt 3.6).

## 6. Wdrożenie

### 6.1. Baza (2026-11-30)

Migracja firmy `VatRegisterAdr051` dodaje w schemacie `doc`:

- `VatRegisterImports` — okres `Period` jako `RRRRMM` (CHECK: miesiąc 1–12),
  kod i wariant formularza, cel złożenia, nazwa pliku, SHA-256 pliku,
  program, data wytworzenia pliku, aktor importu, liczby wierszy,
  znacznik „uzupełnij z GUS” i `ReplacedByImportId` (import, który go
  zastąpił);
- `VatRegisterEntries` — dokument, rejestr (`Sale`/`Purchase`, CHECK),
  okres, import (pusty przy wpisie ręcznym), numer wiersza z pliku,
  termin płatności i data zapłaty z art. 89a;
- `VatRegisterAmounts` — kod pola i kwota, unikalne w wierszu;
- `VatRegisterMarkers` — kod oznaczenia, unikalny w wierszu;
- `VatRegisterImportContractors` — kontrahenci założeni przez import
  i stan uzupełniania z GUS (`Pending`, `Done`, `NotFound`, `Failed`,
  `Skipped`).

Wszystkie FK bez kaskad. Dokument nie dostał pola okresu.

### 6.2. API (2026-11-30)

- Odczyt pliku i reguły zamiany: `JpkVatParser` i `JpkVatMapping`
  (`Core.Application/JpkVat.cs`). Elementy czytane po nazwie lokalnej;
  akceptowane `JPK_V7M` i `JPK_V7K` w wariantach 3 i 2 (wariant 2 — okresy
  do stycznia 2026 — ma te same pola ewidencji bez KSeF i K_360; sprawdzone
  na XSD `2021/12/27/11149`). Sumy kontrolne
  `PodatekNalezny` (bez FP) i `PodatekNaliczony` liczone według opisów
  w XSD; niezgodność blokuje import.
- Pełnej walidacji XSD nie ma (schemat importuje kilka plików MF); jest
  kontrola struktury, dat, kwot i sum.
- `POST /vat-register/imports/preview` — podgląd bez zapisu;
  `POST /vat-register/imports` — import w jednej transakcji (blokady
  `ContractorHierarchy` i `DocumentCreate`, idempotencja `VatImport`);
  `GET /vat-register/imports` — historia; `POST
  /vat-register/imports/{id}/gus` — wznowienie uzupełniania (ponawia też
  nieudane); `GET /documents/{id}/vat-register` — wiersze rejestru
  dokumentu.
- Prawa: import — odczyt i edycja dokumentów oraz kontrahentów; pole GUS
  — dodatkowo sprawdzanie w rejestrach.
- Dopasowanie dokumentu: numer KSeF albo wystawca i numer (bez spacji,
  wielkie litery). Dokument istniejący nie jest zmieniany.
- Kod nowego kontrahenta: kraj i numer (np. `PL1234563218`,
  `DE123456789`), z przyrostkiem `-2`… przy zajętym kodzie.
- Stopka VAT sprzedaży w PLN (kwoty JPK); waluta dokumentu pusta. K_14,
  marża, pola zakupowe i korekty zostają tylko w rejestrze.
- GUS: usługa w tle `VatRegisterGusWorker` z kolejką w pamięci. Działa
  tylko przy GUS w trybie produkcyjnym (dane testowe GUS nie trafiają do
  kartoteki). Uzupełnia nazwę, REGON (gdy pusty) i adres rejestrowy (gdy
  go nie ma), z historią sprawdzeń i zmian kontrahenta. Po restarcie API
  uzupełnianie wznawia się z ekranu importu.
- Usunięcie dokumentu usuwa też jego wiersze rejestru.
- Próba na pliku właściciela (wycofana): około 3 tys. dokumentów i tysiąc
  kontrahentów w kilka sekund.

### 6.3. Ekrany (2026-11-30)

- DOKUMENTY → Import rejestru VAT (JPK): `VatImportView` /
  `VatImportViewModel`. Wybór pliku od razu wysyła podgląd; „Importuj”
  używa tego samego klucza operacji. Pole GUS jest aktywne tylko z prawem
  sprawdzania w rejestrach. Historia importów pokazuje postęp GUS
  i odświeża się co 5 s, dopóki serwer uzupełnia adresy; „Wznów
  uzupełnianie z GUS” po restarcie API albo po błędach.
- Formularz dokumentu: zakładka „Rejestr VAT” (tylko do odczytu) z
  okresem, rejestrem, kwotami pól K i oznaczeniami.
- Natywny test okna `VatImportUiTests` zapisuje zrzuty w
  `%LOCALAPPDATA%\Vatowiec\Verification\ADR-051`.

### 6.4. Kilka podmiotów z GUS (decyzja właściciela 2026-11-30)

- GUS potrafi zwrócić dla jednego NIP kilka podmiotów (siedziba, jednostki
  lokalne, kilka działalności). Adapter zwraca je jako listę kandydatów
  (`RegistryData.Candidates`: nazwa, REGON, rodzaj P/F/LP/LF, adres).
- Program porównuje nazwę z kartoteki z nazwą każdego kandydata metodą
  odporną na przesunięcia (`NameSimilarity`: odległość edycyjna po
  sprowadzeniu do wielkich liter i pominięciu interpunkcji) i liczy
  zgodność w procentach.
- Wskazanie: dokładnie jeden kandydat z zgodnością co najmniej w progu;
  przy kilku takich — jedyna siedziba (P/F) wśród nich, bo jednostki lokalne
  mają zwykle tę samą nazwę. Inaczej decyduje użytkownik.
- Próg to parametr instalacji, domyślnie 50%: Ustawienia instalacji → GUS
  (`security.GusConfiguration.NameMatchThreshold`, migracja
  `GusNameMatchThreshold`, zmiana z audytem).
- Import: wskazany kandydat jest przyjmowany automatycznie; bez wskazania
  kontrahent dostaje stan `Choice` (migracja `VatRegisterGusChoice`)
  i czeka na wybór na ekranie importu. Wybór działa tylko na podmiotach
  z zapisanego sprawdzenia GUS, bez ponownego zapytania.
- Ekran importu pokazuje listę kontrahentów nieuzupełnionych z GUS
  z przyczyną słowami (`GET .../imports/{id}/problems`).
- Ręczne „Sprawdź w GUS” w karcie kontrahenta pokazuje kandydatów ze
  zgodnością nazw i zaznaczonym wskazaniem; przeniesienie do szkicu
  dotyczy wybranego kandydata.
