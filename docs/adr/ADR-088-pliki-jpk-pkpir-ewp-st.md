# ADR-088 — Pliki JPK_PKPIR, JPK_EWP i JPK_ST

Status: **PRZYJĘTY** 2026-12-19 przez właściciela („Akceptuję, wdrażaj ADR-088, rób commity i pushe”).
**Wdrożony** 2026-12-19, oprócz próby na bramce TEST — stan i odstępstwa w §13. Instrukcja: [pliki JPK](../pliki-jpk-ksiega-ryczalt-srodki.md).  
Wymagania: VAT-007, część AST-002. Etap 6 planu [zastąpienia starego VATowca](../plan-zastapienia-starego-vatowca.md).  
Powiązane: [ADR-072](ADR-072-rejestr-wytworzonych-deklaracji.md) (tabela deklaracji), [ADR-073](ADR-073-magazyn-plikow-firmy.md) (baza plików),
[ADR-074](ADR-074-status-i-upo-z-bramki-jpk.md) (status i UPO), [ADR-075](ADR-075-generator-jpk-v7.md) (wzór generatora),
[ADR-076](ADR-076-wysylka-jpk-przez-bramke-mf.md) (wysyłka), [ADR-082](ADR-082-podatkowa-ksiega-przychodow-i-rozchodow.md) (księga),
[ADR-085](ADR-085-ryczalt-od-przychodow-ewidencjonowanych.md) (ewidencja przychodów), [ADR-087](ADR-087-srodki-trwale-i-amortyzacja.md) (środki trwałe).

## 1. W skrócie

1. Program wytwarza trzy pliki: **JPK_PKPIR** (księga), **JPK_EWP** (ewidencja przychodów na ryczałcie) i **JPK_ST** (środki trwałe). Sprawdza je oficjalnym
   schematem MF, zapisuje i na polecenie użytkownika wysyła.
2. Każdy plik ma dwa tryby: **roczny** (obowiązkowe złożenie) i **na żądanie urzędu** — w dowolnej chwili, za dowolny okres, którego dotyczy wezwanie.
3. Pierwszy roczny termin: **30 kwietnia 2027 r. za 2026 r.** dla firm z JPK_V7M. Firmy z JPK_V7K i bez JPK_V7 — pierwszy raz za 2027 r.
4. **JPK_ST za lata 2026–2028 nie składa się co roku, ale urząd może go zażądać** (§2.1). Dlatego robimy go teraz.
5. Urząd może pytać o lata wcześniejsze, a te mają starsze wzory plików. Program obsłuży także je (§7).
6. Program nie uzupełnia braków sam. Przed wytworzeniem pokazuje listę wpisów do poprawienia i otwiera wskazany wpis.

## 2. Podstawa prawna (sprawdzona 2026-12-19)

