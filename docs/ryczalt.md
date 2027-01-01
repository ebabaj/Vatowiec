# Ryczałt

Ekran **DOKUMENTY → „Ryczałt”** liczy ryczałt z ewidencji przychodów, najmu prywatnego, składek ZUS i korekt. Każdy właściciel firmy ma osobne rozliczenie. Zasady opisuje
[ADR-085](adr/ADR-085-ryczalt-od-przychodow-ewidencjonowanych.md).

## Zanim zaczniesz

1. **Forma opodatkowania i sposób wpłat** — Ustawienia firmy → Podatki. Tam jest też stawka podstawowa firmy.
2. **Właściciele i udziały** — karta własnej firmy → Kontakty, stanowisko „Właściciel”. Udziały w każdym miesiącu muszą dać razem 100%.
3. **Ewidencja przychodów** — DOKUMENTY → Ewidencja przychodów.
4. **Składki ZUS** — DOKUMENTY → Składki ZUS, z datą zapłaty i właścicielem.

## Jeden właściciel

Nad tabelą wybierasz rok, a w spółce także właściciela. Tabela pokazuje miesiące, a przy wpłatach kwartalnych kwartały. Pod nią widać obliczenie zaznaczonego okresu krok po kroku.
„Ustawienia roku” zmieniają sposób wpłat, sposób liczenia i rozliczanie najmu całego małżeństwa.

## Wszyscy podatnicy

W spółce na początku listy „Właściciel” jest pozycja **„Wszyscy podatnicy”**. Pokazuje w jednej tabeli rozliczenia wszystkich wspólników. Kwoty są dokładnie takie same jak w widoku jednej osoby.

- **Kolumny.** Domyślnie widać udział, sposób wpłat i liczenia, przychody i najem za okres, odliczenia, ryczałt należny, kwotę do wpłaty, termin, wpłatę, kwotę, która pozostaje, i stan. Resztę
  włączysz prawym przyciskiem na nagłówku. Układ tej tabeli jest zapamiętany osobno.
- **Sposób liczenia.** Odliczenia i kwoty „w obliczeniu” są od początku roku, a u osoby, która liczy każdy okres osobno, tylko za ten okres. Między osobami porównuj „Przychody za okres”
  i „Najem prywatny za okres”: te kwoty znaczą u wszystkich to samo.
- **Wpłaty.** Kwotę i datę wpisujesz w wierszu danej osoby. Wpłata zapisuje się, gdy znane są obie.
- **Operacje po prawej** dotyczą osoby i okresu z zaznaczonego wiersza: zapis, przelew, stawki, zestawienie do PIT-28, najem, korekty, ustawienia roku, historia, ewidencja i wydruk.
- **Ustawienia roku** otwarte dla jednej osoby zostają przy niej, nawet gdy zaznaczysz wiersz innej. Nazwisko jest w tytule.
- **Najem całego małżeństwa** jest w całości u osoby, która go rozlicza.
- **Osoby bez rozliczenia** nie ma w tabeli, a pod nią jest przyczyna. Najem albo ustawienia roku takiej osoby wpiszesz po wybraniu jej z listy „Właściciel”.

## Cała firma

Pozycja **„Cała firma”** na tej samej liście pokazuje wynik spółki: przychody za okres i narastająco, a obok należny ryczałt, wpłaty i to, co zostało do zapłaty. Wiersze to miesiące, po każdym kwartale jego podsumowanie, a na końcu rok.

- **Kwoty firmy** są wprost z ewidencji przychodów, a pod tabelą z podziałem na stawki. Najmu prywatnego w nich nie ma, bez dzielenia na udziały.
- **Ryczałt należny razem** to suma rozliczeń wspólników. Kwota osoby, która wpłaca co kwartał, jest dopiero w wierszu kwartału. Pod tabelą widać, ile przypada na kogo.
- **„Pozostaje do zapłaty”** to stan na koniec okresu, razem z zaległymi. Dlatego tych kwot się nie dodaje.
- Puste pole znaczy, że czyjeś rozliczenie jest wstrzymane. Przyczyna z nazwiskiem jest pod tabelą.
- Ten widok służy do czytania. Wpłaty wpiszesz w widoku podatnika albo wszystkich podatników.
- **Limit ryczałtu i limit ksiąg rachunkowych.** Pod tabelą program porównuje przychody firmy z limitem na następny rok. Przed październikiem używa kursu z poprzedniego roku i to zaznacza. To przybliżenie:
  program nie zna przychodów z innej działalności wspólników, a ustawy inaczej określają, które przychody się liczą. O obowiązku rozstrzyga księgowa.

## Arkusz XLSX

Prawy przycisk na nagłówku → „Zapisz do arkusza (XLSX)” zapisuje widoczne wiersze i kolumny. W widoku wszystkich wiersz „Razem” sumuje tylko przychody i najem **za okres**. Odliczeń, ryczałtu
i wpłat program nie sumuje.
