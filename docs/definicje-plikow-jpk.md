# Pliki JPK — jak dodać nowy wzór i własne pola (dla administratora instalacji)

Pliki JPK od 2026 r. program buduje według **definicji**. Definicja mówi, skąd wziąć wartość każdego pola pliku. Program ma gotowe definicje
JPK_V7M(3), JPK_V7K(3), JPK_PKPIR(3), JPK_EWP(4) i JPK_ST(1), a za okresy od stycznia 2022 do stycznia 2026 także JPK_V7M(2) i JPK_V7K(2). O wzorze decyduje
miesiąc pliku, również przy korekcie. Gdy Ministerstwo Finansów ogłosi nową wersję albo całkiem nowy plik,
wczytujesz jego wzór i uzupełniasz nowe pola, bez czekania na nową wersję programu.

Ekran: **Ustawienia instalacji → Pliki JPK**. Zmieniać definicje może tylko administrator instalacji. Zatwierdzona definicja obowiązuje we wszystkich
firmach tej instalacji. Podstawa techniczna: [ADR-089](adr/ADR-089-definicje-plikow-jpk.md).

## 1. Nowa wersja znanego pliku — krok po kroku

1. Pobierz ze strony Ministerstwa Finansów plik wzoru (XSD) i schematy typów, do których wzór się odwołuje. Program sam niczego z sieci nie pobiera.
2. Wybierz **Wczytaj nowy wzór…**, potem **Wybierz wzór…** i **Dodaj schemat typów…**. Gdy któregoś schematu brakuje, program poda jego nazwę.
3. W polu **Z czego zacząć** zostaw poprzednią wersję tego pliku i wybierz **Utwórz szkic**. Dotychczasowe ustawienia przejdą do szkicu.
4. W części **Dane ogólne** wpisz miesiąc, od którego wzór obowiązuje. Program go nie podpowiada — podaje go Ministerstwo Finansów.
5. W części **Pola** uzupełnij to, co widać na liście. Na początku są na niej tylko pola nowe, zmienione i do uzupełnienia.
6. W części **Próbny plik** wybierz firmę i okres, a potem **Zrób próbny plik**. Program sprawdzi go schematem i pokaże różnice względem pliku według
   obowiązującej definicji. Próbny plik nie trafia do deklaracji.
7. Wybierz **Zatwierdź…**.

Szkic niczego nie zmienia w plikach firm. Definicji nie da się zatwierdzić, dopóki ma uwagi albo nie powstał według niej poprawny próbny plik. Każda zmiana
po próbie wymaga nowej próby.

**Zgodny ze schematem nie znaczy poprawny podatkowo.** Schemat sprawdza zapis pliku, a nie to, czy w polu jest właściwa kwota. To oceniasz Ty.

## 2. Części definicji

| Część | Co zawiera |
| --- | --- |
| Dane ogólne | nazwa na ekranach, miesiące obowiązywania, czy plik składa się co rok, co miesiąc, na żądanie, czy można go korygować |
| Pola | każde pole wzoru z opisem MF i z tym, skąd bierze wartość |
| Sprawdzenia | własne uwagi: warunek, treść i czy uwaga wstrzymuje plik |
| Słowniczki | zamiana wartości programu na wartość z pliku, np. `prąd` → `E` |
| Zmiany wzoru | czym nowy wzór różni się od poprzedniego |
| Próbny plik | próba na danych wybranej firmy |
| Schemat | wczytane pliki, ich skróty i źródło |

## 3. Skąd pole bierze wartość

W części **Pola** wypełniasz komórki (podwójne kliknięcie albo F2):

- **Wartość** — nazwa danej albo formuła, np. `wpis.przychod`.
- **Pod warunkiem** — pole trafia do pliku tylko wtedy, gdy warunek jest spełniony.
- **Gdy pusto** — co zrobić, gdy wartości nie ma: pominąć pole, wpisać stałą, wstrzymać plik albo przypomnieć.
- **Stała albo treść uwagi** — tekst do wpisania albo do pokazania.
- **Źródło wierszy** — dla elementów, które się powtarzają: wpisy księgi, wpisy ewidencji przychodów, środki trwałe, spisy z natury, sprzedaż albo zakup VAT.

Program nigdy sam nie wpisuje zera ani tekstu w miejsce brakującej danej. Robi to tylko wtedy, gdy wybierzesz „wpisz stałą”.

Wszystkie nazwy danych i funkcje pokazuje przycisk **Nazwy i funkcje**. Formuły pisze się jak w polskim Excelu: argumenty oddziela średnik, grosze przecinek,
a teksty są w cudzysłowie.

