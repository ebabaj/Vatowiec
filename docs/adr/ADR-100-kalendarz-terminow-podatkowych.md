# ADR-100: kalendarz terminów podatkowych

Data: 2026-12-26. **Status: PRZYJĘTY** — polecenie właściciela 2026-12-26: „Rób wszystkie
punkty od 1 do 7, commituj i pushuj” (punkt 2). Wdrożony tego samego dnia. Instrukcja:
[docs/terminy-podatkowe.md](../terminy-podatkowe.md).

## 1. Po co

Program zna formę opodatkowania, sposób wpłat, rodzaj JPK_VAT i wysłane pliki, ale nie
mówił, co i do kiedy zostało do zrobienia. Terminy zaliczek przesuwał tylko z weekendu,
a święta pomijał, więc pokazywał dzień wcześniejszy niż w przepisach.

## 2. Dni wolne

`PolishHolidays` (SharedContracts) to jedyne miejsce z dniami wolnymi: święta stałe,
Wielkanoc i święta ruchome, 6 stycznia od 2011 r., 24 grudnia od 2025 r. Termin z soboty,
niedzieli albo święta przechodzi na najbliższy dzień roboczy (Ordynacja podatkowa
art. 12 § 5, Dz.U. 2026 poz. 622). Tak samo liczy `TaxRuleSet.DueDate` (ADR-086), a dzień
z przepisu podaje `StatutoryDate`.

## 3. Terminy

| Obowiązek | Kogo dotyczy | Dzień | Podstawa |
| --- | --- | --- | --- |
| Składki ZUS i DRA | skala, liniowy, ryczałt, karta | 20. dzień następnego miesiąca | ustawa o sus art. 47 ust. 1 pkt 4 |
| Zaliczka na podatek dochodowy, ryczałt | każdy właściciel według swojej formy i sposobu wpłat | z zestawu reguł roku | ADR-086 |
| JPK_V7M, JPK_V7K | nie przy zwolnieniu z VAT; V7K co miesiąc, deklaracja po kwartale | 25. | ustawa o VAT art. 99, 109 ust. 3c |
| Wpłata VAT | jak deklaracja | 25. | ustawa o VAT art. 103 |
| VAT-UE | tylko miesiące z takimi transakcjami w ewidencji | 25. | ustawa o VAT art. 100 ust. 3 |
| PIT-36, PIT-36L, PIT-28 | właściciel według form z roku | 30 kwietnia | ustawa o PIT art. 45, ustawa o ryczałcie art. 21 ust. 2 |
| JPK_PKPIR, JPK_EWP | za 2026 r. tylko firmy z JPK_V7M, potem wszystkie | 30 kwietnia | ADR-088 |
| JPK_ST | od rozliczenia za 2029 r. | 30 kwietnia | ADR-088 |
| Roczne rozliczenie składki zdrowotnej | KPiR i ryczałt | 20 maja | ustawa zdrowotna art. 81 ust. 2k |
| Spis z natury | KPiR | 31 grudnia, bez przesuwania | rozporządzenie o KPiR |

1. Obliczenie (`TaxCalendar`, bez bazy danych) dostaje fakty zebrane przez
   `TaxCalendarService`.
2. Program nie zgaduje obowiązku. Bez formy opodatkowania, sposobu wpłat albo rodzaju
   JPK_VAT terminu nie ma, a ekran mówi, czego brakuje. Terminy zaczynają się od
   pierwszego okresu z formą opodatkowania.
3. Rodzaj JPK_VAT firma ma jeden, bez historii (ADR-067). Gdy za miesiąc jest plik
   w Deklaracjach, o rodzaju decyduje ten plik.
4. Karta podatkowa ma tylko termin ZUS, a spółka z księgami rachunkowymi tylko terminy
   VAT. Ekran mówi to wprost.
5. Terminów pracowniczych (PIT-4R, PIT-11, składki pracowników) nie ma, bo program nie
   prowadzi kadr.

## 4. Kwota i stan

1. Kwotę zaliczki i ryczałtu liczą te same usługi co ich ekrany; trwający miesiąc nie ma
   kwoty. Kwota VAT pochodzi z wytworzonego pliku z deklaracją.
2. „Zrobione” wynika z danych: plik wysłany, przetwarzany albo przyjęty, wpisana wpłata,
   wynik 0 zł, wpisane składki (przy kilku właścicielach — wszystkich), zapisany spis.
3. „Sprawdź korektę”: ewidencja VAT miesiąca różni się od ostatniego wysłanego pliku
   (`JpkVatFileService.ChangedSinceSent`, pełne porównanie z plikiem). Gdy pliku nie da się
   odczytać, program niczego nie twierdzi.
4. Resztę oznacza użytkownik: „Oznacz jako zrobione” (`tax.DeadlineMarks`, prawo
   `EditDocuments`, wpis w historii zmian). Dane programu mają pierwszeństwo przed
   oznaczeniem, a zmiana ewidencji po wysłaniu — przed jednym i drugim.

## 5. Ekran i pulpit

RAPORTY → „Terminy podatkowe”: lista roku i szczegóły zaznaczonego terminu; zrobione są pod
ptaszkiem. „Przejdź do” otwiera ekran, na którym załatwia się termin, z wybranym okresem.
Pulpit pokazuje do 6 niezrobionych terminów z 60 dni wstecz i 31 dni naprzód. Czyta w tle
i bez komunikatu błędu, jak pierwsze kroki firmy.

## 6. Plik ICS

„Zapisz do kalendarza” tworzy plik iCalendar w `Dokumenty\[Firma]\Raporty\Terminy`:
niezrobione terminy na 12 miesięcy, zdarzenia całodniowe, przypomnienie dzień wcześniej
o 9:00. Stały identyfikator wpisu sprawia, że ponowne wczytanie aktualizuje te same wpisy.
Program niczego nie wysyła do kalendarzy w internecie.

## 7. Sprawdzone

Testy `TaxCalendarTests`, `TaxCalendarDesktopTests` i kalendarz w `JpkVatFileSqlTests`
(plik wysłany, zmiana ewidencji, oznaczenie i jego cofnięcie). Terminy i święta
porównano z programem eLiczydło (MIT) i z tekstami ustaw w ELI Sejmu.
