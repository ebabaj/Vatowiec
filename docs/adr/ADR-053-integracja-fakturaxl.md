# ADR-053: integracja z API programu FakturaXL

Data: 2026-11-30. **Status: PRZYJĘTY przez właściciela i wdrożony 2026-11-30**
(baza, API, ekrany; pkt 6).

Powiązane:

- ADR-049 (tabele dokumentów), ADR-050 (adres z datą „obowiązuje od”);
- ADR-051 i ADR-052 (import JPK — wspólne zasady: podgląd, kontrahenci,
  uzupełnianie dokumentów, historia importów);
- ADR-052 pkt 7.1 (FakturaXL w JPK_FA podaje zakupy z zamienionymi stronami).

## 1. Po co

Właściciel prowadzi faktury w FakturaXL i chce pobierać je do Vatowca
bezpośrednio z programu, bez pośrednictwa plików JPK. API podaje pełne
dokumenty — także faktury kosztowe (zakupy) z właściwymi stronami, czego
plik JPK_FA z FakturaXL nie zapewnia.

## 2. Co daje API (na podstawie dokumentacji producenta)

Źródło: strona „API w programie do faktur online — FakturaXL”
(`https://www.fakturaxl.pl/?page=api`), zapisana przez właściciela jako PDF
w nieśledzonym `materiały/` (strona blokuje pobieranie automatyczne).

### 2.1. Transport i dostęp

- Każda metoda to osobny adres `https://program.fakturaxl.pl/api/<metoda>.php`,
  wywoływany POST-em z treścią XML (UTF-8, pola tekstowe mogą być w CDATA);
  odpowiedź też w XML. Brak środowiska testowego w dokumentacji.
- Uwierzytelnianie: element `<api_token>` w treści każdego żądania. Token
  dotyczy konta FakturaXL (jednej firmy). Wynik operacji w `<kod>` (np. 5 —
  dokument odczytany, 2 — przekroczona liczba zapytań, 3 — zły token,
  70 — klucz zablokowany, 900 — prace konserwacyjne).
- Limity częstotliwości (osobno dla każdej metody): lista dokumentów co 5 s,
  odczyt jednego dokumentu co 1 s, lista klientów co 5 s, odczyt klienta
  co 1 s, lista z KSeF co 10 s. Zakres dat listy dokumentów — najwyżej
  31 dni; strona — najwyżej 500 wyników.

### 2.2. Metody przydatne do pobierania

- `lista_dokumentow.php` — lista dokumentów: zakres dat (`data_od`,
  `data_do`, według daty wystawienia, sprzedaży albo wpływu —
  `pokazuj_wedlug_daty`), albo zmienione od chwili (`data_aktualizacji_od`),
  albo dodane w przedziale (`data_dodania_od/do`); filtry: sprzedaż/koszty
  (`rodzaj_faktury_koszty` 1/2), typ, status zapłaty, klient, dział.
  Zwraca: id, numer, typ, rodzaj (przychód/koszt), id i nazwę kontrahenta,
  daty (wystawienia, sprzedaży, wpływu), sumy netto/VAT/brutto, walutę, kurs,
  status zapłaty, dane KSeF (status, numer, data nadania).
- `dokument_odczytaj.php` — pełny dokument: typ i rodzaj, numer, daty
  (w tym termin płatności, data opłacenia), kwota opłacona, waluta, kurs,
  tabela NBP i data kursu, forma płatności, miejsce wystawienia, numery
  zamówienia i umowy, uwagi; **sprzedawca i nabywca z adresem w polach**
  (ulica z numerem, kod, miejscowość, kraj), NIP z rodzajem identyfikatora
  (NIP / VAT UE / inny), rachunek bankowy; do 5 odbiorców z rolami KSeF;
  pozycje (nazwa, kod i id produktu, PKWiU, GTU, rabat, ilość, jednostka,
  cena netto i brutto, stawka, wartość netto i brutto, wiersze opisowe);
  korekta (id i numer faktury korygowanej, przyczyna); KSeF (status, numer,
  data nadania, błąd); relacje z innymi dokumentami; tagi.
- `lista_klientow.php`, `klient_odczytaj.php` — kartoteka klientów
  (nazwa, NIP, adres w polach, kontakt, rachunek, rola KSeF, IDWew, status,
  daty dodania i zmiany).
