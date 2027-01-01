# ADR-092: Układ „lista i szczegóły”, menu z pinezką i ewidencja VAT z tabeli dokumentów

Status: **PRZYJĘTY** przez właściciela 2026-12-23 („Tak, zgadzam się na dwa pola i akceptuję ADR-092. Wdrażaj, commituj i rób pushe.”),
wdrożony 2026-12-23 krokami z §8. Stan wdrożenia: §11.
Powiązane: ADR-079 (standard ekranu i tabel), ADR-061 (aktywna komórka, Enter), ADR-069 (ewidencja VAT), ADR-082 i ADR-085 (księga, ryczałt),
ADR-081 (zamknięte okresy), ADR-072 i ADR-076 (deklaracje i wysyłka), ADR-057 (zapis po komórce), ADR-049 (dokumenty).
Makieta: [ekran-dokumenty-wariant-c.html](../makiety/ekran-dokumenty-wariant-c.html) (otwiera się w przeglądarce, dane fikcyjne).

## 1. Decyzje właściciela

2026-12-22, po obejrzeniu czterech wariantów:

> Zdecydowanie wariant C, kolumna po lewej ma być/dać się ukryć — najlepiej z pinezką, z wariantu A pasek stanu,
> z możliwością powiększania/pomniejszania. Z wariantu B zakładki miesięcy — bardzo mi się podobają. Oczywiście
> bezpośrednio z tabeli wybieramy kategorię VAT i księgową.

2026-12-23, na pytanie, co ma się stać po wybraniu rejestru VAT w tabeli:

> Od razu wpisuje. Niewysłana ewidencja może się zmieniać co sekundę.

2026-12-23, po przeczytaniu pierwszej wersji tego ADR (proponowała przeniesienie przycisków z prawej kolumny nad listę):

> Wcale nie jestem przekonany, że to potrzebne. Na pewno „Kolumny” chcę mieć pod prawym kliknięciem w nagłówek — bez
> osobnego przycisku. Komórki chcę, żeby były edytowalne — na tym bardzo mi zależy. Działanie Entera i Tab winno być
> zbliżone do Excela.

Reszta dokumentu opisuje, jak te decyzje wykonać. Odpowiedzi na pytania są w §9.

## 2. Co się zmienia dla użytkownika

| Dziś | Po zmianie |
|---|---|
| Menu u góry okna | Menu w kolumnie po lewej, z pinezką |
| Przyciski operacji w kolumnie po prawej | Bez zmian; znika tylko przycisk „Kolumny…” (zostaje prawy przycisk na nagłówku) |
| Enter otwiera formularz, w edycji zostaje w komórce | Enter i Tab jak w Excelu (§3.5); formularz otwiera „Otwórz” albo Ctrl+O |
| Szczegóły dokumentu w osobnym formularzu | Szczegóły zaznaczonego dokumentu pod listą, z edycją w komórkach; pełny formularz zostaje |
| Miesiąc wybierany w pasku filtrów | Zakładki miesięcy na dole ekranu |
| Rejestr VAT: „Do ewidencji”, propozycja, zapis | Wybór rejestru w komórce od razu wpisuje dokument do ewidencji |
| Kategoria VAT i księgowa tylko przy pozycjach w formularzu | Także w tabeli dokumentów i w szczegółach pod listą |

Pasek stanu już dziś ma użytkownika, sesję, liczbę wierszy, ID rekordu i powiększenie (ADR-079 §3, §9, §13).
Dochodzą przyciski − i + oraz powrót do 100%.

## 3. Układ ekranu

### 3.1 Menu po lewej

- Zawiera **wszystkie** pozycje dzisiejszego menu górnego, z tymi samymi prawami dostępu, także firmę, pomoc i konto.
  Menu górne znika dopiero, gdy żadnej pozycji nie brakuje.
- Pinezka: przypięte menu zajmuje kolumnę na stałe. Odpięte chowa się, a pokazuje po najechaniu na lewą krawędź, po
  kliknięciu „Menu” albo klawiszem Alt. Esc, wybór pozycji i kliknięcie poza menu je chowają.
- Stan pinezki zapamiętujemy lokalnie dla adresu API i loginu, jak powiększenie.
- Po zamknięciu menu kursor wraca do tabeli (ADR-059).

### 3.2 Lista i szczegóły

- U góry lista (`ConfigurableTable`), pod nią szczegóły zaznaczonego rekordu, między nimi granica do przeciągania.
  Położenie granicy zapamiętujemy lokalnie, osobno dla ekranu.
- Szczegóły dokumentu: nazwa i kontrahent, zakładki „Pozycje”, „Podsumowanie VAT”, „Rejestr VAT”,
  „Księga”. Pozostałe dane (strony, płatności, opisy, szczegóły FA(3)) zostają w pełnym formularzu, otwieranym
  przyciskiem „Otwórz” albo Ctrl+O.
- Szczegóły wczytują się po krótkim zatrzymaniu na wierszu, a nie przy każdym naciśnięciu strzałki. Odpowiedź dla
  wiersza, który nie jest już zaznaczony, jest pomijana.
- Niezapisana albo odrzucona wartość w szczegółach zatrzymuje przejście na inny dokument z pytaniem, jak w ADR-079 §4.4.

### 3.3 Operacje

Zasada nr 1 z ADR-079 **zostaje**: operacje są w pionowej kolumnie po prawej, na wysokość listy i szczegółów, a „Zamknij”
jest ostatni i wraca tam, skąd użytkownik przyszedł. Zmiany:

- **przycisk „Kolumny…” znika ze wszystkich ekranów**; kolumny wybiera się prawym przyciskiem na nagłówku tabeli
  („Kolumny” z ptaszkami, jak dziś). Klawiaturą to samo menu otwierają klawisz menu i Shift+F10 na tabeli;
- na ekranie z listą i szczegółami kolumna ma dwie grupy: operacje listy (np. „Nowy dokument”) i operacje zaznaczonego
  dokumentu (np. „Otwórz”, „Wizualizacja PDF”). Żadna operacja nie występuje dwa razy.

### 3.4 Zakładki miesięcy

- Dwanaście miesięcy wybranego roku i strzałki zmiany roku. Zastępują strzałki i napis okresu w pasku filtrów.
- Kwartał, rok i dowolny zakres **zostają** pod przyciskiem „Zakres…”. Przy zakresie podświetlone są wszystkie objęte miesiące.
- Bez zmian: rodzaj daty, dokumenty bez daty na górze listy, okres wspólny dla kolejnych ekranów (`SharePeriod`).
- Przy miesiącu liczba dokumentów **do uzupełnienia** (§4.5). Liczy ją serwer jednym zapytaniem dla roku.
- Ekrany: Dokumenty, Faktury z KSeF, Rejestry VAT, księga i ewidencja przychodów.

### 3.5 Klawiatura w tabelach jak w Excelu

Dotyczy **wszystkich** tabel programu, także pozycji dokumentu i kartotek. Zastępuje odpowiednie wiersze ADR-079 §4.2
i zasadę „Enter = szczegóły” z ADR-057 i ADR-061.

| Klawisz | Komórka zaznaczona | W trakcie edycji |
|---|---|---|
| Enter / Shift+Enter | wiersz niżej / wyżej | zapisuje i przechodzi wiersz niżej / wyżej |
| Tab / Shift+Tab | następna / poprzednia komórka edytowalna | zapisuje i przechodzi tak samo |
| Enter po serii Tabów | wiersz niżej, w kolumnie, od której zaczęto Tab | tak samo |
| Strzałki | sąsiednia komórka | po wpisaniu znaku: zapisują i przechodzą; po F2: przesuwają kursor w tekście |
| Znak z klawiatury | zaczyna edycję i zastępuje treść | — |
| F2 | edycja z zachowaniem treści | przełącza znaczenie strzałek |
| Delete | czyści komórkę, jeśli wolno ją zostawić pustą | usuwa znak |
| Esc | bez zmian (jak dziś na danym ekranie) | porzuca zmianę |
| Ctrl+Z | „Cofnij” (§4.6) | cofa pisanie |

- Po Tab następna komórka jest **zaznaczona, a nie otwarta**: pisanie od razu zastępuje jej treść. Dziś program od razu
  otwiera w niej edycję.
- Tab pomija komórki tylko do odczytu i zablokowane, jak Excel w arkuszu chronionym. Z ostatniej przechodzi do pierwszej
  edytowalnej w następnym wierszu. W tabeli bez edycji przechodzi po wszystkich kolumnach.
- W komórce z listą pisanie zawęża wybór, ↑/↓ wybierają pozycję, Alt+↓ rozwija listę, a Enter i Tab zapisują jak wyżej.
- Błędna wartość zostaje w komórce z wyjaśnieniem, a kursor nie przechodzi dalej.
- „Następny wiersz” to następny **w kolejności sprzed zapisu**, także gdy zmieniona wartość wpływa na sortowanie lub filtr.
- Skoro Tab służy komórkom, między listą, szczegółami i przyciskami przechodzi się klawiszem F6 (Shift+F6 wstecz).
- Dwukrotne kliknięcie komórki edytowalnej zaczyna edycję, a pozostałych — otwiera rekord. Ctrl+O otwiera rekord zawsze.

### 3.6 Wygląd według makiety

Decyzja właściciela 2026-12-23, po obejrzeniu wdrożonego ekranu Dokumenty: „Makieta jest śliczna […] Nie da się zrobić takiego samego
wyglądu? Chodzi mi o kolory, tła, ramki, zaokrąglenia.” Makieta wariantu C obowiązuje więc także w wyglądzie, nie tylko w układzie:

- Menu ciemnozielone, z nazwą programu i otwartą firmą u góry; bieżący ekran jest jasną pozycją.
- Tło okna jasnoszarozielone. Lista, szczegóły i formularze pod listą to białe karty z cienką ramką i zaokrąglonymi rogami.
- Tabele z jasnym nagłówkiem, bez naprzemiennego tła wierszy; zaznaczenie i ramka aktywnej komórki w zieleni akcentu, wartość do
  uzupełnienia żółta. Wysokość wiersza bez zmian (28 px).
- Przyciski i pola białe, z ramką i zaokrągleniem. Pierwsza operacja kolumny po prawej jest główna — wypełniona akcentem.
- Pasek miesięcy na całą szerokość okna, tuż nad białym paskiem stanu; liczba przy miesiącu na żółtym znaczniku zamiast w nawiasie.
- Krój pisma Figtree (SIL OFL 1.1), dołączony do programu; cyfry jednakowej szerokości.
- Program ma jeden, jasny wygląd — nie przełącza się na ciemny z ustawieniem Windows (kolory ekranów i tak były tylko jasne).

Zmienia to opis wyglądu tabel z ADR-057 (jasnoniebieski nagłówek, naprzemienne wiersze, Segoe UI). Układ, operacje po prawej i klawiatura
zostają bez zmian. Komunikaty mają kolory według ADR-079 §8.

## 4. Edycja w tabeli dokumentów

### 4.1 Które komórki są edytowalne

Zasada: **edytuje się w tabeli wszystko, co da się zmienić w formularzu i jest jedną wartością.** Komórka zablokowana
zawsze podaje powód.

| Komórki | Dokument bez numeru KSeF | Faktura z KSeF |
|---|---|---|
| Kategoria VAT, rejestr VAT, miesiąc VAT, kategoria księgowa | tak | **tak** |
| Krótki opis, uwagi, „Wymaga uwagi” | tak | **tak** |
| Numer, daty, kontrahent, miejsce wystawienia | tak, także gdy dokument jest w ewidencji (§4.3) | nie, treść jest w KSeF |
| Rodzaj, waluta, forma i termin płatności | tak (dziś tylko w formularzu) | nie |
| Pozycje pod listą: nazwa, data, ilość, j.m., cena, stawka | tak; ostatni wiersz dopisuje pozycję | nie |
| Sumy, numer KSeF, numer ewidencyjny, źródło, ID | nie: wyliczane albo nadawane przez program | nie |

Nowe kolumny listy:

| Kolumna | Skąd wartość | Edycja |
|---|---|---|
| Kategoria VAT | pozycje dokumentu; bez pozycji — stopka VAT | lista ze słownika |
| Rejestr VAT | wiersze ewidencji dokumentu | lista rejestrów właściwej strony (zakup albo sprzedaż) |
| Miesiąc VAT | wiersze ewidencji dokumentu | miesiąc |
| Kategoria księgowa | pozycje dokumentu | lista ze słownika |

- Pole puste ma żółte tło. Różne wartości w jednym dokumencie to „różne (2)”.
- Wybór kategorii na liście ustawia ją we **wszystkich** pozycjach dokumentu. Gdy były różne, program najpierw pyta.
  Pojedynczą pozycję zmienia się w szczegółach.
- Kategorie wolno zmieniać także na fakturze z KSeF: to klasyfikacja w VATowcu, nie treść faktury. Kwoty, stawki, numer,
  daty i kontrahent faktury z KSeF pozostają zablokowane, a oryginał XML jest niezmienny.
- Lista wyboru podpowiada pozycje aktywne; wpisanie kilku liter zawęża wybór. Dowolnego tekstu nie da się zapisać.