| Zagadnienie | Źródło |
| --- | --- |
| Księga prowadzona w programie i przesyłana po roku, do terminu złożenia zeznania | ustawa o PIT (t.j. Dz.U. 2026 poz. 592) art. 24a ust. 1e, w brzmieniu z Dz.U. 2026 poz. 779 |
| Ewidencja przychodów na ryczałcie — tak samo, termin z art. 21 ust. 2 pkt 2 | ustawa o ryczałcie (Dz.U. 2025 poz. 843) art. 15 |
| Termin 31 lipca dotyczy tylko ksiąg rachunkowych, nie księgi podatkowej ani ryczałtu | art. 24a ust. 1e pkt 2; odpowiedź MF nr 151 |
| Pierwszy rok: 2026 dla składających JPK_V7M, 2027 dla pozostałych | Dz.U. 2021 poz. 2105 art. 66 ze zmianami; broszury MF z października 2025; odpowiedzi MF nr 10 i 116 |
| Obowiązek ocenia się w dniu założenia ksiąg (1 stycznia albo początek działalności) | odpowiedź MF nr 134 |
| **Bez JPK_ST za lata 2026–2028** — podatek według skali i liniowy | **Dz.U. 2026 poz. 1695**, § 1 pkt 2 |
| **Bez JPK_ST za lata 2026–2028** — ryczałt | **Dz.U. 2026 poz. 1697**, § 1 |
| Spółka cywilna: jeden plik do urzędu właściwego dla miejsca działalności spółki | ustawa o PIT art. 24a ust. 1f; ustawa o ryczałcie art. 15 ust. 13 |
| Pełnomocnictwo UPL-1 wystarcza do podpisania | ustawa o PIT art. 24a ust. 1g; ustawa o ryczałcie art. 15 ust. 13a |
| Wzór i objaśnienia księgi, w tym ustalenie dochodu roku | rozporządzenie Dz.U. 2025 poz. 1299, załącznik |
| Wzór ewidencji przychodów | rozporządzenie Dz.U. 2025 poz. 1294 |
| Pliku rocznego nie wolno dzielić na okresy | odpowiedź MF nr 118 |
| Sposób podpisu, osobny typ dokumentu dla plików na żądanie (`JPKAH`) | specyfikacja bramki JPK 5.8.0, rozdz. 1.3 i 1.4 |
| **Żądanie urzędu:** całość albo część ksiąg prowadzonych w programie, za wskazany okres, w postaci JPK | Ordynacja podatkowa (t.j. Dz.U. 2026 poz. 622) art. 193a § 1 |
| Do ksiąg podatkowych należą też ewidencje, które podatnik musi prowadzić | Ordynacja podatkowa art. 3 pkt 4 |
| Plik na żądanie: wysyłka przez bramkę albo nośnik danych; podpis kwalifikowany, zaufany albo dane podatnika | rozporządzenie t.j. Dz.U. 2025 poz. 461, § 2–3 |
| Plik na żądanie nie podlega korekcie | strona MF „JPK na żądanie” |

Nie znaleźliśmy odroczenia JPK_PKPIR ani JPK_EWP.

### 2.1. JPK_ST mimo zwolnienia

Zwolnienie na lata 2026–2028 obejmuje dwie rzeczy: obowiązek prowadzenia ewidencji w programie i coroczne przesyłanie. Samą ewidencję nadal trzeba
prowadzić. Firma, która i tak prowadzi ją w Vatowcu, ma ewidencję w programie komputerowym, a wtedy urząd może zażądać jej w postaci JPK (art. 193a § 1).
Broszura JPK_ST przewiduje do tego osobny cel złożenia „0 — na żądanie”.

### 2.2. Schematy od 2026 r.

Źródło: gov.pl, „Struktury JPK w podatkach dochodowych”.

| Plik | Przestrzeń nazw | SHA-256 |
| --- | --- | --- |
| JPK_PKPIR(3) 1-0 | `http://jpk.mf.gov.pl/wzor/2024/10/30/10302/` | `a09c8f5f0812fa78fb103366d77fd8e31b45e9f9cfdb0bdb33a3950e578a4498` |
| JPK_EWP(4) 1-0 | `http://jpk.mf.gov.pl/wzor/2024/10/30/10301/` | `0061478a2af63894bf2ea6293eaf6ebd3da18a26ab43076899a20d3c3f32a79b` |
| JPK_ST(1) 1-2 | `http://jpk.mf.gov.pl/wzor/2024/11/26/11262/` | `e2f063617fb2c4ec5e477be992f9818a7f270939cb8d35915157d0a15f6fbe0d` |

Te i starsze schematy (§7) będą wbudowane w program. Schematy typów dla trzech powyższych już w nim są; dla starszych trzeba je dodać.

## 3. Dwa tryby

| | Roczny | Na żądanie urzędu |
| --- | --- | --- |
| Okres | cały zakończony rok (albo miesiące danej formy opodatkowania) | dowolny „od–do” w jednym roku, także trwającym; wielu lat dotyczy kilka plików |
| Cel w pliku | 1 — pierwszy raz, 2 — korekta | 0 — na żądanie |
| Korekta | cały plik od nowa, z odsyłaczem do poprzedniego | nie ma; można wytworzyć nowy plik |
| Typ w bramce | `JPK` | `JPKAH` |
| Przekazanie | bramka MF | bramka MF albo nośnik (plik jest na dysku) |
| JPK_ST | od 2029 r.; wcześniej program tego trybu nie oferuje | od razu |

