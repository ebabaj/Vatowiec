# ADR-087 — Środki trwałe, wartości niematerialne i amortyzacja

Status: **PRZYJĘTY** 2026-12-19 przez właściciela („Akceptuję, ale robimy ewidencję wyposażenia. Nie różni się niczym od ewidencji śt po za
statusem środka”). **Wdrożony** 2026-12-19 — stan i odstępstwa w §15. Instrukcja: [środki trwałe](../srodki-trwale.md).  
Wymagania: AST-001 i część AST-002 (zapisy w księdze). Plik JPK_ST — etap 6, ale dane do niego zbieramy od razu. Etap 5 planu
[zastąpienia starego VATowca](../plan-zastapienia-starego-vatowca.md).  
Powiązane: [ADR-069](ADR-069-ewidencja-vat-z-dokumentow.md) (rejestr VAT, pola K_40/K_41), [ADR-080](ADR-080-import-danych-ze-starego-vatowca.md)
(import), [ADR-081](ADR-081-profil-podatkowy-okresy-i-skladki.md) (forma opodatkowania, zamknięte okresy),
[ADR-082](ADR-082-podatkowa-ksiega-przychodow-i-rozchodow.md) (księga), [ADR-083](ADR-083-szablony-wydrukow.md) (wydruki),
[ADR-085](ADR-085-ryczalt-od-przychodow-ewidencjonowanych.md) (ryczałt), [ADR-086](ADR-086-konfigurowalne-reguly-podatku-dochodowego.md)
(zestawy reguł).

## 1. W skrócie

1. Firma prowadzi **kartotekę środków trwałych** i wartości niematerialnych i prawnych (licencje, prawa autorskie itp.). Kartę można założyć
   z faktury zakupu albo ręcznie.
2. Program **liczy plan amortyzacji** każdego środka do końca: ile w którym miesiącu, ile z tego jest kosztem, ile zostało.
3. Raz w miesiącu (albo kwartale, albo roku) użytkownik zatwierdza **„Odpisy miesiąca”**. Powstaje jeden dokument z listą środków i jeden wpis
   w księdze. Program sam niczego nie księguje.
4. **Ryczałt:** ta sama kartoteka służy za wykaz środków trwałych. Odpisy są liczone, ale nie trafiają do kosztów.
5. Limity i stawki są **w tabelach, które administrator instalacji może zmienić** bez nowej wersji programu, tak jak reguły podatku.
6. **Wyposażenie jest w tej samej kartotece** i różni się tylko statusem (decyzja właściciela, §3.3).

## 2. Podstawa prawna (sprawdzona 2026-12-19)

„Ustawa” to ustawa o PIT, t.j. Dz.U. 2026 poz. 592, ze zmianami od 1.01.2027 z Dz.U. 2026 poz. 1585.

