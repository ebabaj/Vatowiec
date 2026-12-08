# ADR-069 — ponowny przegląd po poprawkach

Data: **8 grudnia 2026 r.**

Uzupełnienie do [pierwszego raportu](ADR-069-raport-analizy.md). Wcześniejszy raport
pozostaje bez zmian; jego uwagi odnoszą się do poprzedniej wersji ADR.

Analizowana wersja [ADR-069](ADR-069-ewidencja-vat-z-dokumentow.md): **1041 wierszy**,
SHA-256 `D38A2DF3E0C999DD0DBDED1DC345520EF80CA0B0919C3A6890349C80C6A9CB0E`.
Numery wierszy poniżej dotyczą tej wersji.

**Wniosek: poprawki rozwiązują znaczną część poprzednich problemów na poziomie projektu.
Pozostały jednak konkretne błędy reguł i luki modelu, które wymagają doprecyzowania przed
wdrożeniem.** Najważniejsze dotyczą podziału VAT w złotych, okresów faktur korygujących,
kwalifikacji dawnych wpisów i ponownego importu.

Nie należy już traktować naprawionych punktów jako aktualnych zarzutów wobec nowej
propozycji. Jednocześnie odpowiedź w tabeli §13 nie zastępuje sprawdzenia, czy reguła
działa również w przypadkach granicznych. To nadal przegląd projektu, bez wdrażania.

## 1. Co zostało poprawione

Poniższa ocena dotyczy **zapisów ADR**, a nie wykonanej implementacji ani zaliczonych testów.

| Wcześniejsza uwaga | Ocena poprawionej propozycji |
|---|---|
| P-01 — import usług | Podział K_27/K_28 i K_29/K_30 poprawiony. |
| P-02 — data sprzedaży a obowiązek | Wyraźnie ograniczono automat do zasad ogólnych; przypadki szczególne pozostają ręczne. |
| P-03 — podatek rozliczany przez nabywcę | Rozdzielono okresy i kwoty obu skutków. Pozostały szczególne korekty i import art. 33a — N-03. |
| P-04 — zakup TAXI | Wyłączenie ograniczono do sprzedaży; zakup przejazdu może dawać odliczenie. |
| P-05 — faktury korygujące | Dodano potrzebny §7.12 i obsługę StanPrzed. Okresy wymagają dalszych poprawek — N-02–N-04. |
| P-06 — waluty | Uwzględniono kurs pozycji, ale nowy podział VAT w PLN jest wadliwy — N-01. |
| P-07 — złe długi | Poprawiono zaległą ulgę, raty, saldo zwiększeń i powiązanie ze zmniejszeniem. Nowe zależności wymagają ochrony przy imporcie — N-09. |
| P-08 — oznaczenia KSeF | Poprawiono zakres oznaczeń przy uldze i opis przypadku BFK. Moment zamrożenia wymaga zmiany — N-05. |
| P-09 — netto przy częściowym odliczeniu | Uczciwie wskazano różną siłę źródeł; kwestia pozostaje do oceny podatkowej, jak przewiduje ADR. |
| P-10 — 50% i proporcja | Dodano źródło oraz regułę zaokrąglenia. Drobna granica z art. 90 nadal wymaga korekty — §3 poniżej. |
| P-11 — podstawa kalkulacji marży | Dodano zapis wartości nabycia, opis i źródła; ograniczono zakres automatu. |
| P-12 — WSTO bez dowodu | Dopisano odroczenie i późniejszą korektę. |
| P-13 — przyszłe korekty odliczenia | Poprawiono okres dla tańszych pojazdów i zakres zwykłych zakupów. |
| S-01 — kompletność ujęcia | Kierunek poprawny, ale proponowane dane nie realizują całej deklarowanej kontroli — N-06. |
| S-02 — łączenie zdarzeń | Wyłączono korekty i ulgi ze scalania. Trzeba jeszcze poprawnie oznaczyć wpisy importowane — N-07. |
| S-03 — numeracja | Rozdzielenie numeru widoku, roboczej Lp. i numeru rewizji pliku jest właściwe. |
| S-04 — oznaczenia części i FP | Rozróżniono liczbę wierszy i sumę podatku. Decyzję o GTU części zapisano wraz z pozostawioną oceną eksperta. |
| S-05 — stabilność dat | Poprawiono SaleDate i datę polską KSeF; nie rozwiązano dat sterujących kolejnością zakupów — N-11. |
| T-01 — FK do pozycji | Usunięcie FK rozwiązuje blokadę zapisu; identyfikacja po numerze nadal wymaga zasad — N-10. |
| T-02 — długość kodu marży | Poszerzenie Field do 32 znaków zostało poprawnie uwzględnione w migracji. |
| T-03 — zamrożenie decyzji | Dodano istotne parametry. Brakuje części danych o rozliczanych grupach i kursach — N-01, N-06. |
| T-04 — ochrona ręcznych wpisów | Odłączenie od importu i kontrola wersji są potrzebne, lecz nie wystarczają dla różnych podziałów i zależności — N-08–N-09. |
| T-05 — idempotencja i transakcja | Dopisano odpowiednie mechanizmy; ich zakres należy objąć przyszłymi testami współbieżności. |
| T-06 — wersje i migracja słowników | Dodano wersję mapy i ochronę kategorii użytkownika. Sformułowanie o starszych wersjach JPK jest zbyt szerokie — §3. |
| T-07 — warstwy i ekran | Logika poza endpointami i sumy całego wyniku filtrów zostały uwzględnione. |