- Formę opodatkowania bierzemy z Ustawień firmy → Podatki. Skala i podatek liniowy — JPK_PKPIR, ryczałt — JPK_EWP. Zmiana formy w ciągu roku daje dwa pliki,
  każdy za swoje miesiące. Wpis w miesiącu o innej formie wstrzymuje plik.
- W trybie rocznym „data od” to początek roku. Gdy firma zaczęła działalność później, poprawia ją użytkownik.
- W trybie na żądanie użytkownik wpisuje okres z wezwania i może podać znak sprawy. Znak zostaje w tabeli deklaracji, a do pliku nie trafia, bo schemat nie ma
  na niego pola.
- Czy firma ma obowiązek roczny, **decyduje użytkownik**. Program zna tylko dzisiejsze ustawienie JPK_V7M/V7K, a liczy się stan z dnia założenia ksiąg.
  Przypomina więc o tej zasadzie i terminie, ale niczego nie blokuje.

## 4. JPK_PKPIR — skąd biorą się dane

| Pola | Skąd |
| --- | --- |
| `Naglowek`: cel, okres, urząd | §3; urząd PIT/CIT z Ustawień firmy |
| `Podmiot1`: NIP, nazwa albo imię, nazwisko i data urodzenia, e-mail, telefon | jak w JPK_V7 (kontrahent 0, kontakty „Właściciel” i „Dla JPK”); spółka — osoba niefizyczna |
| `Kasowy_PIT` | zaznacza użytkownik w oknie pliku; podpowiedź z poprzedniego pliku |
| `P_1`, `P_2` — spis z natury na początek i koniec roku | spisy z programu (`KpirInventoryRules`) |
| `P_3`, `P_4` — koszty i dochód roku | obliczenie według pkt 22 objaśnień (§4.1) |
| `P_5A`, `P_5B` — spisy w ciągu roku | pozostałe spisy roku |
| `K_1` — Lp. | `KpirOrder`, ta sama co na wydruku; plik za część roku zachowuje numery z księgi |
| `K_2`, `K_3A`, `K_3B` — data, numer dowodu, numer KSeF | wpis księgi |
| `K_4A`, `K_4B` — kraj i numer podatkowy | wpis księgi (§4.2) |
| `K_5A`, `K_5B` — nazwa i adres | wpis księgi (§4.3) |
| `K_6` — opis | wpis księgi |
| `K_7`–`K_14` — kwoty, `K_9` i `K_14` jako sumy | wpis księgi |
| `K_15`, `K_16A` i `K_16B`, `K_17` — kolumna wolna, badania i rozwój, uwagi | wpis księgi; opis i kwota B+R zawsze razem |
| `LiczbaWierszy`, `SumaPrzychodow` | liczone z wierszy pliku |

Pól `Rolnik_PIT`, `K_9A`, `K_14A` i `SumaPrzychodow2` broszura MF każe nie wypełniać.

### 4.1. Dochód roku

Koszty = spis na początek + zakup towarów + koszty uboczne − spis na koniec + pozostałe wydatki razem − wynagrodzenia w naturze ujęte już w innych
kolumnach. Dochód = przychód − koszty (może być ujemny).

- Wynagrodzeń w naturze program nie zna, więc kwotę wpisuje użytkownik (zwykle 0).
- Brak spisu na początek albo koniec roku wstrzymuje plik. Użytkownik dodaje spis albo potwierdza „towarów i materiałów nie było — 0,00”.
- Przykład z rozporządzenia (przychód 455 600,75, koszty 385 265,01, dochód 70 335,74) będzie testem wzorcowym.
- **Część roku (tylko na żądanie).** Te cztery pola są obowiązkowe, choć opisują rok podatkowy, a MF nie wyjaśnia, co wtedy wpisać. Program policzy kwoty od
  początku roku do końca okresu: ze spisem na ten dzień, a gdy go nie ma, z kwotą, którą użytkownik wpisze i potwierdzi. Kwot niczym nie zastępuje po cichu.
