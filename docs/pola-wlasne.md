# Pola własne

Dla administratora instalacji i użytkowników. Pole własne to dodatkowe pole, którego nie ma w programie, np. „Cel zakupu”, „Miejsce”, „Nr zlecenia” albo „Termin
gwarancji”. Dodajesz je raz, a pojawia się w formularzach i tabelach wszystkich firm. Liczba pól nie jest ograniczona.

Podstawa techniczna: [ADR-089 §12 i §14](adr/ADR-089-definicje-plikow-jpk.md).

## 1. Gdzie można dodać pole

| Miejsce | Gdzie wpisuje się wartość |
| --- | --- |
| dokument | lista dokumentów, formularz dokumentu |
| pozycja dokumentu | „Pozycje” pod listą dokumentów, pozycje w formularzu |
| kontrahent | tabela kontrahentów, karta kontrahenta |
| adres, kontakt, rachunek bankowy kontrahenta | tabele na karcie kontrahenta |
| towar lub usługa, grupa towarów | tabele i formularze kartoteki |
| środek trwały (także wyposażenie) | lista środków, karta środka |
| wpis księgi, wpis ewidencji przychodów | tabela i zakładka dokumentu |
| wpis ewidencji VAT | tabela rejestru VAT |
| spis z natury | lista spisów |
| plik JPK | ekran wytwarzania pliku |

## 2. Dodawanie pola

Pola dodaje administrator instalacji. Najszybciej wprost z tabeli, w której pole ma się pojawić: kliknij jej nagłówek prawym przyciskiem i wybierz
**Zarządzaj polami własnymi…**. Zobaczysz pola tej kartoteki, a **Zamknij** wróci do tabeli. Wszystkie pola są w **Ustawienia instalacji → Pola własne**.

1. Kliknij **Dodaj pole…**.
2. Wpisz nazwę, którą zobaczą użytkownicy, i wybierz miejsce (po wejściu z tabeli jest już wybrane).
3. Wybierz rodzaj: tekst, kwota, data albo wybór z listy. Przy wyborze z listy wpisz wartości po średniku.
4. Kliknij **Zapisz pole**.

Nazwę na ekranach i wartości listy zmienisz potem w komórkach tabeli. Miejsca i rodzaju pola nie da się zmienić. Niepotrzebne pole **ukryj** — wpisane
wartości zostają, a po **Pokaż pole** są znowu widoczne.

Nowa kolumna jest od razu widoczna w oknie, w którym dodano pole. W innych oknach i na innych komputerach pojawia się po ponownym otwarciu firmy albo ekranu.

„Nazwa w programie” ma znaczenie tylko dla pól używanych w definicjach plików JPK. Program tworzy ją sam z nazwy pola.
Zobacz [definicje plików JPK](definicje-plikow-jpk.md).

## 3. Praca z polem

- Wartość wpisujesz w komórce tabeli albo w formularzu. **Ctrl+Enter** wpisuje ją do wszystkich zaznaczonych dokumentów, pozycji albo towarów. Gdy któryś ma już
  inną wartość, program pyta, czy ją zastąpić.
- Kolumnę możesz sortować, filtrować, przesuwać i ukryć jak każdą inną. Trafia też do arkusza XLSX.
- Pole „Szukaj” na liście dokumentów, towarów i kontrahentów znajduje także teksty z pól własnych (u kontrahentów — z widocznych kolumn). Dokument znajdziesz
  również po polu jego pozycji.
- Zapis pola własnego nie zmienia dokumentu, wpisu ani kwot. Można je więc uzupełnić także w dokumencie z KSeF.
- Gdy ktoś w tym czasie zmienił to samo pole, program niczego nie nadpisuje i mówi o tym w komórce.
- Każda zmiana jest w historii. „Cofnij” na liście dokumentów nie dotyczy pól własnych — wpisz poprzednią wartość.

**Pozycje dokumentu.** Gdy zmieniasz dokument, wartości zostają przy swoich pozycjach. Usunięcie pozycji usuwa też jej pola własne. Jeżeli nowa treść faktury
z KSeF albo FakturaXL nie ma już takiej pozycji, program nie przypisuje wartości do innej, tylko wypisuje ją w polu „Wymaga uwagi” dokumentu.

**Kopia dokumentu** nie przejmuje pól własnych.

## 4. „Cel” i „Miejsce” ze starego VATowca

Stary program miał pola „Cel” i „Miejsce” przy dokumencie, pozycji i kontrahencie. Import przenosi je do pól własnych, które wskażesz. Najpierw dodaj pola typu
„tekst”, potem wybierz je na zakładce **Słowniki** — zobacz [import ze starego VATowca, §4](import-ze-starego-vatowca.md#4-słowniki).