- `pdf_p.php` — wydruk PDF dokumentu (Base64); `dokument_ksef_wizualizacja`
  — wizualizacja KSeF faktury kosztowej.
- `lista_dokumentow_z_ksef.php`, `dodanie_faktury_pobranej_z_ksef.php` —
  faktury zakupu pobrane przez FakturaXL z KSeF, jeszcze niedodane do kosztów.

Typy dokumentów (`typ_faktury`, 0–36): m.in. 0 Faktura VAT, 3 końcowa,
4 korekta, 5 marża, 6 rachunek, 11 zaliczkowa, 12 odwrotne obciążenie,
14 paragon, 16 VAT RR, 21 dowód wewnętrzny, 22 WDT, 23–25 eksport, 26 WNT,
27–29 import; dokumenty niefiskalne (proforma, zamówienie, KP/KW, WZ/PZ,
oferta, noty) też są na liście.

### 2.3. Czego API nie podaje wprost

- Stopki VAT według stawek — tylko sumy dokumentu i stawki pozycji (stopkę
  liczymy z pozycji).
- Oznaczeń JPK_V7 (GTU jest przy pozycji; oznaczenia dokumentu — np. MPP —
  przekazuje się przy wystawianiu, w odczycie ich nie widać).
- Okresu VAT — rejestr VAT nadal z JPK_V7 (ADR-051).

## 3. Propozycja (wstępna, do pytań w pkt 4)

- Token API zapisany per firma, zaszyfrowany jak klucz DataPort (Ustawienia
  firmy → Integracje zewnętrzne → FakturaXL). Wywołania wykonuje serwer
  (API Vatowca), z kolejką przestrzegającą limitów producenta.
- Pobieranie dokumentów za wybrany okres (lista + odczyt każdego dokumentu),
  z podglądem jak przy JPK: nowe, do uzupełnienia, kompletne. Sprzedaż
  i koszty jako dokumenty sprzedaży i zakupu z właściwymi stronami.
- Dopasowanie do kartoteki dokumentów jak w ADR-052 (wystawca + numer, numer
  KSeF), zapamiętanie id dokumentu FakturaXL przy dokumencie, kontrahenci
  i adresy jak w ADR-052 (adres w polach, z datą „obowiązuje od”).

## 4. Decyzje właściciela (2026-11-30)

1. **Tylko pobieranie** z FakturaXL do Vatowca. Właściciel jako biuro
   rachunkowe wcześniej wprowadzał klientom koszty do FakturaXL, żeby mieli
   je pod ręką; teraz FakturaXL ma wszystko z KSeF, więc wysyłanie z Vatowca
   nie ma sensu. Token API jest per firma (każdy klient biura ma swoje
   konto FakturaXL).

2. **Tylko na żądanie**: użytkownik podaje miesiąc, program pobiera wszystkie
   przychody i koszty z tego miesiąca (z podglądem przed zapisem). API nie
   podaje, czy miesiąc jest zamknięty w FakturaXL (jest tylko kod błędu 21
   przy zapisie), więc tego nie sprawdzamy.

3. **Miesiąc**: przychody według daty wystawienia, koszty według daty wpływu
   (`pokazuj_wedlug_daty` 0 i 2 — osobne zapytania dla `rodzaj_faktury_koszty`
   1 i 2).

4. **Typy dokumentów** (`typ_faktury`):
   - pobieramy: 0 Faktura VAT, 2 Faktura MP, 3 końcowa, 4 korekta, 5 marża,
     6 bez VAT (rachunek), 8 nota korygująca, 11 zaliczkowa, 12 odwrotne
     obciążenie, 15 nota odsetkowa, 16 VAT RR, 17 nota uznaniowa,
     19 nota obciążeniowa, 21 dowód wewnętrzny, 22 WDT, 23–25 eksport,
     26 WNT, 27–29 import;
   - nie pobieramy: 1 proforma, 7 zamówienie, 9 KP, 10 KW, 18 wezwanie do
     zapłaty, 35 oferta oraz dokumentów magazynowych (20 dowód dostawy,
     30 WZ, 31 PZ, 32 MM, 33 RW, 34 PW);
   - paragony (14) i korekty paragonów (36): pole „Pobieraj paragony” przy
     pobieraniu — zaznaczone: wszystkie, niezaznaczone: żadne. Nie
     rozróżniamy fiskalnych i niefiskalnych (nie wiadomo, czy odczyt podaje
     `typ_faktur_podtyp`; do sprawdzenia kiedyś na prawdziwych danych).