- Dochód roku liczy się tylko z miesięcy, w których firma prowadziła księgę. Wpisy z miesięcy innej formy (np. ryczałtu) do niego nie
  wchodzą, a program je wymienia (2026-12-24).
- Spis z pozycją bez ceny albo ilości nie wstrzymuje pliku — pozycja liczy się jako 0 zł, a program ostrzega (decyzja właściciela 2026-12-24).
- Obok program pokaże dochód z zapisanych zaliczek. Różnica jest informacją, bo zaliczki obejmują też korekty spoza księgi.

### 4.2. Kraj i numer kontrahenta

MF wymaga kodu kraju także przy kontrahencie z Polski („PL”), a dla kontrahenta z UE — kodu kraju i pełnego numeru z prefiksem (odpowiedzi nr 152 i 153).
Wpis księgi ma dziś sam numer. Dochodzi więc kolumna z krajem:

- nowe wpisy — kraj z karty kontrahenta, kod w postaci z wykazu MF (Grecja to `GR`, choć jej numer VAT zaczyna się od `EL`);
- dotychczasowe wpisy — program uzupełni kraj tylko wtedy, gdy numer we wpisie jest dokładnie taki, jaki wynika z dokumentu. Resztę wskaże na liście
  do uzupełnienia.

### 4.3. Wpisy bez nazwy i adresu

Tu przepisy i schemat się rozchodzą. Objaśnienia księgi pozwalają pominąć nazwę i adres, gdy jest numer podatkowy, i każą zostawić te kolumny puste
m.in. przy raportach fiskalnych. Schemat wymaga co najmniej jednego znaku w obu polach. W broszurze i odpowiedziach MF nie znaleźliśmy wyjaśnienia.

- Jest numer podatkowy, a brakuje nazwy albo adresu — wpis trafia na listę do uzupełnienia, z podpowiedzią z karty kontrahenta na dzień dokumentu.
- Kontrahenta nie ma z natury rzeczy (raport fiskalny, lista płac, ZUS, odpisy) — w pliku będzie słowo **„brak”**. Podgląd poda liczbę takich wpisów,
  a użytkownik ją potwierdzi. Księgi to nie zmienia.

To nasze rozwiązanie, nie wskazówka MF. Przed pierwszą prawdziwą wysyłką warto zadać pytanie Krajowej Informacji Skarbowej.

## 5. JPK_EWP — skąd biorą się dane

| Pola | Skąd |
| --- | --- |
| Nagłówek, podatnik, `Kasowy_PIT` | jak w §4 |
| `K_1` — Lp. | `RevenueOrder` |
| `K_2`, `K_3` — data wpisu, data przychodu | wpis ewidencji |
| `K_4`, `K_5` — numer dowodu, numer KSeF | wpis ewidencji |
| `K_6`, `K_7` — kraj i numer podatkowy | jak w §4.2; bez nazwy i adresu, których ten plik nie ma |
| `K_8`, `K_9` — kwota i stawka | kwoty wpisu według stawek |
| `K_10` — uwagi | wpis ewidencji |
| `LiczbaWierszy`, `SumaPrzychodow` | liczone z wierszy pliku |

- Wpis z kilkoma stawkami daje kilka wierszy z tą samą Lp. i tymi samymi danymi (odpowiedź MF nr 144).
- Schemat zna tylko stawki 17, 15, 14, 12,5, 12, 10, 8,5, 5,5 i 3%. Wpis z inną stawką wstrzymuje plik.
- Najem prywatny właścicieli nie jest częścią ewidencji firmy i do pliku nie wchodzi. Program o tym przypomni.

## 6. JPK_ST — skąd biorą się dane

Ewidencja przy księdze idzie w części `PKPIR` (pola G), wykaz przy ryczałcie w części `EWP` (pola F).