| Zagadnienie | Źródło |
| --- | --- |
| Co jest środkiem trwałym, a co wartością niematerialną | art. 22a, 22b |
| Czego się nie amortyzuje: grunty, budynki i lokale mieszkalne, dzieła sztuki; składniki nieużywane przy zawieszonej działalności | art. 22c |
| Do 10 000 zł: wprost w koszty, w miesiącu oddania do używania; wpis do ewidencji najpóźniej w miesiącu przekazania do używania | art. 22d |
| Do 10 000 zł, ale w ewidencji: odpisy zwykłe albo jednorazowo w miesiącu oddania lub następnym | art. 22f ust. 3 |
| Wartość początkowa, w tym VAT nieodliczony, transport, montaż, odsetki do dnia oddania; współwłasność według udziału | art. 22g |
| Ulepszenie: wydatki w roku ponad 10 000 zł i wzrost wartości użytkowej; odłączenie części — od następnego miesiąca | art. 22g ust. 17, 20, 21 |
| Odpisy od miesiąca po wprowadzeniu do ewidencji do miesiąca zrównania, likwidacji, zbycia albo niedoboru; sezonowe; ujawnione | art. 22h ust. 1 |
| Metodę wybiera się przed pierwszym odpisem i stosuje do końca; raty co miesiąc, co kwartał albo raz na koniec roku | art. 22h ust. 2 i 4 |
| Stawki z Wykazu; podwyższanie współczynnikiem 1,2 / 1,4 / 2,0; obniżanie | art. 22i ust. 1–6, załącznik nr 1 do ustawy |
| **Od 2027 r.** stawkę za dany rok można podwyższyć albo obniżyć najpóźniej do terminu złożenia zeznania za ten rok | art. 22i ust. 9 (Dz.U. 2026 poz. 1585) |
| Na ryczałcie nie można obniżać stawek ani stosować współczynnika postępu technicznego | art. 22i ust. 8 |
| Stawka indywidualna dla używanych i ulepszonych: 24/36/60 mies., środki transportu 30 mies., budynki 10 lat i wyjątki | art. 22j |
| Metoda degresywna (współczynnik do 2,0; 3,0 w gminach zagrożonych bezrobociem), nie dla samochodów osobowych | art. 22k ust. 1–3 |
| Jednorazowo do 50 000 euro rocznie: mały podatnik i rozpoczynający, grupy 3–8 bez samochodów osobowych, pomoc de minimis | art. 22k ust. 7–13 |
| Jednorazowo do 100 000 zł rocznie: środki fabrycznie nowe, grupy 3–6 i 8 | art. 22k ust. 14–21 |
| Wartości niematerialne: licencje na programy i prawa autorskie co najmniej 24 mies., prace rozwojowe 12, pozostałe 60 | art. 22m |
| Treść ewidencji; przy zmianie formy liczą się odpisy za okres ryczałtu; bez ewidencji odpis nie jest kosztem | art. 22n |
| Korekta odpisu: pomyłka — w okresie, którego dotyczy; inna przyczyna — w okresie otrzymania dokumentu korekty | art. 22 ust. 7c |
| Samochód osobowy: odpis ponad limit nie jest kosztem — 225 000 zł (elektryczny, wodorowy), 150 000 zł (CO₂ poniżej 50 g/km), 100 000 zł (pozostałe) | art. 23 ust. 1 pkt 4 |
| Samochód wpisany do ewidencji **przed 1.01.2026** zachowuje dawne limity (225 000 zł i 150 000 zł) | Dz.U. 2021 poz. 2269, art. 30 i art. 41 pkt 4 |
| Strata przy likwidacji: koszt w części niezamortyzowanej, z wyjątkami (zmiana rodzaju działalności, samochód bez dobrowolnego ubezpieczenia) | art. 23 ust. 1 pkt 5, 6, 48 |
| Dochód ze sprzedaży; samochód osobowy — tylko do limitu | art. 24 ust. 2–2b, art. 14 ust. 2 pkt 1 |
| Ryczałt: wykaz środków trwałych i jego treść | ustawa o ryczałcie (Dz.U. 2025 poz. 843) art. 15 ust. 1; rozporządzenie Dz.U. 2025 poz. 1294 § 8–10 |
| Ryczałt: sprzedaż ruchomego środka 3%, nieruchomości i praw 10% | ustawa o ryczałcie art. 12 ust. 1 pkt 7 lit. f i ust. 10 |
| Dowód do wpisu w księdze | rozporządzenie Dz.U. 2025 poz. 1299 § 6 ust. 3 pkt 3, § 8 ust. 2 |
| Symbole KŚT | rozporządzenie Dz.U. 2016 poz. 1864 |
| Plik JPK_ST(1): pola i terminy | broszura MF „JPK_ST (1)”, październik 2025; art. 24a ust. 1e ustawy, art. 15 ust. 12 ustawy o ryczałcie |

**Limit 50 000 euro w złotych** (kurs NBP z 1 października poprzedniego roku, zaokrąglenie do 1 000 zł): 2026 — **213 000 zł** (4,2586),
2027 — **219 000 zł** (4,3770).

Dwa ustalenia zmieniają dotychczasowy plan:

- **Odpis nie jest „dowodem wewnętrznym”.** Rozporządzenie ma zamkniętą listę spraw, które dokumentuje się dowodem wewnętrznym,
  i amortyzacji na niej nie ma. Podstawą wpisu będzie zestawienie odpisów z danymi zwykłego dowodu księgowego: numer, data, okres, treść,
  kwota, podpis.
- **JPK_ST jest pilny.** Firma składająca JPK_V7M przesyła ewidencję środków trwałych po raz pierwszy **za 2026 r., do 30 kwietnia 2027 r.**
  Pozostałe firmy (także JPK_V7K) — za 2027 r. Dlatego karta od początku ma wszystkie pola tego pliku (§9).
  **Nieaktualne od 16 grudnia 2026 r.:** za lata 2026–2028 JPK_ST nie składa się co roku (Dz.U. 2026 poz. 1695 i 1697),
  ale urząd może go zażądać ([ADR-088](ADR-088-pliki-jpk-pkpir-ewp-st.md) §2.1).

## 3. Dane

### 3.1. Baza firmy (schemat `asset`)

| Tabela | Zawartość |
| --- | --- |
| `asset.Assets` | karta: numer inwentarzowy, nazwa, status (środek trwały / wartość niematerialna / wyposażenie), symbol KŚT, daty nabycia, przyjęcia do używania i wprowadzenia do ewidencji, dokument zakupu (powiązany albo sam numer i rodzaj), numer dokumentu przyjęcia, miejsce używania, osoba odpowiedzialna, udział we współwłasności, uwagi |
| `asset.AssetValueItems` | z czego składa się wartość początkowa: cena, VAT nieodliczony, transport, montaż… każda pozycja z opcjonalnym dokumentem |
| `asset.AssetMethods` | metoda, stawka z Wykazu, współczynnik, stawka indywidualna, raty, limit kosztu samochodu, część przeznaczona na działalność — **obowiązujące od miesiąca** |
| `asset.AssetEvents` | zdarzenia po przyjęciu (§6); zdarzenia się nie nadpisuje |
| `asset.AssetWriteOffs` | odpisy zatwierdzone: miesiąc, kwota odpisu, z tego koszt i niekoszt, dokument, rodzaj (zwykły, jednorazowy, stan początkowy, korekta), kopia danych i reguł użytych do obliczenia |

Planu nie zapisujemy. Program liczy go za każdym razem z karty, zdarzeń i zatwierdzonych odpisów, więc nigdy się nie rozjedzie z danymi.
Zatwierdzony odpis jest niezmienny (wyzwalacz, jak w rozliczeniach z ADR-084); poprawia się go korektą albo wycofaniem (§5).

**Środek, który firma miała już wcześniej** — użytkownik wpisuje dotychczasowe odpisy w sumach rocznych (rodzaj „stan początkowy”). Program
liczy dalej od następnego miesiąca i nie wraca do księgi za dawne lata.

### 3.2. Baza systemowa — słowniki i limity

Dane publiczne, jednakowe dla wszystkich firm ([ADR-048](ADR-048-publiczne-dane-referencyjne-w-bazie-systemowej.md)):

| Dane | Skąd i kto zmienia |
| --- | --- |
| `ref.FixedAssetClasses` — pełna KŚT 2016 | program; tylko odczyt |
| `ref.DepreciationRates` — Wykaz stawek: symbol, stawka, opis, okres obowiązywania, źródło | program dostarcza; administrator instalacji dodaje własne wiersze, które mają pierwszeństwo |
| Limity i progi (10 000 zł, 50 000 euro w złotych, 100 000 zł, limity samochodów, współczynniki, najkrótsze okresy) | nowy rodzaj zestawu **„Środki trwałe”** w regułach podatkowych (ADR-086): okres, wersja, źródło, szkic i zatwierdzenie, historia |

Zestaw „Środki trwałe” ma same nazwane wartości, bez kroków obliczenia. Limity samochodów wybiera **miesiąc wprowadzenia do ewidencji**, pozostałe —
rok odpisu. Brak zestawu dla okresu wstrzymuje wynik; program nie bierze kwoty z innego roku. Zestawy programu obejmą samochody od 2019 r.
i limity jednorazowe od 2026 r.; dla starszych samochodów limit wpisuje się na karcie.

