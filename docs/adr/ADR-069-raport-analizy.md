# ADR-069 — analiza prawna i techniczna

Data analizy: **8 grudnia 2026 r.**

Przedmiot: [ADR-069 — ewidencja VAT z dokumentów](ADR-069-ewidencja-vat-z-dokumentow.md),
wersja 752-wierszowa, SHA-256
`6B90A05E036CC357BABEE2FA75CE564DD04BA8E6D3A20ABF81CACE0A25532C65`.

**Wniosek: koncepcja jest wykonalna w VATowcu Network, ale ADR w obecnym brzmieniu wymaga
poprawek przed wdrożeniem.** Występują błędy w regułach podatkowych, sprzeczności między
opisanym zachowaniem a modelem danych oraz dwie konkretne przeszkody w obecnym kodzie:
usuwanie pozycji dokumentu koliduje z proponowanym FK, a nazwa pola marży sprzedaży nie
mieści się w kolumnie bazy.

Zachowanie oryginalnej treści faktury i oddzielnych kwot ewidencji jest właściwym kierunkiem.
Nie trzeba z tego powodu przebudowywać aplikacji ani zmieniać modelu database-per-company.

To **raport z przeglądu**, nie nowa decyzja architektoniczna ani akceptacja propozycji.
Zapisane w analizowanym ADR polecenia i decyzje właściciela potraktowano jako przedmiot
oceny. Nie zmieniono ADR, zasad projektu, kodu, konfiguracji ani baz.

## 1. Zakres i sposób oceny

Sprawdzono cztery obszary: przepisy i materiały MF, zgodność reguł JPK z oficjalnymi XSD,
spójność zapisów ADR oraz wykonalność na podstawie obecnych modeli, importów i API.
Odniesienia do paragrafów i numerów wierszy dotyczą wskazanej wyżej wersji ADR.

Rozróżnienie ocen:

- **Błąd potwierdzony** — sprzeczność ze źródłem albo bezpośrednio wykazane ograniczenie kodu.
- **Brak projektu** — reguła potrzebna do uzyskania opisanego zachowania nie została określona.
- **Do rozstrzygnięcia** — materiał nie wystarcza do przedstawienia jednej interpretacji jako pewnej.

Pozostawienie użytkownikowi ręcznej zmiany miesiąca lub kwot samo w sobie nie jest błędem.
Nie wymaga się tu wprowadzenia blokad sprzecznych z zasadami projektu. Należy natomiast
odróżnić możliwość zapisu od podpowiedzi zgodnej z prawem i od potwierdzenia poprawności JPK.

## 2. Najważniejsze ustalenia

| ID | Ocena | Miejsce ADR | Problem |
|---|---|---|---|
| P-01 | Błąd potwierdzony | §7.5 | Import usług podzielono według niepełnego kryterium; art. 28b sam nie wyznacza K_29/K_30. |
| P-02 | Błąd potwierdzony | §7.2–7.3 | Data sprzedaży nie jest uniwersalną datą obowiązku VAT. |
| P-03 | Brak projektu | §3.2, §7.3, §7.5 | Nie rozdzielono dostatecznie obowiązkowego VAT należnego od dobrowolnego momentu odliczenia przy nabyciach. |
| P-04 | Błąd potwierdzony | §7.5, §7.9 | Ogólne OutsideJpk może wyłączyć z zakupów fakturę TAXI 4%, mimo prawa nabywcy do odliczenia. |
| P-05 | Brak projektu | §7.2–7.5 | Brak odrębnych reguł dla faktur korygujących, w tym pozycji StanPrzed. |
| P-06 | Brak projektu | §7.2, §7.5 | Jeden kurs dokumentu i VAT ze stopki nie wystarczają do każdego podziału walutowego. |
| P-07 | Rozstrzygnięcie kwestii otwartej / brak projektu | §7.11 | Zaległej ulgi nie ujmuje się dowolnie na bieżąco; brakuje identyfikacji i powiązań kolejnych korekt. |
| S-01 | Sprzeczność | §7.1 | Różnica sumy ewidencji i stopki nie oznacza częściowego ujęcia. |
| S-02 | Sprzeczność / brak projektu | §7.6, §8 | Łączenie oraz kolejne wersje JPK nie mieszczą się w obietnicy stałej Lp. zapisanej tylko w wierszu. |
| T-01 | Błąd potwierdzony | §9 pkt 8 | FK do DocumentLines zablokuje obecny zapis i aktualizujące importy dokumentu. |
| T-02 | Błąd potwierdzony | §3.1, §7.7, §9 | SprzedazVAT_Marza ma 17 znaków; VatRegisterAmounts.Field jest varchar(16). |
| T-03 | Brak projektu | §4, §6, §9 | Brakuje utrwalonej kwalifikacji wpisu i parametrów potrzebnych do odtworzenia obliczenia. |

## 3. Prawo podatkowe i reguły ewidencji

### P-01. Niepełne kryterium rozdziału importu usług