| Pola (księga / ryczałt) | Skąd |
| --- | --- |
| Nagłówek, podatnik, `ZnacznikST` (2 / 1) | jak w §4; znacznik z formy opodatkowania |
| G_1 / F_1 — Lp. | `AssetOrder` |
| G_2 albo G_3 / F_2 albo F_3 — data nabycia środka trwałego albo wartości niematerialnej | karta |
| G_4–G_6 / F_4–F_6 — data przyjęcia, dokument przyjęcia, rodzaj dokumentu nabycia | karta |
| G_7, G_8 / F_7, F_8 — nazwa, KŚT | karta |
| G_9 — metoda (D, L, J, I albo X — bez amortyzacji) | metoda z karty; ryczałt nie ma tego pola |
| G_10 / F_9 — stawka podstawowa | wykaz stawek; gdy odpisano całość jednorazowo — 0 |
| G_11 — stawka po korekcie | tylko gdy różni się od podstawowej |
| G_12, G_13, G_17 / F_10, F_11 — wartość początkowa, zaktualizowana, zmiana | karta i zdarzenia do końca okresu |
| G_14, G_15 — odpisy roku i narastająco | odpisy zatwierdzone do końca okresu, razem z częścią, która nie jest kosztem |
| G_16 — odpisy zaktualizowane | tylko po korekcie odpisów |
| G_18–G_21 / F_12–F_15 — wykreślenie: data, przyczyna, dokument, numery KSeF | zdarzenie i faktura sprzedaży |
| G_22 / F_16 — reklasyfikacja | znacznik na karcie |

- W pliku są wszystkie środki z ewidencji w danym okresie, także w całości zamortyzowane. Nie ma tych wykreślonych w latach wcześniejszych
  ani przyjętych po końcu okresu. **Wyposażenia nie ma w pliku nigdy.**
- Schemat dopuszcza ewidencję pustą, więc taki plik też da się wytworzyć.
- Brak daty nabycia, daty przyjęcia, rodzaju dokumentu albo dokumentu wykreślenia wstrzymuje plik. Brak numeru dokumentu przyjęcia tylko przypomina, jeżeli środek wpisano
  do ewidencji przed 2026 r., bo przepisy pozwalają go wtedy pominąć (Dz.U. 2025 poz. 1311 § 5, poz. 1294 § 10).
- Niezatwierdzone odpisy z okresu wstrzymują plik. Inaczej pokazałby za niską amortyzację.
- **Podpis:** tylko kwalifikowany albo zaufany. Specyfikacja bramki nie dopuszcza dla JPK_ST danych autoryzujących (kwoty przychodu), więc program nie pokaże
  tego wyboru.

## 7. Lata przed 2026 r. — tylko na żądanie

Wzory z §2 obowiązują od 1 stycznia 2026 r. Za wcześniejsze okresy stosuje się poprzednie, które bramka nadal przyjmuje:

| Okres | Księga | Ewidencja przychodów | Środki trwałe |
| --- | --- | --- | --- |
| do 2020 | JPK_PKPIR(2) | JPK_EWP(1) | brak struktury |
| 2021 | JPK_PKPIR(2) | JPK_EWP(2) | brak struktury |
| 2022–2025 | JPK_PKPIR(2) | JPK_EWP(3) | ryczałt: wykaz w pliku JPK_EWP(3); księga: brak struktury |

- Podział lat dla ryczałtu podaje broszura JPK_EWP(3), a JPK_PKPIR(2) obowiązuje od 2017 r. Tam, gdzie struktury nie ma, zostaje wydruk ewidencji.
- W tych wzorach cel złożenia ma zawsze wartość 1, a nie 0. Tak każą schematy i MF.
- Starsze wzory wymagają adresu firmy, a w księdze także nazwy i adresu kontrahenta. Nie mają numeru KSeF ani kraju kontrahenta.
- Danymi autoryzującymi można podpisać JPK_PKPIR(2) i JPK_EWP(3). JPK_EWP(1) i (2) wymagają podpisu kwalifikowanego albo zaufanego.
- Pliki będą tak dobre jak dane w programie: dla lat prowadzonych w starym VATowcu dopiero po imporcie historii.

## 8. Wytworzenie, korekta, wysyłka