5. **Ponowne pobranie miesiąca nadpisuje** dokumenty pobrane wcześniej
   z FakturaXL, jeśli zmieniły się w FakturaXL, a w Vatowcu nikt ich nie
   edytował (historia zmian dokumentu). Dokument poprawiony ręcznie
   w Vatowcu albo ujęty w ewidencji VAT, w księdze lub w ewidencji przychodów
   zostaje bez zmian, a podgląd go wskazuje. Od 2026-12-31 program pyta, czy
   zastąpić treść takiego dokumentu, a dokument bez pozycji uzupełnia od razu,
   także ujęty w ewidencji (ADR-092 §11.30). Przy dokumencie
   zapamiętujemy id dokumentu FakturaXL i skrót pobranej treści.

6. **Faktury z KSeF czekające na dodanie do kosztów** (zmienia decyzję 1 —
   jedna operacja zapisu w FakturaXL). Właściciel sam dodaje faktury
   kosztowe w FakturaXL i decyduje, co jest kosztem. Vatowiec:
   - przy pobieraniu miesiąca pokazuje listę faktur pobranych przez
     FakturaXL z KSeF i niedodanych do kosztów (`lista_dokumentow_z_ksef.php`:
     numer, sprzedawca, NIP, data, kwoty, numer KSeF — bez pozycji);
   - na „Dodaj do kosztów” wywołuje w FakturaXL
     `dodanie_faktury_pobranej_z_ksef.php`, a następnie pobiera powstałą
     fakturę kosztową (`dokument_odczytaj.php`) i zapisuje ją jako fakturę
     zakupu — w obu programach jest to samo;
   - API nie ma metody oznaczenia „Nie dodawaj”; odrzucenie jest możliwe
     tylko w FakturaXL (Vatowiec może najwyżej ukryć fakturę u siebie).

7. **Rodzaj kosztu w KPiR** wybierany przy każdej fakturze w Vatowcu przy
   „Dodaj do kosztów” (Towary handlowe / Pozostałe wydatki, domyślnie
   Pozostałe wydatki) i przekazywany w `kpir_rodzaje_kosztow`.

## 5. Plan wdrożenia (rozstrzygnięcia techniczne)

- **Token**: per firma, zaszyfrowany jak klucz DataPort (Data Protection,
  osobny cel ochrony), w Ustawieniach firmy → Integracje zewnętrzne →
  FakturaXL; zmiana z historią (bez treści tokenu). Prawo: zarządzanie
  integracjami firmy.
- **Wywołania** wykonuje serwer Vatowca (nie aplikacja), z bramką limitów
  producenta per token i metodę (lista co 5 s, odczyt co 1 s, lista KSeF
  co 10 s, dodanie do kosztów co 2 s); kod 2 (limit) — odczekanie i ponowienie;
  tylko adres `https://program.fakturaxl.pl/api/`. Treść odpowiedzi nie
  trafia do dziennika.
- **Pobieranie miesiąca**: zapytania listy w kawałkach do 31 dni (miesiąc
  mieści się w jednym), strony po 500, potem odczyt każdego dokumentu.
  Odczyt trwa około sekundy na dokument, więc pobranie działa w tle
  (jak uzupełnianie z GUS) — ekran pokazuje postęp, potem podgląd, potem
  zapis jak w imporcie JPK (historia importów, `FormCode = FAKTURAXL`).
- **Dokument**: rodzaj z `typ_faktury` i przychód/koszt (np. VAT → FS/FZ,
  korekta → FKS/FKZ, zaliczkowa → FZS/FZZ, końcowa → FRS/FRZ, VAT RR → FRR,
  dowód wewnętrzny → DW, noty → NKO/NKR, paragon → RF); numer, daty
  (wystawienia, sprzedaży, wpływu → otrzymania), waluta, kurs z tabelą NBP
  (kurs DOCUMENT), kwota należności, termin i zapłata (płatności dokumentu),
  numer KSeF, miejsce wystawienia, uwagi; strony z właściwymi rolami
  (sprzedaż: firma → nabywca; koszt: dostawca → firma); pozycje; korekta —
  powiązanie z fakturą korygowaną (numer i przyczyna, dokument po id
  FakturaXL, gdy jest w kartotece); GTU pozycji ze słownika GTU.