### 3.3. Wyposażenie

Decyzja właściciela 2026-12-19: wyposażenie ma **tę samą kartę, listę, zdarzenia i prawa** co środek trwały; różni je status.

- Wyposażenie nie ma metody, planu ani odpisów: zakup jest kosztem od razu. Nie wchodzi do „Odpisów miesiąca”, wykazu środków trwałych i JPK_ST.
- Lista ma filtr statusu; wydruk „Ewidencja wyposażenia” jest osobny, z tych samych danych.
- Status można zmienić, dopóki karta nie ma odpisów. Zmiana wyposażenia na środek trwały podaje miesiąc wprowadzenia do ewidencji i przypomina, że
  zakup ujęty już w kosztach trzeba najpierw skorygować (art. 22e ustawy, gdy używanie przekroczyło rok). Zmiana ma ślad w historii.
- Przy sprzedaży wyposażenia o wartości powyżej 1 500 zł przychód jest przychodem firmy (art. 14 ust. 2 pkt 1 lit. b), bez kosztu, bo zakup już nim był.

## 4. Jak program liczy

Liczy wyłącznie `DepreciationCalculator` (Core.Application, bez bazy danych), jeden dla planu, odpisów miesiąca, wydruków i JPK_ST.

1. Odpis miesięczny = wartość początkowa × stawka roczna ÷ 12, zaokrąglony do grosza. Ostatni odpis wyrównuje sumę co do grosza.
2. Pierwszy odpis — miesiąc po wprowadzeniu do ewidencji. Ostatni — miesiąc zamortyzowania, sprzedaży albo likwidacji.
3. Raty kwartalne i roczne obejmują tylko miesiące, w których środek był w ewidencji.

| Metoda | Zasada |
| --- | --- |
| **Liniowa** | stawka z Wykazu podpowiedziana z KŚT, w razie potrzeby obniżona albo podwyższona jednym współczynnikiem |
| **Indywidualna** | użytkownik podaje liczbę miesięcy; program sprawdza najkrótszy dozwolony okres |
| **Degresywna** | stawka × współczynnik od wartości netto na początek roku; gdy wychodzi mniej niż liniowo — od tego roku liniowo |
| **Jednorazowa** | do 10 000 zł, w limicie 50 000 euro albo w limicie 100 000 zł; reszta wartości od następnego roku liniowo albo degresywnie |
| **Wartości niematerialne** | stawka wynikająca z liczby miesięcy, nie krótszej niż minimum z ustawy, stała do końca |
| **Bez amortyzacji** | grunty i inne składniki z art. 22c — są w ewidencji, nie mają odpisów |

Program **nie zgaduje**, czy spełniono warunki zależne od faktów: używany, fabrycznie nowy, mały podatnik, praca na trzy zmiany, postęp techniczny,
emisja CO₂. Użytkownik zaznacza je na karcie. Przekroczenie granicy z ustawy program pokazuje jako ostrzeżenie; zapis jest możliwy po świadomym
potwierdzeniu, z wpisem w historii.

**Limit jednorazowy** jest wspólny dla całej firmy, także dla wspólników spółki cywilnej razem. Program sumuje odpisy roku i pokazuje, ile zostało.
Limit wykorzystany w innej firmie podatnika wpisuje użytkownik. O pomocy de minimis program tylko przypomina.

**Samochód osobowy ponad limit:** odpis liczy się od pełnej wartości, a do księgi trafia część = limit ÷ wartość początkowa. Obie kwoty są widoczne.

### 4.1. Przykłady wzorcowe (staną się testami)