**Ekran:** RAPORTY → „Pliki JPK: księga, ryczałt, środki trwałe”. Rodzaj pliku, tryb (roczny albo na żądanie urzędu), okres, podsumowanie i tabela uwag;
działania w kolumnie po prawej: „Wytwórz plik”, „Otwórz wpis” (albo kartę środka), „Deklaracje”, „Zamknij”.

**Co wstrzymuje plik:**

- brak NIP, urzędu, formy opodatkowania albo danych właściciela;
- brak numeru dowodu, opisu, kraju przy numerze podatkowym, nazwy lub adresu kontrahenta z numerem (dwa ostatnie — tylko księga);
- brak spisu bez potwierdzenia zera, stawka spoza schematu, numer KSeF w złej postaci;
- **okres bez żadnego wpisu** w księdze albo ewidencji przychodów — schemat wymaga co najmniej jednego wiersza, więc takiego pliku nie da się złożyć.
  Program to wyjaśni; co zrobić dalej, trzeba ustalić z urzędem;
- dla środków trwałych — braki z §6.

**Co tylko przypomina:** niezamknięte miesiące, dokumenty jeszcze nieujęte, niezapisana zaliczka za grudzień, teksty dłuższe niż
256 znaków (w pliku skrócone, w księdze całe).

**Zapis:** plik trafia do tabeli deklaracji, bazy plików i `Dokumenty\[Firma]\Raporty\JPK`, tak jak JPK_V7. W tabeli widać okres i dopisek „na żądanie”.
Można też dopisać plik i UPO wytworzone poza Vatowcem. Niewysłany plik można zastąpić.

**Korekta** (tylko tryb roczny) to cały plik od nowa z celem 2 i odsyłaczem do poprzedniego. Program porówna ją z ostatnim złożonym plikiem: wiersze dodane, usunięte
i zmienione. Bez różnic korekty nie wytworzy.

**Wysyłka** działa przez istniejącą bramkę, z prawem „Wysyłka deklaracji”: dane autoryzujące tylko dla osoby fizycznej i plików, które je dopuszczają,
podpis dla każdego. Spółka cywilna podpisuje. Plik na żądanie idzie z typem `JPKAH`. Nie wolno przekazać go pocztą elektroniczną; program przypomni o tym
przy wyborze nośnika. Status i UPO pobiera usługa Operations, jak dziś.

**Podgląd do czytania:** JpkViewer zna tylko JPK_V7. W tym etapie wystarczą istniejące wydruki księgi, ewidencji przychodów i środków trwałych oraz nowy, jednostronicowy
wydruk „Podsumowanie pliku JPK” na szablonie (ADR-083). Rozbudowa JpkViewera — osobno, w jego repozytorium.

## 9. Budowa programu, kroki i testy

- `JpkLedgerSchema` (walidacja) i generatory `JpkKpirWriter`, `JpkRevenueWriter`, `JpkAssetWriter` w Core.Application, bez bazy danych. Wersję wzoru wybiera jedno
  miejsce według okresu. Wspólne z JPK_V7: dane podatnika, styl XML i odczyt schematów — wydzielone, nie skopiowane.
- `KpirYearIncome` — jedyne miejsce obliczenia z §4.1. Wartości środków trwałych podają `AssetCard` i `DepreciationCalculator`.
- `JpkLedgerFileService` w Core.Infrastructure: podgląd i wytworzenie. Zapis przez `DeclarationService`, z kluczem operacji i blokadą „Kpir” na czas odczytu.
  Podgląd daje odcisk danych; jeśli księga zmieniła się przed wytworzeniem, program prosi o ponowne obejrzenie.
- `JpkDeclarationReader` rozpozna nowe pliki (dziś zna tylko JPK_V7).
- `JpkPackageBuilder` ma dziś na stałe typ `JPK`; dojdzie `JPKAH`. Schemat metadanych w programie już go dopuszcza.
- Migracja bazy firmy: `CounterpartyCountryCode` we wpisach księgi i ewidencji przychodów (uzupełniona według §4.2), w tabeli deklaracji data początku i końca
  okresu oraz znak sprawy, przy wysyłce typ dokumentu.
