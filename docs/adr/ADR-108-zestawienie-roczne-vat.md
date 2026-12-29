# ADR-108: Zestawienie roczne VAT

- **Status:** PRZYJĘTY i wdrożony 2026-12-29 (polecenie właściciela: „Dodaj raport „Zestawienie roczne VAT” w menu RAPORTY”)
- **Wymagania:** VAT-004
- **Instrukcja:** [zestawienie-roczne-vat.md](../zestawienie-roczne-vat.md)

## 1. Po co

Jedna tabela ma pokazać VAT całego roku: 12 miesięcy, stan deklaracji i sumę. Ewidencja
i deklaracja to dwie różne rzeczy. Ewidencja może się zmienić po wysłaniu pliku, a deklaracja
zaokrągla kwoty i odejmuje nadwyżkę z poprzedniego okresu. Raport pokazuje je osobno.

## 2. Kwoty ewidencji

Raport sumuje wiersze ewidencji, które trafiają do JPK_V7, bez faktur do paragonów (`FP`).
Tak samo liczy sumy ekran Rejestry VAT z wyborem „Tylko do pliku JPK”.

| Kolumna | Pola | Skąd reguła |
| --- | --- | --- |
| Sprzedaż netto | `K_10`, `K_11`, `K_13`, `K_15`, `K_17`, `K_19`, `K_21`, `K_22` | `LedgerVatComparison.SaleBase` |
| Nabycia z VAT należnym | podstawy WNT, importu i odwrotnego obciążenia | `JpkV7Fields.BuyerNet` |
| VAT należny | jak `PodatekNalezny` w pliku | `JpkV7Writer.OutputTax` |
| Zakupy netto | `K_40`, `K_42` | `JpkV7Fields` |
| VAT naliczony do odliczenia | jak `PodatekNaliczony` w pliku | `JpkV7Writer.InputTax` |
| Różnica VAT | należny minus naliczony | — |

1. Nabycia z VAT należnym mają własną kolumnę. Nie są sprzedażą firmy, ale ich podatek jest
   w VAT należnym. Bez tej kolumny VAT należny nie pasowałby do sprzedaży.
2. Korekty i ulga na złe długi są zwykłymi wierszami ewidencji, więc wchodzą do swojego miesiąca.
3. Częściowe odliczenie jest już policzone w wierszu (rejestr VAT, proporcja). Raport go nie
   liczy drugi raz.
4. Ewidencja sprzed października 2020 nie ma pól JPK_V7. Raport nie podaje jej kwot.
5. Pusta ewidencja to zero tylko w okresie, który firma prowadzi w programie. Przyszły miesiąc,
   zwolnienie z VAT i okres rozliczony poza programem zostają puste.

## 3. Kwoty deklaracji

Pochodzą z pliku zapisanego w Deklaracjach, nigdy z ewidencji. Obowiązuje ostatni złożony plik
z częścią deklaracyjną; korekta samej ewidencji jej nie zmienia. Gdy nic nie złożono, jest to
ostatni wytworzony plik, a stan mówi, że go nie wysłano. VAT naliczony podajemy bez nadwyżki
z poprzedniego okresu (`P_48` bez `P_39`). Dla okresów ze starego VATowca kwoty pochodzą
z przeniesionych rozliczeń.

**Różnica VAT nie jest kwotą do zapłaty.** Kwotę do zapłaty, zwrotu i przeniesienia podaje
wyłącznie deklaracja. Ekran mówi o tym pod tabelą.

## 4. Stan i korekta

Okres jest „do sprawdzenia”, gdy ewidencja różni się od wysłanego pliku
(`JpkVatFileService.ChangedSinceSent`) albo gdy deklaracja policzona teraz
(`JpkV7DeclarationCalculator`) ma inny VAT niż plik. Program tylko o tym mówi. Niczego nie
zapisuje i nie rozstrzyga, czy korekta jest potrzebna.

## 5. Kwartały i suma roku

1. O tym, czy kwartał jest rozliczany kwartalnie, decydują kolejno: pliki tego kwartału,
   rozliczenia ze starego programu, ustawienie firmy. Forma może się zmienić w trakcie roku.
2. Po trzech miesiącach rozliczenia kwartalnego jest wyróżniony wiersz kwartału. Deklaracja,
   kwota do zapłaty i zwrot są tylko przy nim.
3. „Razem” sumuje ewidencję wyłącznie z miesięcy, a deklaracje z okresów rozliczenia. Kwartał
   nie liczy się drugi raz.
4. Nadwyżki z poprzedniej deklaracji i kwoty do przeniesienia nie sumujemy, bo ta sama kwota
   przechodzi z okresu na okres.
5. Opis sumy podaje, z ilu okresów są kwoty deklaracji i ile z nich nie wysłano.

## 6. Miejsce w kodzie

Reguły ma wyłącznie `VatYearSummary` (Core.Application, bez bazy), dane czyta `VatYearService`,
API to `GET …/vat-year/{rok}` z prawem `ViewDocuments`. Raport nie zmienia bazy i nie ma migracji.
Ekran to `VatYearViewModel`. Przejście do rejestru otwiera okres zaznaczonego wiersza z wyborem
„Tylko do pliku JPK”, żeby sumy były te same, i wraca do tego samego wiersza. Arkusz XLSX zapisuje
wspólny mechanizm tabel (ADR-094).

Zgodność z Rejestrami VAT i z podglądem pliku JPK_V7 sprawdza `VatYearSqlTests`.

## 7. Ograniczenia

- Raport nie zna wpłat VAT do urzędu.
- Sprzedaż w OSS i ryczałt taksówkowy nie są w JPK_V7, więc nie ma ich w zestawieniu.
- Zakupy w procedurze marży nie mają odliczenia i nie są w kolumnie „Zakupy netto”.
