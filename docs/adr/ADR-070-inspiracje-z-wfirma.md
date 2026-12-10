# ADR-070: co warto przejąć z wFirma — analiza dokumentacji API

Data: 2026-12-10. **Status: PROPOZYCJA** — analiza do oceny właściciela. Nic nie jest
wdrożone ani przesądzone. Każdy przyjęty punkt dostanie własny ADR (albo uzupełnienie
istniejącego) przed zmianą tabel lub kodu.

Powiązane: ADR-031 (warunki finansowe kontrahenta), ADR-042 i ADR-057 (tabele),
ADR-049 (tabele dokumentów), ADR-065 (wizualizacja PDF), ADR-066 (rachunek
dokumentu), ADR-069 (ewidencja VAT), SPECYFIKACJA §6 i §7.

## 1. Źródło i granice

- Dokumentacja API wFirma: `https://doc.wfirma.pl/`. Strona jest publikacją kolekcji
  Postman; treść odczytana 2026-12-10 z publicznej kolekcji (opis ogólny i 38
  modułów: kontrahenci, faktury, korekty, pozycje, płatności, kasy, serie, etykiety,
  notatki, dokumenty, wydatki, towary, stawki VAT, pojazdy, KPiR, terminy, webhooki,
  magazyn i in.).
- Dokumentacja API pokazuje **model danych i pojęcia** wFirma, a nie ekrany.
  Wnioski dotyczą tego, co wFirma przechowuje i jak to udostępnia.
- Przejmujemy **pomysły**, nie teksty, nazwy ani wygląd. wFirma to usługa w chmurze;
  Vatowiec to program instalowany u użytkownika, z osobną bazą każdej firmy
  (ADR-014). Rozwiązania typowo chmurowe pomijamy (pkt 5).

## 2. Co Vatowiec już ma (wFirma potwierdza kierunek)

1. **Serie numeracji ze wzorem i zerowaniem** — wFirma: wzór typu
   `FV [numer]/[rok]`, numer początkowy, zerowanie co rok / miesiąc / dzień.
   Vatowiec: `doc.NumberingSeries` (wzór, okres zerowania, źródło daty) — ADR-049 §3.2a.
2. **Role podmiotów trzecich KSeF** (faktor, odbiorca, płatnik, JST, grupa VAT itd.)
   — u nas strony dokumentu z rolami, ADR-049 §3.6.
3. **Rodzaj identyfikatora podatkowego** kontrahenta (NIP, VAT UE, PESEL, inny, brak)
   — u nas ADR-030 i ADR-063.
4. **Warunki handlowe kontrahenta**: domyślny termin, forma płatności, rabat
   procentowy — u nas ADR-031 (`ContractorTradeTerms`), osobno dla sprzedaży i zakupu.
5. **Kurs NBP z numerem tabeli i datą** w dokumencie — u nas ADR-048 i tabela kursów
   dokumentu.
6. **GTU, PKWiU, procedury, stawka OSS w pozycji** — u nas w pozycji i w kartotece
   towarów.
7. **Numer KSeF i data przyjęcia przy fakturze** — u nas w nagłówku dokumentu.
   Statusu wysyłki nie potrzebujemy: Vatowiec tylko pobiera z KSeF (ADR-055).

Ważna różnica: wFirma to przede wszystkim program do **wystawiania** faktur.
Vatowiec faktur nie wystawia — dokumenty przychodzą z KSeF, FakturaXL i importów
JPK (AGENTS.md, decyzja z 2026-11-27). Dlatego funkcje wFirma związane
z wystawianiem i wysyłką faktur trafiły do pkt 5.

## 3. Propozycje — warto wdrożyć przy najbliższych etapach

### 3.1. Stan zapłaty dokumentu i „kwota po korektach”

**W wFirma:** każda faktura ma pola wyliczane: *stan płatności* (rozliczona /
nierozliczona / nieokreślona), *zapłacono*, *pozostało*, *razem* oraz *razem
z uwzględnieniem korekt*. Płatności są osobnymi wpisami przypiętymi do faktury lub
wydatku (data, kwota, forma). Wpłatę przy wystawieniu („zapłacono” na wydruku)
oznacza znacznik *płatność początkowa*. Przy fakturze walutowej wpłata może trafić
na rachunek w walucie albo w PLN — wtedy zapisuje się też kwotę w PLN (różnice
kursowe).