| Potrzeba | Formuła |
| --- | --- |
| Kwota wpisu księgi | `wpis.przychod` |
| Suma przychodów wszystkich wpisów | `SUMA(ksiega; wpis.przychod)` |
| Liczba wpisów z numerem KSeF | `LICZBA(ksiega; NIE(CZY.PUSTE(wpis.numer_ksef)))` |
| Wartość ze słowniczka | `SŁOWNIK("paliwo"; srodek.pole.paliwo)` |
| Pierwsza niepusta z dwóch danych | `PIERWSZA(wpis.numer_ksef; wpis.numer_dowodu)` |

## 4. Pola własne

Nowe pole pliku może wymagać danej, której program nie zna. Wtedy dodaj **pole własne**:
**Ustawienia instalacji → Pola własne → Dodaj pole…**. Pola własne mogą być też w dokumentach, towarach i innych kartotekach, bez związku
z plikami JPK — opisuje je [osobna instrukcja](pola-wlasne.md). W formułach plików można użyć pól z tych miejsc:

| Miejsce | Gdzie wpisuje się wartość | Nazwa w formule |
| --- | --- | --- |
| plik | na ekranie wytwarzania pliku | `pole.nazwa` |
| wpis księgi | w tabeli księgi i w zakładce „Księga” dokumentu | `wpis.pole.nazwa` |
| wpis ewidencji przychodów | w tabeli ewidencji i w zakładce dokumentu | `wpis.pole.nazwa` |
| środek trwały | na karcie środka i na liście środków | `srodek.pole.nazwa` |
| kontrahent | na karcie kontrahenta i w tabeli kontrahentów | `kontrahent.pole.nazwa` |

Rodzaje pól: kwota, tekst, data i wybór z listy.

- Pole od razu pojawia się w formularzach i tabelach wszystkich firm. Kolumnę można edytować w komórce, sortować, filtrować i ukryć.
- Nowy wpis i nowy kontrahent dostają pola własne po pierwszym zapisie.
- Miejsca, rodzaju i nazwy w formułach nie da się potem zmienić. Niepotrzebne pole **ukryj** — wpisane wartości zostaną.
- Pola, z którego korzysta zatwierdzona definicja, nie da się ukryć.

Jeżeli definicja wymaga wartości, a jej nie ma, plik się wstrzyma. Uwaga wskaże wpis albo środek, w którym trzeba ją uzupełnić.

## 5. Przykład (wzór i pola zmyślone)

Nowa księga JPK_PKPIR(4) ma dodatkowe pole K_18 „Premia cyfrowa”.

1. Dodaj pole własne „Premia cyfrowa”: miejsce „wpis księgi”, rodzaj „kwota”, nazwa w formułach `premia`.
2. Wczytaj nowy wzór. Na liście pól zostaje samo K_18.
3. W komórce „Wartość” wpisz `wpis.pole.premia`. W „Gdy pusto” wybierz „wstrzymaj plik”, a jako treść uwagi wpisz „Uzupełnij premię.”.
4. Podaj miesiąc początkowy, zrób próbny plik i zatwierdź.

## 6. Całkiem nowy plik

Postępuj tak samo, tylko w polu **Z czego zacząć** wybierz plik o podobnym nagłówku. Program przeniesie ustawienia pól o tych samych nazwach, np. dane firmy.
W **Danych ogólnych** nadaj plikowi nazwę i zaznacz, kiedy się go składa. Po zatwierdzeniu plik pojawi się na ekranie wytwarzania plików razem z pozostałymi.

## 7. Poprawki, wycofanie i inne instalacje

- **Popraw** tworzy nowy szkic z obowiązującej definicji, także z definicji programu. Zatwierdzonej definicji się nie zmienia.
- Własna definicja ma pierwszeństwo przed definicją programu. **Wycofaj definicję…** przywraca poprzednią.
- Wytworzone pliki się nie zmieniają. Każdy przechowuje kopię definicji, według której powstał.
- **Zapisz definicję do pliku…** i **Wczytaj definicję z pliku…** przenoszą definicję ze schematami i polami własnymi do innej instalacji. Wczytana definicja
  jest szkicem i też wymaga próby.
- Kto i kiedy utworzył, zatwierdził albo wycofał definicję, zostaje w historii.

## 8. Czego nie da się dodać w ten sposób

Nowej wersji programu wymagają:

- zeznania i deklaracje wysyłane inną drogą niż bramka JPK, np. PIT-28, PIT-36, VAT-UE;
- nowa kolumna urzędowej księgi, która wpływa na podatek;
- zmiana sposobu, w jaki bramka przyjmuje pliki.

Wzory sprzed 2026 r. są w programie na stałe i nie ma ich na liście.