- Bez nowych praw: podgląd `ViewDocuments`, wytworzenie `EditDocuments`, wysyłka `SubmitDeclarations`.

**Kroki:**

1. Schematy, generatory trzech plików na 2026 r. i `KpirYearIncome` z testami.
2. Kraj kontrahenta we wpisach: migracja, wpisywanie, wydruki bez zmian.
3. Podgląd, lista uwag, wytworzenie w obu trybach, korekta, tabela deklaracji, typ `JPKAH`.
4. Ekran, wydruk podsumowania, instrukcja użytkownika.
5. Wzory sprzed 2026 r. (§7).
6. Próba wysyłki na bramce TEST — wykonuje właściciel.

**Testy:** zgodność ze schematem każdego przypadku z §4–§7, przykład z rozporządzenia, kilka stawek w jednym wpisie, zmiana formy w ciągu roku, część roku na żądanie,
okres na przełomie lat (odmowa), okres bez wpisów, pusta ewidencja środków, środek zamortyzowany i wykreślony, braki danych, korekta bez różnic, dwie osoby naraz,
ponowienie operacji, brak praw. Dane wyłącznie fikcyjne, bramka tylko jako atrapa.

## 10. Czego nie robimy i co jest niepewne

**Nie robimy:** ksiąg rachunkowych (JPK_KR, JPK_KR_PD), pozostałych plików na żądanie (faktury, wyciągi bankowe, magazyn), zeznań PIT.

**Niepotwierdzone w źródłach:**

1. Wpisy bez kontrahenta — słowo „brak” (§4.3).
2. `LiczbaWierszy` w JPK_EWP przy kilku stawkach: przyjmujemy liczbę wierszy pliku, nie wpisów. Bramka TEST nie musi tego wykryć.
3. Rok bez wpisów — MF nie opisuje postępowania.
4. Data początkowa przy rozpoczęciu działalności w ciągu roku.
5. Dochód (`P_1`–`P_4`) w pliku za część roku (§4.1).
6. Cel 0 w plikach od 2026 r. wynika z broszur i schematów. Starsza strona MF „JPK na żądanie” mówi, że cel jest zawsze 1; dotyczy to wcześniejszych wzorów.

Punkty 1 i 3 najlepiej wyjaśnić w KIS przed kwietniem 2027 r.

## 11. Decyzje właściciela (2026-12-19)

1. **Pliki także na żądanie użytkownika**, bo urząd może ich zażądać do kontroli.
2. **JPK_ST robimy teraz.** „Nie odkładamy na później tylko dlatego, że nie są obowiązkowo wysyłane. Mogą być na żądanie US i chcę je mieć.”
3. Cały ADR przyjęty: „Akceptuję, wdrażaj ADR-088, rób commity i pushe”.

## 12. Źródła