| Przykład | Wynik |
| --- | --- |
| **Liniowa:** 36 000 zł, 20% | 600,00 zł miesięcznie przez 60 miesięcy |
| **Wyrównanie na końcu:** 13 050 zł, 14% | 85 odpisów po 152,25 zł i ostatni 108,75 zł |
| **Degresywna:** 48 000 zł, 20%, współczynnik 2,0, przyjęcie w marcu (9 miesięcy) | 14 400; 13 440; potem liniowo 9 600; 9 600; 960 zł |
| **Samochód 200 000 zł**, 20%, limit 100 000 zł | odpis 3 333,33 zł, w kosztach 1 666,67 zł |
| **Ulepszenie** o 15 000 zł po 24 miesiącach środka za 60 000 zł, 14% | odpis rośnie z 700 do 875 zł; 66 pełnych odpisów i ostatni 450 zł |

## 5. Odpisy miesiąca i księga

1. Użytkownik wybiera miesiąc i **„Odpisy miesiąca”**. Program pokazuje listę środków z kwotami, uwagami i pominięciami.
2. Po zatwierdzeniu powstaje **jeden dokument** „Zestawienie odpisów amortyzacyjnych za MM.RRRR” z pozycją na każdy środek. Rodzaj dokumentu
   i kategorię wybiera się w ustawieniach firmy; podpowiedź: „Polecenie księgowania” i nowa kategoria „Amortyzacja”.
3. Do księgi idzie **jeden wpis** w kolumnie „Pozostałe wydatki”, tylko z częścią będącą kosztem. Data wpisu — ostatni dzień miesiąca.
4. Dokument, wpis i odpisy zapisują się **razem albo wcale**, pod blokadą „Kpir”, przez istniejący `KpirEntryService`. Ponowienie nie tworzy
   drugiego kosztu.
5. Zamknięty okres PIT, brak formy opodatkowania i brak reguł wstrzymują zapis z wyjaśnieniem.
6. Pominięte miesiące tego samego roku program pokazuje na liście i pozwala zatwierdzić po kolei.

**Poprawki.** Dopóki okres jest otwarty i nie ma późniejszych odpisów, zestawienie można wycofać i zatwierdzić ponownie (ślad zostaje w historii).
Później różnicę zapisuje się korektą: pomyłkę — w okresie, którego dotyczy; inną przyczynę, np. fakturę korygującą — w okresie jej otrzymania.
Program pokazuje różnicę, a przyczynę wybiera użytkownik.

Dokumentu z odpisami nie zmienia się w formularzu dokumentu i nie da się go usunąć z listy dokumentów. Robi się to z ekranu środków trwałych.

**Zakup nie może trafić w koszty dwa razy.** Nowa kategoria „Zakup środka trwałego” nie ma kolumny księgi, więc faktura nie trafia do kosztów.
Gdy faktura powiązana z kartą ma już wpis w księdze, program pokazuje to przy zakładaniu karty i nie zatwierdza odpisów, dopóki
użytkownik tego nie rozstrzygnie. Rejestr VAT środków trwałych (K_40/K_41) podpowiada się na zakładce „Rejestr VAT”.

**Karta z faktury.** „Załóż środek trwały” przy pozycji dokumentu zakupu przenosi nazwę, daty, numer i wartość. VAT nieodliczony bierze z ewidencji
VAT tego dokumentu, tak jak dziś księga. Wartość do 10 000 zł — program pyta, czy ma to być koszt od razu, czy środek w ewidencji.

## 6. Zdarzenia

| Zdarzenie | Skutek |
| --- | --- |
| Ulepszenie | wyższa wartość początkowa; program sumuje wydatki roku i pokazuje próg 10 000 zł |
| Odłączenie / przyłączenie części | niższa / wyższa wartość według art. 22g ust. 20–21 |
| Zmiana stawki albo współczynnika | od miesiąca dozwolonego w art. 22i; od 2027 r. nie później niż do terminu zeznania |
| Zawieszenie działalności, sezon | odpisy wstrzymane na wskazane miesiące |
| Sprzedaż | ostatni odpis w miesiącu sprzedaży; niezamortyzowana część proponowana jako koszt; przychód z faktury sprzedaży |
| Likwidacja, kradzież, niedobór | jak wyżej, bez przychodu; użytkownik wybiera przyczynę, a wyjątki z art. 23 odejmują koszt |
| Przekazanie na cele prywatne, darowizna, aport | koniec odpisów, bez kosztu; przy przekazaniu przypomnienie, że sprzedaż w ciągu 6 lat nadal jest przychodem firmy |
| Cofnięcie zdarzenia | nowe zdarzenie odwracające; poprzednie zostaje w historii |