**W Vatowcu:** są terminy płatności (`DocumentPayments`) i rozliczenia z dokumentu
(`DocumentSettlements`), ale nie ma rejestru zapłat ani stanu zapłaty (PAY-001,
PAY-002 — P1).

**Propozycja:**

1. Tabela zapłat dokumentu: data, kwota, waluta, forma płatności, rachunek lub kasa,
   kwota w PLN przy zapłacie walutowej, znacznik „wpłata przy wystawieniu”.
2. Na liście dokumentów kolumny wyliczane (bez zapisu w nagłówku): *zapłacono*,
   *pozostało*, *stan zapłaty*, *razem po korektach* (dokument plus wszystkie jego
   korekty z `DocumentRelations`).
3. Kolumna „razem po korektach” przyda się od razu, jeszcze przed modułem zapłat.

Rozwinięcie modelu (rozrachunek — zapłata — rozliczenie) i lista pułapek do
uniknięcia: [ADR-071](ADR-071-inspiracje-z-symfonia-connector.md).

### 3.2. Skutek księgowy dokumentu i osobna data do KPiR

**W wFirma:** wydatek ma pole *skutek księgowy* z wartościami: KPiR i VAT, tylko
KPiR, tylko VAT, bez skutku. Ma też osobną *datę księgowania do KPiR*, niezależną
od daty w rejestrze VAT. Korekta ma osobną datę księgowania do KPiR lub ewidencji
przychodów.

**W Vatowcu:** ADR-069 przyjął zasadę „nic nie wchodzi samo” i domyślny rejestr VAT
dla rodzaju dokumentu. KPiR i ryczałt (M2) nie mają jeszcze projektu.

**Propozycja na etap M2:**

1. W słowniku rodzajów dokumentów domyślny skutek: VAT, KPiR, ewidencja przychodów
   (ryczałt), brak — w dowolnym zestawieniu.
2. W dokumencie możliwość zmiany skutku dla tego jednego dokumentu.
3. Osobna data dla KPiR / ewidencji przychodów, podpowiadana z daty VAT, zmieniana
   przez użytkownika. Zgodne z SPECYFIKACJA §5.1: „data obowiązku VAT ≠ data
   przychodu PIT”.

### 3.3. Stawka ryczałtu w towarze i w pozycji

**W wFirma:** towar ma domyślną stawkę ryczałtu, pozycja faktury ma stawkę ryczałtu
(obowiązkową przy ewidencji przychodów), a dokument „inny przychód” — stawkę dla
całego dokumentu.

**W Vatowcu:** ani towar (`Products`), ani grupa towarów, ani pozycja
(`DocumentLines`) nie mają stawki ryczałtu. RYC-001 (P0) wymaga ewidencji przychodów
według stawek w obrębie jednego dokumentu.

**Propozycja:**

1. Słownik stawek ryczałtu (edytowalny, jak inne słowniki VAT).
2. Domyślna stawka w grupie towarów i w towarze, kopiowana do pozycji (tak jak
   dziś stawka VAT i kategoria księgowa).
3. Dla dokumentów bez pozycji (większość zakupów i importów) — stawka w podziale
   dokumentu przy wpisie do ewidencji przychodów, analogicznie do wiersza ewidencji
   VAT z ADR-069.

### 3.4. Etykiety (znaczniki) wspólne dla całego programu

**W wFirma:** jeden słownik etykiet — nazwa, kolor tekstu, kolor tła oraz
zaznaczenie, gdzie etykieta jest dostępna (faktury, wydatki, towary, kontrahenci,
płatności, deklaracje, dokumenty kasowe…). Każdy obiekt może mieć wiele etykiet;
po etykietach się wyszukuje.

**W Vatowcu:** brak.

**Propozycja:**

1. Słownik etykiet firmy z kolorami i listą miejsc użycia.
2. Przypisanie wielu etykiet do kontrahenta, dokumentu i towaru (później zapłat).
3. W tabelach (ADR-042, ADR-057) kolumna z kolorowymi etykietami i filtr po
   etykiecie. To tania funkcja, którą użytkownik zobaczy od razu
   („do wyjaśnienia”, „dla biura”, „spór”, „sezonowe”).

### 3.5. Notatki i załączniki przy dowolnym obiekcie

**W wFirma:** notatki i dokumenty (pliki, odsyłacze, wydruki z szablonu) przypina się
do dowolnego obiektu przez parę *nazwa modułu + identyfikator*. Każdy obiekt ma
licznik notatek i załączników widoczny na liście. Załączniki są pogrupowane
w zbiory (księgowe, deklaracje, kadry, magazyn).