- [Dz.U. 2026 poz. 1695](https://api.sejm.gov.pl/eli/acts/DU/2026/1695/text.pdf) i [Dz.U. 2026 poz. 1697](https://api.sejm.gov.pl/eli/acts/DU/2026/1697/text.pdf) — zwolnienie z JPK_ST
- [Dz.U. 2026 poz. 779](https://api.sejm.gov.pl/eli/acts/DU/2026/779/text.pdf) — terminy i pełnomocnictwo
- [Dz.U. 2025 poz. 1299](https://api.sejm.gov.pl/eli/acts/DU/2025/1299/text.pdf) — księga; [Dz.U. 2025 poz. 1294](https://api.sejm.gov.pl/eli/acts/DU/2025/1294/text.pdf) — ryczałt
- [Dz.U. 2026 poz. 622](https://api.sejm.gov.pl/eli/acts/DU/2026/622/text.pdf) — Ordynacja podatkowa, art. 3 pkt 4 i art. 193a
- [Dz.U. 2025 poz. 461](https://api.sejm.gov.pl/eli/acts/DU/2025/461/text.pdf) — sposób przesyłania ksiąg i nośniki danych
- [MF — JPK na żądanie](https://www.podatki.gov.pl/podatki-firmowe/jednolity-plik-kontrolny/jpk-na-zadanie/) i [KAS — struktury JPK](https://www.gov.pl/web/kas/struktury-jpk) — wzory sprzed 2026 r.
- [MF — JPK_PD](https://www.podatki.gov.pl/podatki-firmowe/jednolity-plik-kontrolny/jpk_pd/) — broszury, pytania i odpowiedzi, specyfikacja bramki
- [KAS — struktury JPK w podatkach dochodowych](https://www.gov.pl/web/kas/struktury-jpk-w-podatkach-dochodowych) — schematy

## 13. Stan wdrożenia (2026-12-19)

Kroki 1–5 wdrożone. Krok 6 — próbę wysyłki na bramce TEST — wykonuje właściciel; do tego czasu wysyłka tych plików jest sprawdzona tylko na atrapie bramki.

| Element | Gdzie |
| --- | --- |
| Schematy, wybór wzoru według okresu, generatory | `JpkLedgers`, `JpkLedgerWriters` (Core.Application) |
| Podgląd, uwagi, wytworzenie, korekta | `JpkLedgerFileService`, API `…/jpk-ledgers` |
| Uzupełnianie kontrahentów we wpisach | `JpkCounterpartyFill` |
| Ekran | `JpkLedgerView`, `JpkLedgerViewModel`; zapis pliku na dysku wspólny z JPK_V7 (`GeneratedJpk`) |
| Wydruk podsumowania | rodzaj `jpk-ledger`, [wydruki](../wydruki.md) §11 |
| Baza firmy | migracja `JpkLedgerFilesAdr088` |

Ustalenia przyjęte przy kodowaniu:

1. **Okres niepełny.** W pełnych miesiącach decyduje miesiąc księgi, a data wpisu tylko w niepełnym miesiącu na początku lub końcu okresu. Odpisy są miesięczne, więc JPK_ST
   bierze całe miesiące.
2. **Wynagrodzenia w naturze:** puste pole to 0,00. Gdy w księdze są wynagrodzenia, program o tym przypomina.
3. **Kolumna „Wolna”** w pliku przyjmuje tylko kwotę. Tekst z niej do pliku nie trafia; program podaje liczbę takich wpisów.
4. **Dochód z zaliczek** pokazujemy tylko wtedy, gdy obliczenie zapisano dla wszystkich właścicieli.
5. **Środki trwałe:**
   - niezamortyzowana reszta wartości przy sprzedaży lub likwidacji nie jest odpisem, więc nie ma jej w `G_14` i `G_15`;
   - `G_16` występuje tylko po korekcie odpisów i podaje sumę odpisów po korekcie; `G_17` to łączna zmiana wartości;
   - cała wartość odpisana jednorazowo — metoda `J`, stawka 0; część odpisana jednorazowo — metoda `I`; stawka indywidualna — `L` ze stawką po korekcie;
   - gdy wykaz ma dla symbolu kilka stawek, podstawową jest stawka indywidualna, z uwagą do sprawdzenia;
   - dotychczasowe odpisy wpisane jedną sumą za kilka lat wstrzymują plik, jeśli nie da się z nich ustalić odpisów roku;
   - zmiana między księgą a ryczałtem w okresie wstrzymuje JPK_ST; trzeba zrobić plik dla miesięcy każdej formy.
6. **Starsze wzory ryczałtu** wymagają województwa, powiatu i gminy (JPK_EWP(1) także poczty). Wpisuje je użytkownik na ekranie. W JPK_EWP(1) stawka 10%
   nie wchodzi do sumy kontrolnej, bo tak zbudowany jest wzór.
7. **Zastępowanie niewysłanego pliku:** roczny rozpoznajemy po roku, na żądanie po okresie i znaku sprawy.
8. **Domyślny tryb:** do końca 2026 r. ekran otwiera się na pliku na żądanie, od 2027 r. na rocznym za rok ubiegły.

Punkty niepewne z §10 pozostają otwarte. Dochodzi do nich znaczenie `G_16`: broszura nie mówi wprost, czy chodzi o sumę odpisów po korekcie.
