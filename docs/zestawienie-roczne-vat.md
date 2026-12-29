# Zestawienie roczne VAT

RAPORTY → **„Zestawienie roczne VAT”** pokazuje wszystkie miesiące wybranego roku w jednej
tabeli: sprzedaż i zakupy netto, VAT należny, VAT naliczony do odliczenia, różnicę i stan
deklaracji. Ostatni wiersz to suma roku. Przy rozliczeniu kwartalnym po każdym kwartale jest
wyróżnione podsumowanie.

## Ewidencja a deklaracja

- **Kwoty ewidencji** pokazują, co jest teraz w rejestrach VAT.
- **Kwoty deklaracji** („Do zapłaty”, „Do zwrotu”, „Do przeniesienia”) pochodzą z pliku JPK_VAT
  zapisanego albo wysłanego do urzędu. Puste pole znaczy, że deklaracji jeszcze nie ma.

**Różnica VAT to nie kwota do zapłaty.** Deklaracja zaokrągla kwoty do złotych i odejmuje
nadwyżkę z poprzedniego okresu.

Gdy ewidencja zmieniła się po wysłaniu pliku, przy okresie jest „sprawdź korektę”. Program
niczego sam nie zmienia ani nie wysyła.

## Czego nie ma w kwotach

- Faktur do paragonów (FP), bo ich sprzedaż jest w raporcie kasy.
- Wpisów, które nie trafiają do JPK_VAT, np. bez prawa do odliczenia.
- Kwot ewidencji sprzed października 2020.

Zakupy, od których VAT nalicza Twoja firma (np. z UE albo import usług), są w osobnej kolumnie
„Nabycia z VAT należnym”.

Nadwyżki do przeniesienia nie sumują się w roku, bo ta sama kwota przechodzi z okresu na okres.

## Co można zrobić

- **Rejestr sprzedaży** (Ctrl+O) i **Rejestr zakupów** otwierają wpisy zaznaczonego miesiąca,
  kwartału albo roku. „Zamknij” wraca do zestawienia.
- **Deklaracje** pokazują pliki JPK_VAT, z których są kwoty.
- **Zapisz do arkusza** tworzy plik XLSX z widocznych kolumn. Więcej kolumn, np. numer
  deklaracji i uwagi, włączysz prawym przyciskiem na nagłówku.
