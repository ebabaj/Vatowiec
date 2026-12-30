# Terminy podatkowe

**RAPORTY → Terminy podatkowe** pokazują, co i do kiedy trzeba zrobić w wybranym roku.
Najbliższe terminy są też na pulpicie firmy.

## Skąd program zna terminy

Z ustawień firmy: formy opodatkowania, sposobu wpłat, rodzaju JPK_VAT i właścicieli. Gdy
czegoś brakuje, program pisze to pod listą i nie zgaduje. Termin z soboty, niedzieli albo
święta jest przesunięty na najbliższy dzień roboczy. Dzień z przepisu i podstawę prawną
zobaczysz w szczegółach pod listą.

## Stan terminu

- **Do zrobienia**, **Minął termin** — program nie ma danych, że to załatwiono.
- **Zrobione** — wynika z programu: plik wysłany, wpłata wpisana, składki wpisane, nic do zapłaty.
  Po wysłaniu zeznania z dopłatą termin zostaje na liście do czasu, aż oznaczysz wpłatę.
- **Oznaczone jako zrobione** — zaznaczył to użytkownik.
- **Sprawdź korektę** — ewidencja VAT zmieniła się po wysłaniu pliku JPK.

Zrobione terminy są ukryte. Zaznacz „Pokaż także zrobione”, żeby je zobaczyć.

## Przelew do urzędu

Przy zaliczce, ryczałcie, VAT i dopłacie z zeznania pod listą zobaczysz numer rachunku,
tytuł przelewu i kod QR. Zeskanuj kod w aplikacji banku albo użyj „Kopiuj rachunek”
i „Kopiuj tytuł”. Przed wysłaniem przelewu sprawdź dane w banku.

- Kod QR pojawia się, gdy program zna kwotę: po zakończeniu okresu, a przy VAT po
  wytworzeniu pliku JPK_VAT.
- Rachunek podatku dochodowego należy do właściciela. Gdy firma ma kilku właścicieli,
  wpisz NIP każdego na karcie Twojej firmy, w kontakcie „Właściciel”.
- To samo miejsce otwiera „Przelew do urzędu” na ekranach zaliczek, ryczałtu i deklaracji.
- Rachunku ZUS program nie podaje. Każda firma ma własny numer, nadany przez ZUS.

## Co możesz zrobić

- **Przejdź do** (Ctrl+O albo podwójne kliknięcie) otwiera ekran, na którym załatwia się termin.
- **Oznacz jako zrobione** — gdy załatwiono to poza programem, na przykład zeznanie złożone
  w e-Urzędzie Skarbowym. „Cofnij oznaczenie” przywraca termin na listę.
- **Zapisz do kalendarza** tworzy plik ICS z terminami na najbliższe 12 miesięcy
  w `Dokumenty\[Firma]\Raporty\Terminy`. Otwórz ten plik, a kalendarz w komputerze doda
  terminy z przypomnieniem dzień wcześniej. Możesz go też wysłać na telefon. Gdy coś się
  zmieni, zapisz plik i wczytaj go jeszcze raz.
- **SMS do właściciela…** wysyła kwotę i termin SMS-em. Trzeba to najpierw włączyć — zobacz
  [instrukcję](sms.md).

## Czego tu nie ma

Terminów związanych z pracownikami, wpłat karty podatkowej, CIT i podatków lokalnych.