## 2. Kolejne uwagi

### N-01. Podział VAT w PLN według netto w walucie przesuwa podatek między okresami

**Istotny błąd nowej reguły.** §7.2, w. 278–283, dopuszcza różne kursy części, ale
jednocześnie rozdziela VatAmountPLN proporcjonalnie do netto **w walucie**. To nie jest
ogólnie poprawne przy różnych kursach.

Przykład dwóch odrębnych usług rozliczanych według zasad ogólnych, w dwóch miesiącach,
przy prawidłowo dobranych kursach i stawce 23%:

| Część | Netto EUR | Kurs | Podstawa PLN | VAT PLN |
|---|---:|---:|---:|---:|
| Listopad | 100,00 | 4,30 | 430,00 | 98,90 |
| Grudzień | 100,00 | 4,40 | 440,00 | 101,20 |
| Razem | 200,00 | — | 870,00 | 200,10 |

Reguła ADR przydzieli po **100,05 zł VAT**, ponieważ kwoty netto EUR są równe. Zawyży
listopad i zaniży grudzień o **1,15 zł**. Całkowita suma pozostanie prawidłowa, mimo
błędnego podziału podatku. Nie jest to różnica groszowa wynikająca z zaokrąglenia.

**Do dopisania:** najpierw obliczenie VAT w PLN poszczególnych części z właściwymi kursami,
a dopiero potem rozliczenie rzeczywistych reszt zaokrągleń. Rozbieżność merytoryczną
ze stopką pokazywać do decyzji użytkownika. Oryginał dokumentu pozostaje zachowany.
Podstawę oceny stanowi art. 31a ustawy o VAT; wynik przykładu sprawdzono na decimal.
[Ustawa o VAT, art. 31a](https://eli.gov.pl/api/acts/DU/2026/1263/text.pdf).

Powiązana luka danych: jeden `VatRegisterEntries.ExchangeRate` nie opisze części, która
obejmuje kilka pozycji z różnymi kursami, np. stan przed i po korekcie. Kopia pozycji
z §9 pkt 8 nie zawiera kursu ani rodzaju kursu. Należy utrwalić rzeczywiście użyte kursy
przy odpowiednich składnikach albo ograniczyć automat i skierować taki przypadek do
ręcznej kalkulacji z zachowanym opisem. Kurs uśredniony nie jest zamiennikiem historii.

### N-02. Korekta błędu pierwotnego: okres rozliczenia sprzedaży, nie miesiąc faktury

**Istotny błąd §7.12, w. 753.** Przy zwiększeniu spowodowanym błędem istniejącym od
początku ADR podpowiada miesiąc faktury pierwotnej. Tymczasem faktura może dokumentować
sprzedaż rozliczoną w innym miesiącu albo w kilku miesiącach. Art. 29a ust. 17 odwołuje
się do przyczyny zwiększenia, a nie do daty wystawienia pierwotnej faktury.
[Ustawa o VAT, art. 29a ust. 17](https://eli.gov.pl/api/acts/DU/2026/1263/text.pdf).

Przykład: wykonanie usługi i obowiązek VAT w listopadzie, faktura w grudniu, późniejsza
korekta zaniżonej ceny. Podpowiedź „grudzień” powtarza problem, który poprawiono dla
zwykłej sprzedaży. Dla błędu pierwotnego należy odnieść się do **właściwego okresu VAT
czynności korygowanej**. Nie wystarczy bezwarunkowo skopiować okresu zapisanego w programie,
jeżeli i ten pierwotny zapis był błędny.

**Do dopisania:** wybór skutków/okresów korygowanych, z wykorzystaniem powiązania dokumentów.
Korekta zbiorcza albo korekta faktury wcześniej podzielonej może wymagać kilku wierszy
odnoszących się do różnych okresów. Ręczny wybór jest dopuszczalny, ale podpowiedź nie
może nazywać miesiąca wystawienia właściwym okresem VAT.

### N-03. Korekty WNT i importu usług: brak odrębnej reguły podatku naliczonego

**Istotna luka §7.12, w. 750–760.** Tabela zawiera zwykłe zmniejszenie zakupu według
otrzymania korekty oraz osobną podstawę dla importu usług i art. 17 ust. 1 pkt 5. Pomija
WNT oraz powiązaną regułę art. 86 ust. 19c. Dla WNT zmniejszenie podstawy opisuje
art. 30a ust. 1a; podatek naliczony zmniejsza się w okresie korekty podstawy. Nie należy
stosować do tego automatycznie krajowej reguły otrzymania korekty z art. 86 ust. 19a.
[KIS — wyjaśnienie korekt WNT, informacja 710396](https://eureka.mf.gov.pl/informacje/podglad/710396).

Przykład: późniejsza przyczyna rabatu przy WNT występuje w listopadzie, dokument korekty
dociera w grudniu; VAT naliczony z pierwotnego WNT był już odliczony. Sam grudniowy wpływ
dokumentu nie powinien przesuwać zmniejszenia podatku naliczonego na grudzień, jeśli
korekta podstawy należy do listopada. Analogiczne rozróżnienie jest potrzebne przy
imporcie usług i dostawie z art. 17 ust. 1 pkt 5.

**Do dopisania:** oddzielne reguły obu skutków korekty nabycia oraz ich pierwszeństwo przed
ogólnym wierszem „zakup, zmniejszenie”. Nie obejmować tą regułą wszystkich importów
towarów tylko dlatego, że są dokumentami zakupu.

Także §7.3a wymaga osobnego wskazania **importu towarów z art. 33a**: obejmuje go nagłówek,
ale odliczenie wyjaśniono przepisami o WNT i odwrotnym obciążeniu. Podstawa importu
wynika z reguł celnych, m.in. wartości celnej i cła, nie musi odpowiadać netto faktury
handlowej. Przy netto faktury 1 000 zł i podstawie celnej 1 200 zł VAT 23% to 276 zł,
nie 230 zł. Należy określić źródło kwot z dokumentów celnych również dla art. 33a oraz
uniknąć podwójnego ujęcia faktury handlowej i odprawy.
[Ustawa o VAT, art. 30b i art. 86 ust. 2 pkt 2 lit. b](https://eli.gov.pl/api/acts/DU/2026/1263/text.pdf).

### N-04. Potwierdzenie korekty poza KSeF: odbiorcą potwierdzenia jest sprzedawca

**Błąd sformułowania mający skutek dla daty.** §7.12, w. 752, mówi o miesiącu otrzymania
potwierdzenia przez nabywcę. Dla art. 29a ust. 13a chodzi o otrzymanie **przez podatnika
sprzedawcę potwierdzenia, że nabywca otrzymał korektę**. Daty mogą należeć do różnych
miesięcy. [KIS — treść art. 29a ust. 13a–13b od 1.02.2026, informacja 693566](https://eureka.mf.gov.pl/informacje/podglad/693566).

Przykład: nabywca otrzymał korektę 30 listopada, a sprzedawca otrzymał wymagane
potwierdzenie 2 grudnia. Przy spełnieniu przesłanek tej reguły istotny jest grudzień.

**Do dopisania:** poprawna nazwa daty oraz zastrzeżenie wyjątków. Nie każda korekta poza
KSeF wymaga takiego potwierdzenia — art. 29a ust. 15 przewiduje wyłączenia. Przypadki
offline wymagają odróżnienia ust. 13b i 13c według sposobu udostępnienia oraz nabywcy.
Jeżeli rozróżnienie pozostaje ręczne, tabela powinna to wyraźnie wskazywać.
[Ustawa o VAT, art. 29a ust. 13a–15c](https://eli.gov.pl/api/acts/DU/2026/1263/text.pdf).

### N-05. Pierwsze wygenerowanie pliku nie powinno zamrażać oznaczenia KSeF

**Nowa luka §7.10, w. 619–624.** Reguła zapisuje oznaczenie przy pierwszym pliku, po
czym zachowuje BFK i OFF. Plik można jednak wytworzyć próbnie, przed złożeniem JPK.
MF odnosi oznaczenia do stanu na dzień **złożenia** ewidencji, nie dowolnego jej eksportu.
[MF — zestawienie znaczników JPK, wersja 1.1](https://ksef.podatki.gov.pl/media/vvzfzmna/jpk_vat-z-deklaracja-stosowanie-znacznikow_v11.pdf).

Przykład: roboczy plik zawiera OFF, przed złożeniem faktura otrzymuje numer KSeF.
Bezwarunkowe zachowanie OFF z pierwszego pliku utrwali stan próbnego eksportu. Brak
obowiązku korekty wcześniejszego **złożonego** pliku nie rozwiązuje takiej sytuacji.

**Do dopisania:** rozróżnić roboczy eksport i historyczną kwalifikację w złożonej wersji
ewidencji. Ponieważ generator i wysyłka są poza tym etapem, wystarczy teraz poprawnie
określić granicę odpowiedzialności; nie trzeba od razu implementować rejestru wysyłek.

Przy okazji zawęzić określenie „kopia spoza KSeF”. Interpretacja przywołana w ADR dotyczy
faktury **wystawionej poza KSeF**, a nie dowolnego PDF będącego wizualizacją faktury
ustrukturyzowanej. Sam sposób otwarcia lub otrzymania wizualizacji nie daje podstawy
do swobodnego wyboru BFK. Treść interpretacji sprawdzono bezpośrednio w publicznym API
Eureki. [KIS, 0111-KDIB3-3.4012.181.2026.1.MAZ, informacja 700467](https://eureka.mf.gov.pl/informacje/podglad/700467).

### N-06. Jedno BaseGross nie zapewnia kompletności według kategorii i stawki

**Niedomknięta poprawka S-01.** §7.1, w. 243–249, deklaruje kontrolę objętej stopki
według kategorii i stawki. §9 pkt 13 przewiduje jednak jedną liczbę BaseGross na wpis.
Przypisania pozycji mogą pomóc przy podziale z pozycji, ale nie istnieją dla ręcznego
podziału, dokumentu bez pozycji ani importu.

Przykład: dokument ma 100 zł netto przy 23% i 100 zł netto przy 8%, czyli 231 zł brutto.
Wpis ręczny obejmie omyłkowo tylko jedną grupę, ale dostanie BaseGross = 231 zł. Suma
globalna będzie pełna; brak drugiej grupy nie zostanie wykryty. Tym bardziej nie wolno
odtwarzać podstawy przed odliczeniem wyłącznie z K_42/K_43 po ograniczeniu 50%.

**Do dopisania:** kwoty objętej części na poziomie grup stopki albo jawna, węższa
definicja kontroli i decyzja „rozpatrzono w całości”. Nie ogłaszać pełnej kompletności
na podstawie samej sumy skalarnej. Dla importu bez wiarygodnej podstawy źródłowej
potrzebny jest stan „nie ustalono”; nie należy wstawiać pozornie pewnej podstawy.

Pozostaje drobna sprzeczność: §7.1 wyłącza wiersze faktur korygujących z kompletności
ogólnie, podczas gdy §7.12 wyłącza je z kompletności **faktury pierwotnej**. Ten drugi
zakres jest poprawnym zamiarem. Sama korekta jest dokumentem i musi móc zostać rozpoznana
jako w całości ujęta; nie powinna bez końca wracać jako nieujęta lub częściowa.

### N-07. Migracja nie może nadać Regular każdemu historycznemu wpisowi

**Istotny błąd propozycji migracji, w. 889–893.** Dane z JPK mogą już zawierać ulgę,
zapłatę po uldze oraz korekty podatku naliczonego. Nadanie wszystkim EventKind = Regular
przeczy regułom §7.1 i §7.6: takie wpisy mają być pomijane przy kompletności oraz
wyłączone ze zwykłego scalania.

Przykład: zaimportowany wpis z K_46 = −100 zł jest korektą odliczenia, a nie zwykłym
zakupem. Zmiana etykiety na Regular nie zmienia znaczenia tego pola. Informacje
umożliwiające rozpoznanie części przypadków już są zapisane: kwoty K_46/K_47,
KorektaPodstawyOpodt i daty płatności.

**Do dopisania:** klasyfikację również przy migracji i każdym nowym imporcie. Przypadki
niejednoznaczne pozostawić jako importowane/nierozpoznane, z zachowaniem rozdzielnych
wierszy i bez automatycznego łączenia. Nie trzeba zgadywać znaczenia każdej dawnej
pozycji po znaku kwoty lub rodzaju dokumentu.

Odniesienie techniczne: [model ewidencji](../../src/Modules/Core/Domain/VatRegister.cs#L49)
oraz [odczyt kwot i znaczników JPK](../../src/Modules/Core/Application/JpkVat.cs#L94).
To problem projektowanego przekształcenia danych, nie wynik wykonanego testu migracji.

### N-08. Konflikt importu nie zawsze ma dopasowanie jeden wiersz do jednego

**Brak reguły §9, w. 870–887.** Nowy opis rozpatruje konflikt według wiersza i daty
części, a §7.6 pozwala wyeksportować kilka części jako jeden wiersz. JPK z innego
programu także może mieć inny podział niż lokalna ewidencja.

Przykład: VATowiec ma części 100 zł i 200 zł z różnymi datami. Plik ma jeden wiersz
300 zł z ostatnią datą. Nie ma pewnego odpowiednika wiersza 300 zł dla każdej lokalnej
części. Zastąpienie tylko lokalnego 200 zł da łącznie 400 zł; zachowanie części i całego
wiersza pliku spowoduje dublowanie danych.

**Do dopisania:** rozstrzygnięcie całej grupy zwykłych części dokumentu, okresu i strony,
z podglądem sum i zakresu zastąpienia. Ulgi i odrębne zdarzenia nadal muszą pozostać
osobnymi grupami. Jeżeli dopuszczone zostanie mieszanie danych z obu źródeł, trzeba jawnie
pokazać, jakiego zakresu to dotyczy; sama zgodność daty nie dowodzi równoważności wpisów.

Odniesienie: [obecny plan importu](../../src/Server/Api/Endpoints/VatRegisterImporter.cs#L68)
wiąże wiersze z dokumentem; nie dostarcza trwałego identyfikatora części wspólnego
z zewnętrznym plikiem JPK.

### N-09. Zastępowanie importu musi uwzględniać RelatedEntryId także z innych okresów

**Nowa zależność po poprawce P-07/T-04.** Zwiększenie ma FK do zmniejszenia, bez kaskady.
Przy ponownym imporcie usuwany wpis może być wskazywany przez zwiększenie z kolejnego
miesiąca. Odłączenie wyłącznie wierszy wybranych do zachowania w importowanym okresie
nie rozwiązuje tego przypadku.

Przykład: zaimportowana korekta dłużnika w listopadzie, powiązane ręczne zwiększenie
w grudniu. Ponowny import listopada próbuje zastąpić korektę. Usunięcie zablokuje FK
z grudnia. Usunięcie grudniowego zwiększenia byłoby zmianą poza zakresem decyzji
o imporcie listopada.

**Do dopisania:** sprawdzenie zależności w całej bazie firmy przed zatwierdzeniem planu,
zachowanie tożsamości powiązanego zdarzenia albo jawna obsługa konfliktu. Nie usuwać
ani nie przepinać zwiększeń bez sprawdzenia salda i pokazania skutku. Współbieżność
obejmuje także pojawienie się nowego zwiększenia po podglądzie, a nie tylko zmianę
RowVersion wpisów, które podgląd już znał.

Odniesienie: [obecne zastępowanie importu](../../src/Server/Api/Endpoints/VatRegisterImporter.cs#L213).
Ten scenariusz trzeba dodać do testów przyszłej migracji i importu.

### N-10. Numer pozycji nie jest obecnie pewnym kluczem jej identyfikacji

**Niedomknięta poprawka T-01.** Rezygnacja z FK jest właściwa, ale §9 pkt 8 opiera
przypisanie i zakaz powtórnego ujęcia na LineNumber. W obecnym modelu numer jest
opcjonalny i nie ma unikalności na dokument. LineUid też jest opcjonalny. W API wolno
zapisać pozycje bez obu identyfikatorów; sama kopia kwot i nazwy nie czyni ich unikalnymi.

Przykłady: dwie identyczne pozycje bez numeru oraz dwa różne wiersze z tym samym numerem.
Przypisanie według samego numeru może uznać drugi poprawny wiersz za już rozliczony albo
po zmianie dokumentu porównać kopię z inną pozycją.

**Do dopisania:** techniczną identyfikację pozycji w konkretnej wersji źródła, także dla
braków i duplikatów numeracji. Dopasowanie po numerze/LineUid może działać wyłącznie,
gdy jest jednoznaczne; w pozostałych przypadkach potrzebny jest jawny brak dopasowania.
Nie trzeba poprawiać numeracji oryginalnej faktury ani przywracać blokującego FK.

Dowód w kodzie: [DocumentLine](../../src/Modules/Core/Domain/Documents.cs#L87),
[konfiguracja bez unikalności numeru](../../src/Modules/Core/Infrastructure/Persistence/CompanyConfigurations/DocumentConfigurations.cs#L111)
i [opcjonalny numer w kontrakcie zapisu](../../src/SharedContracts/DocumentContracts.cs#L26).

### N-11. SaleDate nie zamraża kolejności zakupów ani wszystkich dat wpisu

**Pozostała część S-05.** §3.1 obiecuje, że późniejsza zmiana daty dokumentu nie zmieni
ewidencji ani jej kolejności. Dodana SaleDate zabezpiecza podział sprzedaży, ale §8
sortuje zakupy według daty wpływu, a pomocniczo daty wystawienia. Tych dat wpis nie
utrwala. Zmiana ReceivedDate dokumentu może więc zmienić roboczą Lp. zakupów bez
edycji i zmiany wersji wpisu VAT.

**Do dopisania:** utrwalenie dat użytych do kolejności i identyfikacji wpisu albo zawężenie
gwarancji stabilności oraz jawne pokazanie wpływu zmiany dokumentu. To samo dotyczy
wyboru daty zastępczej, gdy data wpływu jest pusta. Przyszłe zamrożenie pakietu JPK
nie zastępuje ustalenia, jak zachowuje się bieżąca ewidencja przed powstaniem pakietu.

## 3. Mniejsze, konkretne doprecyzowania

1. **Granica art. 90 ust. 10:** §6.2, w. 204–205, mówi o nieprzekroczeniu 10 000 zł,
   a §11 pkt 7 o kwocie mniejszej. Przepis wymaga kwoty **mniejszej niż 10 000 zł**;
   równe 10 000 zł nie spełnia tego warunku. Także termin zawiadomienia z ust. 8 warto
   zapisać dokładnie: do 25. dnia następnego miesiąca, nie później niż w dniu przesłania
   ewidencji. [Ustawa o VAT, art. 90 ust. 8 i 10](https://eli.gov.pl/api/acts/DU/2026/1263/text.pdf).
2. **Starsze JPK:** §7.5, w. 405–407, za szeroko nazywa wszystkie okresy sprzed lutego
   2026 wzorem (2). Wersja (2) obejmuje styczeń 2022–styczeń 2026; wcześniejsze okresy
   mają inne wzory. Wystarczy zawęzić opis obsługiwanej historii.
   [MF — okresy stosowania struktur](https://www.gov.pl/web/kas/struktury-jpk).
3. **Zapis kwoty a zmiana zakresu rozliczenia:** po ręcznej zmianie pól K należy ustalić,
   czy i jak aktualizuje się BaseGross i parametry kalkulacji. Zapisanie nowych kwot
   z dawną podstawą bez informacji o ręcznej ingerencji ponownie da fałszywą kompletność.
   To część rozwiązania N-06, a nie powód do automatycznego przeliczania historii.

## 4. Przypadki do przyszłej weryfikacji

Nie trzeba powtarzać całej listy z pierwszego raportu. Do poprawionej propozycji należy
dodać następujące przypadki:

- Dwie części walutowe z różnymi kursami w różnych miesiącach — podatek każdej części,
  a nie tylko suma, jest poprawny.
- Korekta zwiększająca błąd pierwotny przy fakturze wystawionej miesiąc po sprzedaży
  oraz korekta obejmująca kilka pierwotnych okresów.
- Zmniejszenie WNT i importu usług, gdy przyczyna i otrzymanie dokumentu przypadają
  w różnych miesiącach, a podatek naliczony był już odliczony.
- Potwierdzenie otrzymania korekty: data odbioru przez nabywcę różna od daty uzyskania
  potwierdzenia przez sprzedawcę.
- Próbny eksport z OFF, nadanie numeru, dopiero potem pierwszy złożony JPK.
- Dokument bez pozycji z dwiema stawkami; pełna suma globalna przy pominięciu jednej grupy.
- Migracja i nowy import wpisów z K_46/K_47 lub KorektaPodstawyOpodt.
- Dwie lokalne części dokumentu i jeden scalony wiersz pliku; rozstrzygnięcie konfliktu
  nie dubluje ani nie pomija kwot.
- Ponowny import zmniejszenia, do którego istnieje zwiększenie w innym miesiącu;
  równoległe dodanie takiego zwiększenia podczas zatwierdzania importu.
- Pozycje bez numerów i UID, powtórzone numery oraz zmiana kolejności pozycji źródła.
- Zmiana daty wpływu dokumentu zakupu po utworzeniu wpisu VAT.

## 5. Zakres wykonanej weryfikacji

Przeczytano całą poprawioną propozycję, zestawiono ją z 25 punktami wcześniejszego raportu
i sprawdzono wskazane wyżej modele, konfiguracje oraz import. Przepisy sprawdzono
w oficjalnym tekście ustawy oraz wskazanych materiałach MF/KIS. Nie powtarzano badań
źródeł dla rozstrzygnięć, które nie zmieniły się i nie budziły nowej wątpliwości.

Obliczenia przykładu N-01 i podstawy celnej N-03 sprawdzono na decimal. W tym przeglądzie
nie uruchamiano kompilacji, migracji, testów aplikacji ani operacji na bazach. Nie
zmieniano ADR, AGENTS.md, implementacji ani wcześniejszego raportu. Uzupełnienie
nie stanowi zgody na wdrożenie propozycji.
