# Rejestr zmian

Najważniejsze zmiany widoczne dla użytkowników. Wszystkie dotychczasowe wydania są **próbne**. Pliki do pobrania są na stronie
[wydań](https://github.com/ebabaj/Vatowiec/releases).

Numer wersji to `wydanie.poprawka.wersja bazy`. Ostatnia liczba rośnie, gdy zmienia się budowa bazy danych. Program sam robi wtedy kopię
danych i dostosowuje je do nowej wersji.

## Następne wydanie

- **Naprawa NIP i numeru VAT UE kontrahenta z dokumentami.** Na karcie kontrahenta jest operacja „Napraw numer…”. Przenosi numer wpisany w złe pole (np. numer VAT UE z pola NIP po imporcie)
  albo poprawia błędny. Wybierasz, czy zmienić tylko kartotekę, wszystkie dokumenty, czy dokumenty od wskazanej daty. Przed zapisem widać, ile dokumentów się zmieni i co to znaczy dla
  JPK_VAT, VAT-UE i księgi. Dokumenty z zamkniętych miesięcy i wysłane do KSeF zachowują dawny numer. [Instrukcja](docs/contractors.md#naprawa-numeru).
- **Import ze starego VATowca pyta o numery z UE bez prefiksu.** Zamiast wpisywać taki numer w pole NIP, program proponuje numer VAT UE, a Ty to zatwierdzasz.
- **Cena jednostkowa idzie za wpisaną wartością.** Gdy zmienisz wartość netto albo brutto pozycji, program przeliczy też jej cenę jednostkową: przy dowolnej ilości, z rabatem
  i w korektach, tak samo w formularzu i w tabeli. Dotąd po zmianie wartości brutto cena netto zostawała stara. Zapisanych dokumentów program sam nie przelicza.
- **Cała firma w zaliczkach i ryczałcie.** Na liście podatników jest pozycja „Cała firma”: przychody, koszty i dochód spółki w miesiącach, kwartałach i roku, a obok suma zaliczek wspólników,
  wpłat i kwot do zapłaty. Pod tabelą widać, jaką część limitu ksiąg rachunkowych (i limitu ryczałtu) firma już wykorzystała. [Zaliczki](docs/zaliczki-na-podatek-dochodowy.md),
  [ryczałt](docs/ryczalt.md).
- **Filtr z komórki.** Prawy przycisk na komórce ma pozycję „Filtruj według tej wartości”: zostają tylko wiersze z tą samą wartością, we wszystkich wierszach tabeli, a nie tylko w widocznych.
  Filtry innych kolumn, sortowanie i okres się nie zmieniają. Działa też dla pustych komórek i pól własnych.
- **Dokumenty towaru.** W kartotece towarów i usług jest operacja „Pokaż dokumenty towaru”: wszystkie dokumenty sprzedaży i zakupu z tym towarem, ze wszystkich miesięcy. „Zamknij” wraca
  do tego samego towaru. Widać dokumenty, których pozycje są powiązane z kartoteką.
- **Powielanie wpisów słowników.** „Powiel wpis” zakłada nowy rodzaj dokumentu na podstawie istniejącego, np. FVS z FS: wszystkie ustawienia są już wpisane, podajesz tylko inny symbol.
  Działa tak samo w seriach numeracji, kategoriach księgowych, towarach i pozostałych słownikach.
- **Stopka wydruków w dwóch częściach.** W Ustawieniach instalacji → Wydruki osobno włącza się nazwę programu oraz datę i godzinę wydruku. Dotychczasowe ustawienie i własne szablony działają dalej,
  a numery stron nie zależą od tych pól. [Instrukcja](docs/wydruki.md).
- **Pola własne wprost z tabeli.** Menu nagłówka tabeli (prawy przycisk) ma pozycję „Zarządzaj polami własnymi…”. Otwiera pola właśnie tej kartoteki, a „Zamknij” wraca do tabeli. Widzi ją
  administrator instalacji. [Instrukcja](docs/pola-wlasne.md).
- **Wydruk nie ginie, gdy przeglądarka się nie uruchomi.** PDF tworzy w tle Microsoft Edge albo Google Chrome. Gdy nie wystartuje, program zapisze teraz wydruk jako HTML i poda powód.
  Dotąd pokazywał „nieoczekiwany błąd” i nie zapisywał nic.
- **Waluty w Ustawieniach firmy.** Po wejściu w dział „Waluty” lista działów zostaje po lewej i od razu można przejść do następnego. „Zamknij” zamyka całe ustawienia.
- **Towary i usługi pod własną nazwą.** Kartoteka ma swój tytuł, a na liście wyboru tylko towary i grupy. Słowniki dokumentów są osobno. „Zamknij” na ekranie otwartym ze słowników
  wraca teraz do nich; dotąd kończyło się to błędem.
- **Poprawki filtrów.** W rejestrach VAT „(puste)” w kolumnach kwot znajduje wiersze bez kwoty. Filtr daty z godziną i kolumny „Utworzono” oraz „Zmieniono” używają czasu polskiego.
- **Numer drugiej faktury w styczniu.** Po fakturze „1/2027” program nie podpowiadał następnego numeru, bo jedynka pasowała też do miesiąca. Teraz podpowiada „2/2027”.
- **Ryczałt wszystkich wspólników w jednej tabeli.** Ekran „Ryczałt” ma teraz pozycję „Wszyscy podatnicy”, tak jak zaliczki. Obok siebie widać udział każdej osoby, przychody i najem za
  okres, odliczenia, ryczałt, wpłatę i to, co zostało do zapłaty. Wpłaty wpisujesz w komórkach, a operacje po prawej dotyczą osoby i okresu z zaznaczonego wiersza.
  [Instrukcja](docs/ryczalt.md).

## 0.2.7 — 31 grudnia 2026

- **Zaliczki wszystkich wspólników w jednej tabeli.** Na ekranie „Zaliczki na podatek dochodowy” lista podatników ma pozycję „Wszyscy podatnicy”. Obok siebie widać udział każdej osoby,
  przychody, koszty, dochód, składki, odliczenia, zaliczkę, wpłatę i to, co jeszcze zostało do zapłaty, także przy różnych formach opodatkowania i udziałach zmienionych w trakcie roku.
  Wpłaty wpisujesz w komórkach, a operacje po prawej dotyczą osoby i okresu z zaznaczonego wiersza. [Instrukcja](docs/zaliczki-na-podatek-dochodowy.md).
- **Usuwanie wielu dokumentów naraz.** Zaznacz dokumenty (Ctrl+A — wszystkie z listy) i naciśnij „Usuń dokument”. Program pyta raz i usuwa je razem z wpisami w rejestrze VAT, księdze
  i ewidencji przychodów. Zakup z wysłanego JPK też da się teraz usunąć bez wcześniejszego wycofywania z ewidencji: program uprzedza, że może być potrzebna korekta pliku. Sprzedaż
  z KSeF albo z wysłanego JPK usuniesz tylko wtedy, gdy pochodzi z importu. Wpisaną w VATowcu koryguje się do zera; zostaje na liście zaznaczona, z podanym powodem.
- **Ponowny import dokumentów.** Program rozpoznaje, które dokumenty pochodzą z importu, i pozwala pobrać je jeszcze raz z FakturaXL, KSeF albo pliku JPK_FA. Dokumenty bez kwot,
  założone przez import JPK_VAT, uzupełnia od razu, także gdy są już w rejestrze VAT; dotąd je pomijał. Gdy dokument był poprawiany ręcznie albo jest w ewidencji, program pyta, czy
  zastąpić jego treść. Wpisy w ewidencjach się przy tym nie zmieniają.
- **Wydruki od razu w PDF.** Księga, ewidencje i rejestry VAT, spis z natury, zaliczki, ryczałt, środki trwałe i podsumowanie plików JPK zapisują się od razu jako pliki PDF
  w `Dokumenty\[Firma]\Raporty`. Przeglądarka już się nie otwiera: program podaje, gdzie jest plik, a obok jest przycisk „Otwórz”. W PDF jest też „Pokaż UPO” i podgląd
  szablonu wydruku. Szablony zmienione przez administratora działają bez poprawek. [Instrukcja](docs/wydruki.md).
- **Księga: jedna strona na jednej kartce.** Dotąd długie nazwy i adresy rozciągały stronę na kilka kartek, a „Suma strony” drukowała się kilka razy. Teraz program sam dobiera liczbę
  wpisów, więc numery stron i sumy zgadzają się z kartkami. Tak samo w ewidencjach VAT i ewidencji przychodów. Szablon zmieniony przez administratora dzieli się po staremu, dopóki nie
  przeniesie się do niego tej poprawki.
- **Wydruki bez stopki.** Napis „Wydruk z programu VATowiec” z datą i godziną wyłącza administrator w Ustawieniach instalacji → Wydruki. Numery stron zostają.
- **JPK_VAT za styczeń 2026 i korekty starszych miesięcy.** Program wytwarza pliki za każdy miesiąc od stycznia 2022 i sam dobiera wzór: za okresy do stycznia 2026 JPK_V7M(2) albo
  JPK_V7K(2), a od lutego 2026 wersję (3). Dotyczy to także korekt składanych dzisiaj. Przy rozliczeniu kwartalnym deklaracja za I kwartał 2026 w pliku za marzec obejmuje też styczeń. Jeżeli
  plik za dawny miesiąc wysłał inny program, najpierw dodaj go w RAPORTY → Deklaracje. Dzięki temu powstanie korekta, a nie drugie złożenie.
- **Czytelne ustawienia.** Zamiast jednego długiego ekranu jest lista działów po lewej, a obok tylko wybrany dział: tak samo w Ustawieniach instalacji i w Ustawieniach
  firmy. Stan połączeń (PRODUKCJA, TEST, brak klucza) widać od razu na liście. Przyciski są po prawej, jak wszędzie, a przed utratą niezapisanych zmian program pyta.
  Same ustawienia i zapisane dane się nie zmieniły.
- **Pola własne wszędzie.** Administrator dodaje dowolne pola do dokumentów i ich pozycji, kontrahentów (także adresów, kontaktów i rachunków), towarów i usług, środków trwałych,
  księgi, ewidencji przychodów, rejestrów VAT i spisów z natury: Ustawienia instalacji → „Pola własne”. Wpisujesz je w tabeli albo formularzu, sortujesz, filtrujesz, szukasz i zapisujesz
  do arkusza. Dotychczasowe pola i wartości zostają. Import ze starego VATowca przenosi do nich „Cel” i „Miejsce”. [Instrukcja](docs/pola-wlasne.md).
- **Forma płatności nie ginie przy imporcie.** Faktura z KSeF albo FakturaXL, która podaje tylko formę płatności, bez terminu i zapłaty, zachowuje ją
  w dokumencie i na liście. Z KSeF program czyta też inną formę z opisem wystawcy, a ze starego VATowca — formę zapłaty. Nazwę spoza słownika
  wpisuje w uwagi dokumentu. Gdy źródło nie podaje formy, pole zostaje puste. Dokumenty zaimportowane wcześniej się nie zmieniają.
- **Zaliczki przy fakturze końcowej.** Program czyta z KSeF, które faktury zaliczkowe rozlicza faktura końcowa. W szczegółach takiego dokumentu jest zakładka
  „Zaliczki” z numerem, datą, numerem KSeF i wartością brutto każdej z nich. Zaliczkę, której nie ma jeszcze w dokumentach, program powiąże sam, gdy ją dodasz.
  Daty ani kwoty, której nie zna, nie wpisuje. Obliczenia VAT, księgi i ryczałtu się nie zmieniają.
- **Ctrl+C w tabelach.** Skrót kopiuje zaznaczoną komórkę w każdej tabeli, także tylko do odczytu; dotąd w schowku zostawała poprzednia wartość. Kwota
  kopiuje się bez odstępów między tysiącami, więc arkusz rozpoznaje ją jako liczbę. To samo robi „Kopiuj wartość” pod prawym przyciskiem myszy. Gdy
  schowek jest zajęty, program mówi, że nie skopiował.
- **Wszystkie miesiące w zaliczkach na podatek dochodowy.** Ekran pokazuje 12 miesięcy roku także wtedy, gdy zaliczki wpłacasz co kwartał: przychody, koszty
  i dochód albo stratę za każdy miesiąc oraz od początku roku. Przy zaliczkach kwartalnych są też wyróżnione podsumowania kwartałów, a zaliczka i wpłata są
  tylko przy nich. Miesiąc bez obrotów albo z inną formą opodatkowania jest opisany. Kwoty zaliczek się nie zmieniają.
- **Zestawienie roczne VAT.** Nowy raport w menu RAPORTY: 12 miesięcy roku w jednej tabeli, ze sprzedażą i zakupami netto, VAT należnym, VAT naliczonym
  do odliczenia, różnicą i stanem deklaracji, a na końcu suma roku. Przy rozliczeniu kwartalnym są też podsumowania kwartałów. Kwoty z ewidencji i z pliku
  JPK_VAT są osobno, a gdy ewidencja zmieniła się po wysłaniu, program o tym mówi. Z miesiąca przejdziesz do jego rejestru, a tabelę zapiszesz do arkusza.
- **Filtry widać i usuwasz je jednym kliknięciem.** Na pasku nad każdą tabelą jest przycisk z lejkiem i liczbą działających filtrów kolumn; dymek mówi, które
  to kolumny. Kliknięcie usuwa wszystkie, a okres, wyszukiwanie i sortowanie zostają. Kolumna z filtrem ma zieloną nazwę i pełny lejek.
- **Poprzedni i następny dokument.** W formularzu dokumentu przechodzisz do sąsiedniego bez wracania na listę. Kolejność jest taka jak na liście, z której
  otwarto dokument: z jej filtrami, sortowaniem i okresem, także z księgi, rejestru VAT i faktur z KSeF. Gdy są niezapisane zmiany, program pyta, czy je
  zapisać, odrzucić, czy zostać. Po zamknięciu zaznaczony jest ostatnio oglądany dokument.
- **Sumy księgi w kolumnach.** Pod księgą przychodów i rozchodów zamiast zdania z kwotami jest małe zestawienie: przychody, zakupy i wydatki z sumami, dla
  wybranego okresu i od początku roku. Kwotę można zaznaczyć i skopiować. Kolumna wolna i koszty B+R są tylko wtedy, gdy mają kwotę.
- **Sortowanie dwuklikiem.** Jeśli przypadkowe kliknięcia nagłówka zmieniają Ci kolejność, zaznacz „Sortuj dwuklikiem” pod prawym przyciskiem na nagłówku.
  Wybór dotyczy wszystkich tabel i jest zapamiętany. Bez niego nadal sortuje jedno kliknięcie.
- **Kopie zapasowe po ludzku.** Na jednym komputerze przycisk nazywa się „Utwórz lokalną kopię zapasową”, a program mówi wprost, że kopia zostaje na Twoim
  komputerze i nigdzie jej nie wysyła. „Otwórz folder kopii” pokazuje pliki, a obok jest napisane, które z nich tworzą komplet. „Odtwórz dane z kopii…”
  prowadzi prosto do odtwarzania. Instrukcja opisuje też krok po kroku przeniesienie danych na nowy komputer.
- **„Zamknij” zawsze widoczne.** Na ekranie, na którym w trakcie pracy przybywało przycisków po prawej, ostatni z nich był ucięty.
- **Szybsza praca z tysiącami dokumentów.** Listy dokumentów i rejestrów VAT otwierają się, sortują i doczytują dużo szybciej, a liczby przy miesiącach pojawiają się
  szybko. W firmie z 10 000 dokumentów w roku sortowanie po kontrahencie kończyło się wcześniej błędem, a lista „do ujęcia” w rejestrach VAT w ogóle się nie otwierała.
  Kwoty, sumy i pliki JPK się nie zmieniają. Przy pierwszym uruchomieniu program dostosuje bazę (po zrobieniu kopii).
- **Ostrzeżenie o kończącym się tokenie KSeF.** Od 1 stycznia 2027 nowe tokeny są ważne najwyżej 365 dni, a bez wskazania okresu tylko 90. W Ustawieniach firmy →
  KSeF program pokazuje, do kiedy token działa, i ostrzega miesiąc przed końcem, tak jak przy certyfikacie.
- **SMS do właściciela o podatkach.** Na ekranie „Terminy podatkowe” zaznaczasz jeden lub kilka terminów, a program przygotowuje SMS z kwotą i datą zapłaty.
  Przed wysłaniem widzisz treść, odbiorców i koszt. Potem program pokazuje, czy SMS doręczono. Wysyłka jest na początku wyłączona, a program nigdy nie wysyła
  SMS-ów sam. Potrzebne jest własne, płatne konto w serwisie SMS-fly — zobacz [instrukcję](docs/sms.md).
- **Własna treść SMS-ów.** W ustawieniach firmy tworzysz szablony, zmieniasz nazwy podatków (np. PPE zamiast Ryczałt) oraz wygląd kwot i dat. Możesz dodać własne pozycje, np. PIT-4 albo ZUS
  pracowników, i wpisywać ich wartości przed wysłaniem. Program ostrzega też przed ogólną nazwą nadawcy, np. „Info”, bo telefon odbiorcy może pokazać inną.
- **Planowanie SMS-ów.** SMS możesz wysłać od razu, kilka dni roboczych przed terminem albo w wybranym dniu i o wybranej godzinie. Program proponuje 2 dni przed terminem o 9:00.
  Zaplanowany SMS wychodzi także przy wyłączonym komputerze. Zatrzymać go można już tylko w koncie SMS-fly.

## 0.2.6 — 27 grudnia 2026

- **Składki ZUS bez przepisywania.** Przy dodawaniu składki program podpowiada kwotę: społeczne pełne albo preferencyjne, zdrowotną według progu ryczałtu
  albo najniższą. Wypełnij „Do miesiąca”, a doda składki za kilka miesięcy naraz. „Powiel” kopiuje zaznaczone składki na następny miesiąc.
- **Wpłaty wprost w tabeli.** W „Ryczałcie” i „Zaliczkach na podatek dochodowy” wpisujesz kwotę i datę wpłaty od razu przy miesiącu, bez „Dodaj
  wpłatę”. Wpłata zapisuje się, gdy podasz obie. Po zapisie kursor zostaje w tabeli, więc następny miesiąc wpisujesz bez myszy.
- **„Edytuj” na karcie otwartej z dokumentu.** Przycisk działa także wtedy, gdy kontrahenta nie ma na liście kartoteki. Dotąd program odpowiadał
  „Zaznacz kontrahenta do otwarcia”.
- **Zgłoszenie błędu samo opisuje drogę.** „Zgłoś błąd” wpisuje do kroków ostatnie ekrany, zakładki i przyciski, np. dokument → „Sprzedawca” → karta
  kontrahenta → „Edytuj”. Nie ma w nich nazw ani numerów, a kroki możesz poprawić lub usunąć. Dołączysz też treść każdego widocznego komunikatu.
- **Inny miesiąc VAT niż miesiąc dokumentu.** Na liście dokumentów przy „Miesiącu VAT” jest wtedy znak ⚠, a dymek podaje oba miesiące. To tylko
  przypomnienie: program niczego nie blokuje ani nie zmienia.
- **Telefon, internet, prąd, najem i leasing: VAT według daty otrzymania.** Zaznacz raz „Odliczenie VAT” na karcie takiego dostawcy. Miesiąc VAT
  jego faktur program weźmie z daty KSeF, a bez KSeF z daty otrzymania, nawet gdy okres rozliczeniowy kończy się później.
- **Faktury małego podatnika z metodą kasową.** VAT z takiej faktury odlicza się po zapłacie. Wpisz „Datę zapłaty” na liście dokumentów, a program
  wybierze właściwy miesiąc. Bez tej daty powie, czego brakuje. Kolumnę włączysz prawym przyciskiem na nagłówku tabeli.
- **Pozycja do kartoteki prawym przyciskiem.** Kliknij prawym przyciskiem pozycję dokumentu i wybierz „Zapisz w kartotece towarów i usług”. Program
  założy towar i powiąże go z pozycją. Gdy towar o tej nazwie już jest, zapyta tylko o powiązanie.
- **Przyciski na mniejszym ekranie.** W niskim oknie przyciski po prawej są ciaśniejsze, więc „Zapisz do arkusza” i „Zamknij” na liście dokumentów nie
  znikają już pod dolną krawędzią.
- **Terminy podatkowe.** RAPORTY → „Terminy podatkowe” pokazują, co i do kiedy trzeba zrobić: ZUS, zaliczki albo ryczałt, JPK_VAT i wpłatę VAT, VAT-UE,
  pliki roczne, zeznania i spis z natury. Najbliższe terminy są też na pulpicie. Termin z soboty, niedzieli albo święta program przesuwa na dzień
  roboczy, a to, co już zrobione w programie, zaznacza sam. Terminy możesz zapisać do kalendarza w komputerze albo telefonie.
- **Przelew do urzędu z kodem QR.** Przy zaliczce, ryczałcie i VAT program podaje numer Twojego rachunku podatkowego, tytuł przelewu i kod QR do
  zeskanowania w aplikacji banku. Gdy firma ma kilku właścicieli, wpisz ich NIP na karcie Twojej firmy, w kontaktach „Właściciel”.
- **Księga a VAT.** RAPORTY → „Księga a VAT” porównuje przychód ze sprzedażą w ewidencji VAT, dokument po dokumencie. Przy różnicy podaje przyczynę,
  np. zaliczkę albo inny kurs waluty, a czego nie umie wyjaśnić, oznacza do sprawdzenia.
- **Zeznania roczne.** RAPORTY → „Zeznania roczne (PIT)” wypełniają PIT-28, PIT-36 i PIT-36L za 2026 rok danymi z księgi albo ewidencji przychodów,
  zaliczek i składek. Ulgi, dochody spoza firmy i dane małżonka wpisujesz w tabeli, a program od razu liczy podatek i dopłatę. Gotowy plik wysyłasz na
  stronie Ministerstwa Finansów. Zeznań z IP Box, dochodami z zagranicy i odsetkami od kredytu program jeszcze nie obsługuje.
- **Święta w terminach wpłat.** Zaliczki i ryczałt mają termin przesunięty także wtedy, gdy wypada w święto. Dotąd program uwzględniał tylko weekendy.
- **Wysyłanie faktur do KSeF.** Po włączeniu w Ustawieniach firmy → Integracje zewnętrzne zaznaczasz faktury na liście dokumentów i wybierasz „Wyślij do
  KSeF…”. Program sprawdza dane, pyta o potwierdzenie, wpisuje numer KSeF i zapisuje UPO. Domyślnie wysyłka jest wyłączona.
- **Certyfikat KSeF.** Obok tokenu możesz wczytać certyfikat z Aplikacji Podatnika KSeF. Program ostrzega miesiąc przed końcem jego ważności.
- **Nowa sprzedaż w trzech krokach.** „Nowy” albo Ctrl+N na liście dokumentów dodaje fakturę sprzedaży, w której wpisujesz tylko kontrahenta, nazwę
  i kwotę, zatwierdzając klawiszem Enter. Numer, daty, płatność, VAT, rejestr i kategorię księgową (także stawkę ryczałtu) program wpisuje sam,
  według ustawień firmy i dotychczasowych faktur. Gdy czegoś nie da się ustalić, zostawia puste pole.
- **Zakup tą samą drogą.** Kursor nowego wiersza stoi na rodzaju dokumentu: wpisz FZ, a Enter poprowadzi przez kontrahenta, numer, datę, nazwę i kwotę.
  Stawkę VAT program bierze z kartoteki towarów i usług, a gdy jej tam nie ma — domyślną z Ustawień firmy → Dokumenty. Termin zapłaty wynika z warunków
  na karcie kontrahenta. Rejestr VAT i kategorię księgową wybierasz sam.
- **Własny wzór numeru faktury.** SŁOWNIKI → Słowniki dokumentów → „Serie numeracji”: wpisz wzór, na przykład `{NR}/{RRRR}`, i wybierz tę serię przy
  rodzaju dokumentu. Numeracja ciągnie się dalej od faktur, które już są w programie. Osobną serię możesz ustawić dla numeru ewidencyjnego.
- **Kontrola ciągłości numerów.** Włączasz ją w serii ptaszkiem „Kontroluj ciągłość numerów”. Gdy usunięcie albo zmiana dokumentu zostawia lukę, program
  pyta: zostawić ją czy przenumerować następne dokumenty. Zostawiony numer zaproponuje przy następnej fakturze, a brakujące numery pokazuje w serii.
- **Usuwanie dokumentu razem z ewidencją.** Program pyta raz, wymienia rejestr VAT, księgę albo ewidencję przychodów i po zgodzie usuwa wszystko naraz.
  Sprzedaży, która jest w KSeF albo w wysłanym JPK, nie usuniesz — taką fakturę koryguje się do zera. Zakup z wysłanego JPK usuniesz po wysłaniu
  korekty bez niego.
- **Usuwanie wpisów słowników i towarów.** „Usuń wpis” kasuje wpis, którego nic nie używa, na przykład niepotrzebną serię numeracji. Gdy wpis jest
  używany, program mówi gdzie i proponuje go wyłączyć.
- **Listy pokazują tylko rekordy aktywne.** Nieaktywnych kontrahentów, towary, wpisy słowników, waluty, adresy i rachunki zobaczysz po zaznaczeniu
  „Pokaż nieaktywne”.
- **Mniej pytań o korektę JPK.** Program porównuje zmianę z wysłanym plikiem i pyta tylko wtedy, gdy ewidencja naprawdę się od niego różni.
- **Data wpływu na liście dokumentów.** Zakup z KSeF jest w miesiącu nadania numeru KSeF, inny zakup według daty otrzymania (bez niej — wystawienia),
  a sprzedaż zawsze według daty wystawienia.
- **Kwoty liczą się też w pozycjach pod listą.** Wpisujesz ilość i cenę, a wartość netto, VAT, brutto, podsumowanie VAT i wartość dokumentu liczą się
  od razu. Kwoty poprawione ręcznie zostają, a program mówi, gdy nie zgadzają się z pozycjami. Faktur z KSeF nie zmienia.
- Po zapisaniu komórki kursor zostaje w tym samym wierszu, a tekst pisany w trakcie zapisu nie ginie. Wcześniej Tab potrafił przejść do filtrów
  nad tabelą.
- Gdy program nie przyjmie wpisanej wartości, powód widać od razu w komunikacie.
- Lista dokumentów ma kolumnę „Towar lub usługa”. Gdy do wpisanego tekstu pasuje jeden kontrahent, Enter od razu go wybiera.
- **Nowy dokument to nowy wiersz tabeli** na górze listy. Wpisujesz wartości
  jak w arkuszu, Tab przechodzi do następnego pola, a każda wartość zapisuje się od razu.
- Wartość netto, stawkę VAT, kwotę VAT i wartość brutto wpisujesz wprost w wierszu. Wystarczy jedna kwota i stawka, resztę program policzy.
  Kwoty dokumentu z kilkoma pozycjami poprawiasz w pozycjach pod listą.
- Formularz został jako dodatek pod „Nowy w formularzu…”. Przydaje się, gdy sam wystawiasz fakturę z ilościami i cenami.
- Rodzaj niezaksięgowanego dokumentu możesz zmienić w tabeli także ze sprzedaży na zakup. Dokument usuniesz wprost z listy.
- Kontrahent kliknięty myszą na liście podpowiedzi nowego dokumentu jest od razu wybrany. Wcześniej działał tylko wybór klawiszem Enter albo Tab.
- Po przełączeniu firmy w menu wszystkie pozycje menu działają. Wcześniej menu mogło zostać niedostępne aż do ponownego otwarcia firmy.
- Twoja firma jest od razu widoczna jako sprzedawca albo nabywca nowego dokumentu.
- Po otwarciu nowej firmy program pokazuje, od czego zacząć: dane firmy, forma opodatkowania, VAT i pierwsze dokumenty. Przyciski prowadzą
  do właściwych miejsc, a lista znika, gdy niczego nie brakuje.
- „Dokumenty kontrahenta” w kartotece i na karcie kontrahenta pokazuje od razu wszystkie jego dokumenty, ze wszystkich miesięcy, od najnowszych.
  „Zamknij” wraca do tego samego kontrahenta.
- Rejestry VAT: pole wyboru rejestru zawsze pokazuje to samo co tabela. Wcześniej po otwarciu ekranu mogło pokazywać „Cała sprzedaż”,
  gdy tabela wyświetlała zakup.
- Rejestry VAT: kolumna „W pliku JPK” nazywa się teraz „Do pliku JPK”. „Tak” znaczy, że wiersz wejdzie do pliku, gdy go wytworzysz.
  Gotowe pliki pokazują RAPORTY → Deklaracje.

- **Faktury w walucie obcej.** Program sam wpisuje kurs NBP z właściwego dnia, osobno do VAT i osobno do podatku dochodowego, i mówi, z której tabeli.
  Kursy widać na liście dokumentów w kolumnach „Kurs VAT” i „Kurs PIT”. Możesz tam wpisać własny kurs, a program go nie zmieni.
- Księga i ewidencja przychodów przeliczają dokumenty w walucie na złote. Wcześniej trzeba było wpisywać je ręcznie.
- Dokumenty zapisane wcześniej bez kursu: zaznacz je i wybierz „Uzupełnij kurs”. Zanim cokolwiek się zapisze, zobaczysz, co się zmieni.
- Gdy kursu nie da się ustalić (brak daty, nieznana faktura pierwotna, import towarów), program mówi dlaczego i czeka na Twój wpis.
- **Informacja podsumowująca VAT-UE** (RAPORTY → VAT-UE). Program zbiera dostawy, nabycia i usługi z ewidencji VAT miesiąca, pokazuje dokumenty każdego
  kontrahenta i porównuje sumy z JPK_VAT. Plik jest sprawdzony schematem ministerstwa.
- Gdy po złożeniu VAT-UE zmieni się ewidencja, program sam przygotuje korektę VAT-UEK z kwotami „było” i „jest”.
- Plik VAT-UE wysyłasz na stronie Ministerstwa Finansów. Numer i UPO wpisujesz potem w Deklaracjach.

## 0.2.5 — 24 grudnia 2026

### Nowy wygląd i wygodniejsza praca

- Menu jest teraz po lewej stronie i można je schować. Na ekranach z dokumentami u góry jest lista, a pod nią szczegóły zaznaczonego dokumentu.
  Miesiące wybiera się zakładkami na dole, z liczbą dokumentów do uzupełnienia.
- Kategorię VAT, rejestr VAT i kategorię księgową wybierasz wprost w tabeli. Dokument od razu trafia do ewidencji VAT i księgi, a „Cofnij” (Ctrl+Z) to odwraca.
- Kilka dokumentów naraz: zaznacz je i przypisz im kategorie, rejestr albo opis. Skutki zobaczysz przed zapisem.
- Enter i Tab działają w tabelach podobnie jak w Excelu.
- Nowy dokument mieści się na jednej stronie, a „Zapisz i następny” przyspiesza wpisywanie serii. Pełny formularz jest pod „Wszystkie pola”.
- Program sam liczy kwoty pozycji, podsumowanie VAT i kwotę ogółem. Dokument można też skopiować.
- Uzupełnianie pozycji z kartoteki towarów i usług.
- Kilka firm naraz, każda w osobnym oknie. Nową firmę dodasz już na ekranie wyboru firmy.
- Każdą tabelę zapiszesz do arkusza XLSX: kliknij prawym przyciskiem nagłówek i wybierz „Zapisz do arkusza (XLSX)”.
- Z listy dokumentów przejdziesz jednym kliknięciem do wpisu w księdze albo w rejestrze VAT i wrócisz w to samo miejsce.
- Nowa karta kontrahenta z historią zmian i wynikami sprawdzenia w wykazie podatników VAT, GUS i VIES.

### Księgowość i KSeF

- Kategoria księgowa może mieć procent kosztu, np. 75% dla samochodu firmowego używanego także prywatnie i 20% dla samochodu prywatnego.
- Faktura z KSeF łączy się z dokumentem o tym samym numerze KSeF. Dokumentom bez numeru program dopisze go po Twojej zgodzie.
  Liczba przy „Faktury z KSeF” w menu pokazuje faktury bez dokumentu.
- Zmiana ewidencji VAT za miesiąc z wysłanym JPK zawsze pyta o zgodę i przypomina o korekcie.
- Faktury wystawione „od brutto” wchodzą do ewidencji VAT, a jej kwoty zgadzają się z podsumowaniem VAT faktury.

### Import ze starego VATowca

- Kontrahentów oraz towary i usługi można przenieść osobno, bez reszty danych.
- „Wycofaj import” usuwa to, co założył import, o ile nikt tego potem nie zmienił. Można wtedy zacząć od nowa.
- Faktury do paragonów dostają oznaczenie FP według rodzaju dokumentu.

### Poprawki zgłoszone przez użytkowników

- Program na jednym komputerze nie wylogowuje po bezczynności. Sesja trwa do wylogowania albo zamknięcia programu.
- Okna mieszczą się na ekranie razem z paskiem tytułu.
- Poziomy suwak nie zasłania ostatniego wiersza tabeli.

### Pewniejsze obliczenia i dane

- Poprawiliśmy wyliczenia w rzadszych przypadkach: częściowe odliczenie VAT, faktury zaliczkowe i rozliczające zaliczkę, ulga na złe długi,
  ostatni odpis po korekcie i zmiana formy opodatkowania w ciągu roku.
- Brak kwoty w pozycji faktury nie jest już liczony jako zero. Program prosi o uzupełnienie.
- Import uznaje fakturę za tę samą tylko przy zgodnym wystawcy, numerze, dacie i kwocie. Przy różnicy zakłada osobny dokument z opisem, co sprawdzić.
- Ponowny import JPK_V7 nie obniża kwot, z których wynika zapisana ulga na złe długi.
- Program sprawdza, czy kopie zapasowe i zapisane pliki nie zostały zmienione ani uszkodzone. Podgląd deklaracji zawsze powstaje od nowa z zapisanego pliku.
- Pobieranie z KSeF i FakturaXL wznawia się po awarii i po odtworzeniu firmy z kopii.

## 0.1.5 — 21 grudnia 2026

Wersja przekazana testerom, bez publikacji na stronie wydań.

- Mniejszy instalator i mniej miejsca na dysku. Program korzysta ze środowiska .NET 10 zainstalowanego w Windows.
- Rok początkowy importu ze starego VATowca wybiera się raz, nad zakładkami.

## 0.1.4 — 20 grudnia 2026

Pierwszy pełny program na jeden komputer.

- Księga przychodów i rozchodów, ryczałt, zaliczki na podatek dochodowy, środki trwałe i wyposażenie.
- Rejestry VAT, pliki JPK_V7M i JPK_V7K, wysyłka do Ministerstwa Finansów i odbiór UPO, a także pliki JPK_PKPIR, JPK_EWP i JPK_ST.
- Pobieranie faktur z KSeF i FakturaXL, import JPK_V7 i JPK_FA oraz danych ze starego VATowca.
- Własne szablony wydruków, reguły podatkowe i definicje plików JPK.
- Kopie zapasowe firm, odtwarzanie i zgłaszanie błędów z programu.

## 0.1.1 — 25 października 2026

- Pierwsza wersja próbna: kartoteka kontrahentów ze sprawdzaniem w rejestrach i prostsze pierwsze uruchomienie.
