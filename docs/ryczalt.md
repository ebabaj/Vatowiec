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

## Arkusz XLSX

Prawy przycisk na nagłówku → „Zapisz do arkusza (XLSX)” zapisuje widoczne wiersze i kolumny. W widoku wszystkich wiersz „Razem” sumuje tylko przychody i najem **za okres**. Odliczeń, ryczałtu
i wpłat program nie sumuje.