Niezamortyzowana część trafia do księgi tak jak odpisy: dokument i wpis w jednej operacji, po zatwierdzeniu. Przy sprzedaży samochodu program liczy
ją tylko do limitu, odejmując odpisy zaliczone do kosztów.

## 7. Ryczałt i zmiana formy

- W miesiącach ryczałtu odpisy zatwierdza się tak samo, ale **bez dokumentu i bez wpisu w księdze**, z oznaczeniem „nie w kosztach”.
- Po powrocie do księgi te odpisy **pomniejszają** to, co zostało do zamortyzowania (art. 22n ust. 5).
- Na ryczałcie program nie pozwala obniżyć stawki ani zmienić współczynnika postępu technicznego.
- Przy sprzedaży środka program podpowiada stawkę 3% albo 10%.
- Firma, która przeszła z księgi na ryczałt, prowadzi dalej tę samą kartotekę (§ 8 ust. 6 rozporządzenia).

## 8. Ekran, wydruki i prawa

**DOKUMENTY → „Środki trwałe”**, według wzorca ADR-079 (`WorkScreen`, `ConfigurableTable`, operacje po prawej):

- **lista środków:** numer, nazwa, KŚT, data przyjęcia, wartość, stawka, odpis miesiąca, umorzenie, wartość netto, stan; filtr „w używaniu / wszystkie”;
- **karta:** dane i wartość początkowa, zakładki „Plan amortyzacji”, „Zdarzenia”, „Dokumenty”, „Historia zmian”;
- **odpisy miesiąca:** lista do zatwierdzenia i zestawienia już zatwierdzone.

W komórkach edytuje się numer, nazwę, miejsce, osobę i uwagi. Pola wpływające na odpisy zmienia się na karcie; po pierwszym odpisie tylko
przez zdarzenie albo korektę.

**Wydruki** na szablonach ADR-083: ewidencja (wykaz) środków trwałych za rok, tabela amortyzacyjna środka, zestawienie odpisów miesiąca, dokument
przyjęcia (OT) i likwidacji (LT).

**Prawa:** bez nowego prawa — odczyt `ViewDocuments`, zmiany `EditDocuments`, jak w księdze. Każda zmiana ma wpis w historii.

## 9. Przygotowanie do JPK_ST

| Pola pliku (księga / wykaz ryczałtu) | Skąd |
| --- | --- |
| G_1 / F_1 — liczba porządkowa | jedna kolejność dla wydruku i pliku (`AssetOrder`) |
| G_2–G_4 / F_2–F_4 — daty nabycia i przyjęcia | karta |
| G_5, G_6 / F_5, F_6 — numer dokumentu przyjęcia, rodzaj dokumentu nabycia (S, D, N, W, F, I) | karta |
| G_7, G_8 / F_7, F_8 — nazwa, KŚT | karta |
| G_9 — metoda (D, L, J, I, X) | metoda; w wykazie ryczałtu tego pola nie ma |
| G_10, G_11 / F_9 — stawka podstawowa, stawka po korekcie | metoda; w wykazie tylko podstawowa |
| G_12, G_13, G_17 / F_10, F_11 — wartość początkowa, zaktualizowana, zmiana | wartość i zdarzenia |
| G_14–G_16 — odpisy roku, narastająco, zaktualizowane | odpisy zatwierdzone |
| G_18–G_21 / F_12–F_15 — data i przyczyna wykreślenia (S, X, K, D, N, I), dokument, numery KSeF | zdarzenie i faktura sprzedaży |
| G_22 / F_16 — reklasyfikacja | znacznik na karcie; broszura nie wyjaśnia, kiedy go używać |