### 4.2 Wybór rejestru od razu wpisuje dokument do ewidencji

Wiersz ewidencji nadal powstaje **tylko przez działanie użytkownika** (ADR-069 §7.1 „nic nie wchodzi samo”); tym
działaniem staje się wybór w komórce. Pobranie z KSeF, import i zapis nowego dokumentu niczego same nie wpisują.

Serwer w jednej transakcji wylicza wiersze tym samym `VatEntryCalculator` co „Do ewidencji” i je zapisuje:

1. **Dokument poza ewidencją** — powstają wiersze z miesiącem podpowiadanym według ADR-069. Komunikat podaje miesiąc,
   np. „Wpisano do ewidencji VAT za 12.2026”, bo może być inny niż miesiąc oglądanej listy.
2. **Dokument już w ewidencji** — zmiana rejestru przelicza kwoty (np. odliczenie 100% → 50%). Miesiąc, uwagi
   i identyfikator wiersza zostają.
3. **Wybór „poza ewidencją”** — wycofuje wiersze. Dokument zostaje, ślad jest w historii.
4. **Uwaga wstrzymująca** (np. brak daty, kursu, kategorii VAT, współczynnika z art. 90, wartości nabycia przy marży) —
   nic się nie zapisuje. Komórka pokazuje przyczynę, a „Rozlicz ręcznie…” otwiera dzisiejsze okno „Do ewidencji”.

Komórka jest zablokowana z wyjaśnieniem i odsyła do zakładki „Rejestr VAT”, gdy dokument ma wiersze w kilku rejestrach,
ulgę na złe długi, wiersze z importu JPK albo kwoty poprawione ręcznie. Program takich danych nie nadpisuje.

Podział na części według dat sprzedaży działa jak dotąd: jeden wybór rejestru zapisuje wszystkie części, a „Miesiąc VAT”
pokazuje zakres. Przy nabyciach z VAT należnym (WNT, import usług) powstają oba wiersze; wybór w komórce dotyczy
rejestru zakupu, a rejestr sprzedaży pochodzi z rodzaju dokumentu.

### 4.3 Zmiana dokumentu, który jest już w ewidencji

Dziś numeru, dat i kontrahenta dokumentu z wierszem ewidencji nie da się zmienić w tabeli, a po zmianie w formularzu wiersz
zostaje ze starymi danymi. Skoro dokument trafia do ewidencji od razu, ta blokada utrudniałaby zwykłą pracę. Propozycja:

- Przed zapisem zmiany serwer sprawdza, czy wiersze ewidencji są **zgodne z wyliczeniem** dla dotychczasowej treści dokumentu.
- Zgodne — przelicza je w tej samej transakcji co zmianę dokumentu (daty, kategoria, kwoty, oznaczenia).
- Niezgodne (ktoś poprawił kwotę, miesiąc albo oznaczenie, albo od wpisu zmieniły się ustawienia) — wiersze zostają bez
  zmian, a dokument dostaje znak „ewidencja różni się od dokumentu”. O przeliczeniu decyduje użytkownik.
- Jeżeli po zmianie wyliczenie ma uwagę wstrzymującą albo inny miesiąc, program pokazuje skutek i pyta przed zapisem.

Reguła działa jednakowo dla komórki, szczegółów i pełnego formularza. Importy zachowują swoje dzisiejsze zasady konfliktów.

**Kategoria VAT a stopka.** Stopka VAT jest zapisana według kategorii i stawek, więc zmiana kategorii musi objąć też stopkę:
- zmiana we wszystkich pozycjach grupy przenosi całą grupę stopki, kwoty bez zmian;
- zmiana w części pozycji dzieli grupę według sum pozycji, ale tylko gdy sumy netto i VAT dokładnie odpowiadają stopce;
- w innym wypadku program nic nie zapisuje i kieruje do pełnego formularza. Kwot nie rozkłada sam.

### 4.4 Ewidencja wysłana i okres zamknięty

- **Okres zamknięty** przez użytkownika: zapis odrzucony (409 `period_closed`), jak dziś.
- **Miesiąc niewysłany**: zmiany bez pytań.
- **Miesiąc wysłany**, czyli JPK_V7 za ten miesiąc ma status „Wysłany”, „Przetwarzany” albo „Przyjęty”: przed zapisem
  pytanie „Ewidencja za 11.2026 została wysłana. Zmiana będzie wymagała korekty JPK. Zmienić?”. Bez blokady, bo korektę
  przygotowuje się właśnie przez zmianę ewidencji. Zgoda jest zapisana w historii.
- O wysłaniu świadczy wyłącznie status w tabeli Deklaracje. Program nie wnioskuje o nim z kalendarza. Wysyłka na środowisko
  TEST nie zmienia statusu, więc nie wywołuje pytania. Status sprawdza serwer w chwili zapisu.
- Od 2026-12-26 program pyta tylko wtedy, gdy ewidencja po zmianie różni się od wysłanego pliku (§11.25).
- Zmiana miesiąca sprawdza oba miesiące: dotychczasowy i nowy.
- **To samo pytanie obowiązuje przy każdej zmianie wierszy ewidencji** (2026-12-24): „Do ewidencji”, zmiana wiersza i wycofanie na
  zakładce „Rejestr VAT” i na ekranie Rejestry VAT, wpis zbiorczy i złe długi. Pytanie dotyczy tylko wierszy, które trafiają do JPK;
  zmiana samej uwagi nie pyta. Wpis zbiorczy pyta raz o dany miesiąc, a dokumenty bez zgody pomija z wyjaśnieniem.
- **Na przyszłość** (właściciel 2026-12-23): gdy program będzie przypominał o wysłaniu JPK, np. za 11.2026, taka zmiana ma
  przestawić stan miesiąca z „wysłany” na „wymaga korekty” albo „niewysłany”. Propozycja: „wymaga korekty”, jako stan
  **miesiąca**; status wysłanej deklaracji i jej UPO zostają, bo tamten plik naprawdę wysłano. Zapisana w historii zgoda
  wskaże zmienione miesiące. Same przypomnienia są poza zakresem tego ADR.

### 4.5 Dokument „do uzupełnienia”

Dokument, któremu brakuje kategorii VAT, wpisu do ewidencji albo kategorii księgowej, albo który ma „Wymaga uwagi” lub
„ewidencja różni się od dokumentu”. Nie liczą się dokumenty, których ewidencja VAT nie dotyczy, ani oznaczone „rozpatrzono
w całości” (ADR-069 §7.1). Regułę ma jedno miejsce na serwerze; korzystają z niej filtr, żółte komórki i liczby przy miesiącach.

### 4.6 „Cofnij”

Cofa ostatnie zmiany komórek z bieżącej pracy na ekranie. Jest zwykłym nowym zapisem z historią i kontrolą wersji: gdy
ktoś zmienił pole w międzyczasie, program pokazuje konflikt i niczego nie nadpisuje. Po zmianie firmy lista jest pusta.

### 4.7 Hurtowe przypisywanie kategorii

Właściciel 2026-12-23: „Powinniśmy mieć mechanizm hurtowego przypisywania kategorii VAT i księgowej. Już powinno być, że
część ustawień jest w kartotece towarów i usług.”

**Stan dzisiejszy.** Towar i grupa towarów mają pola: stawka VAT, kategoria VAT, kategoria księgowa, GTU. Żadna część programu
z nich jednak nie korzysta: ADR-049 (zasada 5) przewidywał kopiowanie do pozycji, ale nie zostało wykonane. Towar w pozycji
wpisuje się numerem, a faktury z importu nie mają powiązania z kartoteką.

**A. Dla zaznaczonych dokumentów**

- Kilka wierszy zaznacza się z Ctrl albo Shift (`RowSelection`), także wszystkie przefiltrowane (Ctrl+A).
- **Ctrl+Enter** w komórce kategorii lub rejestru wpisuje wybraną wartość do wszystkich zaznaczonych, jak w Excelu. To samo robi
  operacja „Przypisz kategorie…” po prawej, gdzie kategorię VAT, rejestr i kategorię księgową ustawia się naraz.
- Domyślnie program **uzupełnia tylko puste** pola. Zastąpienie istniejących wymaga zaznaczenia tej opcji.
- Przed zapisem widać podsumowanie: ile dokumentów się zmieni, ile zostanie pominiętych i dlaczego, oraz których wysłanych miesięcy
  to dotyczy (jedno pytanie z §4.4 na całość). Gdy zaznaczono zakupy i sprzedaż, rejestr i kategorię księgową wybiera się osobno dla każdej strony.
- Skutki są te same co przy pojedynczym wyborze (§4.2–4.4): wpis do ewidencji i księgi. Każdy dokument zapisuje się osobno,
  więc problem jednego nie zatrzymuje reszty. Pominięte zostają zaznaczone, z powodem. „Cofnij” cofa całą operację.
- W szczegółach dokumentu działa to tak samo dla zaznaczonych pozycji.

**B. Z kartoteki towarów i usług**

- Pozycja powiązana z towarem dostaje puste pola z kartoteki w kolejności: towar, jego grupa, grupy nadrzędne. Dzieje się to przy
  wyborze towaru w pozycji (z wyszukiwaniem po nazwie i symbolu zamiast wpisywania numeru), a hurtowo operacją „Uzupełnij z kartoteki”.
- Wypełnionych pól kartoteka nigdy nie zastępuje. Późniejsza zmiana kartoteki nie zmienia zapisanych dokumentów (ADR-049).
- Stawki na fakturze z KSeF kartoteka nie zmienia. Jeżeli stawka towaru jest inna, program pokazuje różnicę.
- Pozycje bez powiązania program **proponuje** powiązać tylko przy jednoznacznej zgodności GTIN albo całej nazwy. Podobnych nazw nie
  zgaduje. Propozycje zatwierdza użytkownik, pojedynczo albo wszystkie naraz.
- Hurtowo zmienia się też samą kartotekę: kategorie dla zaznaczonych towarów, w tej samej tabeli i tymi samymi klawiszami.
- **Dwa pola (§9 pkt 3):** towar ma dziś jedną kategorię księgową, a ten sam towar kupiony jest kosztem (zakup towarów), a sprzedany —
  przychodem. Dlatego będą dwa pola w towarze i w grupie, „przy sprzedaży” i „przy zakupie”.

**C. Według kontrahenta — odłożone.** Właściciel: kontrahent często wyznacza kategorię VAT, ale kombinacji jest tyle, że wymaga to
osobnego zastanowienia. Osobny ADR; do tego czasu program niczego nie podpowiada na podstawie kontrahenta.

## 5. Rozwiązanie techniczne

- **Avalonia zostaje.** Nowy szablon ekranu obok `WorkScreen` (lista, granica, szczegóły, zakładki miesięcy) z istniejącą
  kolumną `OperationColumn`;
  wymiary w jednym miejscu. Model szczegółów jest osobny, bez dopisywania do `MainViewModel`.
- **Klawiatura** w jednym miejscu: `ConfigurableTable` i `TableCells`. Osobne obsługi Entera na poszczególnych ekranach znikają.
- **Zapis pola na serwerze**: `PATCH …/documents/{id}/fields` z kluczem operacji, wartością widzianą przez użytkownika
  i zgodami na pokazane pytania. Zastępuje dla komórek zapis całego dokumentu z klienta (`DocumentCellWriter`), bo zmiana
  dokumentu i ewidencji musi być atomowa.
- Przypadek użycia w usłudze modułu Core, wspólny dla `PATCH` i pełnego zapisu dokumentu. Wyliczenia wyłącznie
  `VatEntryCalculator`, zapis ewidencji wyłącznie `VatEntryService`; jego metody muszą umieć działać w cudzej transakcji.
- Blokada „VatRegister”, a gdy zmienia się księga — potem „Kpir”, zawsze w tej kolejności, żeby operacje się nie zakleszczały.
- Odpowiedź na pytanie z §4.3–4.4 wiąże się ze skrótem pokazanego skutku. Gdy skutek się zmienił, program pyta ponownie.
- Prawa bez zmian (`ViewDocuments`, `EditDocuments`), CSRF, wersje wierszy i `audit.DocumentChanges` jak dotąd.
- Zapis hurtowy (§4.7) używa tej samej usługi co `PATCH`, dokument po dokumencie, z jednym kluczem operacji i wynikiem dla każdego.
- Przewidywany zakres: **bez migracji baz**, poza polami kategorii w kartotece towarów (§9 pkt 3). Nowe kolumny listy liczy zapytanie, idempotencję daje `core.IdempotentOperations`.
- Komórka dokumentu z FakturaXL zmieniona ręcznie oznacza dokument poprawiony w VATowcu, więc ponowne pobranie go nie nadpisze
  (ADR-053). Dotyczy to też samej kategorii; program powie o tym w wyniku pobrania, jak dziś.

## 6. Co zostaje bez zmian

- Reguły wyliczania ewidencji, budowa plików JPK, wysyłka i schemat baz.
- Okno „Do ewidencji” do przypadków szczególnych oraz ekran Rejestry VAT z wpisem zbiorczym.
- Pełny formularz dokumentu.

