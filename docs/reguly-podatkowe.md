# Reguły podatkowe — jak dostosować obliczenia (dla administratora instalacji)

Ryczałt i zaliczki na podatek dochodowy program liczy według **zestawów reguł**. Zestaw zawiera stawki, progi, odliczenia i terminy wpłat
dla wskazanych miesięcy. Program ma gotowe zestawy na lata 2018–2027, osobno dla ryczałtu, skali i podatku liniowego. Gdy zmienią się przepisy,
zakładasz własny zestaw, bez czekania na nową wersję programu.

Ekran: **Ustawienia instalacji → Reguły podatkowe**. Zmieniać reguły może tylko administrator instalacji. Zmiana obowiązuje we wszystkich
firmach tej instalacji. Podstawa techniczna: [ADR-086](adr/ADR-086-konfigurowalne-reguly-podatku-dochodowego.md).

## 1. Nowy rok albo zmiana przepisów — krok po kroku

1. Zaznacz zestaw, od którego chcesz zacząć, i wybierz:
   - **Skopiuj na następny rok** — powstanie szkic na cały kolejny rok;
   - **Popraw** — powstanie szkic dla tych samych miesięcy. Po zatwierdzeniu zastąpi dotychczasowy zestaw.
2. W szkicu popraw komórki: kliknij dwa razy albo zacznij pisać. Każda zmiana zapisuje się od razu.
3. W części **Zestaw** wpisz źródło prawne, np. numer Dziennika Ustaw.
4. W części **Przykłady kontrolne** wpisz dane i podatek, który ma wyjść, np. z broszury Ministerstwa Finansów.
5. W części **Próbne przeliczenie** wybierz firmę i rok. Program pokaże podatek dziś i według szkicu. Niczego nie zapisze.
6. Wybierz **Zatwierdź**. Od tej chwili program liczy według nowego zestawu.

Szkic niczego nie zmienia w obliczeniach. Zestawu nie da się zatwierdzić, dopóki ma uwagi albo przykład kontrolny daje inny podatek.

Jeżeli zmiana wchodzi w życie w środku roku, zrób dwa zestawy, np. 01–05 i 06–12. Okres jest liczony regułami swojego zestawu na kwotach
od stycznia, więc zmiana może działać wstecz, tak jak w czerwcu 2022 r.

## 2. Części zestawu

| Część | Co zawiera |
| --- | --- |
| Zestaw | miesiące, nazwa, źródło prawne, dzień wpłaty, termin za ostatni okres roku |
| Parametry | kwoty i formuły pod nazwą, np. `prog_najmu` = 100 000 |
| Stawki | ryczałt: stawki z opisem; skala i liniowy: stawka od podanej kwoty (liczba progów dowolna) |
| Kroki obliczenia | odliczenia i doliczenia w kolejności liczenia |
| Własne dane | wielkości, których program nie zna, np. liczba dzieci |
| Przykłady kontrolne | dane i oczekiwany podatek |

**Krok obliczenia** mówi, ile odjąć albo dodać, skąd (od przychodu lub dochodu albo od podatku) i z których przychodów (wszystkie, tylko
działalność, tylko najem). Może mieć limit i warunek. Reszta niewykorzystana w okresie przechodzi na dalsze okresy roku albo przepada.

| Zasada | Skąd | Kwota |
| --- | --- | --- |
| Składki społeczne od przychodu | od przychodu | `spoleczne` |
| Część składki zdrowotnej od podatku (do 2021 r.) | od podatku | `zdrowotna * 7,75 / 9` |
| Połowa składki zdrowotnej od przychodu (od czerwca 2022 r.) | od przychodu | `zdrowotna * 50%` |

Dwa parametry są nieobowiązkowe i nie zmieniają podatku: `limit_ksiag_euro` (limit ksiąg rachunkowych) i `limit_ryczaltu_euro` (limit ryczałtu). Program pokazuje według nich
w widoku „Cała firma”, ile limitu na następny rok firma już wykorzystała. Własny zestaw bez tych kwot działa bez zmian, a program napisze, że limitu w regułach nie ma.

**Własne dane** wpisuje potem księgowy na ekranie Ryczałt albo Zaliczki, w widoku „Własne dane”: raz na rok albo co miesiąc. Bez
wpisanej wartości program nie poda podatku. Jeżeli wartości nie ma, trzeba wpisać 0.

**Zestawy „Środki trwałe”** mają tylko parametry i stawki, bez kroków i przykładów kontrolnych. Parametry to progi, limity (np. koszt samochodu osobowego),
najwyższe współczynniki i najkrótsze okresy amortyzacji. Stawki to ustawowy wykaz według symboli KŚT. O limicie samochodu decyduje miesiąc wpisu do ewidencji,
więc zestaw na nowy rok nie zmienia limitu samochodów wpisanych wcześniej. Roczny limit odpisów jednorazowych zależy od kursu euro z października
poprzedniego roku — bez niego program wstrzymuje taki odpis. Korzystanie z kartoteki opisuje [osobna instrukcja](srodki-trwale.md).

## 3. Formuły

Zapis jest taki jak w polskim Excelu: średnik rozdziela argumenty, przecinek oddziela grosze. Stawkę można zapisać jako `8,5%` albo `0,085`.

- Działania: `+ - * /` i nawiasy. Porównania: `=`, `<>`, `<`, `<=`, `>`, `>=`.
- Funkcje: `MIN`, `MAX`, `JEŻELI`, `ORAZ`, `LUB`, `NIE`, `ZAOKR`, `SUMA`.
- Nazwy danych, np. `przychod`, `spoleczne`, `zdrowotna`, `podatek`, `miesiac`. Pełną listę pokazuje przycisk **Nazwy i funkcje**.

Kwoty są liczone od stycznia do końca okresu. `SUMA(zdrowotna; 1; 6)` to składki zapłacone od stycznia do czerwca.

Przykłady (przepisy zmyślone):

| Pomysł | Formuła |
| --- | --- |
| Odliczenie z rocznym limitem | `MIN(zdrowotna; 14 100)` |
| Inna część w każdym półroczu | `SUMA(zdrowotna; 1; 6) * 20% + SUMA(zdrowotna; 7; 12) * 50%` |
| Ulga tylko do pewnego przychodu | `JEŻELI(przychod <= 300 000; spoleczne; spoleczne * 50%)` |
| Dopłata od nadwyżki (krok „Dodaj”, od podatku) | `MAX(0; przychod - 1 000 000) * 4%` |

Błąd w formule program opisuje w kolumnie „Uwaga”. Formuła z błędem wstrzymuje wynik; nigdy nie daje zera.

## 4. Co się dzieje z rozliczeniami już zapisanymi

Zapisane rozliczenie się nie zmienia. Przechowuje kopię reguł, według których powstało. Jeżeli według nowych reguł wychodzi inna kwota,
ekran pokazuje obie, a Ty decydujesz, czy zapisać nową wersję.

Własny zestaw można usunąć — wtedy wracają reguły programu dla tych miesięcy. Kto i kiedy zatwierdził, zastąpił albo usunął zestaw, zostaje
w historii.

## 5. Czego nie da się ustawić w regułach

Nowej wersji programu wymagają: nowy wzór pliku JPK albo zeznania, nowy układ urzędowej ewidencji, całkiem nowy podatek, połączenie
z urzędem. Nowa stawka ryczałtu nowej wersji nie wymaga: w ewidencji trafi do kolumny „Inne stawki”.