Numery pól pochodzą z broszury MF; plik sprawdzi oficjalny XSD. Sam plik — etap 6, razem z JPK_PKPIR i JPK_EWP.

## 10. Czego nie robimy w tym etapie

1. **Korekty VAT** przy zmianie przeznaczenia (art. 90a–91 ustawy o VAT) — osobny ADR. Karta zapamięta VAT odliczony przy zakupie, żeby miał z czego
   skorzystać.
2. **Kartoteka pojazdów** (ADR-070 §3.6): przebieg, leasing operacyjny, 75% kosztów użytkowania — razem z tamtym ADR.
3. Leasing finansowy po stronie finansującego, tabor morski, wartość firmy, wniesienie całego przedsiębiorstwa, stawki obniżone dla budynków
   w regionach z wysokim bezrobociem (art. 22j ust. 7–13). Taki środek można wpisać ręcznie ze stawką indywidualną i potwierdzeniem.
4. Wpłata na poczet nowego środka trwałego (art. 22 ust. 1s) — użytkownik wpisuje, o ile pomniejsza limit 100 000 zł.
5. Amortyzacja bilansowa — pełna księgowość jest poza programem.

## 11. Import ze starego programu

`ST` → karta, `STZ` → ulepszenia, `STP` → odpisy (ADR-080, krok 5). Odpis powiązany z zaimportowanym dokumentem kosztu nie tworzy drugiego kosztu.
W bazach właściciela jest jeden środek w jednej firmie, w całości zamortyzowany w sierpniu 2026 r. (86 odpisów). Porównanie tych odpisów
z obliczeniami programu będzie testem zgodności. Kolumna metody jest tam pusta, więc znaczenia jej kodów nie da się sprawdzić na tych danych.

## 12. Kroki wdrożenia

1. Słowniki i reguły w bazie systemowej: KŚT, Wykaz stawek (przepisany z PDF i sprawdzony wiersz po wierszu), zestaw „Środki trwałe”.
2. `DepreciationCalculator` z przykładami z §4.1 i przykładami granicznymi dla każdej metody.
3. Baza firmy, API i karta środka, zakładanie z faktury.
4. „Odpisy miesiąca” z dokumentem i wpisem w księdze, ryczałt, zmiana formy.
5. Zdarzenia: ulepszenie, sprzedaż, likwidacja i pozostałe.
6. Ekran, wydruki, instrukcja, próba na danych starego programu.

Migracje tylko dodają tabele i pozycje słowników; istniejących kategorii użytkownika nie zmieniają. Testy: zamknięty okres, dwie osoby zatwierdzające ten
sam miesiąc, ponowienie operacji, brak reguł, brak praw.

**Do sprawdzenia przy wdrożeniu**, zanim powstanie kod danego przypadku:

- miesiąc, od którego ulepszenie zwiększa odpis (przyjęty: następny po ulepszeniu), i ulepszenie w trakcie roku przy metodzie degresywnej —
  w sprawdzonych przepisach nie ma tego wprost, trzeba poszukać interpretacji KIS;
- koszt niezamortyzowanej części przy przekazaniu prywatnym, darowiźnie i aporcie (przyjęte: brak kosztu).

## 13. Przyjęte domyślnie

Obowiązuje, jeśli właściciel nie zdecyduje inaczej:

1. Jeden dokument odpisów na miesiąc dla wszystkich środków, nie osobny dla każdego.
2. Raty miesięczne dla nowej karty; kwartalne i roczne do wyboru na karcie.
3. Odpisy zatwierdza użytkownik; program przypomina o niezatwierdzonych, ale nie księguje sam.
4. Numer inwentarzowy podpowiada program (kolejny numer), użytkownik może go zmienić; numer jest unikalny w firmie.
5. Na ryczałcie odpisy także się zatwierdza, choć nie są kosztem — żeby powrót do księgi nie wymagał odtwarzania.

## 14. Decyzje właściciela (2026-12-19)