## 7. Poza zakresem

- Przypomnienia o wysłaniu JPK i stan miesiąca „wymaga korekty” (§4.4).
- Automatyczne podpowiadanie kategorii na podstawie kontrahenta (§4.7 C) — osobny ADR.
- Ekran „miesiąc krok po kroku” (wariant D).

## 8. Kolejność wdrożenia

Każdy krok daje działający program i osobne commity.

1. **Klawiatura jak w Excelu** we wszystkich tabelach i usunięcie przycisku „Kolumny…”. Nie zależy od reszty.
2. **Serwer**: `PATCH` pola dokumentu, wpis i przeliczenie ewidencji, pytania z §4.3–4.4, kolumny i liczniki listy.
3. **Ekran Dokumenty** w nowym układzie: kolumny kategorii i rejestru, szczegóły pod listą, zakładki miesięcy, „Cofnij”.
4. **Hurtowe przypisywanie** (§4.7): zaznaczone dokumenty, potem kartoteka towarów i usług.
5. **Menu po lewej z pinezką** dla całego programu i przyciski powiększenia; usunięcie menu górnego.
6. **Pozostałe ekrany z miesiącami**: Faktury z KSeF, Rejestry VAT, księga, ewidencja przychodów.
7. **Kartoteki i reszta ekranów**, tam gdzie szczegóły pod listą mają sens. Karta kontrahenta — według jej własnej makiety.

### Kryteria przyjęcia

- Fakturę wpisaną ręcznie da się uzupełnić w całości z klawiatury, bez myszy i bez otwierania formularza.
- Enter, Shift+Enter, Tab, Shift+Tab, strzałki, F2, Delete i Esc działają według §3.5 w każdej tabeli (testy natywne okna).
- Wybór rejestru w komórce daje te same wiersze ewidencji co „Do ewidencji” z tym samym rejestrem (testy na wspólnych przypadkach).
- Zmiana rejestru 100% → 50% zmienia kwoty, a miesiąc i uwagi zostawia. Kwot poprawionych ręcznie nie zmienia żadna ścieżka.
- Błąd w dowolnym miejscu nie zostawia zmienionego dokumentu bez ewidencji ani odwrotnie. Ponowienie żądania nie tworzy
  drugiego wiersza; dwóch użytkowników na tym samym dokumencie dostaje konflikt, nie nadpisanie.
- Wybór dla wielu dokumentów daje te same wyniki co wybór pojedynczo; dokument pominięty ma podany powód, a wypełnione pola bez zgody się nie zmieniają.
- Zamknięty okres jest odrzucany, wysłany wymaga zgody, a wysłanie między pytaniem i zapisem jest wykrywane.
- Suma stopki dokumentu nie zmienia się przy zmianie kategorii.
- Każda pozycja dawnego menu jest dostępna w nowym; ekran mieści się przy 1280×720 i powiększeniu 80–150%.
- Testy SQL zmienionych obszarów oraz natywne testy okna.

### Ryzyka

- **Pomyłka na liście od razu zmienia ewidencję.** To świadoma decyzja właściciela. Ograniczają ją komunikat z miesiącem,
  „Cofnij”, historia i pytanie przy miesiącu wysłanym.
- **Wydajność listy** z nowymi kolumnami i licznikami — do zmierzenia na firmie z tysiącami dokumentów przed krokiem 3.
- **Zmiana przyzwyczajeń**: Enter przestaje otwierać dokument. Dlatego „Otwórz” z dopiskiem Ctrl+O jest w kolumnie po prawej.
- **Dwa układy naraz** w trakcie wdrożenia — dlatego menu zmienia się w jednym kroku, a ekrany grupami.

## 9. Pytania do właściciela

Wszystkie rozstrzygnięte 2026-12-23.

1. **Kategoria księgowa działa tak samo jak rejestr VAT**: wybór od razu wpisuje dokument do księgi albo ewidencji
   przychodów („Tak”). Przy zakupie wpis do księgi czeka, aż dokument będzie w ewidencji VAT, bo koszt zależy od
   nieodliczonego VAT; po wybraniu rejestru powstaje sam. Późniejsza zmiana rejestru przelicza też księgę, na zasadach z §4.3.
2. **Zmiana ewidencji wysłanego miesiąca wymaga zgody, ale nie jest blokowana** (§4.4): „Pytać, bo może trzeba będzie zrobić
   korektę, więc całkowita blokada by ją uniemożliwiła”.
3. **Kategoria księgowa w kartotece towarów i grup jest rozdzielona** na „przy sprzedaży” i „przy zakupie” („zgadzam się na dwa pola”). Wymaga niewielkiej migracji baz firm. Dotychczasową wartość migracja przenosi do pola wynikającego z rodzaju kategorii
   (przychód albo koszt), a gdy rodzaj tego nie rozstrzyga — do obu.

Pozostałe rozwiązania z §3–§5 przyjęto razem z ADR, w tym Ctrl+O zamiast Entera do otwierania dokumentu (§3.5).

## 10. Po akceptacji

- ADR-079 dostanie adnotację o zmianie §4.2 (klawiatura) i usunięciu przycisku „Kolumny…”, ADR-057 i ADR-061 — o Enterze,
  a ADR-069 §7.1 — o wyborze rejestru w komórce.
- `AGENTS.md` i `SPECYFIKACJA.md` zostaną uzupełnione o przyjęte zasady.

## 11. Stan wdrożenia

| Krok (§8) | Stan |
|---|---|
| 1. Klawiatura jak w Excelu, bez „Kolumny…” | wdrożone 2026-12-23: `ConfigurableTable`, `TableCells`, `TableKeys` (Ctrl+Z i dopisywanie pozycji — krok 3, Ctrl+Enter dla wielu — krok 4) |
| 2. Serwer: zapis pola i ewidencja | wdrożone 2026-12-23, opis w §11.1; formularz dokumentu już zadaje pytania z §4.3–4.4 |
| 3. Ekran Dokumenty | wdrożone 2026-12-23, opis w §11.2 |
| 4. Hurtowe przypisywanie | wdrożone 2026-12-23: zaznaczone dokumenty (§4.7 A) — §11.3, kartoteka towarów i usług (§4.7 B) — §11.4 |
| 5. Menu po lewej | wdrożone 2026-12-23, opis w §11.5; menu górne usunięte |
| 6. Pozostałe ekrany z miesiącami | wdrożone 2026-12-23, opis w §11.6 |
| Wygląd według makiety (§3.6) | wdrożone 2026-12-23, opis w §11.8 |
| 7. Kartoteki i reszta | wdrożone 2026-12-23, opis w §11.7; karta kontrahenta według makiety, ikony menu i wybór firmy — §11.9 |

### 11.1 Krok 2 — serwer

- `DocumentWriter` (Core.Infrastructure/Documents) jest jedynym zapisem dokumentu przez użytkownika: cały formularz (`POST`/`PUT`) i pola
  z tabeli (`PATCH …/documents/{id}/fields`). Dokument, ewidencja VAT i księga zapisują się w jednej transakcji, z blokadami w kolejności
  `DocumentCreate` → `VatRegister` → `Kpir`. Zmianę treści jednego pola liczy `DocumentFieldEdits` (bez bazy).
- Ewidencja nadąża za dokumentem w `VatEntryService` (`State`, `Follow`), księga i ewidencja przychodów — w `DocumentLedger`. Wyliczenia
  robią istniejące kalkulatory. Wiersze poprawione przez użytkownika albo z importu zostają bez zmian.
- Pytania: odpowiedź 409 `confirmation_required` z listą pytań i skrótem skutków; klient ponawia to samo żądanie z `Agreement`. Inny skutek
  = nowe pytanie. Zgodę zapisuje historia (`DocumentConsent`). Zamknięty okres nadal jest odmową.
- „Cofnij”: odpowiedź `PATCH` niesie gotowe żądanie cofnięcia; cofnąć można tylko własną zmianę i tylko, gdy dokument się potem nie zmienił.
- Braki (§4.5) liczy wyłącznie `DocumentTableQuery.Gaps`; korzystają z niego filtr „do uzupełnienia”, `DocumentListItem.Gaps` i liczby przy
  miesiącach (`POST …/documents/months`). Reguła „ewidencja różni się od dokumentu” jest ta sama co `VatEntryService.Differs`. Dokument
  z miesiąca bez księgi, zwolnionego z VAT albo z samymi kwotami poza JPK nie jest brakiem.
- Pomiar na 5000 dokumentów (20 000 pozycji): lista 100 wierszy ok. 0,4 s, liczby przy miesiącach ok. 0,2 s.

### 11.2 Krok 3 — ekran Dokumenty

- Układ: `ListDetailsGrid` (lista, granica, szczegóły; położenie granicy lokalnie, osobno dla ekranu) i `MonthTabs` (miesiące z liczbą
  „do uzupełnienia”, okres to nadal `TablePeriodState`). Kolejne ekrany z miesiącami (krok 6) mają użyć tych samych kontrolek.
- Szczegóły ma `DocumentDetailsViewModel`: wczytują się po 300 ms postoju na wierszu, a po zapisie komórki wiersze zostają na miejscach.
  Zakładki „Rejestr VAT” i „Księga” to te same panele co w formularzu (`DocumentPanels`).
- Pola wierszy mają nazwy `Line.<kolumna>` i `VatSummary.<kolumna>` (`DocumentRowFields`) i wymagają numeru wiersza oraz `RowVersion`
  dokumentu: wiersze nie mają trwałego klucza, więc po cudzej zmianie program odmawia (409 `document_field_conflict`), zamiast trafić w inny
  wiersz. Pola nagłówka nadal porównują tylko widzianą wartość.
- Zmiana kategorii VAT jednej pozycji zmienia podsumowanie VAT tylko wtedy, gdy kwoty pozycji dokładnie mu odpowiadają. Inaczej program
  odmawia (`vat_summary_split`), bo sam kwot nie rozkłada.
- `GET …/documents/{id}/row` zwraca jeden wiersz listy — do odświeżenia po zapisie, konflikcie i cofnięciu.
- Domyślnie widoczne są kategoria VAT, rejestr, miesiąc i kategoria księgowa, zaraz po kwocie i walucie; do nich włącznie lista mieści się w oknie
  1400 px. Układ zapisany wcześniej zachowuje kolejność i szerokości, a nowe kolumny pokazuje na końcu (`TableLayouts.Effective`: kolumny,
  której zapisany układ nie zna, nikt nie ukrył). Dotyczy to wszystkich tabel.
- Sprawdzone: testy SQL dokumentów, testy bez bazy, natywne okno 1280×720, 1440×900 i 1920×1080 (uzupełnienie dokumentu samą klawiaturą).

### 11.3 Krok 4 A — zaznaczone dokumenty

- Serwer: `POST …/documents/fields/batch`, najwyżej 50 dokumentów w żądaniu, wynik dla każdego osobno. `Preview` liczy skutki bez zapisu,
  `OnlyEmpty` pomija pola wypełnione. Zapis każdego dokumentu to ten sam `DocumentWriter`, z własnym kluczem operacji.
- Klient: przy kilku zaznaczonych wierszach miejsce szczegółów zajmuje „Przypisz kategorie” (`DocumentAssignmentViewModel`). Zapis czeka
  na sprawdzenie; pytania wszystkich dokumentów są jednym pytaniem. Po braku odpowiedzi ponowienie używa tych samych kluczy operacji.
- Ctrl+Enter w komórce listy robi to samo dla jednego pola; w pozycjach dokumentu wpisuje wartość do zaznaczonych pozycji jednym zapisem.
- Zaznaczanie wielu wierszy wyłącznie przez `RowSelection`. Ctrl+A zaznacza wszystkie przefiltrowane, najwyżej 5000.
- „Cofnij” cofa całą operację, dokument po dokumencie; dokument zmieniony później zostaje, z wyjaśnieniem.
- W pozycjach dokumentu obie kategorie są domyślnie widoczne, zaraz za nazwą. Układ zapisany wcześniej, w którym te kolumny są ukryte, zostaje
  bez zmian — włącza się je prawym przyciskiem na nagłówku.

### 11.4 Krok 4 B — kartoteka towarów i usług

- Baza firmy (migracja `ProductCategoriesAdr092`): towar i grupa mają kategorię księgową „przy sprzedaży” i „przy zakupie” zamiast jednej.
- Wartości dla pozycji podaje `ProductCatalog` (towar, grupa, grupy nadrzędne; wpisy wyłączone w słownikach pomija), a co wolno wpisać —
  wyłącznie `ProductFill.Line` (SharedContracts), wspólne dla serwera i formularza. Dokument wewnętrzny nie ma strony, więc dostaje kategorię
  księgową tylko wtedy, gdy obie są takie same. Faktura z KSeF — tylko kategorie.
- Serwer: pole `Line.ProductId` i polecenie `FromCatalog` w tym samym zapisie co inne pola (pojedynczo i hurtowo), więc skutki w ewidencji
  i księdze, pytania i „Cofnij” działają tak samo. `POST …/documents/catalog` (najwyżej 50 dokumentów) zwraca pozycje powiązane, propozycje
  i różnice stawek, bez zapisu. Dopasowanie (`ProductMatching`) tylko jednoznaczne: ten sam GTIN albo cała nazwa.
