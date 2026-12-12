# Raport analizy spójności ADR-049 i diagramu

Data: 2026-11-28.

**Wniosek:** diagram w dużej mierze odpowiada ADR-049, ale model wymaga
uzupełnień przed akceptacją i implementacją. Najważniejsze problemy dotyczą
zachowania oryginalnej treści faktury, grupowania danych powtarzalnych oraz
rozdzielenia danych całej korekty od danych dokumentów korygowanych.

Raport zapisuje ustalenia przeglądu. Proponowane rozwiązania wymagają
rozstrzygnięcia przez właściciela; nie zmieniają decyzji zapisanych w ADR-049,
ADR-050 ani arkuszu.

## Zakres i materiały

Analiza obejmuje spójność modelu danych, jego diagramu oraz możliwość
jednoznacznego odtworzenia treści faktury FA(3).

Materiały:

- [ADR-049 — tabele dokumentów](ADR-049-tabela-dokumentow.md);
- [diagram ADR-049 i ADR-050](ADR-049-diagram.html);
- [ADR-050 — historia danych kontrahenta](ADR-050-historia-danych-kontrahenta.md);
- arkusz właściciela `Vatowiec_ADR-049_tabele.xlsx` (poza repozytorium — nie jest śledzony);
- [oficjalny schemat FA(3)](https://crd.gov.pl/wzor/2025/06/25/13775/schemat.xsd);
- [broszura MF dotycząca FA(3), marzec 2026](https://ksef.podatki.gov.pl/media/jknpcymf/broszura-informacyjna-dotyczaca-struktury-logicznej-fa-3-04032026.pdf).

Ocena dotyczy projektu. Nie stanowi potwierdzenia działania importera,
eksportera ani migracji, które według statusu ADR nie są jeszcze wdrożone.

## Problemy wymagające rozstrzygnięcia

### 1. Zachowanie treści faktury a odczyt z edytowalnych danych

**Miejsce:** ADR-049 §1, §2 pkt 1, §3.6, §3.9 i §3.9a; ADR-050 §4.

Dokument ma być zapisany dokładnie tak, jak go wystawiono. Jednocześnie nazwy
i adresy stron pochodzą z historii kartoteki, rachunki z kartoteki rachunków,
a treść zamówienia z innego dokumentu. Wsteczna zmiana historii kontrahenta,
edycja rachunku lub zmiana zamówienia mogą zmienić treść odtwarzaną dla
wcześniej zapisanej faktury. ADR-049 i ADR-050 wprost opisują część tych skutków.

Historia wybierana wyłącznie po dniu wystawienia nie wystarcza również do
zapisania dwóch faktur tego samego kontrahenta z tego samego dnia, jeśli
wystawca podał na nich różne dane. Taką różnicą może być literówka, którą
zgodnie z zasadami projektu trzeba zachować. Ten sam problem dotyczy danych
stron przed korektą.

**Skutek:** nie można równocześnie zagwarantować zachowania danych wystawcy
i automatycznej zmiany tych danych po edycji kartotek.

**Propozycja:** utrwalać dane użyte na dokumencie albo wskazywać konkretną,
niezmienną wersję tych danych. Kartoteki mogą nadal dostarczać podpowiedzi
i służyć do powiązania faktury z kontrahentem. Rozwiązanie musi umożliwiać
zachowanie różnic między dokumentami tego samego podmiotu.

To konflikt pomiędzy zapisanymi wymaganiami. Odczyt danych z kartoteki jest
świadomą decyzją właściciela, dlatego jej zmiana wymaga uzgodnienia.

### 2. Zmiany słowników mogą zmieniać dawne dokumenty

**Miejsce:** ADR-049 §2 pkt 2–5, §3.2, §3.3, §3.5, §3.6 i §3.9.

FK zabezpiecza przed usunięciem użytego wpisu, ale sam nie zabezpiecza przed
zmianą jego znaczenia. Zmiana `InvoiceKind`, kodu GTU, odpowiednika roli
w FA(3), mapowania VAT albo nazwy innej formy płatności może zmienić treść
XML odtwarzanego z dawnych dokumentów.

`SchemaVersion` w `VatFaMappings` wskazuje wersję wzoru, lecz nie utrwala
konkretnej wersji edytowalnego przypisania. Podobnie skopiowanie do pozycji
identyfikatora wpisu słownika nie utrwala treści tego wpisu.

**Propozycja:** rozdzielić edycję etykiet wyświetlanych od zmiany znaczenia.
Znaczenie użytego wpisu powinno być niezmienne lub wersjonowane, ewentualnie
wartości potrzebne do odtworzenia faktury powinny zostać utrwalone przy zapisie.
Należy także określić jednoznaczny wybór mapowania kategorii, stawki i wersji
wzoru.

### 3. Opisy nie określają grup danych powtarzalnych

**Miejsce:** ADR-049 §3.8, zwłaszcza odrzucenie numeru wpisu oraz rodzaje
`REGISTRY` i `TRANSPORT`.

FA(3) dopuszcza powtarzalne grupy `Transport` i `Rejestry`. Płaska lista
kluczy i wartości bez identyfikatora grupy nie określa, które nazwy i numery
rejestrowe należą do jednego wpisu ani które dane przewoźnika i adresy należą
do jednego transportu. Źródło struktury: [schemat FA(3)](https://crd.gov.pl/wzor/2025/06/25/13775/schemat.xsd).

Przykładowo dwa wpisy `PelnaNazwa` i dwa wpisy `KRS` nie pozwalają odtworzyć
przypisania nazw do numerów. Kolejność technicznych identyfikatorów wierszy
nie zastępuje jawnej reguły grupowania.

**Propozycja:** osobne tabele dla takich struktur albo jawne grupowanie opisów,
z obsługą potrzebnych poziomów zagnieżdżenia. Pozostawienie obecnych kolumn
wymagałoby zdefiniowania dodatkowego sposobu kodowania grup, np. w kluczach
lub wartościach; ADR takiego sposobu nie opisuje.

### 4. Dane całej korekty zapisano przy powiązaniach

**Miejsce:** ADR-049 §3.7.

W FA(3) pola `PrzyczynaKorekty`, `TypKorekty`, `OkresFaKorygowanej`,
`NrFaKorygowany` i `P_15ZK` należą do danych faktury korygującej. Powtarzalna
jest lista `DaneFaKorygowanej`. Źródło: [schemat FA(3)](https://crd.gov.pl/wzor/2025/06/25/13775/schemat.xsd).

Obecny model pozwala zapisać różne wartości pól dotyczących całej korekty
w kilku wierszach COR tej samej faktury. Nie określa, którą wartość wyeksportować.

**Propozycja:** tabela `DocumentCorrectionDetails` z najwyżej jednym rekordem
na dokument. `DocumentRelations` przechowuje dane identyfikujące poszczególne
dokumenty powiązane. Usuwa to potrzebę powielania wspólnych danych korekty
i uzgadniania ich między wierszami.

### 5. Wyliczanie znacznika zapłaty może zmienić informację wystawcy

**Miejsce:** ADR-049 §3.9, reguła wyliczania `ZnacznikZaplatyCzesciowej`.

ADR nakazuje wyznaczać znacznik na podstawie sumy płatności. Jeżeli wystawca
oznaczył zapłatę całości, ale podane przez niego kwoty nie pokrywają należności,
program odtworzy inną informację. Jest to sprzeczne z zasadą zachowania
dokumentu także z błędami wystawcy.

**Propozycja:** zapisywać znacznik z faktury. Wynik porównania kwot może być
osobną informacją programu i nie powinien zastępować wartości źródłowej.

### 6. Deklaracja kompletności FA(3) przekracza opisany zakres

**Miejsce:** ADR-049 §1, §3.6, §3.9, §3.9a, §3.11 i §6; ADR-050 §2.

Świadomie pominięto m.in. kontakty z faktury, numer klienta, GLN, znacznik
rachunku własnego banku i załącznik. Nie jest to zgodne z ogólną deklaracją
przechowywania całej treści faktury. Końcowe zastrzeżenie wymienia jedynie
pominięty załącznik.

Dodatkowo model nie wskazuje miejsca na `IDNabywcy`, które służy powiązaniu
danych nabywców przy korektach. Jest to inne pole niż `NrKlienta` i `KsefIdWew`.
Znaczenie opisuje [broszura MF](https://ksef.podatki.gov.pl/media/jknpcymf/broszura-informacyjna-dotyczaca-struktury-logicznej-fa-3-04032026.pdf).

**Propozycja:** uzgodnić, czy celem jest pełne zachowanie treści, czy obsługa
określonego podzbioru FA(3). W drugim przypadku należy jawnie wymienić
wyłączenia i zawęzić deklarację kompletności. `IDNabywcy` wymaga osobnego
rozstrzygnięcia.

## Możliwości uproszczenia modelu

### Jedno źródło informacji o wystawcy

Wystawca występuje jako `Documents.IssuerId` oraz jako rola `InvoiceIssuer`
w tabeli stron. Trzeba określić relację między tymi zapisami i zachowanie,
gdy wystawcą jest sam sprzedawca.

Możliwe uproszczenie to ustalanie wystawcy z tabeli stron, ze sprzedawcą jako
domyślnym wystawcą. W takim wariancie osobne `IssuerId` może być zbędne.
Wyszukiwanie duplikatów powinno uwzględniać sprzedawcę; podmiot wystawiający
fakturę w jego imieniu nie jest równoważnym identyfikatorem.

### Pojedyncze dane płatności w jednym rekordzie

Forma płatności całej faktury, znacznik zapłaty, skonto, link i IPKSeF mogą
tworzyć jeden rekord szczegółów płatności. Terminy i zapłaty pozostają danymi
powtarzalnymi. Takie rozwiązanie zmniejsza liczbę warunków zależnych od
`PaymentKind` i rozproszenie danych płatności między tabelą płatności a opisami.

### Opisy do prostych informacji

WZ, dodatkowy tekst lub numer partii dobrze pasują do tabeli opisów.
Transport i rejestry z własnymi polami i powtórzeniami będą czytelniejsze
jako jawne struktury. Uproszczenie należy oceniać przez liczbę reguł potrzebnych
do poprawnego zapisu i odczytu, a także przez liczbę tabel.

## Diagram i szczegóły techniczne

- **Powiązania HTML:** sprawdzono 49 deklaracji `data-fk`. Wszystkie mają
  istniejące cele; identyfikatory HTML nie są powtórzone. To kontrola struktury
  diagramu, nie dowód poprawności przyszłych ograniczeń SQL.
- **Klucz form płatności:** diagram oznacza razem `Id, Code` jako PK.
  W istniejącej konfiguracji `PaymentMethodConfiguration` kluczem głównym jest
  `Id`, a `Code` kluczem alternatywnym. Należy oznaczyć je oddzielnie;
  `PaymentMethodCode` wskazuje `Code`.
- **Opcjonalność i liczności:** diagram warto uzupełnić o oznaczenia
  wymaganych i opcjonalnych relacji oraz ograniczenia liczby wpisów,
  szczególnie dla stron, korekt i zamówienia.
- **Sprzeczna wymagalność:** ADR-049 §3.3 określa `Annex15` jako wymagane,
  po czym stwierdza, że kolumny 4–28 mogą być puste. Zakres tego zdania
  obejmuje również `Annex15` i wymaga korekty redakcyjnej.
- **Przynależność do dokumentu:** samodzielne FK do dokumentu i pozycji
  nie gwarantują, że wskazana pozycja należy do wskazanego dokumentu.
  Trzeba określić taką ochronę dla opisów i kursów, a analogicznie dla kursu
  wskazującego wiersz płatności. Możliwym rozwiązaniem są złożone FK.
- **Współbieżność:** `RowVersion` nagłówka zmienia się przy aktualizacji
  nagłówka. Zapis samych pozycji lub innych tabel zależnych nie zmienia go
  automatycznie. Każda operacja zmieniająca dokument powinna sprawdzać jego
  wersję i aktualizować nagłówek w tej samej transakcji.

## Elementy warte zachowania i kolejność decyzji

Warto zachować podział na nagłówek, pozycje, stopkę VAT, strony i powiązania,
osobną bazę firmy, zapis kwot podanych przez wystawcę oraz kopię kursu
w dokumencie bez FK do kursów w bazie systemowej.

Przed akceptacją ADR zalecana jest następująca kolejność:

1. Rozstrzygnięcie niezmienności danych faktury oraz zakresu zachowywanej
   treści FA(3).
2. Ustalenie zasad zmian użytych słowników i mapowań.
3. Rozdzielenie danych całej korekty od listy dokumentów korygowanych.
4. Ustalenie grupowania transportu i wpisów rejestrowych.
5. Utrwalenie znacznika zapłaty i rozstrzygnięcie miejsca dla `IDNabywcy`.
6. Ocena uproszczeń wystawcy i płatności.
7. Uzgodnienie ADR, diagramu i arkusza oraz doprecyzowanie integralności
   i współbieżności przed przygotowaniem migracji.