- **Stopka VAT** liczona z pozycji według stawek (netto, VAT = brutto −
  netto); kategoria z typu dokumentu (WDT, eksport, WNT, import usług,
  odwrotne obciążenie, VAT RR) albo krajowa.
- **Powiązanie z FakturaXL**: nowa tabela łącząca dokument z id dokumentu
  FakturaXL i skrótem pobranej treści (decyzja 5); dopasowanie najpierw po
  tym powiązaniu, potem po numerze KSeF, potem po wystawcy, numerze, dacie
  i kwocie (dokumenty z JPK_V7 i JPK_FA zostają uzupełnione jak w ADR-052).
  Decyzja właściciela 2026-12-24: przy innej dacie albo kwocie powstaje osobny
  dokument z opisem w „Wymaga uwagi”, widocznym też w podglądzie (reguła
  `SameInvoice`, ADR-055 §12).
- **Kontrahenci** jak w ADR-051/052: dopasowanie po NIP / VAT UE (rodzaj
  identyfikatora z FakturaXL), brakujący zakładani z nazwą, numerem
  i adresem w polach z datą „obowiązuje od” (tylko gdy kontrahent nie ma
  adresu rejestrowego).
- **Ekran**: DOKUMENTY → FakturaXL: miesiąc, pole „Pobieraj paragony”,
  „Pobierz”, postęp, podgląd (nowe / do aktualizacji / poprawione ręcznie —
  bez zmian / kompletne), „Zapisz”; obok lista faktur z KSeF do dodania do
  kosztów z wyborem rodzaju kosztu KPiR i przyciskiem „Dodaj do kosztów”.
- **Testy**: atrapa serwera FakturaXL z XML-ami z dokumentacji (fikcyjne
  dane); bez wywołań prawdziwego API w testach automatycznych.

## 6. Wdrożenie

### 6.1. Baza (2026-11-30)

Migracja firm `FakturaXlIntegration`:

- `security.FakturaXlConfiguration` — zaszyfrowany token API (jak
  `security.DataPortConfiguration`);
- `doc.FakturaXlFetches` — zadania pobrania miesiąca (okres, paragony,
  stan `Running`/`Ready`/`Failed`/`Saved`, postęp, błąd, kto zlecił, import
  po zapisie);
- `doc.FakturaXlFetchDocuments` — poczekalnia pobranych dokumentów (id
  FakturaXL, przychód/koszt, treść XML, skrót), unikalne w zadaniu;
- `doc.FakturaXlDocuments` — powiązanie dokumentu Vatowca z id dokumentu
  FakturaXL i skrótem treści (unikalne po obu stronach). Usunięcie dokumentu
  usuwa powiązanie.

### 6.2. API (2026-11-30)

- `Core.Application/FakturaXl.cs`: `FakturaXlXml` (odczyt odpowiedzi
  `dokument_odczytaj`, `lista_dokumentow`, `lista_dokumentow_z_ksef`),
  `FakturaXlMapping` (typy pobierane, rodzaj dokumentu, kontrahent,
  klucz kontrahenta, stawki i kategorie, stopka z pozycji).
- **Kontrahent dokumentu**: FakturaXL zapisuje kontrahenta w `<nabywca>`
  także w kosztach (przykład faktury VAT RR w dokumentacji: rolnik w
  `<nabywca>`), a firmę w `<sprzedawca>`. Kontrahentem jest sekcja, której
  NIP nie jest NIP-em firmy; bez NIP firmy — `<nabywca>`.
- `Core.Infrastructure/Integrations/FakturaXlClient.cs`: POST z XML na stały
  adres `https://program.fakturaxl.pl/api/<metoda>.php` (jak `curl`
  z `POSTFIELDS` w przykładach), token w treści; bramka limitów per token
  i metodę, kod 2 — odczekanie i do 5 ponowień; komunikaty dla kodów
  z „Zwracane kody”. Token chroniony Data Protection z DPAPI, osobny
  pierścień kluczy (`ServerKeys/FakturaXL`, poza repozytorium).