- Klient: „Uzupełnij z kartoteki” (`DocumentCatalogViewModel`) zajmuje miejsce szczegółów, także dla jednego dokumentu. Propozycje są grupowane
  po nazwie i niezaznaczone; „Sprawdź” i „Zapisz” to ten sam przebieg co w §11.3 (`DocumentBatchViewModel`).
- Towar w pozycji wybiera się z listy podpowiedzi po symbolu albo nazwie (`ProductSearch`), w szczegółach i w formularzu. Sam wpisany tekst
  nie jest wyborem.
- Kartoteka: komórki towarów i grup zmienia się w tabeli, także dla zaznaczonych wpisów przez Ctrl+Enter (`DictionaryCellWriter`). Pozostałe słowniki
  mają skutki podatkowe i zostają w formularzu.

### 11.5 Krok 5 — menu po lewej

- `SideMenu` (z `SideMenuGroup`) w `MainWindow.axaml`: te same pozycje, prawa i obsługa co w menu górnym. Grupy zwija się i rozwija; grupa
  otwartego ekranu rozwija się sama, a jego pozycja jest wyróżniona (`SideMenu.Screen` = klucz ekranu, `MainViewModel.MenuScreen`).
- Domyślnie menu jest przypięte. Po odpięciu zostaje wąski pasek „☰”, a menu wysuwa się nad ekran, bez zmiany jego szerokości.
  Pinezka: `LoginProfilePreferences.MenuPinned`, lokalnie dla adresu API i loginu.
- Klawiatura: lewy Alt otwiera i zamyka menu, Alt+podkreślona litera otwiera grupę, strzałki chodzą po pozycjach, ←/→ zwijają i rozwijają grupę.
  Prawy Alt służy polskim literom i menu nie otwiera. Najechanie myszą nie zabiera kursora z tabeli.
- Podczas krótkiej operacji programu całe menu jest wyłączone, ale nie szarzeje, żeby nie migało przy każdym wczytaniu.
- Przyciski powiększania i pomniejszania były już na pasku stanu (`TableZoomBar`).

### 11.6 Krok 6 — Faktury z KSeF, Rejestry VAT, księga, ewidencja przychodów

- Cztery ekrany mają ten sam układ co Dokumenty: lista, pod nią szczegóły dokumentu z zaznaczonego wiersza, na dole miesiące, operacje po prawej.
  Komórki szczegółów zapisuje ten sam `DocumentCellWriter`, z tymi samymi pytaniami i „Cofnij”.
- Dokument wskazany przez wiersz obsługuje wyłącznie `LinkedDocumentViewModel`. Po zmianie w szczegółach ekran odświeża swoją listę w tle,
  bez utraty położenia. Dokument, który przez tę zmianę zniknął z listy, zostaje otwarty w szczegółach do wyboru innego wiersza.
- Liczby przy miesiącach (`MonthCounter`): w KSeF faktury, których nie ma w dokumentach, w ewidencjach — dokumenty do ujęcia. Liczy je serwer
  (adresy `…/months`) tymi samymi regułami co listy.
- Faktura z KSeF spoza dokumentów i wpis przychodu bez dokumentu mają w miejscu szczegółów opis zamiast pozycji. Dokument otwarty
  z Faktur z KSeF wraca do tego ekranu w tym samym stanie.
- Podgląd dodawania i oryginał XML w KSeF oraz „Nowy wpis bez dokumentu” w ewidencji przychodów zajmują miejsce szczegółów.
- Wysokość szczegółów program pamięta osobno dla każdego ekranu, na tym komputerze.

### 11.7 Krok 7 — kartoteki i pozostałe ekrany

- Formularz wpisu słownika, towaru i grupy jest pod listą, na całą szerokość, zamiast wąskiej kolumny obok. Bez otwartego wpisu lista zajmuje cały ekran.
- Obliczenie zaliczek i ryczałtu, ich formularze oraz panel wysyłki deklaracji są w tym samym układzie (`ListDetailsGrid` z `ShowsDetails`), z granicą
  do przeciągania. Po otwarciu szczegółów zaznaczony wiersz zostaje widoczny.
- Bez zmian, bo szczegóły pod listą nic tam nie dają: środki trwałe (karta ma własne zakładki i tabele), użytkownicy (mało kont, długa lista praw obok),
  składki ZUS, waluty, kursy, importy i ustawienia instalacji.
- Kontrahenci: lista bez zmian; karta — §11.9.

### 11.8 Wygląd według makiety

- `Theme.axaml` to jedyne miejsce kolorów, kroju pisma i zaokrągleń: nazwy `App…` oraz zasoby motywu Fluent. Widoki biorą kolory przez
  `DynamicResource`; wyjątkiem są okno „O programie” i napis Latarni KSeF, które mają własne barwy.
- Karta to klasy `surfaceCard` (ramka) i `surfaceClip` (przycięcie treści do rogów); `ConfigurableTable` i `DocumentDetailsView` tworzą ją same,
  formularz pod listą używa klasy `detailForm`.
- `WorkScreen.Strip` — pasek na dole ekranu na całą szerokość okna; tam stoi `MonthTabs`.
- Linia komunikatów nad paskiem stanu znika, gdy nie ma komunikatu (`ShowsMessageBar`); na czas operacji zostaje, żeby ekran nie skakał.
  Postęp operacji jest cienką linią u góry ekranu.
- Wiersz tabeli (`TableCells`) nie buduje komórek od nowa, gdy ogólne odświeżenie ekranu podaje nową tablicę tych samych kolumn. Pomiar
  2026-12-23 (włączenie 12 kolumn w kartotece kontrahentów): 1,6 s zamiast 2,8 s przed zmianą wyglądu i 3,9 s po niej, bez tej poprawki.
- Testy okna używają tego samego `Theme.axaml` co program, więc zrzuty pokazują rzeczywisty wygląd.

### 11.9 Karta kontrahenta, ikony menu i wybór firmy

Polecenia właściciela 2026-12-23: „Zrób teraz kartę kontrahenta według makiety” (makieta z 2026-12-12) oraz ikony w menu i działający wybór firmy,
jak na pierwszej wizualizacji. Bez migracji baz.

- **Podgląd karty:** nazwa z plakietką kodu (bez kodu — bursztynowe „poza kartoteką”); wiersze Dane, Numery i Adres pokazują tylko wypełnione dane,
  NIP zawsze. Znikła plakietka „Podgląd — dane tylko do odczytu”.
- **Wynik sprawdzenia w rejestrach** (`RegistryPanel`): ostatni wynik z białej listy MF, GUS (także przez DataPort) i VIES, z historii weryfikacji —
  otwarcie karty nie wysyła zapytań do rejestrów. Panel jest zielony tylko wtedy, gdy wszystkie pokazane wyniki są pozytywne, pochodzą
  z produkcyjnych usług i dotyczą obecnego numeru. TEST i MOCK są opisane „bez potwierdzenia”, brak odpowiedzi nie jest wynikiem negatywnym,
  a inny numer, nazwa albo adres niż w kartotece daje ostrzeżenie. Kodu PKD z makiety nie ma, bo używana odpowiedź GUS go nie zawiera.
- **Zakładki:** Adresy, Kontakty, Rachunki, Historia nazwy, Warunki płatności, Weryfikacje, Historia zmian (w edycji także Dane główne). Kolejność
  mają stałe w `ContractorCardViewModel` — w kodzie nie używaj numerów zakładek.
- **Historia nazwy i Historia zmian** to jedna wspólna tabela (`CardHistoryRow`, `TableCatalog.ContractorNames`/`ContractorChanges`). Przy nazwie
  jest liczba zapisanych dokumentów, na których obowiązuje. Wpis poprawia się w formularzu pod tabelą, a działania są w kolumnie po prawej.
- **Historia zmian** czyta istniejący `audit.ContractorChanges` (`GET …/contractors/{id}/changes`); opis po polsku tworzy wyłącznie
  `ContractorChangeText`. PESEL widać tylko z prawem do niego. Potwierdzonych ostrzeżeń (`WarningJson`) nie pokazujemy, bo mogą zawierać PESEL.
  Zmiany pól własnych mają osobną historię i nie są na tej liście. Program pokazuje najwyżej 2000 najnowszych zdarzeń.
- **Ikony menu:** `MenuIcons` (własne rysunki, bez obcych plików), przypisane przez `SideMenu.Icon`; kolor linii to kolor tekstu pozycji.
- **Firma u góry menu** rozwija w miejscu listę firm użytkownika (strzałki, Enter, Esc; litera przenosi do firmy na tę literę). Wybór przełącza
  firmę bez ekranu wyboru: program pyta o niezapisane zmiany, dostęp sprawdza na świeżej liście z serwera i otwiera pulpit nowej firmy
  (`MainViewModel.SwitchCompany`). „Zmień firmę” w grupie FIRMA zostaje.

### 11.10 Żółta liczba przy „Faktury z KSeF”

Polecenie właściciela 2026-12-23: „Kółeczko ma powstać gdy w tabeli SQL KSeF są nowe dokumenty.” Bez migracji baz.

- Liczba to faktury w `ksef.Invoices` bez dokumentu (`GET …/ksef/pending`), tak samo jak liczby przy miesiącach ekranu KSeF. Zero — bez kółka.
- Program odczytuje ją po otwarciu firmy, po odświeżeniu ekranu KSeF i co 5 minut. Żądanie jest bierne (`ApiSecurity.IsPassive`), więc nie
  przedłuża sesji, a błąd odczytu zostawia poprzednią liczbę bez komunikatu. API nie łączy się z KSeF — skrzynkę wypełnia usługa Operations.
- Kółko pozycji menu ustawia właściwość `SideMenu.Badge`; dymek opisuje, co jest liczone (`MainViewModel.KsefPending.cs`).
- Lista firm (wybór firmy i menu) zawiera tylko firmy, do których konto ma dostęp z prawem odczytu firmy (`ViewProfile`). Rola administratora
  instalacji sama nie daje dostępu do firmy.

### 11.11 Kwoty liczone przy wpisywaniu dokumentu

Uwaga użytkownika (przekazana przez właściciela 2026-12-24): „przy dodawaniu ręcznie dokumentu […] nie liczy ani wartości netto ani podatku ani wartości
brutto samodzielnie”, a w zakładce rejestru i księgi „trzeba od nowa wpisywać te kwoty”. Polecenie właściciela: „zacznij od liczenia kwot […] akceptuję
wszystkie 5 punktów”.

- Regułę ma wyłącznie `DocumentAmounts` (SharedContracts). Zaokrąglenie do grosza od pół grosza w górę (art. 106e ust. 11 ustawy o VAT).
  - Pozycja: wartość = ilość × cena − rabat (bez ilości program wartości nie liczy; rabat P_10 to kwota na całą pozycję, decyzja właściciela
    2026-12-24), VAT od wartości netto albo — przy cenie brutto — z wartości brutto.
  - Podsumowanie VAT: grupa to kategoria VAT i stawka, podatek od sumy wartości netto grupy (art. 106e ust. 1 pkt 14), a gdy wszystkie pozycje grupy
    są w cenach brutto — od sumy wartości brutto (art. 106e ust. 7 i 8). Pozycja „stan przed korektą” wchodzi ze znakiem minus.
  - Kwota należności ogółem = suma netto i VAT podsumowania.
- Formularz (`DocumentEditor`) liczy tylko w odpowiedzi na zmianę wpisaną przez użytkownika — **nigdy przy odczycie** (wyjątek: niedokończony dokument
  bez podsumowania VAT i wartości brutto, §11.22). Faktura z KSeF czy z importu
  zostaje taka, jak ją wystawiono (ADR-049), dopóki użytkownik czegoś w niej nie zmieni.
  - Ilość, cena netto, rabat, stawka → wartość netto, VAT i brutto; cena brutto → brutto, VAT i netto; wpisana wartość netto albo brutto zostaje, a pozostałe
    kwoty pozycji wynikają z niej; wpisany VAT zmienia tylko brutto. Pole właśnie wpisywane nie jest przepisywane.
  - Podsumowanie VAT i kwota ogółem idą za pozycjami, dopóki były puste albo zgodne z pozycjami. Poprawione ręcznie (albo inne u wystawcy) zostają; wtedy
    formularz pokazuje uwagę, a operacja „Przelicz podsumowanie” zastępuje je wyliczeniem z pozycji. Kwotę w złotych przy walucie obcej program zostawia.
  - Pozycja bez kategorii VAT: podsumowanie czeka, formularz prosi o kategorię (podsumowanie bez kategorii nie istnieje — ADR-049).
- Kwoty ewidencji VAT i księgi biorą się z podsumowania i pozycji (ADR-069 §7.13), więc po zapisie nie trzeba ich wpisywać drugi raz.

### 11.12 Kopiuj dokument

Ta sama uwaga użytkownika: „W starym [VATowcu] dodaję nowy lub najczęściej kopiuję stary wpis […], zmieniam ceny, daty, zamykam i gotowe”.

