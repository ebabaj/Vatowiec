# ADR-094 — zapis tabeli do arkusza (LibreOffice, OpenOffice, Excel)

Status: **PRZYJĘTY i wdrożony 2026-12-24** (polecenie właściciela 2026-12-24 — „Eksport rejestrów do OpenOffice / LibreOffice”;
wymaganie `REP-003`).

## 1. Problem

Rejestry VAT, księgę i inne zestawienia można było tylko wydrukować (HTML, [ADR-083](ADR-083-szablony-wydrukow.md)). Użytkownicy starego
programu przenoszą rejestry do arkusza i tam je sprawdzają, sumują i porównują.

## 2. Decyzja

1. **Każda tabela programu** ma w menu nagłówka (prawy przycisk myszy) polecenie „Zapisz do arkusza (XLSX)”. Na ekranach Rejestry VAT,
   Księga, Ewidencja przychodów i Dokumenty jest też operacja „Zapisz do arkusza” w kolumnie po prawej.
2. **Format XLSX.** Otwierają go LibreOffice, OpenOffice i Excel. CSV odrzucony: gubi typy (zera na początku NIP, daty, przecinek
   dziesiętny) i wymaga ustawień przy otwieraniu. ODS odrzucony: gorzej obsługiwany przez Excela, a XLSX czytają wszystkie trzy programy.
3. **Plik zawiera to, co tabela na ekranie**: widoczne kolumny w ich kolejności, filtry i sortowanie — ale **wszystkie wiersze**, także
   jeszcze nieprzewinięte. Program najpierw doczytuje listę do końca; gdy to się nie uda, arkusza nie zapisuje.
4. **Kwoty są liczbami, daty datami, a reszta tekstem** — NIP nie traci zer, treść zaczynająca się od „=” nie staje się formułą.
   Nagłówek zostaje na ekranie i ma autofiltr.
5. **Wiersz „Razem”** jest tylko tam, gdzie suma ma jedno znaczenie: w księdze, w ewidencji przychodów i w ewidencji VAT. W ewidencji VAT
   to sumy liczone przez serwer (te same co pod tabelą), a gdy są faktury do paragonów, wiersz nazywa się „Razem (bez faktur do paragonów — FP)”.
   Lista dokumentów sumy nie ma, bo miesza waluty oraz sprzedaż z zakupem.
6. **Miejsce:** `Dokumenty\[Firma]\Raporty\Arkusze\<tabela>_<okres>_<data i godzina>.xlsx`; tabele instalacji (np. waluty) —
   `Dokumenty\VATowiec\Arkusze`. Program po zapisie otwiera plik. Nigdy nie nadpisuje wcześniejszego, bo użytkownik mógł go już poprawić.

## 3. Czego nie robimy

- Wczytywania poprawionego arkusza z powrotem do programu.
- Biblioteki do arkuszy: plik ma jeden prosty arkusz, a własny zapis (`SpreadsheetFile`) nie dokłada zależności ani licencji.

## 4. Dla autorów kolejnych zmian

- Plik tworzy wyłącznie `SpreadsheetFile`, zawartość z tabeli — `TableSheets`, przebieg — `MainViewModel.SaveTableToSheet`. Nowa tabela
  podłączona przez `WireTable` ma polecenie od razu.
- Lista doczytywana porcjami musi być w `HasMoreRows` i `LoadMoreRows` (`MainViewModel.Sheets.cs`), inaczej arkusz byłby niepełny.
- Sumę dodawaj w `SheetTotals` tylko, gdy każdy widoczny wiersz do niej wchodzi albo podaje ją serwer.
- Testy: `SheetExportTests` i `PilotScreensUiTests` (menu w prawdziwym oknie).
- Lista zmieniona w trakcie wczytywania porcji (`TableChunks.Shifted`) nie trafia do arkusza. Program prosi o odświeżenie. Nowa lista
  porcjami musi używać `TableChunks<T>` i być w `IsShifted` oraz `IsCurrent` (2026-12-24).
- Lista z kilku porcji jest przed zapisem czytana drugi raz: kolejność i wersje wierszy muszą być takie same jak na ekranie (`IsCurrent`).
- Rejestr VAT ma sumy z osobnego zapytania, więc przed zapisem program czyta ponownie najpierw wiersze (także jedną porcję), a potem sumy
  (`always`). Same zgodne sumy nie wystarczą: wiersz mógł się zmienić, zanim sumy odczytano pierwszy raz.
  Przy ewidencji VAT porównuje się też sumy.