**W Vatowcu:** pole `Notes` w nagłówku dokumentu i w kartotece; załączniki (DOC-007,
P1) są odłożone (ADR-049 §3.9a).

**Propozycja:**

1. Jedna tabela notatek z datą i autorem (wiele notatek do jednego obiektu,
   historia rozmowy z klientem, uwagi biura).
2. Jedna tabela załączników: plik albo odsyłacz, nazwa, typ pliku, rozmiar, zbiór;
   treść pliku w bazie firmy (kopia zapasowa jednej firmy obejmuje wtedy wszystko —
   ORG-010).
3. Na listach kolumna „spinacz / notatki” z liczbą.

### 3.6. Pojazdy i powiązanie pozycji kosztu z pojazdem lub środkiem trwałym

**W wFirma:** kartoteka pojazdów — numer rejestracyjny, rodzaj, forma własności
(leasing, własny, inny), sposób używania (mieszany / wyłącznie firmowy), wartość
i data umowy leasingu, znacznik „poniżej limitu 150 tys. zł”. Pozycja faktury może
wskazać pojazd, środek trwały albo wyposażenie; wydatek ma rodzaje „paliwo do
pojazdu” i „wydatek na pojazd”.

**W Vatowcu:** odliczenie VAT 50% załatwia rejestr VAT „Samochód (50%)” (ADR-069).
Brakuje danych samego pojazdu. ADR-069 §10 zapowiada osobny ADR o korektach
odliczenia, w tym art. 90b (zmiana przeznaczenia samochodu 50% / 100%).

**Propozycja:** przy tamtym ADR (i przy AST-001) zaprojektować:

1. kartotekę pojazdów: numer rejestracyjny, forma własności, sposób używania
   (mieszany / wyłącznie firmowy, z datą zmiany — potrzebną do art. 90b), wartość
   i limit przy leasingu,
2. wskazanie w dokumencie zakupu (pozycji lub podziale): pojazd / środek trwały /
   wyposażenie,
3. na tej podstawie podpowiedź rejestru VAT i — w KPiR — części kosztu (75% przy
   użytku mieszanym, limit wartości); użytkownik może zmienić.

Dla mikrofirm to częsty przypadek; dziś użytkownik musi pamiętać o nim sam.

## 4. Propozycje — na dalsze etapy

### 4.1. Publiczne API (SPECYFIKACJA §7.2, poziom 3)

Wzorce wFirma warte przejęcia, gdy będziemy projektować API dla integratorów:

1. **Stały zestaw czynności** w każdym module: pobierz, wyszukaj, dodaj, zmień,
   usuń, plus nieliczne czynności dodatkowe (pobierz PDF, wyślij).
2. **Wyszukiwanie z warunkami**: równe, różne, większe, mniejsze, „zawiera”, „jest
   puste”, „jedno z listy”, łączone przez „i”, „lub”, „nie”; sortowanie po kilku
   polach; **wybór zwracanych pól**; strony z liczbą wszystkich wyników.
   Uwaga: u nas wyszukiwanie tylko po dozwolonych kolumnach (ADR-042) — to zostaje.
3. **Zakresy uprawnień aplikacji** w parze „odczyt / zapis” dla każdego modułu.
4. **Błędy walidacji przypięte do pola i do zagnieżdżonego rekordu** (np. „pozycja
   nr 2 — nazwa: pole nie może być puste”), z ogólnym statusem odpowiedzi.
5. **Pole na identyfikator z systemu integratora** w dokumencie (wFirma:
   `id_external`) — ułatwia uzgadnianie i zapobiega duplikatom razem
   z idempotencją z SPECYFIKACJA §5.3.
6. **Jawny błąd „trwa odtwarzanie firmy z kopii”** zamiast ogólnego — do
   sprawdzenia, czy nasze API (ADR-044) już tak odpowiada.

Czego **nie** przejmujemy: OAuth 1.0a z podpisem jawnym tekstem, ciche wybieranie
„domyślnej” firmy, gdy nie podano firmy (u nas firma zawsze jawna — ADR-015),
JSON z numerowanymi kluczami „0”, „1”.

### 4.2. Zdarzenia dla dodatków (webhooki)

**W wFirma:** subskrypcja zdarzeń z adresem zwrotnym i formatem (XML/JSON):
wystawienie faktury, dodanie płatności, zmiana stanu towaru, **zmiana statusu
faktury w KSeF**; jest też czynność „wywołaj próbnie”.