- Operacja „Kopiuj dokument” — na liście dla zaznaczonego dokumentu, w formularzu dla otwartego (formularz ze zmianami najpierw się zapisuje). Otwiera
  formularz nowego dokumentu z treścią źródła; zapis — zwykłe „Zapisz”, z nowym kluczem operacji. Zamknięcie bez zapisu pyta o porzucenie.
- Co kopia bierze, ustala wyłącznie `DocumentCopy` (SharedContracts). Nie bierze tego, co należy tylko do źródła: numeru dokumentu i numeru ewidencyjnego
  (nada go seria), numeru i daty nadania KSeF, oznaczenia „Wymaga uwagi”, identyfikatorów pozycji (UU_ID), powiązań z innymi dokumentami (korekty), zapłat
  i zaliczek (zostają termin i forma płatności) oraz kursów walut. Daty zostają — formularz prosi o ich sprawdzenie; program ich nie zmienia sam.
- Ewidencja VAT i księga nie są częścią dokumentu: kopia trafia do nich po zapisie, jak każdy nowy dokument. Kwoty kopii idą za zmienionymi cenami (§11.11).

### 11.13 Data pozycji z nagłówka

Uwaga użytkownika: „daty przy każdej pozycji — jeżeli to musi być, niech zaczytuje z daty sprzedaży”.

- Data pozycji (P_6A) nie musi być wypełniona: FA(3) podaje ją tylko, gdy różni się od daty w nagłówku, a ewidencja VAT bierze wtedy datę sprzedaży
  z nagłówka (ADR-069 §7.2). Pusta data w tabeli pozycji (formularz i szczegóły pod listą) pokazuje więc datę sprzedaży z nagłówka, a bez niej datę
  wystawienia, i zmienia się razem z nimi.
- To tylko wyświetlanie: dokument dostaje datę pozycji wyłącznie wpisaną przez użytkownika (`LineRow.HeaderDate`). Dymek kolumny to wyjaśnia.
- Edycja takiej komórki zaczyna się od pustego pola (`IDefaultedValues`), więc samo F2 i Enter niczego nie zapisuje (przegląd kodu 2026-12-24, E2).

### 11.14 Kolumna „W księdze”

Uwaga użytkownika po pobraniu z KSeF: „co jest w księdze, co nie, tego już nie wiadomo”.

- Lista dokumentów ma kolumnę „W księdze” (Tak/Nie, domyślnie widoczna, także w zapisanych wcześniej układach): dokument ma wpis w księdze przychodów i rozchodów
  albo w ewidencji przychodów (ryczałt). Liczy ją serwer (`DocumentTableQuery`), kolumna sortuje się i filtruje jak pozostałe.
- Wpis powstaje jak dotąd — wyborem kategorii księgowej w tabeli, hurtowo albo w zakładce „Księga” dokumentu; kolumna niczego nie zapisuje.

### 11.15 Opis hurtowo

Uwaga użytkownika: hurtowo chce nadawać nie tylko kategorię i rejestr, ale też opis.

- Panel „Przypisz kategorie” (kilka zaznaczonych dokumentów, §11.3) ma pole „Opis”. Puste niczego nie zmienia — opisu nie czyści się hurtowo.
- Domyślnie opis dostają tylko dokumenty bez opisu; „Zastąp też wypełnione” zmienia także wpisane, z konfliktem, gdy ktoś w tym czasie zmienił opis.
  Opis jest klasyfikacją w VATowcu, więc wpisuje się także na fakturze z KSeF.
- Ctrl+Enter w komórce „Opis” przy kilku zaznaczonych wierszach przenosi wpisany tekst do panelu, jak przy kategoriach.
- Serwer: `POST …/documents/fields/batch` z `OnlyEmpty` przyjmuje pole `Description`; uzupełnianie pustego opisu ma wyłącznie `DocumentFieldEdits.Fill`.

### 11.16 Poprawki po przeglądzie kodu (2026-12-24)

- Wartość wpisana w szczegółach pod listą zapisuje się także po kliknięciu innego dokumentu. Przed zmianą dokumentu `DocumentDetailsViewModel.Leaving`
  zatwierdza otwartą komórkę, a zapis używa wersji dokumentu, w którym ją wpisano.
- Zmiana miesiąca, widoku, właściciela albo filtru w trakcie odczytu: odczyt powtarza się, aż lista pokaże to, co jest wybrane. Robi to wyłącznie
  `LatestRead`; nowy ekran z wyborem okresu ma go używać zamiast samego `run(Read)`. Odczyt czeka na koniec innego działania bez limitu czasu;
  przestaje dopiero po zamknięciu okna albo zmianie firmy (`Abandoned`, przegląd `98c977d`, R23).
- Dodanie, usunięcie albo zmiana nazwy pozycji nie kasuje wskazań pozycji i płatności w opisach i kursach (`DocumentEditor.RefreshLineChoices`).

### 11.17 Odsyłacze z dokumentu do wpisu (2026-12-24)

Uwaga użytkownika starego programu: brakuje szybkiego przejścia z wiersza dokumentu do jego zapisu w księdze i rejestrze VAT.

- Lista dokumentów ma operacje „Pokaż w księdze” i „Pokaż w rejestrze VAT”. To samo robi kliknięcie podkreślonego „Tak” w kolumnach „W księdze”
  i „W ewidencji VAT”. Kliknięcie z Ctrl albo Shift nadal tylko zaznacza wiersze.
- „Pokaż w księdze” otwiera księgę przychodów i rozchodów, a przy ryczałcie ewidencję przychodów — tam, gdzie dokument naprawdę ma wpis. Rejestr VAT
  otwiera się na całej sprzedaży albo całym zakupie, bez zmiany zapamiętanego rejestru.
- Ekran pokazuje miesiąc wpisu z zaznaczonym wierszem. Gdy wpisów jest kilka, zaznaczony jest pierwszy, a komunikat podaje pozostałe miesiące. Autofiltr,
  który zasłania wpis, jest czyszczony.
- „Zamknij” wraca do tej samej listy dokumentów: miesiące, szukanie, wczytane wiersze i zaznaczenie zostają, dane są świeże.
- Niezapisana wartość w komórce albo w szczegółach — najpierw pytanie o porzucenie.

### 11.18 Prosty formularz dokumentu (2026-12-24)

Uwaga użytkownika starego programu: wpisanie zwykłej faktury wymagało kilku zakładek — kontrahent był na „Strony”, ewidencja VAT
i księga dopiero po zapisaniu. Zmiany:

- **Jedna strona.** „Nowy dokument” otwiera prosty formularz: nagłówek, kontrahent, wiersze z nazwą, kategorią i stawką VAT, kwotami
  i kategorią księgową, krótki opis i rejestr VAT. Pozostałe kwoty liczą się jak dotąd (§11.11). „Wszystkie pola” w kolumnie
  operacji pokazuje pełny formularz z zakładkami, „Prosty formularz” wraca. To jest jeden szkic dokumentu, więc przełączenie
  niczego nie gubi; wybór dla nowych dokumentów pamięta program (lokalnie dla adresu i loginu). Zapisane dokumenty z listy
  otwierają się w pełnym formularzu.
- **Kontrahent jednym polem** (nazwa, kod albo NIP), w obu formularzach. Drugą stroną zostaje własna firma, widoczna w okienku.
  Zmiana rodzaju ze sprzedaży na zakup zamienia strony tylko wtedy, gdy kontrahenta wybrano w tym polu. Sam wpisany tekst nie jest
  kontrahentem — „Zapisz” prosi o wybór z listy. „Nowy kontrahent…” otwiera kartę w miejscu dokumentu, a po powrocie zapisany
  kontrahent jest już wybrany. Pole pokazuje zawsze kontrahenta z dokumentu, także po zmianie na zakładce „Strony”
  (przegląd `98c977d`, R19).
- **Poprawka 2026-12-25 (zgłoszenie właściciela).** Kontrahent kliknięty myszą na liście podpowiedzi zostawał samym tekstem: lista
  zamykała się, zanim pole dostało wybraną pozycję (Enter i Tab działały). Wybór czytamy po obsłudze kliknięcia, tak samo w polu
  towaru pozycji. Własna firma jest drugą stroną nowego dokumentu od razu, a nie dopiero po wyborze kontrahenta
  (`StartWithOwnCompany`); zmiana rodzaju przestawia ją na właściwą stronę, a dokument wewnętrzny jej nie ma.
- **Ewidencje razem z zapisem.** Wybrany rejestr VAT i kategoria księgowa trafiają z nowym dokumentem do ewidencji VAT i księgi
  w jednej transakcji (`DocumentWriteRequest.Entry`), tymi samymi regułami i pytaniami co wybór w tabeli (§4.3–4.4). Odmowa ewidencji
  nie zapisuje też dokumentu, a formularz zostaje. Rejestru program sam nie wybiera: domyślnie „(nie teraz)” (ADR-069 §7.1).
  Zgoda na pytanie dotyczy treści i skutków, nie identyfikatora, bo po pytaniu dokument powstaje od nowa.
- **Seria dokumentów.** „Zapisz i następny” zapisuje i otwiera pusty formularz z tym samym rodzajem i rejestrem VAT.
- Niewypełnione wiersze prostego formularza nie są zapisywane. Gdy dokument ma dane, których ten formularz nie pokazuje
  (np. rachunki, kursy, powiązania), wymienia je pod wierszami.
- Uwaga pod wierszami wymienia także dane nagłówka (wystawcę, miejsce wystawienia, okres, numer KSeF i datę jego nadania), pola
  ukryte w ustawieniach firmy oraz dodatkowe dane płatności (2026-12-24).

### 11.19 Nowy dokument jako wiersz tabeli (2026-12-25)

Polecenia właściciela 2026-12-25: „program ma działać przez edycję table, a więc nowy dokument chcę, żeby program dodawał nowy rekord
w tabeli i możliwość edycji tylko wcześniej zdefiniowanych pól”; „Formularz może zostać, ale jako dodatek, to nie jest program do
wystawiania faktur! Możliwość wystawienia faktury jest dodatkiem, a nie jego główną funkcją”.

- **„Nowy dokument” dodaje wiersz.** Dokument z samym rodzajem i własną firmą jako stroną powstaje od razu (`DocumentsViewModel.AddRow`,
  zwykły zapis `DocumentWriter`), stoi na górze listy także wbrew filtrom, a kursor jest w pierwszej pustej komórce. Tab prowadzi po
  edytowalnych kolumnach układu użytkownika — to one są „wcześniej zdefiniowanymi polami”. Istniejący pusty wiersz program wskazuje, zamiast
  dodawać następny. Po utracie odpowiedzi kolejne kliknięcie ponawia to samo żądanie. Rodzaj: z filtru, potem jak w zaznaczonym dokumencie,
  a w pustej firmie zwykła faktura.
- **Formularz jest dodatkiem:** „Nowy w formularzu…” niżej w kolumnie operacji; „Otwórz” bez zmian. Nie przywracaj go jako głównej drogi.
- **Stawka i kwoty w wierszu** (`DocumentFields.Amounts`: netto, stawka VAT, VAT, brutto) — tylko dokument z najwyżej jedną pozycją. Reguły ma
  wyłącznie `DocumentListAmounts`, liczy `DocumentAmounts`. Podstawą jest kwota wpisana: pozycja „od brutto” nie ma wartości netto (jak P_11A),
  więc zmiana stawki zachowuje brutto. Kwota VAT wpisana ręcznie przed wyborem stawki zostaje. Bez stawki program nie dzieli kwoty — odmawia
  z wyjaśnieniem. Kwoty zablokowane: kilka pozycji albo stawek, VAT przeliczony na złote, kwoty niezgodne między
  sobą, faktura z KSeF. Bez podsumowania VAT lista pokazuje kwoty jedynej pozycji.
- **Pierwsza kategoria albo kwota zakłada jedyną pozycję** dokumentu bez treści. Podsumowanie VAT powstaje, gdy są obie kwoty i kategoria VAT.
- **Kategoria księgowa wybrana przed datą lub kwotami** nie przepada: wpis księgi powstaje, gdy dokument da się już ująć (`Completed`).
- **Rodzaj o innym kierunku** (sprzedaż ↔ zakup) można wybrać w tabeli, dopóki dokument jest poza ewidencją VAT i księgą, a stronami są tylko
  własna firma i kontrahent (`DocumentFieldEdits.Turn`).
- **„Usuń dokument” na liście** — z pytaniem, pusty wiersz bez pytania. Dokumentu z ewidencji VAT serwer nie usuwa jak dotąd.
- Kolumny netto, stawka VAT i kwota VAT są domyślnie widoczne, w kolejności wpisywania; waluta stoi za kategoriami. Zapisane układy zostają,
  dochodzi w nich tylko nowa kolumna „Stawka VAT”.

### 11.20 Pierwsze kroki na pulpicie (2026-12-25)

Zgłoszenie właściciela 2026-12-25: „Zero informacji od czego zacząć, żeby firma działała”.