1. **Ewidencję wyposażenia robimy** — w tej samej kartotece, różni ją tylko status (§3.3). Przepisy o księdze z 2019 i 2025 r. jej nie wymagają.
2. Po tym etapie — pliki JPK_PKPIR, JPK_EWP i JPK_ST, import historii potem (pierwszy termin dla składających JPK_V7M: 30 kwietnia 2027 r.).

## 15. Stan wdrożenia (2026-12-19)

Kroki 1–6 z §12 są wdrożone, z jednym wyjątkiem: samego importu ze starego programu nie ma (osobny etap, ADR-080).

| Krok | Gdzie |
| --- | --- |
| Słowniki i limity | `FixedAssetClasses`, `AssetRules` (SharedContracts); zestawy „Środki trwałe” 2019–2025, 2026, 2027 |
| Obliczenia | `DepreciationCalculator` (kwoty), `AssetCard` (karta, plan, zdarzenia, propozycja), `AssetOrder` (kolejność) — Core.Application |
| Zapis i API | `AssetService` pod blokadą „Kpir”; migracja firmy `AssetsAdr087`; `…/assets` |
| Ekran | `AssetsViewModel`, `AssetEditor`, `AssetsView`; operacje w `MainViewModel.Assets.cs` |
| Wydruki | `AssetPrintService` i siedem rodzajów `asset-*` (ewidencja, wyposażenie, odpisy roku, plan, zestawienie miesiąca, OT, LT) |

**Porównanie ze starym programem.** Jedyny środek z baz właściciela (13 050 zł, 14%, przyjęty w czerwcu 2019 r.) ma w nowym programie te same 86 odpisów:
od lipca 2019 do sierpnia 2026 r., 85 po 152,25 zł i ostatni 108,75 zł. Sprawdza to test `Linear_MatchesWriteOffsOfOldProgram`. To jedyne takie
porównanie; metod innych niż liniowa nie było z czym porównać, sprawdzają je przykłady z §4.1 i testy graniczne.

**Różnice wobec projektu:**

1. KŚT jest w plikach programu, a wykaz stawek w zestawie reguł — nie w tabelach `ref.*` bazy systemowej. Stawki nadal zmienia administrator instalacji.
2. Rodzaj dokumentu i kategorię wybiera się przy zatwierdzaniu odpisów, nie w ustawieniach firmy. Program podpowiada je z poprzedniego zestawienia,
   a przy pierwszym — „Polecenie księgowania” i „Amortyzacja”.
3. Limitu odpisów jednorazowych wykorzystanego w innej firmie program nie zna. Użytkownik wpisuje niższą kwotę jednorazową.
4. Karta ma zakładki: Dane, Składniki wartości, Zasady odpisów, Dotychczasowe odpisy, Plan odpisów, Zdarzenia, Zapisane odpisy. Zakładki „Historia zmian” nie ma;
   zmiany są zapisywane w `audit.DocumentChanges`.
5. Daty przyjęcia program nie przenosi z faktury — podaje ją użytkownik.
6. Numer zestawienia: `AM/MM/RRRR`, kolejne w tym samym miesiącu z dopiskiem `/n`; korekta: `AM-K/…`.
7. Niezamortyzowana część jest osobnym wierszem zestawienia tego samego miesiąca, nie osobnym dokumentem.
8. Koszt samochodu ponad limit liczy się narastająco, więc suma kosztów równa się limitowi co do grosza.
9. Zestawienie wycofuje się tylko od ostatniego i w otwartym okresie. Korektę zapisuje się dopiero, gdy nie ma niezatwierdzonych miesięcy do jej okresu.
   Korekta nie jest ratą: zapisana w środku kwartału albo roku nie zmniejsza następnej raty kwartalnej lub rocznej (poprawka 2026-12-24).

**Nadal niepotwierdzone** (§12 „Do sprawdzenia”). Program stosuje przyjęte zasady, ale nie znaleźliśmy dla nich przepisu ani interpretacji KIS:

- wyższy odpis po ulepszeniu od następnego miesiąca i ulepszenie w trakcie roku przy metodzie degresywnej;
- brak kosztu niezamortyzowanej części przy przekazaniu na cele prywatne, darowiźnie i aporcie.