**Błąd potwierdzony.** §7.5, wiersze 354–355, oraz §12 pkt 9 dzielą import usług na
art. 28b → K_29/K_30 i pozostałe → K_27/K_28. W obu oficjalnych XSD K_29 dotyczy usług
nabywanych **od podatników podatku od wartości dodanej**, do których stosuje się art. 28b.
Pozostały import obejmuje K_27. [XSD JPK_V7M(3)](https://crd.gov.pl/wzor/2025/12/19/14090/schemat.xsd),
[XSD JPK_V7K(3)](https://crd.gov.pl/wzor/2025/12/19/14089/schemat.xsd).

Przykład: usługa z art. 28b kupiona od amerykańskiego usługodawcy nie staje się z tego powodu
zakupem do K_29/K_30. Dla tej transakcji właściwe są K_27/K_28. Sama stawka i obecna
etykieta kategorii nie dostarczają wystarczającego rozróżnienia.

**Zmiana do propozycji:** zdefiniować kategorie odpowiadające dokładnie obu grupom pól albo
uzupełnić regułę wyboru o status usługodawcy. Nie opierać jej wyłącznie na kraju wpisanym
w kartotece; kraj i status podatkowy są różnymi informacjami. Zmienić także nazwę i opis
IM_SERV_OTHER. Utrzymać uzgodnione miejsce mapowania w `ref.VatFaMappings`.

### P-02. Data sprzedaży i obowiązek podatkowy to różne wielkości

**Błąd potwierdzony w uogólnieniu.** §7.2 nadaje miesiąc według dat pozycji, a §7.3 używa
daty sprzedaży jako przybliżenia obowiązku dostawcy. To użyteczna podpowiedź dla zasad
ogólnych, lecz nie kompletny algorytm VAT. Wyjątki wynikają m.in. z art. 19a ust. 3–5 i 8,
art. 20 oraz art. 21: okresy rozliczeniowe usług, określone przypadki wystawienia faktury,
zaliczki, WDT/WNT i metoda kasowa. [Ustawa o VAT, art. 19a–21](https://eli.gov.pl/api/acts/DU/2026/1263/text.pdf).

Przykłady kontrolne: usługa najmu z datą wykonania w listopadzie i fakturą wystawioną
w październiku; zaliczka otrzymana przed wykonaniem usługi; WNT z dostawą i fakturą
w różnych miesiącach. Każdy wymaga innej analizy niż grupowanie po P_6A.

**Zmiana do propozycji:** nazwać algorytm dat sprzedaży podpowiedzią dla zasad ogólnych,
wskazać obsługiwane wyjątki i zachować ręczny wybór miesiąca. Miesiąc ewidencji może
pozostać jedynym polem okresu VAT. Nie trzeba dodawać osobnej obowiązkowej daty VAT,
ale należy zapamiętać podstawę podpowiedzi i odróżniać ją od daty sprzedaży do XML.

### P-03. Zakup krajowy, WNT, import usług i VAT należny potrzebują różnych reguł

**Brak projektu o dużym skutku.** Reguła późniejszego z miesięcy obowiązku i otrzymania
faktury odpowiada typowemu odliczeniu krajowemu. Art. 86 ust. 10b pkt 2–3 odrębnie
reguluje nabycia rozliczane przez nabywcę; istnieją też warunki związane z zapłatą, np.
ust. 10d–10e. Nie należy rozciągać reguły otrzymania faktury na wszystkie nabycia.
[Ustawa o VAT, art. 86 ust. 10–10e](https://eli.gov.pl/api/acts/DU/2026/1263/text.pdf).

Przy WNT lub imporcie usług wybór późniejszego miesiąca odliczenia nie może automatycznie
przesunąć VAT należnego. Rejestr zakupu 0% nie zwalnia z rozliczenia VAT należnego od
takiego nabycia. Dwa skutki jednego dokumentu mogą mieć różne okresy i kwoty.

Nieokreślone jest również źródło kwoty: zagraniczna faktura za usługę często nie ma
polskiego VAT ani `VatAmountPLN`. Dla podstawy 1 000 zł i stawki 23% podatek rozliczany
przez nabywcę wynosi 230 zł; odliczenie może wynosić np. 115 zł. Odczyt pustej kolumny
VAT ze stopki tego nie wyliczy. W imporcie towarów podstawą i źródłem podatku może być
dokument celny, a nie sama faktura handlowa.

**Zmiana do propozycji:** osobno opisać wyliczenie krajowego podatku od nabycia, odliczenia
i okresów obu zapisów. Brak danych ma uruchamiać wpis ręczny, a nie podpowiedź zera.
Ostrzeżenie o terminie odliczenia powinno rozróżniać korektę właściwego przeszłego okresu
od wpisania odliczenia w zbyt późnym bieżącym miesiącu.

### P-04. TAXI poza JPK dotyczy sprzedaży taksówkarza, nie zakupu przejazdu

**Błąd potwierdzony w zakresie znacznika.** §7.5 opisuje OutsideJpk jako ogólne pominięcie
kwot kategorii, a §7.9 przypisuje ten znacznik TAXI 4%. Tymczasem nabywca przejazdu
udokumentowanego fakturą z 4% VAT może odliczyć podatek na zasadach ogólnych. Brak
odliczenia przez taksówkarza rozliczającego VAT-12 nie jest zakazem dla jego klienta.
[Krajowa Izba Podatkowa — wydatki firmy na taksówki](https://izbapodatkowa.pl/wydatki-firmy-na-taksowki/).

**Zmiana do propozycji:** ograniczyć wyłączenie TAXI do strony sprzedaży rozliczanej
ryczałtem. Zakup przejazdu ma przejść zwykłą kwalifikację zakupową. Test: faktura
100 zł netto + 4 zł VAT nie może zniknąć z zakupów tylko z powodu kategorii TAXI.

### P-05. Zwykłe faktury korygujące nie są obsłużone przez sam podział według dat pozycji

**Brak projektu.** Korekty z art. 89a/89b opisano szczegółowo, ale nie opisano zwykłych
faktur korygujących. Potrzebują reguł okresu, znaku i wyliczenia różnicy. Pozycje FA(3)
mogą przedstawiać stan przed i po korekcie: kwotę pozycji `StanPrzed` odejmuje się przy
obliczaniu podsumowania. Samo zsumowanie dodatnich kwot obu pozycji jest błędne.
[MF, Podręcznik KSeF 2.0 cz. II, §2.13.4, s. 55–56](https://ksef.podatki.gov.pl/media/rronoxyt/podrecznik-ksef-20-cz-ii-wystawianie-i-otrzymywanie-faktur-w-ksef-06082026.pdf).

W kodzie informacja istnieje jako `DocumentLine.IsBeforeCorrection`, a powiązania dokumentów
przechowują dane korekty. Należy jej użyć, zamiast wymagać naprawy każdej korekty ręcznie.
Nie wolno także traktować korekty zakupu in minus jak dobrowolnego późniejszego odliczenia;
ustawowa reguła zmniejszenia jest odrębna. [Ustawa o VAT, art. 86 ust. 19a](https://eli.gov.pl/api/acts/DU/2026/1263/text.pdf).

**Zmiana do propozycji:** dopisać obsługę korekt różnicowych i StanPrzed oraz rozdział
podpowiedzi okresu dla korekt sprzedaży i zakupu. Jeśli część przypadków pozostaje ręczna,
wskazać je wprost. Brak tego opisu jest istotniejszy niż odłożona automatyzacja art. 91.

### P-06. Przeliczenia walutowe wymagają reguły dla części, nie tylko kursu nagłówka

**Brak projektu.** §7.5 mówi o netto przeliczonym kursem dokumentu i VAT ze stopki w PLN.
Dla kilku odrębnych zdarzeń na fakturze zbiorczej mogą być potrzebne różne kursy.
Znaczenie mają art. 31a–31b, w tym moment obowiązku, wcześniejsza faktura, import towarów
i korekta. [Ustawa o VAT, art. 31a–31b](https://eli.gov.pl/api/acts/DU/2026/1263/text.pdf).

Obecna encja `DocumentExchangeRate` już dopuszcza powiązanie kursu z pozycją lub płatnością.
ADR powinien określić pierwszeństwo takich kursów oraz zasady, gdy ich brak. Przykład
techniczny: dwie części po 100 EUR przy kursach 4,30 i 4,40 dają 870 zł podstawy; jeden
kurs 4,40 dla całego dokumentu da 880 zł.

Trzeba również określić podział `VatAmountPLN` między części: w jakiej walucie następuje
zaokrąglenie, według której stawki i gdzie trafia reszta. Reguła ostatniej części powinna
działać osobno dla kategorii/stawki i danej waluty. Jeśli stopka zawiera błąd merytoryczny,
różnicy nie można automatycznie nazywać groszową. Faktura pozostaje bez zmian; odstępstwo
ewidencji wymaga widocznej informacji i możliwości wpisu ręcznego.

### P-07. Ulga na złe długi wymaga doprecyzowania okresu i kolejnych zdarzeń

**Rozstrzygnięcie kwestii otwartej.** §11 pkt 14 pozostawia otwartą możliwość
ujęcia zaległej ulgi w późniejszym miesiącu. W stanowisku KIS wskazano powrót do deklaracji
za okres upływu 90. dnia, jeżeli wierzyciel nie skorzystał z ulgi w terminie. Nie jest to
swobodny wybór bieżącego miesiąca. [KIS, informacja 642982](https://eureka.mf.gov.pl/informacje/podglad/642982).

Lista wcześniejszych faktur jest przydatna, ale powinna podpowiadać właściwy miesiąc
korekty. Zmiany wymagają także następujące elementy §7.11:

- Kolejne zapłaty muszą pomniejszać **pozostałą** kwotę korekty, nie tylko każda z osobna
  mieścić się w kwocie pierwotnego zmniejszenia.
- Potrzebne jest powiązanie zmniejszenia i zwiększeń albo równie jednoznaczna reguła
  ich identyfikacji. Same pola K_46/K_47 nie opisują podziału zapłat i pozostałej wierzytelności.
- Kilka terminów lub rat wymaga osobnego wyznaczenia 90. dnia dla odpowiedniej części.
  Faktura nie powinna znikać z listy tylko dlatego, że ma już jedną częściową korektę.
- Rozdział płatności między stawki jest podpowiedzią. Gdy wiadomo, jakiej części transakcji
  dotyczy zapłata, tej informacji nie zastępuje automatyczna proporcja.
- Trzeba odróżnić krajową fakturę od nabyć z VAT rozliczanym przez nabywcę; nie wolno
  bezwarunkowo tworzyć korekty K_46 od każdego dokumentu zakupu.

Przykład: zmniejszenie odliczenia o 100 zł, później zwiększenia po 60 zł i 60 zł.
Kontrola pojedynczych kwot dopuści 120 zł; kontrola salda powinna wykazać przekroczenie 20 zł.

### P-08. Brak GTU/WEW przy złych długach nie oznacza braku identyfikacji KSeF

**Niejednoznaczność wymagająca usunięcia.** §7.11 stwierdza, że korekty nie dostają
oznaczeń z §7.10, chociaż ten paragraf obejmuje także obowiązkowy wybór danych KSeF.
Wyłączenie GTU, procedur i WEW należy odróżnić od NrKSeF/BFK/OFF/DI. MF przewiduje
oznaczenia także przy uldze. [MF — zasady oznaczeń JPK związanych z KSeF](https://www.gov.pl/web/kas/rozporzadzenia-wykonawcze-do-krajowego-systemu-e-faktur).

Ponadto reguła §7.10 „numer w nagłówku zawsze pierwszy” wymaga uwzględnienia źródła
odliczenia. Interpretacja KIS z 13.07.2026 r., 0111-KDIB3-3.4012.181.2026.1.MAZ, rozpatruje
zachowanie BFK przy późniejszym pojawieniu się odpowiadającej faktury w KSeF.
[KIS, informacja 700467](https://eureka.mf.gov.pl/informacje/podglad/700467).

**Zmiana do propozycji:** określić wyłączenia oznaczeń oddzielnie i rozpoznać dokument
stanowiący podstawę wpisu. Przy pobieraniu danych z nagłówka nie nadpisywać bezwarunkowo
historycznego sposobu kwalifikacji dowodu. Interpretacja indywidualna dotyczy opisanego
w niej stanu faktycznego; nie jest ogólnym zakazem uzupełniania numerów KSeF.

### P-09. Netto przy odliczeniu częściowym — uzasadnienie jest zbyt kategoryczne

**Korekta uzasadnienia, nie nakaz usunięcia ustawienia właściciela.** §4 i §11 pkt 4
stwierdzają, że MF nie wypowiedział się wprost. Oficjalna instrukcja e-mikrofirmy podaje
dla zakupu z odliczeniem samochodowym 50% wprowadzenie połowy netto, VAT i brutto.
Potwierdza to także odpowiedź MF na zgłoszenie użytkownika.
[MF — instrukcja e-mikrofirmy, s. 23](https://www.podatki.gov.pl/media/1aufiuwd/podr%C4%99cznik-u%C5%BCytkownika-aplikacji-e-mikrofirma-wersja-z-08032021.pdf),
[MF — odpowiedź nr 114970](https://podatki-arch.mf.gov.pl/glos-podatnika-szczegoly-zgloszenia?application=114970).

To materiał starszy i dotyczący określonego programu; nie rozstrzyga automatycznie
wszystkich zastosowań proporcji z art. 90. Z kolei interpretacja z 6.02.2026 r.
0111-KDIB3-2.4012.937.2025.2.SR opisuje netto nabyć w pozycji 42 oraz podatek po proporcji
w pozycji 43. [Treść interpretacji KIS w INFORLEX](https://www.inforlex.pl/dok/tresc%2CFOB0000000000007516776%2CInterpretacja-indywidualna-z-dnia-6-lutego-2026-r-Dyrektor-Krajowej-Informacji-Skarbowej-sygn-0111-KDIB3-2-4012-937-2025-2-SR.html).

**Zmiana do propozycji:** rozdzielić ocenę 50% z art. 86a od art. 90. Zachować konfigurację,
ale nie przedstawiać obu wariantów jako jednakowo potwierdzonych prawnie tylko dlatego,
że są stosowane przez różne księgowe lub programy. Oba wymagają opisanych przypadków
wzorcowych i oceny dla deklarowanego zakresu zastosowania.

### P-10. Łączenie 50% z proporcją ma mocniejsze oparcie niż wskazuje ADR

**Uzupełnienie źródeł.** §6.3 przedstawia VAT × 50% × proporcja jako wniosek jedynie
pośredni z art. 90b. KIS opisuje wprost łączne stosowanie ograniczenia samochodowego
i proporcji, również w sprawie z 2026 r. [KIS, informacja 677317](https://eureka.mf.gov.pl/informacje/podglad/677317).

Sam wzór proponowany w ADR jest właściwym kierunkiem przy spełnieniu jego przesłanek.
Przykład obliczeniowy: 92 zł VAT × 50% × 60% = 27,60 zł. Należy dopisać zasady
zaokrąglania i utrwalenie użytego współczynnika, zamiast zostawiać wątpliwość co do
samej możliwości połączenia. Wyłączenie prewspółczynnika z zakresu tego etapu może pozostać.

W §6.2 skrót o przejściu z ponad 98% do 100% pomija warunek kwotowy, chociaż §11 pkt 7
go podaje. Należy ujednolicić opis; wartość wpisana ręcznie nie jest proporcją prawidłową
wyłącznie dlatego, że mieści się w zakresie 0–100.

### P-11. Marża wymaga zachowania podstaw jej wyliczenia

**Brak projektu.** §7.7 świadomie nie zapisuje wartości nabycia użytej w oknie wyliczenia.
Sam zbiór dokumentów zakupowych nie mówi jednak, jaka część którego zakupu tworzy koszt
konkretnej sprzedaży lub imprezy turystycznej. Art. 119 ust. 3a oraz art. 120 ust. 15
wymagają danych pozwalających ustalić takie rozliczenie.
[Ustawa o VAT, art. 119–120](https://eli.gov.pl/api/acts/DU/2026/1263/text.pdf).

**Zmiana do propozycji:** zachować wartość nabycia i jej powiązanie z dowodami lub
równoważny trwały opis kalkulacji. Dotyczy to również danych do późniejszych korekt.
Nie trzeba zmieniać stopki oryginalnej faktury. Określić zakres automatu: jedna marża
i stawka czy także różne rozliczenia w jednym dokumencie. Turystyka z usługami własnymi,
zaliczkami i elementami poza UE nie jest opisana jednym odejmowaniem całej ceny zakupu.

Wartość nabycia nie może być jednocześnie polem potrzebnym do odtworzenia podpowiedzi
i informacją wyrzucaną po zapisie. Ręczne wyliczenie marży zbiorczej może pozostać
oddzielnym, jawnie ograniczonym trybem.

### P-12. WSTO bez dowodu dostarczenia — pominięto odroczenie

**Błąd potwierdzony w skrócie §7.8.** Brak dowodów przed pierwszym terminem nie oznacza
natychmiastowego wykazania dostawy krajowej. Art. 22a ust. 10 przewiduje przejście do
następnego okresu i ponowną ocenę przed jego terminem; ust. 11 reguluje późniejszą korektę.
[Art. 22a — treść przepisu](https://www.inforlex.pl/wersje-fragmentu/tresc%2CDZU.2026.271.0001263%2C-1%2CUSTAWA-z-dnia-11-marca-2004-r-o-podatku-od-towarow-i-uslug.html?dok=4551303&nr=22.a&rodzaj=29).

Automatyzacja OSS może pozostać poza zakresem. Należy jednak poprawić wskazówkę dla
ręcznego wpisu, żeby wyłączenie kategorii OSS nie przesłaniało obowiązku późniejszej
kwalifikacji WSTO. Brak dowodu, brak obowiązku JPK i dokument pominięty przez użytkownika
to trzy różne sytuacje.

### P-13. Skrót przyszłych korekt w §10 jest zbyt szeroki

**Uwaga do zakresu kolejnego ADR.** Samochód nie zawsze ma 60 miesięcy korekty — przy
wartości początkowej do 15 000 zł art. 90b ust. 6 przewiduje 12 miesięcy. Nie każdy
przypadek zmiany przeznaczenia pozostałych zakupów rozlicza się identycznie.
[Art. 90b — aktualna treść](https://pelnora.app/prawo/ustawa-o-podatku-od-towarow-i-uslug/art-90b).

Korekta roczna proporcji dotyczy również zwykłych zakupów; ewidencja środków trwałych
jest potrzebna do części scenariuszy, ale nie jest prawnym warunkiem wszystkich korekt
z art. 91. [Ustawa o VAT, art. 91](https://eli.gov.pl/api/acts/DU/2026/1263/text.pdf).
Zachować możliwość ręcznego K_44/K_45 na WEW, a przyszły etap opisać bez
sugerowania, że wszystkie te przypadki wymagają jednego modelu środków trwałych.

## 4. Spójność wewnętrzna i brakujące zasady

### S-01. „Ujęte częściowo” nie może oznaczać zwykłej różnicy ze stopką

§7.1 definiuje listę przez sumę wpisów różną od stopki, chociaż §3.1 słusznie dopuszcza
inne kwoty ewidencji. Zakup z pełnym ujęciem i 50% odliczenia będzie według tej definicji
stale częściowy. Podobnie dokument walutowy, marża albo dokument mieszany z OSS.
K_11 i zawarte w nim K_12 nie są dwiema niezależnymi kwotami netto do zsumowania.

**Potrzebna zasada:** kompletność rozliczenia mierzyć przypisaniem części dokumentu
i decyzją podatkową, oddzielnie od kwoty odliczonej. Zakup bez odliczenia może być w pełni
rozpatrzony. WNT wymaga oceny dwóch skutków. Dla ręcznego podziału potrzebna jest baza
porównania w tej samej walucie i przed ograniczeniem odliczenia, z jawnymi wyłączeniami.

### S-02. Klucz łączenia wierszy jest za mało szczegółowy

§7.6 łączy wszystkie wpisy dokumentu, rejestru i miesiąca. W tym samym miesiącu mogą
jednak wystąpić różne zdarzenia: zwykłe ujęcie, ulga na złe długi i zwiększenie po
częściowej zapłacie. Mają różne wymagane daty i oznaczenia; samo zebranie oznaczeń oraz
zsumowanie kwot może zniszczyć ich sens. Mogą też powstać sprzeczne TypDokumentu.

**Potrzebna zasada:** łączyć wyłącznie zgodne części tego samego rodzaju zdarzenia,
o zgodnych danych identyfikacyjnych, typie dowodu i wymaganych datach. Nie obejmować
automatycznie korekt z §7.11. Reguła zwykłych części nie powinna scalać ulg z fakturą.

Sama analogia ze zbiorczym dowodem do ustalenia ostatniej daty sprzedaży nie dowodzi
poprawności każdej zbiorczej faktury. Należy utrzymać tę kwestię jako **do rozstrzygnięcia**,
z przykładami do oceny podatkowej. Brak unikalności w XSD potwierdza możliwość techniczną
kilku wierszy, nie całą ich kwalifikację merytoryczną.

### S-03. Lp. na ekranie, Lp. pliku i wersja pliku to trzy różne rzeczy

§8 obiecuje pozycję 1458 na ekranie równą pozycji 1458 w JPK. §7.6 dopuszcza tymczasem
kilka wpisów ekranu z jedną Lp. pliku. Filtr i sortowanie użytkownika także zmieniają
widoczną kolejność bez zmiany kolejności eksportu.

Jedna `LineNumber` nie przechowa równocześnie numeru z importu, pierwszego wygenerowanego
pliku i jego korekty. Po dopisaniu wiersza lub zmianie łączenia powstaje inna numeracja.
Zapis Lp. w chwili generowania koliduje również z odłożeniem generatora poza zakres ADR.

**Potrzebna zasada:** rozróżnić numer w widoku, roboczą pozycję eksportu i numer w konkretnej
rewizji JPK. Docelowo powiązanie numeru z pakietem/rewizją, np. wiele wpisów → jeden
wiersz pakietu. To zgodne ze SPECYFIKACJĄ §8 o zamrożeniu danych `JpkPackage`.
W tym etapie wystarczy jasno ograniczyć obietnicę; nie trzeba od razu implementować wysyłki.

### S-04. Oznaczenia całego dokumentu a oznaczenia części

§7.10 równocześnie wskazuje GTU dla całego dokumentu i wybór wyłącznie pozycji danej
części. Trzeba ustalić, czy kolejne wpisy tej samej faktury zachowują komplet GTU
dokumentu, czy oznaczenia konkretnej części. Nie przesądzać tego samym podziałem danych.

Doprecyzować też, że wyłączenie FP z podsumowania kwot nie usuwa faktury z liczby
wierszy. `LiczbaWierszySprzedazy` liczy wpisy, a wyłączenie FP dotyczy podatku sumy
kontrolnej. Obecny parser już rozróżnia te operacje.
[XSD JPK_V7M(3)](https://crd.gov.pl/wzor/2025/12/19/14090/schemat.xsd).

### S-05. Odczyt daty musi być stabilny

§9 określa pustą SaleDate jako użycie daty dokumentu. Jeśli data dokumentu zostanie
zmieniona, ewidencja i kolejność mogą się zmienić bez edycji wpisu. Dotyczy to także dat
oryginalnie zaimportowanych z różnych wierszy JPK tego samego dokumentu.

Nie należy utożsamiać zapisu daty części z pominięciem DataSprzedazy w XML, gdy jest równa
dacie wystawienia. Pominięcie elementu przy serializacji nie oznacza usunięcia zapamiętanej
daty źródłowej. KsefAssignedAt wymaga ponadto ustalonej konwersji do daty polskiej;
użycie daty UTC na przełomie miesiąca może zmienić okres.

## 5. Wykonalność w obecnym projekcie

### T-01. FK do pozycji dokumentu koliduje z jego zapisem

**Przeszkoda potwierdzona w kodzie.**
[DocumentEndpoints.DeleteChildren](../../src/Server/Api/Endpoints/DocumentEndpoints.cs#L317)
usuwa wszystkie `DocumentLines`, po czym `AddChildren` tworzy je z nowymi Id.
Wywołują to także aktualizujące importy
[KSeF](../../src/Server/Api/Endpoints/KsefDocumentImporter.cs#L178) i
[FakturaXL](../../src/Server/Api/Endpoints/FakturaXlImporter.cs#L184).
Proponowany FK `VatRegisterEntryLines.DocumentLineId`, bez kaskad, zablokuje usunięcie
pozycji już przypisanej do ewidencji — również przy zmianie innego pola dokumentu.

**Zmiana do propozycji:** wybrać stabilne identyfikatory pozycji i zapis różnicowy albo
wersjonowane powiązanie z utrwaloną treścią pozycji. Nie dodawać kaskady kasującej
przypisania ewidencji. Sam `LineUid` nie wystarcza bez reguł dla jego braku i duplikatów.
Uwzględnić wszystkie importy oraz usuwanie dokumentu. To wymaga decyzji przed migracją.

### T-02. Kolumna kodu kwoty nie mieści marży sprzedaży

**Przeszkoda potwierdzona w kodzie.**
[VatRegisterAmountConfiguration](../../src/Modules/Core/Infrastructure/Persistence/CompanyConfigurations/VatRegisterConfigurations.cs#L69)
mapuje `Field` jako `varchar(16)`. `SprzedazVAT_Marza` ma **17 znaków**.
Parser już rozpoznaje tę nazwę, ale zapis SQL nie może jej zachować w tej kolumnie.

**Zmiana do propozycji:** poszerzyć kolumnę, np. do 32 znaków, oraz odpowiednie kontrakty
i walidację, bez obcinania kodów. Dodać to do wykazu migracji i sprawdzić import/odczyt
marży w SQL. Ograniczenie istnieje już obecnie; ADR-069 zacznie z niego korzystać szerzej.

### T-03. Same kwoty nie zamrażają całej decyzji podatkowej

§4 gwarantuje brak wpływu późniejszej zmiany rejestru na wpis. Proponowane rozszerzenie
[VatRegisterEntry](../../src/Modules/Core/Domain/VatRegister.cs#L49) nie zapisuje jednak
kwalifikacji do eksportu, roku prawa do odliczenia, użytego procentu ani wersji reguły.
Nie opisano, skąd po zmianie rejestru program wie, czy dawny wpis był wyłączony z JPK,
zakupem do marży czy zwykłym zakupem z zerową kwotą podatku.

**Zmiana do propozycji:** utrwalić decyzję i istotne parametry kalkulacji, np. jako pola
albo wersjonowaną migawkę. To obejmuje rok i wartość proporcji, procent odliczenia,
wyłączenie z JPK z przyczyną, rodzaj zdarzenia, użyty kurs i wersję dokumentu.
Późniejsze przeliczenie powinno być jawną operacją z audytem. Nie wymaga to kopiowania
całego dokumentu do każdego wpisu.

### T-04. Import może usunąć ręcznie poprawiony wpis

Obecny [VatRegisterImporter](../../src/Server/Api/Endpoints/VatRegisterImporter.cs#L213)
usuwa wszystkie wpisy powiązane z zastępowanym ImportId. Samo pokazanie konfliktu nie
wystarczy, jeśli wpis wybrany do zachowania nadal należy do zbioru usuwanego.
Model nie ma także jawnej informacji o ręcznej zmianie wpisu.

**Zmiana do propozycji:** określić trwałą identyfikację ręcznej ingerencji oraz precyzyjny
zbiór zachowywanych i zastępowanych wpisów. Rozstrzygnięcie ma być ponownie zweryfikowane
w transakcji zapisu. Nie wolno zastosować decyzji z nieaktualnego podglądu po równoległej
edycji. Przy kilku częściach lub korektach jednego dokumentu konflikt trzeba rozpatrywać
bez zniszczenia odrębnych zdarzeń. Import ma respektować nową tabelę powiązań pozycji.

### T-05. Potrzebna ochrona tworzenia, nie tylko RowVersion istniejącego wpisu

RowVersion chroni zmianę istniejącego wiersza, ale nie zapobiega dwóm równoczesnym
„Do ewidencji” ani ponowieniu po utracie odpowiedzi. Unikalność pozycji i rodzaju
rejestru opisana jako kontrola w API nie zabezpiecza przed dwoma żądaniami wykonującymi
tę kontrolę jednocześnie.

**Zmiana do propozycji:** wykorzystać istniejące mechanizmy idempotencji i blokady zapisu
firmy albo odpowiednią ochronę bazową. Sprawdzać zgodność dokumentu pozycji z dokumentem
wpisu. Zapis wpisu, kwot, znaczników, przypisań i audytu ma być atomowy. Zmiana kwoty
lub znacznika musi zmieniać wersję agregatu wpisu; same tabele zależne jej nie zapewniają.
Operacja wycofania musi respektować powiązane zwiększenia i pozostawiać historię.

### T-06. Wersja JPK i słowniki potrzebują jednoznacznych granic

Obecny parser obsługuje warianty 2 i 3. Wersja (3) dotyczy okresów od lutego 2026 r.,
wersja (2) obejmuje także styczeń 2026 r. Nie wolno zastosować mapy JPK_V7(3) do każdego
starego wpisu tylko dlatego, że jest to bieżąca mapa firmy.
[MF — okresy obowiązywania struktur](https://www.gov.pl/web/kas/struktury-jpk).

Należy określić zakres pierwszego automatycznego naliczania i zachowanie importów starszych
wariantów. Dla mapy potrzebna jest walidacja dozwolonych pól i stron: pole kwotowe, znacznik
i pole „w tym” nie są zamienne. Brak mapy i OutsideJpk nie mogą oznaczać tego samego.

Migracja ma ponadto uwzględniać zastane kody kategorii: samo znalezienie takiego samego
Code nie potwierdza zgodności znaczenia. Nie nadpisywać map użytkownika ani nie dopisywać
reguły do przypadkowo zgodnej nazwy. Wskazane w §9 ryzyko nie ogranicza się zatem do
przypisania startowego rejestru.

### T-07. Architektura i ekran pasują, ale trzeba rozszerzyć obsługiwany obszar

Istnieją odpowiednie podstawy: kwoty jako kody JPK, znaczniki, dokument źródłowy, kontekst
jednej firmy, wersjonowanie, audyt oraz wspólne tabele Desktop. Ogólne
[DocumentDictionaries.All](../../src/SharedContracts/DocumentContracts.cs#L279) obsłuży
rozszerzenia po uzupełnieniu definicji, referencji i walidacji. Nie potrzeba nowego frameworka.

Przypadki użycia ewidencji powinny powstać w Application/Infrastructure, a endpointy
pozostać obsługą HTTP, zgodnie z ADR-046. Istniejący importer w Endpoints jest miejscem
do przyrostowego wydzielenia tej logiki przy zmianie obszaru.

Nowa lista wymaga zapytań serwerowych dla sortowania i filtrów. Sumy muszą obejmować
cały wynik filtrowania, nie tylko doczytaną porcję 100 wierszy. „Cały zakup” powinien
odróżniać podgląd wszystkich decyzji od podglądu pozycji eksportowanych. Zmiana rejestru
w komórce wymaga ustalenia, czy zachowuje kwoty, czy uruchamia jawne przeliczenie.

## 6. Elementy, które można zachować

- Oddzielne dane faktury i ewidencji oraz nienadpisywanie oryginału KSeF.
- Jeden fizyczny zbiór wpisów dla importów i ręcznej ewidencji, przy zachowaniu pochodzenia
  i poprawnym rozstrzyganiu konfliktów.
- Otwarte rejestry organizacyjne, z połączeniem do jednej ewidencji sprzedaży i zakupu.
- Miesiąc VAT niezależny od daty wystawienia; ręczny wybór okresu i podział dokumentu.
- Zapisywanie rzeczywistych kwot odliczenia i brak automatycznego przeliczania historii.
- Ręczne parametry proporcji oraz odłożenie automatyzacji korekt rocznych, OSS i VAT-12,
  o ile granice obsługi są jednoznaczne.
- Lista złych długów działająca bez rozrachunków, z decyzją użytkownika o zapłacie.
- Dotychczasowe prawa ViewDocuments/EditDocuments i osobne prawo do parametrów podatkowych.

Brak generatora i wysyłki nie dyskwalifikuje etapu ewidencji. Ogranicza jednak zakres
gotowości: nie jest to jeszcze kompletny scenariusz VAT/JPK z definicji SPECYFIKACJI §2.2.

## 7. Minimalne przypadki akceptacyjne po poprawieniu propozycji

Poniższe przypadki są zaleceniami dla przyszłego wdrożenia, a nie testami wykonanymi
w ramach tego przeglądu.

| Przypadek | Oczekiwany rezultat |
|---|---|
| Usługa art. 28b od podatnika VAT z UE i usługa od dostawcy z USA | Odpowiednio K_29/K_30 oraz K_27/K_28. |
| Import usług: podstawa 1 000 zł, polska stawka 23%, brak VAT na fakturze | 230 zł należnego; odliczenie według prawa i rejestru, również możliwość 0 zł. |
| WNT: VAT należny w jednym miesiącu, odliczenie później | Dwa niezależne okresy, bez przesunięcia zobowiązania wraz z odliczeniem. |
| Najem, zaliczka, WDT/WNT i metoda kasowa | Podpowiedź właściwa dla wybranego scenariusza albo jawny brak automatu. |
| Zakup 400 zł + 92 zł, odliczenie 50% | 46 zł odliczenia; dokument rozpatrzony w całości, nie fałszywie częściowy. |
| Ten sam zakup z dodatkową proporcją 60% | 27,60 zł odliczenia, zapamiętany rok i współczynnik. |
| Zakup przejazdu TAXI: 100 zł + 4 zł | Możliwość wykazania 4 zł do odliczenia; nie znika przez OutsideJpk sprzedawcy. |
| Faktura z wieloma datami i dwiema stawkami, VAT tylko w stopce | Stabilny podział i rozliczenie reszt osobno w każdej grupie. |
| Korekta StanPrzed 100 zł i stan po korekcie 80 zł | Skutek netto −20 zł, nie 180 zł; właściwy okres korekty. |
| Dwie części walutowe po 100 EUR, kursy 4,30 i 4,40 | 870 zł podstawy, zachowane źródła kursów. |
| Marża: nabycie 1 000 zł, sprzedaż 1 230 zł, stawka 23% | Podstawa 186,99 zł, VAT 43,01 zł; zapis pola 17-znakowego w SQL i dowód kalkulacji. |
| Ulga, potem dwie częściowe zapłaty | Zwiększenie ograniczone pozostałą kwotą korekty; właściwe terminy i oznaczenia KSeF. |
| Spóźniona ulga wierzyciela | Podpowiedź korekty okresu upływu 90. dnia, nie dowolnego bieżącego miesiąca. |
| Zwykłe ujęcie i korekta tej samej faktury w miesiącu | Nie są bezwarunkowo scalane w jeden wiersz JPK. |
| Zmiana dokumentu po przypisaniu pozycji do ewidencji, także z importu | Brak błędu FK i utraty przypisań; widoczna rozbieżność z ewidencją. |
| Dwa równoczesne wpisy / ponowienie tego samego żądania | Brak zdublowania podatku, audytu i przypisań. |
| Ponowny import po ręcznej zmianie | Wybór zachowania wpisu rzeczywiście chroni go przed usunięciem. |
| Zmiana konfiguracji rejestru 50% → 0% | Dawny wpis zachowuje kwoty i kwalifikację eksportu. |
| Zmiana łączenia, filtr ekranu i korekta pakietu JPK | Rozróżniona numeracja widoku i każdej rewizji pliku. |
| KSeF: 30 listopada 23:30 UTC | Data polska 1 grudnia; brak błędu miesiąca przez samo odcięcie czasu UTC. |

## 8. Źródła i granice weryfikacji

Źródłami prawnymi były przede wszystkim ustawa o VAT t.j. Dz.U. 2026 poz. 1263 oraz
rozporządzenie Dz.U. 2019 poz. 1988 z nowelizacjami, w tym
[Dz.U. 2025 poz. 1800](https://eli.gov.pl/api/acts/DU/2025/1800/text.pdf).
Sprawdzono również późniejsze ustawy
[Dz.U. 2026 poz. 1270](https://eli.gov.pl/api/acts/DU/2026/1270/text.pdf) i
[Dz.U. 2026 poz. 1446](https://eli.gov.pl/api/acts/DU/2026/1446/text.pdf), z uwzględnieniem
przepisów o wejściu w życie. Nie należy stosować przyszłych zmian od 2027 r. do wpisów 2026 r.

Materiały wykonawcze: bezpośrednio odczytane oficjalne XSD obu wariantów (3),
[broszura MF ze stycznia 2026 r.](https://www.podatki.gov.pl/media/wgbkrejs/broszura-jpk_vat-z-deklaracj%C4%85-od-1-lutego-2026-r.pdf),
[aktualne Q&A JPK_VAT z deklaracją](https://podatki.gov.pl/podatki-firmowe/jednolity-plik-kontrolny/jpk_vat-z-deklaracja/pytania-i-odpowiedzi),
[zestawienie oznaczeń KSeF, wersja 1.1](https://ksef.podatki.gov.pl/media/vvzfzmna/jpk_vat-z-deklaracja-stosowanie-znacznikow_v11.pdf)
oraz szczegółowe źródła podane przy uwagach. Materiały MF i interpretacje nie zastępują
ustawy; indywidualne rozstrzygnięcia nie potwierdzają automatycznie wszystkich stanów faktycznych.

Ocena techniczna obejmuje odczyt kodu i mapowania EF Core. Potwierdzono sumy przykładu
ADR: netto 118 114,04 zł i VAT 27 166,27 zł oraz obliczenia przykładów 50%, proporcji i marży.
Różnica między sumą podatku z poszczególnych pozycji a prostym iloczynem całego netto
i stawki sama w sobie nie jest podstawą odrzucenia faktury.

Nie uruchamiano kompilacji, testów aplikacji ani operacji SQL: nie zmieniano implementacji.
Przeszkody T-01 i T-02 wynikają bezpośrednio z kodu i deklarowanych typów; nie są raportem
z wykonanego testu integracyjnego. Następnym krokiem jest poprawienie propozycji ADR,
a następnie jej akceptacja i wdrożenie z przypadkami wzorcowymi dla uzgodnionego zakresu.
