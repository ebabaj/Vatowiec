# Zaliczki na podatek dochodowy

Ekran **DOKUMENTY → „Zaliczki na podatek dochodowy”** liczy zaliczki na skali i podatku liniowym z księgi, składek ZUS i korekt. Każdy właściciel firmy ma osobne
rozliczenie. Zasady opisuje [ADR-084](adr/ADR-084-zaliczki-na-podatek-dochodowy.md).

## Zanim zaczniesz

1. **Forma opodatkowania i sposób wpłat** — Ustawienia firmy → Podatki.
2. **Właściciele i udziały** — karta własnej firmy → Kontakty, stanowisko „Właściciel”. Udział wpisuje się od miesiąca, np. 1/3 od 01.2026 i 1/2 od 07.2026. Wspólnik może mieć
   własną formę (skala albo podatek liniowy) i własny sposób wpłat. Udziały w każdym miesiącu muszą dać razem 100%.
3. **Składki ZUS** — DOKUMENTY → Składki ZUS, z datą zapłaty i właścicielem.

## Jeden podatnik

Nad tabelą wybierasz rok, a w spółce także podatnika. Tabela ma zawsze 12 miesięcy; przy zaliczkach kwartalnych po trzecim miesiącu stoi wyróżniony kwartał i to przy nim jest
zaliczka, wpłata i zapis. Pod tabelą widać obliczenie zaznaczonego okresu krok po kroku.

## Wszyscy podatnicy

W spółce na początku listy „Podatnik” jest pozycja **„Wszyscy podatnicy”**. Pokazuje w jednej tabeli rozliczenia wszystkich wspólników, z kolumną „Podatnik”. Kwoty są dokładnie
takie same jak w widoku jednej osoby.

- **Kolumny.** Domyślnie widać udział, formę, sposób wpłat, przychody, koszty i dochód za okres, stratę, składki i inne odliczenia od początku roku, zaliczkę należną, kwotę do wpłaty,
  termin, wpłatę, kwotę, która pozostaje, i stan. Resztę włączysz prawym przyciskiem na nagłówku. Układ tej tabeli jest zapamiętany osobno.
- **Filtrowanie i sortowanie.** Tak jak w innych tabelach, np. filtr „Podatnik” albo „Termin”. Po sortowaniu według okresu ten sam miesiąc wszystkich osób stoi obok siebie.
- **Wpłaty.** Kwotę i datę wpisujesz w wierszu danej osoby. Wpłata zapisuje się, gdy znane są obie. Wspólnik kwartalny ma wpłatę przy kwartale; komórka miesiąca mówi, gdzie ją wpisać.
- **Operacje po prawej** dotyczą osoby i okresu z zaznaczonego wiersza: zapis rozliczenia, przelew, korekty, wpłaty, straty, historia, księga i wydruk. Bez zaznaczenia są nieaktywne.
- **Widoki szczegółowe**, np. „Wpłaty”, pokazują jedną osobę. „Wróć do rozliczenia” prowadzi z powrotem do wszystkich, na ten sam wiersz.
- **Spis z natury na 31 grudnia** wybiera się osobno dla każdej osoby. Osobie, której udział zmienił się w trakcie roku, program nie proponuje
  zaliczki ze spisem, bo nie ustali, jaka część różnicy na nią przypada.
- **Brak danych jednej osoby** nie ukrywa pozostałych. Pod tabelą jest przyczyna z nazwiskiem.

## Cała firma

Pozycja **„Cała firma”** na tej samej liście pokazuje wynik spółki: przychody, koszty, dochód albo stratę za okres i narastająco, a obok należne zaliczki, wpłaty i to, co zostało do zapłaty. Wiersze to miesiące, po każdym kwartale jego podsumowanie, a na końcu rok.

- **Kwoty firmy** są wprost z księgi przychodów i rozchodów, bez dzielenia na udziały.
- **Zaliczki należne razem** to suma rozliczeń wspólników. Kwota osoby, która wpłaca co kwartał, jest dopiero w wierszu kwartału. Pod tabelą widać, ile przypada na kogo.
- **„Pozostaje do zapłaty”** to stan na koniec okresu, razem z zaległymi. Dlatego tych kwot się nie dodaje.
- Puste pole znaczy, że czyjeś rozliczenie jest wstrzymane. Przyczyna z nazwiskiem jest pod tabelą.
- Ten widok służy do czytania. Wpłaty wpiszesz w widoku podatnika albo wszystkich podatników.
- **Limit ksiąg rachunkowych.** Pod tabelą program porównuje przychody firmy z limitem na następny rok. Przed październikiem używa kursu z poprzedniego roku i to zaznacza. To przybliżenie:
  program nie zna przychodów z innej działalności wspólników, a ustawy inaczej określają, które przychody się liczą. O obowiązku rozstrzyga księgowa.

## Arkusz XLSX

Prawy przycisk na nagłówku → „Zapisz do arkusza (XLSX)” zapisuje widoczne wiersze i kolumny. Wiersz „Razem” sumuje tylko przychody, koszty i dochód **za okres**. Dla każdej osoby liczy miesiące,
a gdy filtr zostawił same kwartały — kwartały. W widoku „Cała firma” liczy miesiące. Kwot od początku roku, zaliczek i wpłat program nie sumuje.

## Ryczałt

Taki sam widok ma ekran „Ryczałt” — opisuje go [osobna instrukcja](ryczalt.md).