- **Pulpit pustej firmy pokazuje „Od czego zacząć”:** dane firmy (NIP, nazwa, adres), podatek dochodowy (forma i urząd), VAT (urząd i rodzaj pliku
  JPK_VAT, zbędne przy zwolnieniu) i pierwsze dokumenty. Zrobiony krok ma ✓, a przycisk prowadzi do właściwego miejsca: karty własnej firmy, pola
  w Ustawieniach firmy, nowego wiersza dokumentu albo importu.
- **Firma z dokumentami** widzi tylko to, czego jej brakuje („Do uzupełnienia w tej firmie”). Gdy niczego nie brakuje, listy nie ma.
- Lista tylko czyta (`CompanyStartViewModel`): niczego nie zapisuje, nie wybiera za użytkownika i nie blokuje. Danych, których nie udało się
  odczytać, nie zgłasza jako braku. Bez prawa do zmiany nie ma przycisku.
- Odczyt następuje, gdy pulpit się pokazuje (`FollowDashboard`), więc po powrocie z ekranu lista jest aktualna.

### 11.21 Dokumenty kontrahenta (2026-12-25)

Polecenie właściciela 2026-12-25: „chcę mieć przycisk, który pokaże od razu wyfiltrowane, wszystkie dokumenty tegoż kontrahenta”.

- **„Dokumenty kontrahenta”** jest w kolumnie operacji kartoteki (zaznaczony wiersz) i karty kontrahenta. Otwiera zwykłą listę dokumentów z tymi
  samymi operacjami i edycją w komórkach, ograniczoną do kontrahenta: **wszystkie okresy**, od najnowszych, bez zakładek miesięcy.
- Dokument należy do kontrahenta, gdy ten jest jego stroną w dowolnej roli albo wystawcą (`DocumentSearchRequest.ContractorId`). Liczba na pasku stanu
  i listy wartości autofiltru używają tego samego kryterium.
- Autofiltr z wcześniejszej pracy na liście dokumentów jest zdejmowany, bo ukryłby część dokumentów. Kliknięcie „Kontrahent: … ✕” w pasku filtrów
  pokazuje znowu dokumenty wszystkich kontrahentów w wybranym miesiącu.
- „Nowy dokument” na tej liście ma kontrahenta już wpisanego.
- „Zamknij” wraca do tego samego kontrahenta: na zaznaczony wiersz kartoteki albo na kartę. Karta otwarta z dokumentu (ADR-061) nie ma tego
  przycisku, bo jej „Wróć do dokumentu” trzyma otwarty dokument.

### 11.22 Nowa sprzedaż: trzy wartości (2026-12-26)

Polecenie właściciela 2026-12-26: „zoptymalizuj ten proces do wpisania, kliknięcia jak najmniejszą liczbę razy. Wszystko, co się da ustalić w sposób
deterministyczny, ma się wpisywać samo”. Zmienia §11.18 i ADR-085 §3 dla nowego wiersza sprzedaży: rejestr VAT i kategorię ze stawką podstawową
ryczałtu program wpisuje sam, bez osobnego zatwierdzania.

- **„Nowa sprzedaż”** (od §11.23 wspólne „Nowy”, Ctrl+N na liście dokumentów) dodaje wiersz faktury sprzedaży. Użytkownik wpisuje **kontrahenta, towar lub usługę i wartość netto**
  (albo brutto). Enter prowadzi po tych polach i zostaje w wierszu, gdy wszystkie są wypełnione. Tab działa jak w każdej tabeli. Tak samo zachowuje się
  „Nowy dokument”, gdy jego rodzajem jest zwykła faktura sprzedaży.
- **Resztę wpisuje serwer** (`DocumentDefaults`, wywołuje je wyłącznie `DocumentWriter`, gdy żądanie ma `Defaults`):

  | Pole | Skąd |
  |---|---|
  | Data wystawienia i sprzedaży | dziś |
  | Waluta | PLN, chyba że warunki kontrahenta mówią inaczej |
  | Numer | następny według układu dotychczasowych numerów tego rodzaju (`DocumentNumberSequence`), nadany pod blokadą |
  | Miejsce, wystawca, jednostka, stawka VAT | wspólna wartość 20 ostatnich faktur tego rodzaju |
  | Termin i forma płatności | warunki kontrahenta, potem jego faktury, potem wszystkie ostatnie |
  | Ilość i cena | 1 sztuka, cena równa wartości netto |
  | Kategoria VAT | transakcja krajowa — tylko polski nabywca i stawka krajowa |
  | Kategoria księgowa | ryczałt: kategoria ze stawką podstawową firmy; księga: jedyna kategoria sprzedaży towarów i usług |
  | Rejestr VAT | domyślny rejestr rodzaju dokumentu, a bez niego jedyny rejestr sprzedaży |

- **Program nie zgaduje.** Gdy wcześniejsze dokumenty mają różne wartości albo układu numeru nie da się ustalić, pole zostaje puste. Wartości wpisanej
  ani wyczyszczonej przez użytkownika w tej samej zmianie program nie zmienia.
- **Pierwsze numery roku (2027-01-01).** „1/2027” ze stycznia pasuje do dwóch układów: licznik i rok albo miesiąc i licznik 2027. Liczba równa rokowi we wszystkich numerach jest rokiem,
  więc następny numer to „2/2027”. Przy „1/1/2027” licznika od miesiąca nie da się odróżnić i numer wpisuje użytkownik.
- Do ewidencji VAT dokument trafia w chwili, w której staje się kompletny (nabywca, data, podsumowanie VAT). Wycofanego z ewidencji program nie
  wpisuje ponownie. Zamknięty miesiąc albo zwolnienie z VAT: bez wpisu; o zamkniętym miesiącu program mówi.
- Uzupełnianie nie zatrzymuje wpisanej wartości: gdy serwer go odmówi albo użytkownik nie zgodzi się na jego skutek, klient zapisuje samą wartość
  i podaje powód.
- **Kolumna „Towar lub usługa”** (`ItemName`) jest domyślnie widoczna za kontrahentem i zastępuje „Pozycja 1 — nazwa”. W wierszu zmienia się też ilość
  i cenę jedynej pozycji. Kolumna nieznana zapisanemu układowi staje za swoją poprzedniczką, a nie na końcu (`TableLayouts.Effective`).
- Gdy do wpisanego tekstu pasuje jeden kontrahent, Enter i Tab go wybierają bez wskazywania na liście.

Uwagi właściciela po pierwszej próbie (2026-12-26): druga litera kasowała pierwszą, po zapisie kursor uciekał z tabeli, a ilość i cena wpisane
w „Pozycjach” nie dawały kwot, więc dokumentu nie dało się dokończyć.

- **„Pozycje” liczą tak jak formularz.** Zmiana ilości, ceny, rabatu, stawki, netto, VAT albo brutto przelicza resztę pozycji. Reguła jest jedna:
  `DocumentAmounts.Follow` (formularz, lista i serwer). Pozycja ma jedną cenę: wpisana cena brutto usuwa cenę netto i odwrotnie. Zmiana stawki liczy
  od wartości, którą pozycja już ma. Wyczyszczona kwota VAT wraca do wyliczonej.
- **Podsumowanie VAT i wartość brutto dokumentu** idą za pozycjami, gdy były puste albo zgodne z pozycjami sprzed zmiany
  (`DocumentListAmounts.Follow`). Poprawione ręcznie, z kwotą VAT w złotych i z faktury z KSeF zostają; o różnicy program mówi. Podsumowanie jednej
  pozycji ma dokładnie jej kwoty, także z kwotą VAT wpisaną ręcznie.
- **Kwoty jedynej pozycji zmienia się też na liście**, mimo ceny, ilości i rabatu (zmienia §11.19). Wpisana wartość zostaje, a gdy nie wynika
  z ilości i ceny, program podaje różnicę.
- **Uzupełnianie działa także z „Pozycji”** i po ponownym uruchomieniu programu: niedokończona sprzedaż to faktura bez numeru KSeF, wartości brutto
  i rejestru. W gotowej fakturze program uzupełnia tylko nowo dopisaną pozycję. Brakujące podsumowanie VAT powstaje przy dowolnej zmianie takiej
  faktury, także przy samym wyborze rejestru.
- **Formularz niedokończonego dokumentu** dolicza przy otwarciu brakujące kwoty w szkicu i mówi o tym (`DocumentEditor.CompleteAmounts`). Zapisuje
  użytkownik; wtedy dokument trafia też do zwykłego rejestru VAT i do księgi.
- **Kursor zostaje w tabeli.** Po zapisie komórki lista tworzy wiersz od nowa, więc podmienia go wyłącznie `TableRows.Replace`, a `ConfigurableTable`
  oddaje nowemu wierszowi kursor i otwartą komórkę z wpisanym tekstem. Dotyczy wszystkich tabel, które podmieniają wiersze.
- Powód odrzucenia wartości jest od razu na pasku komunikatów, nie tylko w dymku komórki.

### 11.23 Jeden „Nowy” i serie numerów (2026-12-26)

Polecenia właściciela 2026-12-26: „funkcja nowy dokument i nowa sprzedaż to jest w tej chwili to samo. Zostaw tylko nowy. Domyślnie niech wchodzi
sprzedaż, ale kursor zostaje na FS i może zmienić na FZ i dalej ma być tak samo łatwo, z tym, że kategoria księgowa nie jest deterministyczna, ani
rejestr — tu user musi podjąć świadomie decyzję”; o serii numeracji przy rodzaju dokumentu: „Tutaj to ma sobie user sam zdefiniować, a jak chce używać
dodatkowo numeru ewidencyjnego, to jego kształt też ma być definiowalny w tej kartotece”.

- **„Nowy” (Ctrl+N)** zastępuje „Nowy dokument” i „Nową sprzedaż”. Rodzaj: z filtru rodzaju, a bez niego FS (FZ, gdy lista pokazuje sam zakup) —
  nie z zaznaczonego dokumentu (zmienia §11.19). Kursor stoi na rodzaju; Enter idzie do kontrahenta.
- **FS zmieniona na FZ:** numer, daty, miejsce i wystawca, które program wpisał dla sprzedaży, znikają, a wpisane przez użytkownika zostają
  (`DocumentDefaults.Cleared`: porównanie z chwilą dodania wiersza). Strony odwraca `DocumentFieldEdits.Turn`.
- **Zakup:** Enter prowadzi przez kontrahenta, numer, datę wystawienia, nazwę, kwotę, stawkę (gdy jej nie ustalono), rejestr VAT i kategorię księgową
  (gdy firma jej potrzebuje — przy ryczałcie nie). Pole pominięte wraca na końcu. Program uzupełnia walutę PLN, kategorię VAT „transakcja krajowa” dla polskiego
  dostawcy oraz stawkę VAT, termin i formę płatności według §11.24. Ilości i jednostki nie wymyśla. **Rejestru VAT i kategorii księgowej przy zakupie nie wpisuje nigdy.**
- **Seria numeru dokumentu** (`doc.DocumentKinds.DocumentNumberSeriesId`, migracja `DocumentNumberSeriesAdr092`) jest osobna od **serii numeru
  ewidencyjnego** (`NumberingSeriesId`, ADR-049 pkt 3.2a). Obie wskazują słownik „Serie numeracji” ze wzorem, zerowaniem i datą.
- **Następny numer** liczy `DocumentNumbering.Next` z dokumentów wszystkich rodzajów tej serii, których numer pasuje do wzoru, a nie z licznika: seria
  założona w środku roku ciągnie dotychczasową numerację, a usunięcie ostatniego dokumentu nie zostawia luki. Numer dostaje nowy dokument bez numeru,
  także z formularza. Bez serii FS numeruje się jak w §11.22 (`DocumentNumberSequence`). Zmiana daty nie zmienia nadanego numeru.
- **Numer ewidencyjny** ma dalej licznik. Gdy nowy wiersz zmienia rodzaj, numer nadaje seria nowego rodzaju, a ostatni numer dawnej do niej wraca.
- Wzór musi mieć `{NR}` i same znane znaczniki (`DocumentNumbering.PatternProblem`, sprawdza API słowników).
- Między rodzajami i seriami przechodzi operacja „Serie numeracji…” / „Rodzaje dokumentów…”, a znaczniki wzoru opisuje tekst nad formularzem.

### 11.24 Usuwanie dokumentu z ewidencji i ciągłość numerów (2026-12-26)

Właściciel 2026-12-26, po tym, jak program usunął fakturę ze środka numeracji bez pytania o lukę: „Aby kontrola ciągłości była definiowana a nie
obligatoryjna”; „Program powinien zapytać, co ma zrobić. Czy zostawić dziurę — wtedy ją zapamiętać i podpowiedzieć przy najbliższej okazji, lub
spróbować przenumerować dokumenty. Usunięcie dokumentu z kartoteki dokumentów powinno skutkować pytaniem o pozostałe ewidencje, odpowiedź twierdząca
powinna usuwać dokument z ewidencji”; „wysłany JPK, KSeF to brak możliwości usuwania — tylko korekta do zera”.

**Usuwanie.** Robi je wyłącznie `DocumentWriter.Delete`, w jednej transakcji z wpisami ewidencji.

