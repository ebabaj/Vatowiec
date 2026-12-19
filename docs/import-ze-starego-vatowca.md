# Import ze starego VATowca

Ekran: **IMPORTY → Import ze starego VATowca**. Potrzebne są prawa do edycji dokumentów i kontrahentów. Decyzje i szczegóły techniczne:
[ADR-080](adr/ADR-080-import-danych-ze-starego-vatowca.md).

Stary program i jego pliki zostają bez zmian. Vatowiec czyta tylko dane księgowe. Plików kadrowo-płacowych nie wysyła z komputera.

## 1. Przygotowanie

1. Załóż firmę w Vatowcu i wpisz jej NIP na karcie własnej firmy. Bez NIP program nie sprawdzi, czy to dane tej firmy.
2. Najlepiej zamknij stary program na czas odczytu.

## 2. Rozpoznanie danych

1. Kliknij **Wskaż katalog…** i wybierz katalog jednej firmy starego programu — ten, w którym są pliki `KD.DBF`, `RV.DBF` i `DK.DBF`.
2. Program pokaże, co jest w danych:
   - **Uwagi** — „wstrzymuje” nie pozwala przyjąć danych, „do sprawdzenia” nie wstrzymuje, „informacja” niczego nie wymaga;
   - **Lata** — liczba dokumentów i forma opodatkowania w każdym roku;
   - **Pliki** — odczytane tabele, liczba rekordów i rekordy pominięte (usunięte w starym programie i wiersze sum).

Na tym etapie nic nie jest zapisane.

## 3. Przyjęcie danych

**Przyjmij dane** zapisuje kopię plików w bazie plików firmy. Dokumentów ani kontrahentów jeszcze nie przenosi. Przyjęte dane są na liście **Dane** u góry ekranu.
Gdy w starym programie coś dopiszesz albo poprawisz, wskaż katalog jeszcze raz i przyjmij nową kopię.

## 4. Słowniki

Stary program ma własne rodzaje dokumentów, kategorie księgi i rodzaje kwot VAT. Na zakładce **Słowniki** wskazujesz, czym każda z tych pozycji jest w Vatowcu.
Na liście są tylko pozycje użyte w danych.

1. Obejrzyj wiersze ze stanem „propozycja”. Jeśli się zgadzają, kliknij **Zatwierdź propozycje**. Program zatwierdza wiersze widoczne w tabeli, więc filtrem możesz je dzielić na części.
2. Wiersze „do decyzji” zaznaczaj po kolei, wybierz odpowiednik pod tabelą i kliknij **Zatwierdź**.
3. Gdy rodzaju dokumentu nie ma w Vatowcu, wybierz „Nowy rodzaj…” i podaj symbol.
4. Zakup środków trwałych wymaga rejestru VAT dla środków trwałych. Najpierw dodaj go w słowniku rejestrów VAT, potem kliknij **Odśwież**.

Zatwierdzony odpowiednik możesz zmienić w ten sam sposób.

## 5. Kontrahenci

Zakładka **Kontrahenci** pokazuje, co program zrobi z każdym kontrahentem:

| Stan | Znaczenie |
|---|---|
| gotowy | zostanie przeniesiony |
| do decyzji | ten sam numer lub nazwa u kilku kontrahentów albo kod powtórzony lub zajęty |
| czeka | najpierw zatwierdź kraj na zakładce **Słowniki** |
| przeniesiony | jest już w Vatowcu |
| zmieniony w starym programie | po przeniesieniu ktoś poprawił go w starym programie |

1. Przy kontrahencie „do decyzji” wybierz pod tabelą, czy to nowy kontrahent, istniejący, czy ten sam co inny. Możesz też poprawić kod. Potem **Zapisz decyzję**.
2. **Zatwierdź propozycje** przyjmuje wszystkie propozycje widoczne w tabeli.
3. **Przenieś kontrahentów** zakłada karty „gotowych”. Pozostali poczekają, przycisku możesz użyć ponownie.