**Propozycja:** zdarzenie pobrania faktury z KSeF (`KsefInvoiceReceived`) już jest
na liście w SPECYFIKACJA §7.5. Z wFirma warto przejąć tylko próbne wywołanie
zdarzenia przy konfigurowaniu dodatku.

### 4.3. Zaległości i odsetki

**W wFirma:** znacznik na kontrahencie „wysyłaj przypomnienia o niezapłaconych
fakturach” oraz moduł odsetek.

**Propozycja** (z PAY-003, P2, po zapłatach z pkt 3.1): raport zaległości
z wyliczeniem odsetek ustawowych za opóźnienie w transakcjach handlowych (tabela
stóp w bazie systemowej, jak kursy — ADR-048), wezwanie do zapłaty jako wydruk.

### 4.4. Kasa gotówkowa

**W wFirma:** kasy z walutą, stanem początkowym i własnymi seriami KP / KW;
płatność gotówkowa trafia do wybranej kasy.

**Propozycja** (P2): kasa jako miejsce zapłaty obok rachunku bankowego (pkt 3.1),
dokumenty KP / KW jako rodzaje dokumentów z własnymi seriami, raport kasowy.

### 4.5. Terminarz

**W wFirma:** terminy jednorazowe i cykliczne (dzień tygodnia, dzień miesiąca),
grupy terminów, powiązanie z kontrahentem.

**Propozycja** (P2): terminarz podatkowy firmy — JPK_V7 do 25., zaliczki PIT do 20.,
ZUS, terminy płatności faktur — na pulpicie i pasku stanu (wzorem ADR-068).

## 5. Rozważone i nie proponowane

1. **Wystawianie i wysyłka faktur** — Vatowiec faktur nie wystawia. Z tego powodu
   pomijamy: wysyłkę faktury e-mailem z szablonem i automatyczną wysyłkę, gotowe
   teksty uwag na faktury, domyślny język wydruku (faktury dwujęzyczne), pro formę
   i ofertę z czynnością „wystaw fakturę z pro formy”, sposób liczenia od netto /
   brutto przy wystawianiu. Wrócimy do nich tylko wtedy, gdy właściciel zmieni
   decyzję o wystawianiu.

2. **Korekta pozycja do pozycji** (wFirma: pozycja korekty wskazuje pozycję
   korygowaną) — ADR-049 przyjął wiersze „przed / po korekcie” jak w FA(3).
   Zostaje.
3. **Zaszyta lista typów dokumentów i osobne typy „robocza”** — u nas słownik
   edytowalny; stan dokumentu odłożony do etapu księgowania (ADR-049 §5).
4. **Okresy obowiązywania stawek VAT** (wFirma ma okresy przy stawkach) — właściciel
   nie chce wersjonowania słowników; użytkownik wie, co robi.
5. **Sprzedaż wysyłkowa z nieznaną datą dostawy** (data uzupełniana później) —
   u nas data sprzedaży może być pusta i zmieniona, a miesiąc w ewidencji VAT
   wybiera użytkownik (ADR-069 §7.1).
6. **Magazyn, produkcja, paragony fiskalne, e-paragony, Allegro, księgi handlowe
   (dekretacja, rok obrotowy)** — poza zakresem (SPECYFIKACJA §2.3).
7. **Panel klienta z odsyłaczem do faktury, pakiety abonamentowe, weryfikacja
   firmy przez operatora** — rozwiązania usługi w chmurze.
8. **Duplikat faktury i „faktura anulowana”** — dotyczą wystawcy; po wejściu KSeF
   tracą znaczenie.
9. **Zdarzenie zmiany statusu faktury w KSeF** — Vatowiec nie wysyła do KSeF.

## 6. Proponowana kolejność

1. Etykiety (3.4) oraz notatki i załączniki (3.5) — niezależne od podatków, szybko
   widoczne.
2. Stawka ryczałtu (3.3) i skutek księgowy z datą KPiR (3.2) — przed projektem
   KPiR i ryczałtu (M2).
3. Zapłaty i stan zapłaty (3.1) — razem z PAY-001/002.
4. Pojazdy (3.6) — razem z ADR o korektach odliczenia i ze środkami trwałymi.
5. Punkty z części 4 — gdy dojdziemy do publicznego API, dodatków i rozrachunków.

## 7. Do decyzji właściciela

Które punkty z części 3 i 4 przyjąć i w jakiej kolejności. Dla każdego przyjętego
punktu powstanie osobny projekt tabel do akceptacji.