| Dokument | Co robi program |
| --- | --- |
| nie ma go w ewidencjach | pyta „Usunąć …?”; pusty wiersz z listy usuwa od razu |
| jest w rejestrze VAT, księdze albo ewidencji przychodów | wymienia te miejsca z miesiącami; po zgodzie usuwa dokument razem z wpisami |
| ewidencja jest w zamkniętym miesiącu | odmowa `period_closed` |
| sprzedaż z numerem KSeF, wpisana w VATowcu | odmowa `document_in_ksef` — tylko korekta do zera |
| sprzedaż z wysłanego JPK, także już wycofana z ewidencji, wpisana w VATowcu | odmowa `document_in_sent_jpk` — tylko korekta do zera |
| sprzedaż z importu, z numerem KSeF albo z wysłanego JPK | ostrzega i po zgodzie usuwa razem z wpisami (zmiana z 2026-12-31, §11.30; wcześniej odmowa) |
| zakup z wysłanego JPK | ostrzega o korekcie pliku i po zgodzie usuwa razem z wpisami (zmiana z 2026-12-31, §11.29; wcześniej odmowa) |
| zakup z KSeF, którego nie ma w wysłanym JPK | można usunąć; faktura zostaje w „Fakturach z KSeF” |

Zakupu z KSeF nie trzeba wykazywać w żadnej ewidencji. Bez zmian zostają odmowy dla dokumentu z kartą albo zestawieniem środków trwałych, ze wskazaniem
w korekcie i ze źródłem marży. Zmiana wpisu ewidencji w miesiącu z wysłanym JPK dalej tylko pyta (§4.4).

O tym, co jest w wysłanym pliku, rozstrzyga wyłącznie `SentDocuments`: liczą się pliki JPK_V7, JPK_PKPIR i JPK_EWP o statusie „Wysłany”, „Przetwarzany”
albo „Przyjęty” (odrzucony i wysłany na środowisko TEST — nie). Wiersze pliku z VATowca zna tabela `tax.DeclarationEntries`. Plik dopisany z zewnątrz
nie ma spisu wierszy, więc przyjmujemy, że zawierał dokumenty będące wtedy w ewidencji tego miesiąca.

**Ciągłość numerów.** Seria numeracji ma pole „Kontroluj ciągłość numerów” (`doc.NumberingSeries.CheckContinuity`, domyślnie wyłączone). Bez niego program
o luki nie pyta. Działa tak samo dla numeru dokumentu i dla numeru ewidencyjnego.

- Pytanie `number_gap` pojawia się, gdy usunięcie albo zmiana numeru, rodzaju lub daty zwalnia numer ze środka serii (data — gdy
  wzór nie zawiera roku albo miesiąca), a także gdy wpisany numer
  przeskakuje wolne. Zwolnienie ostatniego numeru luki nie robi. Odpowiedzi: „Zostaw lukę”, „Przenumeruj następne”, „Anuluj”.
- „Przenumeruj następne” najpierw pokazuje listę zmian z uwagą, że program nie wie, czy fakturę bez KSeF wydano już klientowi. Numer dowodu w księdze
  i ewidencji przychodów zmienia się razem z numerem dokumentu, chyba że wpisano tam własny. Przenumerowania nie da się cofnąć przez „Cofnij”.
- Przenumerować się nie da, gdy któryś z następnych dokumentów ma numer KSeF, jest w wysłanym JPK, jest zestawieniem odpisów albo ma wpis w zamkniętym
  miesiącu podatku dochodowego. Program wskazuje ten dokument. Dla numeru ewidencyjnego KSeF nie przeszkadza, a JPK i księga — tylko wtedy, gdy dokument
  nie ma własnego numeru, bo wtedy trafia do nich numer ewidencyjny.
- Zostawiony numer program proponuje przy następnym nowym dokumencie serii: „Wolny jest numer 15/2026. Użyć go zamiast 18/2026?”, z uwagą, gdy dokument
  miałby późniejszą datę niż numer następny. Pyta raz na dokument. Osobnej listy luk nie ma — wynikają z numerów dokumentów (`DocumentSeries`).
- Otwarta seria z włączoną kontrolą pokazuje brakujące numery, także sprzed włączenia. Do serii prowadzi przycisk przy polu serii w rodzaju dokumentu.

Zwolniony numer i odpowiedź użytkownika zapisuje historia zmian (`DocumentConsent`). Odpowiedź serwera na pytanie niesie proponowane zmiany, a żądanie —
`Agreement` i `Renumber`; w kliencie pyta wyłącznie `DocumentNumberQuestions`. Numer ewidencyjny można teraz poprawić w komórce listy.

**Podpowiedzi przy zakupie** („Ma podpowiadać domyślną stawkę VAT, jeżeli nie ustali innej ze słownika towarów i usług, a termin z kontrahenta”):

- stawka VAT z kartoteki towarów i usług (towar powiązany albo jedyny o tej nazwie), a bez niej **domyślna stawka przy zakupie** z Ustawień firmy →
  Dokumenty (`core.CompanyProfile.DefaultPurchaseVatRateId`, na początku 23%). Stawkę domyślną dostaje tylko zakup od polskiego dostawcy;
- termin i forma płatności tylko z warunków zakupu na karcie kontrahenta. Bez warunków pola zostają puste.

Wcześniejszych faktur dostawcy program do tego nie używa. Migracja bazy firmy: `NumberContinuityAdr092`.

### 11.25 Usuwanie wpisów słowników, tylko aktywne, zbędne pytania i data wpływu (2026-12-26)

Cztery uwagi właściciela po próbach §11.23–§11.24, wdrożone razem („wdrażaj, commituj, pushuj”).

**Usuń wpis** („Jak usunąć serię?”). Operacja jest we wszystkich słownikach dokumentów oraz w kartotece towarów i usług.

| Wpis | Co robi program |
| --- | --- |
| nieużywany | pyta raz, usuwa, a poprzednią treść zostawia w historii zmian |
| używany | nie usuwa, mówi gdzie jest używany (np. „rodzaje dokumentów: FS”, „dokumenty (12)”) i proponuje wyłączenie |
| seria, która nadała już numery ewidencyjne | jak używany |
| wpis, na którym opiera się program (rodzaje i role z danych startowych, stawki, kategorie VAT, GTU, procedury, mapa pól, rejestry startowe) | odmowa `dictionary_item_system` |

Miejsca użycia ustala wyłącznie `DictionaryUsage` z kluczy obcych modelu bazy firmy, więc nowa tabela wskazująca słownik sama wstrzymuje usuwanie.
Wpis programu to taki, którego utworzenia nie ma w historii zmian. Nie dotyczy to serii, kategorii księgowych, grup i towarów ani rodzajów WB, LP, POL, PK,
ZS i ZZ, z których program nie korzysta. Towar przeniesiony ze starego programu traci przy usunięciu powiązanie z importem, więc można go przenieść ponownie.

**Tylko rekordy aktywne** („na wszystkich listach zrób domyślnie widoczne tylko rekordy aktywne”). Nieaktywne pokazuje ptaszek „Pokaż nieaktywne”:
słowniki, towary i grupy, kontrahenci (zamiast listy „Wszyscy, Aktywni, Nieaktywni”), waluty firmy, adresy i rachunki na karcie, limity i sposoby
płatności, pola własne („Pokaż ukryte”). Autofiltr kolumny „Status” ma pierwszeństwo: wybranie „Nieaktywny” pokazuje nieaktywne bez ptaszka. Regułę ma
wyłącznie `ActiveRows.Hides`. Ptaszek działa do zamknięcia ekranu. Liczba na pasku stanu podaje widoczne z wszystkich. Mapa pól FA i JPK nie ma pola
„Aktywny”, więc pokazuje wszystko. Usunięte konta użytkowników ukrywał już wcześniej osobny ptaszek.

**Pytanie o wysłaną ewidencję tylko przy różnicy** („niech program sprawdza, czy rzeczywiście zmiana będzie miała wpływ na wysłaną ewidencję/JPK”).
Przed pytaniem `vat_sent` serwer układa wiersze dowodu tak, jak trafiłyby do pliku, i porównuje je z ostatnim wysłanym plikiem miesiąca
(`JpkVatFileService.MatchesSent`, `JpkV7Compare.Rows`). Gdy są takie same, zapisuje bez pytania — na przykład po przywróceniu rejestru dokumentu, który
wcześniej z niego wycofano. Pytanie zostaje, gdy wiersze się różnią albo porównać się nie da: brak pliku w bazie plików, plik nieczytelny, okres bez
wzoru w programie (przed lutym 2026), dokument bez numeru. Porównanie pomija Lp. i zapis kraju PL, a w pliku z innego programu także nazwę
kontrahenta, gdy jest jego numer. Obejmuje tabelę dokumentów, zakładkę „Rejestr VAT”, Rejestry VAT i zapisy zbiorcze.

**Filtr „Data wpływu”** („Nie podoba mi się, że faktura grudniowa bez daty wpływu wyświetla się we wrześniu”). Miesiąc dokumentu na liście i liczby przy
zakładkach wynikają z jednej reguły (`DocumentTableQuery.PeriodDate`):

- zakup z KSeF — dzień nadania numeru KSeF według czasu polskiego;
- zakup bez KSeF — „Data otrzymania”, a gdy jest pusta, data wystawienia;
- sprzedaż i dokumenty wewnętrzne — zawsze data wystawienia.

To tylko sposób filtrowania. Program niczego nie wpisuje do dokumentu, a miesiąc ewidencji VAT podpowiada jak dotąd.

### 11.26 Inny miesiąc VAT i pozycja do kartoteki prawym przyciskiem (2026-12-26)

**Znak ⚠ przy „Miesiącu VAT”** („tu bym chciał gdzieś trójkącik ostrzegawczy, że miesiąc VAT inny niż miesiąc dokumentu”). Miesiąc dokumentu to ten,
w którym dokument jest na liście, czyli według daty wybranej nad tabelą (wystawienia, operacji albo wpływu). Dymek podaje oba miesiące. Dokument
ujęty w kilku miesiącach ma znak, gdy choć jeden jest inny. Dokument poza ewidencją i dokument bez daty znaku nie mają. Inny miesiąc bywa
prawidłowy, więc program tylko informuje. Regułę daty mają `DocumentTableQuery.PeriodDate` (SQL) i `DocumentListItem.PeriodDate` (klient) —
zmienia się je razem, a zgodność sprawdza `DocumentTableSqlTests`.

**Prawy przycisk na pozycji** w szczegółach pod listą: „Zapisz w kartotece towarów i usług” (`DocumentDetailsViewModel.SaveAsProduct`). Program zakłada
towar z nazwą, jednostką, stawką i kategorią VAT pozycji (ADR-052) i od razu wiąże z nim pozycję zwykłym zapisem komórki, także na fakturze z KSeF, bo
powiązanie nie jest treścią faktury. Gdy aktywny towar o tej samej nazwie już jest, program pyta o powiązanie i nie zakłada drugiego. Polecenie jest
nieaktywne przy pozycji już powiązanej, bez nazwy i bez prawa edycji. „Kolumny” zostają pod prawym przyciskiem nagłówka oraz pod klawiszem menu.

### 11.27 Miesiąc VAT zakupu: dostawca „według daty otrzymania” i metoda kasowa (2026-12-27)

Zasady są w ADR-069 §7.3. Na ekranach: pole „Odliczenie VAT” na karcie kontrahenta i kolumna „VAT według daty otrzymania” kartoteki (edytowalna,
domyślnie ukryta); kolumna „Data zapłaty” listy dokumentów (`DocumentFields.PaidDate`, domyślnie ukryta), edytowalna także przy fakturze z KSeF.
Wybór rejestru VAT przy fakturze z metodą kasową bez daty zapłaty kończy się wyjaśnieniem, a nie wpisem do zgadniętego miesiąca. Zmiana daty zapłaty ujętego
dokumentu przenosi wpis do innego miesiąca dopiero po zgodzie (`vat_period`). Rozrachunków to nie wprowadza.

### 11.28 „Poprzedni dokument” i „Następny dokument” w formularzu (2026-12-29)

Polecenie właściciela 2026-12-29. W formularzu istniejącego dokumentu są dwie operacje, tuż nad „Zamknij”. Nowy dokument ich nie ma.

- **Kolejność** to kolejność listy, z której otwarto dokument, z jej okresem, filtrami i sortowaniem: lista dokumentów, każdy widok Rejestrów VAT, księga
  i ewidencja przychodów (wpisy i dokumenty do ujęcia), Faktury z KSeF, „Księga a VAT” i dokumenty kontrahenta w VAT-UE. Ekran podaje ją jako
  `DocumentListSource`, a przechodzi po niej wyłącznie `DocumentNavigation`. Dokument z kilkoma wierszami ewidencji jest w niej raz, a wiersze bez dokumentu
  są pomijane. Dokument otwarty z karty środka trwałego albo z importu nie ma listy, więc operacji też nie ma.