Kodem w kartotece zostaje nazwa skrócona ze starego programu. Kart, które były już w Vatowcu, import nie zmienia. Może tylko nadać brakujący kod.

Nie są przenoszone: termin i forma zapłaty, rabat, waluta kontrahenta, gmina i powiat. Rachunek o błędnym numerze program pomija i pisze o tym w kolumnie **Uwaga**.

Gdy kontrahent jest „zmieniony w starym programie”, popraw jego kartę w Vatowcu i kliknij **Zmiana uwzględniona**.

## 6. Dokumenty

Zakładka **Dokumenty** pokazuje każdy dokument starego programu z kwotami z jego rejestru VAT. Przenoszony jest dokument razem z ewidencją VAT.
Wpisów do księgi i ewidencji przychodów ten krok jeszcze nie przenosi.

1. U góry wybierz, od którego roku przenieść dokumenty. Domyślnie jest to cała historia.
2. Sprawdź stany:

| Stan | Znaczenie |
|---|---|
| gotowy | zostanie przeniesiony |
| do decyzji | taki dokument jest już w Vatowcu (np. z KSeF) albo usunięto go tu po przeniesieniu |
| czeka | brakuje odpowiednika na zakładce **Słowniki**, kontrahenta albo miesiąc VAT jest zamknięty — powód jest w kolumnie **Uwaga** |
| przeniesiony | jest już w Vatowcu |
| zmieniony w obu programach | po przeniesieniu poprawiono go i tu, i w starym programie — wybierz, która wersja zostaje |
| poza zakresem lat | jest sprzed wybranego roku |
| usunięty w starym programie | import niczego nie usuwa — sprawdź dokument w Vatowcu |

3. Przy dokumencie „do decyzji” wybierz pod tabelą, co zrobić, i kliknij **Zapisz decyzję**. **Zatwierdź propozycje** przyjmuje propozycje widoczne w tabeli.
   „Ten sam co…” zostawia dokument w Vatowcu bez zmian i dopisuje tylko brakującą ewidencję VAT.
4. Kliknij **Przenieś dokumenty**. Program zapisuje je porcjami i pokazuje, ile zostało. Po przerwaniu kliknij przycisk jeszcze raz — nic nie powstanie drugi raz.
5. **Pokaż dokument** otwiera przeniesiony dokument. Zamknięcie wraca do importu.

Gdy dalej pracujesz w starym programie, wskaż katalog jeszcze raz i przyjmij nową kopię. Nowe dokumenty będą „gotowe”, a poprawione w starym programie odświeżą się przy przenoszeniu.

Co warto wiedzieć:

- Kwoty są dokładnie takie jak w starym programie. Odliczenia 50% program nie stosuje drugi raz, bo stary program już je rozdzielił.
- Miesiące VAT sprzed października 2020 r. są tylko do wglądu. W **Rejestrach VAT** włącz kolumny „Netto według stawek” i „VAT według stawek” (prawy przycisk na nagłówku tabeli → Kolumny).
- Pozycje dokumentu przechodzą tylko wtedy, gdy stary program ma nazwę towaru lub usługi.
- Procedury marży import nie obsługuje. Taki dokument wpisz ręcznie.

## 7. Uzgodnienie VAT

Zakładka **Uzgodnienie VAT** porównuje miesiąc po miesiącu rejestr starego programu z ewidencją Vatowca. „Zgodne” oznacza te same kwoty netto i VAT.
Przy różnicy kolumna **Wyjaśnienie** podaje powód: dokumenty jeszcze nieprzeniesione, dokumenty tylko w Vatowcu albo inna kwota. Program sam niczego nie wyrównuje.

Jeśli ostatnie rozliczenie VAT starego programu miało nadwyżkę do przeniesienia, program podpowie ją w **RAPORTY → Plik JPK_VAT** za następny okres.