- Usługa w tle `FakturaXlFetchWorker`: listy przychodów (data wystawienia)
  i kosztów (data wpływu) miesiąca, odczyt każdego dokumentu do poczekalni;
  data wpływu z listy dopisywana do treści, gdy odczyt jej nie ma.
  Pobranie „w toku”, którego nie ma w kolejce serwera (serwer uruchomiono
  ponownie), program pokazuje jako przerwane, z opisem, i pozwala pobrać
  miesiąc jeszcze raz (2026-12-24).
- `FakturaXlImporter`: rodzaje zmian `New`, `Fill`, `Update`, `Same`,
  `Edited` (ręczna zmiana w Vatowcu po ostatnim zapisie z FakturaXL —
  historia zmian z korelacją spoza `fakturaxl…`), `Present`, `Skip`.
  Zapis tą samą drogą co formularz (`DocumentEndpoints.DeleteChildren` /
  `AddChildren`), historia zmian, powiązanie z id i skrótem treści.
  Import widoczny w historii importów (`FormCode = FAKTURAXL`).
- Endpointy: `GET/PUT/DELETE /integrations/fakturaxl` (token),
  `GET/POST /fakturaxl/fetches`, `GET .../{id}/preview`, `POST .../{id}/save`,
  `GET /fakturaxl/ksef?period=`, `POST /fakturaxl/ksef/{id}/costs`
  (`KpirKind` 0/1).
- Testy na atrapie (dane fikcyjne w kształcie przykładów z dokumentacji);
  prawdziwego API nie wywołano — pierwsza próba na koncie właściciela.

### 6.3. Ekrany (2026-11-30)

- **Ustawienia firmy → Integracje zewnętrzne → FakturaXL**: wpisanie,
  zmiana i usunięcie tokenu (prawo `ManageCompanyIntegrations`, potwierdzenie
  usunięcia). Program pokazuje tylko stan „zapisany / brak”, nigdy tokenu.
- **DOKUMENTY → FakturaXL — pobieranie dokumentów** (`FakturaXlView`,
  `FakturaXlViewModel`):
  - miesiąc `RRRR-MM` (domyślnie poprzedni), pole „Pobieraj paragony”,
    przycisk „Pobierz”; postęp pobierania odświeżany co 3 s;
  - podgląd: liczba przychodów i kosztów, rodzaje zmian (nowe, do
    uzupełnienia, zmienione w FakturaXL, bez zmian, poprawione ręcznie
    w Vatowcu — zostają, pominięte), nowi kontrahenci, adresy, ostrzeżenia
    i lista dokumentów; „Zapisz” zapisuje dokumenty i import;
  - sekcja „Faktury z KSeF czekające w FakturaXL”: lista miesiąca, przy każdej
    fakturze wybór kolumny KPiR (Pozostałe wydatki — domyślnie, Towary
    handlowe) i przycisk „Dodaj do kosztów”; po dodaniu faktura jest od razu
    zapisana w Vatowcu, przycisk znika.
- Pobieranie i dodawanie do kosztów wymagają `EditDocuments`; samo otwarcie
  ekranu — `ViewDocuments`.
- Testy modelu widoku na atrapie API (`FakturaXlDesktopTests`).
- Pierwsza próba na koncie właściciela (2026-11-30): pobrane miesiące 2026-02,
  2026-03 i 2026-04 bez błędów, 2026-03 zapisany. Wylogowanie w trakcie próby
  wynikało ze sztywnego terminu sesji — zmienione w ADR-054.

### 6.4. Dokument bez wystawcy (2026-12-24)

Faktura, która jest już w Vatowcu bez wystawcy (ten sam sprzedawca, numer, data i kwota),
nie tworzy drugiego dokumentu. Podgląd pobrania prosi o wpisanie wystawcy; po ponownym
pobraniu dokument się uzupełni. Reguła: ADR-055 §12.

### 6.5. Forma płatności (2026-12-29)

Forma płatności bez terminu zapisuje się we własnym wierszu, a nazwa spoza
słownika (np. „Przelewy24”) zostaje w uwagach dokumentu i w ostrzeżeniach
podglądu. Data opłacenia nie dostaje formy faktury. Reguła: ADR-049 §7.3.