- **Następna porcja** listy doczytuje się sama. Operacja jest nieaktywna dopiero na pierwszym i ostatnim dokumencie całej listy.
- **Zapis w trakcie przeglądania** nie zmienia kolejności, nawet gdy dokument przestał pasować do filtra. Dokument usunięty przez inną osobę program pomija
  i o tym mówi.
- **Niezapisane zmiany:** „Zapisz i przejdź”, „Odrzuć zmiany i przejdź” albo „Anuluj”. Zapis jest zwykłym zapisem formularza, z wersją wiersza, pytaniami
  o skutki i ograniczeniami faktur z KSeF. Gdy się nie uda, dokument zostaje otwarty z wpisaną treścią. O niezapisaną propozycję wpisu na zakładce ewidencji
  program pyta osobno, bo „Zapisz” jej nie obejmuje.
- **Po zamknięciu** program wraca do ekranu, z którego otwarto dokument, i zaznacza ostatnio oglądany. Lista ma tyle wierszy, ile miała, także po zapisie.

### 11.29 Usuwanie zaznaczonych dokumentów i zakupu z wysłanego JPK (2026-12-31)

Właściciel 2026-12-31, gdy chciał usunąć dokumenty lutego i zaimportować je ponownie: „Nie mogę zaznaczyć wszystkich na raz i usunąć, nie mogę usunąć
pojedynczo, bo mam najpierw wycofywać z ewidencji. Miało się wycofywać automatycznie”.

- **Zakup z wysłanego JPK** (i dokument wewnętrzny) usuwa się jak każdy inny: jedno pytanie, a wpisy ewidencji znikają razem z dokumentem. Pytanie
  zaczyna się od ostrzeżenia (`document_sent`), że trzeba będzie wysłać korektę pliku, chyba że dokument wróci z tą samą treścią. Zgadza się to z zasadą
  §4.4: zmiana wysłanego miesiąca pyta, nigdy nie blokuje. Plik w Deklaracjach zostaje, a o różnicy przypomina kalendarz terminów („Sprawdź korektę”).
- **Bez zmian** zostaje zakaz usuwania sprzedaży z numerem KSeF albo z wysłanego JPK (tylko korekta do zera) oraz pozostałe odmowy z §11.24. Zakaz
  zawęża §11.30: dotyczy tylko sprzedaży wpisanej w VATowcu.
- **Wiele naraz:** „Usuń dokument” działa dla wszystkich zaznaczonych (Shift, Ctrl, Ctrl+A). Program najpierw sprawdza je bez zapisu, a potem pyta raz
  o całość: ile dokumentów, ile z wpisami w ewidencjach, które wysłane pliki będą wymagały korekty i czego usunąć się nie da. Te ostatnie zostają na liście
  zaznaczone, z powodem na pasku. Każdy dokument usuwa się w osobnej transakcji, więc odmowa jednego nie zatrzymuje pozostałych.
- **Luki w numeracji** przy usuwaniu wielu dokumentów zostają (program zaproponuje wolne numery później). Przenumerować następne można, usuwając pojedynczo.
- **Dokumenty powiązane** (faktura i jej korekta, zaliczka i faktura końcowa) da się usunąć razem, gdy zaznaczone są oba.

Serwer: `POST …/documents/removal` (najwyżej 50, `Preview` niczego nie usuwa, `Together` — wszystkie usuwane razem), usuwa wyłącznie `DocumentWriter.Delete`.
Zgoda dotyczy dokumentu, jego wersji i wpisów; gdy zmieniły się od sprawdzenia, dokument zostaje. Klient: `DocumentsViewModel.Removal`.

### 11.30 Pochodzenie dokumentu: ponowny import i usuwanie (2026-12-31)

Właściciel 2026-12-31: „program powinien rozróżniać skąd pochodzi dokument. Jeśli jest to dokument zaimportowany, to powinien przynajmniej pozwalać
zaimportować go ponownie. Może się pytać, czy nadpisać, bo np. był edytowany ręcznie, ale żeby można było”.

**Skąd problem.** Dokumenty założone przez import JPK_V7 nie mają pozycji ani stawek, bo tych danych nie ma w takim pliku — ich kwoty są tylko
w ewidencji VAT. Późniejsze pobranie z FakturaXL albo KSeF ma je uzupełnić, ale odrzucało każdy dokument, który był już w ewidencji. Import JPK_V7 wpisuje
tam wszystkie swoje dokumenty, więc nie dało się uzupełnić żadnego.

**Pochodzenie** rozstrzyga wyłącznie `DocumentOrigin`, z historii zmian: importy znakują swoje zapisy, a dokument z FakturaXL ma też powiązanie. Pierwsze
importy nie znakowały historii — dokument założony w chwili importu tego samego użytkownika też uznajemy za zaimportowany. Nowej kolumny w bazie nie ma.

**Ponowny import** (FakturaXL, KSeF, JPK_FA). Co zrobić z istniejącym dokumentem, rozstrzyga wyłącznie `ImportTargets`:

| Dokument | Co robi import |
| --- | --- |
| bez pozycji i bez zmian wpisanych ręcznie, także ujęty w ewidencji | uzupełnia od razu |
| zmieniony albo wpisany w VATowcu; z treścią z KSeF, gdy import jest z innego źródła; z pozycjami i z wpisem w rejestrze VAT, księdze lub ewidencji przychodów | pyta, z podaniem powodu |
| faktura wysłana albo wysyłana do KSeF z VATowca | odmowa: jej treść jest już u odbiorcy |

- Program pyta raz o cały import („Zastąp ich treść”, „Zostaw bez zmian”, „Anuluj”). Pozostałe faktury zapisują się niezależnie od odpowiedzi, a „Anuluj”
  nie zapisuje niczego. Bez zgody dokument zostaje bez zmian, więc dawny klient niczego nie nadpisze.
- Zgoda dotyczy dokumentu, jego wersji i pokazanych powodów. Gdy coś się zmieniło, trzeba zapytać jeszcze raz.
- Po zastąpieniu wpisy ewidencji zostają takie, jakie były. Gdy kwoty są inne, lista pokazuje ⚠, tak jak po zwykłej zmianie dokumentu. Zostają też wartości
  pól własnych oraz towar i kategoria księgowa tej samej pozycji (`KeptAssignments`). Poprzednia treść jest w historii zmian.

**Usuwanie.** Sprzedaż z importu można usunąć także wtedy, gdy ma numer KSeF albo jest w wysłanym JPK: oryginał jest poza VATowcem i da się go pobrać
ponownie. Program uprzedza, że w KSeF faktura zostaje (`document_imported`) i że może być potrzebna korekta pliku (`document_sent`). Sprzedaży wpisanej
w VATowcu dalej się w takim przypadku nie usuwa — tylko korekta do zera.

### 11.31 Cena jednostkowa idzie za wpisaną wartością (2027-01-01)

Uwaga użytkowniczki 0.2.7: w pozycji raportu fiskalnego po zmianie wartości brutto zmieniały się wartość netto i VAT, ale cena jednostkowa netto zostawała stara,
nawet przy 1 szt.

**Skąd problem.** Formularz nie przeliczał ceny wcale. Lista i „Pozycje” robiły to tylko przy jednej sztuce bez rabatu, i tylko gdy stara cena była równa
wartości. Zmienia to §11.22, gdzie cena zostawała, a program podawał różnicę.

- Regułę ma wyłącznie `DocumentAmounts.FollowPrice` (formularz, „Pozycje”, lista): cena = (wartość + rabat) / ilość. Cena netto idzie za wartością netto, a cena
  brutto za wartością brutto. Program nie zmienia rodzaju ceny i nie wpisuje jej tam, gdzie jej nie było.
- Cena ma tyle miejsc po przecinku, ile trzeba, żeby ilość razy cena dała wpisaną wartość: od 2 do 8 (tyle mieści `P_9A`). 100,00 zł za 3 szt. to 33,333.
  Cena, z której wpisana wartość już wynika, zostaje co do cyfry.
- Cena zmienia się tylko wtedy, gdy zmieniła się wartość, z której wynika. Zmiana stawki VAT nie rusza więc ceny netto, a wpisana kwota VAT zmienia najwyżej cenę
  brutto. Przy ilości zero albo bez ilości cena zostaje.
- Wartość brutto wpisana na liście w pozycji z ceną netto nie zamienia już tej ceny na cenę brutto. Kolejna zmiana ilości liczy od ceny, którą pozycja ma.
- Odczyt i import niczego nie przeliczają. Niezgodność ceny z wartością w zapisanym dokumencie zostaje, dopóki użytkownik nie zmieni kwoty.

Testy: `DocumentPriceFollowTests`.

### 11.32 Dokumenty towaru (2027-01-01)

Uwaga użytkowniczki 0.2.7: z kartoteki towarów i usług chce przejść do dokumentów z danym towarem, tak jak z kartoteki kontrahentów (§11.21).

- **„Pokaż dokumenty towaru”** jest w kolumnie operacji słownika „Towary i usługi”, dla zaznaczonego wpisu. Otwiera zwykłą listę dokumentów: sprzedaż i zakup,
  wszystkie okresy, od najnowszych, bez zakładek miesięcy. Autofiltr z wcześniejszej pracy na liście dokumentów jest zdejmowany.
- Dokument należy do towaru tylko przez **powiązanie pozycji z kartoteką** (`DocumentSearchRequest.ProductId` → `DocumentLine.ProductId`), nigdy przez nazwę. Pusta lista
  mówi to wprost, bo pozycje z importu bywają niepowiązane („Uzupełnij z kartoteki” proponuje powiązania).
- Kliknięcie „Towar: … ✕” pokazuje znowu dokumenty w wybranym miesiącu. „Nowy” na tej liście nie wpisuje towaru: pozycję wybiera użytkownik, a program mówi, kiedy dokument
  zostanie na liście.
- „Zamknij” wraca do **tego samego ekranu kartoteki** (ten sam obiekt: filtr, wczytane wiersze, zaznaczony towar) ze świeżymi danymi.

Testy: `ProductDocumentsDesktopTests`, `DocumentTableSqlTests`.

### 11.33 Powielanie wpisu słownika (2027-01-01)

Uwaga użytkowniczki 0.2.7: nowy rodzaj dokumentu (np. FVS na podstawie FS) wymagał przepisania wszystkich pól.

- **„Powiel wpis”** jest w kolumnie operacji każdego słownika dokumentów, także serii numeracji, kategorii księgowych, towarów i grup. Wszystkie słowniki mają jeden formularz, więc
  mechanizm jest jeden: `DocumentDictionariesViewModel.Duplicate`. Nowy słownik w `DocumentDictionaries.All` dostaje go bez dodatkowego kodu.
- Kopia ma wszystkie wartości wpisu, także pola własne towaru i grupy, z trzema wyjątkami: **symbol** (kod) jest pusty, bo musi być inny; „Aktywny” jest włączone; identyfikatora, dat
  i historii zmian kopia nie ma.
- Niczego nie zapisuje program: kopia jest niezapisanym nowym wpisem w formularzu. Zapis idzie zwykłą drogą nowego wpisu (`POST`, klucz operacji, audyt utworzenia). Zajęty symbol odrzuca
  serwer, także gdy ma go wpis nieaktywny.
- Seria numeracji rodzaju dokumentu też się kopiuje. Dwa rodzaje z tą samą serią mają wspólne numery, więc program mówi o tym przy powielaniu. Powielona seria zaczyna liczyć od nowa.
- Rodzaj dokumentu założony przez użytkownika nie zastępuje rodzaju programu: importy i KSeF dalej wybierają FS, FZ i pozostałe symbole startowe.

Testy: `DocumentDesktopTests.DocumentKind_IsDuplicatedIntoForm_AndSavedAsNewEntry`, `OwnFieldPlacesDesktopTests`, `DocumentApiSqlTests`.

### 11.34 Kartoteka towarów i słowniki dokumentów: jeden ekran, dwa wejścia (2027-01-01)

Uwaga użytkowniczki 0.2.7: KARTOTEKI → Towary i usługi otwierają wspólny ekran „Słowniki dokumentów i towary”.

**Wspólny komponent zostaje.** Jest zamierzony (ADR-049 §7.2, §11.4): towary i grupy mają ten sam formularz, zapis w komórkach, filtry i operacje co słowniki. Brakowało
tylko informacji, w której kartotece jest użytkownik.

- Tytuł mówi, skąd otwarto ekran: „Towary i usługi” albo „Słowniki dokumentów”. Lista wyboru w kartotece ma tylko „Towary i usługi” i „Grupy towarów”, a w słownikach
  tylko słowniki. Regułę ma `DocumentDictionariesViewModel.IsCatalogue`.
- To dwa różne miejsca w menu, w historii powrotów i w zgłoszeniu błędu (`Products`, `Dictionaries`). Słowniki otwarte z kartoteki wracają więc do kartoteki.
- Naprawiony przy okazji błąd: „Zamknij” na ekranie otwartym ze słowników nie wracało do nich, bo program czytał nazwę słownika z już zamkniętego ekranu.

Testy: `ProductDocumentsDesktopTests.CatalogueAndDictionaries_HaveOwnTitleChoicesAndMenuPlace`.
